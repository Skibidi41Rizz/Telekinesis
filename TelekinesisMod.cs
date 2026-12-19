using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppActiveRagdoll;
using Il2CppDinoFracture;
using Il2CppHurricaneVR.Framework.Core.Grabbers;
using Il2CppHurricaneVR.Framework.Shared;
using Il2CppHurricaneVR.Framework.Weapons.Guns;
using Il2CppHexabodyVR.PlayerController;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(Telekinesis.Mod), "Telekinesis", "0.1.0", "mister67")]
[assembly: MelonGame("Kubunautilus", "BrutalistickVR")]

namespace Telekinesis
{
    /// <summary>
    /// Телекинез как сила, а не телепорт: цель держится пружинной силой через AddForce,
    /// гравитация и коллизии остаются включены, после отпускания сохраняется настоящий импульс.
    /// </summary>
    public class Mod : MelonMod
    {
        sealed class Hold
        {
            public bool Active;
            public StickHealth Enemy;
            public bool Dead;
            public bool WasBalanced;
            public float PelvisSpring, PelvisDamper;
            public Rigidbody Body;
            public Vector3 PointLocal, BeamLocal;
            public float Distance;
        }

        sealed class HandState
        {
            public HVRController Ctrl;
            public HVRHandGrabber Grab;
            public bool WasB, WasGrip, WasKill;
            public ChokeState Choke;
            public float KillAt, NextScream;
            public StickHealth KillTarget;
            public Vector3 AimOrigin, AimDir = Vector3.forward, AimVel;
            public bool HasAim;
            public Vector3 PrevRigPos, AimLocal, PushVel, PlayerVel;
            public bool HasRigPos, HasAimLocal;
            public Vector3 LastThrowVel;
            public Vector3 PrevPushVel;
            public float NextThrow;
            public readonly Hold Hold = new Hold();
            public readonly Fx Fx = new Fx();
        }

        sealed class Flung
        {
            public StickHealth Health;
            public float Until;
            public float Spring, Damper;
        }

        sealed class ChokeState
        {
            public StickHealth Health;
            public bool WasChoking;
            public ConstantForce Pelvis;
            public bool PelvisWas;
            public float NextDamage, NextConvulse, NextBreath;
        }

        sealed class MountedGun
        {
            public HVRGunBase Gun;
            public Rigidbody Body;
            public bool WasKinematic, WasDetect, WasGravity, WasCanGrab;
            public bool WasRequiresAmmo, WasRequiresChambered, WasChambered;
            public float Phase;
            public float NextShot;
        }

        MelonPreferences_Entry<bool> _enabled, _log;
        MelonPreferences_Entry<float> _range, _distance, _gain, _response, _maxAccel, _gravityComp, _distanceSpeed, _singleShotInterval;

        readonly HandState _right = new HandState();
        readonly HandState _left = new HandState();
        readonly List<Flung> _flung = new List<Flung>();
        readonly List<ConfigurableJoint> _torn = new List<ConfigurableJoint>();
        readonly List<MountedGun> _guns = new List<MountedGun>();
        int _emptyBCount;
        float _lastEmptyBTime;
        bool _wasFire;
        static readonly Vector3[] GunSlots =
        {
            new Vector3(-0.30f,  0.04f, 0.86f),
            new Vector3( 0.19f, -0.17f, 0.94f),
            new Vector3(-0.11f, -0.35f, 0.82f),
            new Vector3( 0.35f,  0.11f, 0.90f),
            new Vector3(-0.38f, -0.25f, 0.98f),
            new Vector3( 0.05f,  0.19f, 0.80f),
            new Vector3( 0.30f, -0.30f, 0.92f),
            new Vector3(-0.22f,  0.24f, 0.84f),
            new Vector3( 0.42f,  0.02f, 1.00f),
        };
        static readonly Vector3[] GunTilts =
        {
            new Vector3( 4f, -7f,  3f), new Vector3(-3f,  9f, -4f),
            new Vector3( 6f,  4f,  2f), new Vector3(-5f, -8f,  5f),
            new Vector3( 3f, 11f, -3f), new Vector3(-6f,  2f,  4f),
            new Vector3( 5f, -5f, -2f), new Vector3(-4f,  7f,  3f),
            new Vector3( 2f, -9f,  4f),
        };
        StickHealth _tearEnemy;
        bool _tearHas;
        float _tearBase, _tearOver;
        Vector3 _tearRightStart, _tearLeftStart;
        GameObject _rig;
        HVRHexaBodyInputs _inputs;
        Camera _cam;

        bool _mode, _wasStick;
        float _nextDiag, _nextPush;
        bool _inputsErrorLogged;
        readonly bool[] _lastButtons = new bool[6];

        public override void OnInitializeMelon()
        {
            const string cat = "Telekinesis";
            _enabled = MelonPreferences.CreateEntry(cat, "Enabled", true, "Enabled");
            _range = MelonPreferences.CreateEntry(cat, "Range", 14f, "Grab range, m");
            _distance = MelonPreferences.CreateEntry(cat, "HoldDistance", 2f, "Hold distance, m");
            _gain = MelonPreferences.CreateEntry(cat, "Gain", 30f, "Spring gain (1/s)");
            _response = MelonPreferences.CreateEntry(cat, "Response", 0.03f, "Velocity response time, s");
            _maxAccel = MelonPreferences.CreateEntry(cat, "MaxAccel", 600f, "Max spring acceleration, m/s2");
            _gravityComp = MelonPreferences.CreateEntry(cat, "GravityComp", 1f, "Gravity compensation (0-1)");
            _distanceSpeed = MelonPreferences.CreateEntry(cat, "DistanceSpeed", 6f, "Stick distance speed, m/s");
            _singleShotInterval = MelonPreferences.CreateEntry(cat, "SingleShotInterval", 0.6f, "Single-shot gun interval, s");
            _log = MelonPreferences.CreateEntry(cat, "Log", true, "Verbose log");
            LoggerInstance.Msg("Telekinesis 0.1.0 загружен. Правый стик — режим, B любой руки — захват.");
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            StopChoke(_right);
            StopChoke(_left);
            Drop(_right);
            Drop(_left);
            DropAllGuns();
            _flung.Clear();
            _torn.Clear();
            _tearEnemy = null;
            _tearHas = false;
            _right.Fx.Reset();
            _left.Fx.Reset();
            _mode = false;
            _wasStick = false;
            _right.WasB = _left.WasB = false;
            _rig = null;
            _inputs = null;
            _right.Ctrl = _left.Ctrl = null;
            _right.Grab = _left.Grab = null;
            _cam = null;
            _right.HasAimLocal = _left.HasAimLocal = false;
            _right.HasRigPos = _left.HasRigPos = false;
            _right.PlayerVel = _left.PlayerVel = Vector3.zero;
        }

        public override void OnUpdate()
        {
            if (_log != null && _log.Value) ScanButtons();
            if (_log != null && _log.Value && Time.time >= _nextDiag)
            {
                _nextDiag = Time.time + 3f;
                var hands = UnityEngine.Object.FindObjectsOfType<HVRHandGrabber>();
                Log("tick: rig=" + (_rig != null) + " inputs=" + (_inputs != null) +
                    " right=" + (_right.Ctrl != null) + "/" + (_right.Grab != null) +
                    " left=" + (_left.Ctrl != null) + "/" + (_left.Grab != null) +
                    " hands=" + (hands != null ? hands.Length : -1));
            }

            if (!_enabled.Value)
            {
                StopChoke(_right);
                StopChoke(_left);
                Drop(_right);
                Drop(_left);
                DropAllGuns();
                _flung.Clear();
                _torn.Clear();
                _tearEnemy = null;
                _tearHas = false;
                _right.Fx.Reset();
                _left.Fx.Reset();
                return;
            }

            FindPlayer();

            // Режим — только клик ПРАВОГО стика. Включён — работают обе руки одновременно.
            bool stick = ButtonOn(_right.Ctrl, "stick");
            if (stick && !_wasStick)
            {
                _mode = !_mode;
                if (!_mode)
                {
                    StopChoke(_right);
                    StopChoke(_left);
                    Drop(_right);
                    Drop(_left);
                    DropAllGuns();
                }
                else
                {
                    _right.Fx.Burst();
                    _left.Fx.Burst();
                }
                Log("режим " + (_mode ? "вкл" : "выкл"));
            }
            _wasStick = stick;

            if (!_mode)
            {
                StopChoke(_right);
                StopChoke(_left);
                Drop(_right);
                Drop(_left);
                DropAllGuns();
                _right.Fx.Reset();
                _left.Fx.Reset();
                _right.PrevPushVel = _left.PrevPushVel = Vector3.zero;
                _right.HasAimLocal = _left.HasAimLocal = false;
                _right.PlayerVel = _left.PlayerVel = Vector3.zero;
                return;
            }

            // Trigger стреляет по всем закреплённым стволам, но не во время Grip+Trigger (разрыв головы).
            bool fire = (ButtonOn(_right.Ctrl, "trigger") || ButtonOn(_left.Ctrl, "trigger")) &&
                        !(ButtonOn(_right.Ctrl, "grip") || ButtonOn(_left.Ctrl, "grip")) &&
                        _right.KillTarget == null && _left.KillTarget == null;

            UpdateGuns();

            if (fire && !_wasFire) SetGunTrigger(true);
            if (!fire && _wasFire) SetGunTrigger(false);
            _wasFire = fire;
            if (fire) AutoFireHeld();

            UpdateFlung();
            UpdateHand(_right);
            UpdateHand(_left);
            UpdateTear();
            TryPush();
        }

