# Packt publish\ zusammen mit Installationsskripten und Doku in release\LuefterPilot-<Version>.zip
# und baut release\LuefterPilot-<Version>-Setup.exe (Inno Setup 6).
# Aufruf über release.cmd (baut vorher mit Tests).
$ErrorActionPreference = 'Stop'
$wurzel = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $wurzel 'publish\LuefterPilot.exe'
if (-not (Test-Path $exe)) { throw "Keine $exe gefunden. Zuerst build.cmd ausführen." }

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
          "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 fehlt (https://jrsoftware.org/isinfo.php).' }

# Offizieller PawnIO-Installer für die Setup.exe, fest auf Version und Prüfsumme. Bei einem Wechsel der
# Version auch installer\pawnio\HINWEIS.txt anpassen.
$pawnVersion = '2.2.0'
$pawnHash = '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'
$pawnOrdner = Join-Path $wurzel "release\pawnio-$pawnVersion"
$pawnSetup = Join-Path $pawnOrdner 'PawnIO_setup.exe'
New-Item -ItemType Directory -Force -Path $pawnOrdner | Out-Null
if (-not (Test-Path $pawnSetup)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -OutFile $pawnSetup `
        -Uri "https://github.com/namazso/PawnIO.Setup/releases/download/$pawnVersion/PawnIO_setup.exe"
}
if ((Get-FileHash $pawnSetup -Algorithm SHA256).Hash -ne $pawnHash) { throw "Prüfsumme von $pawnSetup stimmt nicht." }
$signatur = Get-AuthenticodeSignature $pawnSetup
if ($signatur.Status -ne 'Valid') { throw "Signatur von $pawnSetup ist nicht gültig: $($signatur.Status)" }

$version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''
$name = "LuefterPilot-$version"
$ausgabe = Join-Path $wurzel 'release'
$stufe = Join-Path $ausgabe $name
$zip = Join-Path $ausgabe "$name.zip"

if (Test-Path $stufe) { Remove-Item $stufe -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stufe 'publish') | Out-Null

Get-ChildItem (Join-Path $wurzel 'publish') -File | Where-Object { $_.Extension -in '.exe', '.dll' } |
    Copy-Item -Destination (Join-Path $stufe 'publish')
foreach ($datei in 'install.cmd', 'install.ps1', 'uninstall.cmd', 'uninstall.ps1', 'README.md', 'CHANGELOG.md',
                   'LICENSE', 'NOTICE', 'config-maximus-z790-mora.json') {
    Copy-Item (Join-Path $wurzel $datei) -Destination $stufe
}
Copy-Item (Join-Path $wurzel 'scripts') -Destination $stufe -Recurse
Copy-Item (Join-Path $wurzel 'docs') -Destination $stufe -Recurse
Remove-Item (Join-Path $stufe 'scripts\release.ps1') -Force

Compress-Archive -Path (Join-Path $stufe '*') -DestinationPath $zip
Remove-Item $stufe -Recurse -Force

& $iscc /Qp "/DAppVersion=$version" "/DPawnIoSetup=$pawnSetup" (Join-Path $wurzel 'installer\LuefterPilot.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup meldet Fehler $LASTEXITCODE" }

# Die GPL verlangt den Quellcode des mitgelieferten Treibers: gehört als Datei ins selbe Release.
$pawnQuelle = Join-Path $pawnOrdner 'Quellcode'
$pawnZip = Join-Path $ausgabe "PawnIO-$pawnVersion-Quellcode.zip"
if (-not (Test-Path $pawnZip)) {
    if (-not (Test-Path $pawnQuelle)) {
        & git clone --quiet --depth 1 --branch $pawnVersion --recurse-submodules --shallow-submodules `
            -c advice.detachedHead=false https://github.com/namazso/PawnIO.git $pawnQuelle
        if ($LASTEXITCODE -ne 0) { throw "Quellcode von PawnIO nicht ladbar ($LASTEXITCODE)" }
    }
    Compress-Archive -Path (Join-Path $pawnQuelle '*') -DestinationPath $pawnZip
}

foreach ($datei in (Join-Path $ausgabe "$name-Setup.exe"), $zip, $pawnZip) {
    Write-Host ""
    Write-Host "Release: $datei" -ForegroundColor Green
    Write-Host "SHA256:  $((Get-FileHash $datei -Algorithm SHA256).Hash)"
}
