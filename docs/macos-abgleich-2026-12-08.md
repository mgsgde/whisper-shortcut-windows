# Mac-Abgleich 08.12.2026: Mac-PRs #570–#631 (v9.08 → v9.17) gegen Windows

Stand: Windows `origin/main` = 93e1e6e (0.7.19). Mac-Quelle: `mgsgde/whisper-shortcut` `origin/main` = f6db4ba (nach #631).
Grundlage: `gh pr list -R mgsgde/whisper-shortcut --state merged --search "merged:>=2026-11-23"` = 56 PRs (#570 stand schon
im Abgleich vom 23.11. und ist hier noch einmal geprüft). Je PR wurden Beschreibung und Diff gelesen und das Verhalten im
Windows-Code gesucht (Funktion gelesen, nicht nur ein Wort gesucht). Danach sind die „fehlt“/„unklar“-Zeilen der Tabelle vom
23.11. neu geprüft (Abschnitt unten), weil seitdem die Windows-PRs #79, #80, #81 und #91 vieles davon erledigt haben.

Zähler (56 PRs): Mac-Werkzeug-Doku 22, schon da 9, bewusst anders 13, teilweise 4, fehlt 5, offener Windows-PR 2, in Arbeit 1.

Lesehilfe: **schon da** = Windows verhält sich gleich (Beleg in der Spalte Windows). **teilweise** = ein Teil fehlt (steht in
der Notiz). **bewusst anders** = §8 in `docs/macos-referenz.md` oder die Mac-Funktion gibt es auf Windows absichtlich nicht.
**Mac-Werkzeug-Doku** = Build, CI, Tests, Doku, Abhängigkeiten, kein App-Verhalten. **fehlt** = Windows hat die Funktion, aber
nicht diese Änderung. **offener Windows-PR #n** = PR liegt vor, wartet auf Gerätetest. **in Arbeit** = wird heute in einer
parallelen Session gebaut. Größe S/M/L und Nutzen nur bei Lücken.

| Mac-PR | Was (kurz, deutsch) | Windows | Status | Größe/Notiz |
|---|---|---|---|---|
| #570 | Dictate Live mit Cloud-Modellen (Stücke parallel hochladen, in Sprechreihenfolge einfügen) | `LiveDictation.UnavailableReason` (Core/LiveDictation.cs:169) verlangt Parakeet; `LiveDictationSession` hat nur eine serielle Kette; SettingsForm ersetzt Cloud durch Parakeet | fehlt | L, hoch (ohne Parakeet kein Live). Swift: LiveDictation.swift, LiveDictationSession.swift (decodesConcurrently), MenuBarController.swift, SpeechToTextSettingsTab.swift. Windows: Core/LiveDictation.cs, LiveRun.cs, TrayApp.cs (`StartLiveDictation`, `LiveUnavailable`), SettingsForm.cs. Cloud-Pfad = `TranscribeOnlineAsync` mit Silero-Gate. |
| #572 | FluidAudio 0.18.4 | - | Mac-Werkzeug-Doku | Abhängigkeit (Parakeet läuft auf Windows über sherpa-onnx) |
| #574 | Ergebnis-Popup über Vollbild-Apps | `Toast : OverlayForm`, `WS_EX_TOPMOST` (OverlayForm.cs:33) | schon da | Windows hat keine Spaces |
| #575 | Diktat im Meeting scheitert: Audio behalten, „Erneut versuchen“ | Diktat ist ein eigener Take, Audio in `KeptAudio`, Retry über Meldung und Tray (`TrayApp.RetryLast`) | schon da | Eine parallele Session hat heute bestätigt, dass es geht; kleiner Rest (Zustand „Beschäftigt“) ist dort in Arbeit |
| #576 | Refactor-Runde 21 B (R240, R241, R243, R245–R247, R230) | R240 (Silero nicht im Offline-Modus): `TrayApp.PrepareSpeechGate` überspringt lokal. R243: `TextCleanup.StripLeakedPlanning` läuft nur in `GeminiClient.cs:531`, nicht für OpenAI und lokales LLM; Variante „Planungsabsätze, Leerzeile, Antwort“ fehlt auch bei Gemini | teilweise | R243: S, mittel (mit OpenAI/Offline-LLM kann ein englischer Planungsblock eingefügt werden). Swift: LeakedThoughtStrip.swift (answerAfterBlankLine), SpeechService.swift. Windows: `TextCleanup.StripLeakedPlanning`, `NormalizeReply`, Antwortpfad in `DictationPipeline` für OpenAiClient/LocalLlmClient. R245 (Modell-Import), R241/R246/R247/R230 ohne Windows-Gegenstück |
| #577 | Refactor-Runde 21 A (MCP, Einstellungen, Nur-Diktieren; R223, R225–R229, R231, R84) | Windows hat weder Nur-Diktieren, Feldtext-/Fensterbild-MCP-Einstellungen, SettingsAdvisor noch Telemetrie; Claude-Desktop-Eintrag ist fest `npx` | bewusst anders | nichts zu tun; R227 erledigt sich mit #373 |
| #578 | Refactor-Runde 21 D (MCP-Vorlagen und Schreibstil nur als Vorschlag, R260–R266) | keine Vorlagen-/Schreibstil-MCP-Werkzeuge (`McpConfigTools.cs:27`), kein Schreibstil (§8) | bewusst anders | Wenn Windows Vorlagen-Werkzeuge bekommt (#496): gleich als Vorschlag mit Freigabe bauen (R261, R262, R265) |
| #579 | Eine `ChatToolSpec`-Tabelle; Trello schreibt nur mit Freigabe je Aufruf | Chat ohne Werkzeuge und Dienste | bewusst anders | §8 |
| #580 | Refactor-Ledger Lauf 23 | - | Mac-Werkzeug-Doku | |
| #581 | Dictate-Prompt-Karte über Vollbild-Apps | `RecordingOverlay : OverlayForm` (TOPMOST, NOACTIVATE) | schon da | keine Spaces auf Windows |
| #582 | Test wartet auf Meeting-Abschluss; App-Store-Job | - | Mac-Werkzeug-Doku | |
| #583 | dev-daily: Log, wenn CI den Dev-Build hält | - | Mac-Werkzeug-Doku | |
| #584 | Test: echter NSSpellChecker nur außerhalb hermetischer Läufe | - | Mac-Werkzeug-Doku | |
| #585 | App-Store-Job: pkgutil im PATH | - | Mac-Werkzeug-Doku | |
| #586 | Pill auf dem Bildschirm des eigenen fokussierten Fensters (Chat/Einstellungen) | `Screen.FromHandle(GetForegroundWindow())` (RecordingOverlay.cs, ReadAloudOverlay.cs, Toast.cs); eigene Fenster sind normale Vordergrundfenster | schon da | auf zwei Bildschirmen nicht am Gerät getestet |
| #587 | Kanal „Neueste“: Updates still installieren, wenn der Rechner 120 s ruht | `UpdateService` lädt und installiert nur nach Klick; `_idle` heißt nur „keine Aufnahme“, kein Benutzer-Leerlauf; offener PR #87 ändert das nicht | fehlt | M, mittel (spart Klicks; exe-Tausch + Neustart riskanter als Sparkle, betrifft nur „Neueste“). Swift: UpdaterService.swift, UpdatesSection.swift, MenuBarController.swift. Windows: UpdateService.cs, UpdateInstaller.cs, UpdateDialog.cs, Leerlauf per `GetLastInputInfo`. Gerätetest nötig. Erst nach #87 |
| #588 | Kontaktadresse mail@magnus-goedde.de statt Gmail | Core/FeedbackLinks.cs | offener Windows-PR #101 | |
| #589 | Pill und Karte ziehen, Position bleibt | `RecordingOverlay` ohne Ziehen, immer unten mittig (`Present`); nur `ReadAloudOverlay` ist ziehbar (`_userLocation`) | fehlt | M, niedrig. Swift: RecordingIndicatorWindow.swift. Windows: RecordingOverlay.cs (`OnMouse*`, Griff, `Present`), Position in Settings. Klickdurchlässige Zustände beachten; Gerätetest. Steht auch in `plan-mac-angleich.md` als offen |
| #590 | Problembericht zeigt, was ein Dictate-Prompt-Lauf gesendet hat | `ResultReport.PromptBody` (Core/ResultReport.cs:88) zeigt Anweisung, Auswahl-Auszug, Antwort, Schnellanweisung, Modell, Screenshot, frühere Runden; Vordergrund-App fehlt (`PromptResult` hat kein Feld) | teilweise | S, niedrig: Prozessname des Einfügeziels in `PromptResult` und Bericht. Schreibstil-/Gedächtnis-Zähler entfallen (§8). Swift: DictationReport.swift, TranscriptionHistoryStore.swift. Windows: Core/ResultHistory.cs, Core/ResultReport.cs, DictationPipeline |
| #591 | App-Store-Job: `--notes-file` | - | Mac-Werkzeug-Doku | |
| #592 | Speicherplatzprüfung liest echte Platte nicht in Tests; „important usage“ 0 → normale Kapazität | `ModelDownloader.FreeBytes`/`CheckFreeSpace`: unbekannt → Download läuft | schon da | macOS-API-Detail |
| #593 | build-lock mit sabaki | - | Mac-Werkzeug-Doku | |
| #594 | Pill erscheint schon beim Tastendruck („wartet“), bevor das Mikro läuft | `TrayApp.StartRecording` startet erst `Audio.Start()` (TrayApp.cs:909), dann `_overlay.ShowRecording` (:930); kein Wartezustand, 0,18 s Einblenden | fehlt | M, mittel. Erst die Logzeile „overlay after X ms (setup, microphone)“ auf echten PCs ansehen: lohnt nur, wenn der WASAPI-Start spürbar dauert. Swift: RecordingIndicatorWindow.swift, MenuBarController.swift, ChunkedDictateRecorder.swift. Windows: TrayApp.cs (`StartRecording`), RecordingOverlay.cs (Phase „wartet“, Watchdog). Gerätetest |
| #595 | Karte/AX-Lesen stehlen die Auswahl-Kopie nicht; Zwischenablage-Rennen | Overlay nimmt nie den Fokus (`WS_EX_NOACTIVATE`); `ClipboardPaster` übernimmt beim neuen Einfügen den ausstehenden Restore (ClipboardPaster.cs:162–176, 625–633) | schon da | Fokusteil auf Windows nicht möglich |
| #596 | Weitere Fokus-/Zwischenablage-Rennen (Vorlesen-Pill, Karte, Glossar) | wie #595; Glossar-Kürzel nutzt denselben Restore-Pfad; späte Kopie stellt bewusst noch wieder her (`WatchLateCopyAsync`, PR #91) | schon da | |
| #597 | MCP: veraltete Client-Tokens ohne Ordner-Lesezeichen reparieren | keine Sandbox, kein Lesezeichen | bewusst anders | Mac-Sandbox |
| #598 | Gemini-Chat: Modell-Turn mit Aufruf-IDs unverändert zurückgeben | Chat ohne Werkzeug-Aufrufe | bewusst anders | §8 |
| #599 | Doku: fertige Pläne, Modellregeln an einer Stelle | - | Mac-Werkzeug-Doku | |
| #600 | swift-asn1 1.7.5 | - | Mac-Werkzeug-Doku | |
| #601 | eventsource 1.6.1 | - | Mac-Werkzeug-Doku | |
| #602 | Test-Host gleicht die echten Modellauswahlen des Dev-Builds nicht ab | - | Mac-Werkzeug-Doku | nur Test-Schutz im Reconciler |
| #603 | run-tests: `.env` im Worktree auffrischen | - | Mac-Werkzeug-Doku | |
| #604 | Nutzungsauswertung 14: GPT Transcribe durch den Füllwort-Filter (I28); Dev-Container (I27) | `DictationPipeline.cs:123` → `TextCleanup.ForDictation` (mit `RemovingFillers`) für jedes Transkript, alle Anbieter | schon da | I27 ist Mac-Skript. Nicht geprüft: ob ein Transkript nur aus „Ähm.“ als „keine Sprache“ endet statt als leerer Text |
| #605 | Modell-Audit als geplanter Task | - | Mac-Werkzeug-Doku | |
| #606 | Geplante Jobs mailen nur Fehler | - | Mac-Werkzeug-Doku | |
| #607 | Nutzungsauswertung als geplanter Task | - | Mac-Werkzeug-Doku | |
| #608 | Gemini 3.5 Transcribe ersetzt 3.8 Flash, wird Gemini-Standard | `GeminiModels.cs:11` noch `gemini-3.8-flash` | offener Windows-PR #103 | |
| #609 | „Diktat aufräumen“: optionaler zweiter Schritt mit schnellem Textmodell (Füllwörter, Selbstkorrekturen, gesprochene Satzzeichen), ab Werk aus | kein zweiter Modellaufruf im Diktat; nur regelbasiert (`TextCleanup.ForDictation`, `Offline/SpokenPunctuation.cs`) | fehlt | L, mittel (ein zusätzlicher Aufruf je Diktat, nur als Schalter). Swift: DictationCleanup.swift, MenuBarController.swift, SpeechToTextSettingsTab.swift, SettingsConfiguration.swift. Windows: neuer Schritt in `DictationPipeline` nach dem Transkript, Einstellung in Settings.Features.cs + SettingsForm (Diktieren → Erweitert). Nach #103 (der Mac-Hinweis bei 3.5 Transcribe zeigt darauf) |
| #610 | Dictate-Prompt-Benchmark: Gemini-Pfad, Stille | - | Mac-Werkzeug-Doku | |
| #611 | Dictate Prompt: kein Modellaufruf, wenn Silero keine Sprache hört (bis 1 s auf das Laden warten) | `TranscriptionPolicy`: nur Diktat hat `SpeechGate`; Prompt-Pfad prüft nur den Pegel | in Arbeit | S–M, mittel–hoch (verhindert stilles Umschreiben der Auswahl bei Geräusch). Wird heute in einer parallelen Session gebaut. Swift: SpeechActivityGate.swift, SpeechService.swift (performPrompt). Windows: TranscriptionPolicy, DictationPipeline, SpeechActivityGate, `TrayApp.PrepareSpeechGate` |
| #612 | Offline-Whisper: Glossar nur bei Audio bis 30 s | Windows offline = Parakeet mit Hotwords (`Offline/ParakeetHotwords.cs`), kein Whisper | bewusst anders | anderes Offline-Modell |
| #613 | Merge-Train: CI bei langem Runner-Ausfall stündlich neu | - | Mac-Werkzeug-Doku | |
| #614 | Titel und Beschreibung jeder Einstellung in einer Tabelle für Einstellungen, Chat und MCP | `McpSettingsCatalog.cs` hat Titel, aber nur 12 Beschreibungen; Einstellungstexte stehen fest in SettingsForm*.cs | teilweise | M, niedrig (nur KI-Apps per `get_settings`). Chat-Teil bewusst anders (§8). Swift: Settings/Shared/SettingTexts.swift, MCPSettingsCatalog.swift |
| #615 | „Im Chat fragen“ an jedem Einstellungsabschnitt | Windows-Chat kennt die App nicht | bewusst anders | §8 (Chat ohne App-Werkzeuge); wäre L |
| #616 | Cloud-Chat bekommt immer einen App-Index (Funktionen, Einstellungen, Werte) | Chat ohne App-Wissen (`ChatClient.SendAsync` nur Systemprompt) | bewusst anders | §8. Wenn gewünscht: M, mittel (~2,5k Token je Anfrage); Quelle wäre `McpSettingsCatalog` |
| #617 | 19 weitere Einstellungstexte; Chat-Index nur markierte | wie #614/#616 | bewusst anders | hängt an #616 |
| #618 | Schwaches-Modell-Warnung nur vor Konfig-Änderungen | Chat ohne Konfig-Werkzeuge | bewusst anders | §8 |
| #619 | Beschreibungen der letzten 14 Einstellungen (nur Chat/MCP) | `McpSettingsCatalog.cs`: Rest ohne Beschreibung | teilweise | S, niedrig: Beschreibungen für die übrigen Windows-Einträge, zusammen mit #614 |
| #620 | Chat liest vor persönlicher Empfehlung das Nutzungslog | kein Nutzungslog, keine Chat-Werkzeuge | bewusst anders | §8 |
| #621 | Schnellanweisungen: eigene immer auf der Karte, gelernte nur in freien Zeilen | `QuickActionCard.Select` zeigt nur eigene Schnellanweisungen | schon da | keine gelernten (kein Nutzungslog, §8) |
| #622 | Schalter „gelernte Prompts“ ausgegraut, wenn drei eigene die Karte füllen | kein solcher Schalter | bewusst anders | §8 |
| #627 | Vorlesen blockiert das Diktat nicht, während die Qwen3-Stimme lädt | keine Qwen3-Stimme, offline SAPI (`WindowsVoice.cs`) | bewusst anders | Fehler auf Windows nicht möglich |
| #628 | swift-collections 1.7.7 | - | Mac-Werkzeug-Doku | |
| #629 | swift-asn1 1.7.6 | - | Mac-Werkzeug-Doku | |
| #630 | FluidAudio 0.18.5 | - | Mac-Werkzeug-Doku | |
| #631 | Refactor-Ledger Lauf 24 (R282–R297) | - | Mac-Werkzeug-Doku | Stand je Fund: Abschnitt „Mac-Refactor-Lauf 24“ unten |

## Mac-Refactor-Lauf 24 (R282–R297): was auf Windows noch offen ist

Übernommen aus PR #105 und am 22.12.2026 je Zeile am Windows-`main` nachgeprüft (Code gelesen, nichts auf einem Gerät).

- **R282, PC-Ton im Meeting nach Gerätewechsel:** auf `main` noch offen, `SystemAudioRebuild.RetryDelaySeconds` gibt nach
  0,5/1/2 s auf. Fertig in PR #112 (weitere Versuche nach 10/30/60 s), wartet auf den Gerätetest.
- **R283, Rest:** Text und WAV gehen nicht verloren. `MeetingStore.AppendChunk` hängt aber erst den Text an und schreibt
  danach die Merkliste (`WriteDto`). Schlägt nur dieses Schreiben fehl, steht der Abschnitt nach dem neuen Versuch doppelt
  im Transkript. S, niedrig, kein PR.
- **R290/R291, „Diktat bereinigen“:** erst mit dem Port (#609, Entwurf PR #119) wichtig. Dessen Bauplan sieht beide schon
  vor: kein toter Prompt-Zweig, MCP-Einstellung nur als Vorschlag und mit Grund, wenn sie nicht verfügbar ist.
- **R297, Wächter der Pill:** erst mit „Pill schon beim Tastendruck“ (#594) wichtig: nicht ausblenden, solange die Karte
  offen ist. Steht im Plan zu Paket 10 in [`weiter-ab-2026-12-15.md`](weiter-ab-2026-12-15.md).

Nichts zu tun: R287 (mit #103) und R288 (mit #116) sind auf `main`, R293 kann durch die Sequenznummern in
`ClipboardPaster.cs` nicht auftreten. R284, R285, R286, R289, R292 und R294–R296 haben auf Windows kein Gegenstück.

## Nachprüfung der offenen Zeilen vom 23.11.

Alle Zeilen mit „fehlt“, „unklar“ oder „Feature fehlt auf Windows ganz“ aus [`macos-abgleich-2026-11-23.md`](macos-abgleich-2026-11-23.md)
gegen 0.7.19 und die offenen PRs. Die Tabelle vom 23.11. bleibt als Stand dieses Tages stehen; gültig ist diese Liste.

| Mac-PR | alt | neu | Beleg / Notiz |
|---|---|---|---|
| #384 | fehlt | schon da | Windows-PR #79 (c033eaa): `gpt-6.1-terra` in `OpenAiModels.Prompt`, Chat-Befehl `/gpt61terra`, Effort über `ChatThinking.OpenAiEffort` |
| #562 (+ 2466fd10, acf1808d) | fehlt | schon da | Windows-PR #79: Hydrogen und Neon in `GeminiModels.cs:20–21`, Argon → Neon (`:54`). c4b53f54 hängt an Chat-Werkzeugen (#559) |
| #459 | fehlt | schon da | Windows-PR #80 (cf0d800): `PromptReplyGuard` (Anfrage-Labels, Überlänge), `PromptInstructionGuard`, aufgerufen in `DictationPipeline` |
| #538 | fehlt | schon da | Windows-PR #80 (35f5a70): `TextCleanup.GluedAnswerStart`/`IsGlueWord`, Test „Ship it to the U.S. office“ |
| #525 | fehlt | schon da | Windows-PR #80 (bcb9730): Prosa-Regel in `GermanNumberWords`, `OfflineTranscriptFinisher.Finish` für normales Offline-Diktat |
| #505 | unklar | schon da | Windows-PR #91 (W4): Glossar copy-on-write, `TryAddGlossaryTerm` tauscht die Liste, MCP weist neue Liste zu |
| #496 | fehlt | teilweise | Kürzelliste vollständig (`McpConfigTools.cs:230`, alle `HotkeySlots`). Fehlt: `create/update/delete_template` (Vorlage nur lesbar, TODO `McpConfigTools.cs:243`). M, mittel; als Vorschlag mit Freigabe bauen (Mac R261) |
| #502 | fehlt | teilweise | Knopf „Parakeet verwenden“ da (`SettingsForm.cs:301`); kein automatisches Umschalten, kein Zurückgeben des alten Modells. S, niedrig; ändert sich mit #570 |
| #553 (+ 23761f33) | unklar | teilweise | Beide Offline-Modelle wählbar. Offen nur die Entscheidung: Windows empfiehlt ab 16 GB 9B (`OfflineCatalog.cs:129`), Mac für Dictate Prompt 4B. Niedrig, Magnus fragen |
| #411 | fehlt | teilweise | Einrückung bleibt (`ChatMarkdown.cs:55`); nummerierte Listen nur Klartext, keine Tabellen. S, niedrig |
| #518 | unklar | teilweise | Tray-Zeile „Änderungen von KI-Apps prüfen …“ erscheint bei offenen Vorschlägen (`TrayApp.cs:153`), Vorschlag also wiederfindbar. Punkt am Tray-Symbol fehlt. S, niedrig |
| #472 (+ b0def6cd) | fehlt | offener Windows-PR #102 | `GlossaryStarterLists.cs`, 3 × 15 Begriffe, Budget 1 200 Zeichen |
| #373 | fehlt | in Arbeit | `McpClientSetup.cs:72` schreibt noch `npx`; wird in einer parallelen Session gebaut (`--mcp-stdio`) |
| #570 | fehlt | fehlt | siehe oben |
| #355, #444 | fehlt | fehlt | Chat-Schrift fest (`ChatWindow.cs:77`, `:668`). S, niedrig |
| #365 | fehlt | fehlt | ohne Schlüssel nur NoKey-Meldung (`TrayApp.cs:855`). S–M, niedrig–mittel (Windows hat den Offline-Schalter) |
| #368 | fehlt | fehlt | `ChatWindow.ShouldFollow` ohne Schalter. S, niedrig |
| #425 | fehlt | fehlt | kein MCP-Tipp im leeren Chat. S, niedrig |
| #430 | fehlt | fehlt | kein `not_yet_enabled` in `get_configuration`. S, niedrig |
| #438, #475, #476, #477 | fehlt | fehlt | `ReadAloudOverlay` nur Knöpfe (±10 s), keine Tasten. M, niedrig–mittel; Tastatur-Hook nur während des Vorlesens; Gerätetest |
| #441 | fehlt | fehlt | kein Kürzel „Vorlesen mit Anweisung“ (`HotkeySlots.cs`). M, mittel |
| #445 | fehlt | fehlt | `FocusedTextContext` liest nur das Zeichen vor dem Cursor. M, niedrig–mittel |
| #488 | fehlt | fehlt | kein Realtime-Client für `gpt-realtime-2.1-mini`; Kommentar in `ReadAloud.cs:92` ist überholt. L, niedrig–mittel |
| #498 | fehlt | fehlt | `GlossaryEdit.TryAdd` ohne falsch gehörte Form. M, mittel |
| #499 | fehlt | fehlt | `CorrectRejectedSpellings` einwortig nur nach Titel. M–L (Wörterbuch nötig) |
| #522 | fehlt | fehlt | kein Docs-Werkzeug im MCP. M, niedrig |
| #528 | fehlt | fehlt | Einführung nur im Tray. S, niedrig |
| #487 | Feature fehlt ganz | Feature fehlt ganz | `MeetingStore.SetTitle` wird nie aufgerufen, Titel bleibt „Meeting <Zeitstempel>“. M, mittel |
| #357 | Feature fehlt ganz | Feature fehlt ganz | keine Live-Notizen im Meeting. L |
| #424, #535, #559 | Feature fehlt ganz | Feature fehlt ganz | Chat ohne Werkzeuge; Entscheidung Magnus (§8) |
| #463, #464, #504, #526 | Feature fehlt ganz | Feature fehlt ganz | kein Nur-Diktieren-Modus. L; Entscheidung Magnus |
| #468 | Feature fehlt ganz | Feature fehlt ganz | Windows ersetzt den Prompt ganz statt Ergänzungen an einen festen Kern. L |

Offene Windows-PRs, die nichts aus diesen Tabellen schließen, aber zum Mac-Verhalten passen: #87 (Update-Fenster wie Sparkle,
Update-Link in der Fußzeile), #93 (Offline-LLM: GPU-Layer automatisch, CPU-Rückfall; Pilot-Fehlerbericht). Beide warten auf
den Gerätetest. Ebenfalls heute in Arbeit, ohne Mac-PR: der wackelnde Watchdog-Test.

## Reihenfolge der übrigen Lücken

Zuerst, was Nutzer im Alltag merken und ohne Windows-PC fertig wird, dann was einen Gerätetest braucht. Je ein kleiner PR.

**Ohne Gerät machbar**
1. Planungsblock auch bei OpenAI und Offline-LLM entfernen, plus Variante „Absätze, Leerzeile, Antwort“ (Mac #576 R243). S, mittel: schützt vor englischem Denktext im eingefügten Text.
2. Glossar-Kürzel lernt die falsch gehörte Form (#498). M, mittel.
3. MCP: Vorlagen anlegen/ändern/löschen als Vorschlag mit Freigabe (#496 Rest, Mac R261/R262/R265). M, mittel.
4. Meeting-Titel aus der Zusammenfassung (#487). M, mittel.
5. Kleinkram S: Vordergrund-App im Problembericht (#590), Einführung unter Allgemein (#528), `not_yet_enabled` (#430), MCP-Beschreibungen für alle Einstellungen (#614/#619), Punkt am Tray-Symbol bei offenem Vorschlag (#518).

**Braucht den Windows-PC**
6. Dictate Live mit Cloud-Modellen (#570). L, hoch; danach #502 (Live wählt Parakeet und gibt das alte Modell zurück).
7. „Diktat aufräumen“ als Schalter (#609). L, mittel; nach #103.
8. Pill schon beim Tastendruck (#594). M, mittel; erst die Overlay-Logzeile auf echten PCs auswerten.
9. Stilles Update auf „Neueste“ im Leerlauf (#587). M, mittel; nach #87.
10. Vorlesen mit Anweisung (#441). M, mittel.
11. Pill und Karte ziehen (#589), Vorlesen per Tastatur (#438, #475–#477). M, niedrig–mittel.

**Offen mit Grund** (Entscheidung Magnus oder groß): Nur-Diktieren-Modus (#463/#464/#504/#526), fester Prompt-Kern (#468),
Chat-Werkzeuge, App-Index und „Im Chat fragen“ (#424, #535, #559, #615, #616), Live-Notizen (#357), Glossar-Ersetzungen mit
Wörterbuch (#499), Vorlesen über `gpt-realtime-2.1-mini` (#488), Offline-Rückfall ohne Schlüssel (#365), 4B oder 9B für
Dictate Prompt (#553). Kleinkram mit wenig Wirkung (Chat-Schrift #355/#444, Mitscroll-Schalter #368, Chat-Listen #411,
MCP-Tipp #425, Docs-Werkzeug #522, Namen aus dem Feld #445) bleibt offen.
