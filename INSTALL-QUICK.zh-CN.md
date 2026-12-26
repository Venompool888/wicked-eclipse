# Crucible Restoration｜快速安装

[English](INSTALL-QUICK.md) · [返回首页](README.zh-CN.md)

## 1 · 核对 Open Beta Build ID

仅支持 **《恶意不息》Open Beta — Steam Build 27653031**（x64，Unity `6000.3.x`）。若你游玩的是 Steam 正式公测版（`22928553`），请前往 [Wicked Unbound](https://github.com/Venompool888/wicked-unbound)。

> **请务必将 Open Beta 游戏目录与存档和正式版隔离**，并在游玩前自行做好存档备份。

在 Steam 库右键 Open Beta 游戏 → **属性 → 已安装文件**，确认 **Build ID** 为 `27653031`。

## 2 · 安装 MelonLoader

在 Open Beta 游戏目录（包含 `NoRestForTheWicked.exe` 的文件夹）安装 **MelonLoader `0.7.x`**（x64）。

先启动游戏**一次**进入主菜单，等待 MelonLoader 生成 `MelonLoader/Il2CppAssemblies/`，然后**退出游戏**。

## 3 · 下载并安装 `CrucibleRestoration.dll`

1. 前往 [GitHub Releases](https://github.com/Venompool888/wicked-eclipse/releases)，从 **`v1.0.0`** 下载 **`CrucibleRestoration.dll`**。
2. 打开 Open Beta 游戏目录下的 `Mods\` 文件夹（没有就在 `NoRestForTheWicked.exe` 同级新建）。
3. 将 `CrucibleRestoration.dll` 直接放入 `Mods\`。

## 4 · 升级警告与零配置说明

- **从旧版 `EchoTrialRestoration` 升级？** 退出游戏后**务必删除旧的 `Mods\EchoTrialRestoration.dll`**，再放入 `Mods\CrucibleRestoration.dll`，否则会出现双份加载冲突。
- **无需任何配置。** `CrucibleRestoration v1.0.0` 不会在 `UserData/MelonPreferences.cfg` 中写入任何条目，旧版本残留的 `[EchoTrialRestoration]` 或 `[CrucibleRestoration]` 配置段也会被完全忽略。

## 联机要求

- 共享世界内所有玩家必须安装**完全相同的 `CrucibleRestoration.dll` 构建**。
- 启动后可对照 `MelonLoader/Latest.log` 中的 `Build:` 行；进入共享世界后可对照 `[coop] parity=` 行确认一致。
- 匹配模式与独立副本保持安全门控不启用。共享世界始终使用游戏原生的敌人血量与伤害。

## 备份、卸载与回退

1. **先退出游戏**，将 Open Beta 存档备份到游戏与存档目录之外的安全位置。
2. 删除 `Mods\CrucibleRestoration.dll`（不要误删其他无关 Mod）。
3. 回退或切换版本时请直接替换，切勿并存多个版本 DLL。注意：移除或回退 DLL 不会回退已保存的游戏进度。
