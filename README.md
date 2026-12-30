# Stobe's Foundry (Meitou) â€” Source

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V1V52D7I3O)

> **Version 0.49.16 (BETA)**, by PZA. Licence: GNU GPL version 3 or later (`LICENSE`).

A Meitou code mod for Kenshi: **aircraft & helicopters**, **artillery & flak**, **Giant Stobe (Behemoth)**, **walkers**, **loitering drones**, **Scrap Carbine & Scrap Pistols**, **IEDs, car bombs & Tactical IED Vests**, **ballistic missiles & fallout**, and **destructible buildings**.

- **Mod id:** `pza.aircombat`
- **Folder / load-order name:** `PZAStobesFoundry`
- **Requires:** MeitouClient `>=0.49.0`
- **Optional:** [VehicleFramework](https://github.com/deseven/MeitouVehicleFramework) `0.3.2+` (for walkers and bolt-on vehicle weapons)

## Highlights (0.49.x)

- **Flyable Aircraft & Rotorcraft:** SF24 Iron Spider gunship helicopter, SF8 Skimmer jump jet (hover/wing transition), SF51 Old Bonedog, SF4 Blood Spider carrier fighter, Gutterhog, SF16 Beak Thing, Duster, SF17 Leviathan heavy bomber, and more â€” with tilt-coupled heli/hover flight dynamics, braking flare, gust sway, autorotation crash spirals, and `Shift + Enter` anytime exit / mid-air bail-out.
- **Artillery & Air Defence:** Flak guns (with timed & proximity fuses), field guns, howitzers, rocket racks, catapults, trebuchets, and AI gunners.
- **Giant Stobe & Walkers:** Rideable Behemoth with mounted weapons, autonomous kaiju duels, and bolt-on vehicle turrets.
- **Ordnance & Gadgets:** Loitering drones with targeting pod, Scrap Carbine & Scrap Pistols (opt-in in Settings -> Mods), pressure/timer/command IEDs, car bombs, Tactical IED Vest, ballistic missile silos, and destructible structures.
- **Public Mod API (`FoundryApi` v14):** Zero-dependency reflection contract for external mods (including WASD & Controller Support and TimeLight VR aircraft/turret/Stobe integration).

## Repository Layout

This repository holds the GPLv3 Corresponding Source matching the **0.49.16** Steam Workshop / GitHub beta release:

| Folder | What |
| --- | --- |
| `PZAMeitouAirCombat-vehicles` | The mod itself (`mod/`) |
| `PZAMeitouUi` | PZA's shared window/UI code, compiled into the mod |

## Build

Install the .NET SDK, unpack a Meitou release (`>=0.49.0`), then in PowerShell:

```powershell
.\PZAMeitouAirCombat-vehicles\mod\build.ps1 -MeitouDir <unpacked Meitou folder>
```

It stages `mod\out\PZAStobesFoundry\`. See `BUILD.txt` for details.
