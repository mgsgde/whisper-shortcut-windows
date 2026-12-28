<#
.SYNOPSIS
  Device tests: plays prepared voice recordings through the real hotkeys of a WhisperShortcut test copy (Dev
  instance with test microphone), types/pastes into Notepad and judges the result from Notepad text and the Dev log.

.DESCRIPTION
  Flow: this script -> $Root\request.json -> scheduled task "WhisperShortcut Testlauf" -> start-under-test.ps1 ->
  Dev test copy with WSW_TEST_MIC_DIR -> hotkeys via SendInput -> Dev log + Notepad -> Markdown report.
  The test copy is started only through the scheduled task, never directly. Installed apps are not modified; the
  Dev settings are backed up and restored by start-under-test.ps1. Nothing is written under AppData; everything
  hands over through $Root. The real Dev paths are derived from USERPROFILE because Claude's shell may redirect
  APPDATA/LOCALAPPDATA.

  Exit codes: 0 no FAIL, 1 at least one FAIL, 2 setup error.

.PARAMETER Exe
  Build of WhisperShortcut.exe to test (copied to $Root\app).
.PARAMETER Cases
  Case ids or wildcard patterns (for example openai-*). Default: all.
.PARAMETER VoiceDir
  Folder with manifest.json and <id>.wav recordings (never in the repo). Missing voices fall back to test-audio.
.PARAMETER ListCases
  Prints the resolved cases (voice file, duration, expectation) and exits without touching anything.
.PARAMETER KeepRunning
  Skips the final stop (test copy keeps running, settings are not restored).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\e2e\run-device-tests.ps1 -Exe D:\build\WhisperShortcut.exe
  powershell -ExecutionPolicy Bypass -File tools\e2e\run-device-tests.ps1 -Exe C:\Windows\notepad.exe -ListCases
#>
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [string[]]$Cases,
  [string]$VoiceDir = (Join-Path $env:USERPROFILE 'wsw-testvoice'),
  [string]$Root = 'C:\wsw-testrun',
  [string]$CasesFile,
  [string]$TaskName = 'WhisperShortcut Testlauf',
  [string]$DevLog = (Join-Path $env:USERPROFILE 'AppData\Local\WhisperShortcut Dev\wsw.log'),
  [string]$DevSettings = (Join-Path $env:USERPROFILE 'AppData\Roaming\WhisperShortcut Dev\settings.json'),
  [switch]$ListCases,
  [switch]$KeepRunning,
  [double]$MinCoverage = 0.6
)
$ErrorActionPreference = 'Stop'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $CasesFile) { $CasesFile = Join-Path $scriptDir 'device-cases.json' }
$repoRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)

# ---------------------------------------------------------------- helpers (no side effects)

function Get-Words([string]$s) {
  $s = $s.ToLowerInvariant().Replace([string][char]0xE4, 'ae').Replace([string][char]0xF6, 'oe').Replace([string][char]0xFC, 'ue').Replace([string][char]0xDF, 'ss')
  return @([regex]::Matches($s, '[a-z0-9]+') | ForEach-Object { $_.Value })
}

function Get-WavSeconds([string]$path) {
  $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
  try {
    $br = New-Object IO.BinaryReader($fs)
    if ($fs.Length -lt 12) { return $null }
    $riff = [Text.Encoding]::ASCII.GetString($br.ReadBytes(4)); [void]$br.ReadUInt32()
    $wave = [Text.Encoding]::ASCII.GetString($br.ReadBytes(4))
    if ($riff -ne 'RIFF' -or $wave -ne 'WAVE') { return $null }
    $byteRate = 0
    while ($fs.Position + 8 -le $fs.Length) {
      $id = [Text.Encoding]::ASCII.GetString($br.ReadBytes(4))
      $size = [uint32]$br.ReadUInt32()
      if ($id -eq 'fmt ') {
        $start = $fs.Position
        [void]$br.ReadBytes(8)
        $byteRate = $br.ReadUInt32()
        $fs.Position = $start + $size
      }
      elseif ($id -eq 'data') {
        $remaining = $fs.Length - $fs.Position
        $bytes = [double]$size
        if ($size -gt $remaining) { $bytes = [double]$remaining }
        if ($byteRate -le 0) { return $null }
        return $bytes / $byteRate
      }
      else {
        $next = $fs.Position + [int64]$size + ($size % 2)
        if ($next -gt $fs.Length) { return $null }
        $fs.Position = $next
      }
    }
    return $null
  }
  finally { $fs.Dispose() }
}

function Format-Sec([double]$s) { return ($s.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)).Replace('.', ',') }

$manifest = @{}
$manifestPath = Join-Path $VoiceDir 'manifest.json'
if (Test-Path -LiteralPath $manifestPath) {
  try {
    # PS 5.1 emits a JSON array as one object: assign first, then enumerate (@(...) would wrap it).
    $parsed = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($m in $parsed) {
      if ($m -and $m.id) { $manifest[[string]$m.id] = $m }
    }
  } catch { Write-Host "Manifest nicht lesbar: $($_.Exception.Message)" }
}

