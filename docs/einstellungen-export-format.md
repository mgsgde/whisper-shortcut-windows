# Settings export file (Mac and Windows)

Asked for by Martin Senft (2026-12-17): set WhisperShortcut up and test it on one computer, then carry the
setup to a customer's computer. He uses both macOS and Windows, so one file format serves both apps.
Settings → Allgemein → Daten & Zurücksetzen → „Einstellungen exportieren …“ / „Einstellungen importieren …“.

## File

UTF-8 JSON, extension `.whispershortcut.json`, suggested name `WhisperShortcut-Einstellungen-YYYY-MM-DD.whispershortcut.json`.

```json
{
  "format": "whispershortcut-settings",
  "version": 1,
  "exportedAt": "2026-12-17T10:00:00Z",
  "source": { "platform": "windows", "appVersion": "0.7.23" },
  "templates": [ { "name": "Behandlung", "instructions": "…" } ],
  "glossary": [ "Osteopathie", "Faszien (not \"Faszin\")" ],
  "windows": { "…": "platform settings, see below" }
}
```

- `format` must be `whispershortcut-settings`, else the import refuses the file.
- `version` greater than the app knows: the import refuses and asks for an update. Unknown fields are ignored.
- `templates` and `glossary` are **portable**: both apps read them from a file of either platform.
- One **platform section**, `windows` or `mac`, holds everything whose meaning differs between the apps
  (prompts: Windows stores whole prompts, the Mac only additions to built-in instructions; model ids;
  voices). An app applies only its own section and says in the preview that the other one was skipped.

## Never in the file

API keys (not even encrypted), microphone, shortcuts (template shortcuts too: they collide on the
customer's computer), offline mode and offline model, usage data and logs, writing-style profile,
onboarding/update/window state, last-used template.

## Import

1. Pick the file. 2. Preview: what it adds and replaces, and what is skipped. 3. „Übernehmen“.

- **Templates:** matched by name (trimmed, case-insensitive). Same name → instructions replaced, its id and
  shortcut kept. New name → added without shortcut. Templates not in the file stay.
- **Glossary:** merged. A line already there (trimmed, case-insensitive) is not added twice. Nothing is removed.
- **Platform section:** every key in it replaces the current value. Keys not in it stay.
- The settings are saved the usual way, so the previous file becomes `settings.json.prev` (Windows).

## Windows section

Keys are the `settings.json` names, allowlisted in `SettingsTransfer.WindowsKeys` (Core). A new setting is
not exported until it is added there on purpose.
