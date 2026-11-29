#requires -Version 5.1
<#
.SYNOPSIS
  Publish one folder of Wavee media to the media origin (Cloudflare R2 bucket wavee-media, https://media.cproducts.dev),
  under the immutable key scheme wavee/<semver>/<area>/<path>.

.DESCRIPTION
  Keys (ops/media/README.md):
    wavee/<semver>/notes/<file>            a release's What's new media (flat, like the release assets)
    wavee/<semver>/app/<prefix>/<path>     media the app of that version fetches at runtime (settings-explain/<theme>/<mode>/<clip>.webp)
    wavee/<semver>/promo/<file>            promo videos, trailers, covers

  Every key is immutable: uploaded once with Cache-Control "public, max-age=31536000, immutable", never overwritten.
  So the script HEADs every key first (with a query the CDN has not cached), before it uploads anything:
    404                    -> uploaded
    200, the same bytes    -> skipped (R2's ETag is the object's MD5; without one, the length decides)
    200, other bytes       -> the run stops before any upload (exit 2): the file needs a new name
    anything else          -> the run stops (exit 3): it cannot tell whether the key is free
  After each upload it checks the key answers 200 with the bytes and the immutable cache header, then that the plain URL
  (no query, what the app asks for) answers 200 (retried: the CDN may hold a 404 from before for a few minutes).

  It writes a manifest (key, url, file, bytes, sha256, md5, content type, status) to -Manifest, also under -DryRun, which
  HEADs (read-only) but uploads nothing.

  Uploads go through wrangler with the operator's existing OAuth login (`npx wrangler whoami`); no token is read, stored or
  printed. An upload publishes to the public internet: ask the owner first. The release runner's media step counts as part
  of a release the owner started (docs/guide/releasing-wavee.md).

.EXAMPLE
  powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.3.13 -Source ops\release\wavee\0.3.13\media -Area notes -DryRun
  powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.4.0 -Source src\apps\Wavee\assets\settings-explain -Area app -Prefix settings-explain
  powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.4.0 -Source C:\promo\mix -Area promo

.NOTES
  Exit codes: 0 done (or the dry run planned it), 1 usage, 2 a key holds other bytes (nothing uploaded), 3 an upload or a
  check failed. Windows PowerShell 5.1, ASCII only.
#>
[CmdletBinding()]
param(
    # The Wavee version the media belongs to, without the build number (0.4.0): the release tag wavee-v<semver>.
    [Parameter(Mandatory = $true)][string]$Version,
    # The folder to publish. notes and promo: its files (flat). app: every file below it, by relative path.
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][ValidateSet('notes', 'app', 'promo')][string]$Area,
    # app only: the folder under app/ the source maps to (settings-explain).
    [string]$Prefix = '',
    [string]$Bucket = 'wavee-media',
    [string]$Origin = 'https://media.cproducts.dev/',
    # Where the manifest goes. Default: <repo>\artifacts\media\<version>-<area>[-<prefix>].json
    [string]$Manifest = '',
    # The wrangler to upload with (the release runner passes the crash Worker's own). Default: npx --yes wrangler@latest.
    [string]$Wrangler = '',
    [switch]$DryRun,
    # Plain-URL checks after an upload: tries and the pause between them.
    [int]$VerifyTries = 12,
    [int]$VerifyDelaySeconds = 20
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$CacheControl = 'public, max-age=31536000, immutable'
$ContentTypes = @{ '.webp' = 'image/webp'; '.png' = 'image/png'; '.jpg' = 'image/jpeg'; '.jpeg' = 'image/jpeg'; '.mp4' = 'video/mp4' }

function Stop-Usage([string]$Message) { Write-Host "error: $Message" -ForegroundColor Red; exit 1 }

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { Stop-Usage "-Version must be a semver without the build number (0.4.0, 0.4.0-beta.1); got '$Version'" }
if ($Area -eq 'app') {
    if (-not $Prefix) { Stop-Usage '-Area app needs -Prefix (the folder under app/ the source maps to, e.g. settings-explain)' }
    if ($Prefix -notmatch '^[a-z0-9][a-z0-9-]*(/[a-z0-9][a-z0-9-]*)*$') { Stop-Usage "-Prefix must be lowercase words with dashes, '/'-separated; got '$Prefix'" }
}
elseif ($Prefix) { Stop-Usage "-Prefix is for -Area app only (notes and promo are flat)" }
if (-not $Origin.EndsWith('/')) { $Origin += '/' }
$originUri = $Origin -as [Uri]
if ($null -eq $originUri -or -not $originUri.IsAbsoluteUri) { Stop-Usage "-Origin must be an absolute URL; got '$Origin'" }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not [IO.Path]::IsPathRooted($Source)) { $Source = Join-Path (Get-Location).Path $Source }
if (-not (Test-Path -LiteralPath $Source -PathType Container)) { Stop-Usage "-Source is not a folder: $Source" }
$Source = (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\')
if (-not $Manifest) {
    $name = "$Version-$Area"
    if ($Prefix) { $name += '-' + ($Prefix -replace '/', '-') }
    $Manifest = Join-Path $repoRoot "artifacts\media\$name.json"
}
elseif (-not [IO.Path]::IsPathRooted($Manifest)) { $Manifest = Join-Path (Get-Location).Path $Manifest }

# -- the plan -------------------------------------------------------------------------------------------------------

$files = @()
if ($Area -eq 'app') { $files = @(Get-ChildItem -LiteralPath $Source -File -Recurse | Sort-Object FullName) }
else {
    $files = @(Get-ChildItem -LiteralPath $Source -File | Sort-Object Name)
    $nested = @(Get-ChildItem -LiteralPath $Source -Directory)
    if ($nested.Count -gt 0) { Stop-Usage "-Area $Area is flat, but $Source has folders ($(@($nested | ForEach-Object { $_.Name }) -join ', '))" }
}
if ($files.Count -eq 0) { Stop-Usage "nothing to publish in $Source" }

$problems = @()
$objects = @()
foreach ($f in $files) {
    $rel = $f.FullName.Substring($Source.Length).TrimStart('\') -replace '\\', '/'
    $ext = $f.Extension.ToLowerInvariant()
    if (-not $ContentTypes.ContainsKey($ext)) { $problems += "$rel : only .webp .png .jpg .jpeg .mp4 are media (no GIF)"; continue }
    if ($rel -notmatch '^[A-Za-z0-9._/-]+$') { $problems += "$rel : a key takes letters, digits, '.', '-', '_' and '/' only"; continue }
    $key = "wavee/$Version/$Area/"
    if ($Prefix) { $key += "$Prefix/" }
    $key += $rel
    $objects += [pscustomobject]@{
        key         = $key
        url         = $Origin + $key
        file        = $rel
        path        = $f.FullName
        bytes       = [long]$f.Length
        sha256      = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        md5         = (Get-FileHash -LiteralPath $f.FullName -Algorithm MD5).Hash.ToLowerInvariant()
        contentType = $ContentTypes[$ext]
        status      = 'planned'
        verified    = $false
    }
}
if ($problems.Count -gt 0) {
    foreach ($p in $problems) { Write-Host "error: $p" -ForegroundColor Red }
    exit 1
}

# -- HTTP (HEAD only) -------------------------------------------------------------------------------------------------

Add-Type -AssemblyName System.Net.Http
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.AllowAutoRedirect = $false
$http = New-Object System.Net.Http.HttpClient($handler)
$http.Timeout = [TimeSpan]::FromSeconds(30)
[void]$http.DefaultRequestHeaders.UserAgent.TryParseAdd('Wavee-Publish-WaveeMedia')

function Get-MediaHead {
    <# HEAD $Url: @{ Status (int, 0 = no answer); ETag (the unquoted strong tag or ''); Length (-1 when unknown);
       CacheControl; Error } #>
    param([string]$Url)
    $r = @{ Status = 0; ETag = ''; Length = [long]-1; CacheControl = ''; Error = '' }
    try {
        $req = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Head, $Url)
        $resp = $http.SendAsync($req).GetAwaiter().GetResult()
        try {
            $r.Status = [int]$resp.StatusCode
            if ($resp.Headers.ETag -and -not $resp.Headers.ETag.IsWeak) { $r.ETag = $resp.Headers.ETag.Tag.Trim('"') }
            if ($null -ne $resp.Content.Headers.ContentLength) { $r.Length = [long]$resp.Content.Headers.ContentLength }
            if ($resp.Headers.CacheControl) { $r.CacheControl = $resp.Headers.CacheControl.ToString() }
        }
        finally { $resp.Dispose(); $req.Dispose() }
    }
    catch { $r.Error = $_.Exception.GetBaseException().Message }
    $r
}

