<#
 Nimmt einmalig einen festen Satz Stimm-Clips auf, damit automatische Geraetetests sie spaeter anstelle eines
 echten Mikrofons in die App einspeisen koennen. Format: 16 kHz, mono, 16 Bit, direkt vom Windows-Standard-
 Mikrofon (winmm MCI, keine Zusatzsoftware). Nichts wird hochgeladen.

 Die Aufnahmen bleiben LOKAL ausserhalb des Repos (das Repo ist oeffentlich):
   Standard: %USERPROFILE%\wsw-testvoice\   (mit -OutDir aenderbar)
   Pro Clip <id>.wav, dazu manifest.json (id, kind, text, expect, durationSec, peakDbfs, recordedAt).

 Usage (Windows PowerShell):
   powershell -ExecutionPolicy Bypass -File tools\e2e\record-voice-set.ps1
   powershell -ExecutionPolicy Bypass -File tools\e2e\record-voice-set.ps1 -Only d03,n02
   powershell -ExecutionPolicy Bypass -File tools\e2e\record-voice-set.ps1 -List
#>
param(
    [string]$OutDir,
    [string[]]$Only,
    [switch]$List
)
$ErrorActionPreference = 'Stop'

if (-not $OutDir) { $OutDir = Join-Path $env:USERPROFILE 'wsw-testvoice' }

function New-Clip($id, $kind, $instruction, $text, $expect, $seconds = 0, $quiet = $false, $paragraphs = $null) {
    [pscustomobject]@{
        id = $id; kind = $kind; instruction = $instruction; text = $text
        expect = @($expect); seconds = $seconds; quiet = $quiet; paragraphs = $paragraphs
    }
}

$longParagraphs = @(
    'Der Tag in unserer kleinen Praxis beginnt kurz vor sieben Uhr. Zuerst wird die Anmeldung besetzt, die Geräte werden eingeschaltet und der Terminkalender für den Vormittag wird durchgesehen. Wer krank gemeldet ist, wird verschoben, und freie Lücken füllen wir mit Patienten, die dringend einen Platz brauchen.',
    'Die Terminplanung ist die eigentliche Kunst des Alltags. Eine Kontrolluntersuchung dauert zehn Minuten, ein Erstgespräch eine halbe Stunde, und jede Verzögerung wirkt sich auf den ganzen Tag aus. Deshalb planen wir bewusst Pufferzeiten ein, besonders vor der Mittagspause und am Freitagnachmittag.',
    'Zwischen den Sprechstunden werden die Befunde diktiert. Die Ärztin spricht ihre Beobachtungen, die Diagnose und die geplante Behandlung in das Mikrofon, und der Text erscheint anschließend in der Patientenakte. Wichtig ist, dass Fachbegriffe, Zahlen und Namen richtig erkannt werden, denn ein Zahlendreher kann später zu Rückfragen führen.',
    'Danach folgen die Rückrufe. Manche Patienten wollen nur einen Termin bestätigen, andere warten auf ein Laborergebnis oder brauchen ein neues Rezept. Wir notieren jeden Anruf mit Uhrzeit und Anliegen, damit niemand vergessen wird und jede Kollegin sofort sieht, wer sich schon gemeldet hat.',
    'Mittags treffen wir uns kurz im Teamzimmer. Wir besprechen, welche Fälle am Nachmittag besondere Aufmerksamkeit brauchen, wer Urlaub hat und ob die Vorräte an Verbrauchsmaterial noch reichen. Diese zehn Minuten sparen später viele Nachfragen, und sie sorgen dafür, dass alle im Team auf demselben Stand sind.',
    'Auch die Technik gehört zum Alltag. Der Drucker muss Papier haben, die Software soll nach einem Update weiterhin laufen, und die Datensicherung wird jeden Abend geprüft. Wenn etwas nicht funktioniert, melden wir es sofort, damit der Betrieb nicht ins Stocken gerät und kein Patient unnötig warten muss.',
    'Am Nachmittag bleibt Zeit für die Verwaltung. Überweisungen werden geschrieben, Bescheinigungen ausgestellt und Briefe an andere Praxen vorbereitet. Die Ablage wird ordentlich gehalten, weil im Notfall jede Unterlage schnell gefunden werden muss, auch wenn gerade viel los ist.',
    'Zum Monatsende steht die Abrechnung an. Alle Leistungen werden gesammelt, auf Vollständigkeit geprüft und an die zuständigen Stellen übermittelt. Fehlt eine Ziffer oder stimmt ein Datum nicht, müssen wir nacharbeiten, und das kostet Zeit, die an anderer Stelle fehlt. Ein ruhiger Ablauf und klare Zuständigkeiten helfen hier enorm.',
    'Wenn am Abend die letzte Patientin gegangen ist, räumen wir gemeinsam auf, schreiben eine kurze Übergabe für den nächsten Morgen und schließen die Praxis ab. Trotz aller Hektik ist es ein gutes Gefühl, wenn alles erledigt ist und der Kalender für den nächsten Tag schon wieder ordentlich aussieht.'
)

