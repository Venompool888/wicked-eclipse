# Wicked Eclipse — Crucible Restoration（《恶意不息》Open Beta 熔炉试炼复原）

[English](README.md) · [快速安装](INSTALL-QUICK.zh-CN.md) · [下载（Releases）](https://github.com/Venompool888/wicked-eclipse/releases) · [更新日志](CHANGELOG.md) · [Wicked Unbound（正式版 Build 22928553）](https://github.com/Venompool888/wicked-unbound)

**Crucible Restoration v2.0.0** 为《恶意不息》限时 Open Beta 恢复了《出言者与不言者》剧情入口、回声试炼和联机死亡回收。新版重排了 Boss Rush 七连战，并将达拉克第二形态改为双首领战。单机和共享国度的安装方式相同，无需改配置。

> **项目基线**为 **Steam Open Beta（Build 27653031，x64，Unity `6000.3.x`）**，加载器为 **MelonLoader `0.7.x`**。
> 该 Open Beta 为限时测试版本（预计于 **1 月 11 日**后关闭）。若你游玩的是 Steam 正式公测版（**Build 22928553**），请前往 [Wicked Unbound](https://github.com/Venompool888/wicked-unbound)。

## 目录

1. [下载与快速安装](#下载与快速安装)
2. [Crucible Restoration v2.0.0 复原内容](#crucible-restoration-v200-复原内容)
3. [零配置设计](#零配置设计)
4. [升级到 v2.0.0](#升级到-v200)
5. [联机说明](#联机说明)
6. [从源码构建](#从源码构建)
7. [文档目录](#文档目录)
8. [许可与免责声明](#许可与免责声明)

## 下载与快速安装

首次安装请从 [v2.0.0 发布页的 Assets](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0) 下载**两个 DLL**。退出游戏，备份存档，将 Open Beta 的游戏目录和存档与正式版分开。

在包含 `NoRestForTheWicked.exe` 的 Open Beta 目录中安装 **MelonLoader 0.7.x（x64）**。如果缺少 `Mods` 或 `Plugins` 文件夹，请在游戏程序同级新建，然后按下表放置文件。

| 下载文件 | 用途 | 放置路径 |
| --- | --- | --- |
| [`CrucibleRestoration.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/CrucibleRestoration.dll) | 试炼模组 | `Mods\CrucibleRestoration.dll` |
| [`OpenBetaInteropFix.dll`](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll) | Open Beta 启动修复 | `Plugins\OpenBetaInteropFix.dll` |

**[从旧版升级](#升级到-v200)** 时，保留 `Plugins` 中的启动修复插件，只替换 `Mods` 中的试炼模组。

从 Steam 启动游戏，首次加载可能需要几分钟，无需修改配置。日志核对和试炼入口见[快速安装指南](INSTALL-QUICK.zh-CN.md)。

![Crucible Restoration v2.0.0 英文安装图解，含两个 DLL 的位置、启动检查和试炼路线](docs/images/Crucible-Restoration-v2.0.0-GitHub-EN.png)

## Crucible Restoration v2.0.0 复原内容

- **《出言者与不言者》剧情入口与前厅连通**（[详述](docs/spoken-and-unspoken.md)）
  - 在前置任务 `All Roads Lead` 被剔除的情况下，完整衔接艾尔莎市场初遇、守卫蒙塔因放行、石匠铺外门及室内地下裂缝通往试炼前厅的路线。
  - 主线后期也能在市场遇见艾尔莎。共享国度的任务进度由游戏正常保存。
- **142 条 12 语种官方字幕与配音复原**（[详述](docs/spoken-and-unspoken.md)）
  - **7 句艾尔莎市场对白**：3 句直接沿用 `Voice.pck` 原生录音并补齐官方字幕，4 句补齐官方多语言字幕并绑定仍保留的艾尔莎原声事件。
  - **135 条坩埚与过场字幕**（`src/CrucibleRestoration/Resources/crucible_subtitles.json`）：艾尔莎 114 条、罗安 15 条、塞内夏尔 6 条，完整覆盖 12 种官方语言（`en`、`fr`、`it`、`de`、`es`、`pt_br`、`zh_tw`、`zh_cn`、`ko`、`ru`、`ja`、`pl`，土耳其语由原生回退英语）；兼容 `nrfw_zh` 汉化包，保留原生跳过与音频淡出行为。
- **第一试炼（回声试炼）复原**（[详述](docs/echo-recovery.md)）
  - 恢复旧版池内入场、血门解锁与塞内夏尔商店（遵循剧情前置）。
  - 祭坛直接血祭（基准供品等级 1，跳过供品选择界面）。
  - 恢复食物快捷栏与轮盘回血，关闭痕迹回血。
  - 关闭第 2 / 4 / 6 / 8 层紫色负面词条卡选择（保留第 10 层奖励宝箱），关闭中途塞内夏尔房。
  - 离线模式补齐 4 档供品商店库存（数量 5；共享世界关闭以遵循原生付费规则）。
  - 离线第一试炼普通敌人与首领最大生命及伤害默认缩放为 **75%**。
- **第二试炼（Boss Rush）**（[详述](docs/boss-rush.md)）
  - **沃里克 → 分裂双子 → 黑沟渠达拉克 → 失落女猎手 → 看守人与凶牙 → 回声骑士 → 背誓人与壁垒 → 奖励房**。第三、第四试炼保持锁定。
  - 前五战调用游戏内对应的剧情战音乐。回声骑士和背誓人保留原有试炼音乐。
  - 第五战需击败看守人和凶牙，顺序不限。两者的生命值分别增至原来的 2.75 倍和 2.25 倍，仅在 Boss Rush 生效。
  - 同等条件下，背誓人本体的生命、伤害和抗性属性为**步战回声骑士的 80%**。壁垒脱手后显示独立血条和韧性条。**击杀背誓人即可进入奖励房**，即使壁垒尚未脱手。若先击杀壁垒，背誓人会继续作战。
  - 第二试炼的敌人不掉落回声，场景可破坏物仍可掉落。
- **达拉克第二形态双首领**（[战斗说明](docs/darak-dual-boss.md)）
  - 第三战和大世界中相应的黑沟渠、瘟疫达拉克战进入第二阶段时，残躯被抛出，落地后可单独锁定。本体和残躯各有一条血，**两者都倒下才算胜利**。
  - 单机与联机均内置 Unbound 玩法。下半身有 19 种招式，上半身有 9 种战术，两者会配合夹击。弹反一方也可能让另一方陷入硬直。
- **共享世界联机与死亡回声回收**（[详述](docs/echo-recovery.md)）
  - Boss Rush 同场队友倒地时可救援，清场后可以一起返回起点。
  - 队友存活时支持多次经水池重进试炼。
  - 回声骑士战坠崖时拉回本层最后安全站位附近触发原地救援。
  - 死亡掉落**金色回声钱袋**（仅失主回到同层可拾取）并在水池重进时恢复**已选增益与层数**。
- **运行改进**
  - 补丁成功初始化后，英雄修饰器上限从 81 提至 4096，降低多种效果同时生效时装备和特质词条失效的风险。
  - 当游戏和音频模块与 Build `27657695` 匹配时，两场试炼全程检查音频播放请求并跳过无效请求，个别音效可能因此缺失。模块不匹配时音频防护保持关闭。

## 零配置设计

从 **`1.0.0`** 起，`CrucibleRestoration` **不再使用任何 `MelonPreferences.cfg` 配置项**：

- 全新安装不会在 `UserData/MelonPreferences.cfg` 中生成 `[CrucibleRestoration]` 或 `[EchoTrialRestoration]` 段落。
- 旧版本残留的 `[EchoTrialRestoration]` 或 `[CrucibleRestoration]` 配置条目会被完全忽略。
- 所有设置均已内置，玩家无需手动调参。
- 后台本地诊断录档（`CoopDiagnostics` / `DiagnosticLogging`）在发布版中默认关闭；常规标签（`[boss-room]`、`[boss-level]`、`[boss-leap]`、`[boss-hud]`、`[coop]`）仍正常输出到 MelonLoader 日志。

## 升级到 v2.0.0

退出游戏，保留 `Plugins\OpenBetaInteropFix.dll`，替换 `Mods\CrucibleRestoration.dll`。如果之前只装了试炼模组，请[下载启动修复插件](https://github.com/Venompool888/wicked-eclipse/releases/download/v2.0.0/OpenBetaInteropFix.dll)并放入 `Plugins`。

将旧的 `EchoTrialRestoration.dll` 和 `DarakDualBoss.dll` 移出 `Mods`。如果仍在加载独立版达拉克，内置双首领模块会跳过。重启后按[快速安装指南](INSTALL-QUICK.zh-CN.md)核对两个 DLL 的加载日志。

## 联机说明

- 所有玩家的 `Plugins` 中都应有 `OpenBetaInteropFix.dll`，并使用**同一构建的 `CrucibleRestoration.dll`**。先核对启动日志中的 `Build:`，进入共享世界后再核对 `[coop] parity=`。若不一致，可查看 `[coop-runtime]` 中的实际修饰器上限和初始化状态。
- 在同一行核对 `darak=blind-v3/` 后的四个数字。如果各端数字不一致，或队员到齐后仍显示 `darak=unavailable`，入池前请检查是否还在加载独立版达拉克，并查看 `[Darak]` 的报错。
- 匹配模式与独立副本不会启用本模组规则。
- 共享世界的第一试炼沿用原生敌人血量和伤害，关闭离线专属的 75% 缩放和供品补货。Boss Rush 末战的调整在单人和联机均生效，保留游戏原有的人数缩放。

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

解决方案生成 `src/CrucibleRestoration/bin/Release/CrucibleRestoration.dll`。启动修复插件需从 [v2.0.0 发布页的 Assets](https://github.com/Venompool888/wicked-eclipse/releases/tag/v2.0.0) 单独下载。

## 文档目录

| 文档 | 内容 |
| --- | --- |
| [快速安装](INSTALL-QUICK.zh-CN.md)（[English](INSTALL-QUICK.md)） | Build ID 核对、MelonLoader 安装、旧版升级警告、备份与回退 |
| [《出言者与不言者》](docs/spoken-and-unspoken.md) | 剧情路线、市场对白、135 条坩埚与过场字幕、石匠铺流式节点 |
| [第二试炼 Boss Rush](docs/boss-rush.md) | 七战与奖励房、联机检查、日志判读 |
| [达拉克第二形态](docs/darak-dual-boss.md) | 双首领战斗机制与联机设置 |
| [回声回收与敌人强度](docs/echo-recovery.md) | 金色钱袋、坠崖救援、增益恢复、离线与共享世界强度差异 |
| [更新日志](CHANGELOG.md) | `2.0.0` 发布摘要 |

## 许可与免责声明

本项目为**非官方社区项目**，与 Moon Studios 无关。

- 源代码、工程文件、测试与构建脚本遵循 MIT 许可，详见 [LICENSE](LICENSE) 与 [LICENSE-CODE.md](LICENSE-CODE.md)。
- `src/CrucibleRestoration/Resources/crucible_subtitles.json` 中收录的游戏官方多语言台词文本版权归原作者所有，**不包含**在 MIT 代码许可范围内。
