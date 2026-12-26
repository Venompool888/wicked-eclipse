# Crucible Restoration | Quick install

[简体中文](INSTALL-QUICK.zh-CN.md) · [Back to README](README.md)

## 1 · Verify your Open Beta Build ID

Only **No Rest for the Wicked Open Beta — Steam Build 27653031** (x64, Unity `6000.3.x`) is supported. For the retail Steam public build (`22928553`), use [Wicked Unbound](https://github.com/Venompool888/wicked-unbound) instead.

> **Isolate your Open Beta folder and saves** from your retail installation and keep a manual backup before playing.

In Steam Library, right-click the Open Beta game → **Properties → Installed Files** and confirm **Build ID** is `27653031`.

## 2 · Install MelonLoader

Install **MelonLoader `0.7.x`** (x64) into the Open Beta game directory (the folder containing `NoRestForTheWicked.exe`).

Launch the game **once** to the main menu so MelonLoader finishes generating `MelonLoader/Il2CppAssemblies/`, then **exit the game**.

## 3 · Download & install `CrucibleRestoration.dll`

1. Open [GitHub Releases](https://github.com/Venompool888/wicked-eclipse/releases) and download **`CrucibleRestoration.dll`** from **`v1.0.0`**.
2. Open the Open Beta game's `Mods\` folder (create it next to `NoRestForTheWicked.exe` if missing).
3. Copy `CrucibleRestoration.dll` directly into `Mods\`.

## 4 · Upgrade warning & zero-config note

- **Upgrading from `EchoTrialRestoration`?** Exit the game and **delete `Mods\EchoTrialRestoration.dll`** before placing `Mods\CrucibleRestoration.dll`, or both DLLs will load and conflict.
- **No configuration required.** `CrucibleRestoration v1.0.0` creates zero entries in `UserData/MelonPreferences.cfg` and completely ignores any stale `[EchoTrialRestoration]` or `[CrucibleRestoration]` entries left behind by older versions.

## Multiplayer

- All players in a shared realm must run the **exact same `CrucibleRestoration.dll` build**.
- After launch, compare the `Build:` line in `MelonLoader/Latest.log`; after entering a shared realm, compare `[coop] parity=`.
- Matchmaking and instanced realms remain disabled by design. Shared realms always use native enemy HP and damage.

## Backup, uninstall, or roll back

1. **Exit the game** and copy your Open Beta save data outside the game and save folders before making changes.
2. Delete `Mods\CrucibleRestoration.dll` (leaving unrelated mods untouched).
3. When rolling back to another build, replace the DLL rather than keeping two versions side by side. Remember that removing or rolling back a DLL does not roll back your save.