function Test-SameBytes($Head, $Object) {
    if ($Head.ETag -match '^[0-9a-fA-F]{32}$') { return ($Head.ETag.ToLowerInvariant() -eq $Object.md5) }
    $Head.Length -eq $Object.bytes
}

function Get-FreshUrl([string]$Url) { $Url + '?check=' + [Guid]::NewGuid().ToString('N') }

function Write-MediaManifest {
    $doc = [ordered]@{
        schema      = 1
        bucket      = $Bucket
        origin      = $Origin
        version     = $Version
        area        = $Area
        prefix      = $Prefix
        source      = $Source
        dryRun      = [bool]$DryRun
        generatedAt = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
        objects     = @($objects | ForEach-Object {
                [ordered]@{ key = $_.key; url = $_.url; file = $_.file; bytes = $_.bytes; sha256 = $_.sha256; md5 = $_.md5
                    contentType = $_.contentType; status = $_.status; verified = $_.verified }
            })
    }
    $dir = Split-Path -Parent $Manifest
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $utf8 = New-Object System.Text.UTF8Encoding $false
    [IO.File]::WriteAllText($Manifest, (ConvertTo-Json $doc -Depth 5), $utf8)
}

# -- 1. HEAD every key before anything is uploaded --------------------------------------------------------------------