$spec = Get-Content -LiteralPath $CasesFile -Raw -Encoding UTF8 | ConvertFrom-Json

# Returns @{ File; Expect; Duration; Source } or $null when the voice is missing.
function Resolve-Voice([string]$id) {
  $wav = Join-Path $VoiceDir "$id.wav"
  if ($manifest.ContainsKey($id) -and (Test-Path -LiteralPath $wav)) {
    $m = $manifest[$id]
    $dur = $null
    if ($m.durationSec) { $dur = [double]$m.durationSec }
    if (-not $dur) { $dur = Get-WavSeconds $wav }
    return @{ File = $wav; Expect = @($m.expect | Where-Object { $_ }); Duration = $dur; Source = 'Aufnahme' }
  }
  $fb = $null
  if ($spec.fallbackVoice) { $fb = $spec.fallbackVoice.PSObject.Properties[$id] }
  if ($fb) {
    $f = Join-Path $repoRoot ([string]$fb.Value.file -replace '/', '\')
    if (Test-Path -LiteralPath $f) {
      return @{ File = $f; Expect = @($fb.Value.expect | Where-Object { $_ }); Duration = (Get-WavSeconds $f); Source = 'Ersatz (test-audio)' }
    }
  }
  return $null
}

# Selected cases (file order), each with .Voice (or $null) and .Profile.
$selected = @()
if ($Cases) { $Cases = @($Cases | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
foreach ($c in @($spec.cases)) {
  $ok = $true
  if ($Cases -and $Cases.Count -gt 0) {
    $ok = $false
    foreach ($p in $Cases) { if ($c.id -like $p) { $ok = $true; break } }
  }
  if (-not $ok) { continue }
  $prof = $spec.profiles.PSObject.Properties[[string]$c.profile]
  if (-not $prof) { throw "Profil '$($c.profile)' fehlt in $CasesFile" }
  $selected += [pscustomobject]@{ Case = $c; Profile = $prof.Value; Voice = (Resolve-Voice ([string]$c.voice)) }
}
if ($selected.Count -eq 0) { Write-Host 'Keine passenden Faelle.'; exit 2 }

if ($ListCases) {
  foreach ($s in $selected) {
    $c = $s.Case
    if ($s.Voice) {
      $d = ''
      if ($s.Voice.Duration) { $d = (Format-Sec $s.Voice.Duration) + ' s' }
      $exp = 'nur nicht leer'
      if (@($s.Voice.Expect).Count -gt 0) { $exp = ($s.Voice.Expect -join ', ') }
      if ($c.expect -eq 'nothing') { $exp = 'nichts einfuegen' }
      Write-Host ('{0,-14} {1,-8} {2,-7} {3,-8} {4}  {5}  [{6}]  erwartet: {7}' -f $c.id, $c.profile, $c.mode, $c.expect, $d, $s.Voice.File, $s.Voice.Source, $exp)
    }
    else {
      Write-Host ('{0,-14} {1,-8} {2,-7} {3,-8} SKIP: Aufnahme {4} fehlt' -f $c.id, $c.profile, $c.mode, $c.expect, $c.voice)
    }
  }
  exit 0
}

# ---------------------------------------------------------------- real run only below

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
namespace WswE2e {
  public static class Native {
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    const uint KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2, KEYEVENTF_UNICODE = 4;
    const int StepMs = 30;

    static void Send(ushort vk, ushort scan, uint flags) {
      INPUT[] a = new INPUT[1];
      a[0].type = 1;
      a[0].u.ki.wVk = vk; a[0].u.ki.wScan = scan; a[0].u.ki.dwFlags = flags;
      SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
      Thread.Sleep(StepMs);
    }

    static ushort ModVk(string m) {
      switch (m.ToLowerInvariant()) {
        case "ctrl": case "control": return 0x11;
        case "alt": return 0x12;
        case "shift": return 0x10;
        case "win": return 0x5B;
      }
      return 0;
    }

    static bool KeyVk(string k, out ushort vk, out bool ext) {
      ext = false; vk = 0;
      string u = k.ToUpperInvariant();
      if (u.Length == 1 && u[0] >= 'A' && u[0] <= 'Z') { vk = (ushort)u[0]; return true; }
      if (u.Length == 1 && u[0] >= '0' && u[0] <= '9') { vk = (ushort)u[0]; return true; }
      if (u[0] == 'F' && u.Length >= 2) {
        int n;
        if (int.TryParse(u.Substring(1), out n) && n >= 1 && n <= 24) { vk = (ushort)(0x70 + n - 1); return true; }
      }
      switch (u) {
        case "DELETE": vk = 0x2E; ext = true; return true;
        case "END": vk = 0x23; ext = true; return true;
        case "HOME": vk = 0x24; ext = true; return true;
        case "ENTER": case "RETURN": vk = 0x0D; return true;
        case "ESCAPE": case "ESC": vk = 0x1B; return true;
      }
      return false;
    }

    // "Alt+1", "Ctrl+Shift+D", "Ctrl+A": modifiers down, key down, key up, modifiers up (reverse).
    public static void KeyCombo(string combo) {
      string[] parts = combo.Split('+');
      List<ushort> mods = new List<ushort>();
      ushort vk = 0; bool ext = false; bool haveKey = false;
      for (int i = 0; i < parts.Length; i++) {
        string p = parts[i].Trim();
        if (p.Length == 0) continue;
        ushort m = (i < parts.Length - 1) ? ModVk(p) : (ushort)0;
        if (m != 0) { mods.Add(m); continue; }
        if (!KeyVk(p, out vk, out ext)) throw new ArgumentException("Unbekannte Taste: " + p);
        haveKey = true;
      }
      if (!haveKey) throw new ArgumentException("Keine Taste in: " + combo);
      foreach (ushort m in mods) Send(m, 0, 0);
      Send(vk, 0, ext ? KEYEVENTF_EXTENDEDKEY : 0);
      Send(vk, 0, (ext ? KEYEVENTF_EXTENDEDKEY : 0) | KEYEVENTF_KEYUP);
      for (int i = mods.Count - 1; i >= 0; i--) Send(mods[i], 0, KEYEVENTF_KEYUP);
    }

    public static void TypeText(string text) {
      foreach (char ch in text) {
        Send(0, ch, KEYEVENTF_UNICODE);
        Send(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
      }
    }

    public static bool Focus(IntPtr hwnd) {
      if (IsIconic(hwnd)) ShowWindow(hwnd, 9);
      IntPtr fg = GetForegroundWindow();
      uint pid;
      uint fgThread = GetWindowThreadProcessId(fg, out pid);
      uint me = GetCurrentThreadId();
      bool attached = false;
      if (fgThread != 0 && fgThread != me) attached = AttachThreadInput(me, fgThread, true);
      BringWindowToTop(hwnd);
      SetForegroundWindow(hwnd);
      if (attached) AttachThreadInput(me, fgThread, false);
      Thread.Sleep(150);
      return GetForegroundWindow() == hwnd;
    }

    // Visible top-level windows with the given window class name (Windows 11 Notepad: "Notepad").
    public static IntPtr[] TopWindowsOfClass(string cls) {
      List<IntPtr> found = new List<IntPtr>();
      EnumWindows(delegate (IntPtr h, IntPtr l) {
        if (IsWindowVisible(h)) {
          System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
          GetClassName(h, sb, 256);
          if (sb.ToString() == cls) found.Add(h);
        }
        return true;
      }, IntPtr.Zero);
      return found.ToArray();
    }

    public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); }

    public static uint WindowPid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }

    public static void Screenshot(string path) {
      int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
      using (Bitmap bmp = new Bitmap(w, h))
      using (Graphics g = Graphics.FromImage(bmp)) {
        g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
        bmp.Save(path, ImageFormat.Png);
      }
    }
  }
}
'@

# ---------------------------------------------------------------- log + task helpers

$script:Results = @()
$script:StartErrors = [ordered]@{}
$script:ReportFile = $null
$script:Notepad = $null
$script:NotepadHwnd = [IntPtr]::Zero
$script:ClipSaved = $false
$script:ClipText = $null
$script:TestStarted = $false
$testExe = Join-Path $Root 'app\WhisperShortcut.exe'

function Read-LogLines([int]$from) {
  # Returns @{ Count; Lines } where Lines are the lines from index $from (0 if the file shrank).
  if (-not (Test-Path -LiteralPath $DevLog)) { return @{ Count = 0; Lines = @() } }
  $fs = [IO.File]::Open($DevLog, 'Open', 'Read', 'ReadWrite,Delete')
  try {
    $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)
    $text = $sr.ReadToEnd()
  }
  finally { $fs.Dispose() }
  $all = @($text -split "`n" | ForEach-Object { $_.TrimEnd("`r") })
  if ($all.Count -gt 0 -and $all[$all.Count - 1] -eq '') { $all = @($all[0..($all.Count - 2)]) }
  if ($all.Count -lt $from) { $from = 0 }
  $lines = @()
  if ($all.Count -gt $from) { $lines = @($all[$from..($all.Count - 1)]) }
  return @{ Count = $all.Count; Lines = $lines }
}

