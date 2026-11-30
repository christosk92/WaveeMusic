<#
.SYNOPSIS
  Build the Wavee CLI and headless host ZIPs and their local WinGet manifests.

.DESCRIPTION
  Publishes each architecture with NativeAOT. Writes the portable download and a
  multi-file WinGet manifest with the SHA-256 of each archive. Does not sign,
  upload, install, or submit the outputs.
#>
#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('arm64', 'x64')][string[]]$Arch = @('arm64', 'x64'),
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$Version = '',
    [ValidatePattern('^[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+$')][string]$PackageId = 'cproducts.Wavee.Cli',
    [string]$DownloadBaseUrl = '',
    [string]$OutputDir = 'artifacts\cli',
    [switch]$PublicOnly
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
Import-Module (Join-Path $PSScriptRoot 'Wavee.Build.psm1') -Force -DisableNameChecking
Add-Type -AssemblyName System.IO.Compression.FileSystem
$props = Get-WaveeVersionProps (Join-Path $root 'src\apps\Wavee\Wavee.Version.props')
if (-not $Version) { $Version = $props.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[a-zA-Z0-9.-]+)?$') { throw 'Version must be a Wavee semver.' }
if (-not $DownloadBaseUrl) {
    $DownloadBaseUrl = "https://github.com/christosk92/WaveeMusic/releases/download/wavee-v$Version/"
}
$download = $DownloadBaseUrl -as [uri]
if ($null -eq $download -or -not $download.IsAbsoluteUri -or $download.UserInfo -or $download.Query -or $download.Fragment -or
    ($download.Scheme -ne 'https' -and -not ($download.Scheme -eq 'http' -and $download.IsLoopback))) {
    throw 'DownloadBaseUrl must be an HTTPS directory or a loopback HTTP directory.'
}
$baseUrl = $download.AbsoluteUri.TrimEnd('/') + '/'
if (-not $PublicOnly -and -not (Test-Path -LiteralPath (Join-Path $root 'src\apps\Wavee.PlayPlay\Client\PlayPlayHost.cs'))) {
    throw 'The private key path is missing. Reconnect the private checkout or pass -PublicOnly for a public-only build.'
}

$output = if ([IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }
$output = (New-Item -ItemType Directory -Path $output -Force).FullName
$work = (New-Item -ItemType Directory -Path (Join-Path $output ('.stage-' + [Guid]::NewGuid().ToString('N')))).FullName
$manifestStage = (New-Item -ItemType Directory -Path (Join-Path $work 'manifest')).FullName
$hostProject = Join-Path $root 'src\apps\Wavee.Host\Wavee.Host.csproj'
$archList = @($Arch | Select-Object -Unique)
$archives = @()
$installers = @()
$encoding = New-Object System.Text.UTF8Encoding($false)

$buildEnvironment = [Environment]::GetEnvironmentVariables('Process')

function Restore-BuildEnvironment {
    foreach ($entry in (Get-ChildItem Env:)) {
        if (-not $buildEnvironment.Contains($entry.Name)) {
            [Environment]::SetEnvironmentVariable($entry.Name, $null, 'Process')
        }
    }
    foreach ($entry in $buildEnvironment.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value, 'Process')
    }
}

