param(
    [string]$Version = "",
    [switch]$IncludeSdkRef
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$VersionConfig = Get-Content (Join-Path $PSScriptRoot "lore-version.json") -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $VersionConfig.loreVcsVersion
}
$BaseUrl = $VersionConfig.nugetBaseUrl
$CacheDir = Join-Path $PSScriptRoot ".cache"
New-Item -ItemType Directory -Force -Path $CacheDir | Out-Null

function Get-NuGetPackage {
    param([string]$PackageId, [string]$PkgVersion)
    $LowerId = $PackageId.ToLowerInvariant()
    $LowerVer = $PkgVersion.ToLowerInvariant()
    $Url = "$BaseUrl/$LowerId/$LowerVer/$LowerId.$LowerVer.nupkg"
    $OutFile = Join-Path $CacheDir "$LowerId.$LowerVer.zip"
    $ExtractDir = Join-Path $CacheDir "$LowerId.$LowerVer"

    if (-not (Test-Path $OutFile)) {
        Write-Host "Downloading $PackageId $PkgVersion..."
        Invoke-WebRequest -Uri $Url -OutFile $OutFile -UseBasicParsing
    }
    if (Test-Path $ExtractDir) {
        Remove-Item -Recurse -Force $ExtractDir
    }
    Expand-Archive -Path $OutFile -DestinationPath $ExtractDir -Force
    return $ExtractDir
}

function Write-PluginMeta {
    param([string]$PluginPath, [string]$PlatformName, [string]$CpuName, [string]$GuidSeed)
    $Md5 = [System.Security.Cryptography.MD5]::Create()
    $HashBytes = $Md5.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($GuidSeed))
    $Guid = ([BitConverter]::ToString($HashBytes) -replace "-", "").ToLowerInvariant()

    $IsWin = ($PlatformName -eq "Win64")
    $IsLin = ($PlatformName -eq "Linux64")
    $IsMac = ($PlatformName -eq "OSX")
    $EditorOs = if ($IsWin) { "Windows" } elseif ($IsLin) { "Linux" } else { "OSX" }

    $Meta = @"
fileFormatVersion: 2
guid: $Guid
PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any: 
    second:
      enabled: 0
      settings: {}
  - first:
      Editor: Editor
    second:
      enabled: 1
      settings:
        CPU: $CpuName
        DefaultValueInitialized: true
        OS: $EditorOs
  - first:
      Standalone: Linux64
    second:
      enabled: 0
      settings:
        CPU: x86_64
  - first:
      Standalone: OSXUniversal
    second:
      enabled: 0
      settings:
        CPU: AnyCPU
  - first:
      Standalone: Win64
    second:
      enabled: 0
      settings:
        CPU: x86_64
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"@
    Set-Content -Path "$PluginPath.meta" -Value $Meta -Encoding UTF8 -NoNewline
}

$WinDir = Get-NuGetPackage -PackageId "LoreVcs.runtime.win-x64" -PkgVersion $Version
$WinTarget = Join-Path $RepoRoot "Plugins\x86_64"
New-Item -ItemType Directory -Force -Path $WinTarget | Out-Null
Get-ChildItem -Path (Join-Path $WinDir "runtimes\win-x64\native") -File | ForEach-Object {
    $Dest = Join-Path $WinTarget $_.Name
    Copy-Item -Path $_.FullName -Destination $Dest -Force
    Write-PluginMeta -PluginPath $Dest -PlatformName "Win64" -CpuName "x86_64" -GuidSeed "com.lore.unity:win-x64:$($_.Name)"
    Write-Host "Installed Windows native binary: $Dest ($($_.Length) bytes)"
}

$LinDir = Get-NuGetPackage -PackageId "LoreVcs.runtime.linux-x64" -PkgVersion $Version
$LinTarget = Join-Path $RepoRoot "Plugins\Linux\x86_64"
New-Item -ItemType Directory -Force -Path $LinTarget | Out-Null
Get-ChildItem -Path (Join-Path $LinDir "runtimes\linux-x64\native") -File | ForEach-Object {
    $Dest = Join-Path $LinTarget $_.Name
    Copy-Item -Path $_.FullName -Destination $Dest -Force
    Write-PluginMeta -PluginPath $Dest -PlatformName "Linux64" -CpuName "x86_64" -GuidSeed "com.lore.unity:linux-x64:$($_.Name)"
    Write-Host "Installed Linux native binary: $Dest ($($_.Length) bytes)"
}

$MacDir = Get-NuGetPackage -PackageId "LoreVcs.runtime.osx-arm64" -PkgVersion $Version
$MacTarget = Join-Path $RepoRoot "Plugins\macOS\arm64"
New-Item -ItemType Directory -Force -Path $MacTarget | Out-Null
Get-ChildItem -Path (Join-Path $MacDir "runtimes\osx-arm64\native") -File | ForEach-Object {
    $Dest = Join-Path $MacTarget $_.Name
    Copy-Item -Path $_.FullName -Destination $Dest -Force
    Write-PluginMeta -PluginPath $Dest -PlatformName "OSX" -CpuName "ARM64" -GuidSeed "com.lore.unity:osx-arm64:$($_.Name)"
    Write-Host "Installed macOS ARM64 native binary: $Dest ($($_.Length) bytes)"
}

if ($IncludeSdkRef) {
    $SdkDir = Get-NuGetPackage -PackageId "LoreVcs" -PkgVersion $Version
    Write-Host "Extracted LoreVcs reference package to: $SdkDir"
}

Write-Host "Done fetching LoreVcs native runtimes v$Version."
