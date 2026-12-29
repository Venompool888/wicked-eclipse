# Crucible Restoration | Quick install

[简体中文](INSTALL-QUICK.zh-CN.md) · [Back to README](README.md)

## 1 · Verify your Open Beta Build ID

This mod targets **No Rest for the Wicked Open Beta** (x64, Unity `6000.3.x`). The project baseline is Steam Build `27653031`. For the retail Steam public build (`22928553`), use [Wicked Unbound](https://github.com/Venompool888/wicked-unbound) instead.

> **Isolate your Open Beta folder and saves** from your retail installation and keep a manual backup before playing.

In Steam Library, right-click the Open Beta game → **Properties → Installed Files** and check the **Build ID**. The built-in audio guard checks for matching Build `27657695` game and audio modules and stays off if they differ. Other Open Beta updates may affect compatibility.

## 2 · Install MelonLoader

Install **MelonLoader `0.7.x`** (x64) into the Open Beta game directory (the folder containing `NoRestForTheWicked.exe`).

Launch the game **once** to the main menu so MelonLoader finishes generating `MelonLoader/Il2CppAssemblies/`, then **exit the game**.

## 3 · Download & install `CrucibleRestoration.dll`

1. Download **`CrucibleRestoration.dll`** from the Assets section of [Crucible Restoration v2.0.0](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0).
2. Open the Open Beta game's `Mods\` folder (create it next to `NoRestForTheWicked.exe` if missing).
3. Close the game. Move any old `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods/`. Copy `CrucibleRestoration.dll` into `Mods/`, replacing any previous version.

## 4 · Check the new build

Launch the game and open `MelonLoader/Latest.log`. Check that the Crucible Restoration `Build:` line shows `2.0.0` and the `[Darak] Built-in` line shows `UseUnbound=True`. If you see `Standalone DarakDualBoss detected`, exit the game, move the standalone DLL out of `Mods/` and restart. Old preferences can stay in place. No configuration changes are required.

To start, finish *Sacrament*, speak to Elsa in the marketplace and follow [*Spoken & Unspoken*](docs/spoken-and-unspoken.md) through Orum’s Masonry to the Atrium. Talk to Elsa, open the Blood Door and activate the Whisper. Once the statues appear, talk to Elsa again to unlock the Echo Trial and Boss Rush. Trials 3 and 4 stay locked.

## Multiplayer

- All players in a shared realm must run the **exact same `CrucibleRestoration.dll` build**.
- Compare `Build:` across players. After everyone joins, compare `[coop] parity=` and all four numbers after `darak=blind-v3/`. If they differ or `darak=unavailable` persists, check for old DLLs and review `[Darak]` and `[coop-runtime]` in the log before entering the pool.
- The mod excludes matchmaking and instanced realms. Shared realms keep native Trial 1 enemy HP and damage. The [Boss Rush finale](docs/boss-rush.md) uses the same stat changes solo and in co-op.

## Backup, uninstall, or roll back

1. **Exit the game** and copy your Open Beta save data outside the game and save folders before making changes.
2. Delete `Mods\CrucibleRestoration.dll` (leaving unrelated mods untouched).
3. When rolling back to another build, replace the DLL and keep only one copy. Remember that removing or rolling back a DLL does not roll back your save.