        // ---- Закреплённое оружие: перед игроком, высота фиксирована, поворот по yaw ----
        Vector3 GunForward()
        {
            Vector3 src = _cam != null ? _cam.transform.forward : (_rig != null ? _rig.transform.forward : Vector3.forward);
            Vector3 flat = Vector3.ProjectOnPlane(src, Vector3.up);
            return flat.sqrMagnitude > 0.01f ? flat.normalized : Vector3.forward;
        }

        Vector3 GunAnchorPos()
        {
            return _cam != null ? _cam.transform.position : (_rig != null ? _rig.transform.position : Vector3.zero);
        }

        Vector3 GunTargetPos(int index)
        {
            // Поворачиваем слот только по горизонтали: наклон камеры не тащит ствол вверх/вниз.
            Vector3 slot = GunSlots[index % GunSlots.Length];
            return GunAnchorPos() + Quaternion.LookRotation(GunForward(), Vector3.up) * slot;
        }

        // Заморозить ВСЕ тела ствола: один Rigidbody может улететь, пока мы двигаем другой.
        void FreezeGunPhysics(HVRGunBase gun, Rigidbody extra)
        {
            try
            {
                var bodies = gun.GetComponentsInChildren<Rigidbody>(true);
                if (bodies != null)
                    foreach (var rb in bodies) StopBody(rb);
            }
            catch { }
            if (extra != null) StopBody(extra);
        }

