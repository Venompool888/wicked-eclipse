# Changelog

## Crucible Restoration 1.1.0 — 2026-12-28

### Boss Rush

- Broken Vow and Bulwark now fight as separate bosses when the shield detaches. Each has its own health and stagger bars. Either can die first. Defeat both to unlock the reward room.
- Broken Vow’s body uses 125% of the on-foot Echo Knight’s health, damage, poise damage and defense, armor, block and knockback resistance, and status buildup threshold at the same level, difficulty, offering and party size. Bulwark retains its own tuning. See the [encounter guide](docs/boss-rush.md) for the multipliers.
- Restored additional attacks and counters, corrected shield attachment and claw timing, and improved cloth alignment.
- The Wallowing Husk now shows the correct name and a single boss health bar. Enemies and summons no longer drop Crucible Traces in Trial 2. Breakable objects can still drop them.

### Co-op and stability

- Improved simultaneous pool entry, respawn handling and room transitions. Teammates in the same Boss Rush fight can revive each other, and revived players can return to the starting point with the group after a clear.
- Restored Elsa’s marketplace appearance for players further along in the story.
- Increased the hero modifier limit from 81 to 4,096 when initialization succeeds. The `[coop-runtime]` log reports the active limit and startup status.
- Extended audio protection throughout trials on matching Build 27657695 game and audio modules. Invalid playback requests are skipped, which can leave some sounds missing.

### Installation and verification

Replace `Mods/CrucibleRestoration.dll` on every client. Remove any legacy `EchoTrialRestoration.dll`. No configuration changes are needed.

The public Release build compiled without warnings or errors. All 918 managed tests passed. These tests cover the plugin’s logic and do not exercise live multiplayer or the native audio thread.

## Crucible Restoration 1.0.0 — 2026-12-27

First public zero-config release for **No Rest for the Wicked Open Beta (Build 27653031)**, renamed from `EchoTrialRestoration` to `CrucibleRestoration` (`CrucibleRestoration.dll`).

### Highlights

- **Renamed to `CrucibleRestoration.dll`**: remove any old `Mods\EchoTrialRestoration.dll` when upgrading to prevent double-loading conflicts.
- **Zero-config built-in preset**: removed all `MelonPreferences.cfg` entries so fresh installs create no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section and stale entries from older configs are completely ignored. Co-op peers cannot diverge on settings.
- **Release defaults enabled out of the box**:
  - Legacy in-realm pool entry (`DisableContentInstancing`), Blood Door, and Seneschal Shop.
  - *Spoken & Unspoken* story entrance (Elsa marketplace meeting, guard Montain admission, Orum's Masonry outer door, and interior floor fissure) with no save writes.
  - **142 restored 12-language subtitles & voice**: 7 Elsa marketplace lines (3 native `Voice.pck` + 4 restored official lines/voice) plus 135 stripped Crucible & cutscene subtitles (`en`, `fr`, `it`, `de`, `es`, `pt_br`, `zh_tw`, `zh_cn`, `ko`, `ru`, `ja`, `pl`; `nrfw_zh` compatible).
  - **Trial 1 (Echo Trial)**: direct altar blood sacrifice (baseline Offering Level 1, skips offering-item selection UI), food healing restored with Trace heal disabled, Floor 2/4/6/8 debuff choices disabled (Floor 10 reward chests retained), mid-run Seneschal room disabled, 81-modifier overflow coalescing, offline 4-tier offering vendor stock (qty 5), and offline Trial 1 enemy HP/damage at 75%.
  - **Trial 2 (Boss Rush)**: Warrick → Plagued Warrick → Darak → Plagued Darak → Riven Twins → Spider Horse Knight → Broken Vow → reward chest room, plus Warrick leap landing repair and Broken Vow HUD repair. (Trial 3 & Trial 4 stay locked.)
  - **Shared-realm co-op & Echo recovery**: multiplayer enabled (matchmaking & instanced realms remain gated; shared realms always use native enemy HP/damage and disable offline vendor restock), repeated co-op pool re-entry while a teammate survives, Echo Knight abyss-fall ledge rescue, golden Echo Bag drop (owner-only pickup), Echo Boon & stack recovery on re-entry, and `[coop] parity=` verification logging.
  - Background local diagnostic recording (`CoopDiagnostics` / `DiagnosticLogging`) is disabled in release builds; standard MelonLoader log tags remain active.

### Verification

- Managed unit test suite (`CrucibleRestorationTests`): **522 passed, 0 failed, 0 skipped**.
- Release build compiles with 0 warnings / 0 errors and zero embedded PDB/RSDS path strings.
