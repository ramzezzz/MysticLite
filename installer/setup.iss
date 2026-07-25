; Инсталлятор MysticLite (Inno Setup 6)
; Версия передаётся из CI: ISCC /DAppVersion=1.0.N installer\setup.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{3A9F42D7-51B8-4E0C-9D26-8B1F4C2E7A55}
AppName=MysticLite
AppVersion={#AppVersion}
AppPublisher=ramzezzz
AppPublisherURL=https://github.com/ramzezzz/MysticLite
DefaultDirName={autopf}\MysticLite
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=MysticLite-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\MysticLite.exe

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\publish\MysticLite.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MysticLite"; Filename: "{app}\MysticLite.exe"

[Run]
Filename: "{app}\MysticLite.exe"; Description: "Запустить MysticLite"; Flags: nowait postinstall skipifsilent

[Code]
// Проверка наличия .NET Desktop Runtime 10
function IsDotNetInstalled(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{autopf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrCode: Integer;
begin
  Result := True;
  if not IsDotNetInstalled() then
  begin
    if MsgBox('Для работы MysticLite нужен .NET Desktop Runtime 10, он не найден.' + #13#10 +
              'Открыть страницу загрузки? (Установку можно продолжить и поставить его позже.)',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0', '', '', SW_SHOW, ewNoWait, ErrCode);
  end;
end;
