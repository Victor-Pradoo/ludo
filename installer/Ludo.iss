; Instalador do Ludo (Inno Setup 6).
; Gere com installer\build.ps1, que publica o app e chama o ISCC com a versão certa.
;
; - Instala só para o usuário atual, em %LOCALAPPDATA%\Programs\Ludo (sem pedir administrador).
; - Leva o .NET junto (self-contained): não é preciso instalar nada antes.
; - Desinstala por Configurações > Aplicativos > Aplicativos instalados > Ludo.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "out\app"
#endif

#define AppName "Ludo"
#define AppExe "Ludo.exe"
#define AppUrl "https://github.com/Victor-Pradoo/ludo"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{423E9F29-9C6C-4A04-A3BD-CCE7242CC4AF}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Victor-Pradoo
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=out
OutputBaseFilename=Ludo-Setup-{#AppVersion}
SetupIconFile=..\Assets\Ludo.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
pt.StartupTask=Iniciar o Ludo com o Windows (em segundo plano, abre com o botão Xbox ou PS)
en.StartupTask=Start Ludo with Windows (in the background, opens with the Xbox or PS button)
pt.DesktopTask=Criar um atalho na área de trabalho
en.DesktopTask=Create a desktop shortcut
pt.Extras=Opções:
en.Extras=Options:
pt.LaunchNow=Abrir o Ludo agora
en.LaunchNow=Open Ludo now
pt.RemoveData=Apagar também a sua biblioteca do Ludo (lista de jogos, capas baixadas e configurações)?%n%nOs jogos em si e a pasta Documentos\Ludo\Biblioteca não são apagados.
en.RemoveData=Also delete your Ludo library (game list, downloaded artwork and settings)?%n%nThe games themselves and the Documents\Ludo\Biblioteca folder are not deleted.
pt.NoWebView2=O Ludo precisa do Microsoft Edge WebView2 Runtime, que não foi encontrado neste PC.%n%nDepois de instalar o Ludo, baixe o WebView2 em:%nhttps://developer.microsoft.com/microsoft-edge/webview2/
en.NoWebView2=Ludo needs the Microsoft Edge WebView2 Runtime, which was not found on this PC.%n%nAfter installing Ludo, download WebView2 from:%nhttps://developer.microsoft.com/microsoft-edge/webview2/

[Tasks]
Name: "startup"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:Extras}"
Name: "desktopicon"; Description: "{cm:DesktopTask}"; GroupDescription: "{cm:Extras}"; Flags: unchecked

[InstallDelete]
; Restos de uma versão anterior (inclusive da instalação pelo instalar.ps1).
Type: filesandordirs; Name: "{app}\web"
Type: filesandordirs; Name: "{app}\runtimes"
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.pdb"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: startup

[UninstallDelete]
; Pastas que podem ter vindo de uma instalação anterior e que o desinstalador não conhece.
Type: filesandordirs; Name: "{app}\web"
Type: filesandordirs; Name: "{app}\runtimes"
Type: dirifempty; Name: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchNow}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CloseLudo();
var
  Code: Integer;
begin
  { O Ludo só se esconde ao fechar a janela; encerra o processo para poder trocar os arquivos. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

function HasWebView2(): Boolean;
var
  Version: String;
  Key: String;
begin
  Key := 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result :=
    (RegQueryStringValue(HKLM64, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0')) or
    (RegQueryStringValue(HKLM, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseLudo();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    { Se o usuário desmarcou "iniciar com o Windows", tira um registro antigo que tenha ficado. }
    if not WizardIsTaskSelected('startup') then
      RegDeleteValue(HKCU, '{#RunKey}', '{#AppName}');
    if not HasWebView2() and not WizardSilent() then
      MsgBox(CustomMessage('NoWebView2'), mbInformation, MB_OK);
  end;
end;

function InitializeUninstall(): Boolean;
begin
  CloseLudo();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { O próprio Ludo pode ter ligado "iniciar com o Windows" pelas configurações. }
    RegDeleteValue(HKCU, '{#RunKey}', '{#AppName}');
    { Cache da interface (WebView2): sempre sai. }
    DelTree(ExpandConstant('{localappdata}\Ludo'), True, True, True);
    if not UninstallSilent() then
      if MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ExpandConstant('{userappdata}\Ludo'), True, True, True);
  end;
end;
