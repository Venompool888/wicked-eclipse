# Crucible Restoration｜快速安装

[English](INSTALL-QUICK.md) · [返回首页](README.zh-CN.md)

## 1 · 核对 Open Beta Build ID

本模组面向 **《恶意不息》Open Beta**（x64，Unity `6000.3.x`），项目基线为 Steam Build `27653031`。若你游玩的是 Steam 正式公测版（`22928553`），请前往 [Wicked Unbound](https://github.com/Venompool888/wicked-unbound)。

> **请务必将 Open Beta 游戏目录与存档和正式版隔离**，并在游玩前自行做好存档备份。

在 Steam 库右键 Open Beta 游戏 → **属性 → 已安装文件**，查看 **Build ID**。音频防护仅在游戏与音频模块匹配 Build `27657695` 时启用，模块不匹配时保持关闭。其他 Open Beta 更新可能影响兼容性。

## 2 · 安装 MelonLoader

1. **退出游戏。** 在 Steam 库中右键《恶意不息》，选择**管理 → 浏览本地文件**。确认打开的是 Open Beta 目录，里面能看到 `NoRestForTheWicked.exe`。
2. 在这个目录中安装 **MelonLoader 0.7.x（x64）**。已经安装的玩家可以跳过这一步。
3. 找到与游戏程序同级的 `Mods` 和 `Plugins` 文件夹，缺哪个就新建哪个。

## 3 · 安装两个 DLL

从 [Crucible Restoration v2.0.0](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0) 发布页的 **Assets** 下载**两个 DLL**。保持游戏关闭，按下表分别放置文件。也可查看[英文安装图解](docs/images/Crucible-Restoration-v2.0.0-GitHub-EN.png)。

| 下载文件 | 用途 | 放置路径 |
| --- | --- | --- |
| [`CrucibleRestoration.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/CrucibleRestoration.dll) | 试炼模组 | `Mods\CrucibleRestoration.dll` |
| [`OpenBetaInteropFix.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll) | Open Beta 启动修复 | `Plugins\OpenBetaInteropFix.dll` |

**从旧版升级**时，保留 `Plugins\OpenBetaInteropFix.dll`，只替换 `Mods\CrucibleRestoration.dll`。如果没有启动修复插件，请一并补装。将旧的 `EchoTrialRestoration.dll` 和 `DarakDualBoss.dll` 移出 `Mods`。旧配置可以保留。

## 4 · 确认两个 DLL 都已加载

从 Steam 启动游戏，等待进入主菜单。首次启动时，MelonLoader 生成 `MelonLoader/Il2CppAssemblies/` 可能需要几分钟。打开 `MelonLoader/Latest.log`，核对以下三项。

- **启动修复插件** — `OpenBetaInteropFix v1.0.0`
- **试炼模组** — Crucible Restoration 的构建行显示 `Build: 2.0.0 | 1a95a8f`
- **内置达拉克双首领** — `[Darak] Built-in` 行包含 `UseUnbound=True`

如果日志中缺少某个 DLL 的加载记录，请退出游戏，按上表检查文件位置。如果出现 `Standalone DarakDualBoss detected`，请退出游戏，将 `DarakDualBoss.dll` 移出 `Mods` 后重启。无需修改配置。

## 5 · 进入试炼

完成《圣城》后，在市场找艾尔莎，跟随[《出言者与不言者》](docs/spoken-and-unspoken.md)经石匠铺进入前厅。与艾尔莎交谈，血祭开门并激活低语。雕像出现后再找艾尔莎，即可选择回声试炼或 Boss Rush。第三、第四试炼保持锁定。

## 联机要求

- 共享世界的每位玩家都需要安装两个 DLL，并使用**同一构建的 `CrucibleRestoration.dll`**。
- 各端先核对 `Build:`。队员到齐后，再核对 `[coop] parity=` 和 `darak=blind-v3/` 后的四个数字。如有不一致，或持续出现 `darak=unavailable`，入池前请检查旧版 DLL，并查看日志中的 `[Darak]` 和 `[coop-runtime]`。
- 模组不在匹配模式与独立副本中启用。共享世界第一试炼沿用原生敌人血量和伤害。[Boss Rush 末战](docs/boss-rush.md)的属性调整在单人和联机中均生效。

## 备份、卸载与回退

1. **先退出游戏**，将 Open Beta 存档备份到游戏与存档目录之外的安全位置。
2. 卸载试炼模组时，将 `Mods\CrucibleRestoration.dll` 移到游戏目录外。如果其他模组仍需启动修复插件，请保留 `Plugins\OpenBetaInteropFix.dll`。如需一并卸载修复插件，可单独移出该文件。
3. 回退版本时直接替换 `CrucibleRestoration.dll`，只保留一份。移除或回退 DLL 不会回退已保存的游戏进度。