$mode = 'upload'
if ($DryRun) { $mode = 'dry run' }
Write-Host "==> $($objects.Count) file(s) from $Source -> $Bucket/wavee/$Version/$Area/$(if ($Prefix) { "$Prefix/" }) ($mode)" -ForegroundColor Cyan
$conflicts = @()
$unknown = @()
foreach ($o in $objects) {
    $h = Get-MediaHead (Get-FreshUrl $o.url)
    if ($h.Status -eq 404) { $o.status = 'upload' }
    elseif ($h.Status -eq 200) {
        if (Test-SameBytes $h $o) { $o.status = 'present' }
        else { $o.status = 'conflict'; $conflicts += $o }
    }
    else {
        $o.status = 'unknown'
        $why = $h.Error
        if (-not $why) { $why = "HTTP $($h.Status)" }
        $unknown += "$($o.key): $why"
    }
}

$width = 0
foreach ($o in $objects) { if ($o.key.Length -gt $width) { $width = $o.key.Length } }
foreach ($o in $objects) {
    $color = 'Gray'
    if ($o.status -eq 'upload') { $color = 'White' } elseif ($o.status -eq 'conflict') { $color = 'Red' } elseif ($o.status -eq 'unknown') { $color = 'Yellow' }
    Write-Host ("  {0,-8} {1} {2,10:N0} B  {3}" -f $o.status, $o.key.PadRight($width), $o.bytes, $o.contentType) -ForegroundColor $color
}
$toUpload = @($objects | Where-Object { $_.status -eq 'upload' })
$present = @($objects | Where-Object { $_.status -eq 'present' })
Write-Host ("  {0} to upload ({1:N0} bytes), {2} already there, {3} conflict(s), {4} unknown" -f $toUpload.Count, (($toUpload | Measure-Object bytes -Sum).Sum), $present.Count, $conflicts.Count, $unknown.Count)

