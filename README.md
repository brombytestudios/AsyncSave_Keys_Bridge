# AsyncSave Keys Bridge

> **Unofficial sub mod** by Valheim_Senfdeckel. It is not part of Path of Valheiman or AsyncSave and is not made, supported or endorsed by their authors.

Server-side BepInEx plugin that makes the periodic world saves written by AsyncSave keep the world keys that Path of Valheiman (PoV) stores in the world. AsyncSave saves the running world through its own snapshot and never calls `ZoneSystem.PrepareSave`, which is where PoV attaches its world keys (`pov_worldkeys_v1`). Without this plugin, a world loaded from such a save (for example after a crash or hard shutdown) comes up with no PoV world keys.

## Features

- Harmony postfix on AsyncSave's `AsyncSave.Snapshot.ZoneSnapshot.Capture(ZoneSystem)`.
- In that postfix it calls `ZoneSystem.PrepareSave()` (zone data only, no ZDOs), so every postfix on that method runs, including PoV's. It then copies the resulting global-key copy (`m_tempGlobalKeysSaveClone`) into the snapshot (`GlobalKeys`, `GlobalKeyCount`, and `FilteredKeys` made large enough), the way vanilla `ZoneSystem.Save` would write it.
- Afterwards it restores the temporary copies of `ZoneSystem` (`m_tempGeneratedZonesSaveClone`, `m_tempGlobalKeysSaveClone`, `m_tempLocationsSaveClone`) to their previous values, so a running vanilla save is left untouched.
- Logs one line per save: number of global keys written, number in the game, whether a `pov_worldkeys_v1 ` key is present, and the time taken.
- Fallback: if a target is missing (for example after an AsyncSave or Valheim update with different internals) or something fails, it calls `AsyncSave.Config.Settings.BlockWorldSave()`. AsyncSave's world saving is then off for that session and Valheim saves the vanilla way, with keys. A warning is logged. If that is not possible either, an error is logged with the config workaround (`[2 - World Save] Enabled = false` in the AsyncSave config).
- Uses reflection only; it does not reference the AsyncSave or PoV assemblies.

## Requirements

- Valheim dedicated server (or the host of a hosted game) with BepInEx.
- AsyncSave (`MidnightsFX.AsyncSave`) as a soft dependency. Without it the plugin does nothing. The code was written against AsyncSave 0.8.0.
- Path of Valheiman is not a dependency; the plugin works for everything `ZoneSystem.PrepareSave` adds, and also checks whether a PoV world key is present for its log line.

## Installation

Put the DLL into `BepInEx/plugins/Senfdeckel-AsyncSaveKeysBridge/`.

Server only. Players do not need it.

## Configuration

`BepInEx/config/senfdeckel.asyncsavekeysbridge.cfg` (descriptions in the file are in German):

| Section | Setting | Default | Meaning |
|---|---|---|---|
| General | Enabled | true | On: PoV's world keys (and everything else from `ZoneSystem.PrepareSave`) also go into AsyncSave's periodic world saves. Off: the plugin does nothing |

## Status

- Offline: all patch targets checked in the AsyncSave and Valheim assemblies; `Capture` runs before the snapshot is marked ready, and AsyncSave's writer reads exactly the fields the plugin sets.
- Reproduced the problem on a local test copy of a dedicated server: a periodic AsyncSave save had no `pov_worldkeys_v1`, while the save at a clean shutdown had it.
- Tested on local copies of a dedicated server with no players connected, under PoV 7.0.2 and 7.2.1:
  - The plugin loaded and the log line "PoV-Weltschluessel ja" appeared for periodic saves, taking about 10 to 12 ms.
  - A periodic save, copied while the server was running, contained `pov_worldkeys_v1` (1,273 keys under PoV 7.0.2, 1,274 under 7.2.1) and the same 23 global keys as the save written at a clean shutdown.
  - No warning or error from the plugin or AsyncSave.
- Not tested: with connected players, on a hosted (Linux) server, an actual crash or hard shutdown, and the fallback path (`BlockWorldSave`) in a running server.
- After any AsyncSave or Valheim update, check that the log line reports PoV world keys after the first periodic save.

## Credits

- AsyncSave (GUID `MidnightsFX.AsyncSave`) by MidnightsFX.
- Path of Valheiman by treextr.

This is an unofficial fix. It ships no code of AsyncSave or Path of Valheiman and hooks into them at runtime only.

## Building

C# 5, compiled with `csc` from .NET Framework 4 by the `Build-*.ps1` script in this repository. The script expects a
local Valheim dedicated server with BepInEx (and Path of Valheiman where needed) in a `server` folder next to the
`Tools` folder this project came from; adjust the paths to build elsewhere. Offline tests, where present, are in `test/`.

## License

All rights reserved. The source is published for reading and reference; no permission is granted to copy, modify or
redistribute it. See `LICENSE`.
