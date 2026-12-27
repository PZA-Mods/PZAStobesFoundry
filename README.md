# Stobe's Foundry (Meitou) - source

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V1V52D7I3O)

> **Version 0.17.42 (BETA)**, by PZA. Licence: GNU GPL version 3 or later (`LICENSE`).

A Meitou code mod: flak, artillery, catapults, rockets, IEDs, car bombs and buildings that fall.
Mod id `pza.aircombat`, folder and load-order name `PZAStobesFoundry`. Needs Meitou `>=0.39.0`;
the walkers and bolt-on vehicle parts also need
[VehicleFramework](https://github.com/deseven/MeitouVehicleFramework) 0.3.2 or newer (optional).

This repository is a snapshot of the source shipped with the 0.17.42 beta, kept for posterity and sharing.
Each folder is one source tree at the commit the release was built from:

| Folder | What |
|---|---|
| `PZAMeitouAirCombat-vehicles` | the mod itself (`mod/`) |
| `PZAMeitouUi` | PZA's shared window code, compiled into the mod |

## Build

Install the .NET SDK, unpack a Meitou release, then in PowerShell:

```
.\PZAMeitouAirCombat-vehicles\mod\build.ps1 -MeitouDir <the unpacked Meitou folder>
```

It stages `mod\out\PZAStobesFoundry\`. See `BUILD.txt`.
