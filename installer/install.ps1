# Installiert MelonLoader (offizieller Download) und den Blue-Prince-Multiplayer-Mod.
param([string]$GameDir, [switch]$NoStart)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # sonst lädt Windows PowerShell extrem langsam

$AppId = '1569580'
$MelonVersion = [version]'0.7.3'
$MelonUrl = 'https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip'
$MelonHash = '5B2B2F3D1CD42B59EC886C5BDC2663EDAE87A0097A4F4A8F58C0965A99DDA416'

function Find-Game {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { return $null }

    $libraries = @($steam)
    $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        $libraries += Get-Content -LiteralPath $vdf -Encoding UTF8 |
            Where-Object { $_ -match '"path"\s+"([^"]+)"' } |
            ForEach-Object { $Matches[1] -replace '\\\\', '\' }
    }

    foreach ($library in $libraries) {
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (-not (Test-Path -LiteralPath $manifest)) { continue }
        if ((Get-Content -LiteralPath $manifest -Raw -Encoding UTF8) -match '"installdir"\s+"([^"]+)"') {
            $dir = Join-Path $library "steamapps\common\$($Matches[1])"
            if (Test-Path -LiteralPath (Join-Path $dir 'BLUE PRINCE.exe')) { return $dir }
        }
    }
    return $null
}

function Install-MelonLoader([string]$Game) {
    $dll = Join-Path $Game 'MelonLoader\net6\MelonLoader.dll'
    $folder = Join-Path $Game 'MelonLoader'
    $proxy = Join-Path $Game 'version.dll'

    if ((Test-Path -LiteralPath $dll) -and (Test-Path -LiteralPath $proxy)) {
        $installed = [version](Get-Item -LiteralPath $dll).VersionInfo.FileVersion
        if ($installed -ge $MelonVersion) {
            Write-Host "[OK] MelonLoader $installed ist schon installiert." -ForegroundColor Green
            return
        }
        Write-Host "MelonLoader $installed ist installiert, gebraucht wird $MelonVersion."
        if ((Read-Host 'Jetzt aktualisieren? Die alte Version wird aufgehoben. (j/n)') -notmatch '^\s*j') { throw 'Abgebrochen. Es wurde nichts verändert.' }
    }
    elseif ((Test-Path -LiteralPath $proxy) -and -not (Test-Path -LiteralPath $folder)) {
        throw 'Im Spielordner liegt eine version.dll von einem anderen Programm. Bitte melde dich beim Host, bevor du weitermachst.'
    }

    Write-Host 'Lade MelonLoader von GitHub herunter (20 MB) ...'
    $temp = Join-Path ([IO.Path]::GetTempPath()) ('bpmp-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        $zip = Join-Path $temp 'MelonLoader.zip'
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        try { Invoke-WebRequest $MelonUrl -OutFile $zip -UseBasicParsing }
        catch { throw "Der Download hat nicht geklappt. Prüfe deine Internetverbindung. ($($_.Exception.Message))" }

        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $MelonHash) {
            throw 'Die heruntergeladene Datei ist beschädigt oder verändert. Es wurde nichts installiert.'
        }

        $unpacked = Join-Path $temp 'entpackt'
        Expand-Archive -LiteralPath $zip -DestinationPath $unpacked

        if (Test-Path -LiteralPath $folder) {
            Rename-Item -LiteralPath $folder -NewName ('MelonLoader.alt-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
        }
        Copy-Item -Path (Join-Path $unpacked '*') -Destination $Game -Recurse -Force
    }
    finally {
        Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "[OK] MelonLoader $MelonVersion installiert." -ForegroundColor Green
}

try {
    Write-Host 'Blue Prince Multiplayer - Installation' -ForegroundColor Cyan
    Write-Host ''

    $mod = Join-Path $PSScriptRoot 'BluePrinceMultiplayer.dll'
    $filter = Join-Path $PSScriptRoot 'webrtc-apm.dll' # Echo- und Rauschfilter für den Voice-Chat
    if (-not (Test-Path -LiteralPath $mod) -or -not (Test-Path -LiteralPath $filter)) { throw 'Es fehlen Dateien. Bitte die ZIP-Datei zuerst ganz entpacken (Rechtsklick, "Alle extrahieren").' }

    if (-not $GameDir) { $GameDir = Find-Game }
    if (-not $GameDir) { throw 'Blue Prince wurde nicht gefunden. Installiere es zuerst über Steam und starte es einmal.' }
    if (-not (Test-Path -LiteralPath (Join-Path $GameDir 'BLUE PRINCE.exe'))) { throw "In diesem Ordner liegt kein Blue Prince: $GameDir" }
    Write-Host "[OK] Spiel gefunden: $GameDir" -ForegroundColor Green

    if (Get-Process -Name 'BLUE PRINCE' -ErrorAction SilentlyContinue) { throw 'Blue Prince läuft noch. Bitte beende das Spiel und starte die Installation noch einmal.' }

    Install-MelonLoader $GameDir

    $mods = Join-Path $GameDir 'Mods'
    if (-not (Test-Path -LiteralPath $mods)) { New-Item -ItemType Directory -Path $mods | Out-Null }
    Copy-Item -LiteralPath $mod -Destination $mods -Force
    Unblock-File -LiteralPath (Join-Path $mods 'BluePrinceMultiplayer.dll')
    $libs = Join-Path $GameDir 'UserLibs'
    if (-not (Test-Path -LiteralPath $libs)) { New-Item -ItemType Directory -Path $libs | Out-Null }
    Copy-Item -LiteralPath $filter -Destination $libs -Force
    Unblock-File -LiteralPath (Join-Path $libs 'webrtc-apm.dll')
    Write-Host '[OK] Multiplayer-Mod installiert.' -ForegroundColor Green

    $others = @(Get-ChildItem -LiteralPath $mods -Filter '*.dll' | Where-Object { $_.Name -ne 'BluePrinceMultiplayer.dll' })
    if ($others) { Write-Host "Hinweis: Es sind noch andere Mods installiert ($($others.Name -join ', ')). Nimm sie für den Test am besten heraus." -ForegroundColor Yellow }

    Write-Host ''
    Write-Host 'Fertig!' -ForegroundColor Green
    Write-Host 'Der erste Start dauert einige Minuten und zeigt ein schwarzes Textfenster. Das ist normal, bitte nicht schließen.'
    if (-not $NoStart -and (Read-Host 'Spiel jetzt starten? (j/n)') -match '^\s*j') { Start-Process "steam://rungameid/$AppId" }
    exit 0
}
catch [UnauthorizedAccessException] {
    Write-Host ''
    Write-Host '[FEHLER] Keine Schreibrechte im Spielordner. Rechtsklick auf Installieren.bat und "Als Administrator ausführen".' -ForegroundColor Red
    exit 1
}
catch {
    Write-Host ''
    Write-Host "[FEHLER] $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
