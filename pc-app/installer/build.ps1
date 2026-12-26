<#
.SYNOPSIS
  Builds the PC app into installer\out: a self-contained publish folder, a zip of it, and an MSI.
.PARAMETER Version
  Four-part version for the MSI (default 0.1.0). The git sha is added to the app's informational version.
.PARAMETER TvApk
  A signed release APK of the TV app. It is packaged as android\lynk-tv.apk, which "Add device" installs on a TV.
  Without it the app asks for the APK file.
.PARAMETER MobileApk
  The same for phones and tablets, packaged as android\lynk-mobile.apk.
.EXAMPLE
  pwsh installer\build.ps1 -Version 0.1.1 -TvApk ..\tv-app\app\build\outputs\apk\release\app-release.apk -MobileApk ..\tv-app\mobile\build\outputs\apk\release\mobile-release.apk
#>
param([string]$Version = "0.1.0", [string]$TvApk = "", [string]$MobileApk = "")

$ErrorActionPreference = "Stop"
if ($TvApk) { $TvApk = (Resolve-Path $TvApk).Path }
if ($MobileApk) { $MobileApk = (Resolve-Path $MobileApk).Path }
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot "out"
$publish = Join-Path $out "publish"
$sha = (git -C $root rev-parse --short HEAD 2>$null)
if (-not $sha) { $sha = "unknown" }

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $publish | Out-Null

dotnet publish (Join-Path $root "src\Lynk.PC.App\Lynk.PC.App.csproj") -c Release -r win-x64 --self-contained `
  -p:VersionPrefix=$Version -p:VersionSuffix= -p:SourceRevisionId=$sha -o $publish
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

if ($TvApk -or $MobileApk) { New-Item -ItemType Directory -Force (Join-Path $publish "android") | Out-Null }
if ($TvApk) { Copy-Item $TvApk (Join-Path $publish "android\lynk-tv.apk") }
if ($MobileApk) { Copy-Item $MobileApk (Join-Path $publish "android\lynk-mobile.apk") }

Compress-Archive -Path (Join-Path $publish "*") -DestinationPath (Join-Path $out "Lynk-$Version-win-x64.zip")

Push-Location $root
try {
    dotnet tool restore | Out-Null
    dotnet wix extension add -g WixToolset.Firewall.wixext/5.0.2 | Out-Null
    dotnet wix build (Join-Path $PSScriptRoot "Package.wxs") -arch x64 -ext WixToolset.Firewall.wixext `
      -d Version=$Version -d PublishDir=$publish -o (Join-Path $out "Lynk-$Version-win-x64.msi")
    if ($LASTEXITCODE -ne 0) { throw "msi build failed" }
}
finally { Pop-Location }

Get-ChildItem $out -File | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
