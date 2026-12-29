# Trial 2 Boss Rush Guide

For **Crucible Restoration 2.0.0** on **No Rest for the Wicked Open Beta**. The original route uses Build `27653031` as its baseline. The audio guard has a separate version check.

## Startup & multiplayer

Starting with **1.0.0**, `CrucibleRestoration` removes all `MelonPreferences.cfg` entries and bakes in the release preset:

- Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section to `UserData/MelonPreferences.cfg`.
- Stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries from older versions are completely ignored.
- Legacy pool entry, Trial 1, Trial 2 (Boss Rush), shared-realm co-op, and co-op pool re-entry are all enabled out of the box. Trial 3 and Trial 4 stay locked, and matchmaking / instanced realms remain gated.
- Use the **same DLL build** on every client. Compare `Build:` at startup and `[coop] parity=` on realm entry. Check `[coop-runtime]` for the active hero modifier limit and recovery and entrance status.

> **Upgrading to 2.0.0** — Close the game. Move `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods/`, then replace `Mods/CrucibleRestoration.dll`. The standalone Darak plugin prevents the built-in encounter from loading.

Background local diagnostic recording (`CoopDiagnostics` / `DiagnosticLogging`) is off in the `2.0.0` release build. Standard tags (`[boss-room]`, `[boss-level]`, `[boss-leap]`, `[boss-hud]`) still print to the normal MelonLoader log.

## Room sequence & checks

| Room | Expected encounter | What to check |
| --- | --- | --- |
| 0 | Second statue and pool | One player offers; both can enter. Pool preflight shows `index=0` as valid |
| 1 | Warrick | Second player joins after the fight starts; HP and combat progress persist. Phase 2 fixed leap lands in-arena while normal jump attacks still track |
| 2 | Riven Twins | The twins now follow Warrick. Look for `index=2 nugget=347037536032162506` |
| 3 | [Sewer Darak](darak-dual-boss.md) | Both halves fight after the split. Defeat both to continue |
| 4 | Lost Huntress | The fight changes phase at 60% health |
| 5 | Caretaker & Tusk | Defeat both in either order. Their Boss Rush health multipliers are 2.75× and 2.25× respectively |
| 6 | Echo Knight | Defeat the mounted phase, then the knight on foot. Dismounting alone does not clear the room |
| 7 | Broken Vow & Bulwark | One bar at the start, two when the shield detaches. Defeat Broken Vow to open the reward room |
| 8 | Reward room | Check the three-choice chest, return near the second statue, replay, and switch back to Trial 1 |

Fights one through five use their story encounter music. The final two retain their trial music. Enemies, bosses and summons in Trial 2 no longer drop Crucible Traces. Breakable objects can still drop them.

## The final encounter

Bulwark unfolds when it leaves Broken Vow’s hand. While detached, each opponent has a separate health bar and, if enabled in the game, a stagger bar. The shield bar hides when reattached. Defeating Broken Vow also destroys Bulwark, even if it has never detached. If Bulwark dies first, Broken Vow keeps fighting.

At the same level, difficulty, offering and party size, Broken Vow’s body uses **80% of the on-foot Echo Knight’s stats** for health, damage, poise damage and defense, armor, block resistance, knockback resistance and status buildup threshold. Bulwark keeps its independent tuning.

| Stat | Echo Knight on foot | Broken Vow |
| --- | ---: | ---: |
| Max health multiplier | 14× | 11.2× |
| Damage multiplier | ~3.4× | ~2.72× |
| Extra stagger reduction on Hard | 30% | 24% |

The body also loses its infection resistance penalty. Native party scaling still applies. Attack multipliers, armor and game limits affect the actual HP lost per hit and how many hits cause stagger.

## Co-op

A surviving teammate in the same fight can revive a downed player. After a room clear, a revived player can also hold the return prompt to bring the party back to the starting point. If a player dies, only the returning player travels through the pool while another teammate stays in the run. A full wipe resets the next run to Warrick. Transfers wait for the full active roster. Pool re-entry checks that a teammate is still fighting and the party has not started to leave.

## Log tags & limits

- Check `MelonLoader/Latest.log` for these messages. Background diagnostics remain off by default.
- `[boss-room]` marks room transitions. All seven fights reuse the same arena chunk, re-selecting content per target room index and triggering native chunk reset. `[boss-rebind]` appears only if an arena reload invalidates the clear record.
- `[boss-level]` records enemy level and offering tier after initialization. Compare `index`, `level`, `offering`, and `boss` across peers on the same frame and entity. Non-zero `boss` is the recognized boss room index; `boss=0` may be a summon, phase-transition entity, or unregistered boss. Enemy level follows native party and offering rules.
- `[boss-leap]` reports whether Warrick’s scripted leap was corrected. `[boss-hud]` shows changes in the number of bars. `[broken-vow-hp]` records observed health changes for each opponent.
- `[coop-rescue]` reports revive and return eligibility. `[boss-audio]` shows whether the audio guard is active. It checks for matching Build `27657695` game and audio modules and stays off if they differ. A skipped playback request may leave a sound missing.
- Spawn manifests, target arenas, and native calls must be verified in-game. Offline unit tests cover selection logic, prediction replay, and member ordering, not live network sync, loot contents, collision, or UI appearance.
