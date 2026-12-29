# Crucible Restoration｜快速安装

[English](INSTALL-QUICK.md) · [返回首页](README.zh-CN.md)

## 1 · 核对 Open Beta Build ID

本模组面向 **《恶意不息》Open Beta**（x64，Unity `6000.3.x`），项目基线为 Steam Build `27653031`。若你游玩的是 Steam 正式公测版（`22928553`），请前往 [Wicked Unbound](https://github.com/Venompool888/wicked-unbound)。

> **请务必将 Open Beta 游戏目录与存档和正式版隔离**，并在游玩前自行做好存档备份。

在 Steam 库右键 Open Beta 游戏 → **属性 → 已安装文件**，查看 **Build ID**。音频防护仅在游戏与音频模块匹配 Build `27657695` 时启用，模块不匹配时保持关闭。其他 Open Beta 更新可能影响兼容性。

## 2 · 安装 MelonLoader

在 Open Beta 游戏目录（包含 `NoRestForTheWicked.exe` 的文件夹）安装 **MelonLoader `0.7.x`**（x64）。

先启动游戏**一次**进入主菜单，等待 MelonLoader 生成 `MelonLoader/Il2CppAssemblies/`，然后**退出游戏**。

## 3 · 下载并安装 `CrucibleRestoration.dll`

1. 前往 [Crucible Restoration v2.0.0](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0)，在 Assets 下下载 **`CrucibleRestoration.dll`**。
2. 打开 Open Beta 游戏目录下的 `Mods\` 文件夹（没有就在 `NoRestForTheWicked.exe` 同级新建）。
3. 退出游戏。将旧版 `EchoTrialRestoration.dll` 和 `DarakDualBoss.dll`（如有）移出 `Mods/`，将新版 `CrucibleRestoration.dll` 放入 `Mods/`，已有同名文件时直接替换。

## 4 · 确认新版已加载

启动游戏，打开 `MelonLoader/Latest.log`。确认试炼模组的 `Build:` 行显示 `2.0.0`，且 `[Darak] Built-in` 行包含 `UseUnbound=True`。若出现 `Standalone DarakDualBoss detected`，请退出游戏，将旧独立版达拉克移出 `Mods/` 后重启。旧配置可以保留，无需调参。

完成《圣城》后，在市场找艾尔莎，跟随[《出言者与不言者》](docs/spoken-and-unspoken.md)经石匠铺进入前厅。与艾尔莎交谈，血祭开门并激活低语。雕像出现后再找艾尔莎，即可选择回声试炼或 Boss Rush。第三、第四试炼保持锁定。

## 联机要求

- 共享世界内所有玩家必须安装**完全相同的 `CrucibleRestoration.dll` 构建**。
- 各端先核对 `Build:`。队员到齐后，再核对 `[coop] parity=` 和 `darak=blind-v3/` 后的四个数字。如有不一致，或持续出现 `darak=unavailable`，入池前请检查旧版 DLL，并查看日志中的 `[Darak]` 和 `[coop-runtime]`。
- 模组不在匹配模式与独立副本中启用。共享世界第一试炼沿用原生敌人血量和伤害。[Boss Rush 末战](docs/boss-rush.md)的属性调整在单人和联机中均生效。

## 备份、卸载与回退

1. **先退出游戏**，将 Open Beta 存档备份到游戏与存档目录之外的安全位置。
2. 删除 `Mods\CrucibleRestoration.dll`（不要误删其他无关 Mod）。
3. 回退或切换版本时请直接替换，切勿并存多个版本 DLL。注意：移除或回退 DLL 不会回退已保存的游戏进度。
