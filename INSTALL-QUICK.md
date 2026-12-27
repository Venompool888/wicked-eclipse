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

1. Download **`CrucibleRestoration.dll`** from the Assets section of [Crucible Restoration v1.1.0](https://github.com/Venompool888/wicked-eclipse/releases/tag/v1.1.0).
2. Open the Open Beta game's `Mods\` folder (create it next to `NoRestForTheWicked.exe` if missing).
3. With the game closed, copy `CrucibleRestoration.dll` into `Mods\`, replacing the previous version. Keep only one copy in that folder.

## 4 · Upgrade warning & zero-config note

- **Upgrading from `EchoTrialRestoration`?** Exit the game and **delete `Mods\EchoTrialRestoration.dll`** before placing `Mods\CrucibleRestoration.dll`, or both DLLs will load and conflict.
- **No configuration required.** `CrucibleRestoration v1.1.0` creates zero entries in `UserData/MelonPreferences.cfg` and completely ignores any stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries left behind by older versions.

## Multiplayer

- All players in a shared realm must run the **exact same `CrucibleRestoration.dll` build**.
- Check that `Build:` in `MelonLoader/Latest.log` shows `1.1.0` and matches across players. Compare `[coop] parity=` on realm entry. If setup is incomplete, inspect `[coop-runtime]` for the active modifier limit and initialization status before starting a run.
- The mod excludes matchmaking and instanced realms. Shared realms keep native Trial 1 enemy HP and damage. The [Boss Rush finale](docs/boss-rush.md) uses the same stat changes solo and in co-op.

## Backup, uninstall, or roll back

1. **Exit the game** and copy your Open Beta save data outside the game and save folders before making changes.
2. Delete `Mods\CrucibleRestoration.dll` (leaving unrelated mods untouched).
3. When rolling back to another build, replace the DLL rather than keeping two versions side by side. Remember that removing or rolling back a DLL does not roll back your save.