        static void StopBody(Rigidbody rb)
        {
            try
            {
                rb.isKinematic = true;
                rb.detectCollisions = false;
                rb.useGravity = false;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            catch { }
        }

        void ReleaseGunPhysics(HVRGunBase gun, Rigidbody extra, Vector3 push)
        {
            try
            {
                var bodies = gun.GetComponentsInChildren<Rigidbody>(true);
                if (bodies != null)
                    foreach (var rb in bodies) PushBody(rb, push);
            }
            catch { }
            if (extra != null) PushBody(extra, push);
        }

        static void PushBody(Rigidbody rb, Vector3 push)
        {
            try
            {
                rb.isKinematic = false;
                rb.detectCollisions = true;
                rb.useGravity = true;
                rb.velocity = push;
                rb.angularVelocity = Vector3.zero;
                rb.WakeUp();
            }
            catch { }
        }

        void UpdateGuns()
        {
            if (_guns.Count == 0) return;
            Vector3 fwd = GunForward();
            float dt = Time.deltaTime;
            float move = 1f - Mathf.Exp(-6f * dt);
            float turn = 1f - Mathf.Exp(-5f * dt);

            for (int i = 0; i < _guns.Count; i++)
            {
                MountedGun m = _guns[i];
                if (m == null || m.Gun == null) continue;
                try { var grab = m.Gun.Grabbable; if (grab != null) grab.CanBeGrabbed = false; } catch { }

                Vector3 targetPos = GunTargetPos(i);
                Quaternion targetRot = Quaternion.LookRotation(fwd, Vector3.up);
                try
                {
                    Transform origin = m.Gun.BulletOrigin;
                    if (origin != null) targetRot = targetRot * Quaternion.Inverse(origin.localRotation);
                }
                catch { }
                Vector3 tilt = GunTilts[i % GunTilts.Length];
                targetRot = targetRot * Quaternion.Euler(
                    tilt.x + 1.5f * Mathf.Sin(Time.time * 1.1f + m.Phase),
                    tilt.y + 1.5f * Mathf.Cos(Time.time * 0.9f + m.Phase),
                    tilt.z);

                FreezeGunPhysics(m.Gun, m.Body);
                try
                {
                    if (m.Body != null)
                    {
                        m.Body.position = Vector3.Lerp(m.Body.position, targetPos, move);
                        m.Body.rotation = Quaternion.Slerp(m.Body.rotation, targetRot, turn);
                    }
                    else
                    {
                        Transform t = m.Gun.transform;
                        t.position = Vector3.Lerp(t.position, targetPos, move);
                        t.rotation = Quaternion.Slerp(t.rotation, targetRot, turn);
                    }
                }
                catch { }
                PrimeGun(m.Gun);
            }
        }

        static void PrimeGun(HVRGunBase gun)
        {
            if (gun == null) return;
            try
            {
                gun.RequiresAmmo = false;
                gun.RequiresChamberedBullet = false;
                gun.IsBulletChambered = true;
                gun.IsTriggerReset = true;
            }
            catch { }
            try
            {
                var origins = gun.multiBulletOrigins;
                if (origins != null && origins.Count > 0)
                {
                    for (int b = 0; b < origins.Count; b++)
                    {
                        try { gun.EnableChamberedRound(b); } catch { }
                        try { gun.TryChamberRound(b); } catch { }
                    }
                    if (gun.BulletOrigin == null) gun.BulletOrigin = origins[0];
                    var emitters = gun.multiBulletEmitters;
                    if (gun.BulletEmitter == null && emitters != null && emitters.Count > 0)
                        gun.BulletEmitter = emitters[0];
                }
                else
                {
                    try { gun.EnableChamberedRound(); } catch { }
                    try { gun.TryChamberRound(); } catch { }
                }
            }
            catch { }
        }

        static Transform GunOrigin(HVRGunBase gun, int barrel)
        {
            try
            {
                var origins = gun.multiBulletOrigins;
                if (origins != null && barrel < origins.Count && origins[barrel] != null) return origins[barrel];
            }
            catch { }
            try { return gun.BulletOrigin; } catch { return null; }
        }

        // Патроны для револьверов/двустволок: в сцене лежат RevolverBullet в подсумках,
        // LoadBullet принимает только реальный экземпляр — клонируем его в каждую камору.
        static RevolverBullet FindBulletTemplate(string caliber)
        {
            RevolverBullet fallback = null;
            try
            {
                var all = UnityEngine.Object.FindObjectsOfType<RevolverBullet>(true);
                if (all == null) return null;
                string cal = caliber ?? "";
                for (int i = 0; i < all.Length; i++)
                {
                    var b = all[i];
                    if (b == null || b.gameObject == null) continue;
                    // Уже заряженный патрон (без grabbable/подсумка) не годится как источник.
                    if (b.grabbable == null && b.ammoBagMagazine == null) continue;
                    string bc = b.caliber ?? "";
                    if (cal.Length > 0 && bc.Length > 0 &&
                        !string.Equals(cal, bc, StringComparison.OrdinalIgnoreCase) &&
                        !(cal.Contains("12") && bc.Contains("12"))) continue;
                    if (cal.Length > 0 && bc.Length > 0 &&
                        string.Equals(cal, bc, StringComparison.OrdinalIgnoreCase)) return b;
                    if (fallback == null) fallback = b;
                }
            }
            catch { }
            return fallback;
        }

        static RevolverBullet CloneBullet(RevolverBullet template)
        {
            if (template == null) return null;
            try
            {
                GameObject go = UnityEngine.Object.Instantiate(template.gameObject);
                go.transform.SetParent(null);
                go.transform.localScale = Vector3.one;
                var b = go.GetComponent<RevolverBullet>();
                if (b == null) { UnityEngine.Object.Destroy(go); return null; }
                b.canBeLoaded = true;
                try
                {
                    if (b.thisColliders != null)
                        for (int c = 0; c < b.thisColliders.Length; c++)
                            if (b.thisColliders[c] != null) b.thisColliders[c].enabled = true;
                }
                catch { }
                try { if (b.ammoBagMagazine != null) b.ammoBagMagazine.enabled = true; } catch { }
                try { if (b.grabbable != null) b.grabbable.enabled = true; } catch { }
                return b;
            }
            catch { return null; }
        }

        // Вызывается перед выстрелом: убирает стреляные гильзы и кладёт свежие патроны.
        static void StripBulletHandling(RevolverBullet bullet)
        {
            try { if (bullet.grabbable != null) { bullet.grabbable.enabled = false; UnityEngine.Object.Destroy(bullet.grabbable); } } catch { }
            try { if (bullet.ammoBagMagazine != null) { bullet.ammoBagMagazine.enabled = false; UnityEngine.Object.Destroy(bullet.ammoBagMagazine); } } catch { }
        }

        static void LoadSpecialAmmo(HVRGunBase gun)
        {
            var rev = gun as RevolverManager;
            if (rev != null) LoadRevolverAmmo(rev.revolverAmmo);
            var ba = gun as BreakActionManager;
            if (ba != null) LoadBreakAmmo(ba.breakActionAmmo);
        }

        static void LoadRevolverAmmo(RevolverAmmo ammo)
        {
            var chambers = ammo != null ? ammo.chamberDataArray : null;
            if (chambers == null) return;
            RevolverBullet template = FindBulletTemplate(ammo.caliber);
            if (template == null)
                for (int i = 0; i < chambers.Length; i++)
                    if (chambers[i] != null && chambers[i].bullet != null) { template = chambers[i].bullet; break; }
            if (template == null) return;

            for (int i = 0; i < chambers.Length; i++)
            {
                var ch = chambers[i];
                if (ch == null || (ch.isLoaded && !ch.isFired)) continue;
                try { if (ch.bullet != null) UnityEngine.Object.Destroy(ch.bullet.gameObject); } catch { }
                try { ch.isLoaded = false; ch.isFired = false; ch.bullet = null; } catch { }
                var bullet = CloneBullet(template);
                if (bullet == null) continue;
                try { ammo.LoadBullet(bullet, i); }
                catch { try { UnityEngine.Object.Destroy(bullet.gameObject); } catch { } continue; }
                StripBulletHandling(bullet);
            }
        }

        static void LoadBreakAmmo(BreakActionAmmo ammo)
        {
            var chambers = ammo != null ? ammo.chamberDataArray : null;
            if (chambers == null) return;
            RevolverBullet template = FindBulletTemplate(ammo.caliber);
            if (template == null)
                for (int i = 0; i < chambers.Length; i++)
                    if (chambers[i] != null && chambers[i].bullet != null) { template = chambers[i].bullet; break; }
            if (template == null) return;

            for (int i = 0; i < chambers.Length; i++)
            {
                var ch = chambers[i];
                if (ch == null || (ch.isLoaded && !ch.isFired)) continue;
                try { if (ch.bullet != null) UnityEngine.Object.Destroy(ch.bullet.gameObject); } catch { }
                try { ch.isLoaded = false; ch.isFired = false; ch.bullet = null; } catch { }
                var bullet = CloneBullet(template);
                if (bullet == null) continue;
                try { ammo.LoadBullet(bullet, i); }
                catch { try { UnityEngine.Object.Destroy(bullet.gameObject); } catch { } continue; }
                StripBulletHandling(bullet);
            }
        }

        // Револьверы/двустволки стреляют только реально заряженным патроном.
        static bool FireSpecialGun(HVRGunBase gun)
        {
            LoadSpecialAmmo(gun);
            var rev = gun as RevolverManager;
            if (rev != null)
            {
                var ammo = rev.revolverAmmo;
                try { if (ammo != null && !ammo.isCylinderLocked) { ammo.LockCylinder(); rev.CylinderLocked(); } } catch { }
                int count = ammo != null && ammo.chamberDataArray != null ? ammo.chamberDataArray.Length : 1;
                for (int b = 0; b < count; b++)
                {
                    try { ammo.currentActiveCylinder = b; } catch { }
                    try { ammo.RotateToChamber(b); } catch { }
                    bool fired = false;
                    try { fired = ammo.TryFireCurrentCylinder(); } catch { }
                    if (!fired)
                    {
                        Transform origin = GunOrigin(gun, b);
                        Vector3 dir = origin != null ? origin.forward : gun.transform.forward;
                        try { rev.OnFire(dir, b); } catch { }
                    }
                }
                try { gun.PlaySFX(); } catch { }
                return true;
            }
            var ba = gun as BreakActionManager;
            if (ba != null)
            {
                try { if (!ba.IsBarrelLocked()) ba.LockBarrel(true); } catch { }
                var ammo = ba.breakActionAmmo;
                int count = ammo != null && ammo.chamberDataArray != null ? ammo.chamberDataArray.Length : 1;
                for (int b = 0; b < count; b++)
                {
                    Transform origin = GunOrigin(gun, b);
                    Vector3 dir = origin != null ? origin.forward : gun.transform.forward;
                    try { ba.FireBullet(dir, b); } catch { }
                }
                try { gun.PlaySFX(); } catch { }
                return true;
            }
            return false;
        }

        // Стреляем через эмиттеры напрямую: у части многоствольных HVRGunBase только звук,
        // а Shoot() не доходит до самого патрона.
        static void FireGunMounted(HVRGunBase gun)
        {
            if (FireSpecialGun(gun)) return;
            PrimeGun(gun);
            var emitters = gun.multiBulletEmitters;
            if (emitters == null || emitters.Count == 0)
            {
                try { gun.TriggerReleased(); } catch { }
                try { gun.IsTriggerReset = true; } catch { }
                try { gun.TriggerPulled(); } catch { }
                return;
            }
            var origins = gun.multiBulletOrigins;
            for (int b = 0; b < emitters.Count; b++)
            {
                try { gun.currentActiveBarrel = b; } catch { }
                if (origins != null && b < origins.Count && origins[b] != null)
                    try { gun.BulletOrigin = origins[b]; } catch { }
                try { gun.BulletEmitter = emitters[b]; } catch { }
                try
                {
                    gun.EnableChamberedRound(b);
                    gun.TryChamberRound(b);
                    gun.IsBulletChambered = true;
                }
                catch { }
                try { emitters[b].Emit(); } catch { }
            }
            try { gun.PlaySFX(); } catch { }
        }

        void SetGunTrigger(bool down)
        {
            for (int i = 0; i < _guns.Count; i++)
            {
                MountedGun m = _guns[i];
                if (m == null || m.Gun == null) continue;
                if (!down)
                {
                    m.NextShot = 0f;
                    try { m.Gun.TriggerReleased(); } catch { }
                    continue;
                }
                FireGunMounted(m.Gun);
                m.NextShot = Time.time + ShotInterval(m.Gun);
            }
        }

        static bool IsSingleShot(HVRGunBase gun)
        {
            try
            {
                var origins = gun.multiBulletOrigins;
                var emitters = gun.multiBulletEmitters;
                return (origins == null || origins.Count <= 1) && (emitters == null || emitters.Count <= 1);
            }
            catch { return true; }
        }

        float ShotInterval(HVRGunBase gun)
        {
            // Одиночные стволы throttle-им сами: их внутренний cooldown часто даёт очередь.
            if (IsSingleShot(gun))
                return Mathf.Clamp(_singleShotInterval != null ? _singleShotInterval.Value : 0.6f, 0.2f, 3f);
            float cooldown = 0f;
            try { cooldown = gun.Cooldown; } catch { }
            return Mathf.Clamp(cooldown > 0.01f ? cooldown : 0.18f, 0.1f, 0.5f);
        }

        // Пока триггер зажат, повторяем выстрел с интервалом cooldown для всех стволов.
        void AutoFireHeld()
        {
            for (int i = 0; i < _guns.Count; i++)
            {
                MountedGun m = _guns[i];
                if (m == null || m.Gun == null) continue;
                if (Time.time < m.NextShot) continue;
                FireGunMounted(m.Gun);
                m.NextShot = Time.time + ShotInterval(m.Gun);
            }
        }

        void MountGun(HVRGunBase gun)
        {
            if (gun == null) return;
            foreach (var m in _guns) if (m != null && m.Gun == gun) return;
            if (_guns.Count >= 9) { Log("оружий уже 9 — больше не закрепляю"); return; }

            var item = new MountedGun { Gun = gun, Phase = _guns.Count * 1.7f };
            // ForceRelease() может перевести тело в кинематику — все старые флаги берём до него.
            try
            {
                var grab = gun.Grabbable;
                if (grab != null)
                {
                    item.Body = grab.Rigidbody;
                    item.WasCanGrab = grab.CanBeGrabbed;
                }
            }
            catch { }
            if (item.Body == null) try { item.Body = gun.GetComponent<Rigidbody>(); } catch { }
            if (item.Body == null) try { item.Body = gun.GetComponentInChildren<Rigidbody>(true); } catch { }
            if (item.Body == null) try { item.Body = gun.GetComponentInParent<Rigidbody>(); } catch { }
            if (item.Body != null)
            {
                try { item.WasKinematic = item.Body.isKinematic; } catch { }
                try { item.WasDetect = item.Body.detectCollisions; } catch { }
                try { item.WasGravity = item.Body.useGravity; } catch { }
            }
            try
            {
                item.WasRequiresAmmo = gun.RequiresAmmo;
                item.WasRequiresChambered = gun.RequiresChamberedBullet;
                item.WasChambered = gun.IsBulletChambered;
            }
            catch { }
            try
            {
                var grab = gun.Grabbable;
                if (grab != null)
                {
                    grab.ForceRelease(); // отцепить от руки, иначе останется joint
                    grab.CanBeGrabbed = false; // иначе рука снова схватит ствол и швырнёт его за карту
                }
            }
            catch { }
            PrimeGun(gun);
            _guns.Add(item);

            // Заморозить без кадра свободной физики, но начать чуть позади слота —
            // дальше UpdateGuns плавно подтянет ствол (анимация подлёта).
            int index = _guns.Count - 1;
            Vector3 pos = GunTargetPos(index) - GunForward() * 0.55f;
            Quaternion rot = Quaternion.LookRotation(GunForward(), Vector3.up);
            try
            {
                Transform origin = gun.BulletOrigin;
                if (origin != null) rot = rot * Quaternion.Inverse(origin.localRotation);
            }
            catch { }
            FreezeGunPhysics(gun, item.Body);
            try
            {
                if (item.Body != null)
                {
                    item.Body.position = pos;
                    item.Body.rotation = rot;
                }
                else
                {
                    gun.transform.position = pos;
                    gun.transform.rotation = rot;
                }
            }
            catch { }
            LoadSpecialAmmo(gun);

            _emptyBCount = 0;
            Log("оружие закреплено: " + gun.name + " (" + _guns.Count + "/9)");
        }

        void DropAllGuns()
        {
            SetGunTrigger(false);
            Vector3 push = _cam != null ? _cam.transform.forward * 1.5f + Vector3.up : Vector3.up;
            foreach (var m in _guns)
            {
                if (m == null || m.Gun == null) continue;
                try
                {
                    var grab = m.Gun.Grabbable;
                    if (grab != null)
                    {
                        grab.ForceRelease();
                        grab.EnableCollision();
                        grab.CanBeGrabbed = m.WasCanGrab;
                    }
                }
                catch { }
                try
                {
                    m.Gun.RequiresAmmo = m.WasRequiresAmmo;
                    m.Gun.RequiresChamberedBullet = m.WasRequiresChambered;
                    m.Gun.IsBulletChambered = m.WasChambered;
                }
                catch { }
                ReleaseGunPhysics(m.Gun, m.Body, push);
            }
            _guns.Clear();
            _wasFire = false;
        }

        void RegisterEmptyB()
        {
            _emptyBCount = Time.time - _lastEmptyBTime < 0.6f ? _emptyBCount + 1 : 1;
            _lastEmptyBTime = Time.time;
            if (_emptyBCount < 2) return;
            _emptyBCount = 0;
            DropAllGuns();
            Log("оружие отпущено (двойной B по пустому месту)");
        }

        void UpdateHand(HandState s)
        {
            if (s.Grab != null)
            {
                try { s.Fx.SetHand(s.Grab.HandWorldPosition, s.Grab.HandWorldRotation); } catch { }
                s.Fx.Ensure(s.Grab.transform);
            }
            ReadAim(s);

            bool b = ButtonOn(s.Ctrl, "b");
            if (b && !s.WasB)
            {
                if (s.Hold.Active) Drop(s);
                else if (!TryGrab(s)) RegisterEmptyB();
            }
            s.WasB = b;

            // Grip — удушье; Grip + Trigger — крик и через 4 с лопнет голова.
            bool grip = ButtonOn(s.Ctrl, "grip");
            if (grip && !s.WasGrip) StartChoke(s);
            if (!grip && s.WasGrip) StopChoke(s);
            s.WasGrip = grip;
            if (s.Choke != null) TickChoke(s);

            bool kill = ButtonOn(s.Ctrl, "trigger");
            if (grip && kill && !s.WasKill) StartHeadBurst(s);
            if (!grip || !kill) CancelKill(s);
            s.WasKill = grip && kill;
            if (s.KillTarget != null) TickHeadBurst(s);

            // Бросок — только по скорости кисти относительно тела и только стоя:
            // при беге размах рук не должен выбрасывать уже захваченный объект.
            Vector3 vel = s.PushVel;
            bool throwForward = vel.magnitude > 0.001f && Vector3.Dot(vel.normalized, s.AimDir) > 0.2f;
            float throwSpeedMin = throwForward ? 4.5f : 5.5f;
            float throwJerkMin = throwForward ? 1.5f : 1.8f;
            if (s.Hold.Active && !PlayerMoving() && Time.time >= s.NextThrow && vel.magnitude > throwSpeedMin &&
                (vel - s.LastThrowVel).magnitude > throwJerkMin)
                ThrowHeld(s, vel.normalized);
            s.LastThrowVel = vel;

            if (s.Hold.Active) UpdateDistance(s);

            Vector3 target = Vector3.zero;
            if (s.Hold.Active && s.Hold.Body != null)
            {
                Rigidbody rb = s.Hold.Body;
                try { target = rb.transform.TransformPoint(s.Hold.BeamLocal); } catch { }
            }
            s.Fx.Update(true, s.Hold.Active, s.AimOrigin, target);
        }

        void UpdateFlung()
        {
            for (int i = _flung.Count - 1; i >= 0; i--)
            {
                Flung f = _flung[i];
                if (f == null || f.Health == null) { _flung.RemoveAt(i); continue; }
                if (Time.time < f.Until) SuppressBalance(f.Health);
                else
                {
                    StandUp(f.Health, f.Spring, f.Damper);
                    _flung.RemoveAt(i);
                }
            }
        }

        // ---- Разрыв конечности: две руки держат одного NPC и тянут в разные стороны ----
        const float TEAR_PULL = 0.35f;
        const float TEAR_HOLD = 0.2f;
        const float TEAR_DAMAGE = 60f;

        void UpdateTear()
        {
            StickHealth enemy = _right.Hold.Active && _left.Hold.Active &&
                _right.Hold.Enemy == _left.Hold.Enemy ? _right.Hold.Enemy : null;
            if (enemy == null)
            {
                ResetTear();
                return;
            }

            float dist = Vector3.Distance(_right.AimOrigin, _left.AimOrigin);
            if (!_tearHas || _tearEnemy != enemy)
            {
                _tearEnemy = enemy;
                _tearHas = true;
                _tearBase = dist;
                _tearOver = 0f;
                _tearRightStart = _right.AimOrigin;
                _tearLeftStart = _left.AimOrigin;
                return;
            }

            float pull = dist - _tearBase;
            _tearOver = pull >= TEAR_PULL
                ? _tearOver + Time.deltaTime
                : Mathf.Max(0f, _tearOver - Time.deltaTime);
            if (_tearOver < TEAR_HOLD) return;

            Rigidbody limb = PickTornLimb();
            ResetTear();
            if (limb != null) TearLimb(enemy, limb);
        }

        void ResetTear()
        {
            _tearEnemy = null;
            _tearHas = false;
            _tearOver = 0f;
        }

        Rigidbody PickTornLimb()
        {
            // Тянет тот, чья рука ушла дальше от исходной точки — его часть и отрывается.
            // Это может быть голова, грудь, таз: торс больше не исключается.
            float rd = (_right.AimOrigin - _tearRightStart).sqrMagnitude;
            float ld = (_left.AimOrigin - _tearLeftStart).sqrMagnitude;
            HandState lead = rd >= ld ? _right : _left;
            Rigidbody b = lead.Hold.Body;
            if (b != null) return b;
            HandState other = lead == _right ? _left : _right;
            b = other.Hold.Body;
            if (b != null) return b;

            Rigidbody best = null;
            float bestD = float.MaxValue;
            Vector3 p = lead.Hold.Body != null
                ? lead.Hold.Body.transform.TransformPoint(lead.Hold.BeamLocal)
                : lead.AimOrigin;
            var parts = lead.Hold.Enemy.GetComponentsInChildren<Rigidbody>(true);
            if (parts == null) return null;
            foreach (var rb in parts)
            {
                if (rb == null || rb.isKinematic) continue;
                float d = (rb.worldCenterOfMass - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = rb; }
            }
            return best;
        }

        void TearLimb(StickHealth h, Rigidbody limb)
        {
            var cuts = FindCuts(h, limb);
            if (cuts.Count == 0) { Log("разрыв: подходящие суставы не найдены"); return; }

            Vector3 pos = limb.worldCenterOfMass;
            foreach (var j in cuts)
            {
                try { pos = j.transform.TransformPoint(j.anchor); } catch { }
                try
                {
                    j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Free;
                    j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Free;
                    j.projectionMode = JointProjectionMode.None;
                    Limp(j);
                    _torn.Add(j);
                    StopDriving(j.gameObject);
                }
                catch { }
            }

            ColliderBridge cb = null;
            try { cb = limb.GetComponent<ColliderBridge>(); } catch { }
            string region = limb.name;
            try { if (cb != null && !string.IsNullOrEmpty(cb.damageRegion)) region = cb.damageRegion; } catch { }
            try { h.DismemberDetected(TEAR_DAMAGE, StickHealth.DamageType.Dismember, region, cb); } catch { }
            try { if (cb != null) cb.PlaySlashSound(pos, 1f); } catch { }
            try
            {
                if (cb != null && cb.hasArtery)
                    cb.ArteryCut(pos, (limb.worldCenterOfMass - pos).normalized);
            }
            catch { }
            Log("разрыв конечности: " + limb.name + ", суставов=" + cuts.Count);
        }

        static List<ConfigurableJoint> FindCuts(StickHealth npc, Rigidbody limb)
        {
            var result = new List<ConfigurableJoint>();
            var joints = npc.GetComponentsInChildren<ConfigurableJoint>(false);
            if (joints == null) return result;
            var edges = new List<(IntPtr a, IntPtr b, ConfigurableJoint j)>();
            Rigidbody pelvis = null;
            foreach (var j in joints)
            {
                if (j == null) continue;
                Rigidbody a = null;
                try { a = j.GetComponent<Rigidbody>(); } catch { }
                Rigidbody b = j.connectedBody;
                if (a == null || b == null || IsFree(j)) continue;
                edges.Add((a.Pointer, b.Pointer, j));
                if (pelvis == null)
                {
                    if (a.name == "Pelvis") pelvis = a;
                    else if (b.name == "Pelvis") pelvis = b;
                }
            }

            IntPtr anchor = IntPtr.Zero;
            var mine = Reach(edges, limb.Pointer, IntPtr.Zero);
            if (pelvis != null && pelvis.Pointer != limb.Pointer && mine.Contains(pelvis.Pointer))
                anchor = pelvis.Pointer;
            else
            {
                float best = 0f;
                foreach (var e in edges)
                {
                    IntPtr o = e.a == limb.Pointer ? e.b : e.b == limb.Pointer ? e.a : IntPtr.Zero;
                    if (o == IntPtr.Zero) continue;
                    float size = Reach(edges, o, limb.Pointer).Count;
                    if (size > best) { best = size; anchor = o; }
                }
            }
            if (anchor == IntPtr.Zero) return result;

            var anchored = Reach(edges, anchor, limb.Pointer);
            foreach (var e in edges)
            {
                if (e.a == limb.Pointer && anchored.Contains(e.b)) result.Add(e.j);
                else if (e.b == limb.Pointer && anchored.Contains(e.a)) result.Add(e.j);
            }
            return result;
        }

        static HashSet<IntPtr> Reach(List<(IntPtr a, IntPtr b, ConfigurableJoint j)> edges, IntPtr start, IntPtr skip)
        {
            var seen = new HashSet<IntPtr> { start };
            var queue = new Queue<IntPtr>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                IntPtr n = queue.Dequeue();
                foreach (var e in edges)
                {
                    IntPtr o = e.a == n ? e.b : e.b == n ? e.a : IntPtr.Zero;
                    if (o == IntPtr.Zero || o == skip || seen.Contains(o)) continue;
                    seen.Add(o);
                    queue.Enqueue(o);
                }
            }
            return seen;
        }

