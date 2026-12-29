# Crucible Restoration | Quick install

[简体中文](INSTALL-QUICK.zh-CN.md) · [Back to README](README.md)

## 1 · Verify your Open Beta Build ID

This mod targets **No Rest for the Wicked Open Beta** (x64, Unity `6000.3.x`). The project baseline is Steam Build `27653031`. For the retail Steam public build (`22928553`), use [Wicked Unbound](https://github.com/Venompool888/wicked-unbound) instead.

> **Isolate your Open Beta folder and saves** from your retail installation and keep a manual backup before playing.

In Steam Library, right-click the Open Beta game → **Properties → Installed Files** and check the **Build ID**. The built-in audio guard checks for matching Build `27657695` game and audio modules and stays off if they differ. Other Open Beta updates may affect compatibility.

## 2 · Install MelonLoader

1. **Close the game.** In your Steam Library, right-click *No Rest for the Wicked* and select **Manage → Browse local files**. Confirm that this is the Open Beta folder containing `NoRestForTheWicked.exe`.
2. Install **MelonLoader 0.7.x (x64)** in that folder. If it is already installed, keep it.
3. Look for `Mods` and `Plugins` alongside the EXE. Create either folder if it is missing.

## 3 · Install both DLLs

Download **both DLLs** from the **Assets** section of [Crucible Restoration v2.0.0](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0). Keep the game closed while copying them. [View the illustrated guide](docs/images/Crucible-Restoration-v2.0.0-GitHub-EN.png).

| Download | Purpose | Destination |
| --- | --- | --- |
| [`CrucibleRestoration.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/CrucibleRestoration.dll) | Trial mod | `Mods\CrucibleRestoration.dll` |
| [`OpenBetaInteropFix.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll) | Open Beta startup fix | `Plugins\OpenBetaInteropFix.dll` |

**Upgrading?** Keep `Plugins\OpenBetaInteropFix.dll` and replace only `Mods\CrucibleRestoration.dll`. If the startup fix is missing, install it now. Move any old `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods`. You can keep your preferences.

## 4 · Verify both DLLs

Launch from Steam and wait for the main menu. On first launch, MelonLoader may take several minutes to generate `MelonLoader/Il2CppAssemblies/`. Open `MelonLoader/Latest.log` and look for these entries.

- **Startup fix** — `OpenBetaInteropFix v1.0.0`
- **Trial mod** — `Build: 2.0.0 | 1a95a8f` under Crucible Restoration
- **Built-in Darak encounter** — `UseUnbound=True` on the `[Darak] Built-in` line

If either DLL is missing from the log, close the game and check its folder against the table above. If you see `Standalone DarakDualBoss detected`, move `DarakDualBoss.dll` out of `Mods` with the game closed and restart. No configuration changes are required.

## 5 · Enter the Crucible

To start, finish *Sacrament*, speak to Elsa in the marketplace and follow [*Spoken & Unspoken*](docs/spoken-and-unspoken.md) through Orum’s Masonry to the Atrium. Talk to Elsa, open the Blood Door and activate the Whisper. Once the statues appear, talk to Elsa again to unlock the Echo Trial and Boss Rush. Trials 3 and 4 stay locked.

## Multiplayer

- Every player needs both DLLs. Use the **same `CrucibleRestoration.dll` build** across the shared realm.
- Compare `Build:` across players. After everyone joins, compare `[coop] parity=` and all four numbers after `darak=blind-v3/`. If they differ or `darak=unavailable` persists, check for old DLLs and review `[Darak]` and `[coop-runtime]` in the log before entering the pool.
- The mod excludes matchmaking and instanced realms. Shared realms keep native Trial 1 enemy HP and damage. The [Boss Rush finale](docs/boss-rush.md) uses the same stat changes solo and in co-op.

## Backup, uninstall, or roll back

1. **Exit the game** and copy your Open Beta save data outside the game and save folders before making changes.
2. To remove the trial mod, move `Mods\CrucibleRestoration.dll` outside the game folder. Keep `Plugins\OpenBetaInteropFix.dll` if other mods still need it. To remove the startup fix as well, move that file out separately.
3. When rolling back to another build, replace `CrucibleRestoration.dll` and keep only one copy. Remember that removing or rolling back a DLL does not roll back your save.
