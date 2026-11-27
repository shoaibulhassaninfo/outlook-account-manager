; Outlook Account Manager - Inno Setup installer
; Version source of truth: VERSION file at repo root (1.1.0).
; scripts/check-version.ps1 fails the build if this AppVersion disagrees.
; Version scheme: 0.01, 0.02, 0.03... (+0.01 per update/feature) — the
; 0.01 bump lands in the next commit, after the workflow is updated.
#define MyAppName "Outlook Account Manager"
#define MyAppShortName "Outlook AM"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Shoaib Azeez"
#define MyAppExeName "OutlookAccountManager.exe"
; .NET 8.0 Desktop Runtime (x64), bundled INSIDE this installer so the user
; never has to download it separately. The exe is downloaded at build time
; by scripts/build.ps1 (hash-verified) into this folder — it is NOT committed
; to the repo (see .gitignore). ISCC fails if the file is missing.
#define DotNetRuntimeExe "windowsdesktop-runtime-8.0.34-win-x64.exe"
#define DotNetRuntimeSha256 "37aa8a02acc1973ddd7e3de993a02007ccef26b48fa35b09d087fa8ab4602795"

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
; Bundled .NET 8.0 Desktop Runtime installer: extracted to {tmp} on demand
; by PrepareToInstall (below) and deleted after the install finishes.
; It is NOT copied into the app folder.
Source: "{#DotNetRuntimeExe}"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppShortName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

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

// True when a .NET 8.x WindowsDesktop shared-framework folder exists
// under BasePath (e.g. 'C:\Program Files\dotnet\shared\...').
// (Declared before DotNetDesktopRuntimeInstalled, which calls it.)
function DesktopRuntimeFolderExists(const BasePath: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(BasePath + '\8.*', faDirectory, FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') and ((FindRec.Attributes and faDirectory) <> 0) then
        begin
          Log('Desktop runtime found on disk: ' + BasePath + '\' + FindRec.Name);
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

// True when any .NET 8.x WindowsDesktop runtime is installed.
// TWO checks — either one is enough:
//  (a) registry — where the x64 runtime normally registers its version, and
//  (b) the shared-framework folder on disk — because a runtime can exist
//      (the app itself runs on it) with NO registry entry at all, and a
//      registry-only check then wrongly reports "missing": the bundled
//      installer exits 1638 ("already installed") without registering
//      anything, the re-check still sees nothing, and setup aborts.
//      (Proven on CI run #12: built exe ran — impossible without the
//      runtime files — yet the registry key was NOT FOUND.)
function DotNetDesktopRuntimeInstalled(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetSubkeyNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Copy(Names[I], 1, 2) = '8.' then
      begin
        Log('Desktop runtime found in registry: ' + Names[I]);
        Result := True;
        Exit;
      end;
    end;
  end;
  if DesktopRuntimeFolderExists(ExpandConstant('{pf}\dotnet\shared\Microsoft.WindowsDesktop.App')) then
  begin
    Result := True;
    Exit;
  end;
  if DesktopRuntimeFolderExists(ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App')) then
  begin
    Result := True;
    Exit;
  end;
  if DesktopRuntimeFolderExists(ExpandConstant('{sd}\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App')) then
  begin
    Result := True;
    Exit;
  end;
end;

// Runs before any app file is installed. If the .NET 8.0 Desktop Runtime
// is missing, install the copy bundled inside this installer (silent,
// no restart). Returning a non-empty string aborts setup with that message,
// so the user never ends up with an app that cannot start.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  RuntimePath: String;
begin
  Result := '';
  NeedsRestart := False;
  if DotNetDesktopRuntimeInstalled() then
    Exit;
  ExtractTemporaryFile('{#DotNetRuntimeExe}');
  RuntimePath := ExpandConstant('{tmp}\{#DotNetRuntimeExe}');
  if not Exec(RuntimePath, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := '.NET 8.0 Desktop Runtime install shuru nahi ho saka. Is tool ko .NET 8.0 Desktop Runtime (x64) chahiye — Microsoft se "WindowsDesktop Runtime 8.0 (x64)" install karke dobara koshish karein.';
    Exit;
  end;
  // Log the bundled installer's exit code into the Inno log, so the exact
  // outcome is visible (run #12 never printed it: 1638 was only a guess).
  Log('Bundled .NET runtime installer exit code: ' + IntToStr(ResultCode));
  // 1638 = a version of this runtime is already installed. That IS
  // success — the runtime files are on disk (the installer itself says
  // so), even when no registry entry was ever written for them.
  if ResultCode = 1638 then
    Exit;
  // 0 = installed, 3010 = installed, restart required (not needed: the
  // runtime is usable by new processes right away). The DECIDING check
  // is detection (registry OR shared-framework folder): if the runtime
  // is detectable afterwards, the install did its job whatever the code was.
  if not DotNetDesktopRuntimeInstalled() then
  begin
    if (ResultCode = 0) or (ResultCode = 3010) then
      Result := '.NET 8.0 Desktop Runtime install hone ke baad bhi nahi mila. PC restart karke installer dobara chalaiye.'
    else
      Result := '.NET 8.0 Desktop Runtime install fail ho gaya (code ' + IntToStr(ResultCode) + '). Microsoft se "WindowsDesktop Runtime 8.0 (x64)" install karke dobara koshish karein.';
    Exit;
  end;
end;
