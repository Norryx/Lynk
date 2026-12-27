<#
.SYNOPSIS
  Builds the PC app into installer\out: a self-contained publish folder, a zip of it, and an MSI.
  With both APKs it also fills installer\out\release with everything a GitHub release needs.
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

Copy-Item (Join-Path $root "..\LICENSE") (Join-Path $publish "LICENSE.txt")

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

if ($TvApk -and $MobileApk) {
    # The source has to be the exact one the files were built from (GPL-3.0), so uncommitted changes are refused.
    $repo = Split-Path $root -Parent
    if (git -C $repo status --porcelain) { throw "commit your changes first, the release includes the source of HEAD" }
    $release = Join-Path $out "release"
    New-Item -ItemType Directory -Force $release | Out-Null
    Copy-Item (Join-Path $out "Lynk-$Version-win-x64.msi"), (Join-Path $out "Lynk-$Version-win-x64.zip") $release
    Copy-Item $TvApk (Join-Path $release "Lynk-$Version-tv.apk")
    Copy-Item $MobileApk (Join-Path $release "Lynk-$Version-phone.apk")
    git -C $repo archive --format=zip "--prefix=Lynk-$Version/" -o (Join-Path $release "Lynk-$Version-source.zip") HEAD
    if ($LASTEXITCODE -ne 0) { throw "source archive failed" }
    $sums = Get-ChildItem $release -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
    [IO.File]::WriteAllText((Join-Path $release "SHA256SUMS.txt"), ($sums -join "`n") + "`n")
}

Get-ChildItem $out -File | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
