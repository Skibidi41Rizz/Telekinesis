# Telekinesis — physical telekinesis for BRUTALISTICK VR

Force-based grabbing, throwing and weapon control — objects are pulled with a spring force
(`AddForceAtPosition`), not teleported. Gravity and collisions stay on, so throws carry real momentum.

**Features**

- Grab and release objects with either hand; adjust hold distance with the stick. Sharp hand jerk throws.
- Two-hand jerk pushes everything in front of you; disabled while running/jumping.
- Grab a live NPC and hold **Grip** to choke it. **Grip + Trigger** makes it scream and bursts its head after 4 s.
- Grab one NPC with both hands and pull apart to tear off an arm, leg, head, chest or pelvis — corpses work too.
- Aim an **B** at a firearm to mount it: up to **9** guns hover in front of you, infinite ammo, no reload.
  Revolvers and double-barrels are loaded round-by-round automatically. **Trigger** fires all mounted guns.
- Purple arc/beam FX, signal a grip; everything fades out when the mode is off.

**Controls**

| Input | Action |
|---|---|
| Right stick (click) | Toggle telekinesis on/off |
| **B** (either hand) | Grab / release an object, or mount a firearm; double-tap B on empty space — drop all guns |
| Stick axis | Change hold distance |
| Sharp hand jerk | Throw the held object in the direction of the jerk |
| Both hands, jerk together | Push / lift / pin objects in front of you |
| **Grip** on a held NPC | Choke (12 HP/s) |
| **Grip + Trigger** on a held NPC | Scream, then head burst after 4 s |
| Both hands on one NPC, pull apart | Tear off the grabbed limb (also works on corpses) |
| **Trigger** | Fire all mounted guns |

**Управление (RU)**: правый стик — режим; B — захват/отпускание или монтаж оружия (двойной B по пустому месту — выбросить все стволы);
стик — дистанция; рывок рукой — бросок; рывок двумя руками — толчок; Grip — удушье; Grip+Trigger — крик и разрыв головы;
две руки на одном NPC и разведение в стороны — отрыв конечности; Trigger — стрельба из закреплённых стволов.

**Requirements**: BRUTALISTICK VR (Steam), MelonLoader 0.7.3 (.NET 6). No other mods required.

**Install**: put `Telekinesis.dll` in `<GameDir>\Mods\` (root of the game, not `MelonLoader\Mods`).
With Thunderstore Mod Manager the DLL is placed automatically. Config: `UserData\MelonPreferences.cfg`, section `[Telekinesis]`.
Log: `MelonLoader\Latest.log`. Single-player only.

**Source and license**: https://github.com/Skibidi41Rizz/Telekinesis — MIT (see `LICENSE`).

**Credits / third-party code**

- Reloading logic for revolvers and break-action shotguns (cloning `RevolverBullet` from a pouch and calling
  `LoadBullet`) follows `SpeedloaderForRevolversAndShotguns` by SkIbidiRizTEAM:
  https://github.com/Skibidi41Rizz/SpeedloaderForRevolversAndShotguns — the GitHub link on its
  Thunderstore page is currently dead, so no license text could be verified; credited to its author.
- The head-burst sequence (`SliceOnInputCustom.ForceFracture()` / `DismemberDetected`) follows the
  `HeadBreakerMod` source: https://thunderstore.io/c/brutalistick-vr/p/SkIbidiRizTEAM/HeadBreak/ .
- MelonLoader and Il2CppInterop are used under their own licenses; none of their files are bundled.

**AI disclosure**: built with OpenCode AI assistance (Hy4 flash Free). No game files or extracted assets are included.