function Get-LogCount { return (Read-LogLines 0).Count }

# Waits until a line after $from matches $pattern; returns that line or $null.
function Wait-LogMatch([int]$from, [string]$pattern, [double]$timeoutSec) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  do {
    $r = Read-LogLines $from
    foreach ($l in $r.Lines) { if ($l -match $pattern) { return $l } }
    Start-Sleep -Milliseconds 200
  } while ($sw.Elapsed.TotalSeconds -lt $timeoutSec)
  return $null
}

function Invoke-TestTask([string]$action, $settings) {
  $id = [guid]::NewGuid().ToString()
  $req = [ordered]@{ requestId = $id; action = $action; exe = $testExe; settings = $settings; stopDev = $true; stopNormal = $true }
  [IO.File]::WriteAllText((Join-Path $Root 'request.json'), ($req | ConvertTo-Json -Depth 20), $Utf8NoBom)
  $answerFile = Join-Path $Root 'started.json'
  Remove-Item -LiteralPath $answerFile -Force -ErrorAction SilentlyContinue
  & schtasks /Run /TN $TaskName | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "schtasks /Run fehlgeschlagen (Exit $LASTEXITCODE)" }
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt 60) {
    if (Test-Path -LiteralPath $answerFile) {
      try {
        $a = Get-Content -LiteralPath $answerFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($a.requestId -eq $id) {
          if (-not $a.ok) { throw "Testlauf-Aufgabe: $($a.error)" }
          return $a
        }
      }
      catch { if ($_.Exception.Message -like 'Testlauf-Aufgabe:*') { throw } }
    }
    Start-Sleep -Milliseconds 300
  }
  throw 'Keine Antwort der Aufgabe innerhalb von 60 s (started.json)'
}

