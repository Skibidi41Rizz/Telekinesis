using System;
using UnityEngine;

namespace Telekinesis
{
    /// <summary>
    /// Визуал телекинеза: светящиеся дуги вокруг руки, изогнутый луч до цели и
    /// бегущие по лучу фиолетовые штрихи. Без ParticleSystem — только LineRenderer.
    /// </summary>
    internal sealed class Fx
    {
        static readonly Color Purple = new Color(0.62f, 0.25f, 1f, 1f);
        const int Orbits = 4;
        const int OrbitPoints = 24;
        const int BeamPoints = 16;
        const int FlowCount = 3;
        const int FlowPoints = 5;

        GameObject _go;
        readonly LineRenderer[] _orbs = new LineRenderer[Orbits];
        LineRenderer _beam;
        readonly LineRenderer[] _flow = new LineRenderer[FlowCount];
        Transform _hand;
        Material _mat;

        float _phase;
        float _flowPhase;
        float _fade;
        float _burstUntil;
        Vector3 _prevFrom, _prevTo;
        bool _hasPrev;
        Vector3 _handPos, _smoothTo, _smoothBend, _handVel, _targetVel;
        Quaternion _handRot = Quaternion.identity;
        bool _hasHandPose;

        public void Ensure(Transform hand)
        {
            if (hand == null) return;
            if (_go != null && _hand == hand) return;
            if (_go != null)
            {
                // Старый GO мог остаться на другой руке — удаляем, иначе эффект висит в воздухе.
                SetVisible(false);
                try { UnityEngine.Object.Destroy(_go); } catch { }
                _go = null;
                _beam = null;
                for (int i = 0; i < Orbits; i++) _orbs[i] = null;
                for (int i = 0; i < FlowCount; i++) _flow[i] = null;
                _hasHandPose = false;
                _fade = 0f;
                _hasPrev = false;
            }
            _hand = hand;

            _go = new GameObject("Telekinesis FX");
            _go.transform.SetParent(hand, false);
            _mat = MakeMaterial();

            for (int i = 0; i < Orbits; i++)
                _orbs[i] = MakeLine("Orbit " + i, OrbitPoints, 0.010f, 0.005f);
            _beam = MakeLine("Beam", BeamPoints, 0.018f, 0.008f);
            for (int i = 0; i < FlowCount; i++)
                _flow[i] = MakeLine("Flow " + i, FlowPoints, 0.026f, 0.006f);
        }

        LineRenderer MakeLine(string name, int points, float startWidth, float endWidth)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(_go.transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = points;
            line.startWidth = startWidth;
            line.endWidth = endWidth;
            if (_mat != null) line.material = _mat;
            line.enabled = false;
            return line;
        }

        static Material MakeMaterial()
        {
            string[] names = {
                "Legacy Shaders/Particles/Additive",
                "Mobile/Particles/Additive",
                "Universal Render Pipeline/Particles/Unlit",
                "Sprites/Default"
            };
            foreach (string name in names)
            {
                Shader shader = Shader.Find(name);
                if (shader == null) continue;
                Material m = new Material(shader);
                try { m.SetColor("_TintColor", Purple); } catch (Exception) { }
                try { m.SetColor("_BaseColor", Purple); } catch (Exception) { }
                try { m.color = Purple; } catch (Exception) { }
                return m;
            }
            return null;
        }

        /// <summary>Поза кисти из HVR — дуги должны быть привязаны к ладони, а не к корню рига.</summary>
        public void SetHand(Vector3 pos, Quaternion rot)
        {
            _handPos = pos;
            _handRot = rot;
            _hasHandPose = true;
        }

        public void Burst()
        {
            _burstUntil = Time.time + 0.35f;
        }

        public void Reset()
        {
            SetVisible(false);
            _fade = 0f;
            _hasPrev = false;
            _hasHandPose = false;
        }

