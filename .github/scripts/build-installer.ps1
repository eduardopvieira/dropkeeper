# Builds the Windows installer with Inno Setup 6 (installed through Chocolatey when the runner lacks it).
# Usage: build-installer.ps1 -Version 0.1.0 -SourceExe publish\win-x64\Dropkeeper.App.exe -OutDir dist
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $SourceExe,
    [Parameter(Mandatory)] [string] $OutDir
)
$ErrorActionPreference = 'Stop'

$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (-not (Test-Path $iscc)) {
    choco install innosetup --yes --no-progress | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Installing Inno Setup failed ($LASTEXITCODE)" }
}

$source = (Resolve-Path $SourceExe).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = (Resolve-Path $OutDir).Path
& $iscc /Q "/DAppVersion=$Version" "/DSourceExe=$source" "/O$out" packaging\windows\dropkeeper.iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
Get-ChildItem $out -Filter 'Dropkeeper-*-setup-win-x64.exe' | Format-Table Name, Length
