# Wicked Eclipse — Crucible Restoration for No Rest for the Wicked Open Beta

[简体中文](README.zh-CN.md) · [Quick install](INSTALL-QUICK.md) · [Downloads (Releases)](https://github.com/Venompool888/wicked-eclipse/releases) · [Changelog](CHANGELOG.md) · [Wicked Unbound (Retail Build 22928553)](https://github.com/Venompool888/wicked-unbound)

Unofficial MelonLoader mod restoring the **Crucible** experience in the limited-time **No Rest for the Wicked Open Beta (Build 27653031)**: the *Spoken & Unspoken* story entrance, 142 restored 12-language subtitles with voice, Trial 1 (Echo Trial), Trial 2 (Boss Rush), shared-realm co-op, and Echo/boon recovery — all packaged in a single zero-config DLL.

> **Supported build**: **No Rest for the Wicked Open Beta (Steam Build 27653031, x64, Unity `6000.3.x`)** with **MelonLoader `0.7.x`**.
> The Open Beta is a limited-time test window (scheduled to close after **January 11**). For the retail Steam public build (**Build 22928553**), see [Wicked Unbound](https://github.com/Venompool888/wicked-unbound).

## Contents

1. [Download & quick install](#download--quick-install)
2. [What Crucible Restoration v1.0.0 restores](#what-crucible-restoration-v100-restores)
3. [Zero-config design](#zero-config-design)
4. [Upgrading from EchoTrialRestoration](#upgrading-from-echotrialrestoration)
5. [Multiplayer](#multiplayer)
6. [Building from source](#building-from-source)
7. [Documentation](#documentation)
8. [License & disclaimer](#license--disclaimer)

## Download & quick install

Download **`CrucibleRestoration.dll`** from **[GitHub Releases](https://github.com/Venompool888/wicked-eclipse/releases)** and follow the **[Quick install guide](INSTALL-QUICK.md)** ([中文](INSTALL-QUICK.zh-CN.md)).

1. Keep your Open Beta game folder and saves isolated from retail.
2. Install **MelonLoader `0.7.x`** into the Open Beta game directory and launch once so `Il2CppAssemblies` is generated.
3. Exit the game, delete any old `Mods\EchoTrialRestoration.dll`, and copy `CrucibleRestoration.dll` into `Mods\`.
4. Launch the game — no configuration edits required.

## What Crucible Restoration v1.0.0 restores

- ***Spoken & Unspoken* story entrance & Atrium restoration** ([guide](docs/spoken-and-unspoken.md))
  - Restores the full story sequence when the stripped `All Roads Lead` prerequisite is absent: Elsa marketplace meeting, guard Montain admission, Orum's Masonry outer door, and the interior floor fissure leading into the Crucible Atrium.
  - Performs no save, quest, or coordinate writes; shared-realm quest progress persists natively for all players.
- **142 restored 12-language subtitles & voice** ([details](docs/spoken-and-unspoken.md))
  - **7 Elsa marketplace lines**: 3 native `Voice.pck` recordings paired with restored official subtitles, plus 4 stripped slots restored with official subtitles and existing Elsa voice events.
  - **135 Crucible & cutscene subtitles** (`src/CrucibleRestoration/Resources/crucible_subtitles.json`): 114 Elsa, 15 Roan, and 6 Seneschal lines across 12 official languages (`en`, `fr`, `it`, `de`, `es`, `pt_br`, `zh_tw`, `zh_cn`, `ko`, `ru`, `ja`, `pl`; Turkish falls back to English via native lookup). Compatible with `nrfw_zh` community translations and preserves native audio timing and skip handling.
- **Trial 1 (Echo Trial) restoration** ([details](docs/echo-recovery.md))
  - Re-enables legacy in-realm pool entry, the Blood Door, and the Seneschal Shop once story steps permit.
  - Direct altar blood sacrifice (baseline Offering Level 1, skips the offering-item selection UI).
  - Restores food quick-slot & wheel healing while disabling Trace heal.
  - Disables Floor 2 / 4 / 6 / 8 purple debuff card choices while keeping Floor 10 reward chests, and disables the mid-run Seneschal room.
  - Coalesces modifier overflow around the 81-modifier limit to avoid crashes.
  - Stocks the 4-tier offering vendor offline (quantity 5; disabled in shared realms so native payment rules apply).
  - Scales offline Trial 1 regular enemy and boss max HP & outgoing damage to **75%**.
- **Trial 2 (Boss Rush)** ([guide](docs/boss-rush.md))
  - Unlocks the 7-boss sequence (**Warrick → Plagued Warrick → Darak → Plagued Darak → Riven Twins → Spider Horse Knight → Broken Vow**) followed by the reward chest room. (Trial 3 and Trial 4 remain locked.)
  - Fixes Warrick Phase 2 fixed-point leap landing and Broken Vow boss HUD binding/naming.
- **Shared-realm co-op & Echo recovery** ([guide](docs/echo-recovery.md))
  - Shared-realm multiplayer is enabled out of the box; matchmaking and instanced realms remain safely gated, and shared realms **always** use native enemy HP & damage.
  - Repeated co-op pool re-entry while a teammate survives inside the trial.
  - Echo Knight abyss-fall ledge rescue back onto the last safe ledge.
  - Golden **Echo Bag** drop on death (owner-only pickup after re-entering the same floor) and **Echo Boon** + stack recovery on pool re-entry.
  - Deterministic `[coop] parity=` config hash logging on realm entry for peer verification.

## Zero-config design

Starting with **`1.0.0`**, `CrucibleRestoration` has **zero `MelonPreferences.cfg` entries**:

- Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section to `UserData/MelonPreferences.cfg`.
- Stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries left over from earlier builds are completely ignored.
- All release defaults are built in and immutable, so players need no manual tuning and co-op peers cannot drift on settings.
- Background local diagnostic recording (`CoopDiagnostics` / `DiagnosticLogging`) is disabled in release builds; standard tags (`[boss-room]`, `[boss-level]`, `[boss-leap]`, `[boss-hud]`, `[coop]`) still appear in the normal MelonLoader log.

## Upgrading from EchoTrialRestoration

Earlier builds were named `EchoTrialRestoration.dll`. When upgrading to `CrucibleRestoration v1.0.0`:

1. Close the game.
2. **Delete `Mods\EchoTrialRestoration.dll`** to prevent double-loading conflicts.
3. Place `CrucibleRestoration.dll` into `Mods\`.
4. Old `[EchoTrialRestoration]` entries in `MelonPreferences.cfg` are safely ignored and can be left alone or removed manually.

## Multiplayer

- Every player in a shared realm must install the **same `CrucibleRestoration.dll` build**. Compare the `Build:` and `[coop] parity=` lines in each MelonLoader startup log.
- Matchmaking and instanced realms are intentionally gated out.
- Shared realms always enforce native enemy HP & damage and disable offline-only vendor offering restocks.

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

Output DLL: `src/CrucibleRestoration/bin/Release/CrucibleRestoration.dll`.

## Documentation

| Document | Topic |
| --- | --- |
| [Quick install](INSTALL-QUICK.md) ([中文](INSTALL-QUICK.zh-CN.md)) | Build ID check, MelonLoader setup, upgrade warning, backup & rollback |
| [Spoken & Unspoken](docs/spoken-and-unspoken.md) | Story route, marketplace dialogue, 135 Crucible/cutscene subtitles, Atrium nodes |
| [Trial 2 Boss Rush](docs/boss-rush.md) | 7-boss room table, co-op acceptance checks, log tags |
| [Echo recovery & enemy scaling](docs/echo-recovery.md) | Golden Echo Bag, abyss-fall rescue, boon recovery, offline vs shared-realm scaling |
| [Changelog](CHANGELOG.md) | Release notes for `1.0.0` |

## License & disclaimer

This is an **unofficial community project** and is not affiliated with or endorsed by Moon Studios.

- Source code, project files, tests, and build scripts are licensed under the MIT License — see [LICENSE](LICENSE) and [LICENSE-CODE.md](LICENSE-CODE.md).
- Localized official game dialogue text in `src/CrucibleRestoration/Resources/crucible_subtitles.json` belongs to its respective copyright holders and is **excluded** from the MIT code license.