        static bool IsFree(ConfigurableJoint j)
        {
            return j.xMotion == ConfigurableJointMotion.Free && j.yMotion == ConfigurableJointMotion.Free &&
                   j.zMotion == ConfigurableJointMotion.Free && j.angularXMotion == ConfigurableJointMotion.Free;
        }

        static readonly JointDrive ZeroDrive = new JointDrive
        {
            positionSpring = 0f, positionDamper = 0f, maximumForce = 0f
        };

        static void Limp(ConfigurableJoint j)
        {
            j.xDrive = ZeroDrive;
            j.yDrive = ZeroDrive;
            j.zDrive = ZeroDrive;
            j.angularXDrive = ZeroDrive;
            j.angularYZDrive = ZeroDrive;
            j.slerpDrive = ZeroDrive;
        }

        static void StopDriving(GameObject go)
        {
            foreach (var mb in go.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                try
                {
                    if (mb.TryCast<ActRagJoint>() != null || mb.TryCast<ActRagHipJoint>() != null ||
                        mb.TryCast<StickJointBreaker>() != null)
                        mb.enabled = false;
                }
                catch { }
            }
        }

        /// <summary>Скорость кисти только относительно её родителя — без ходьбы и прыжков.</summary>
        static Vector3 HandPushVel(HandState s)
        {
            return s.PushVel;
        }

