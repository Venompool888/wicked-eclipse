# *Spoken & Unspoken* Story Entrance & Subtitles

Applies to **No Rest for the Wicked Open Beta (Build 27653031)** and **Crucible Restoration 2.0.0** (formerly `EchoTrialRestoration`).

Starting with **1.0.0**, `CrucibleRestoration` removes all `MelonPreferences.cfg` entries: the *Spoken & Unspoken* story entrance, the 7 Elsa marketplace lines, the 135 Crucible & cutscene subtitles, shared-realm co-op, Trial 1, Trial 2 (Boss Rush), and legacy in-realm pool entry are all built in and active automatically. Fresh installs write no `[CrucibleRestoration]` or `[EchoTrialRestoration]` section, and stale entries from older configs are completely ignored.

> **Upgrading to 2.0.0** — Close the game. Move `EchoTrialRestoration.dll` and `DarakDualBoss.dll` out of `Mods/`, then replace `Mods/CrucibleRestoration.dll`. The standalone Darak plugin prevents the built-in encounter from loading.

In co-op, compare the `Build:` line in each player’s startup log. After entering a shared realm, verify `[coop] parity=` and `story=1` in the MelonLoader log.

> Quest steps and world events (Elsa marketplace talk, guard admission, blood sacrifice door opening, Atrium Elsa talk) are stored natively in the shared realm save. Once one player completes and saves them, other players running the same mod version entering that realm later automatically inherit the unlocked state.

## Playthrough route

1. On a world that has not entered the Atrium yet, complete *Sanctum* and speak to Elsa in the marketplace. If you have already progressed to the late game, you can still meet her there to start this quest. Verify *Spoken & Unspoken* appears in the quest log pointing to the Atrium.
2. Visit Orum's Masonry near the graveyard. Check the locked notice on the door first, then speak with guard Montain until he recognizes the Cerim and admits you.
3. Interact with the door again and verify the entry prompt and native teleport arrive in the Atrium without requiring repair materials.
4. Talk to Elsa in the Atrium before performing the blood sacrifice. Watch the door-opening cutscene, activate the Atrium whisper, wait for the statue reveal, and talk to Elsa again. Afterwards, Trial 1, Trial 2 (Boss Rush), and the Seneschal Shop become available (Trial 3 and Trial 4 stay locked).
5. Return to Sacrament and re-enter, return to the main menu and reload, and compare against a fresh world that has not met Elsa yet. In co-op, verify late-joining players see matching door and quest states.

## Marketplace dialogue (7 lines)

Open Beta hides and clears the `LocalizedMessage` entries for Elsa's 4 initial marketplace lines and 3 repeat lines. Three still retain native voice events in `Packages/Voice.pck`, while the other four are stripped Open Beta slots.

Version `2.0.0` enables an optional client-side prefix on `TimelineActionView.OnStartView`. It uses existing game audio and leaves game files and the Quantum simulation unchanged. If setup fails, the mod logs a warning and keeps the core hooks active.

- **3 native-voice lines**: `EndGame_Line4` (Event `3682985441`), `Retalk_Line2` (Event `3659293234`), and `Retalk_Line3` (Event `3250213289`) restore official multilingual subtitles and unhide the lines while keeping native `Voice.pck` recordings.
- **4 restored slots**: `EndGame_Line1`–`Line3` and `Retalk_Line1` restore official multilingual subtitles and route `LocalizedMessage.AudioEvent` to preserved Elsa voice events in `Voice.pck` (`3167023188`, `2239352428`, `3961206956`, `568164079`).
- **Languages, skip & cleanup**: reuses native `LocalizationSystem` to follow the UI language and resolve `<%g ... | ... %>` gender tags (Turkish falls back to English for the 3 lines lacking `tr`). Spacebar skip, advance, and interruption use the native timeline and Wwise fade-out. Returning to the main menu or exiting restores the original `SubtitleAnimator.TextMessage` and destroys temporary runtime objects.

## Crucible & cutscene subtitles (135 lines)

Version `2.0.0` enables an optional prefix on `SubtitleAnimator.OnStartPlayback`. If setup fails, the mod logs a warning and keeps the core hooks active.

- **Coverage**: embeds `src/CrucibleRestoration/Resources/crucible_subtitles.json` to restore **135** stripped `HiddenInThisBuild = true` lines (114 Elsa, 15 Roan, 6 Seneschal) covering the door/opening, statue reveal, shop & first death, Trial 1, defeating Echo Knight, overheard/group talks, and cutscenes. Zero overlap with the 7 marketplace lines above.
- **12 languages**: preserves official `en`, `fr`, `it`, `de`, `es`, `pt_br`, `zh_tw`, `zh_cn`, `ko`, `ru`, `ja`, and `pl` (`tr` empty → native English fallback). Existing non-empty fields on original objects take priority (`MergeLocale`).
- **`nrfw_zh` compatibility & audio safety**: retains each line's original 32-char lowercase hex `Id` and clears `HiddenInThisBuild`, so Simplified/Traditional Chinese users with `nrfw_zh` installed continue receiving `nrfw_zh` translations by ID while all other setups display the 12-language official subtitles. Non-empty original `AudioEvent` values are preserved intact, and temporary objects are cleaned up on menu return or exit.

### Subtitle checks

1. Confirm all 4 initial marketplace lines and 3 repeat lines play matching English voice and subtitles with no overlap or silence; check startup logs for `Build:` and `storyEntrance=True`, and `[spoken-dialogue]` after interacting.
2. Press Space mid-dialogue to skip and verify audio stops cleanly while `Step010` advances.
3. Return to the main menu, reload the world, and talk to Elsa again to confirm repeat dialogue still works with zero errors.

## Restoration scope & streaming nodes

Open Beta Build `27653031` keeps the quest table and quest director for this side quest, but strips the `All Roads Lead` prerequisite behind Elsa's marketplace dialogue. Only when that prerequisite is missing does the mod substitute *Sanctum* completion for Elsa's appearance and dialogue conditions; other NPCs remain vanilla. No quests, projects, teleport coordinates, or saves are mutated. Blood sacrifice stays required before the door opens, and extra trial/shop unlocks wait until Atrium dialogue step `055` finishes.

For troubleshooting, check `Build:` and `storyEntrance=True` on startup. `[spoken]` logs only on state changes; a fresh run progresses `market=True`, `guard=True`, `door=True` (legacy worlds can also enter via `chamber=True`).

`StreamingNodeState` is read using its native 192-byte stride (avoiding the managed 186-byte tail-padding mismatch) to maintain two streaming nodes on verified frames:

- **Orum's Masonry outer door** (`danosProjectOrumMasonry`): once admitted by the guard while the notice (`4187612376377821792`) is still active and no conflicting request exists, requests a native reload to the Level 1 entrance (`2993181563921495900`), logged under `[atrium]`.
- **Interior floor fissure** (`stonemasonsShop` `1575856413158547722`): enables the interior ambience condition and requests `floorDestroyed` (`831605131842422391`) via `DesiredAmbienceState` (reloading the leaf node if an older save sits on intact floor `1041949887000693019`), logged under `[atrium-floor]`.
