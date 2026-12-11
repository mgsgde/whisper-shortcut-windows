# Mac-Abgleich 10.12.2026: „Improve“ (Mac-PRs #653–#655, v9.20)

Mac-Quelle: `mgsgde/whisper-shortcut` `main` = 87f811e („Update to version 9.20“). Grundlage:
`gh pr list -R mgsgde/whisper-shortcut --state merged --search "merged:>=2026-12-09"`. Heute betreffen drei PRs die
Improve-Funktion. Für jeden wurden die Beschreibung und der Swift-Diff gelesen. Lesehilfe und Statuswörter wie in
`macos-abgleich-2026-12-08.md`.

Windows hat kein `/improve`, keinen `SettingsAdvisor` und kein `app_settings`-Review (bewusst anders, siehe
`macos-abgleich-2026-11-23.md` #479 und `macos-referenz.md` §8 Smart Improvement). Auf Windows verbessert eine KI-App
die Einrichtung über MCP (`get_configuration` + `tune_recipe`). Nur dieser Weg hat ein Gegenstück.

| Mac-PR | Was (kurz, deutsch) | Windows | Status | Notiz |
|---|---|---|---|---|
| [#653](https://github.com/mgsgde/whisper-shortcut/pull/653) | Probleme in Anweisungsabschnitten werden zu Review-Befunden; beim Lesen eines Abschnitts kommen `built_in_instructions` und `built_in_note` mit | `McpConfigTools`: Bei einem angepassten Abschnitt bringen `get_configuration` (mit `include: system_prompts`) und die Ressource `system-prompt/*` jetzt die Standardanweisungen und eine Notiz mit | teilweise | Auf dem Mac sind die Abschnitte Zusätze zum festen Prompt. Auf Windows ersetzt ein angepasster Abschnitt den Standard ganz, darum ist die Notiz angepasst und kommt nur bei angepassten Abschnitten mit. Nicht übernommen: die Warnungen von `SystemPromptSectionGuide` (Überschriften wie Task/Rules/Output, „return only“, Grenze 1.200 Zeichen, mehr Formulierungen zum Bearbeiten markierten Texts). Sie gelten für Zusätze, nicht für ganze Prompts, und Windows hat keine Warnungen. Ebenfalls nicht übernommen: die Befunde `prompt.*`, die Regel in GENERAL REVIEW und der `ImproveModelTests`-Wächter. Sie hängen an `/improve`. |
| [#654](https://github.com/mgsgde/whisper-shortcut/pull/654) | `eval-improve.py`: Fälle zur Prompt-Hygiene, `--prompt-findings`, `--chatview` | - | Mac-Werkzeug-Doku | Eval-Skript für `/improve` mit privaten Fällen |
| [#655](https://github.com/mgsgde/whisper-shortcut/pull/655) | Menüzeile „Einrichtung verbessern …“ unter Chat, startet `/improve`; Hinweispunkt „Vorschläge für Ihre Einrichtung liegen bereit“ (Nutzungsdaten an, ≥ 200 Interaktionen, 42 Tage ohne `/improve`, höchstens 3-mal, Befund oder Neustarts) | kein `/improve`, kein Interaktionslog | bewusst anders | Wird nachgezogen, falls Windows `/improve` bekommt. Der Hinweis braucht dann auch ein Interaktionslog (Windows speichert keine Diktate). |