        /// <summary>Игрок движется — толчок не должен срабатывать от размаха рук.</summary>
        bool PlayerMoving()
        {
            if (_right.PlayerVel.sqrMagnitude > 2.25f || _left.PlayerVel.sqrMagnitude > 2.25f) return true;
            if (_inputs != null)
            {
                try
                {
                    var baseInputs = (HexaBodyInputsBase)_inputs;
                    if (baseInputs.MovementMagnitude > 0.12f || baseInputs.SprintingPressed || baseInputs.JumpPressed)
                        return true;
                }
                catch { }
            }
            if (_rig != null)
            {
                var swing = _rig.GetComponent<ArmSwingerSprint>();
                if (swing != null)
                {
                    try
                    {
                        if (swing.currentSpeed > swing.defaultSpeed + 0.2f) return true;
                        if (swing.minVelocityForSprint > 0.1f && swing.averageVelocity > swing.minVelocityForSprint * 0.8f) return true;
                    }
                    catch { }
                }
            }
            return false;
        }

        /// <summary>Толчки без захвата: синхронный рывок обеих рук вперёд/вверх/вниз.</summary>
        void TryPush()
        {
            Vector3 a = HandPushVel(_right), b = HandPushVel(_left);
            Vector3 jerkA = a - _right.PrevPushVel, jerkB = b - _left.PrevPushVel;
            _right.PrevPushVel = a;
            _left.PrevPushVel = b;

            if (_right.Hold.Active || _left.Hold.Active || Time.time < _nextPush) return;
            if (_right.Ctrl == null || _left.Ctrl == null) return;
            if (PlayerMoving()) return;
            Vector3 na = a.normalized, nb = b.normalized;
            if (Vector3.Dot(na, nb) < 0.3f) return; // руки должны дернуть в одну сторону

            Vector3 dir = (na + nb).normalized;
            Vector3 camFwd = _cam != null ? _cam.transform.forward : _right.AimDir;
            Vector3 impulse;
            string kind;
            float speedMin, jerkMin;
            if (dir.y > 0.6f) { impulse = Vector3.up * 14f; kind = "вверх"; speedMin = 6f; jerkMin = 2.2f; }
            else if (dir.y < -0.6f) { impulse = Vector3.down * 14f; kind = "вниз"; speedMin = 6f; jerkMin = 2.2f; }
            else if (Vector3.Dot(dir, camFwd) > 0.25f)
            {
                impulse = camFwd * 16f + Vector3.up * 5f; // вперёд и чуть вверх
                kind = "вперёд";
                speedMin = 4.5f; jerkMin = 1.5f; // вперёд делать заметно легче
            }
            else return;
            if (a.magnitude < speedMin || b.magnitude < speedMin) return;
            if (jerkA.magnitude < jerkMin || jerkB.magnitude < jerkMin) return;

            ApplyPush(impulse, camFwd);
            _nextPush = Time.time + 0.6f;
            Log("толчок " + kind);
        }

        void ApplyPush(Vector3 deltaV, Vector3 camFwd)
        {
            Vector3 camPos = _cam != null ? _cam.transform.position : _right.AimOrigin;
            Vector3 center = camPos + camFwd * 1.6f;
            var cols = Physics.OverlapSphere(center, 4f, ~0, QueryTriggerInteraction.Ignore);
            if (cols == null) return;
            var seen = new HashSet<Rigidbody>();
            foreach (var col in cols)
            {
                if (col == null || IsPlayer(col) || col.gameObject.layer == 10) continue;
                // Не толкать то, что прямо в лице: от этого камеру дёргает.
                Vector3 near = col.bounds.ClosestPoint(camPos);
                if ((near - camPos).sqrMagnitude < 1.44f) continue;
                StickHealth enemy = col.GetComponentInParent<StickHealth>();
                if (enemy != null)
                {
                    UnbalanceBriefly(enemy);
                    var parts = enemy.GetComponentsInChildren<Rigidbody>(true);
                    if (parts == null) continue;
                    foreach (var rb in parts)
                        PushBody(rb, deltaV, seen);
                }
                else PushBody(col.attachedRigidbody, deltaV, seen);
            }
        }

        void PushBody(Rigidbody rb, Vector3 deltaV, HashSet<Rigidbody> seen)
        {
            if (rb == null || rb.isKinematic || seen.Contains(rb)) return;
            seen.Add(rb);
            try { rb.AddForce(deltaV * rb.mass, ForceMode.Impulse); } catch { }
        }

        public override void OnFixedUpdate()
        {
            // Игра заново включает пружины суставов — оторванные конечности должны оставаться свободными.
            for (int i = _torn.Count - 1; i >= 0; i--)
            {
                ConfigurableJoint j = _torn[i];
                if (j == null || j.WasCollected || !j) { _torn.RemoveAt(i); continue; }
                try { Limp(j); } catch { }
            }
            if (!_enabled.Value || !_mode) return;
            ApplyForces(_right);
            ApplyForces(_left);
        }

