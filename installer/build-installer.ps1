# Builds the Openmiks installer: publishes a self-contained single-file exe, then compiles
# installer\Openmiks.iss with Inno Setup. Output: artifacts\Openmiks-Setup-<version>-x64.exe
#   powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1 -Version 0.1.0
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "artifacts\publish"

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:USERPROFILE\scoop\apps\inno-setup\current\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup not found. Install it: scoop install extras/inno-setup (or winget install JRSoftware.InnoSetup)" }

if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish (Join-Path $root "Openmiks.csproj") -nologo -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" (Join-Path $PSScriptRoot "Openmiks.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compile failed" }
Get-Item (Join-Path $root "artifacts\Openmiks-Setup-$Version-x64.exe")
