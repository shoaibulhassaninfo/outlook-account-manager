; Outlook Account Manager - Inno Setup installer
; Version source of truth: VERSION file at repo root (1.1.0).
; scripts/check-version.ps1 fails the build if this AppVersion disagrees.
#define MyAppName "Outlook Account Manager"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Shoaib Azeez"
#define MyAppExeName "OutlookAccountManager.exe"

[Setup]
AppId={{8F3A2C1D-4E5B-4A6C-9D7E-1A2B3C4D5E6F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\Outlook Account Manager
DefaultGroupName={#MyAppName}
LicenseFile=..\LICENSE.txt
SetupIconFile=..\src\OutlookAccountManager\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
WizardStyle=modern
OutputDir=..\out
OutputBaseFilename=OutlookAccountManager-Setup-{#MyAppVersion}
PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\src\OutlookAccountManager\bin\Release\net8.0-windows\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // Close a running copy before replacing files, so an in-place upgrade
  // never fails because the old app is locked.
  Exec('taskkill.exe', '/F /IM OutlookAccountManager.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;