$clips = @(
    (New-Clip 'd01' 'dictate' 'Normal sprechen.' 'Das ist ein kurzer Testsatz für die Spracherkennung.' @('testsatz', 'spracherkennung'))
    (New-Clip 'd02' 'dictate' 'Normal sprechen.' 'Der Termin ist am dritten Januar um vierzehn Uhr dreißig, bitte bestätigen Sie ihn bis Freitag.' @('termin', 'januar', 'freitag'))
    (New-Clip 'd03' 'dictate' 'Normal sprechen.' 'Die Patientin klagt über Schmerzen im linken Kniegelenk, eine Gonarthrose ist bekannt.' @('patientin', 'kniegelenk', 'gonarthrose'))
    (New-Clip 'd04' 'dictate' 'Normal sprechen.' 'Magnus Gödde testet WhisperShortcut mit Claude Code und Gemini.' @('magnus', 'whispershortcut', 'claude', 'gemini'))
    (New-Clip 'd05' 'dictate' 'Normal sprechen, auf Englisch.' 'This is a short English test sentence for the dictation.' @('english', 'sentence', 'dictation'))
    (New-Clip 'd06' 'dictate' 'Bewusst LEISE sprechen (wie im Großraumbüro).' 'Das ist ein leiser Testsatz für die Spracherkennung.' @('leiser', 'testsatz') 0 $true)
    (New-Clip 'd07' 'dictate' 'Mit Hintergrundgeräusch sprechen (Radio, Musik oder Video leise laufen lassen).' 'Heute Nachmittag schicke ich Ihnen den Bericht per E-Mail.' @('nachmittag', 'bericht'))
    (New-Clip 'd08' 'dictate' 'Mit Pause sprechen: ersten Satz sagen, dann ca. 4 Sekunden schweigen, dann den zweiten Satz.' 'Erster Teil des Satzes. [ca. 4 Sekunden schweigen] Und hier kommt der zweite Teil.' @('erster', 'zweiter'))
    (New-Clip 'l01' 'long' 'Ruhig vorlesen, ca. 3 Minuten. Nach jedem Absatz Enter, die Aufnahme läuft weiter.' ($longParagraphs -join ' ') @('terminplanung', 'befunde', 'rückrufe', 'abrechnung', 'pufferzeiten', 'übergabe') 0 $false $longParagraphs)
    (New-Clip 'i01' 'instruction' 'Als Anweisung sprechen (normal).' 'Übersetze das ins Englische.' @())
    (New-Clip 'i02' 'instruction' 'Als Anweisung sprechen (normal).' 'Mach das freundlicher.' @())
    (New-Clip 'i03' 'instruction' 'Als Anweisung sprechen (normal).' 'Fasse das in einem Satz zusammen.' @())
    (New-Clip 'i04' 'instruction' 'Als Anweisung sprechen (normal).' 'Korrigiere die Rechtschreibung.' @())
    (New-Clip 'i05' 'instruction' 'Als Anweisung sprechen, ohne Markierung, neuer Text.' 'Schreib eine kurze Antwort, dass ich morgen Zeit habe.' @())
    (New-Clip 'n01' 'noise' 'Nicht sprechen. Normale Raumgeräusche.' 'Nicht sprechen. Normale Raumgeräusche.' @() 6 $true)
    (New-Clip 'n02' 'noise' 'Nicht sprechen, aber räuspern, auf der Tastatur tippen oder mit Papier rascheln.' 'Nicht sprechen, aber räuspern, auf der Tastatur tippen oder mit Papier rascheln.' @() 6 $true)
    (New-Clip 'n03' 'noise' 'Nicht sprechen, Radio/Musik leise laufen lassen.' 'Nicht sprechen, Radio/Musik leise laufen lassen.' @() 6 $true)
)