        public void Update(bool mode, bool holding, Vector3 from, Vector3 to)
        {
            if (_beam == null) return;

            float target = mode ? 1f : 0f;
            float step = Time.deltaTime * (target > 0f ? 7f : 5f);
            _fade += Mathf.Clamp(target - _fade, -step, step);
            if (_fade <= 0.002f)
            {
                // Иначе линии с почти нулевой альфой остаются висеть в воздухе.
                SetVisible(false);
                _hasPrev = false;
                return;
            }

            float bright = Time.time < _burstUntil ? 1.4f : 1f;
            float alpha = Mathf.Clamp01(_fade) * bright;
            Vector3 handPos = _hasHandPose ? _handPos : (_hand != null ? _hand.position : from);
            Quaternion handRot = _hasHandPose ? _handRot : (_hand != null ? _hand.rotation : Quaternion.identity);

            UpdateOrbits(handPos, handRot, holding, alpha);

            // Луч может получить некорректную точку (часть исчезла / улетела) — прячем,
            // вместо того чтобы рисовать линию в угол карты.
            float len = (to - from).magnitude;
            bool valid = holding && len > 0.05f && len < 40f &&
                         !float.IsNaN(to.x) && !float.IsNaN(to.y) && !float.IsNaN(to.z);

            if (valid)
            {
                float dt = Mathf.Max(0.01f, Time.deltaTime);
                if (!_hasPrev)
                {
                    _smoothTo = to;
                    _prevFrom = from;
                    _prevTo = to;
                    _hasPrev = true;
                }
                // Сглаживаем и скорость, и саму цель: сырые дельты дают дёрганый луч.
                float kFast = Mathf.Clamp01(dt * 10f);
                Vector3 rawHandVel = (from - _prevFrom) / dt;
                Vector3 rawTargetVel = (to - _prevTo) / dt;
                _handVel = Vector3.Lerp(_handVel, rawHandVel, kFast);
                _targetVel = Vector3.Lerp(_targetVel, rawTargetVel, kFast);
                _smoothTo = Vector3.Lerp(_smoothTo, to, kFast);

                Vector3 dir = (_smoothTo - from).normalized;
                Vector3 rel = _targetVel - _handVel;
                Vector3 rawBend = rel - dir * Vector3.Dot(rel, dir);
                rawBend = Vector3.ClampMagnitude(rawBend, 6f) * 0.06f;
                rawBend += Vector3.down * 0.025f; // небольшое провисание
                _smoothBend = Vector3.Lerp(_smoothBend, rawBend, Mathf.Clamp01(dt * 5f));

                _prevFrom = from;
                _prevTo = to;

                UpdateBeam(from, _smoothTo, _smoothBend, alpha);
                UpdateFlow(from, _smoothTo, _smoothBend, alpha);
            }
            else
            {
                _beam.enabled = false;
                foreach (var line in _flow) if (line != null) line.enabled = false;
                _hasPrev = false;
            }
        }

        void UpdateOrbits(Vector3 center, Quaternion rot, bool holding, float alpha)
        {
            float radius = 0.115f + (holding ? 0.025f : 0f);
            float speed = holding ? 5.5f : 2.6f;
            _phase += Time.deltaTime * speed;

            for (int orbit = 0; orbit < Orbits; orbit++)
            {
                LineRenderer line = _orbs[orbit];
                if (line == null) continue;
                line.enabled = true;
                line.startColor = new Color(Purple.r, Purple.g, Purple.b, alpha);
                line.endColor = new Color(Purple.r, Purple.g, Purple.b, alpha * 0.12f);
                Quaternion tilt = Quaternion.Euler(orbit * 47f, orbit * 31f, orbit * 19f);
                float r = radius * (1f - orbit * 0.08f);
                for (int j = 0; j < OrbitPoints; j++)
                {
                    float a = _phase + orbit * 1.57f + j * 0.17f;
                    Vector3 local = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r,
                                                Mathf.Sin(a * 0.5f) * r * 0.5f);
                    line.SetPosition(j, center + rot * (tilt * local));
                }
            }
        }

        Vector3 BeamPoint(Vector3 from, Vector3 to, Vector3 bend, float t)
        {
            return Vector3.Lerp(from, to, t) + bend * Mathf.Sin(t * Mathf.PI);
        }

        void UpdateBeam(Vector3 from, Vector3 to, Vector3 bend, float alpha)
        {
            _beam.enabled = true;
            _beam.startColor = new Color(Purple.r, Purple.g, Purple.b, alpha * 0.95f);
            _beam.endColor = new Color(Purple.r, Purple.g, Purple.b, alpha * 0.35f);
            for (int i = 0; i < BeamPoints; i++)
                _beam.SetPosition(i, BeamPoint(from, to, bend, (float)i / (BeamPoints - 1)));
        }

        void UpdateFlow(Vector3 from, Vector3 to, Vector3 bend, float alpha)
        {
            _flowPhase += Time.deltaTime * 1.5f;
            if (_flowPhase > 1f) _flowPhase -= 1f;
            for (int k = 0; k < FlowCount; k++)
            {
                LineRenderer line = _flow[k];
                if (line == null) continue;
                line.enabled = true;
                line.startColor = new Color(1f, 0.85f, 1f, alpha);
                line.endColor = new Color(Purple.r, Purple.g, Purple.b, 0f);
                float head = _flowPhase + (float)k / FlowCount;
                if (head > 1f) head -= 1f;
                for (int j = 0; j < FlowPoints; j++)
                {
                    float t = head - j * 0.035f;
                    if (t < 0f) t = 0f;
                    line.SetPosition(j, BeamPoint(from, to, bend, t));
                }
            }
        }

        void SetVisible(bool visible)
        {
            if (_beam != null) _beam.enabled = false;
            foreach (var line in _orbs) if (line != null) line.enabled = false;
            foreach (var line in _flow) if (line != null) line.enabled = false;
        }
    }
}
