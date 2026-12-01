#Requires -Version 5.1
<#
.SYNOPSIS
  Собирает portable + install zip + Setup.exe, публикует в Gitea (kalinamall).
  Артефакты:
    manta-X.Y.Z-windows-amd64-portable.zip (+ .sha256 хеш Manta.exe)
    manta-X.Y.Z-windows-amd64-install.zip  (+ .sha256 хеш Manta.exe)
    manta-X.Y.Z-windows-amd64-setup.exe    (+ .sha256 хеш setup.exe)
#>
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$ConfigPath = "$HOME\CursorRules\local\kalinamall-gitea.conf",
    [string]$RepoRoot = ''
)
if (-not $RepoRoot) {
    if ($PSScriptRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
    else { $RepoRoot = (Resolve-Path $PWD).Path }
}

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8
$null = cmd /c 'chcp 65001 >NUL'

function Read-Conf([string]$path) {
    $cfg = @{}
    Get-Content -LiteralPath $path -Encoding UTF8 | ForEach-Object {
        if ($_ -match '^([^#=]+)=(.*)$') { $cfg[$Matches[1].Trim()] = $Matches[2].Trim() }
    }
    return $cfg
}

function Publish-App([string]$csproj, [string]$outDir) {
    if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    dotnet publish $csproj -c Release --self-contained false -o $outDir --no-restore
    if ($LASTEXITCODE -ne 0) {
        dotnet publish $csproj -c Release --self-contained false -o $outDir
    }
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $csproj" }
}

function New-ZipFromDir([string]$sourceDir, [string]$zipPath) {
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($sourceDir, $zipPath)
}

function Write-Sha([string]$filePath, [string]$shaPath, [string]$label) {
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $filePath).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($shaPath, "$sha  $label`n", $utf8)
    return $sha
}

function Upload-Asset([string]$base, [string]$auth, [int]$id, [string]$file) {
    $name = [IO.Path]::GetFileName($file)
    $uploadUrl = "$base/api/v1/repos/PapaTramp/manta/releases/$id/assets?name=$([uri]::EscapeDataString($name))"
    $bytes = [IO.File]::ReadAllBytes($file)
    $boundary = [guid]::NewGuid().ToString('N')
    $nl = "`r`n"
    $header = "--$boundary$nl" +
              "Content-Disposition: form-data; name=`"attachment`"; filename=`"$name`"$nl" +
              "Content-Type: application/octet-stream$nl$nl"
    $footer = "$nl--$boundary--$nl"
    $headerBytes = [Text.Encoding]::UTF8.GetBytes($header)
    $footerBytes = [Text.Encoding]::UTF8.GetBytes($footer)
    $payload = New-Object byte[] ($headerBytes.Length + $bytes.Length + $footerBytes.Length)
    [Array]::Copy($headerBytes, 0, $payload, 0, $headerBytes.Length)
    [Array]::Copy($bytes, 0, $payload, $headerBytes.Length, $bytes.Length)
    [Array]::Copy($footerBytes, 0, $payload, $headerBytes.Length + $bytes.Length, $footerBytes.Length)
    $req = [System.Net.HttpWebRequest]::Create($uploadUrl)
    $req.Method = 'POST'
    $req.Headers.Add('Authorization', $auth)
    $req.ContentType = "multipart/form-data; boundary=$boundary"
    $req.ContentLength = $payload.Length
    $s = $req.GetRequestStream(); $s.Write($payload, 0, $payload.Length); $s.Close()
    $resp = $req.GetResponse()
    Write-Host "[+] uploaded $name status=$([int]$resp.StatusCode)"
    $resp.Close()
}

if (-not (Test-Path -LiteralPath $ConfigPath)) { throw "Config not found: $ConfigPath" }
$cfg = Read-Conf $ConfigPath

