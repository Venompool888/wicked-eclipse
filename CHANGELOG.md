# Changelog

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