if ($List) {
    Write-Host ''
    Write-Host ("Clip-Liste ({0} Clips), Ausgabe nach: {1}" -f $clips.Count, $OutDir) -ForegroundColor Cyan
    Write-Host ''
    foreach ($c in $clips) {
        $dauer = if ($c.seconds -gt 0) { "$($c.seconds) s fest" } elseif ($c.kind -eq 'long') { 'ca. 3 min' } else { 'frei' }
        Write-Host ("{0}  {1,-11} {2,-10}" -f $c.id, $c.kind, $dauer) -NoNewline -ForegroundColor Yellow
        $shown = if ($c.paragraphs) { "(langer Text, {0} Absätze, ca. {1} Wörter)" -f $c.paragraphs.Count, ($c.text -split '\s+').Count } else { $c.text }
        Write-Host $shown
        Write-Host ("     Hinweis: {0}" -f $c.instruction) -ForegroundColor DarkGray
        if ($c.expect.Count -gt 0) { Write-Host ("     erwartet: {0}" -f ($c.expect -join ', ')) -ForegroundColor DarkGray }
    }
    return
}

if ($Only) {
    $Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
    $unknown = @($Only | Where-Object { $_ -notin $clips.id })
    if ($unknown.Count -gt 0) { throw "Unbekannte Clip-IDs: $($unknown -join ', '). Mit -List anzeigen." }
    $clips = @($clips | Where-Object { $_.id -in $Only })
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$manifestPath = Join-Path $OutDir 'manifest.json'

Add-Type -Namespace Wsw -Name Mci -MemberDefinition @'
[DllImport("winmm.dll", CharSet = CharSet.Unicode)]
public static extern int mciSendString(string command, System.Text.StringBuilder ret, int retLen, IntPtr callback);
[DllImport("winmm.dll", CharSet = CharSet.Unicode)]
public static extern bool mciGetErrorString(int error, System.Text.StringBuilder text, int len);
'@

Add-Type -Namespace Wsw -Name Wav -MemberDefinition @'
// Returns the peak absolute sample (0..32768) of a 16-bit PCM WAV, or -1 when the file has no data chunk.
public static int Peak(string path) {
    byte[] b = System.IO.File.ReadAllBytes(path);
    int pos = 12;
    while (pos + 8 <= b.Length) {
        int size = System.BitConverter.ToInt32(b, pos + 4);
        bool isData = b[pos] == 0x64 && b[pos + 1] == 0x61 && b[pos + 2] == 0x74 && b[pos + 3] == 0x61;
        if (isData) {
            int start = pos + 8;
            int end = (size < 0 || start + size > b.Length) ? b.Length : start + size;
            int peak = 0;
            for (int i = start; i + 1 < end; i += 2) {
                int s = System.Math.Abs((int)System.BitConverter.ToInt16(b, i));
                if (s > peak) peak = s;
            }
            return peak;
        }
        pos += 8 + size + (size & 1);
    }
    return -1;
}
'@

function Mci([string]$cmd) {
    $ret = New-Object System.Text.StringBuilder 256
    $err = [Wsw.Mci]::mciSendString($cmd, $ret, 256, [IntPtr]::Zero)
    if ($err -ne 0) {
        $msg = New-Object System.Text.StringBuilder 256
        [Wsw.Mci]::mciGetErrorString($err, $msg, 256) | Out-Null
        throw "MCI '$cmd': $msg"
    }
    return $ret.ToString()
}

# Records one clip. $Body runs while recording (waits for Enter, or counts down).
function Invoke-Recording([string]$wav, [scriptblock]$Body) {
    try { Mci 'close wswrec' | Out-Null } catch { } # a run aborted with Ctrl+C may have left it open
    Mci 'open new type waveaudio alias wswrec' | Out-Null
    try {
        Mci 'set wswrec time format ms bitspersample 16 channels 1 samplespersec 16000 bytespersec 32000 alignment 2' | Out-Null
        Mci 'record wswrec' | Out-Null
        $clock = [Diagnostics.Stopwatch]::StartNew()
        & $Body
        Mci 'stop wswrec' | Out-Null
        $seconds = $clock.Elapsed.TotalSeconds
        if (Test-Path -LiteralPath $wav) { Remove-Item -LiteralPath $wav -Force }
        Mci ('save wswrec "' + $wav + '"') | Out-Null
        return $seconds
    } finally {
        try { Mci 'close wswrec' | Out-Null } catch { }
    }
}

function Get-PeakDbfs([string]$wav) {
    $p = [Wsw.Wav]::Peak($wav)
    if ($p -le 0) { return -99.0 }
    return [math]::Round(20 * [math]::Log10($p / 32768.0), 1)
}

# existing manifest, merged by id
$entries = @{}
if (Test-Path -LiteralPath $manifestPath) {
    foreach ($e in @(Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json)) { $entries[$e.id] = $e }
}
function Save-Manifest {
    $order = @($script:allClipIds)
    $list = @($order | Where-Object { $entries.ContainsKey($_) } | ForEach-Object { $entries[$_] })
    $list += @($entries.Keys | Where-Object { $_ -notin $order } | Sort-Object | ForEach-Object { $entries[$_] })
    $json = ConvertTo-Json -InputObject @($list) -Depth 5
    Set-Content -LiteralPath $manifestPath -Value $json -Encoding UTF8
}
$script:allClipIds = @($clips.id)

Clear-Host
Write-Host 'Stimmensatz für WhisperShortcut aufnehmen' -ForegroundColor Cyan
Write-Host ''
Write-Host 'Aufgenommen wird vom Standard-Mikrofon von Windows (Einstellungen > System > Sound > Eingabe).'
Write-Host 'Bitte das Mikrofon wählen, mit dem du sonst diktierst.'
Write-Host ("{0} Clips, Ausgabe nach: {1}" -f $clips.Count, $OutDir)
Write-Host 'Die Aufnahmen bleiben lokal und werden nirgends hochgeladen. Abbrechen: Strg+C.'
Write-Host ''
Read-Host 'Bereit? Enter zum Starten' | Out-Null

$done = @()
$n = $clips.Count
for ($i = 0; $i -lt $n; $i++) {
    $c = $clips[$i]
    $wav = Join-Path $OutDir ($c.id + '.wav')
    while ($true) {
        Clear-Host
        Write-Host ("Clip {0}/{1}: {2}" -f ($i + 1), $n, $c.id) -ForegroundColor Cyan
        Write-Host ''
        Write-Host $c.instruction -ForegroundColor Yellow
        Write-Host ''
        if ($c.paragraphs) {
            Write-Host '(Text erscheint absatzweise nach dem Start.)' -ForegroundColor DarkGray
        } else {
            Write-Host ('    ' + $c.text) -ForegroundColor White -BackgroundColor DarkBlue
        }
        Write-Host ''
        Read-Host 'Enter = Aufnahme starten' | Out-Null

        $body = {
            Write-Host ''
            if ($c.paragraphs) {
                Write-Host 'Aufnahme läuft. Absatz vorlesen, dann Enter.' -ForegroundColor Red
                Start-Sleep -Seconds 1
                for ($p = 0; $p -lt $c.paragraphs.Count; $p++) {
                    Write-Host ''
                    Write-Host ("[{0}/{1}]  " -f ($p + 1), $c.paragraphs.Count) -NoNewline -ForegroundColor DarkGray
                    Write-Host $c.paragraphs[$p] -ForegroundColor White
                    Read-Host '        (vorlesen, dann Enter)' | Out-Null
                }
                Start-Sleep -Seconds 1
            } elseif ($c.seconds -gt 0) {
                for ($s = $c.seconds; $s -gt 0; $s--) {
                    Write-Host ("Aufnahme läuft … noch {0} s" -f $s) -ForegroundColor Red
                    Start-Sleep -Seconds 1
                }
            } else {
                Write-Host 'Aufnahme läuft … Enter = Stopp' -ForegroundColor Red
                Read-Host | Out-Null
            }
        }
        $seconds = Invoke-Recording $wav $body
        $peak = Get-PeakDbfs $wav
        $dur = [math]::Round($seconds, 1)

        Write-Host ''
        Write-Host ("Dauer: {0} s   Spitzenpegel: {1} dBFS" -f $dur, $peak) -ForegroundColor Green
        if ($c.kind -ne 'noise' -and -not $c.quiet -and $peak -lt -45) {
            Write-Host 'sehr leise – wiederholen?' -ForegroundColor Yellow
        }
        if ($peak -ge -0.5 -and $c.kind -ne 'noise') {
            Write-Host 'Achtung: Übersteuerung möglich (Pegel nahe 0 dBFS) – wiederholen?' -ForegroundColor Yellow
        }
        $answer = Read-Host 'Enter = weiter, w = wiederholen'
        if ($answer.Trim().ToLowerInvariant() -ne 'w') { break }
    }

    $entries[$c.id] = [pscustomobject][ordered]@{
        id = $c.id
        kind = $c.kind
        text = $c.text
        expect = @($c.expect)
        durationSec = $dur
        peakDbfs = $peak
        recordedAt = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ssK')
    }
    $done += $entries[$c.id]
    Save-Manifest
}

Clear-Host
Write-Host 'Fertig. Zusammenfassung:' -ForegroundColor Green
Write-Host ''
$done | Select-Object id, kind, durationSec, peakDbfs | Format-Table -AutoSize | Out-Host
Write-Host "Ausgabeordner: $OutDir" -ForegroundColor Cyan
Write-Host 'Manifest: manifest.json (nur lokal, nichts wurde hochgeladen).'
