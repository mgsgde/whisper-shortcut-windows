<#
.SYNOPSIS
  One-time setup (or removal) of the Task Scheduler task "WhisperShortcut Testlauf" used by the device tests.
  Run it yourself in a normal PowerShell window (not from Claude).

.DESCRIPTION
  The task has no trigger: it only runs on demand (schtasks /Run) and executes start-under-test.ps1, which starts or
  stops the WhisperShortcut test copy in your real user session. A copy of the script is placed in $Root\bin.
  Run this script again after start-under-test.ps1 changed.

.PARAMETER Remove
  Unregisters the task. The folder $Root stays; delete it by hand if wanted.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\e2e\register-test-task.ps1
  powershell -ExecutionPolicy Bypass -File tools\e2e\register-test-task.ps1 -Remove
#>
param(
  [switch]$Remove,
  [string]$Root = 'C:\wsw-testrun',
  [string]$TaskName = 'WhisperShortcut Testlauf'
)
$ErrorActionPreference = 'Stop'

if ($Remove) {
  if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    Write-Host "Aufgabe '$TaskName' entfernt."
  } else {
    Write-Host "Aufgabe '$TaskName' war nicht vorhanden."
  }
  Write-Host "Der Ordner $Root bleibt bestehen; er kann von Hand geloescht werden."
  return
}

$bin = Join-Path $Root 'bin'
New-Item -ItemType Directory -Force $Root | Out-Null
New-Item -ItemType Directory -Force $bin | Out-Null
$script = Join-Path $bin 'start-under-test.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'start-under-test.ps1') -Destination $script -Force

$user = "$env:USERDOMAIN\$env:USERNAME"
$arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Root `"$Root`""

Write-Host 'Registriert wird:'
Write-Host "  Name:        $TaskName"
Write-Host "  Benutzer:    $user"
Write-Host '  Anmeldetyp:  Interactive (nur bei angemeldetem Benutzer), RunLevel Limited'
Write-Host "  Befehl:      powershell.exe $arguments"
Write-Host '  Ausloeser:   kein Ausloeser, nur auf Anforderung'
Write-Host '  Einstellungen: Akku erlaubt, Zeitlimit 5 Minuten, keine parallelen Instanzen'

$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arguments
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
  -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $TaskName -Action $action -Principal $principal -Settings $settings `
  -Description 'Starts/stops the WhisperShortcut test copy for the device tests (tools/e2e/start-under-test.ps1).' -Force | Out-Null

Write-Host ''
Write-Host "Aufgabe '$TaskName' ist eingerichtet."
Write-Host 'Claude loest sie so aus:'
Write-Host "  schtasks /Run /TN `"$TaskName`""
