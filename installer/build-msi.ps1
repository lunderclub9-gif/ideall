<#
  IDEAL — build the per-machine MSI.

  Requirements (Windows 11 build host):
    * .NET 10 SDK
    * dotnet tool restore is NOT needed: the WiX SDK and extensions come from NuGet

  Usage:
    powershell -ExecutionPolicy Bypass -File installer\build-msi.ps1
    powershell -ExecutionPolicy Bypass -File installer\build-msi.ps1 -Version 0.2.0

  The MSI lands in installer\bin\x64\Release\IDEAL-<version>.msi
#>
param(
    [string]$Configuration = "Release",
    [string]$Version = "0.1.0",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $PSScriptRoot "publish\$Runtime"

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

Write-Host "Publication des exécutables ($Runtime)…" -ForegroundColor Cyan
# Self-contained win-x64 publish bundles the .NET 10 runtime for clean Windows 11 installs.
foreach ($project in @(
    "src\Ideal.Server\Ideal.Server.csproj",
    "src\Ideal.Desktop\Ideal.Desktop.csproj",
    "src\Ideal.Tray\Ideal.Tray.csproj"
)) {
    $path = Join-Path $root $project
    dotnet publish $path -c $Configuration -r $Runtime --self-contained true -p:Version=$Version -o $publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish a échoué pour $project" }
}

if (-not [string]::IsNullOrWhiteSpace($env:IDEAL_UPDATE_PUBLIC_KEY)) {
    $key = $env:IDEAL_UPDATE_PUBLIC_KEY.Trim()
    if ([Convert]::FromBase64String($key).Length -ne 32) { throw "IDEAL_UPDATE_PUBLIC_KEY doit encoder 32 octets." }
    Set-Content -Path (Join-Path $publish "update-public-key.txt") -Value $key -Encoding ascii -NoNewline
}


$updater = Join-Path $root "src\Ideal.Updater\Ideal.Updater.csproj"
dotnet publish $updater -c $Configuration -r $Runtime --self-contained true -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish a échoué pour Ideal.Updater" }

Write-Host "Compilation du MSI…" -ForegroundColor Cyan
dotnet build (Join-Path $PSScriptRoot "Ideal.Installer.wixproj") `
    -c $Configuration -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "wix build a échoué" }

$msi = Join-Path $PSScriptRoot "bin\x64\$Configuration\IDEAL-$Version.msi"
if (-not (Test-Path $msi)) { throw "MSI introuvable : $msi" }
Write-Host "MSI : $msi" -ForegroundColor Green
