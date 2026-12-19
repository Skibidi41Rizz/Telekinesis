# Third-party notices

This mod is released under the MIT license (see `LICENSE`). The following outside work was used.

## SpeedloaderForRevolversAndShotguns

Author: SkIbidiRizTEAM.
Page: https://thunderstore.io/c/brutalistick-vr/p/SkIbidiRizTEAM/SpeedloaderForRevolversAndShotguns/
Source link published on that page: https://github.com/Skibidi41Rizz/SpeedloaderForRevolversAndShotguns (currently returns 404).

Used: the technique for loading round-by-round weapons — find a `RevolverBullet` in a pouch, clone it with
`Object.Instantiate`, enable its colliders, set `canBeLoaded = true`, call `ammo.LoadBullet(bullet, chamberIndex)`,
then remove the clone's `grabbable` / `ammoBagMagazine` components; and clearing fired chambers.

License: no license text could be verified because the published source link is dead. All code used is
credited to the author above. If you are the author and want different terms, please get in touch.

## HeadBreakerMod / HeadBreak

Page: https://thunderstore.io/c/brutalistick-vr/p/SkIbidiRizTEAM/HeadBreak/

Used: the head-burst sequence through `SliceOnInputCustom.ForceFracture()` and `DismemberDetected`.

License: not published on the page; credited to the author.

## MelonLoader / Il2CppInterop

Used as mod loader and interop runtime under their own licenses. Their DLLs are not bundled in this package.
