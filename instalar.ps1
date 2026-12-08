# Instala o Ludo em %LOCALAPPDATA%\Programs\Ludo, cria o atalho no Menu Iniciar
# e (com -IniciarComWindows) registra o Ludo para abrir em segundo plano junto com o Windows.
#
#   powershell -ExecutionPolicy Bypass -File .\instalar.ps1 -IniciarComWindows

param([switch]$IniciarComWindows)

$ErrorActionPreference = 'Stop'
$destino = Join-Path $env:LOCALAPPDATA 'Programs\Ludo'
$exe = Join-Path $destino 'Ludo.exe'

Get-Process Ludo -ErrorAction SilentlyContinue | Stop-Process -Force

Write-Host "Compilando e copiando para $destino ..."
dotnet publish "$PSScriptRoot\Ludo.csproj" -c Release -r win-x64 --self-contained false -o $destino -v q
if ($LASTEXITCODE -ne 0) { throw 'A compilação falhou.' }

$atalho = Join-Path ([Environment]::GetFolderPath('Programs')) 'Ludo.lnk'
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($atalho)
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $destino
$lnk.Description = 'Ludo: launcher de jogos'
$lnk.Save()
Write-Host "Atalho criado no Menu Iniciar."

if ($IniciarComWindows) {
    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Ludo' -Value "`"$exe`" --tray"
    Write-Host 'O Ludo vai iniciar com o Windows (em segundo plano).'
}

Start-Process $exe
Write-Host 'Pronto. Aperte o botão Xbox ou PS do controle para abrir o Ludo a qualquer momento.'