function Test-FocusNotepad {
  $ok = [WswE2e.Native]::Focus($script:NotepadHwnd)
  if (-not $ok) {
    try { $ok = (New-Object -ComObject WScript.Shell).AppActivate([int][WswE2e.Native]::WindowPid($script:NotepadHwnd)); Start-Sleep -Milliseconds 200 } catch { $ok = $false }
    if ($ok) { $ok = ([WswE2e.Native]::Focus($script:NotepadHwnd)) -or $true }
  }
  return $ok
}

function Send-Keys([string]$combo) {
  if (-not (Test-FocusNotepad)) { throw 'Notepad-Fokus nicht erhalten' }
  [WswE2e.Native]::KeyCombo($combo)
}

function Read-NotepadText {
  if (-not (Test-FocusNotepad)) { throw 'Notepad-Fokus nicht erhalten' }
  $marker = 'wsw-empty-' + [guid]::NewGuid().ToString('N')
  Set-Clipboard -Value $marker
  [WswE2e.Native]::KeyCombo('Ctrl+A')
  [WswE2e.Native]::KeyCombo('Ctrl+C')
  Start-Sleep -Milliseconds 300
  $t = Get-Clipboard -Raw
  [WswE2e.Native]::KeyCombo('End')
  if ($null -eq $t -or $t -eq $marker) { return '' }
  return $t
}

# ---------------------------------------------------------------- one case

$evidencePattern = 'Hotkey|TEST-MIC|recorded|SPEECH-GATE|No speech|HTTP \d{3}, request|Chunked|chars raw|Pasted|Notify|ERROR|selection|compose|restored'

