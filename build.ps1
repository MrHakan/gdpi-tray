# Builds GoodbyeDPI Tray.
#   .\build.ps1             -> dist\ (runnable folder; keeps your settings and hosts.txt)
#   .\build.ps1 -Release    -> out\*-portable.zip and out\*-setup.exe (needs Inno Setup's ISCC.exe)
param(
    [switch]$Release,
    [string]$Iscc = $env:ISCC
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

dotnet build (Join-Path $here 'GdpiTray.csproj') -c Release -nologo
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
$bin = Join-Path $here 'bin\Release\net48'
$version = ([xml](Get-Content (Join-Path $here 'GdpiTray.csproj'))).Project.PropertyGroup.Version | Select-Object -First 1

function Copy-App([string]$target) {
    New-Item -ItemType Directory -Force (Join-Path $target 'engine') | Out-Null
    Copy-Item (Join-Path $bin 'GdpiTray.exe'), (Join-Path $bin 'GdpiTray.exe.config') $target -Force
    foreach ($f in 'goodbyedpi.exe', 'WinDivert.dll', 'WinDivert64.sys') {
        Copy-Item (Join-Path $here "engine\$f") (Join-Path $target 'engine') -Force
    }
    Copy-Item (Join-Path $here 'licenses') $target -Recurse -Force
    Copy-Item (Join-Path $here 'LICENSE') (Join-Path $target 'LICENSE.txt') -Force
}

if (-not $Release) {
    # Local runnable folder. hosts.txt is user data: only seed it, never overwrite edits.
    $dist = Join-Path $here 'dist'
    Copy-App $dist
    $hosts = Join-Path $dist 'engine\hosts.txt'
    if (-not (Test-Path $hosts)) { Copy-Item (Join-Path $here 'engine\hosts.txt') $hosts }
    Write-Host "dist: $dist"
    return
}

# Release artifacts come from a clean staging folder, never from dist\
# (dist holds this machine's settings.ini, log.txt and edited hosts.txt).
$out = Join-Path $here 'out'
$stage = Join-Path $out 'stage'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
Copy-App $stage
Copy-Item (Join-Path $here 'engine\hosts.txt') (Join-Path $stage 'engine\hosts.txt')

$zip = Join-Path $out "GoodbyeDPI-Tray-$version-portable.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Write-Host "zip: $zip"

if (-not $Iscc) {
    $Iscc = @("${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe", "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
              "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
            Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw 'ISCC.exe not found; pass -Iscc <path> or set $env:ISCC' }
& $Iscc /Q "/DAppVersion=$version" "/DStageDir=$stage" (Join-Path $here 'installer\GdpiTray.iss')
if ($LASTEXITCODE -ne 0) { throw 'installer build failed' }

Get-ChildItem $out -File | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
} | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
Get-Content (Join-Path $out 'SHA256SUMS.txt')
