<#
.SYNOPSIS
  Lädt die Referenzdateien aus https://github.com/Lap76/NL-serversirens nach tests/fixtures/.

.DESCRIPTION
  Es werden nur die Dateien geladen, die die Tests brauchen:
    - dlc_serversideaudio/*.awc                    (34 Audio-Container)
    - data/serversideaudio_sounds.dat54.rel        (Sound-Definitionen)
    - data/serversideaudio_sounds.dat54.nametable  (Namenstabelle)
    - fxmanifest.lua, LICENSE                      (zur Referenz)
  Die Dateien landen in tests/fixtures/ (per .gitignore ausgeschlossen) und werden NICHT ins Repo eingecheckt.
  Standardmäßig wird ein fester Commit geladen, damit die Tests reproduzierbar sind.

.PARAMETER Ref
  Git-Ref (Commit-SHA, Branch oder Tag) von NL-serversirens. Default: geprüfter Commit.

.PARAMETER Force
  Vorhandene Dateien erneut herunterladen.
#>
param(
    [string]$Ref = '11b6e76951a88539465949c0071f536b9255b5e9',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repo = 'Lap76/NL-serversirens'
$target = Join-Path $PSScriptRoot 'fixtures\nl-serversirens'
New-Item -ItemType Directory -Force -Path $target | Out-Null

Write-Host "Lese Dateiliste von $repo@$Ref ..."
$tree = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/git/trees/$($Ref)?recursive=1" -Headers @{ 'User-Agent' = 'elspro-soundstudio-fixtures' }

$wanted = $tree.tree | Where-Object {
    $_.type -eq 'blob' -and (
        $_.path -match '^dlc_serversideaudio/[^/]+\.awc$' -or
        $_.path -match '^data/[^/]+\.dat54\.(rel|nametable)$' -or
        $_.path -eq 'fxmanifest.lua' -or
        $_.path -eq 'LICENSE'
    )
}

if (-not $wanted) { throw 'Keine passenden Dateien gefunden.' }

$n = 0
foreach ($f in $wanted) {
    $dest = Join-Path $target ($f.path -replace '/', '\')
    $dir = Split-Path $dest -Parent
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    if ((Test-Path $dest) -and -not $Force -and ((Get-Item $dest).Length -eq $f.size)) { continue }
    $url = "https://raw.githubusercontent.com/$repo/$Ref/$($f.path)"
    Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
    if ((Get-Item $dest).Length -ne $f.size) { throw "Größe stimmt nicht: $($f.path)" }
    $n++
}

$awc = (Get-ChildItem (Join-Path $target 'dlc_serversideaudio') -Filter *.awc).Count
Write-Host "Fertig: $n Datei(en) geladen, $awc AWC-Dateien in $target"
