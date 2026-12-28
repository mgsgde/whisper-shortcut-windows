# Windows vs. macOS: Funktionsabgleich (Stand 08.12.2026)

Geprüft: Windows `integrate/cloud-sessions` (`a17d964`, enthält #18–#27, #29, #30) plus die offenen PRs
#31–#38, gegen die macOS-App **v8.75** (`mgsgde/whisper-shortcut`, `e06174f`, Quellcode gelesen, nicht nur
das Änderungsprotokoll). Der vorige Stand (01.11., gegen v8.73) ist hier aufgegangen; die Nachträge weiter
unten bleiben als Detail stehen.

**Status:** **erledigt** · **PR #n** (offen, schließt die Lücke) · **offen** · **bewusst anders**.
Die beiden Wortlaut-Tests gegen die Swift-Quellen (`SwiftSourceFact`) laufen gegen v8.75 grün.

**Kurz:** Diktieren, Text bearbeiten, Vorlagen, Screenshot, Glossar, Offline, Live-Meeting und MCP sind da.
Der Abgleich hat sechs Lücken gefunden, die Nutzer merken; sie stecken in fünf PRs (#34–#38):
früherer Verlauf bei Schnellanweisungen, leere Antwort löscht die Aufnahme, Antworten werden beschnitten,
Glossar-Echo-Regeln, GPT Transcribe ohne Glossar, Abrechnungs-Meldung. Offen bleiben vor allem UI-Themen,
die echtes Windows brauchen, und der Umfang (Chat, Vorlesen, eigener Server).


## Abgleich 08.12.2026: Mac #570–#631 (v9.08 → v9.17), gilt ab jetzt

Alle 56 Mac-PRs seit dem 23.11. gegen Windows 0.7.19 (`93e1e6e`), je PR Diff gelesen und das Verhalten im Code gesucht:
[`macos-abgleich-2026-12-08.md`](macos-abgleich-2026-12-08.md). Ergebnis: 9 schon da, 13 bewusst anders, 22
Mac-Werkzeuge/Doku, 4 teilweise, 5 fehlen (#570 Live mit Cloud, #587 stilles Update, #589 Pill ziehen, #594 Pill beim
Tastendruck, #609 Diktat aufräumen), 2 als offene Windows-PRs (#101, #103), 1 in Arbeit (#611). Dieselbe Datei prüft die
offenen Zeilen vom 23.11. neu: #384, #459, #505, #525, #538 und #562 sind inzwischen erledigt (Windows-PRs #79, #80, #91),
#472 liegt als PR #102 vor. **Die Reihenfolge der übrigen Lücken steht am Ende dieser Datei und ersetzt die Liste unten.**

## Abgleich 23.11.2026: Mac #348–#572 (v8.80 → v9.08)

Alle 194 Mac-PRs seit dem letzten Abgleich, einzeln gegen `origin/main` (0.7.14) geprüft: Tabelle mit Status je PR in
[`macos-abgleich-2026-11-23.md`](macos-abgleich-2026-11-23.md). Ergebnis: 47 schon da (meist Abgleich 19.11., #68–#71),
41 bewusst anders (§8), 48 Mac-Werkzeuge/Doku, 14 in anderen Sessions (Pill/Karte, Silero, Modell-Download),
28 fehlen, 10 ganze Funktionen fehlen, 3 unklar.

**Erledigt mit diesem Abgleich:** „Problem melden“ wie Mac #549/#485/#555: ein Fenster für Tray, Über, Fehlermeldungen,
Chat-`/feedback` und MCP; Mail an den Entwickler mit dem Bericht als `.txt`-Datei (Nachricht, Details, Einstellungen,
Anweisungen, Glossar, Vorlagen, Protokollende). **Windows anders:** Anhang per Simple MAPI (klassisches Outlook,
Thunderbird), sonst `mailto:` + Datei im Explorer markiert und kopiert (Mac ohne Apple Mail genauso); „Im Explorer
zeigen“ statt Teilen-Menü; Protokollende statt Hang-Berichten; Ergebnisse für den Bericht nur im Speicher (das Nutzungslog ist getrennt und opt-in), Berichtsdateien nach einem
Tag gelöscht (Mac 7 Tage); Schlüssel werden im ganzen Bericht geschwärzt; kein Audio.

**Neu gestaltet am 24.11.2026 (bewusst einfacher als der Mac, Vorlage für den Mac):** „Problem melden“ ist ein einziges
Textfeld: oben die Nachricht, unter „Wird mitgeschickt“ das neueste Ergebnis und die Konfiguration samt Protokollende,
Schlüssel schon vor der Anzeige geschwärzt. Gesendet wird genau, was im Feld steht. Weg sind Ergebnis-Auswahl,
„Details ansehen“, der Schalter „Konfiguration mitsenden“, „Bericht ansehen“, „Im Explorer zeigen“ und die
Berichtsdatei: Der Bericht geht als Text in die Mail (Simple MAPI), sonst in die Zwischenablage (nicht im
Win+V-Verlauf) und `mailto:` öffnet eine Mail mit „Hier Strg+V drücken“. Grund: Das neue Outlook und Gmail im Browser
nehmen keine Anhänge an; der Explorer-Ordner verwirrte. Kurzbeschreibung für den Mac: `docs/mac-problem-melden-einfach.md`.

**Reihenfolge der übrigen Lücken (Stand 23.11., überholt, siehe Abgleich 08.12.)**:
1. Modelle: Gemini 4 Hydrogen/Neon, Argon → Neon (#562, zeitkritisch: Argon wird ab 01.12. teurer), GPT-6.1 Terra (#384).
2. Textschutz: Planungsblock nicht an Abkürzungen schneiden (#538), Dictate-Prompt-Schutz gegen geleakte/überlange
   Antworten (#459), Zahlwörter lassen Fließtext in Ruhe (#525).
3. Glossar-Startlisten (#472), Glossar-Kürzel lernt die falsch gehörte Form (#498).
4. MCP: Claude Desktop ohne Node.js (#373), vollständige Kürzel und Vorlagen-Werkzeuge (#496), `not_yet_enabled` (#430).
5. Kleinere UI: Einführung unter Allgemein (#528), Live wählen nimmt Parakeet (#502), Vorlesen mit Anweisung (#441).
6. Mit der Overlay-Session abzustimmen: Vorlesen per Tastatur (#438, #475–#477).

**Erledigt (Nur Diktat):** Nur-Diktieren-Modus (#463/#464/#504/#526): Schalter unter Einstellungen → Allgemein,
auswählbar als erste Karte der Einführung; blendet Tray-Zeilen, Kürzel und Seiten aus, löscht nichts.

**Erledigt (Nutzungsdaten):** „Nutzungsdaten speichern“ (Mac Usage Data): Schalter und „Kontextdaten öffnen/löschen“
unter Datenschutz & Berechtigungen, tägliche JSONL-Dateien wie auf dem Mac in `%LOCALAPPDATA%\WhisperShortcut\UsageData`
(lokal, nicht im Roaming-Profil), 90/180 Tage, im Offline-Modus pausiert, in Nur Diktat aus, die Einführung schaltet es für
neue Installationen mit „Alle Funktionen“ sichtbar ein. Windows anders: Löschen setzt keine Anweisungen zurück; kein
`chatRetry` (kein Erneut-Senden im Chat).

**Offen mit Grund** (Entscheidung Magnus oder groß): fester Prompt-Kern
(#468, bisher bewusst nicht), Dictate Live mit Cloud-Modellen (#570, L, hängt am Cloud-Pfad der Diktier-Bug-Session),
Glossar-Ersetzungen mit Wörterbuch (#499), Vorlesen über `gpt-realtime-2.1-mini` (#488, WebSocket), Chat-Werkzeuge und
Live-Notizen (#424, #535, #559, #357), Meeting-Titel (#487), Offline-Fallback ohne Schlüssel (#365), 4B oder 9B als
Offline-Empfehlung für Dictate Prompt (#553). Kleinkram mit wenig Wirkung (Chat-Schrift #355/#444, Mitscroll-Schalter
#368, Chat-Listen #411, MCP-Tipp #425, Docs-Werkzeug #522, Namen aus dem Feld #445) bleibt offen.
## 1. Diktieren

| Funktion | Mac v8.75 | Windows | Status |
|---|---|---|---|
| Retries, Backoff, `Retry-After`, Tageskontingent | 5 Versuche, `retryAfter` | `HttpRetry` (5–6, max. 15 s, `RetryInfo`) | erledigt |
| Letzte Aufnahme erneut verarbeiten | ja | Menü + Klick auf die Meldung (`TrayApp.RetryLast`) | erledigt |
| Aufnahme nach Absturz / Schlaf / voller Platte | – | `RecordingCheckpoint`, Spill-Datei | erledigt (Windows weiter) |
| 0,2 s Nachlauf nach Stopp | `audioTailCaptureDelay` | `MicAudioSource.TailCapture` | erledigt |
| Einfügeziel vom Start gemerkt | `PasteTargetPolicy` (pro App) | `PasteTargetPolicy` (pro Fenster, strenger) | erledigt |
| Sicheres Einfügen, Satzzeichen nur gesprochen (#321/#322) | 8.75 | – | **PR #32** |
| Live diktieren (#324 … #347) | 8.75 | – | ja (Mac-Stand #347, `plan-mac-angleich.md` 11.24) |
| Lange Diktate: Stücke schon während der Aufnahme | `ChunkedDictateRecorder` | Stücke erst nach Stopp (ab 150 s) | offen (mittel) |
| Ein fehlgeschlagenes Stück | Rest wird trotzdem eingefügt | ganzer Lauf scheitert, bleibt wiederholbar | bewusst anders (nichts fehlt still in der Mitte) |
| Abgebrochene Aufnahme transkribieren | Menüeintrag, nur Diktat | Tray-Eintrag nach Abbruch beim Verarbeiten (Plan Schritt 9) | erledigt |
| Rückfrage bei langen Aufnahmen | Kostenhinweis ab 5 min, nur Cloud | 30 min Limit, verarbeitet automatisch | bewusst anders (kein Verlust, keine Kostenfrage) |
| Upload-Format (#235) | FLAC | WAV | bewusst anders (gleiche Qualität, doppelte Größe) |
| Timeout nach Länge (#285) | nur eigener Server | 60 s + Größe/40 KB, Gemini und OpenAI | erledigt |
| Sprache wählbar | Auswahl, ab Werk Auto | Diktieren → Sprache, nur OpenAI (Plan Schritt 9) | erledigt |
| Spill-Datei nach Mikrofonfehler / nicht wiederholbarem API-Fehler | – | bleibt liegen, kommt beim nächsten Start als „Aufnahme unterbrochen“ | offen (klein, Windows-eigen) |
| Template-Aufnahme nach Absturz | – | kommt als Diktat zurück (`TrayApp` Recovery) | offen (klein, Windows-eigen) |

## 2. Glossar und Modelle

| Funktion | Mac v8.75 | Windows | Status |
|---|---|---|---|
| Glossar-Prompt, Tie-Breaker, Nachkorrektur | `GlossaryDocument` | `GlossaryPrompt` | erledigt |
| Echo verwerfen, ohne Glossar neu fragen (#259, beide Anbieter) | ja | `DiscardGlossaryEcho`, Retry ohne Glossar | erledigt |
| Echo: Bindewörter neutral (#261, 63ded84b) | „Claude Code, MCP und Bachata.“ | wurde durchgelassen | **PR #35** (mit Bindewort mind. 3 Begriffe, strenger als Mac) |
| Einzelnes Glossarwort am Ende (34bb2ce4) | ab 5 Wörtern davor | nur ab 2 Begriffen | **PR #35** |
| Sprecher-Labels im Echo-Test (93458ddb) | Meeting | Windows-Meetings haben keine Labels | entfällt |
| `gpt-transcribe`: Glossar als `keywords`, kein Prompt, keine Temperatur | `isContextFieldStyle` | Glossar als Anweisung, die es ignoriert | **PR #37** |
| Meeting-Abschnitte ohne Glossar-Stichwörter (#261) | ja | gingen mit | **PR #37** |
| OpenAI-Standard für Diktieren | `gpt-transcribe` (Audit 03.11.: 4o 9/9 Echos, Abschaltung 26.02.2027) | `gpt-transcribe`; gespeichertes `gpt-4o-transcribe` wird beim Laden dorthin geschoben. Vorlesen: `gpt-4o-mini-tts` → Gemini Flash-Lite TTS, sonst die Windows-Stimme (Mac #481) | erledigt |
| Gemini-IDs migrieren | `migrateLegacy*RawValue` | `GeminiModels.Renamed` | erledigt; `gemini-2.0-flash` → 3.1 Flash-Lite **PR #37** |
| OpenAI-IDs migrieren | gpt-5 / 5.x → GPT-6 | `OpenAiModels.Renamed` | erledigt |
| Temperatur / Thinking wählbar | Diktieren → Erweitert | Diktieren → Erweitert → Genauigkeit (Plan Schritt 9) | erledigt |

## 3. Text bearbeiten (Dictate Prompt), Schnellanweisungen, Vorlagen, Screenshot

| Funktion | Mac v8.75 | Windows | Status |
|---|---|---|---|
| Gesprächsgedächtnis (5 Runden / 5 min, nicht Compose, nicht offline) | `PromptConversationHistory` | `PromptConversationMemory` | erledigt |
| Schnellanweisung ohne Markierung = Compose, kein Verlauf | ja | schickte bis zu 5 frühere Runden mit (anderer Patient) | **PR #34** |
| Antworten nicht mit Transkript-Heuristik beschneiden (R158, e1cd024f) | `PromptReplyCleanup.normalize` | `Normalize` mit Prompt-Prefix/-Suffix | **PR #36** |
| Leere Antwort ist wiederholbar, Aufnahme bleibt | `emptyModelReply` | „Nichts erkannt“, Aufnahme gelöscht | **PR #36** |
| Bare-Edit-Befehl ohne Markierung | `isBareEditCommand` | `BareEditCommand` | erledigt |
| Eigene Schnellanweisungen ohne Markierung (R119) | wurden abgelehnt (Bug) | wirken auf das Diktierte | bewusst anders (Bug kann nicht auftreten) |
| Anzahl Schnellanweisungen | bis 9 eigene, Karte zeigt die 3 meistgenutzten (30 Tage, ⌃1–3) | bis 9 eigene, Karte zeigt die 3 meistgenutzten (Strg+1–3); gezählt werden die Klicks/Kürzel auf der Karte (das Nutzungslog ist opt-in, die Karte zählt deshalb selbst) | erledigt |
| Getippte Anweisung in der Overlay-Karte | Textfeld, Return | nur Sprache / Strg+Zahl | offen (UI, Fokus, braucht echtes Windows) |
| Gelernte Schnellanweisungen aus dem Nutzungslog | ja | Log da (opt-in), Lernen daraus nicht | offen (klein) |
| Vorlagen als eigener Durchlauf (#275, #290) | ja | ja | erledigt |
| Vorlagen: Fixes nach Mac-Abgleich | – | ja | erledigt: Vorlagentext zählt nicht als Beleg im Wortvergleich (nur Label-Wörter), Vorlagen speichern auch bei ungültigem Kürzel, „Nochmal ohne Vorlage“ ohne „Vorlage für neue Texte“ und bei langen Aufnahmen über das Transkript, Glossar-Korrekturen auch offline, kein Markdown-Entfernen bei Vorlagen, neues Kürzel gilt sofort, Hinweis „ohne Vorlage“ bei wiederhergestellter Aufnahme |
| Vorlage + Screenshot | nie | Schnipsel geht mit | bewusst anders (Nutzer hat ihn gezielt ausgewählt) |
| Vorlage: Tab = einmal ohne Vorlage, „Erneut ohne Vorlage“ (10 min) | ja | „Nochmal ohne Vorlage“ im Tray (10 min); Tab während der Aufnahme fehlt | teilweise |
| Vorlage während der Aufnahme mit 1–9 wählen | ja | Kürzel nimmt die zuletzt benutzte | bewusst anders |
| Screenshot | automatisch oder Auswahl | nur eigene Auswahl, einmalig, 5 min, ab Werk aus | bewusst anders (Patientendaten) |
| Geleerter System-Prompt bleibt leer (#267) | Fix | kein Autosave, leer = Standard | erledigt |
| Offline: Hinweis, dass lokale Modelle den Prompt ignorieren (#268) | ja | `SettingsForm` | erledigt |

## 4. Fehler, Updates, Einstellungen, Sonstiges

| Funktion | Mac v8.75 | Windows | Status |
|---|---|---|---|
| Abrechnungs-Meldung mit „Aufladen“ (#283) | ja | „noch einmal versuchen“, Gemini-Billing als „Schlüssel ungültig“ | **PR #38** |
| Überschrift doppelt (#287) | Fix | Titel und Text getrennt | erledigt |
| Deutsche Fehlertexte (cc0bcd30) | ja | ja | erledigt |
| Einstellungen: Schlüssel gültig, aber ohne Abrechnung | – | wird wie ungültig gezeigt (`KeyCheck`) | offen (klein) |
| Update-Kanäle Stabil / Neueste (#278) | ja | nur `releases/latest` | offen (klein); oder bewusst anders, solange nur Tester |
| Fenstergröße Einstellungen (#282) | Fix | fest 980×700, an Arbeitsfläche angepasst | erledigt |
| Kürzel abschaltbar | jedes Kürzel, Glossar ab Werk aus | Diktat, Bearbeiten, Glossar immer belegt | offen (klein) |
| Telemetrie (#288) | Zähler | keine | bewusst anders (Praxis, Patientendaten) |
| Problem melden mit letztem Diktat (#240, #549) | Fenster mit letzten Ergebnissen, Mail mit Datei | gleich (seit Abgleich 23.11.), Ergebnisse nur im Speicher (Nutzungslog getrennt) | erledigt, siehe Abschnitt „Abgleich 23.11.2026“ |
| Benachrichtigungen / englische UI | Sprache, Popup-Einstellungen | fest Deutsch | offen (groß) |
| Welcome-Tour | mehrere Schritte | `WelcomeForm`, fünf Schritte wie der Mac (Plan Schritt 8) | erledigt |

## 5. Live-Meeting und MCP

| Funktion | Mac v8.75 | Windows | Status |
|---|---|---|---|
| Mikrofon + PC-Ton, Modus Automatisch / Mit / Ohne (#258) | ja | WASAPI-Loopback, gleiche drei Modi | erledigt |
| Echte Abtastrate (#262) | ja | `format.SampleRate` | erledigt |
| Ausgabegerät wechselt während des Meetings (#260) | Tap neu aufbauen | bleibt am alten Gerät, nach Fehler nur noch Mikrofon | offen (mittel, braucht echtes Windows) |
| Diktat während Meeting überschreibt nichts (R107–R109) | Fixes | getrennte Zustände | erledigt (by design) |
| Meeting-Fehler mit Grund | – | „N noch nicht transkribiert“ ohne Ursache | offen (klein) |
| MCP-Grundwerkzeuge, Stufen, Undo | ja | ja (Abschnitt E) | erledigt |
| MCP-Meeting-Werkzeuge + Live-Transkript (a5de0e37) | ja | – | offen; danach Datenschutztext unter „Claude & KI-Apps“ anpassen |
| MCP-Vorlagen-Werkzeug | nein | nein | kein Unterschied (keine Seite hat eins) |
| MCP `get_recent_interactions` | ja | – | bewusst anders: das Nutzungslog liest nur der Chat in der App (Scheibe 3), nie MCP |

## 6. Umfang, den Windows nicht hat

Im Chat: Google/Trello/IMAP, Ordner, Memory (Bilder/Dateien, eigene Befehle, `/think`, `/feedback` und Meeting-Chat
sind seit Schritt 11 da, siehe `plan-mac-angleich.md`), Smart Improvement mit
Interaktionslog, Schreibstil pro App, weitere Anbieter (Grok, OpenRouter, Anthropic), **eigener Server**
(OpenAI-kompatible URL, #251/#285 inkl. LAN im Offline-Modus), Cloud-Modell-Angebot nach Schlüssel (#321,
daher auch dessen Bug nicht), Fn-Taste. Parakeet: Windows TDT 0.6B v3 (sherpa-onnx), Mac empfiehlt Parakeet
Ultra (FluidAudio).

## 7. Wo Windows besser ist oder anders bleibt

Mikrofonwahl mit Pegeltest, Hinweis bei stummem/abgestecktem Mikro, Admin-Fenster und gehaltene Tasten,
Diktate nicht im Win+V-Verlauf, Schlüssel im Header, SHA-256 der Modelle, „Nicht in deinem Diktat“,
Schnellanweisung auf das gerade Diktierte, abgeschnittene Offline-Antwort wird nicht eingefügt, OpenAI und
Gemini gemischt wählbar, Update mit ECDSA-Signatur, Aufnahme übersteht Absturz und volle Platte.

## Was als Nächstes kommt

Nach #32–#38, nach Nutzerwirkung:

1. **Entscheidung Magnus:** OpenAI-Standard auf `gpt-transcribe` umstellen, Bestandsnutzer vor dem
   26.02.2027 migrieren. Code ist klein, sobald #37 drin ist.
2. Stücke schon während der Aufnahme (lange Diktate).
3. Kleine Core-Lücken ohne UI-Risiko: Spill-Datei nach nicht wiederholbarem Fehler aufräumen,
   Kürzel abschaltbar, Meeting-Fehler mit Grund, „Schlüssel gültig, ohne Abrechnung“.
4. **Brauchen echtes Windows (VM ist weg, #31)** — erst mit einem Windows-Rechner angehen:
   getippte Anweisung im Overlay, 9 Schnellanweisungen, abgebrochene Aufnahme transkribieren,
   Vorlage einmal ohne Vorlage, Gerätewechsel im Meeting, Temperatur/Thinking-Karte, Welcome-Tour.
5. Umfang: MCP-Meeting-Werkzeuge, eigener Server, Vorlesen; Chat zuletzt.

## Nachtrag 02.11.2026: Diktiervorlagen (Mac v8.72)

Nachgezogen: Seite „Vorlagen“ (Name, Format-Anweisungen, optional eigenes Kürzel), allgemeines Kürzel für die
zuletzt benutzte Vorlage (ab Werk frei). Eine Vorlagen-Aufnahme ist ein eigener Durchlauf: Die Anweisungen der
Vorlage sind der ganze System-Prompt, die Anweisungen, die „Vorlage für neue Texte“ und die Schnellanweisungen
von „Text bearbeiten“ gelten nicht; eine Markierung wird in das Format gebracht. Anders als auf dem Mac: keine
Auswahl mit 1, 2, 3 während der Aufnahme (das allgemeine Kürzel nimmt die zuletzt benutzte), und die Aufnahme
geht immer erst durch die Spracherkennung (in Stücken) und dann als Text ans Sprachmodell, damit auch mehrminütige
Befunde vollständig ankommen.

## Nachtrag 02.11.2026: Screenshot für „Text bearbeiten“ und Vorlagen

Nachgezogen (Mac: Abschnitt „Screenshot“, `dictatePromptUsesScreenshotSelection`): eigenes Kürzel „Screenshot“
(ab Werk frei) öffnet die Bildschirmauswahl von Windows (`ms-screenclip:`, wie Win+Umschalt+S). Das Bild kommt über
die Zwischenablage, die danach sofort wiederhergestellt wird, und geht einmal mit der nächsten Anweisung oder
Vorlage an Gemini bzw. OpenAI; nach 5 Minuten ungenutzt wird es verworfen. Ab Werk aus (Schalter „Screenshots
mitsenden“, Patientendaten), offline und mit dem lokalen Sprachmodell gesperrt. Anders als auf dem Mac: kein
Bildschirmfoto ohne eigene Auswahl, das Kürzel wirkt nur, wenn keine Aufnahme läuft.

## Nachtrag 03.11.2026: Pilot-Fixes aus Mac v8.75 (#321, #322)

Nachgezogen: **Sicheres Einfügen** (`Core.ClipboardPasteGuard`): Strg+V nur, wenn die Zwischenablage noch genau
unseren Text hat (`GetClipboardSequenceNumber` unverändert und Text gleich), sonst Hinweis „Nicht eingefügt“;
Wiederherstellen nur, wenn die Sequenznummer sich nicht bewegt hat. Wartezeit vor Strg+V 150 ms, Wiederherstellen
nach 3 s (vorher 50 ms / 2 s). „Letzte Aufnahme erneut verarbeiten“ (Tray-Menü, Klick auf die Meldung) und eine
wiederhergestellte Aufnahme kopieren nur und fügen nie ein. **Satzzeichen** unter Diktieren (nur bei
Spracherkennung auf diesem PC): „Automatisch“ (ab Werk) / „Nur wenn gesprochen“, gleiche Regeln wie
`SpokenPunctuation.swift` (inkl. „Schrägstrich“ → „/“ nur in diesem Modus, kein Schlusspunkt); Meetings und
gesprochene Anweisungen bleiben automatisch. MCP: `dictation.punctuation`.
Nicht übernommen: Glossar-Ähnlichkeitsschwellen (Windows hat keinen CTC-Spotter wie FluidAudio, sondern
sherpa-onnx-Hotwords beim Beam Search, Score 2,5), Cloud-Modell-Angebot nach dem Schlüssel (#321, gibt es auf
Windows nicht), „Zwischenablage leeren“ (im Mac-Diff enthalten, aber nicht Teil der Pilot-Fixes).

## E. MCP-Server (Stand 02.11.2026)

Da, unter Einstellungen → Claude & KI-Apps (`src/WhisperShortcut.Core/Mcp/`, `McpService.cs`). Gleiche Namen und
Semantik wie `WhisperShortcut/MCP/` auf dem Mac: `get_configuration` (mit `tune_recipe`), `get_settings` /
`update_settings`, `add_glossary_terms`, `update_system_prompt` (`dictation`, `dictate_prompt`), `report_problem`,
`get_proposal_status`, Prompt `tune_whisper_shortcut`, Ressourcen `whisper-shortcut://…`, Zugriffsstufen
read/propose/apply mit Änderungsliste und Undo, zwei Schlüssel (lesen / ändern, DPAPI). Nur auf Windows:
`update_quick_instructions`, Anbieterwahl (`dictation.engine`, `dictate_prompt.engine`). Bewusst nicht: Schlüssel,
Offline-Modus und Mikrofon über KI-Apps. Fehlt noch: Meeting-Werkzeuge (eigener Provider auf `MeetingStore`, der
jetzt da ist), Vorlagen-Werkzeug (Vorlagen sind jetzt da), `get_recent_interactions` (das Nutzungslog bleibt in der App), Codex.

**Nachtrag 03.11.2026 — Live diktieren (macOS #324 „Dictate Live“):** eigenes Kürzel unter Diktieren (ohne
Vorgabe, also aus, bis man eins wählt), nur mit Parakeet auf diesem PC und „Automatisch einfügen“ an. Schnitt in
Pausen wie auf dem Mac (mind. 1,5 s, 0,6 s Stille; zusätzlich höchstens 30 s), 0,4 s Abstand zwischen den
Stücken, eingefügt nur ins Fenster vom Start (wartet sonst und holt nach). Die Mac-Fn-Taste gibt es nicht; das
Kürzel übernimmt ihre Rolle. Offen: Einstellung „Satzzeichen“ (#322, Hook in `LiveDictation.FinishPiece`) und
„Zwischenablage nach dem Einfügen leeren“ (gibt es auf Windows nicht, Hook in `ClipboardAtEnd`), kein Schutz für
Passwortfelder (Windows hat kein `IsSecureEventInputEnabled`).

**Nachtrag 04.11.2026 — Live diktieren auf Mac-Stand #347:** Diktieren → „Modus“ (Diktieren / Live diktieren) gilt für
das Diktieren-Kürzel und die rechte Strg-Taste; „Automatisch einfügen“ ist für Live nicht mehr nötig (das Kürzel ist die
Bitte, am Cursor zu schreiben). „Nur gesprochen“ gilt auch live, Parakeets eigene Satzzeichen bleiben nur, wenn die
Token-Zeiten zeigen, dass sie gesagt wurden. Die Hooks in `FinishPiece` und `ClipboardAtEnd` sind damit erledigt.
Einzelheiten und Abweichungen: `plan-mac-angleich.md` 11.24.

**Nachtrag 03.11.2026, Kürzel und Menü wie auf dem Mac:** Ziffern-Kürzel wie `ShortcutConfig.default`, Modifier
Alt statt `⌃⌥` (Strg+Alt ist AltGr): Alt+1 Diktieren, Alt+2 Dictate Prompt, Alt+3 Bildschirmfoto (bleibt in der
Zwischenablage), Alt+0 Einstellungen öffnen/schließen, Alt+5 Live diktieren und Alt+7 Glossar vorgeschlagen, aber
aus. Rechte Strg statt Fn (`FnDictationToggle`, gleiches Verhalten). Bestehende Installationen behalten ihre
alten Kürzel (wie der Mac `legacyCommandDigit`). Neue Installationen: keine Signaltöne, Screenshots an.
Tray-Menü in der Reihenfolge und mit den Titeln von `MenuBarController.createMenu`. Abweichungen:
Chat liegt auf Alt+6 (Mac ⌥Leertaste); „Meeting“ steht zusätzlich als eigenes Untermenü neben „Chat“;
„Letzte Aufnahme erneut verarbeiten“ statt „Abgebrochene Aufnahme transkribieren“; „Problem melden …“ als eine Zeile wie
auf dem Mac (seit Mac #549, Windows-Abgleich 23.11.); kein „Einrichtung abschließen …“. Der
Offline-Schalter im Menü entfällt (Mac hat keinen), offline bleibt in den Einstellungen.
