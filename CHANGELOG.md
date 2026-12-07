# Changelog

## 1.0.3

- Dirty-flag cache in `_OnUpdate` to avoid per-frame string allocations when generator state has not changed.
- Label `BUG_Reclamation` Incinerator (`fuelMask == 32`) explicitly with `Heat / min` (localized) and widen the right-aligned current value slot (`56`/`72` px) so 5–6 digit rates never overflow left.
- Shift `rateText` left to `-40` when `ShowCurrent = false` and `ShowMax = true` (removes empty gap).
- Format outputs with `CultureInfo.InvariantCulture` and show `"<0.01"` for tiny positive rates `< 0.005`.
- Probe full-load capacity for queued fuel before ignition (`curFuelId == 0 && fuelCount > 0`).
- Add bounds checks for `fuelIncLevel`, `genPool`, and `Language`; use explicit Harmony ID with `OnDestroy()` cleanup and add assembly version metadata (`1.0.3.0`).

## 1.0.2

- The changing current number no longer pushes the "/ min (max ...)" words around: it has its own right-aligned spot.

## 1.0.1

- Added a link to the GitHub source repository.

## 1.0.0

- First release.
- Adds a fuel-per-minute line to the info window of every fuel-burning power plant, GenesisBook plants included.
- Shows the use at the current output and the full-load (max) use.
- Uses the game's own fuel drain formula. Proliferator, antimatter-rod and GenesisBook reactor and planet-focus bonuses are included.
- Settings to show or hide each value.
- English (default), Chinese and Turkish.
