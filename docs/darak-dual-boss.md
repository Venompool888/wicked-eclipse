# Darak’s second phase · 达拉克第二形态

[Boss Rush](boss-rush.md) · [安装与升级](../INSTALL-QUICK.zh-CN.md) · [Quick install](../INSTALL-QUICK.md)

## How to finish the fight

In the third fight of Boss Rush and the corresponding sewer and plague encounters in the world, Darak splits in two. The upper half flies out of the body. Once it lands, you can lock on to it separately. **Defeat both halves in either order** to clear the fight. The second target grants no extra loot, experience or Crucible Traces.

Both halves can attack together. The lower body tracks you by contact and remembers your position for seven seconds. Parrying one opponent can stagger its partner. When either falls, the survivor becomes enraged. The same Unbound moveset is active in solo play and shared realms.

## Co-op checklist

1. Everyone should install the same `CrucibleRestoration.dll`. Move any old `DarakDualBoss.dll` or `EchoTrialRestoration.dll` out of `Mods/` before launching.
2. Compare `Build:` in `MelonLoader/Latest.log`. Check for `UseUnbound=True` and `[Darak] Registered 19+9 actions`.
3. In the shared realm, compare `[coop] parity=` and all four registration numbers after `darak=blind-v3/`. If they differ or `darak=unavailable` persists, check for old plugins and initialization errors before entering the pool. These log messages cannot block mismatched clients.

## 战斗机制

Boss Rush 第三战以及大世界中对应的黑沟渠、瘟疫达拉克战进入第二阶段时，残躯被抛出，落地后可以单独锁定。**本体与残躯都要击败，顺序不限**。残躯不会额外掉落战利品、经验或回声。

下半身靠命中和受击感知玩家，记忆持续七秒。双方存活时会配合夹击，弹反一方有机会让另一方硬直。一方倒下后，幸存者会进入狂暴。单机和共享国度使用同一套 [Unbound 招式](../src/CrucibleRestoration/Darak/README.md)。

## 联机前提

1. 全员安装同一份 `CrucibleRestoration.dll`，将旧版 `DarakDualBoss.dll` 和 `EchoTrialRestoration.dll` 移出 `Mods/`。旧配置无需更改。
2. 在 `MelonLoader/Latest.log` 中核对各端 `Build:` 一致，确认出现 `UseUnbound=True` 和 `[Darak] Registered 19+9 actions`。
3. 进入共享国度后，核对各端 `[coop] parity=` 及 `darak=blind-v3/` 后的四个编号。若不一致或持续显示 `darak=unavailable`，请在入池前检查旧插件和初始化报错。日志只提示差异，无法阻止不同版本的玩家加入。

如果战斗中出现问题，可查看 `Phase 2 bound` 和 `Head landed` 两条记录，分别对应转阶段和残躯落地。请勿公开含个人信息的原始日志。
