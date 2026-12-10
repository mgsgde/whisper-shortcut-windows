# Gerätetests (echte Hotkeys, Testmikrofon, Notepad)

Ein Build wird auf dem echten Desktop getestet: vorbereitete Sprachaufnahmen laufen statt des Mikrofons durch die
Dev-Testkopie, die Tastenkürzel werden per SendInput gedrückt, das Ergebnis wird aus Notepad und dem Dev-Log beurteilt.

## Ablauf

Claude → `C:\wsw-testrun\request.json` → geplante Aufgabe „WhisperShortcut Testlauf" → `start-under-test.ps1` →
Dev-Testkopie (`C:\wsw-testrun\app`, mit Testmikrofon `WSW_TEST_MIC_DIR`) → Log und Notepad →
Bericht in `C:\wsw-testrun\reports\<Zeit>.md` (Screenshots bei Fehlern daneben).

Die Testkopie wird nur über die Aufgabe gestartet (echte Benutzersitzung), nie direkt aus Claudes Shell.

## Einmalig einrichten (Magnus, normales PowerShell-Fenster)

```
powershell -ExecutionPolicy Bypass -File tools\e2e\register-test-task.ps1
```

Die Aufgabe hat keinen Auslöser, sie läuft nur auf Anforderung (`schtasks /Run /TN "WhisperShortcut Testlauf"`).
Nach Änderungen an `start-under-test.ps1` das Skript erneut ausführen. Das Dev-Profil braucht einmal Einstellungen
mit Schlüsseln: `tools\dev\dev-daily.ps1 copy-settings` (nur nötig, wenn Dev noch keine hat).

## Ausführen

```
powershell -ExecutionPolicy Bypass -File tools\e2e\run-device-tests.ps1 -Exe <pfad\WhisperShortcut.exe>
powershell -ExecutionPolicy Bypass -File tools\e2e\run-device-tests.ps1 -Exe <pfad> -Cases openai-*
powershell -ExecutionPolicy Bypass -File tools\e2e\run-device-tests.ps1 -Exe <pfad> -ListCases
```

`-ListCases` zeigt die Fälle mit Aufnahme, Dauer und Erwartung und ändert nichts. Während des Laufs nicht an
Maus und Tastatur arbeiten (Fokus und Tastendrücke gehören dem Test). Exit-Code: 0 ok, 1 Fehlschlag, 2 Setup-Fehler.
Fälle stehen in `tools\e2e\device-cases.json` (Profile, Fälle, Ersatz-Audio aus `test-audio`).

## Was geändert und wieder hergestellt wird

- Dev-App und normale App werden für den Lauf beendet und danach wieder gestartet, falls sie liefen.
- Dev-Einstellungen werden einmal gesichert; jedes Profil setzt nur einzelne Schlüssel auf die Sicherung und am Ende
  wird die Sicherung zurückgespielt. Die Einstellungen der normalen App werden nie angefasst.
- Die Zwischenablage (Text) wird am Ende zurückgesetzt, das eigene Notepad-Fenster wird geschlossen.
- Läuft eine Meeting-Aufnahme, startet der Testlauf nicht.

## Stimmen

Die Aufnahmen liegen nie im Repo (öffentlich), sondern in `%USERPROFILE%\wsw-testvoice` (`manifest.json` und
`<id>.wav`, Parameter `-VoiceDir`). Fehlt eine Aufnahme, nimmt der Lauf Ersatz-Audio aus `test-audio` oder
überspringt den Fall.

## Entfernen

```
powershell -ExecutionPolicy Bypass -File tools\e2e\register-test-task.ps1 -Remove
```

Der Ordner `C:\wsw-testrun` bleibt und kann von Hand gelöscht werden.

## Nächster Schritt

Ein nächtlicher Lauf (Zeitplan) ist noch nicht Teil davon.