if ($conflicts.Count -gt 0) {
    Write-MediaManifest
    foreach ($c in $conflicts) { Write-Host "error: $($c.key) already holds other bytes. Keys are immutable (cached for a year): give $($c.file) a new name." -ForegroundColor Red }
    Write-Host "nothing was uploaded; manifest: $Manifest"
    exit 2
}
if ($DryRun) {
    foreach ($u in $unknown) { Write-Host "warn: could not check $u" -ForegroundColor Yellow }
    $w = 'npx --yes wrangler@latest'
    if ($Wrangler) { $w = $Wrangler }
    foreach ($o in $toUpload) { Write-Host "  > $w r2 object put $Bucket/$($o.key) --file $($o.path) --content-type $($o.contentType) --cache-control `"$CacheControl`" --remote" -ForegroundColor DarkGray }
    Write-MediaManifest
    Write-Host "dry run: nothing uploaded; manifest: $Manifest" -ForegroundColor Green
    exit 0
}
if ($unknown.Count -gt 0) {
    Write-MediaManifest
    foreach ($u in $unknown) { Write-Host "error: could not tell whether the key is free: $u" -ForegroundColor Red }
    exit 3
}

# -- 2. upload ----------------------------------------------------------------------------------------------------------

function Invoke-Wrangler([string[]]$WranglerArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($Wrangler) { $out = & $Wrangler @WranglerArgs 2>&1 }
        else { $out = & npx --yes wrangler@latest @WranglerArgs 2>&1 }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $prev }
    @{ ExitCode = $code; Output = @($out | ForEach-Object { "$_" }) }
}

$failed = @()
foreach ($o in $toUpload) {
    $wa = @('r2', 'object', 'put', "$Bucket/$($o.key)", '--file', $o.path, '--content-type', $o.contentType, '--cache-control', $CacheControl, '--remote')
    $ok = $false
    foreach ($pause in @(0, 5, 15)) {
        if ($pause -gt 0) { Start-Sleep -Seconds $pause }
        Write-Host "  > wrangler r2 object put $Bucket/$($o.key)" -ForegroundColor DarkGray
        $r = Invoke-Wrangler $wa
        if ($r.ExitCode -eq 0) { $ok = $true; break }
        Write-Host ("    wrangler exited {0}: {1}" -f $r.ExitCode, (@($r.Output | Select-Object -Last 3) -join ' / ')) -ForegroundColor Yellow
    }
    if (-not $ok) { $failed += "$($o.key): the upload failed"; continue }
    $h = Get-MediaHead (Get-FreshUrl $o.url)
    if ($h.Status -ne 200 -or -not (Test-SameBytes $h $o)) { $failed += "$($o.key): after the upload it answers $($h.Status) $($h.Error)"; continue }
    if ($h.CacheControl -notmatch 'immutable') { $failed += "$($o.key): served without the immutable cache header ('$($h.CacheControl)')"; continue }
    $o.status = 'uploaded'
}

# -- 3. the plain URLs answer 200 (what the app and a browser ask for) -----------------------------------------------

foreach ($o in $objects) {
    if ($o.status -ne 'uploaded' -and $o.status -ne 'present') { continue }
    $done = $false
    for ($i = 1; $i -le $VerifyTries; $i++) {
        $h = Get-MediaHead $o.url
        if ($h.Status -eq 200 -and (Test-SameBytes $h $o)) { $done = $true; break }
        if ($i -lt $VerifyTries) { Start-Sleep -Seconds $VerifyDelaySeconds }
    }
    if ($done) { $o.verified = $true }
    else { $failed += "$($o.url): does not answer 200 with these bytes after $VerifyTries tries" }
}

Write-MediaManifest
if ($failed.Count -gt 0) {
    foreach ($m in $failed) { Write-Host "error: $m" -ForegroundColor Red }
    Write-Host "manifest: $Manifest"
    exit 3
}
Write-Host ("published: {0} uploaded, {1} already there, every URL answers 200; manifest: {2}" -f @($objects | Where-Object { $_.status -eq 'uploaded' }).Count, $present.Count, $Manifest) -ForegroundColor Green
exit 0