function Invoke-Case($s, $hotkeys, [string]$shotDir, $profileState) {
  $c = $s.Case
  $voice = $s.Voice
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $res = [ordered]@{ Id = $c.id; Profile = $c.profile; Result = 'FAIL'; Reason = ''; Text = ''; Evidence = @(); Shot = $null; Seconds = 0.0; Mode = $c.mode }
  $isPrompt = ($c.mode -eq 'prompt')
  $hotkey = $hotkeys.Dictate
  if ($isPrompt) { $hotkey = $hotkeys.Prompt }
  $outcomePasted = $(if ($isPrompt) { 'Prompt[^:]*: Pasted' } else { 'Dictate[^:]*: Pasted' })
  $recording = $false
  $n = 0
  $caseLines = @()
  $text = ''
  try {
    # 1. clean Notepad, optional selection
    if (-not (Test-FocusNotepad)) { throw 'Notepad-Fokus nicht erhalten' }
    [WswE2e.Native]::KeyCombo('Ctrl+A'); [WswE2e.Native]::KeyCombo('Delete')
    $selection = $null
    if ($c.selection) {
      $selection = [string]$c.selection
      [WswE2e.Native]::TypeText($selection)
      [WswE2e.Native]::KeyCombo('Ctrl+A')
    }
    Start-Sleep -Milliseconds 300
    # 2. clipboard sentinel
    $sentinel = 'wsw-sentinel-' + [guid]::NewGuid().ToString('N')
    Set-Clipboard -Value $sentinel
    # 3. log position, hand over the voice file
    $n = Get-LogCount
    $mic = Join-Path $Root 'mic'
    $tmp = Join-Path $mic 'next.tmp'
    Copy-Item -LiteralPath $voice.File -Destination $tmp -Force
    Move-Item -LiteralPath $tmp -Destination (Join-Path $mic 'next.wav') -Force
    # 4. start recording
    Send-Keys $hotkey
    $recording = $true
    $hk = Wait-LogMatch $n 'Hotkey (Dictate|Prompt) in state Idle' 5
    $used = Wait-LogMatch $n 'TEST-MIC: used-' 5
    if (-not $hk) { throw 'Hotkey kam nicht an (keine Zeile "Hotkey ... in state Idle")' }
    if (-not $used) { throw 'Testmikrofon nicht benutzt' }
    # 5. wait for the recording length, stop
    $dur = 3.0
    if ($voice.Duration) { $dur = [double]$voice.Duration }
    Start-Sleep -Milliseconds ([int](($dur + 1.0) * 1000))
    $m = Get-LogCount
    Send-Keys $hotkey
    $recording = $false
    # 6. outcome
    $timeout = 90
    if ($c.timeoutSec) { $timeout = [double]$c.timeoutSec }
    $outcome = $null
    $recordedAt = $null
    $wait = [Diagnostics.Stopwatch]::StartNew()
    while ($wait.Elapsed.TotalSeconds -lt $timeout) {
      $r = Read-LogLines $m
      $caseLines = $r.Lines
      $hit = $caseLines | Where-Object { $_ -match "$outcomePasted|Notify: | ERROR " } | Select-Object -First 1
      if ($hit) {
        $outcome = $hit
        if ($hit -notmatch $outcomePasted) {
          Start-Sleep -Milliseconds 1500
          $caseLines = (Read-LogLines $m).Lines
        }
        break
      }
      if ($c.expect -eq 'nothing') {
        if (-not $recordedAt -and ($caseLines | Where-Object { $_ -match 'recorded' })) { $recordedAt = Get-Date }
        $noSpeech = $caseLines | Where-Object { $_ -match 'No speech|SPEECH-GATE: noSpeech' }
        if ($recordedAt -and $noSpeech -and ((Get-Date) - $recordedAt).TotalSeconds -ge 15) { $outcome = 'none'; break }
      }
      Start-Sleep -Milliseconds 300
    }
    $caseLines = (Read-LogLines $n).Lines
    $afterStop = (Read-LogLines $m).Lines
    $pasted = @($afterStop | Where-Object { $_ -match $outcomePasted }).Count -gt 0
    # 7. clipboard restore
    $clipOk = $true
    if ($pasted) {
      [void](Wait-LogMatch $m 'Paste: restored previous clipboard' 6)
      $cb = Get-Clipboard -Raw
      if ($null -eq $cb -or $cb.Trim() -ne $sentinel) { $clipOk = $false }
    }
    # 8. Notepad text
    $text = Read-NotepadText
    $text = $text.TrimEnd("`r", "`n")

    # 9. judge
    $fail = $null
    if ($profileState.RequiresLog -and -not $profileState.LogSeen) {
      $joined = $caseLines -join "`n"
      if ($joined -like ('*' + $profileState.RequiresLog + '*')) { $profileState.LogSeen = $true }
      elseif (@($caseLines | Where-Object { $_ -match ': HTTP \d{3}, request' }).Count -gt 0) {
        $res.Result = 'SKIP'; $res.Reason = [string]$profileState.SkipNote
        $profileState.Skip = $true
        $fail = 'skip'
      }
    }
    if ($fail -ne 'skip') {
      if (-not $outcome) { $fail = "Kein Ergebnis innerhalb von $timeout s" }
      elseif ($c.expect -eq 'pasted') {
        if (-not $pasted) {
          $why = ($afterStop | Where-Object { $_ -match 'Notify: | ERROR ' } | Select-Object -First 1)
          $fail = 'Nicht eingefuegt: ' + $why
        }
        elseif (-not $clipOk) { $fail = 'Zwischenablage nicht wiederhergestellt' }
        elseif ($text.Trim().Length -eq 0) { $fail = 'Notepad ist leer' }
        elseif (-not $isPrompt) {
          $expWords = @()
          foreach ($w in @($voice.Expect)) { $expWords += Get-Words ([string]$w) }
          $expWords = @($expWords | Where-Object { $_ } | Select-Object -Unique)
          if ($expWords.Count -gt 0) {
            $have = @{}
            foreach ($w in (Get-Words $text)) { $have[$w] = $true }
            $missing = @($expWords | Where-Object { -not $have.ContainsKey($_) })
            $cov = ($expWords.Count - $missing.Count) / $expWords.Count
            $res.Reason = ('Abdeckung {0}/{1}' -f ($expWords.Count - $missing.Count), $expWords.Count)
            if ($cov -lt $MinCoverage) { $fail = ('Abdeckung zu niedrig ({0}/{1}), es fehlen: {2}' -f ($expWords.Count - $missing.Count), $expWords.Count, ($missing -join ', ')) }
            elseif ($missing.Count -gt 0) { $res.Reason += ', es fehlen: ' + ($missing -join ', ') }
          }
          else { $res.Reason = 'Text vorhanden' }
        }
        else {
          if ($c.changed -and $selection) {
            if ($text.Trim() -ceq $selection.Trim()) { $fail = 'Text unveraendert' }
            elseif ($text.Contains($selection.Trim())) { $fail = 'Urspruenglicher Text noch enthalten' }
          }
          if (-not $fail -and $text -match '[*#]') { $fail = 'Markdown-Zeichen (* oder #) im Ergebnis' }
          if (-not $fail) { $res.Reason = 'Text vorhanden' }
        }
      }
      else {
        # expect nothing
        $notify = @($afterStop | Where-Object { $_ -match 'Notify: Nichts verstanden' }).Count -gt 0
        $noSpeech = @($afterStop | Where-Object { $_ -match 'No speech|SPEECH-GATE: noSpeech' }).Count -gt 0
        $expectedText = ''
        if ($selection) { $expectedText = $selection.Trim() }
        if ($pasted) { $fail = 'Es wurde etwas eingefuegt' }
        elseif (-not ($notify -or $noSpeech)) { $fail = 'Weder "Nichts verstanden" noch "No speech" im Log' }
        elseif ($text.Trim() -ne $expectedText) { $fail = 'Notepad-Text hat sich geaendert' }
        elseif ($c.noModelCall -and (@($caseLines | Where-Object { $_ -match ': HTTP \d{3}, request' }).Count -gt 0)) { $fail = 'Modellaufruf trotz Stille' }
        else { $res.Reason = 'Nichts eingefuegt' }
      }
      if ($fail) { $res.Result = 'FAIL'; $res.Reason = $fail } else { $res.Result = 'PASS' }
    }
  }
  catch {
    $res.Result = 'FAIL'; $res.Reason = $_.Exception.Message
    if ($recording) {
      try { Send-Keys $hotkey; Start-Sleep -Seconds 2 } catch { }
    }
    try { if ($n -gt 0 -or $caseLines.Count -eq 0) { $caseLines = (Read-LogLines $n).Lines } } catch { }
  }
  if ($res.Result -eq 'FAIL') {
    try {
      $shot = Join-Path $shotDir ($c.id + '.png')
      [WswE2e.Native]::Screenshot($shot)
      $res.Shot = $shot
    } catch { }
  }
  $res.Text = $text
  $res.Evidence = @($caseLines | Where-Object { $_ -match $evidencePattern } | Select-Object -First 25)
  $res.Seconds = $sw.Elapsed.TotalSeconds
  return [pscustomobject]$res
}