try {
    foreach ($architecture in $archList) {
        $rid = "win-$architecture"
        $architectureWork = (New-Item -ItemType Directory -Path (Join-Path $work $rid)).FullName
        $layout = (New-Item -ItemType Directory -Path (Join-Path $architectureWork 'layout')).FullName
        $publish = (New-Item -ItemType Directory -Path (Join-Path $architectureWork 'publish')).FullName
        $artifacts = Join-Path $architectureWork 'dotnet'
        Write-Host "==> Publishing Wavee CLI and host ($rid, $Configuration, NativeAOT)"
        Restore-BuildEnvironment
        Import-MsvcEnvironment -Arch $architecture

        Publish-WaveeCli -RepoRoot $root -Rid $rid -Configuration $Configuration -Destination $layout -InformationalVersion $Version -ArtifactsPath $artifacts
        $hostArgs = @($hostProject, '-c', $Configuration, '-r', $rid, '-o', $publish,
            '--artifacts-path', $artifacts, '--nologo', '-v', 'm', '-nodeReuse:false',
            '/p:NuGetAudit=false', '/p:IlcUseEnvironmentalTools=true', '/p:WaveeFakeCatalog=false',
            '/p:WaveeExplainerClipsLocal=false', "/p:InformationalVersion=$Version")
        if ($PublicOnly) { $hostArgs += '/p:WaveeSkipPrivateSources=true' }
        & dotnet publish @hostArgs
        if ($LASTEXITCODE -ne 0) { throw "Wavee.Host publish failed ($LASTEXITCODE)." }

        foreach ($name in @('wavee-host.exe', 'e_sqlite3.dll')) {
            $file = Join-Path $publish $name
            if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or -not (Test-PeMachine $file $architecture)) {
                throw "The Wavee host publish did not produce $name for $rid."
            }
            Copy-Item -LiteralPath $file -Destination $layout
        }
        Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $layout 'LICENSE.txt')
        $loc = Join-Path $publish 'assets\loc'
        if (Test-Path -LiteralPath $loc -PathType Container) {
            $assets = (New-Item -ItemType Directory -Path (Join-Path $layout 'assets')).FullName
            Copy-Item -LiteralPath $loc -Destination $assets -Recurse
        }
        & (Join-Path $PSScriptRoot 'publish-wavee-modules.ps1') -OutDir $layout -Rid $rid -Configuration $Configuration -ArtifactsPath $artifacts
        $notices = @{
            OutFile = (Join-Path $layout 'THIRD-PARTY-NOTICES.txt')
            EngineRoot = (Resolve-EngineRoot -RepoRoot $root -Override $env:EngineRoot)
        }
        & (Join-Path $PSScriptRoot 'generate-third-party-notices.ps1') @notices

        Get-ChildItem -LiteralPath $layout -Recurse -File | Where-Object Extension -EQ '.pdb' |
            Remove-Item -Force
        Get-ChildItem -LiteralPath $layout -Recurse -File | Where-Object Extension -In '.exe', '.dll' | ForEach-Object {
            if (-not (Test-PeMachine $_.FullName $architecture)) { throw "Wrong machine type for $rid in $($_.Name)." }
        }

        $name = "Wavee.Cli-$Version-$architecture.zip"
        $archive = Join-Path $work $name
        [IO.Compression.ZipFile]::CreateFromDirectory($layout, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
        $sha = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        $archives += $archive
        $installers += @(
            "  - Architecture: $architecture"
            "    InstallerUrl: $baseUrl$name"
            "    InstallerSha256: $sha"
        )
        Write-Host "$name $((Get-Item -LiteralPath $archive).Length) bytes SHA-256 $sha"
        Write-Host "  wavee.exe $((Get-Item -LiteralPath (Join-Path $layout 'wavee.exe')).Length) bytes"
        Write-Host "  wavee-host.exe $((Get-Item -LiteralPath (Join-Path $layout 'wavee-host.exe')).Length) bytes"

        $actual = (Resolve-Path -LiteralPath $architectureWork).Path
        if ((Split-Path -Parent $actual) -ne $work -or (Split-Path -Leaf $actual) -ne $rid) {
            throw "Unexpected architecture staging folder $actual."
        }
        Remove-Item -LiteralPath $actual -Recurse -Force
    }

    function Write-Manifest([string]$Name, [string]$Type, [string[]]$Lines) {
        $schema = '# yaml-language-server: $schema=https://aka.ms/winget-manifest.' + $Type + '.1.10.0.schema.json'
        [IO.File]::WriteAllLines((Join-Path $manifestStage "$PackageId$Name.yaml"), @($schema) + $Lines, $encoding)
    }

    $common = @("PackageIdentifier: $PackageId", "PackageVersion: $Version")
    Write-Manifest '' 'version' ($common + @(
        'DefaultLocale: en-US'
        'ManifestType: version'
        'ManifestVersion: 1.10.0'
    ))
    Write-Manifest '.installer' 'installer' ($common + @(
        'InstallerType: zip'
        'NestedInstallerType: portable'
        'NestedInstallerFiles:'
        '  - RelativeFilePath: wavee.exe'
        '    PortableCommandAlias: wavee'
        'Installers:'
    ) + $installers + @(
        'ManifestType: installer'
        'ManifestVersion: 1.10.0'
    ))
    Write-Manifest '.locale.en-US' 'defaultLocale' ($common + @(
        'PackageLocale: en-US'
        'Publisher: cproducts'
        'PublisherUrl: https://github.com/christosk92'
        'PackageName: Wavee CLI'
        'PackageUrl: https://github.com/christosk92/WaveeMusic'
        'License: MIT'
        'LicenseUrl: https://github.com/christosk92/WaveeMusic/blob/main/LICENSE'
        'ShortDescription: Wavee command line, headless playback host and local MCP adapter.'
        'ManifestType: defaultLocale'
        'ManifestVersion: 1.10.0'
    ))

    foreach ($archive in $archives) {
        $destination = Join-Path $output (Split-Path -Leaf $archive)
        if ([IO.File]::Exists($destination)) { [IO.File]::Replace($archive, $destination, [NullString]::Value) }
        else { [IO.File]::Move($archive, $destination) }
    }
    $manifest = (New-Item -ItemType Directory -Path (Join-Path $output "winget\$PackageId\$Version") -Force).FullName
    Copy-Item -LiteralPath @(Get-ChildItem -LiteralPath $manifestStage -File | ForEach-Object FullName) -Destination $manifest -Force
    Write-Host "WinGet manifest folder $manifest"
} finally {
    Restore-BuildEnvironment
    $actual = (Resolve-Path -LiteralPath $work).Path
    $parent = Split-Path -Parent $actual
    $leaf = Split-Path -Leaf $actual
    if ($parent -ne $output -or $leaf -notmatch '^\.stage-[a-f0-9]{32}$') {
        throw "Unexpected staging folder $actual. Remove it after checking its location."
    }
    Remove-Item -LiteralPath $actual -Recurse -Force
}
