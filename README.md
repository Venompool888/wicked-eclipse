# Wicked Eclipse — Crucible Restoration for No Rest for the Wicked Open Beta

[简体中文](README.zh-CN.md) · [Quick install](INSTALL-QUICK.md) · [Downloads (Releases)](https://github.com/Venompool888/wicked-eclipse/releases) · [Changelog](CHANGELOG.md) · [Wicked Unbound (Retail Build 22928553)](https://github.com/Venompool888/wicked-unbound)

**Crucible Restoration v2.0.0** brings the Echo Trial, a seven-fight Boss Rush and Darak’s two-part second phase to the limited-time *No Rest for the Wicked* Open Beta. It restores the *Spoken & Unspoken* entrance quest, dialogue and co-op recovery. The same installation supports solo play and shared realms.

> The **project baseline** is **No Rest for the Wicked Open Beta (Steam Build 27653031, x64, Unity `6000.3.x`)** with **MelonLoader `0.7.x`**.
> The Open Beta is a limited-time test window (scheduled to close after **January 11**). For the retail Steam public build (**Build 22928553**), see [Wicked Unbound](https://github.com/Venompool888/wicked-unbound).

## Contents

1. [Download & quick install](#download--quick-install)
2. [What Crucible Restoration v2.0.0 restores](#what-crucible-restoration-v200-restores)
3. [Zero-config design](#zero-config-design)
4. [Upgrading to v2.0.0](#upgrading-to-v200)
5. [Multiplayer](#multiplayer)
6. [Building from source](#building-from-source)
7. [Documentation](#documentation)
8. [License & disclaimer](#license--disclaimer)

## Download & quick install

Download **both DLLs** from [v2.0.0 → Assets](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0). Close the game, back up your saves and keep your Open Beta installation separate from retail.

Install **MelonLoader 0.7.x (x64)** in the Open Beta folder containing `NoRestForTheWicked.exe`. Create `Mods` and `Plugins` next to the EXE if missing, then copy each file to its destination.

| Download | Purpose | Destination |
| --- | --- | --- |
| [`CrucibleRestoration.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/CrucibleRestoration.dll) | Trial mod | `Mods\CrucibleRestoration.dll` |
| [`OpenBetaInteropFix.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll) | Open Beta startup fix | `Plugins\OpenBetaInteropFix.dll` |

**[Upgrading to v2.0.0?](#upgrading-to-v200)** Keep the startup fix in `Plugins` and replace only the trial mod in `Mods`.

Launch from Steam. The first launch can take a few minutes. No configuration changes are needed. See [Quick install](INSTALL-QUICK.md) for log checks and the route to the trials.

![Crucible Restoration v2.0.0 installation guide showing both DLL locations, startup checks and the route to the Echo Trial and Boss Rush](docs/images/Crucible-Restoration-v2.0.0-GitHub-EN.png)

## What Crucible Restoration v2.0.0 restores

- ***Spoken & Unspoken* story entrance & Atrium restoration** ([guide](docs/spoken-and-unspoken.md))
  - Restores the full story sequence when the stripped `All Roads Lead` prerequisite is absent: Elsa marketplace meeting, guard Montain admission, Orum's Masonry outer door, and the interior floor fissure leading into the Crucible Atrium.
  - Elsa can also appear after late-game story progression. The game saves shared-realm quest progress normally.
- **142 restored 12-language subtitles & voice** ([details](docs/spoken-and-unspoken.md))
  - **7 Elsa marketplace lines**: 3 native `Voice.pck` recordings paired with restored official subtitles, plus 4 stripped slots restored with official subtitles and existing Elsa voice events.
  - **135 Crucible & cutscene subtitles** (`src/CrucibleRestoration/Resources/crucible_subtitles.json`): 114 Elsa, 15 Roan, and 6 Seneschal lines across 12 official languages (`en`, `fr`, `it`, `de`, `es`, `pt_br`, `zh_tw`, `zh_cn`, `ko`, `ru`, `ja`, `pl`; Turkish falls back to English via native lookup). Compatible with `nrfw_zh` community translations and preserves native audio timing and skip handling.
- **Trial 1 (Echo Trial) restoration** ([details](docs/echo-recovery.md))
  - Re-enables legacy in-realm pool entry, the Blood Door, and the Seneschal Shop once story steps permit.
  - Direct altar blood sacrifice (baseline Offering Level 1, skips the offering-item selection UI).
  - Restores food quick-slot & wheel healing while disabling Trace heal.
  - Disables Floor 2 / 4 / 6 / 8 purple debuff card choices while keeping Floor 10 reward chests, and disables the mid-run Seneschal room.
  - Stocks the 4-tier offering vendor offline (quantity 5; disabled in shared realms so native payment rules apply).
  - Scales offline Trial 1 regular enemy and boss max HP & outgoing damage to **75%**.
- **Trial 2 (Boss Rush)** ([guide](docs/boss-rush.md))
  - **Warrick → Riven Twins → Sewer Darak → Lost Huntress → Caretaker & Tusk → Echo Knight → Broken Vow & Bulwark → reward room.** Trials 3 and 4 stay locked.
  - The first five fights use their in-game story music. Echo Knight and Broken Vow keep their original trial music.
  - In fight five, defeat both opponents in either order. The Caretaker has 2.75× the usual health and Tusk has 2.25×. These multipliers only apply in Boss Rush.
  - In the finale, Broken Vow’s health, damage and resistance stats are **80% of the on-foot Echo Knight’s** under the same conditions. Bulwark gets its own bars when detached. **Killing Broken Vow ends the fight**, even before the shield detaches. Killing Bulwark first leaves Broken Vow in play.
  - Enemies do not drop Crucible Traces in Boss Rush. Breakable objects can still drop them.
- **Darak’s second phase** ([guide](docs/darak-dual-boss.md))
  - In fight three and the corresponding sewer and plague encounters outside the Crucible, Darak splits into two targets. The upper half joins the fight on landing. **Defeat both halves** to finish the encounter.
  - Solo and co-op share the Unbound moveset with 19 actions for the lower body and nine tactics for the upper half. The two can attack together. Parrying one can stagger the other.
- **Shared-realm co-op & Echo recovery** ([guide](docs/echo-recovery.md))
  - Revive a teammate in the same Boss Rush fight and return to the starting point together after clearing the room.
  - Repeated co-op pool re-entry while a teammate survives inside the trial.
  - Echo Knight abyss-fall ledge rescue back onto the last safe ledge.
  - Golden **Echo Bag** drop on death (owner-only pickup after re-entering the same floor) and **Echo Boon** + stack recovery on pool re-entry.
- **Runtime improvements**
  - Raises the hero modifier limit from 81 to 4,096 when the patch initializes successfully. This helps preserve equipment and trait effects with many active modifiers.
  - On matching Build `27657695` game and audio modules, the audio guard skips invalid playback requests throughout both trials. Some sounds may be absent. If the modules differ, the guard stays off.

## Zero-config design

Starting with **`1.0.0`**, `CrucibleRestoration` has **zero `MelonPreferences.cfg` entries**:

- Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section to `UserData/MelonPreferences.cfg`.
- Stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries left over from earlier builds are completely ignored.
- All settings are built in. Players do not need to edit any files.
- Background local diagnostic recording (`CoopDiagnostics` / `DiagnosticLogging`) is disabled in release builds; standard tags (`[boss-room]`, `[boss-level]`, `[boss-leap]`, `[boss-hud]`, `[coop]`) still appear in the normal MelonLoader log.

## Upgrading to v2.0.0

Close the game. Keep `Plugins\OpenBetaInteropFix.dll` in place and replace `Mods\CrucibleRestoration.dll`. If you only have the mod, [download the startup fix](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll) and place it in `Plugins`.

Move any old `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods`. The standalone Darak mod prevents the built-in encounter from loading. After restarting, follow the [log checks](INSTALL-QUICK.md#4--verify-both-dlls) to confirm that both DLLs loaded.

## Multiplayer

- Every player in a shared realm must install the **same `CrucibleRestoration.dll` build** and have `OpenBetaInteropFix.dll` in `Plugins`. Compare `Build:` in each startup log, then `[coop] parity=` after joining the realm. Check `[coop-runtime]` for the active modifier limit and initialization status if the values differ.
- On the same parity line, compare all four numbers after `darak=blind-v3/`. If they differ or `darak=unavailable` persists after everyone joins, check for a standalone Darak DLL and `[Darak]` errors before entering the pool.
- Matchmaking and instanced realms are intentionally gated out.
- Shared realms use native Trial 1 enemy HP and damage. The offline 75% rule and vendor restocks stay off. Boss Rush uses the same final encounter tuning in solo and co-op, with native party scaling.

## Building from source

Requires the **.NET SDK** matching the project target and your own Open Beta installation with MelonLoader `0.7.x` already initialized once.

1. Populate local references directly from your Open Beta game folder (never symlink or copy `vendor/` from `wicked-unbound` — the builds differ):

   ```powershell
   ./setup-local-refs.ps1 -GameRoot '<OpenBeta game folder>'
   ```

2. Build and test:

   ```powershell
   dotnet build WickedEclipse.sln -c Release
   dotnet test WickedEclipse.sln -c Release --no-build
   ```

The solution builds `src/CrucibleRestoration/bin/Release/CrucibleRestoration.dll`. Get the separate startup plugin from [v2.0.0 → Assets](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0).

## Documentation

| Document | Topic |
| --- | --- |
| [Quick install](INSTALL-QUICK.md) ([中文](INSTALL-QUICK.zh-CN.md)) | Build ID check, MelonLoader setup, upgrade warning, backup & rollback |
| [Spoken & Unspoken](docs/spoken-and-unspoken.md) | Story route, marketplace dialogue, 135 Crucible/cutscene subtitles, Atrium nodes |
| [Trial 2 Boss Rush](docs/boss-rush.md) | Seven fights, reward room, co-op checks and log tags |
| [Darak’s second phase](docs/darak-dual-boss.md) | Combat mechanics and co-op setup |
| [Echo recovery & enemy scaling](docs/echo-recovery.md) | Golden Echo Bag, abyss-fall rescue, boon recovery, offline vs shared-realm scaling |
| [Changelog](CHANGELOG.md) | Release notes for `2.0.0` |

## License & disclaimer

This is an **unofficial community project** and is not affiliated with or endorsed by Moon Studios.

- Source code, project files, tests, and build scripts are licensed under the MIT License — see [LICENSE](LICENSE) and [LICENSE-CODE.md](LICENSE-CODE.md).
- Localized official game dialogue text in `src/CrucibleRestoration/Resources/crucible_subtitles.json` belongs to its respective copyright holders and is **excluded** from the MIT code license.
