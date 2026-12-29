# Refactor Ledger — WhisperShortcut for Windows

Running record of refactor reviews (same method as the macOS app's `/review-refactors`: the better
long-term design wins, "more work" is no argument). Each run reads this first and updates it at the
end. Entries change status, they are not deleted. IDs are stable and never reused.

Status values: `open` / `proposed` (reported, no decision yet) · `in PR #n` · `applied` · `deferred` · `rejected` · `superseded`.

## Findings

| ID  | Finding | Blast radius | Status | Run | Notes |
| --- | ------- | ------------ | ------ | --- | ----- |
| W1  | **Bug:** settings.json temp file renamed without flush; a crash can leave it empty | self-contained | applied (#89) | 1 | flush before rename; `settings.json.prev` fallback |
| W2  | **Bug:** API key that fails to decrypt becomes "" and the next save wipes the blob | self-contained | applied (#89) | 1 | undecryptable blob kept per key |
| W3  | **Bug:** staged update exe could be swapped between signature check and UAC install | self-contained | applied (#89) | 1 | held open with FileShare.Read until the installer exits |
| W4  | **Bug:** meeting worker copies the glossary off the UI thread while the hotkey adds to it | cross-file | applied (#91) | 1 | copy-on-write list, `Settings.TryAddGlossaryTerm`; kept `List<string>` type, contract by convention |
| W5  | **Bug:** screenshot during Prompt/Template recording cancels the late-copy guard | cross-file | applied (#91) | 1 | `LateCopyWatch` per take; snip's own clipboard write ignored |
| W6  | **Bug:** settings drop-downs save the hovered item (hand list missed Read Aloud + meeting combos) | self-contained | applied (#89) | 1 | every `FluentCombo` on the form |
| W7  | **Bug:** failed settings save not reported | cross-file | applied (#89) | 1 | `Settings.TrySave` with rollback; tour, window, tray |
| W8  | **Bugs:** quit during paste loses clipboard restore; last live insertion forgotten before a refused start; drift measurement not cancelled; malformed 200 reply = "no speech" | cross-file | applied (#89) | 1 | W8a–d |
| W9  | Processing pipeline inside `TrayApp`, reads shared `_take!`; two result paths | hot path | applied (#95) | 1 | `Core.DictationPipeline` → `TakeResult` with one Stop path; TrayApp −295 lines |
| W10 | `Mode` + `RecordingKindName` translated into each other, ~52 branches; ~15 ownerless recording fields | hot path | applied (#97) | 1 | `TakeProfile` table, `RecordingController`, `KeptAudio` (one expiry timer). `StartRecording` stays in TrayApp |
| W11 | One setting = 6 edits in 4 files, default written 3×; tester report misses settings | cross-file | applied (#96) | 1 | descriptor per `Fields` row; bindings by key; catalog ids/titles + report derived. Catalog option/validation logic for model/engine entries still hand-written |
| W12 | Shortcuts: 3 properties + 2 JSON fields + 2 rows each, ~12 edits to add one | cross-file | applied (#94) | 1 | `Dictionary<HotkeyAction, HotkeyBinding>` + `HotkeySlots.All`; JSON unchanged; `get_configuration` lists all 10 |
| W13 | Gemini-or-OpenAI decision repeated; two cloned `SendAsync` retry loops; everything named "Gemini" | cross-file | applied (#92) | 1 | `CloudProvider` table, `CloudHttp.SendWithRetryAsync`, `CloudException`; dead `gemini-3.1-pro` entries removed |
| W14 | Repo slug written several times; `PromptsEqualSwiftSource` matched by line numbers (failing) | self-contained | applied (#89) | 1 | `AppIdentity.GitHubRepo`; match by Swift symbol |
| W15 | **Bug:** a replaced llama-server killed by the old host; old host not disposed | self-contained | applied (#90) | 1 | |
| W16 | **Bug:** local meeting summaries not sized to the context window | self-contained | applied (#90) | 1 | `LocalLlm.ContextTokens` drives `-c` and clipping |
| W17 | **Bug:** meeting audio deleted when the pending WAV cannot be saved | self-contained | applied (#90) | 1 | |
| W18 | Meeting audio written on the capture thread | hot path | applied (#90) | 1 | bounded queue (waits, never drops), writer task owns chunker/partial/WAVs |
| W19 | **Bug:** deleting the streaming chat re-saves it | self-contained | applied (#90) | 1 | |
| W20 | **Bug:** TTS fires every chunk request at once | self-contained | applied (#90) | 1 | ≤ 3 in flight |
| W21 | **Bug:** meeting shutdown not idempotent | self-contained | applied (#90) | 1 | |
| W22 | Two Parakeet load paths; delete without the lock | self-contained | applied (#90) | 1 | |
| W23 | Two `MeetingStore` instances (controller + chat) | cross-file | applied (#90) | 1 | one store, chat listens for changes |
| W24 | One ToolTip per attachment chip | self-contained | applied (#90) | 1 | |
| W25 | **Bug:** download marker written after the zip is deleted | self-contained | applied (#90) | 1 | |
| W26 | **Bug:** meeting mic has no stall watchdog and ignores a stop without exception (dictation got both in ed72581) | hot path | in PR #144 | 2 | `MeetingAudioCapture.cs:100-108`; fixed for good by W29 |
| W27 | **Bugs:** chat link opener allows http (bypasses `NetworkPolicy`); unguarded `Clipboard.SetText` in chat; `SendMessage(int,int)` vs `(IntPtr,IntPtr)`; `RestoreLaterAsync` fire-and-forget without catch | self-contained | in PR #145, #146 | 2 | ChatWindow 385/717/863/869, ClipboardPaster 579-600 |
| W28 | **Bug:** offline dictation strips fillers twice, so no capital after a removed filler ("Gut. und dann.") | hot path | applied (971defd, #148) | 2 | `OfflineTranscriptFinisher.cs:70-76` + `TextCleanup.cs:336`; resolved by W33. Check Mac first |
| W29 | One `MicCapture` (open, lost = error/unexpected stop/stall, level) for dictation, meeting, mic test | hot path | in PR #144 | 2 | 3 `WaveInEvent` copies; fixes drift in both directions (ed72581 vs b1bc674) |
| W30 | ClipboardPaster: 4 pending-restore fields → one `PendingRestore` record; every own write through `CommitOwnWrite`; "user's clipboard" decision once | hot path | applied (930514f, #146) | 2 | the bug class of c7a2c12, 1f4ac31, 3a6d347, 6771bf6 |
| W31 | `SpokenPunctuation`: spoken-command fragments copied into 3–6 regexes each; dead `CommandWords` | self-contained | applied (a80b836, #145) | 2 | db028e9, 63e3c6e, 4f82ae6 each edited every copy; `gun` missing at :116 |
| W32 | Glossary backstops in Core with a `GlossaryIndex` parsed once per take (now 3 parses per live piece) | cross-file | applied (971defd, #148) | 2 | `TrayApp.cs:1526-1532`, test replica |
| W33 | One `Fillers` module, removal once per flow | hot path | applied (971defd, #148) | 2 | depends on W34 deciding where |
| W34 | `TranscriptChain` in Core driven by `TranscriptionPolicy`; one Parakeet decode entry; the 5 call sites and the test replica call it | hot path | applied (971defd, #148) | 2 | depends W32, W33. Surfaces: live fallback skips finisher/gates; meeting chunk = copy of dictation tail; quick-instruction skips refusal check |
| W35 | One WAV header writer + parser in Core (6 writers, 2 parsers) | self-contained | applied (a80b836, #145) | 2 | |
| W36 | Native layer: duplicated P/Invokes into `NativeMethods`; `KeyboardInput` helper (modifier test ×3, key-down ×4); `ForegroundWindow` out of ClipboardPaster | cross-file | applied (930514f, #146) | 2 | |
| W37 | One `HotkeyBox` control (meeting dialog copy lacks OnLeave/Ctrl+Tab/Delete) | cross-file | in PR #166 | 2 | approved; waits for the Welcome-tour parity PRs #110/#111/#115/#117 (same files). SettingsForm 2293-2410 vs MeetingHotkeyDialog 109-181 |
| W38 | Overlays: display-change in `OverlayForm` (toast has none); `LayeredCard` base for pill+toast; `DraggableCard` base for meeting+read-aloud cards | cross-file | in PR #147 | 2 | GridFit fix only in pill; 3 ambers; no high contrast on cards |
| W39 | `ThemedDialog` base for 5 dialogs + `Theme.Changed` so open windows follow light/dark | cross-file | in PR #166 | 2 | approved, same wait as W37; heading font = `Theme.Section`, never disposed |
| W40 | Offline-download status + byte formatting + API-key block shared by WelcomeForm and SettingsForm (Core view model) | cross-file | in PR #166 | 2 | approved, same wait as W37; already drifted (WelcomeForm 464) |
| W41 | Number words from `GermanNumberWords` only (4 lists; fidelity check flags "einundzwanzig"→21) | cross-file | applied (971defd, #148) | 2 | "zwoelf" drift |
| W42 | Live pieces carry chunker facts (`LoudestWindowDb`, `enum CutReason`) instead of recomputing / string reasons | cross-file | applied (971defd, #148) | 2 | |
| W43 | Tier C backlog: `Pcm16` helpers + `CaptureFormat` constant; `LevelHistory`; tour shortcut list from `HotkeySlots`; MCP proposal validation into store; `TextCleanup` leak-phrase table; Parakeet mark alignment; newline predicate; one browser opener; `AppClipboard` privacy policy | mixed | deferred | 2 | done: browser opener (#145, merged), `Pcm16.Peak` + `CaptureFormat` (#144), `LevelHistory` (#147). Approved, not yet done: MCP proposal validation into the store (after W39, same dialog). Magnus to decide: tour shortcut names from `HotkeySlots`, chat copies kept out of Win+V history. Backlog: leak-phrase table, Parakeet mark alignment, newline predicate |
| W44 | Later, only if W30 is not enough: clipboard sequencing in Core over an `IClipboardPort` with a fake | hot path | deferred | 2 | depends W30 |
| W45 | **Bugs (meeting):** PC audio already captured when the output device disappears was thrown away (up to 1 s); silent chunks were deleted without a log line | self-contained | in PR #170 | 3 | the missing sentence of the #112 device tests is not explained by the rebuild (played 4 s and 23 s after it); the new log line gives the level for the next test |
| W46 | **Bugs (chat):** permission card took the keyboard from someone typing; „Erlauben“ worked during a recording; stopping between two tool calls lost the applied one; a broken-off answer vanished | cross-file | in PR #171 | 3 | |
| W47 | `ChatWindow.SendAsync` (~130 lines) owns the turn: partial text, tool rounds, stop, error, usage log. Move it into a Core `ChatTurn` (the Mac has `ChatAgentRunner`); the window only draws | cross-file | open | 3 | the last two bugs of W46 come from here and could only be tested through the real window |
| W48 | "No change while a recording runs" is asked in 4 places (`McpToolContext.CheckWrite`, `McpApprovalDialog.Accept`, `McpService.Undo`, `ChatToolbox.FinishAsync`), glossary replace/remove in the chat only gets it at the end. One guard inside `McpProposalStore.Accept` and `McpConfigApplier` | cross-file | open | 3 | goes with the W43 item "MCP proposal validation into the store" |
| W49 | Meeting chunks are judged silent on the mix of microphone and PC audio with one threshold (-40 dBFS, same as the Mac). Quiet PC audio may fall below it and is deleted | hot path | open | 3 | unproven; first read the "skipped as silent, loudest … dB" lines of a real test (W45), then decide on a separate level for PC audio |
| W50 | Output change: debounce 1 s here, 0.5 s on the Mac; the new device is not captured until then (measured 1.1–1.2 s blind). Open the new loopback first, then close the old one | hot path | open | 3 | same before and after #112 |
| W51 | `foreach (Control c in x.Controls) c.Dispose()` in 3 places (`ChatWindow.Attachments` 174, `ChatWindow.Meeting` 111, `SettingsForm.Commands` 54): disposing removes the control, so every second one is skipped and leaks its handle until the GC | self-contained | open | 3 | from reading, not measured |
| W52 | Permission card cuts the summary after 8 lines without a scroll bar; five settings with wrapped lines in a narrow window could hide the last one | self-contained | open | 3 | from reading, needs a screenshot at the smallest window size |

## Swept areas

| Area | Last swept | At commit | Notes |
| ---- | ---------- | --------- | ----- |
| `TrayApp`, `Settings*`, `SettingsForm*`, `UpdateInstaller`, `DpapiProtector`, `ClipboardPaster`, `GeminiClient`/`OpenAiClient`/`CloudApi`, `Mcp*` | run 1 | `523a520` | W1–W14 |
| `ChatWindow*`, `MeetingController`, `MeetingStore`, `LiveMeetingSession`, `ReadAloud*`, `TtsClient`, `Core/Offline/**`, `OfflineEngine` | run 1 | `523a520` | W15–W25 |
| Overlays (`RecordingOverlay`, `Toast`, `MeetingOverlay`, `ReadAloudOverlay`, `OverlayForm`, `LayeredWindow`), dialogs, `WelcomeForm`, `SettingsUi` | run 2 | `93e1e6e` | W37–W40, part of W43 |
| Text chain: `TextCleanup`, `LiveDictation`, `SpokenPunctuation`, `GermanNumberWords`, `ParakeetPunctuationTiming`, guards, `GlossaryPrompt`, `DictationPipeline`, `TranscriptionPolicy`, `LocalEngines`, `LiveRun` | run 2 | `93e1e6e` | W28, W31–W34, W41–W42. Mac source not on this PC; parity from code comments |
| Audio capture (`MicAudioSource`, `MeetingAudioCapture`, `Microphones`, `AudioSource`, chunkers, `RecordingCheckpoint`, `SpeechGate`/`SileroVad`) and native input (`ClipboardPaster`, `HotkeyService`, `NativeMethods`, `FocusedTextContext`) | run 2 | `93e1e6e` | W26–W27, W29–W30, W35–W36, W44 |
| `ChatWindow` (core, Tools, Improve, Attachments), `ChatToolbox`, `ChatClient`, `SettingsTransfer`, `McpService`, `Core/Mcp` proposal store + applier; PC audio path of `MeetingAudioCapture` / `LiveMeetingSession` | run 3 | `5556b1a` | W45–W52, bugs first. No finding in `SettingsTransfer` and `McpService` |

## Not yet swept

- `Core/Mcp/**` beyond the proposal store and the applier (swept in run 1 at `523a520`).
- `Chat.cs`, `ChatWindow.Meeting.cs`, `MeetingStore`.
- `tools/` (release, VM scripts), `.github/workflows/`, the UiTests project.

## Run log

- Run 1 (2026-11-24, base `523a520`): two Opus sweeps, W1–W25, Magnus: "fix all". Bugs first (#89, #90, #91), then refactors W13 → W12 → W9 → W11 → W10 one at a time (each touches TrayApp or Settings). Typed by Grok 4.7 (#89, #90) and Sonnet 5.5 after Grok's daily cap (#91–#97), reviewed by Opus 5.5. Bug fixes released as v0.7.18, refactors as v0.7.19. Lesson: batch A silently left out W4/W5; check every ID of a batch against the PR before closing it.
- Run 2 (2026-12-08, base `93e1e6e`): W1–W25 confirmed merged (#89–#97). TrayApp/Settings/SettingsForm skipped as just refactored; triage picked the unswept high-defect areas (text chain: TextCleanup 11 fixes, LiveDictation 10, SpokenPunctuation 9; ClipboardPaster 21; overlays/dialogs). Three Opus sweeps, key claims spot-checked. W26–W44 reported. Magnus 2026-12-08: "apply all", W34 behaviour kept (divergences as table rows), one PR per hot-path area with needs-device-test, only the safe W43 items. First attempt died on the usage limit; restarted 2026-12-11 from `4eb602b` in worktrees C:\wsw-*, typed by Sonnet 5.5, reviewed by Opus 5.5: #144–#148, all on `hold` because a coordination session put the open Mac-parity PRs on the same files first (rebase after they merge). W28 checked against the Mac source (`OfflineTranscriptFinisher.swift` uses the shared capitalising filler filter). 2026-12-12: #145, #146, #148 rebased after the merge train (#148 kept main's R287 glossary echo gate); Magnus confirmed W28 ("wie am Mac"). 2026-12-22: after the tour PRs merged, W37/W39/W40 opened as #166 (meeting dialog uses HotkeyBox; ThemedDialog + Theme.Changed; Core OfflineDownloadStatus/ByteSize; API-key block was already shared, left as is).
- Run 3 (2026-12-29, base `5556b1a`): bug sweep over the chat, MCP and settings-transfer code that grew since 8 December, plus the open question from the #112 device tests. Two draft PRs (#170 meeting, #171 chat), no refactors built; W47–W52 are proposals.
