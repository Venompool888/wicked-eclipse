# Wicked Eclipse — Crucible Restoration（《恶意不息》Open Beta 熔炉试炼复原）

[English](README.md) · [快速安装](INSTALL-QUICK.zh-CN.md) · [下载（Releases）](https://github.com/Venompool888/wicked-eclipse/releases) · [更新日志](CHANGELOG.md) · [Wicked Unbound（正式版 Build 22928553）](https://github.com/Venompool888/wicked-unbound)

《No Rest for the Wicked》（恶意不息）限时 **Open Beta（Build 27653031）** 的非官方 MelonLoader Mod：完整复原《出言者与不言者》剧情入口、142 条 12 语种官方字幕与配音、第一试炼（回声试炼）、第二试炼（Boss Rush）、共享世界联机与死亡回声/增益回收——全部内置固化为**零配置单文件 DLL**。

> **适用版本**：仅面向 **Steam Open Beta（Build 27653031，x64，Unity `6000.3.x`）**，加载器为 **MelonLoader `0.7.x`**。
> 该 Open Beta 为限时测试版本（预计于 **1 月 11 日**后关闭）。若你游玩的是 Steam 正式公测版（**Build 22928553**），请前往 [Wicked Unbound](https://github.com/Venompool888/wicked-unbound)。

## 目录

1. [下载与快速安装](#下载与快速安装)
2. [Crucible Restoration v1.0.0 复原内容](#crucible-restoration-v100-复原内容)
3. [零配置设计](#零配置设计)
4. [从旧版 EchoTrialRestoration 升级](#从旧版-echotrialrestoration-升级)
5. [联机说明](#联机说明)
6. [从源码构建](#从源码构建)
7. [文档目录](#文档目录)
8. [许可与免责声明](#许可与免责声明)

## 下载与快速安装

前往 **[GitHub Releases](https://github.com/Venompool888/wicked-eclipse/releases)** 下载 **`CrucibleRestoration.dll`**，详见 **[快速安装指南](INSTALL-QUICK.zh-CN.md)**（[English](INSTALL-QUICK.md)）。

1. 请确保 Open Beta 游戏目录与存档已与正式版隔离，并做好备份。
2. 在 Open Beta 目录安装 **MelonLoader `0.7.x`**，启动一次游戏以生成 `Il2CppAssemblies`。
3. 退出游戏，删除旧版 `Mods\EchoTrialRestoration.dll`（如存在），将 `CrucibleRestoration.dll` 放入 `Mods\`。
4. 启动游戏即可游玩，无需修改任何配置文件。

## Crucible Restoration v1.0.0 复原内容

- **《出言者与不言者》剧情入口与前厅连通**（[详述](docs/spoken-and-unspoken.md)）
  - 在前置任务 `All Roads Lead` 被剔除的情况下，完整衔接艾尔莎市场初遇、守卫蒙塔因放行、石匠铺外门及室内地下裂缝通往试炼前厅的路线。
  - 不写入任务、坐标或存档文件；共享国度进度由游戏原生持久化保存。
- **142 条 12 语种官方字幕与配音复原**（[详述](docs/spoken-and-unspoken.md)）
  - **7 句艾尔莎市场对白**：3 句直接沿用 `Voice.pck` 原生录音并补齐官方字幕，4 句补齐官方多语言字幕并绑定仍保留的艾尔莎原声事件。
  - **135 条坩埚与过场字幕**（`src/CrucibleRestoration/Resources/crucible_subtitles.json`）：艾尔莎 114 条、罗安 15 条、塞内夏尔 6 条，完整覆盖 12 种官方语言（`en`、`fr`、`it`、`de`、`es`、`pt_br`、`zh_tw`、`zh_cn`、`ko`、`ru`、`ja`、`pl`，土耳其语由原生回退英语）；兼容 `nrfw_zh` 汉化包，保留原生跳过与音频淡出行为。
- **第一试炼（回声试炼）复原**（[详述](docs/echo-recovery.md)）
  - 恢复旧版池内入场、血门解锁与塞内夏尔商店（遵循剧情前置）。
  - 祭坛直接血祭（基准供品等级 1，跳过供品选择界面）。
  - 恢复食物快捷栏与轮盘回血，关闭痕迹回血。
  - 关闭第 2 / 4 / 6 / 8 层紫色负面词条卡选择（保留第 10 层奖励宝箱），关闭中途塞内夏尔房。
  - 合并修饰符以缓解 81 个修饰符上限溢出导致的崩溃。
  - 离线模式补齐 4 档供品商店库存（数量 5；共享世界关闭以遵循原生付费规则）。
  - 离线第一试炼普通敌人与首领最大生命及伤害默认缩放为 **75%**。
- **第二试炼（Boss Rush）**（[详述](docs/boss-rush.md)）
  - 解锁固定 7 连战路线（**沃里克 → 肿胀沃里克 → 达拉克 → 瘟疫达拉克 → 裂生双子 → 蜘蛛马骑士 → 背誓人**）及奖励房（第三、第四试炼保持锁定）。
  - 修复沃里克二阶段大跳固定落点与背誓人首领血条绑定/命名问题。
- **共享世界联机与死亡回声回收**（[详述](docs/echo-recovery.md)）
  - 开箱即用支持共享世界联机；匹配模式和独立副本仍保持安全门控，且共享世界**始终**使用游戏原生的敌人血量与伤害。
  - 队友存活时支持多次经水池重进试炼。
  - 回声骑士战坠崖时拉回本层最后安全站位附近触发原地救援。
  - 死亡掉落**金色回声钱袋**（仅失主回到同层可拾取）并在水池重进时恢复**已选增益与层数**。
  - 进入共享世界时输出确定性 `[coop] parity=` 校验哈希，便于核对双端一致性。

## 零配置设计

从 **`1.0.0`** 起，`CrucibleRestoration` **不再使用任何 `MelonPreferences.cfg` 配置项**：

- 全新安装不会在 `UserData/MelonPreferences.cfg` 中生成 `[CrucibleRestoration]` 或 `[EchoTrialRestoration]` 段落。
- 旧版本残留的 `[EchoTrialRestoration]` 或 `[CrucibleRestoration]` 配置条目会被完全忽略。
- 所有发布版默认参数均已内置固化，玩家无需手动调参，联机双方也不会因配置差异失步。
- 后台本地诊断录档（`CoopDiagnostics` / `DiagnosticLogging`）在发布版中默认关闭；常规标签（`[boss-room]`、`[boss-level]`、`[boss-leap]`、`[boss-hud]`、`[coop]`）仍正常输出到 MelonLoader 日志。

## 从旧版 EchoTrialRestoration 升级

旧版本插件文件名为 `EchoTrialRestoration.dll`。升级至 `CrucibleRestoration v1.0.0` 时：

1. 关闭游戏。
2. **务必删除旧的 `Mods\EchoTrialRestoration.dll`**，避免双份加载冲突。
3. 将 `CrucibleRestoration.dll` 放入 `Mods\`。
4. 旧版 `MelonPreferences.cfg` 中的 `[EchoTrialRestoration]` 残留条目会被自动忽略，留着或手动删掉均可。

## 联机说明

- 所有玩家必须安装**相同版本的 `CrucibleRestoration.dll`**，可对照各自启动日志中的 `Build:` 与 `[coop] parity=` 行确认一致。
- 匹配模式与独立副本不会启用本模组规则。
- 共享世界始终使用原生敌人血量/伤害，并关闭仅限离线的供品补货。

## 从源码构建

需要对应版本的 **.NET SDK** 及你本机已完成 MelonLoader `0.7.x` 初始化的 Open Beta 游戏目录。

1. 从 Open Beta 游戏目录导出本地引用（严禁与 `wicked-unbound` 共用或链接 `vendor/`，两者游戏构建不同）：

   ```powershell
   ./setup-local-refs.ps1 -GameRoot '<OpenBeta游戏目录>'
   ```

2. 编译与运行纯托管单测：

   ```powershell
   dotnet build WickedEclipse.sln -c Release
   dotnet test WickedEclipse.sln -c Release --no-build
   ```

生成产物位于：`src/CrucibleRestoration/bin/Release/CrucibleRestoration.dll`。

## 文档目录

| 文档 | 内容 |
| --- | --- |
| [快速安装](INSTALL-QUICK.zh-CN.md)（[English](INSTALL-QUICK.md)） | Build ID 核对、MelonLoader 安装、旧版升级警告、备份与回退 |
| [《出言者与不言者》](docs/spoken-and-unspoken.md) | 剧情路线、市场对白、135 条坩埚与过场字幕、石匠铺流式节点 |
| [第二试炼 Boss Rush](docs/boss-rush.md) | 7 战房间表、联机验收步骤与日志判读 |
| [回声回收与敌人强度](docs/echo-recovery.md) | 金色钱袋、坠崖救援、增益恢复、离线与共享世界强度差异 |
| [更新日志](CHANGELOG.md) | `1.0.0` 发布摘要 |

## 许可与免责声明

本项目为**非官方社区项目**，与 Moon Studios 无关。

- 源代码、工程文件、测试与构建脚本遵循 MIT 许可，详见 [LICENSE](LICENSE) 与 [LICENSE-CODE.md](LICENSE-CODE.md)。
- `src/CrucibleRestoration/Resources/crucible_subtitles.json` 中收录的游戏官方多语言台词文本版权归原作者所有，**不包含**在 MIT 代码许可范围内。