# ---------------------------------------------------------------- report

function Write-Report {
  if (-not $script:ReportFile) { return }
  $ver = ''
  try { $ver = (Get-Item -LiteralPath $Exe).VersionInfo.FileVersion } catch { }
  $voiceInfo = $VoiceDir
  if (-not (Test-Path -LiteralPath $manifestPath)) { $voiceInfo = 'Ersatz-Audio aus test-audio' }
  $pass = @($script:Results | Where-Object { $_.Result -eq 'PASS' }).Count
  $fail = @($script:Results | Where-Object { $_.Result -eq 'FAIL' }).Count
  $skip = @($script:Results | Where-Object { $_.Result -eq 'SKIP' }).Count
  $o = New-Object Collections.Generic.List[string]
  $o.Add('# Gerätetest ' + (Get-Date -Format 'yyyy-MM-dd HH:mm'))
  $o.Add('')
  $o.Add("- Exe: ``$Exe`` (Version $ver)")
  $o.Add("- Stimmen: $voiceInfo")
  $o.Add("- Ergebnis: $pass PASS, $fail FAIL, $skip SKIP")
  $o.Add('')
  $o.Add('| Fall | Profil | Ergebnis | Kurz |')
  $o.Add('|---|---|---|---|')
  foreach ($r in $script:Results) { $o.Add(('| {0} | {1} | {2} | {3} |' -f $r.Id, $r.Profile, $r.Result, (([string]$r.Reason) -replace '\|', '/' -replace "[\r\n]+", ' '))) }
  foreach ($r in $script:Results) {
    $o.Add('')
    $o.Add("## $($r.Id)")
    $o.Add('')
    $o.Add("- Ergebnis: $($r.Result)")
    $o.Add("- Grund: $($r.Reason)")
    if ($r.Shot) { $o.Add("- Screenshot: $($r.Shot)") }
    if ($r.Text) {
      $t = [string]$r.Text
      if ($t.Length -gt 1500) { $t = $t.Substring(0, 1500) + ' ...' }
      $o.Add(''); $o.Add('Text im Notepad:'); $o.Add('```'); $o.Add($t); $o.Add('```')
    }
    if (@($r.Evidence).Count -gt 0) {
      $o.Add(''); $o.Add('Log:'); $o.Add('```')
      foreach ($l in $r.Evidence) { $o.Add($l) }
      $o.Add('```')
    }
  }
  foreach ($k in $script:StartErrors.Keys) {
    $o.Add(''); $o.Add("## Fehler beim Start ($k)"); $o.Add(''); $o.Add('```')
    foreach ($l in $script:StartErrors[$k]) { $o.Add($l) }
    $o.Add('```')
  }
  [IO.File]::WriteAllText($script:ReportFile, ($o -join "`r`n"), $Utf8NoBom)
  Write-Host "Bericht: $($script:ReportFile)"
}

# ---------------------------------------------------------------- main