        /// <summary>Статический GetButtonState здесь всегда false — читаем поля живого контроллера.</summary>
        bool ButtonOn(HVRController c, string name)
        {
            if (c == null) return false;
            try
            {
                switch (name)
                {
                    case "stick": return c.JoystickButtonState.Active;
                    case "b": return c.SecondaryButtonState.Active || c.TrackpadButtonState.Active;
                    case "primary": return c.PrimaryButtonState.Active;
                    case "grip": return c.GripButtonState.Active;
                    case "trigger": return c.TriggerButtonState.Active;
                    case "menu": return c.MenuButtonState.Active;
                }
            }
            catch { }
            return false;
        }

        bool Button(string name) { return ButtonOn(_right.Ctrl, name) || ButtonOn(_left.Ctrl, name); }

        void ScanButtons()
        {
            string[] names = { "stick", "b", "primary", "grip", "trigger", "menu" };
            for (int i = 0; i < names.Length; i++)
            {
                bool on = Button(names[i]);
                if (on && !_lastButtons[i]) Log("BTN " + names[i]);
                _lastButtons[i] = on;
            }
        }

        void ReadAim(HandState s)
        {
            Vector3 origin = s.Grab != null ? s.Grab.HandWorldPosition : Vector3.zero;
            Quaternion rot = s.Grab != null ? s.Grab.HandWorldRotation : Quaternion.identity;

            Vector3 finger;
            Quaternion fingerRot = Quaternion.identity;
            Vector3 dir;
            if (TryFinger(s.Grab, out finger, out fingerRot))
            {
                origin = finger;
                dir = -(fingerRot * Vector3.forward);
            }
            else if (_cam != null) dir = _cam.transform.forward;
            else dir = rot * Vector3.forward;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;

            float dt = Mathf.Max(Time.deltaTime, 0.001f);
            Vector3 originDelta = s.HasAim ? (origin - s.AimOrigin) / dt : Vector3.zero;

            // Скорость самого игрока (ходьба/телепорт рига) не должна считаться рывком руки.
            Transform mover = _rig != null ? _rig.transform : (_cam != null ? _cam.transform : null);
            Vector3 playerPos = mover != null ? mover.position : Vector3.zero;
            Vector3 playerVel = s.HasRigPos ? (playerPos - s.PrevRigPos) / dt : Vector3.zero;
            if (mover != null) { s.PrevRigPos = playerPos; s.HasRigPos = true; }
            s.PlayerVel = playerVel;
            originDelta -= playerVel;
            s.AimVel = Vector3.ClampMagnitude(originDelta, 16f);

            // Толчок: запасной путь — движение кисти относительно её родителя, а не рига.
            Transform anchor = s.Grab != null && s.Grab.transform.parent != null
                ? s.Grab.transform.parent : mover;
            Vector3 local = anchor != null ? anchor.InverseTransformPoint(origin) : origin;
            Vector3 localDelta = s.HasAimLocal ? (local - s.AimLocal) / dt : Vector3.zero;
            s.PushVel = Vector3.ClampMagnitude(anchor != null ? anchor.rotation * localDelta : localDelta, 16f);
            s.AimLocal = local;
            s.HasAimLocal = true;

            s.AimOrigin = origin;
            s.AimDir = dir.normalized;
            s.HasAim = true;
        }

        static bool TryFinger(HVRHandGrabber hand, out Vector3 tip, out Quaternion rot)
        {
            tip = Vector3.zero;
            rot = Quaternion.identity;
            if (hand == null) return false;
            try
            {
                var anim = hand.HandAnimator;
                if (anim == null) return false;
                var pose = anim.CurrentPose;
                if (pose == null) return false;
                var index = pose.Index;
                if (index == null) return false;
                var bones = index.Bones;
                if (bones == null || bones.Count == 0) return false;
                var last = bones[bones.Count - 1];
                if (last == null) return false;
                tip = hand.HandWorldPosition + hand.HandWorldRotation * last.Position;
                rot = hand.HandWorldRotation * last.Rotation;
                return true;
            }
            catch { return false; }
        }

        void UpdateDistance(HandState s)
        {
            if (s.Ctrl == null) return;
            float axis = 0f;
            try { axis = (int)s.Ctrl.ControllerType == 3 ? s.Ctrl.TrackpadAxis.y : s.Ctrl.JoystickAxis.y; }
            catch { }
            if (Mathf.Abs(axis) < 0.15f) return;
            s.Hold.Distance = Mathf.Clamp(s.Hold.Distance + axis * _distanceSpeed.Value * Time.deltaTime, 0.6f, 12f);
        }

        bool IsMountedGun(Collider c)
        {
            if (c == null || _guns.Count == 0) return false;
            HVRGunBase gun = null;
            try { gun = c.GetComponentInParent<HVRGunBase>(); } catch { return false; }
            if (gun == null) return false;
            foreach (var m in _guns) if (m != null && m.Gun == gun) return true;
            return false;
        }

        /// <summary>Soft lock-on: a thick sphere along the aim ray finds small limbs the thin ray misses.</summary>
        bool FindTarget(Vector3 origin, Vector3 dir, float range, out RaycastHit best)
        {
            best = default(RaycastHit);
            float bestScore = float.MaxValue;
            var hits = Physics.SphereCastAll(origin, 0.45f, dir, range, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null) return false;
            foreach (var h in hits)
            {
                if (h.collider == null || IsPlayer(h.collider)) continue;
                if (IsMountedGun(h.collider)) continue; // не цепляем уже закреплённые стволы
                if (h.collider.gameObject.layer == 10) continue; // Terrain
                Vector3 to = h.point - origin;
                float along = Vector3.Dot(to, dir);
                if (along < 0.05f) continue;
                float radial = (to - dir * along).magnitude;
                float score = radial + along * 0.002f;
                if (h.collider.GetComponentInParent<StickHealth>() != null) score -= 0.15f;
                if (score < bestScore) { bestScore = score; best = h; }
            }
            return best.collider != null;
        }

        bool TryGrab(HandState s)
        {
            // Оружие часто прямо в руке — возьмём его и если луч пальца в него не попал.
            try
            {
                HVRGunBase nearGun = null;
                float nearD = float.MaxValue;
                var nearCols = Physics.OverlapSphere(s.AimOrigin, 0.7f, ~0, QueryTriggerInteraction.Ignore);
                if (nearCols != null)
                    foreach (var c in nearCols)
                    {
                        if (c == null || IsPlayer(c) || IsMountedGun(c)) continue;
                        HVRGunBase g = c.GetComponentInParent<HVRGunBase>();
                        if (g == null) continue;
                        float d = (g.transform.position - s.AimOrigin).sqrMagnitude;
                        if (d < nearD) { nearD = d; nearGun = g; }
                    }
                if (nearGun != null) { MountGun(nearGun); return true; }
            }
            catch { }

            RaycastHit hit;
            if (!FindTarget(s.AimOrigin, s.AimDir, Mathf.Max(4f, _range.Value), out hit)) return false;
            Collider col = hit.collider;
            if (col == null || IsPlayer(col)) return false;

            // Оружие не тянем пружиной — ставим перед игроком и даём бесконечные патроны.
            HVRGunBase gun = null;
            try { gun = col.GetComponentInParent<HVRGunBase>(); } catch { }
            if (gun != null) { MountGun(gun); return true; }

            StickHealth enemy = col.GetComponentInParent<StickHealth>();
            bool dead = false;
            if (enemy != null)
                try { dead = enemy.isDead; } catch { dead = true; }
            // Труп — тоже регдол: тянем и бросаем все его части, но баланс ему не нужен.

            Rigidbody rb = col.attachedRigidbody;
            Vector3 grabPoint = hit.point;
            Vector3 beamPoint = hit.point;
            if (enemy != null)
            {
                float best = float.MaxValue;
                var parts = enemy.GetComponentsInChildren<Rigidbody>(true);
                if (parts != null)
                    foreach (var part in parts)
                    {
                        if (part == null || part.isKinematic) continue;
                        Vector3 to = part.worldCenterOfMass - s.AimOrigin;
                        float along = Mathf.Clamp(Vector3.Dot(to, s.AimDir), 0f, Mathf.Max(4f, _range.Value));
                        float d = (to - s.AimDir * along).magnitude;
                        if (d < best)
                        {
                            best = d;
                            rb = part;
                            grabPoint = s.AimOrigin + s.AimDir * along;
                            beamPoint = part.worldCenterOfMass; // луч идёт в саму конечность, не в воздух рядом
                        }
                    }
            }
            if (rb == null || rb.isKinematic) return false;

            Hold h = s.Hold;
            h.Active = true;
            h.Enemy = enemy;
            h.Dead = dead;
            h.Body = rb;
            h.PointLocal = rb.transform.InverseTransformPoint(grabPoint);
            h.BeamLocal = rb.transform.InverseTransformPoint(beamPoint);
            h.Distance = _distance.Value;
            h.WasBalanced = false;
            s.NextThrow = Time.time + 0.3f;

            if (enemy != null && !dead)
            {
                try { h.WasBalanced = enemy.isBalanced; } catch { }
                try
                {
                    var drive = enemy.pelvisJoint.xDrive;
                    h.PelvisSpring = drive.positionSpring;
                    h.PelvisDamper = drive.positionDamper;
                }
                catch { h.PelvisSpring = 0f; h.PelvisDamper = 0f; }
                try { enemy.isBalanced = false; } catch { }
                try { enemy.IsBeingHeld(true); } catch { }
                try { enemy.ForceUnbalance(false); } catch { }
                SuppressBalance(enemy);
            }

            Log("захват " + (enemy != null ? enemy.gameObject.name : col.name) +
                ", часть=" + rb.name + ", точка=" + grabPoint);
            s.Fx.Burst();
            _emptyBCount = 0;
            return true;
        }

