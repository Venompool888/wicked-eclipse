# Echo Recovery, Co-op Re-entry & Enemy Scaling

Starting with **1.0.0**, `CrucibleRestoration` (formerly `EchoTrialRestoration`) removes all `MelonPreferences.cfg` entries and bakes in the release preset:

- Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section to `UserData/MelonPreferences.cfg`, and stale entries from older configs are completely ignored.
- Shared-realm co-op, repeated pool re-entry, golden Echo Bag recovery, Echo Boon recovery, legacy Trial 1 entry, and offline Trial 1 **75%** enemy scaling are all active out of the box.
- Use the **same DLL build** across peers. Compare `Build:` at startup and `[coop] parity=` on realm entry. Matchmaking and instanced realms remain gated.

> **Upgrading to 2.0.0** — Close the game. Move `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods/`, then replace `Mods/CrucibleRestoration.dll`. The standalone Darak plugin prevents the built-in encounter from loading.

## Golden Echo Bag

On death, unspent echoes for the current run stay behind in a golden bag at the death position. When falling into an abyss, both the bag position and re-entry floor check use the player's last safe ledge position on that floor (falling back to the previous recorded ledge, or the native death position if neither is valid). Teammates can see the bag, but only the owner can collect it after re-entering the same floor via the pool. Uses a recolored clone of the native full-inventory drop bag model and particles without creating inventory items.

- Zero balance leaves no bag. Dying again keeps only the latest drop; in-place revival does not grant a second refund. If teammates have already moved to a later floor, the previous floor's bag cannot be claimed.
- Tracked per character per run; cleared on exit, wipe, or completion and never saved to disk. Uses an idle 128-byte instance component on the run's trial state entity; skips with a warning if already occupied.
- State and pickup detection run on Quantum verified frames. When the owner is alive, finished teleporting, and within radius `1` and height difference `<= 1` on the same floor, the balance returns to `ExperiencePoints` without re-counting lifetime earnings or granting permanent currency.

### Suggested checks

1. Fall off a Floor 2 platform edge with unspent echoes while a teammate stays on the platform. Confirm the golden bag sits at your last safe ledge and your teammate cannot pick it up. Re-enter and collect it once; change floors and fall again to verify the old floor's position is not reused.
2. On Floor 2 with two players: A dies with unspent echoes, B walks over the bag (must not claim it), A returns, earns a few new echoes, then touches the bag — balance should equal new echoes + pre-death balance. Walking over it again must not double-claim. Swap roles and test back-to-back deaths, zero balance, teammate advancing floors, Echo Knight in-place rescue, wipe reset, and ordinary blue loot bags.

## Echo Knight abyss-fall rescue

During Trial 1’s Echo Knight fight in co-op, whenever a surviving teammate is in the same encounter, falling off a ledge downs the player near their last safe ledge on that floor so the game creates a revive interaction point there. This works independently of re-entry and Echo Bags. Swimming, drowning, ordinary combat deaths, and full wipes are untouched.

Test once in the mounted phase and once on foot, swapping roles. Confirm both peers see the same downed position, the reviver can channel on the platform, interrupting allows retrying, reviving leaves the player grounded in combat, and no golden bag is spawned on an in-place rescue.

## Echo Boon recovery

Re-entering the same run via the pool restores active boons after the native teleport is accepted, regardless of Echo Bag balance or pickup. If teammates have moved ahead, boons carry into the later floor.

Active boon instances and purchase records (including stacks, paused state, bonus boons, and remaining waves) are captured on verified frames. Re-entry restores purchase caps and passive modifiers while skipping purchase/one-shot effects. In-place revives keep native state directly. Snapshot buffers use frame-heap offsets for the current run and are released on re-entry, replacement, exit, or run end.

Test with two players holding distinct boons and stacks. Spend all echoes before dying, re-enter, and confirm boons and stats apply immediately before touching any bag; repeating re-entry must not add extra stacks.

## Trial 1 enemy scaling

[Boss Rush](boss-rush.md) has its own final encounter adjustments in both solo and co-op. The 75% rule below applies only to Trial 1.

- **Shared realms** use native Trial 1 enemy HP and damage (`Cooperative.ReduceTrialEnemyStats = false`), including when solo in a shared realm, on reconnects, and during predicted rollbacks. Old `[EchoTrialRestoration]` / `[CrucibleRestoration]` / `ReduceTrialEnemyStats` cfg lines are ignored. Check `[coop]` log lines upon entering a shared realm.
- **Offline worlds** scale Trial 1 enemy and boss max HP and outgoing damage to **75%** of native values. Switching back from a shared realm to an offline world restores this built-in offline rule automatically.

Details:

- Max HP receives one compound percentage after native scaling builds stats for player count, floor, offering, and modifiers. Incoming hit damage scales once after damage modifiers and before shields and final rounding (status buildup derived from hit damage may also decrease accordingly).
- Scoped strictly to hostile faction units in the current trial floor chunk; players, allies, outside enemies, environmental damage, self-damage, and scripted instant kills stay native. DoT without a valid enemy source stays native.
- For offline comparisons, keep offering, gear, floor, and attack constant against running without the mod (shields, blocking, and rounding can slightly vary per-hit HP delta).
- For co-op retests, verify both peers run the same build, test tight pool entry and mid-fight joins, confirm both can act and receive Floor 1 rewards once each, check across two saves and floor transitions for zero desync/reconnect, and confirm returning to an offline world restores the built-in 75% Trial 1 rule.
