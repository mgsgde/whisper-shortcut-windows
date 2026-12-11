<#
.SYNOPSIS
  Starts or stops the WhisperShortcut test copy for the device tests. Run by the scheduled task
  "WhisperShortcut Testlauf" in the real user session (never by hand, never from Claude's shell).

.DESCRIPTION
  Reads $Root\request.json:
    { requestId, action: "start"|"stop", exe, settings (object or null), stopDev, stopNormal }
  and writes the answer to $Root\started.json: { requestId, action, ok, error, pid, time }.
  Session state (what ran before, settings backup) lives in $Root\state.json until "stop".

  start: the exe must lie below $Root (an installed copy is never started or modified). Stops a running test copy,
         quits the installed Dev/normal app if allowed, backs up the Dev settings once per session, applies the
         requested settings keys on top of the backup, sets WSW_TEST_MIC_DIR and starts the test copy.
  stop : stops the test copy, restores the Dev settings, restarts what ran before, removes state.json.

.PARAMETER Root
  Hand-off folder, default C:\wsw-testrun.
#>
param([string]$Root = 'C:\wsw-testrun')
$ErrorActionPreference = 'Stop'

$LogFile = Join-Path $Root 'start-under-test.log'
$RequestFile = Join-Path $Root 'request.json'
$AnswerFile = Join-Path $Root 'started.json'
$StateFile = Join-Path $Root 'state.json'
$BackupFile = Join-Path $Root 'settings-backup.json'
$MarkerName = 'live-meeting-recording.json'
$DevQuitEvent = 'Local\WhisperShortcut.Windows.Dev.Quit'
$NormalQuitEvent = 'Local\WhisperShortcut.Windows.Quit'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false

New-Item -ItemType Directory -Force $Root | Out-Null

function Log([string]$msg) {
  $line = '{0:yyyy-MM-dd HH:mm:ss.fff} {1}' -f (Get-Date), $msg
  try { Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8 } catch { }
}

function Write-Answer($req, [bool]$ok, $err, $procId) {
  $obj = [ordered]@{
    requestId = $(if ($req) { $req.requestId } else { $null })
    action    = $(if ($req) { $req.action } else { $null })
    ok        = $ok
    error     = $err
    pid       = $procId
    time      = (Get-Date).ToString('o')
  }
  $tmp = $AnswerFile + '.tmp'
  [IO.File]::WriteAllText($tmp, ($obj | ConvertTo-Json -Depth 5), $Utf8NoBom)
  Move-Item -LiteralPath $tmp -Destination $AnswerFile -Force
}

function Get-InstanceProcess([string]$exe) {
  Get-Process -Name WhisperShortcut -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq [IO.Path]::GetFullPath($exe)) } catch { $false }
  }
}

function Test-MeetingRecording([string]$localDir) {
  $f = Join-Path $localDir $MarkerName
  if (-not (Test-Path -LiteralPath $f)) { return $false }
  try { $m = Get-Content -LiteralPath $f -Raw -Encoding UTF8 | ConvertFrom-Json } catch { return $false }
  if (-not ($m.pid -as [int])) { return $false }
  return [bool](Get-Process -Id ([int]$m.pid) -ErrorAction SilentlyContinue)
}

function Stop-Instance([string]$exe, [string]$quitEvent, [string]$label) {
  $p = @(Get-InstanceProcess $exe)
  if ($p.Count -eq 0) { return }
  Log "Beende $label (Quit-Ereignis)"
  try {
    $ev = [System.Threading.EventWaitHandle]::OpenExisting($quitEvent)
    [void]$ev.Set(); $ev.Dispose()
  } catch { Log "Quit-Ereignis nicht gefunden ($quitEvent)" }
  foreach ($x in $p) { [void]$x.WaitForExit(10000) }
  $rest = @(Get-InstanceProcess $exe)
  if ($rest.Count -gt 0) {
    Log "$label reagiert nicht, beende den Prozess"
    $rest | Stop-Process -Force -ErrorAction SilentlyContinue
  }
  Start-Sleep -Milliseconds 500
}

function Read-State {
  if (Test-Path -LiteralPath $StateFile) { return (Get-Content -LiteralPath $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json) }
  return $null
}

function Write-State($s) { [IO.File]::WriteAllText($StateFile, ($s | ConvertTo-Json -Depth 5), $Utf8NoBom) }

