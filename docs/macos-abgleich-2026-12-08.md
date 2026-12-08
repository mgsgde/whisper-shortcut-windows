# Mac-Abgleich 08.12.2026: Mac-PRs #573–#638 (v9.08 → v9.17) gegen Windows

Stand: Windows `origin/main` = 93e1e6e (0.7.19) plus die offenen Windows-PRs #87, #101, #102, #103. Mac-Quelle:
`mgsgde/whisper-shortcut` f6db4baa (v9.17, PRs bis #631 gemergt; #633, #636, #637 offen und als Diff gelesen).
Geprüft am Quellcode beider Seiten von vier Opus-Sweeps (A Overlay/Fokus/Zwischenablage/Update, B Diktat/Modelle/Text,
C Einstellungen/Chat/MCP, D Schnellanweisungen und Mac-Refactor-Lauf 24); die Kernaussagen zu #595/#596, #596b, R282,
R243, #590 und R287 sind danach von Hand im Windows-Code nachgeprüft. Nichts davon ist auf einem Gerät getestet.

Anschluss an [`macos-abgleich-2026-11-23.md`](macos-abgleich-2026-11-23.md) (#348–#572), gleiche Spalten und Statuswörter;
neu ist **entfällt** = der Fehler kann auf Windows nicht auftreten.

**Ergebnis:** 14 Zeilen „fehlt“ in 10 Arbeitspaketen, 3 Entscheidungen für Magnus. Der große Rest sind Mac-Fokus- und
Space-Fehler, die Windows nicht haben kann (Overlays nehmen nie den Fokus, `OverlayForm.cs:36`), und Funktionen, die
Windows bewusst oder noch nicht hat (Chat-Werkzeuge, Nur-Diktieren-Modus, Schreibstil, Interaktionsprotokoll).

## Reihenfolge (je ein kleiner PR)

1. **R287, Glossar-Echo-Prüfung bei Gemini 3.5 Transcribe (S).** Kommt mit PR #103 auf Windows an: Das Modell bekommt
   kein Glossar, `DiscardGlossaryEcho` und das Abschneiden am Ende laufen trotzdem (`TrayApp.cs:1501-1506`,
   `TranscriptionPolicy.cs:37`). Ein Diktat nur aus einem Glossarwort wird verworfen und neu gesendet, Glossarwörter am
   Satzende können fehlen. Fix wie Mac #633: Backstops nur, wenn das Modell das Glossar bekommen hat. Gleich mit:
   Meeting-Abschnitte mit `gpt-transcribe` (`SendKeywords=false`, aber `EchoStrip=true`).
2. **#611 + R240, Silero vor „Text bearbeiten“ (M).** Anweisung nur aus Geräusch + Markierung = das Modell schreibt den
   Text auf eigene Faust um (`DictationPipeline.cs:154-156`, `FillerOnlyInstruction.Is("")` = false). Dazu R240: Silero
   nicht beim Start laden, Abschalter `WSW_SPEECH_GATE=0` vor dem Download prüfen (`SpeechActivityGate.cs:21,33`).
3. **R243, geleakter Planungstext bei allen Anbietern (S).** `StripLeakedPlanning` läuft nur in `GeminiClient.cs:531`
   und kennt den Fall „Planungsabsätze, Leerzeile, Antwort“ in einem String nicht; OpenAI und das lokale Modell bekommen
   keinen Strip.
4. **R282, PC-Ton im Meeting nach Gerätewechsel (S).** `SystemAudioRebuild.cs:34` gibt nach 0,5/1/2 s auf, bis zum
   nächsten Ausgabewechsel bleibt der PC-Ton weg. Mac #636: weitere Versuche nach 10/30/60 s.
5. **#609, „Diktat bereinigen“ (M, `hold` bis Magnus es gesehen hat).** Optionaler zweiter Schritt, ab Werk aus. Das
   Gegenstück zu 3.5 Transcribe, das weder Prompt noch Glossar nimmt.
6. **#590, Problembericht zu „Text bearbeiten“ (S).** Es fehlen „Markierung: keine“ und das Programm im Vordergrund
   (`ResultReport.cs:91`).
7. **#587, stille Updates auf „Neueste“ (M).** Erst nach PR #87 (beide fassen `UpdateService.cs` an).
8. **#614/#617/#619, Beschriftungen in der Descriptor-Tabelle (M).** Eine Quelle für Einstellungen und MCP; heute gehen
   alle An/Aus-Einstellungen ohne Beschreibung an KI-Apps, MCP-Titel weichen von den UI-Titeln ab.
9. **#589 mit #546/#560, Pill und Karte ziehen (M).** Muster in `ReadAloudOverlay.cs:243-269`. Mit der UI-Session
   abstimmen.
10. **#594a/b, Pill schon beim Tastendruck (M/S).** Vorher die Logzeile „overlay after … microphone … ms“
    (`TrayApp.cs:935`) von echten Headsets ansehen.

**Entscheidung Magnus:**
- **#596b:** Windows setzt jede Zwischenablage-Änderung in den 3 s nach der Wartezeit als „späte Kopie“ zurück, auch
  eine eigene Kopie des Nutzers (`ClipboardPaster.cs:687-707`). Der Mac loggt nur noch.
- **#616/#615:** App-Index im Chat (der Chat kennt Funktionen, Einstellungen, aktuelle Werte) und „Im Chat fragen“ an
  jedem Abschnitt. L; der Index ginge auch ohne Chat-Werkzeuge.
- **#608 in PR #103:** freigegeben (PR-Text). Zur Kenntnis: Der Windows-Standardanbieter ist Gemini, neue Nutzer
  diktieren damit ab Werk ohne Glossar und ohne Prompt; auf dem Mac trifft das nur Nutzer mit nur einem Gemini-Schlüssel.

## A. Overlay, Fokus, Zwischenablage, Vorlesen, Update

| Mac-PR | Was (kurz, deutsch) | Windows | Status | Größe/Notiz |
|---|---|---|---|---|
| #574 | Ergebnis-Popup auch über Vollbild-Apps | `OverlayForm.cs:36` (WS_EX_TOPMOST für alle Overlays), `Toast.cs:107` | entfällt | Keine Spaces. Nicht auf einem Gerät geprüft: exklusives DirectX-Vollbild, Citrix/RDP im Vollbild, virtuelle Desktops |
| #581a | Pill/Karte bei jedem Zeigen neu gebaut (Vollbild-Space) | `RecordingOverlay.cs:369-372` | entfällt | NSPanel-Space-Zugehörigkeit, nur macOS |
| #581b | Mehr Diagnose in der PILL-Logzeile | – | n/a (Mac-Tooling/Docs) | |
| #586 | Pill auf dem Bildschirm des eigenen vorderen Fensters | `RecordingOverlay.cs:346`, `Toast.cs:107` (`Screen.FromHandle(GetForegroundWindow())`) | entfällt | Windows nimmt direkt das Vordergrundfenster, auch das eigene |
| #587 | Kanal „Latest“: Update lädt im Hintergrund, installiert still nach 2 min ohne Eingabe, App startet neu; Erklärtexte | `UpdateService.cs:3-7` (nichts ohne Klick), `:49` `IsIdle`, `NativeMethods.cs:70` `IdleMilliseconds()` | fehlt | M. Swift: `UpdaterService.swift` (`applyChannelPolicy`, `beginSilentInstall`, `trySilentInstall`, 60-s-Takt, `appBusy`), `UpdatesSection.swift`. Windows: `UpdateService.cs`, `UpdateDialog.cs` (Install ohne Fenster herauslösen), `UpdateInstaller.cs`, Updates-Abschnitt. Nach PR #87 |
| #589 | Dictate-Prompt-Karte ziehen wie die Pill | `RecordingOverlay.cs:809-845` (nur Hover/Klick) | fehlt | M. Pill ist auf Windows auch nicht ziehbar (Mac #546/#560). Swift: `RecordingIndicatorWindow.swift` (`handleDrag`, `canDrag`, `DragGripView`) |
| #594a | Pill/Karte schon beim Tastendruck, Balken gedimmt, nach 2 s ohne Mikro weg | `TrayApp.cs:909` (Mikro synchron), erst `:930` `ShowRecording` | fehlt | M. Erst Logzeile `TrayApp.cs:935` auswerten. Swift: `MenuBarController.swift` (`startRecording`, Watchdog), `RecordingIndicatorWindow.swift` (`isPending`) |
| #594b | Kein Einblenden beim Erscheinen | `RecordingOverlay.cs:371,436` (0,18 s) | fehlt | S. Ändert den Mac-Look von 2603e7c |
| #594c | Statusmenü-Neuaufbau nach der Pill | `TrayApp.cs:926` | unklar | Tray-Menü wird nicht schwer neu gebaut; nur über Log-Zeitstempel zu klären |
| #595a | Karte nimmt Fokus erst nach dem Auswahl-⌘C | `OverlayForm.cs:36,46-50`, `TrayApp.cs:870` | entfällt | Overlays nehmen nie Fokus |
| #595b | Feldtext-Lesen fragt die App vom Tastendruck | – | Feature fehlt auf Windows ganz | „Feldtext mitschicken“ gibt es nicht (§3, Patientendaten) |
| #595c | Wartende Wiederherstellungen werden vor Strg+C / Live-Start ungültig | `ClipboardPaster.cs:266-274`, `:623-631`, `:585` | schon da | |
| #596a | Glossar-Kürzel verwirft nur den eigenen Wiederherstellungspunkt | `TrayApp.cs:1579`, `ClipboardPaster.cs:611-680` | entfällt | Kein geteilter Punkt, Glossar nie parallel zu einem Lauf |
| #596b | Später Zwischenablage-Wechsel nach der Wartezeit nur noch geloggt | `ClipboardPaster.cs:687-707` (wird zurückgesetzt) | unklar | Entscheidung Magnus, siehe oben |
| #596c–f | Fokus der Vorlese-Pill, Fokus-Rückgabe, Tasten-Warteschlange, Space-Recovery | `ReadAloudOverlay.cs:9`, `OverlayForm.cs:46-50` | entfällt | Kein Fokus, keine Spaces |
| #627 | Vorlesen: ladende Qwen3-Stimme blockiert Diktieren nicht | `Core/ReadAloud.cs:51` (SAPI) | bewusst anders | §8: offline mit Windows-Stimmen |

## B. Diktat, Modelle, Text

| Mac-PR | Was (kurz, deutsch) | Windows | Status | Größe/Notiz |
|---|---|---|---|---|
| #575 | Diktat im Meeting schlägt fehl: Audio bleibt, „Erneut versuchen“ | `TrayApp.cs:485-503`, `:1390`, `:1395`, `:1158-1164` | entfällt | Kein eigener Meeting-Segment-Pfad; normales Diktat mit KeptAudio. `MeetingController`-Recorder nicht gelesen |
| #576-R240 | Silero nicht beim Start laden; nie bei Kill-Switch/Offline | `TrayApp.cs:138`, `:1515-1519`; `SpeechActivityGate.cs:21,33` | fehlt | S. Offline wird schon übersprungen. Swift: `SpeechActivityGate.swift`, `FullApp.swift`. Mit #611 |
| #576-R241 | Ein Startpfad für Dictate Prompt (Vorlesen mit Anweisung, Nur-Diktat) | – | Feature fehlt auf Windows ganz | Beim Port von #441 mitnehmen |
| #576-R243 | Planungstext auch aus einem einzelnen String, für alle Anbieter | `TextCleanup.cs:189-209`, nur `GeminiClient.cs:531`; `DictationPipeline.cs:349` | fehlt | S. Swift: `LeakedThoughtStrip.swift`, `SpeechService.swift` (`cleanedDictatePromptText`). Windows: `TextCleanup.cs`, `DictationPipeline.cs` |
| #576-R245 | Modell-Import überspringt Symlink-Zyklen | – | Feature fehlt auf Windows ganz | Kein Import aus Ordnern |
| #576-R246/R247/R230 | Refaktor Chat-Modell, Statusmenü-Tags, Fensterbild | – | n/a (Mac-Tooling/Docs) | |
| #604 | GPT Transcribe durch den Füllwort-Filter | `DictationPipeline.cs:119-123`, `TextCleanup.cs:336` | schon da | Läuft für jede Engine |
| #608 | Gemini 3.5 Transcribe ersetzt 3.8 Flash, wird Gemini-Standard | PR #103 (9e3dbd5) | in PR #103 | Vollständig. Abweichungen: unbekannte IDs → 3.5 Transcribe (Mac: Rohwert + Reconciler); Beschreibung ergänzt „und das Glossar“; #609 ändert den Warntext später noch einmal. Folgefehler R287 siehe D |
| #609 | „Diktat bereinigen“: zweiter Schritt mit schnellem Textmodell, ab 4 Wörtern, Timeout 2,5 s + 0,02 s/Wort, ab Werk aus | – | fehlt | M. Swift: `DictationCleanup.swift` (Prompt wörtlich), `MenuBarController.swift`, `SpeechToTextSettingsTab.swift`, `SettingsConfiguration.swift`, `RecordingIndicatorWindow.swift` (Pill „Bereinige …“). Windows: `DictationPipeline.cs`, `Settings*.cs`, `SettingsForm.cs`, Pill |
| #610 | Benchmark-Skript | – | n/a (Mac-Tooling/Docs) | |
| #611 | Dictate Prompt: ohne Sprache (Silero) kein Modellaufruf; Silero lädt beim Tastendruck, bis 1 s warten | `DictationPipeline.cs:154` (nur Pegel), `TranscriptionPolicy.cs:39`, `FillerOnlyInstruction.cs:23` | fehlt | M. Swift: `SpeechService.swift` (`promptSpeechGateApplies`), `SpeechActivityGate.swift` (`decide(waitForLoad:)`). Windows: `DictationPipeline.cs`, `SpeechActivityGate.cs`, `TrayApp.cs` |
| #612 | Offline-Whisper: Glossar nur bei ≤ 30 s | – | Feature fehlt auf Windows ganz | Offline nur Parakeet (Hotwords) |
| 2b878a56 | Modell-Audit 01.12. | – | n/a (Mac-Tooling/Docs) | Kein App-Code |

## C. Einstellungen, Chat, MCP, Problem melden

| Mac-PR | Was (kurz, deutsch) | Windows | Status | Größe/Notiz |
|---|---|---|---|---|
| #577-R223 | Einwilligungstext Feldtext/Fensterbild aus einer Quelle | `Settings.Fields.cs:402-403` | bewusst anders | Nur selbst aufgezogenes Bildschirmfoto (Patientendaten) |
| #577-R225/R226 | Nur-Diktieren-Modus: Bereitschaftsprüfung, Plan | – | Feature fehlt auf Windows ganz | Wie #463/#464 |
| #577-R227 | Token-Reparatur ohne stabilen Programmpfad überspringen | `McpClientSetup.cs:70-75` (`command = "npx"`) | entfällt | Wird mit dem Port von #373 (ohne Node.js) relevant |
| #577-R231 | Advisor: „Nicht mehr zeigen“ pro Modellpaar | – | Feature fehlt auf Windows ganz | Kein SettingsAdvisor |
| #577-R84/R228/R229 | Umbau | – | n/a (Mac-Tooling/Docs) | |
| #578-R260 | Dev-Build wartet auf das Ende der Release-Version | `InstanceSignals.cs:61-75`, `Program.cs:51` (Mutex) | entfällt | |
| #578-R261/R262/R265 | MCP-Vorlagen: immer Freigabe, Vergleich Name + Anweisungen, gelöschte nicht neu anlegen | `McpConfigTools.cs:243` (TODO) | Feature fehlt auf Windows ganz | Beim Port des Vorlagen-Werkzeugs (#496) mitnehmen (`allowCreate`) |
| #578-R263 | Schreibstil ersetzt nur geänderte Zeilen | – | bewusst anders | §8: kein Schreibstil |
| #578-R264/R266 | Umbau; Hand-Cursor der Pill | `RecordingOverlay.cs:814` | entfällt | |
| #579 | ChatToolSpec-Tabelle, Trello pro Aufruf | `ChatClient.cs:116` (nur `google_search`) | Feature fehlt auf Windows ganz | Hängt an #424 |
| #588 | Kontaktadresse mail@magnus-goedde.de | `FeedbackLinks.cs:7`; PR #101 (6836fc7) | in PR #101 | Alle Anzeigeorte lesen die Konstante |
| #590 | Problembericht zu Dictate Prompt: Markierung (auch „keine“), Anweisung, App im Vordergrund, Schreibstil | `ResultReport.cs:88-110`, `TrayApp.Feedback.cs:56-66`, `ResultHistory.cs:8-9` | fehlt | S. Es fehlen „Markierung: keine“ und die App im Vordergrund (`FocusedTextContext.ProcessName`). Swift: `DictationReport.swift` (`promptContextLines`). Schreibstil: bewusst anders |
| #597 | Veraltete Client-Tokens ohne Ordner-Bookmark reparieren | `McpService.cs:337-355`, `McpClientSetup.cs:108-118` | entfällt | Keine Sandbox |
| #598 | Gemini-Chat: Modell-Turn wörtlich mit Call-IDs | `ChatClient.cs:116` | entfällt | Keine Funktionsaufrufe |
| #614 | Titel und Beschriftungen in einer Tabelle für Einstellungen, Chat, MCP | Titel in `Settings.Fields.cs` (W11), Beschriftungen fest in `SettingsForm*.cs`; `McpSettingsCatalog.cs:137-367`, `:211-216` | fehlt | M. Swift: `Settings/Shared/SettingTexts.swift`, `MCPSettingsCatalog.swift`. Windows: `Settings.Descriptors.cs` (Spalte `Caption`), `SettingsForm*.cs`, `McpSettingsCatalog.cs` |
| #615 | „Im Chat fragen“ an jedem Abschnitt | `Chat.cs:420-425` | Feature fehlt auf Windows ganz | L, mit #616. Entscheidung Magnus |
| #616 | Ständiger App-Index im Chat | `Chat.cs:420ff` | Feature fehlt auf Windows ganz | L. Swift: `ChatAppIndex.swift`, `OfflineChatAppContext.swift` |
| #617, #619 | Beschriftungen für 19 + 14 weitere Einstellungen | wie #614 | fehlt | In #614 enthalten; `inIndex` hängt an #616 |
| #618 | Warnung schwaches Modell nur vor Änderungen | – | Feature fehlt auf Windows ganz | Hängt an #424/#559 |
| #620 | Chat liest das Nutzungsprotokoll | – | bewusst anders | §8: kein Interaktionsprotokoll |

Beschriftungen im Vergleich (Mac-Tabelle: 41 Einträge): 13 auf Windows gleichwertig; inhaltlich anders sind Sprache
(Windows „gilt nur für OpenAI“, Mac rät zu fester Sprache bei kurzen Diktaten), Meeting-Transkriptionsmodell (ohne den
Hinweis auf das Diktiermodell) und Meeting-Zusammenfassungsmodell; „Stimme“ hat keine Beschriftung
(`SettingsForm.ReadAloud.cs:88`); rund 20 gehören zu Funktionen, die Windows nicht hat.

## D. Schnellanweisungen und Mac-Refactor-Lauf 24 (R282–R297)

| Mac-PR / R-Nr. | Was (kurz, deutsch) | Windows | Status | Größe/Notiz |
|---|---|---|---|---|
| #621 | Eigene Schnellanweisungen immer auf der Karte | `Core/QuickActionCard.cs:21-30` | schon da | Gelernte gibt es nicht |
| #622 | Schalter „gelernte“ grau bei drei eigenen | – | bewusst anders | Kein Interaktionsprotokoll |
| R282 (#636) | Systemton-Neuaufbau gibt nach drei Versuchen auf | `Core/SystemAudioRebuild.cs:34,60`, `MeetingAudioCapture.cs:321,488`, `MeetingController.cs:409` | fehlt | S. Weitere Versuche 10/30/60 s (`LiveMeetingSession.swift`, `scheduleSystemAudioRebuildRetry`). Szenario aus dem Code abgeleitet, nicht reproduziert |
| R283 (#636) | Schreibfehler am Transkript löscht Text und WAV | `Core/LiveMeetingSession.cs:470-473`, `:496-510` | schon da | Offen: Wirft `WriteDto` nach dem Anhängen (`MeetingStore.cs:374`), kann der Text beim Neuversuch doppelt stehen |
| R284 (#636) | Verwaiste WAV nach fehlgeschlagenem letztem Abschnitt | `Core/LiveMeetingSession.cs:334-349`, `:398-416` | entfällt | Kein Rekorder pro Datei |
| R285 | Fortsetzen liest doppelt | – | Feature fehlt auf Windows ganz | Kein Fortsetzen |
| R286 (#633) | 3.5 Transcribe verliert Sprecherlabels | – | entfällt | Keine Sprecherlabels |
| R287 (#633) | Glossar-Echo-Prüfung für ein Modell ohne Glossar | `TrayApp.cs:1501-1506`, `TranscriptionPolicy.cs:37,43` | fehlt | S. Auf `main` nur Meeting-Abschnitte mit `gpt-transcribe`; mit PR #103 jedes Diktat mit 3.5 Transcribe. Gehört zu W32/W34 |
| R288 (#633) | Jeder Dictate-Prompt-Druck lädt Silero | `TrayApp.cs:1515-1519`, `Settings.cs:129` | entfällt | Beim Port von #611 nicht einbauen |
| R289–R292 | Nachbearbeitung je Weg, toter Zweig, MCP `dictation.cleanup`, Test-Host | – | n/a (Mac-Tooling/Docs) | R290/R291 beim Port von #609 beachten |
| R293 (#637) | Wiederherstellungspunkt einer abgelösten Einfügung nie verbraucht | `ClipboardPaster.cs:266-277`, `:579-588` | schon da | Sequenznummern; W30 bleibt sinnvoll |
| R294–R297 (#637) | Fokus der Karte, Watchdog der Pill | `RecordingOverlay.cs:13`, `TrayApp.cs:1579` | entfällt | R297 beim Port von #594a beachten |

## Nicht einzeln geprüft

Mac-Werkzeuge und Doku: #580, #582–#585, #591–#593, #599–#603, #605–#607, #613, #628–#631. Offen oder geschlossen ohne
Merge: #573, #623–#626, #632, #634, #635, #638 (#624/#625 Vorlese-Stimme und Meeting-Zusammenfassung beim nächsten
Abgleich ansehen).
