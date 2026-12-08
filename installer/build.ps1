# Gera o instalador do Ludo: installer\out\Ludo-Setup-<versão>.exe
#
#   powershell -ExecutionPolicy Bypass -File .\installer\build.ps1
#   powershell -ExecutionPolicy Bypass -File .\installer\build.ps1 -Version 1.2.0
#
# Precisa do .NET 10 SDK e do Inno Setup 6 (winget install JRSoftware.InnoSetup).

param([string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $root 'Ludo.csproj'

if (-not $Version) {
    $Version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$Version = $Version.TrimStart('v')
Write-Host "Ludo $Version"

$out = Join-Path $PSScriptRoot 'out'
$app = Join-Path $out 'app'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }

Write-Host 'Publicando (self-contained, win-x64)...'
dotnet publish $csproj -c Release -r win-x64 --self-contained true -o $app `
    -p:Version=$Version -p:DebugType=none -p:GenerateDocumentationFile=false -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou.' }

$iscc = @(
    $env:ISCC,
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install JRSoftware.InnoSetup' }

Write-Host 'Gerando o instalador...'
& $iscc /Q "/DAppVersion=$Version" "/DSourceDir=$app" (Join-Path $PSScriptRoot 'Ludo.iss')
if ($LASTEXITCODE -ne 0) { throw 'O Inno Setup falhou.' }

$setup = Join-Path $out "Ludo-Setup-$Version.exe"
Write-Host ("Pronto: {0} ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