$appProj = Join-Path $RepoRoot 'Manta\Manta.csproj'
$setupProj = Join-Path $RepoRoot 'Manta.Setup\Manta.Setup.csproj'
if (-not $Version) {
    [xml]$xml = Get-Content -LiteralPath $appProj
    $Version = (@($xml.Project.PropertyGroup) | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { throw 'Version not found in csproj' }
}
$Version = $Version.Trim()
$tag = "v$Version"

$dist = Join-Path $RepoRoot "dist\$Version"
New-Item -ItemType Directory -Force -Path $dist | Out-Null

Write-Host "==> publish app $Version"
$pub = Join-Path $dist 'publish-raw'
Publish-App $appProj $pub
$exe = Join-Path $pub 'Manta.exe'
if (-not (Test-Path $exe)) { throw "Manta.exe missing in $pub" }

# --- portable ---
$portDir = Join-Path $dist 'portable'
if (Test-Path $portDir) { Remove-Item $portDir -Recurse -Force }
Copy-Item $pub $portDir -Recurse
[IO.File]::WriteAllText((Join-Path $portDir 'portable.flag'), "portable`n", $utf8)
try { Remove-Item (Join-Path $portDir 'installed.flag') -Force -ErrorAction SilentlyContinue } catch {}
$portZip = Join-Path $dist "manta-$Version-windows-amd64-portable.zip"
New-ZipFromDir $portDir $portZip
$portSha = Write-Sha (Join-Path $portDir 'Manta.exe') "$portZip.sha256" 'Manta.exe'
Write-Host "portable sha256=$portSha"

# --- install payload ---
$instDir = Join-Path $dist 'install'
if (Test-Path $instDir) { Remove-Item $instDir -Recurse -Force }
Copy-Item $pub $instDir -Recurse
[IO.File]::WriteAllText((Join-Path $instDir 'installed.flag'), "installed`n", $utf8)
try { Remove-Item (Join-Path $instDir 'portable.flag') -Force -ErrorAction SilentlyContinue } catch {}
$instZip = Join-Path $dist "manta-$Version-windows-amd64-install.zip"
New-ZipFromDir $instDir $instZip
$instSha = Write-Sha (Join-Path $instDir 'Manta.exe') "$instZip.sha256" 'Manta.exe'
Write-Host "install sha256=$instSha"

# --- setup.exe with embedded install zip as payload.zip ---
$setupPayload = Join-Path $RepoRoot 'Manta.Setup\payload.zip'
Copy-Item $instZip $setupPayload -Force
$setupOut = Join-Path $dist 'setup-publish'
if (Test-Path $setupOut) { Remove-Item $setupOut -Recurse -Force }
Write-Host '==> publish setup (single-file, framework-dependent)'
$nugetCache = Join-Path $env:USERPROFILE '.nuget\packages'
# FDD single-file: один exe со встроенными DLL приложения; не качает огромный runtime pack.
dotnet restore $setupProj -r win-x64 --source $nugetCache --ignore-failed-sources | Out-Null
dotnet publish $setupProj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $setupOut --no-restore
if ($LASTEXITCODE -ne 0) { throw 'setup publish failed' }

$setupExeSrc = Join-Path $setupOut 'Manta.Setup.exe'
if (-not (Test-Path $setupExeSrc)) { throw "Manta.Setup.exe not found in $setupOut" }
$setupLen = (Get-Item $setupExeSrc).Length
# payload.zip ~5–6 МБ внутри, итого setup должен быть заметно больше тонкого apphost (~150 КБ)
if ($setupLen -lt 2MB) {
    throw "Setup.exe слишком маленький ($setupLen байт) — payload/single-file не попал в сборку."
}
$setupExe = Join-Path $dist "manta-$Version-windows-amd64-setup.exe"
Copy-Item $setupExeSrc $setupExe -Force
$setupSha = Write-Sha $setupExe "$setupExe.sha256" ([IO.Path]::GetFileName($setupExe))
Write-Host "setup sha256=$setupSha size=$setupLen"
Remove-Item $setupPayload -Force -ErrorAction SilentlyContinue

# --- Gitea release ---
$base = $cfg.GiteaApiUrl.TrimEnd('/')
$pair = '{0}:{1}' -f $cfg.GiteaApiUser, $cfg.GiteaApiPassword
$auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($pair))
$headers = @{ Authorization = $auth; Accept = 'application/json' }

$bodyObj = @{
    tag_name         = $tag
    name             = "Manta $Version"
    body             = @"
Release $Version

- portable: ``manta-$Version-windows-amd64-portable.zip`` (SHA256 exe: $portSha)
- install update: ``manta-$Version-windows-amd64-install.zip`` (SHA256 exe: $instSha)
- setup: ``manta-$Version-windows-amd64-setup.exe`` (SHA256: $setupSha)

Самообновление качает пакет своей edition (portable↔portable, install↔install).
"@
    draft            = $false
    prerelease       = $false
    target_commitish = 'main'
}
$body = $bodyObj | ConvertTo-Json

try {
    $existing = Invoke-RestMethod -Method Get -Uri "$base/api/v1/repos/PapaTramp/manta/releases/tags/$tag" -Headers $headers -TimeoutSec 30
    Write-Host "[*] release $tag exists id=$($existing.id) — replace note + upload"
    $releaseId = $existing.id
    try {
        Invoke-RestMethod -Method Patch -Uri "$base/api/v1/repos/PapaTramp/manta/releases/$releaseId" -Headers $headers -Body $body -ContentType 'application/json; charset=utf-8' -TimeoutSec 30 | Out-Null
    } catch { Write-Warning "patch release: $($_.Exception.Message)" }
}
catch {
    $created = Invoke-RestMethod -Method Post -Uri "$base/api/v1/repos/PapaTramp/manta/releases" -Headers $headers -Body $body -ContentType 'application/json; charset=utf-8' -TimeoutSec 60
    $releaseId = $created.id
    Write-Host "[+] created release id=$releaseId"
}

foreach ($f in @($portZip, "$portZip.sha256", $instZip, "$instZip.sha256", $setupExe, "$setupExe.sha256")) {
    Upload-Asset -base $base -auth $auth -id $releaseId -file $f
}

$appData = Join-Path $env:LOCALAPPDATA 'Manta'
New-Item -ItemType Directory -Force -Path $appData | Out-Null
$updateCfg = @{
    ApiBase  = ($cfg.GiteaWebUrl.TrimEnd('/') + '/api/v1')
    Owner    = 'PapaTramp'
    Repo     = 'manta'
    Username = $cfg.GiteaApiUser
    Token    = $cfg.GiteaApiPassword
} | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path $appData 'update-config.json'), $updateCfg, $utf8)
Write-Host "[+] update-config.json -> LocalAppData\Manta"
Write-Host "DONE $tag"