$req = $null
$first = $false
try {
  Log '--- Start ---'
  if (-not (Test-Path -LiteralPath $RequestFile)) { throw 'request.json fehlt' }
  $req = Get-Content -LiteralPath $RequestFile -Raw -Encoding UTF8 | ConvertFrom-Json
  Log ('Anfrage {0}: {1}' -f $req.requestId, $req.action)

  $programs = Join-Path $env:LOCALAPPDATA 'Programs'
  $devExe = Join-Path $programs 'WhisperShortcut Dev\WhisperShortcut.exe'
  $normalExe = Join-Path $programs 'WhisperShortcut\WhisperShortcut.exe'
  $devSettings = Join-Path $env:APPDATA 'WhisperShortcut Dev\settings.json'
  $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'

  if ($req.action -ne 'start' -and $req.action -ne 'stop') { throw "Unbekannte Aktion: $($req.action)" }
  if (-not $req.exe) { throw 'exe fehlt in der Anfrage' }
  $exe = [IO.Path]::GetFullPath([string]$req.exe)
  if (-not $exe.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) { throw 'exe liegt nicht unterhalb des Testordners' }

  if ($req.action -eq 'start') {
    if (-not (Test-Path -LiteralPath $exe)) { throw 'exe nicht gefunden' }
    $marker = Join-Path (Split-Path $exe) 'dev-instance.txt'
    if (-not (Test-Path -LiteralPath $marker)) { [IO.File]::WriteAllText($marker, 'test', $Utf8NoBom) }

    foreach ($d in @((Join-Path $env:LOCALAPPDATA 'WhisperShortcut Dev'), (Join-Path $env:LOCALAPPDATA 'WhisperShortcut'))) {
      if (Test-MeetingRecording $d) { throw 'Eine Meeting-Aufnahme laeuft, Testlauf abgebrochen' }
    }

    Stop-Instance $exe $DevQuitEvent 'Testkopie'

    $state = Read-State
    $first = ($null -eq $state)
    $devRunning = [bool](Get-InstanceProcess $devExe)
    $normalRunning = [bool](Get-InstanceProcess $normalExe)
    if ($first) {
      $state = [ordered]@{ devWasRunning = $devRunning; normalWasRunning = $normalRunning; settingsBackup = $null; settingsExisted = $false }
      if (Test-Path -LiteralPath $devSettings) {
        Copy-Item -LiteralPath $devSettings -Destination $BackupFile -Force
        $state.settingsBackup = $BackupFile
        $state.settingsExisted = $true
      }
      Write-State $state
      Log ('Sitzung angelegt (Dev lief: {0}, normal lief: {1}, Einstellungen vorhanden: {2})' -f $devRunning, $normalRunning, $state.settingsExisted)
    }

    if ($devRunning) {
      if ($req.stopDev) { Stop-Instance $devExe $DevQuitEvent 'Dev-App' }
      else { throw 'Dev laeuft; stopDev nicht gesetzt' }
    }
    if ($normalRunning -and $req.stopNormal) { Stop-Instance $normalExe $NormalQuitEvent 'normale App' }

    if ($null -ne $req.settings) {
      if (-not (Test-Path -LiteralPath $BackupFile)) {
        throw 'Dev hat noch keine Einstellungen: einmal tools\dev\dev-daily.ps1 copy-settings ausfuehren'
      }
      $obj = Get-Content -LiteralPath $BackupFile -Raw -Encoding UTF8 | ConvertFrom-Json
      $keys = @()
      foreach ($prop in $req.settings.PSObject.Properties) {
        $obj | Add-Member -NotePropertyName $prop.Name -NotePropertyValue $prop.Value -Force
        $keys += $prop.Name
      }
      New-Item -ItemType Directory -Force (Split-Path $devSettings) | Out-Null
      [IO.File]::WriteAllText($devSettings, ($obj | ConvertTo-Json -Depth 50), $Utf8NoBom)
      $shown = @()
      foreach ($k in $keys) {
        if ($k -match 'key') { $shown += "$k=<verborgen>" }
        else { $shown += ('{0}={1}' -f $k, $req.settings.$k) }
      }
      Log ('Einstellungen gesetzt: ' + ($shown -join ', '))
    }

    $mic = Join-Path $Root 'mic'
    New-Item -ItemType Directory -Force $mic | Out-Null
    $stale = Join-Path $mic 'next.wav'
    if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
    $env:WSW_TEST_MIC_DIR = $mic
    $proc = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    Log ('Testkopie gestartet, pid {0}' -f $proc.Id)
    Write-Answer $req $true $null $proc.Id
  }
  else {
    Stop-Instance $exe $DevQuitEvent 'Testkopie'
    $state = Read-State
    if ($state) {
      if ($state.settingsExisted -and $state.settingsBackup -and (Test-Path -LiteralPath $state.settingsBackup)) {
        Copy-Item -LiteralPath $state.settingsBackup -Destination $devSettings -Force
        Log 'Dev-Einstellungen wiederhergestellt'
      }
      elseif (-not $state.settingsExisted -and (Test-Path -LiteralPath $devSettings)) {
        Remove-Item -LiteralPath $devSettings -Force
        Log 'Dev-Einstellungen entfernt (gab es vorher nicht)'
      }
      Remove-Item Env:WSW_TEST_MIC_DIR -ErrorAction SilentlyContinue
      if ($state.devWasRunning -and (Test-Path -LiteralPath $devExe)) {
        [void](Start-Process -FilePath $devExe -WorkingDirectory (Split-Path $devExe) -PassThru)
        Log 'Dev-App neu gestartet'
      }
      if ($state.normalWasRunning -and (Test-Path -LiteralPath $normalExe)) {
        [void](Start-Process -FilePath $normalExe -WorkingDirectory (Split-Path $normalExe) -PassThru)
        Log 'Normale App neu gestartet'
      }
      Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
      Remove-Item -LiteralPath $BackupFile -Force -ErrorAction SilentlyContinue
    }
    Write-Answer $req $true $null $null
  }
  Log '--- Ende (ok) ---'
}
catch {
  $m = $_.Exception.Message
  Log "FEHLER: $m"
  if ($first) {
    # Diese Sitzung wurde von diesem Aufruf angelegt: verwerfen, sonst scheitert jeder Folgelauf am alten Stand.
    if ($state -and $state.settingsBackup) { Remove-Item -LiteralPath $state.settingsBackup -Force -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
    Log 'Sitzung nach fehlgeschlagenem Start verworfen'
  }
  try { Write-Answer $req $false $m $null } catch { Log "Antwort nicht schreibbar: $($_.Exception.Message)" }
  exit 1
}