$setupFailed = $false
try {
  # 1. task exists
  & schtasks /Query /TN $TaskName 2>$null | Out-Null
  if ($LASTEXITCODE -ne 0) {
    Write-Host "Die Aufgabe '$TaskName' fehlt. Einmal von Hand ausfuehren: powershell -ExecutionPolicy Bypass -File tools\e2e\register-test-task.ps1"
    exit 2
  }
  if (-not (Test-Path -LiteralPath $Exe)) { throw "Exe nicht gefunden: $Exe" }

  # 2. folders, scripts, exe copy
  New-Item -ItemType Directory -Force (Join-Path $Root 'bin') | Out-Null
  New-Item -ItemType Directory -Force (Join-Path $Root 'app') | Out-Null
  New-Item -ItemType Directory -Force (Join-Path $Root 'mic') | Out-Null
  Copy-Item -LiteralPath (Join-Path $scriptDir 'start-under-test.ps1') -Destination (Join-Path $Root 'bin\start-under-test.ps1') -Force
  $exeFull = [IO.Path]::GetFullPath($Exe)
  if ($exeFull -ine [IO.Path]::GetFullPath($testExe)) {
    $locking = Get-Process -Name WhisperShortcut -ErrorAction SilentlyContinue | Where-Object {
      try { $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq [IO.Path]::GetFullPath($testExe)) } catch { $false }
    }
    if ($locking) { Write-Host 'Testkopie laeuft noch, wird zuerst beendet.'; [void](Invoke-TestTask 'stop' $null) }
    Copy-Item -LiteralPath $Exe -Destination $testExe -Force
  }
  [IO.File]::WriteAllText((Join-Path $Root 'app\dev-instance.txt'), 'test', $Utf8NoBom)
  $ts = Get-Date -Format 'yyyyMMdd-HHmmss'
  $shotDir = Join-Path $Root "reports\$ts"
  New-Item -ItemType Directory -Force $shotDir | Out-Null
  $script:ReportFile = Join-Path $Root "reports\$ts.md"

  # 3. clipboard
  $script:ClipText = Get-Clipboard -Raw
  $script:ClipSaved = $true

  # 4. hotkeys
  $hotkeys = @{ Dictate = 'Alt+1'; Prompt = 'Alt+2' }
  $enabled = @{ Dictate = $true; Prompt = $true }
  if (Test-Path -LiteralPath $DevSettings) {
    try {
      $st = Get-Content -LiteralPath $DevSettings -Raw -Encoding UTF8 | ConvertFrom-Json
      if ($st.dictateHotkey) { $hotkeys.Dictate = [string]$st.dictateHotkey }
      if ($st.promptHotkey) { $hotkeys.Prompt = [string]$st.promptHotkey }
      if ($null -ne $st.dictateHotkeyEnabled) { $enabled.Dictate = [bool]$st.dictateHotkeyEnabled }
      if ($null -ne $st.promptHotkeyEnabled) { $enabled.Prompt = [bool]$st.promptHotkeyEnabled }
    } catch { Write-Host 'Dev-Einstellungen nicht lesbar, Standard-Tastenkuerzel werden benutzt.' }
  }
  foreach ($s in $selected) {
    if (-not $s.Voice) { continue }
    $need = $(if ($s.Case.mode -eq 'prompt') { 'Prompt' } else { 'Dictate' })
    if (-not $enabled[$need]) { throw "Tastenkuerzel $need ist in den Dev-Einstellungen deaktiviert" }
  }

  # Notepad: Windows 11 runs all windows in one process, so identify our window by hwnd (class "Notepad"), not by pid.
  $before = @{}
  foreach ($h in [WswE2e.Native]::TopWindowsOfClass('Notepad')) { $before[[string]$h] = $true }
  [void](Start-Process -FilePath 'notepad.exe' -PassThru)
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($script:NotepadHwnd -eq [IntPtr]::Zero -and $sw.Elapsed.TotalSeconds -lt 15) {
    Start-Sleep -Milliseconds 300
    foreach ($h in [WswE2e.Native]::TopWindowsOfClass('Notepad')) {
      if (-not $before.ContainsKey([string]$h)) { $script:NotepadHwnd = $h; break }
    }
  }
  if ($script:NotepadHwnd -eq [IntPtr]::Zero) { throw 'Notepad-Fenster nicht gefunden' }

  # per profile
  $profileNames = @($selected | ForEach-Object { [string]$_.Case.profile } | Select-Object -Unique)
  foreach ($pn in $profileNames) {
    $group = @($selected | Where-Object { [string]$_.Case.profile -eq $pn })
    $profile = $group[0].Profile
    $runnable = @($group | Where-Object { $_.Voice })
    $pstate = @{ RequiresLog = $profile.requiresLog; SkipNote = $profile.skipNote; LogSeen = $false; Skip = $false }
    foreach ($g in $group) {
      if (-not $g.Voice) {
        $script:Results += [pscustomobject]@{ Id = $g.Case.id; Profile = $pn; Result = 'SKIP'; Reason = "Aufnahme $($g.Case.voice) fehlt"; Text = ''; Evidence = @(); Shot = $null; Seconds = 0; Mode = $g.Case.mode }
        Write-Host "SKIP $($g.Case.id) Aufnahme $($g.Case.voice) fehlt"
      }
    }
    if ($runnable.Count -eq 0) { continue }

    Write-Host "Profil $pn ($($profile.label)): Testkopie wird gestartet ..."
    $profileOk = $true
    $setupMsg = ''
    try {
      $n0 = Get-LogCount
      $settingsObj = $profile.settings
      [void](Invoke-TestTask 'start' $settingsObj)
      $script:TestStarted = $true
      $sw = [Diagnostics.Stopwatch]::StartNew()
      $sawStart = $false; $sawWatch = $false; $sawReady = $false; $startErrs = @()
      while ($sw.Elapsed.TotalSeconds -lt 120 -and -not $sawReady) {
        $lines = (Read-LogLines $n0).Lines
        $i0 = -1
        for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match ' INFO Start ') { $i0 = $i } }
        if ($i0 -ge 0) {
          $sawStart = $true
          $startErrs = @()
          for ($i = $i0; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match 'TEST-MIC: watching') { $sawWatch = $true }
            if ($sawWatch -and $lines[$i] -match 'SPEECH-GATE: Silero VAD ready|Chat window built in advance') { $sawReady = $true }
            if ($lines[$i] -match ' ERROR ') { $startErrs += [string]$lines[$i] }
          }
        }
        if (-not $sawReady) { Start-Sleep -Milliseconds 500 }
      }
      foreach ($se in $startErrs) {
        $seT = $se; if ($seT.Length -gt 300) { $seT = $seT.Substring(0, 300) }
        Write-Host "WARN Start-Fehler: $seT"
      }
      if ($startErrs.Count -gt 0) { $script:StartErrors[$pn] = @($startErrs | ForEach-Object { if ($_.Length -gt 300) { $_.Substring(0, 300) } else { $_ } }) }
      if (-not $sawStart) { $profileOk = $false; $setupMsg = 'Testkopie hat nicht gestartet (keine "Start"-Zeile im Dev-Log)' }
      elseif (-not $sawWatch) { $profileOk = $false; $setupMsg = 'Dieser Build hat kein Testmikrofon (TEST-MIC: watching fehlt)' }
      elseif (-not $sawReady) { $profileOk = $false; $setupMsg = 'Testkopie wurde nicht bereit (120 s)' }
    }
    catch { $profileOk = $false; $setupMsg = $_.Exception.Message }

    if (-not $profileOk) {
      $setupFailed = $true
      Write-Host "FAIL-Setup $pn : $setupMsg"
      foreach ($g in $runnable) {
        $script:Results += [pscustomobject]@{ Id = $g.Case.id; Profile = $pn; Result = 'FAIL'; Reason = "Setup: $setupMsg"; Text = ''; Evidence = @(); Shot = $null; Seconds = 0; Mode = $g.Case.mode }
      }
      continue
    }
    Start-Sleep -Seconds 2

    foreach ($g in $runnable) {
      if ($pstate.Skip) {
        $script:Results += [pscustomobject]@{ Id = $g.Case.id; Profile = $pn; Result = 'SKIP'; Reason = [string]$pstate.SkipNote; Text = ''; Evidence = @(); Shot = $null; Seconds = 0; Mode = $g.Case.mode }
        Write-Host "SKIP $($g.Case.id) $($pstate.SkipNote)"
        continue
      }
      $r = Invoke-Case $g $hotkeys $shotDir $pstate
      $script:Results += $r
      Write-Host ('{0} {1} ({2} s) {3}' -f $r.Result, $r.Id, (Format-Sec $r.Seconds), $r.Reason)
      if ($r.Result -eq 'SKIP') { Write-Host "Restliche Faelle von $pn werden uebersprungen." }
      Start-Sleep -Milliseconds 800
    }
  }
}
catch {
  Write-Host "Setup-Fehler: $($_.Exception.Message)"
  $setupFailed = $true
}
finally {
  if (-not $KeepRunning -and $script:TestStarted) {
    try { [void](Invoke-TestTask 'stop' $null); Write-Host 'Testkopie beendet, Einstellungen wiederhergestellt.' }
    catch { Write-Host "Stopp fehlgeschlagen: $($_.Exception.Message)" }
  }
  if ($script:ClipSaved -and $null -ne $script:ClipText) { try { Set-Clipboard -Value $script:ClipText } catch { } }
  # Only our own window: empty it (no save prompt), then WM_CLOSE. Never Stop-Process (other Notepad windows share the process).
  if ($script:NotepadHwnd -ne [IntPtr]::Zero) {
    try {
      if ([WswE2e.Native]::Focus($script:NotepadHwnd)) { [WswE2e.Native]::KeyCombo('Ctrl+A'); [WswE2e.Native]::KeyCombo('Delete') }
      [WswE2e.Native]::Close($script:NotepadHwnd)
    } catch { }
  }
  try { Write-Report } catch { Write-Host "Bericht nicht schreibbar: $($_.Exception.Message)" }
}

$failCount = @($script:Results | Where-Object { $_.Result -eq 'FAIL' }).Count
if ($setupFailed) { exit 2 }
if ($failCount -gt 0) { exit 1 }
exit 0
