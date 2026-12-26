# Trial 2 Boss Rush Guide

Applies to **No Rest for the Wicked Open Beta (Build 27653031)** and **Crucible Restoration 1.0.0** (formerly `EchoTrialRestoration`). The table below lists expected encounters and co-op checks.

## Startup & multiplayer

Starting with **1.0.0**, `CrucibleRestoration` removes all `MelonPreferences.cfg` entries and bakes in the release preset:

- Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section to `UserData/MelonPreferences.cfg`.
- Stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries from older versions are completely ignored.
- Legacy pool entry, Trial 1, Trial 2 (Boss Rush), shared-realm co-op, and co-op pool re-entry are all enabled out of the box. Trial 3 and Trial 4 stay locked, and matchmaking / instanced realms remain gated.
- Peers only need to run the **same DLL build** — compare the `Build:` line in each startup log.

> **Upgrade note**: When upgrading from `EchoTrialRestoration`, delete old `Mods\EchoTrialRestoration.dll` before installing `Mods\CrucibleRestoration.dll` to avoid double-loading conflicts.

Background local diagnostic recording (`CoopDiagnostics` / `DiagnosticLogging`) is off in the `1.0.0` release build. Standard tags (`[boss-room]`, `[boss-level]`, `[boss-leap]`, `[boss-hud]`) still print to the normal MelonLoader log.

## Room sequence & checks

| Room | Expected encounter | What to check |
| --- | --- | --- |
| 0 | Second statue and pool | One player offers; both can enter. Pool preflight shows `index=0` as valid |
| 1 | Warrick | Second player joins after the fight starts; HP and combat progress persist. Phase 2 fixed leap lands in-arena while normal jump attacks still track |
| 2 | Plagued Warrick | Only this boss spawns after reusing the arena; defeating it advances |
| 3 | Darak | Name and health bar display normally |
| 4 | Plagued Darak | Defeating it advances directly to the Riven Twins |
| 5 | Riven Twins | Both twins spawn cleanly (no empty room or Room 4 loop). Check `index=5 nugget=347037536032162506` |
| 6 | Spider Horse Knight | Check mounted, dismounted, and final room clear (no early clear) |
| 7 | Broken Vow | Boss health bar tracks the body with the correct name (not Darak); defeating it opens the reward room |
| 8 | Reward room | Check the three-choice chest, return near the second statue, replay, and switch back to Trial 1 |

Test solo first, then test co-op with different character levels, swapping who makes the offering and varying offering tiers. Try entering the pool together, starting the fight while the second player is entering, and joining mid-fight. With co-op re-entry built in, verify dying mid-boss teleports only the returning player while a teammate survives, and a full wipe resets the next run to Warrick.

## Log tags & limits

- Tags below print directly to the normal MelonLoader log in `1.0.0` release builds (`CoopDiagnostics` is off by default).
- `[boss-room]` marks room transitions. All seven fights reuse the same arena chunk, re-selecting content per target room index and triggering native chunk reset. `[boss-rebind]` appears only if an arena reload invalidates the clear record.
- `[boss-level]` records enemy level and offering tier after initialization. Compare `index`, `level`, `offering`, and `boss` across peers on the same frame and entity. Non-zero `boss` is the recognized boss room index; `boss=0` may be a summon, phase-transition entity, or unregistered boss. Enemy level follows native party and offering rules.
- When Warrick uses the scripted fixed landing, verify `[boss-leap]` shows `repaired=True` and matching landing coordinates on both peers. `[boss-hud]` records local view-layer fixes or errors without mutating simulation stats.
- Spawn manifests, target arenas, and native calls must be verified in-game. Offline unit tests cover selection logic, prediction replay, and member ordering, not live network sync, loot contents, collision, or UI appearance.