        /// <summary>Пружина: сила в сторону точки перед рукой, демпфирование по скорости, гравитация компенсируется.</summary>
        void ApplyForces(HandState s)
        {
            Hold h = s.Hold;
            if (!h.Active || h.Body == null) return;
            Vector3 holdPoint = s.AimOrigin + s.AimDir * h.Distance;
            float gain = Mathf.Max(30f, _gain.Value);
            float response = Mathf.Clamp(_response.Value, 0.015f, 0.04f);
            float maxAccel = Mathf.Max(600f, _maxAccel.Value);
            float comp = Mathf.Clamp01(_gravityComp.Value) * Mathf.Abs(Physics.gravity.y);

            Rigidbody rb = h.Body;
            if (h.Enemy != null) SuppressBalance(h.Enemy);
            rb.useGravity = true;
            rb.detectCollisions = true;

            Vector3 grabPoint = rb.transform.TransformPoint(h.PointLocal);
            Vec3 accel = Spring.Acceleration(ToVec(holdPoint), ToVec(grabPoint), ToVec(rb.velocity),
                ToVec(s.AimVel), gain, response, maxAccel, comp);
            try { rb.AddForceAtPosition(FromVec(accel) * rb.mass, grabPoint, ForceMode.Force); } catch { }
        }

        static Vec3 ToVec(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
        static Vector3 FromVec(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        void Drop(HandState s, bool standUp = true)
        {
            Hold h = s.Hold;
            if (!h.Active) return;
            StopChoke(s);
            Log("отпустил");
            if (h.Enemy != null && !h.Dead)
            {
                try { h.Enemy.isBalanced = h.WasBalanced; } catch { }
                try { h.Enemy.IsBeingHeld(false); } catch { }
                if (standUp) StandUp(h.Enemy, h.PelvisSpring, h.PelvisDamper);
            }
            h.Active = false;
            h.Enemy = null;
            h.Dead = false;
            h.Body = null;
        }

        /// <summary>Рывок руки отпускает объект с импульсом 14 м/с в том же направлении.</summary>
        void ThrowHeld(HandState s, Vector3 dir)
        {
            Vector3 impulse = dir * 14f;
            Hold h = s.Hold;
            Rigidbody rb = h.Body;
            if (rb != null)
                try { rb.AddForce(impulse * rb.mass, ForceMode.Impulse); } catch { }

            StickHealth enemy = h.Enemy;
            if (enemy != null)
            {
                var parts = enemy.GetComponentsInChildren<Rigidbody>(true);
                if (parts != null)
                    foreach (var p in parts)
                    {
                        if (p == null || p.isKinematic || p == rb) continue;
                        try { p.AddForce(impulse * p.mass, ForceMode.Impulse); } catch { }
                    }
                if (!h.Dead)
                    _flung.Add(new Flung
                    {
                        Health = enemy,
                        Until = Time.time + 1.2f,
                        Spring = h.PelvisSpring,
                        Damper = h.PelvisDamper
                    });
            }
            Log("бросок " + dir);
            Drop(s, false); // встать должно только после полёта
        }

        /// <summary>Grip во время удержания: душим NPC его же типом урона и звуком.</summary>
        void StartChoke(HandState s)
        {
            if (s.Choke != null) return;
            Hold hold = s.Hold;
            if (!hold.Active || hold.Enemy == null || hold.Dead) return;
            StickHealth target = hold.Enemy;
            bool dead = false;
            try { dead = target.isDead; } catch { return; }
            if (dead) return;

            ChokeState c = new ChokeState { Health = target };
            try { c.WasChoking = target.isChoking; target.isChoking = true; } catch { }
            try
            {
                c.Pelvis = target.pelvisForce;
                if (c.Pelvis != null) { c.PelvisWas = c.Pelvis.enabled; c.Pelvis.enabled = false; }
            }
            catch { }
            float now = Time.time;
            c.NextDamage = now + 0.5f;
            c.NextConvulse = now + 0.7f;
            c.NextBreath = now + 1.3f;
            s.Choke = c;
            Log("удушье " + target.name);
        }

        void TickChoke(HandState s)
        {
            ChokeState c = s.Choke;
            if (c == null) return;
            StickHealth h = c.Health;
            bool dead = false;
            try { dead = h.isDead || h == null; } catch { dead = true; }
            if (dead || !s.Hold.Active || s.Hold.Enemy != h) { StopChoke(s); return; }

            try { if (c.Pelvis != null) c.Pelvis.enabled = false; } catch { }
            float now = Time.time;
            // Во время добивания урон от удушья может убить NPC раньше, чем лопнет голова.
            if (s.KillTarget == null && now >= c.NextDamage)
            {
                c.NextDamage = now + 0.5f;
                try { h.ReceivedGeneralDamage(6f, StickHealth.DamageType.Choking, "neck"); } catch { }
            }
            if (now >= c.NextConvulse)
            {
                c.NextConvulse = now + 0.7f;
                try { h.StartFlailingOrProtecting(); } catch { }
                try { h.ForceUnbalance(false); } catch { }
            }
            if (now >= c.NextBreath)
            {
                c.NextBreath = now + 1.3f;
                try { var voice = h.enemyVoiceManager; if (voice != null) voice.PlayChokingSound(); } catch { }
            }
        }

        void StopChoke(HandState s)
        {
            CancelKill(s);
            ChokeState c = s.Choke;
            if (c == null) return;
            s.Choke = null;
            StickHealth h = c.Health;
            if (h == null) return;
            try { h.isChoking = c.WasChoking; } catch { }
            try { if (c.Pelvis != null) c.Pelvis.enabled = c.PelvisWas; } catch { }
            Log("удушье stop");
        }

        void StartHeadBurst(HandState s)
        {
            StickHealth h = s.Hold.Active ? s.Hold.Enemy : null;
            if (h == null || s.Hold.Dead) return;
            try { if (h.isDead) return; } catch { }
            s.KillTarget = h;
            s.KillAt = Time.time + 4f;
            s.NextScream = Time.time;
            try { h.StartFlailingOrProtecting(); } catch { }
            Scream(h);
            Log("крик: голова лопнёт через 4 с");
        }

        void TickHeadBurst(HandState s)
        {
            StickHealth h = s.KillTarget;
            bool dead = false;
            try { dead = h == null || h.isDead; } catch { dead = true; }
            if (dead || !s.Hold.Active || s.Hold.Enemy != h) { CancelKill(s); return; }
            if (Time.time >= s.KillAt) { BurstHead(h); CancelKill(s); return; }
            if (Time.time >= s.NextScream)
            {
                s.NextScream = Time.time + 0.8f;
                Scream(h);
            }
        }

        static EnemyVoiceManager Voice(StickHealth h)
        {
            EnemyVoiceManager v = null;
            try { v = h.enemyVoiceManager; } catch { }
            if (v == null)
                try { v = h.GetComponentInChildren<EnemyVoiceManager>(true); } catch { }
            return v;
        }

        static void Scream(StickHealth h)
        {
            EnemyVoiceManager v = Voice(h);
            if (v == null) return;
            try { v.PlayMajorHurt(false); return; } catch { }
            try { v.PlayChokingSound(); return; } catch { }
            try { v.PlayHeavyDamageRoamingSound(); } catch { }
        }

        static void ScreamDeath(StickHealth h)
        {
            EnemyVoiceManager v = Voice(h);
            if (v == null) return;
            try { v.PlayDeathSound(EnemyVoiceManager.DeathType.Interrupting); return; } catch { }
            try { v.PlayMajorHurt(true); } catch { }
        }

        void BurstHead(StickHealth h)
        {
            bool broken = false;
            ColliderBridge headBridge = null;
            GameObject headObj = null;
            GameObject jawObj = null;
            Vector3 headPos = h.transform.position;
            ScreamDeath(h);
            try
            {
                var bridges = h.GetComponentsInChildren<ColliderBridge>(true);
                for (int i = 0; i < bridges.Count; i++)
                {
                    var b = bridges[i];
                    if (b == null) continue;
                    string region = b.damageRegion;
                    if (region != null && region.ToLower().Contains("head")) { headBridge = b; headObj = b.gameObject; }
                    else if (region != null && region.ToLower().Contains("jaw")) jawObj = b.gameObject;
                }
                if (headObj == null)
                {
                    var t = h.transform.Find("Head");
                    if (t != null) headObj = t.gameObject;
                }
            }
            catch { }
            try
            {
                if (headObj != null) FracturePart(headObj);
                if (jawObj != null) FracturePart(jawObj);
            }
            catch { }
            try
            {
                var tree = h.GetComponentInChildren<JointBreakerTreeManager>(true);
                var breakers = tree != null ? tree.jointBreakersHead : null;
                if (breakers != null)
                    for (int i = 0; i < breakers.Count; i++)
                    {
                        var b = breakers[i];
                        if (b == null) continue;
                        b.BreakJoint();
                        broken = true;
                    }
            }
            catch { }
            try { h.BrokeJoint(0, "head", 999f, 0); broken = true; } catch { }
            try
            {
                string region = headBridge != null ? headBridge.damageRegion : "head";
                if (string.IsNullOrEmpty(region)) region = "head";
                h.DismemberDetected(250f, StickHealth.DamageType.Dismember, region, headBridge);
                broken = true;
            }
            catch { }
            try { h.ReceivedGeneralDamage(999f, StickHealth.DamageType.Blunt, "head"); } catch { }
            try { ScatterChunks(headPos); } catch { }
            Log("голова лопнула: " + broken);
        }

        static void FracturePart(GameObject part)
        {
            if (part == null) return;
            var slicer = part.GetComponent<SliceOnInputCustom>();
            if (slicer == null) slicer = part.GetComponentInChildren<SliceOnInputCustom>(true);
            if (slicer == null) slicer = part.GetComponentInParent<SliceOnInputCustom>();
            if (slicer != null) slicer.ForceFracture();
        }

        void ScatterChunks(Vector3 headPos)
        {
            var cols = Physics.OverlapSphere(headPos, 0.45f);
            var pushed = new HashSet<int>();
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < cols.Count; i++)
                {
                    var c = cols[i];
                    if (c == null || IsPlayer(c)) continue;
                    var rb = c.attachedRigidbody;
                    if (rb == null || rb.isKinematic) continue;
                    if (!pushed.Add(rb.GetInstanceID())) continue;
                    string name = rb.name + "/" + c.name;
                    string pname = rb.transform.parent != null ? rb.transform.parent.name : "";
                    if (!(name.Contains("hunk") || name.Contains("Head") || name.Contains("Jaw") || name.Contains("Chunks") ||
                          pname.Contains("hunk") || pname.Contains("Head") || pname.Contains("Jaw") || pname.Contains("Chunks"))) continue;
                    Vector3 radial = (rb.worldCenterOfMass - headPos).normalized;
                    Vector3 dir = (radial * 0.8f + Vector3.up * 0.2f).normalized;
                    rb.AddForce(dir * UnityEngine.Random.Range(3f, 7f), ForceMode.VelocityChange);
                }
            }
        }

