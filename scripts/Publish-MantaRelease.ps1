#Requires -Version 5.1
<#
.SYNOPSIS
  Собирает Release win-x64, делает zip + .sha256 (хеш Manta.exe внутри), публикует релиз в Gitea kalinamall.
#>
[CmdletBinding()]
param(
    [string]$Version = '',
    [string]$ConfigPath = "$HOME\CursorRules\local\kalinamall-gitea.conf",
    [string]$RepoRoot = ''
)
if (-not $RepoRoot) {
    if ($PSScriptRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
    else { $RepoRoot = (Resolve-Path (Join-Path $PWD '..')).Path }
    if (-not (Test-Path (Join-Path $RepoRoot 'Manta.sln'))) { $RepoRoot = (Resolve-Path $PWD).Path }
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

if (-not (Test-Path -LiteralPath $ConfigPath)) { throw "Config not found: $ConfigPath" }
$cfg = Read-Conf $ConfigPath

$csproj = Join-Path $RepoRoot 'Manta\Manta.csproj'
if (-not $Version) {
    [xml]$xml = Get-Content -LiteralPath $csproj
    $Version = [string]$xml.Project.PropertyGroup.Version
    if (-not $Version) { throw 'Version not found in csproj' }
}
$Version = $Version.Trim()
$tag = "v$Version"
$assetName = "manta-$Version-windows-amd64.zip"

$dist = Join-Path $RepoRoot "dist\$Version"
$publish = Join-Path $dist 'publish'
New-Item -ItemType Directory -Force -Path $publish | Out-Null

Write-Host "==> publish $Version"
# Без -r: framework-dependent WPF (net8.0-windows), чтобы не требовать отдельный RID restore.
dotnet publish $csproj -c Release --self-contained false -o $publish --no-restore
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'publish --no-restore failed, trying with restore…'
    dotnet publish $csproj -c Release --self-contained false -o $publish
}
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$exe = Join-Path $publish 'Manta.exe'
if (-not (Test-Path $exe)) { throw "Manta.exe not found in $publish" }

$sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash.ToLowerInvariant()
$zipPath = Join-Path $dist $assetName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $zipPath)

$shaPath = "$zipPath.sha256"
[IO.File]::WriteAllText($shaPath, "$sha  Manta.exe`n", $utf8)
Write-Host "zip: $zipPath"
Write-Host "sha256(Manta.exe): $sha"

$base = $cfg.GiteaApiUrl.TrimEnd('/')
$pair = '{0}:{1}' -f $cfg.GiteaApiUser, $cfg.GiteaApiPassword
$auth = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($pair))
$headers = @{ Authorization = $auth; Accept = 'application/json' }

# Ensure tag exists on remote (lightweight via empty commit not needed — Gitea can create tag with release)
$body = (@{
    tag_name         = $tag
    name             = "Manta $Version"
    body             = "Release $Version`n`n- Artifact: $assetName`n- SHA256(Manta.exe): $sha"
    draft            = $false
    prerelease       = $false
    target_commitish = 'main'
} | ConvertTo-Json)

$createUrl = "$base/api/v1/repos/PapaTramp/manta/releases"
try {
    $existing = Invoke-RestMethod -Method Get -Uri "$base/api/v1/repos/PapaTramp/manta/releases/tags/$tag" -Headers $headers -TimeoutSec 30
    Write-Host "[*] release $tag already exists id=$($existing.id) — uploading assets"
    $releaseId = $existing.id
}
catch {
    $created = Invoke-RestMethod -Method Post -Uri $createUrl -Headers $headers -Body $body -ContentType 'application/json; charset=utf-8' -TimeoutSec 60
    $releaseId = $created.id
    Write-Host "[+] created release id=$releaseId"
}

function Upload-Asset([int]$id, [string]$file) {
    $name = [IO.Path]::GetFileName($file)
    $uploadUrl = "$base/api/v1/repos/PapaTramp/manta/releases/$id/assets?name=$([uri]::EscapeDataString($name))"
    $bytes = [IO.File]::ReadAllBytes($file)
    # multipart/form-data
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

Upload-Asset -id $releaseId -file $zipPath
Upload-Asset -id $releaseId -file $shaPath

# Local update-config for current user (AppData), with API password as token — not committed.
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
Write-Host "[+] update-config.json written to LocalAppData\Manta"
Write-Host "DONE $tag"