        void CancelKill(HandState s)
        {
            s.KillTarget = null;
            s.KillAt = 0f;
            s.WasKill = false;
        }

        /// <summary>Короткий рассбаланс: иначе NPC только качается и не отлетает от толчка.</summary>
        void UnbalanceBriefly(StickHealth h)
        {
            if (h == null) return;
            try { if (h.isDead) return; } catch { }
            float spring = 0f, damper = 0f;
            try
            {
                var drive = h.pelvisJoint.xDrive;
                spring = drive.positionSpring;
                damper = drive.positionDamper;
            }
            catch { }
            try { h.isBalanced = false; } catch { }
            try { h.IsBeingHeld(false); } catch { }
            try { h.ForceUnbalance(false); } catch { }
            SuppressBalance(h);
            _flung.Add(new Flung { Health = h, Until = Time.time + 0.9f, Spring = spring, Damper = damper });
        }

        /// <summary>Возвращаем NPC родную пружину таза и запускаем подъём.</summary>
        void StandUp(StickHealth h, float spring, float damper)
        {
            if (h == null) return;
            try { if (h.isDead) return; } catch { }
            var mb = h.movementBasic;
            try
            {
                if (mb != null)
                {
                    float s = spring > 0f ? spring : mb.cachedPelvisXZSpring;
                    float d = damper > 0f ? damper : mb.cachedPelvisXZDamper;
                    mb.SetPelvisPositionDrive(s, d);
                }
            }
            catch { }
            try { h.isBalanced = false; } catch { }
            try { h.isBalanceSequenceStarted = false; } catch { }
            try { h.isUnBalanceSequenceStarted = false; } catch { }
            try { if (mb != null) mb.StartStandingUp(); } catch { }
        }

        /// <summary>Игра каждый FixedUpdate возвращает тазу пружину равновесия — гасим её, пока держим.</summary>
        void SuppressBalance(StickHealth h)
        {
            if (h == null) return;
            try { if (h.isDead) return; } catch { }
            try { h.isBalanced = false; } catch { }
            try { if (h.movementBasic != null) h.movementBasic.SetPelvisPositionDrive(0f, 0f); } catch { }
        }

        void FindPlayer()
        {
            if (_rig == null)
            {
                var foundHands = UnityEngine.Object.FindObjectsOfType<HVRHandGrabber>();
                if (foundHands != null && foundHands.Length > 0 && foundHands[0] != null)
                {
                    Transform root = foundHands[0].transform;
                    while (root.parent != null) root = root.parent;
                    _rig = root.gameObject;
                    Log("rig from hand: " + _rig.name);
                }
            }
            if (_rig == null)
            {
                _rig = GameObject.Find("Hexa4Rig26.10.23");
                if (_rig == null)
                {
                    var all = UnityEngine.Object.FindObjectsOfType<Transform>();
                    if (all != null)
                        foreach (var t in all)
                        {
                            if (t != null && t.name != null && t.name.StartsWith("Hexa4Rig")) { _rig = t.gameObject; break; }
                        }
                }
                if (_rig != null) Log("rig found: " + _rig.name);
            }
            if (_inputs == null)
            {
                try { if (_rig != null) _inputs = _rig.GetComponentInChildren<HVRHexaBodyInputs>(true); }
                catch (System.Exception e) { LogInputsError("rig lookup: " + e.GetType().Name + " " + e.Message); }
                if (_inputs == null)
                {
                    try
                    {
                        var all = UnityEngine.Object.FindObjectsOfType<HVRHexaBodyInputs>(true);
                        if (all != null && all.Length > 0) _inputs = all[0];
                        else LogInputsError("FindObjectsOfType empty");
                    }
                    catch (System.Exception e) { LogInputsError("global lookup: " + e.GetType().Name + " " + e.Message); }
                }
                if (_inputs != null) Log("HVRHexaBodyInputs found: " + _inputs.gameObject.name);
            }
            if (_right.Ctrl == null && _inputs != null)
                try { _right.Ctrl = _inputs.RightController; } catch { }
            if (_left.Ctrl == null && _inputs != null)
                try { _left.Ctrl = _inputs.LeftController; } catch { }
            if (_right.Ctrl == null || _left.Ctrl == null)
            {
                var controllers = UnityEngine.Object.FindObjectsOfType<HVRController>();
                if (controllers != null)
                    foreach (var c in controllers)
                    {
                        if (c == null) continue;
                        try
                        {
                            if (c.Side == HVRHandSide.Right && _right.Ctrl == null) _right.Ctrl = c;
                            if (c.Side == HVRHandSide.Left && _left.Ctrl == null) _left.Ctrl = c;
                        }
                        catch { }
                    }
            }
            if (_rig != null)
            {
                try
                {
                    Transform hand = _rig.transform.Find("Physics RightHand");
                    if (hand != null) _right.Grab = hand.GetComponent<HVRHandGrabber>();
                    hand = _rig.transform.Find("Physics LeftHand");
                    if (hand != null) _left.Grab = hand.GetComponent<HVRHandGrabber>();
                }
                catch { }
            }
            if (_right.Grab == null && _left.Grab == null)
            {
                var hands = UnityEngine.Object.FindObjectsOfType<HVRHandGrabber>();
                if (hands != null && hands.Length > 0) _right.Grab = hands[0];
            }
            if (_cam == null) _cam = Camera.main;
        }

        bool IsPlayer(Collider col)
        {
            Transform t = col.transform;
            while (t != null)
            {
                string n = t.name;
                if (n != null && (n.StartsWith("Player") || n.StartsWith("Hexa4Rig") || n.StartsWith("Physics "))) return true;
                t = t.parent;
            }
            return false;
        }

        void LogInputsError(string s)
        {
            if (_inputsErrorLogged) return;
            _inputsErrorLogged = true;
            Log("INPUTS ERROR: " + s);
        }

        void Log(string s)
        {
            if (_log != null && _log.Value) LoggerInstance.Msg("[Telekinesis] " + s);
        }
    }
}
