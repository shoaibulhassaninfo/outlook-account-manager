; Outlook Account Manager - Inno Setup installer
; Version source of truth: VERSION file at repo root (0.06).
; scripts/check-version.ps1 fails the build if this AppVersion disagrees.
; Version scheme: 0.01, 0.02, 0.03... (+0.01 per update/feature) — the
; 0.05 bump: fonts/sidebar match the design + BrowserWindow rebuild + stable
; extension ID (one-click register) + bulk name/DOB auto-pick + full email +
; proxy fix with real-IP verification (see CHANGELOG).
#define MyAppName "Outlook Automation Tool"
#define MyAppShortName "Outlook AM"
#define MyAppVersion "0.43"
; Stable extension ID (v0.05): derived from the RSA public "key" in
; extension/manifest.json — must match NativeHostBridge.ExtensionId and
; the host exe's KnownExtensionId.
#define MyExtensionId "olehidhfohbflniiddcfibgjmebaikpn"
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
; v0.10 (Task 8): install/uninstall must never run while the app is
; open — the single-instance Mutex the app itself holds
; (SingleInstanceService.MutexName). If it exists, Inno shows the
; "close the app" prompt instead of deleting files under a running
; process. InitializeUninstall below already closes the app first, so
; in practice this check passes silently; it is the backstop for a
; stuck/renamed process.
AppMutex=Local\OutlookAccountManager-SingleInstance-v1
RestartApplications=no
WizardStyle=modern
OutputDir=..\out
OutputBaseFilename=OutlookAccountManager-Setup-{#MyAppVersion}
PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; v0.07 (Task 2): wipe the old extension folder BEFORE the new files are
; copied, so a stale extension (e.g. 0.05) can never survive an update.
; Without this, files removed from the extension in a newer version
; stayed on disk and Edge/Chrome kept loading the old code.
Type: filesandordirs; Name: "{app}\extension"

[UninstallDelete]
; v0.10 (Task 9): FULL cleanup on uninstall — no folder of the app is
; left behind. Everything the app writes at runtime lives under
; %LocalAppData%\OutlookAccountManager (accounts.db, settings.json,
; crash.log, startup.log, NativeHost manifests, native-host
; pending-fill, WebView2 Profiles incl. -px proxy variants) — one
; entry deletes them all. {app} is the install dir itself. The Temp
; entries cover the updater downloads, the updater helper .bat, the
; crash/startup log fallbacks and the Temp database fallback dir.
; NOTE: this deletes saved accounts/data — a reinstall starts empty
; (accounts must be added again). That is what was asked for.
; v0.15 (Shoaib, 2026-11-28): {userdocs}\Outlook Accounts IS deleted
; now — his explicit order: no folder of the app is left behind on
; uninstall ("koi bhi folder nahi bachna chahiye"). The exported files
; in Documents are deleted too — that is his decision, not a mistake.
; Only the app's own exact paths are listed here — never a broad or
; shared path.
Type: filesandordirs; Name: "{localappdata}\OutlookAccountManager"
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{userdocs}\Outlook Accounts"
Type: filesandordirs; Name: "{tmp}\OutlookAccountManager"
Type: files; Name: "{tmp}\OutlookAccountManager-Setup-*.exe"
Type: files; Name: "{tmp}\OAM-Update-*.bat"
Type: files; Name: "{tmp}\OutlookAccountManager-crash.log"
Type: files; Name: "{tmp}\OutlookAccountManager-startup.log"

[Files]
Source: "..\src\OutlookAccountManager\bin\Release\net8.0-windows\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Bundled .NET 8.0 Desktop Runtime installer: extracted to {tmp} on demand
; by PrepareToInstall (below) and deleted after the install finishes.
; It is NOT copied into the app folder.
Source: "{#DotNetRuntimeExe}"; DestDir: "{tmp}"; Flags: deleteafterinstall
; Native messaging host (Edge/Chrome extension bridge) — whole publish
; output (exe + dll + runtimeconfig), next to the main exe.
Source: "..\src\NativeHost\OutlookAccountManager.NativeHost\bin\Release\net8.0\publish\*"; DestDir: "{app}\NativeHost"; Flags: ignoreversion recursesubdirs createallsubdirs
; Host manifest template — installed then rewritten by [Code] below with
; the real installed exe path and the stable extension ID in
; allowed_origins (v0.05: no more empty origins / register-again step).
Source: "com.outlookaccountmanager.host.json"; DestDir: "{app}\NativeHost"; Flags: ignoreversion
; Firefox host manifest template (v0.06) — same host exe, Firefox format
; (allowed_extensions with the Gecko ID). Rewritten by [Code] below.
Source: "com.outlookaccountmanager.host.firefox.json"; DestDir: "{app}\NativeHost"; Flags: ignoreversion
; Firefox .xpi (v0.06) — built by scripts\build.ps1 into out\. Ships
; inside the app folder so the user can install it via about:debugging
; (temporary) / Developer Edition / AMO-signed later. Missing file must
; never fail the install (CI builds it, local builds may not).
Source: "..\out\OutlookAccountManager-Firefox-{#MyAppVersion}.xpi"; DestDir: "{app}\extension"; Flags: ignoreversion skipifsourcedoesntexist
; Browser extension (Edge/Chrome, MV3) — loaded unpacked from here.
Source: "..\extension\*"; DestDir: "{app}\extension"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; Native messaging host registration (Chrome + Edge). The manifest itself
; is rewritten with the real exe path by [Code] at the end of the install.
Root: HKCU; Subkey: "Software\Google\Chrome\NativeMessagingHosts\com.outlookaccountmanager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\NativeHost\com.outlookaccountmanager.host.json"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Edge\NativeMessagingHosts\com.outlookaccountmanager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\NativeHost\com.outlookaccountmanager.host.json"; Flags: uninsdeletekey
; Firefox (v0.06): points at the Firefox-format host manifest.
Root: HKCU; Subkey: "Software\Mozilla\NativeMessagingHosts\com.outlookaccountmanager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\NativeHost\com.outlookaccountmanager.host.firefox.json"; Flags: uninsdeletekey

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppShortName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
; Native host --register as a fallback after install (best effort — the
; [Registry] entries above already register it; a failure here must not
; fail the install, so it runs hidden and its exit code is ignored).
Filename: "{app}\NativeHost\OutlookAccountManager.NativeHost.exe"; Parameters: "--register --extension-id {#MyExtensionId}"; Flags: runhidden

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

// v0.10 (Task 8): close a running copy BEFORE uninstalling, so the app
// cannot stay open in the taskbar after uninstall (the files are
// deleted but the in-memory process lives on). The installer already
// taskkills in InitializeSetup; the uninstaller never did — that was
// the bug. The native host exe is killed too (it lives in
// {app}\NativeHost and must not hold its files). External browsers are
// NOT killed — they are the user's own processes, not the app's.
// WebView2 subprocesses (msedgewebview2.exe) are children of the app
// and exit when it dies; they are deliberately NOT killed by name
// (other apps use WebView2 too).
function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM OutlookAccountManager.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM OutlookAccountManager.NativeHost.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;

// Removes OUR extension-forcelist entry (value "1") from a Chrome/Edge
// policy key — only when the value starts with our extension ID, so
// another extension's forcelist entry is never touched. The key itself
// is deleted only when nothing is left in it.
procedure RemoveForcelistValue(const Key: String);
var
  Value: String;
  Names: TArrayOfString;
begin
  if RegQueryStringValue(HKCU, Key, '1', Value) then
  begin
    if Pos('{#MyExtensionId};', Value) = 1 then
    begin
      RegDeleteValue(HKCU, Key, '1');
      Log('Removed extension forcelist value: ' + Key);
    end;
  end;
  if RegGetValueNames(HKCU, Key, Names) then
  begin
    if GetArrayLength(Names) = 0 then
      RegDeleteKeyIncludingSubkeys(HKCU, Key);
  end;
end;

// v0.10 (Task 9): registry cleanup on uninstall. The native-host keys
// in [Registry] have uninsdeletekey (automatic); the
// ExtensionInstallForcelist policy values are written at RUNTIME by
// ExtensionPolicyService, so they need explicit removal here.
procedure CurUninstallStepChanged(CurStep: TUninstallStep);
begin
  if CurStep = usUninstall then
  begin
    RemoveForcelistValue('Software\Policies\Google\Chrome\ExtensionInstallForcelist');
    RemoveForcelistValue('Software\Policies\Microsoft\Edge\ExtensionInstallForcelist');
  end;
end;

// True when a .NET 8.x WindowsDesktop shared-framework folder exists
// under BasePath (e.g. 'C:\Program Files\dotnet\shared\...').
// (Declared before DotNetDesktopRuntimeInstalled, which calls it.)
function DesktopRuntimeFolderExists(const BasePath: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(BasePath + '\8.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') and ((FindRec.Attributes and 16) <> 0) then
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

// Writes the native-messaging host manifest with the REAL installed exe
// path (the template file installed by [Files] only has a placeholder).
// allowed_origins lists the STABLE extension ID (v0.05 — derived from
// the manifest "key", so the extension works right after install).
// Best effort: a failure is logged, never aborts the install.
procedure WriteNativeHostManifest();
var
  ManifestPath: String;
  ExePath: String;
  Json: String;
begin
  ManifestPath := ExpandConstant('{app}\NativeHost\com.outlookaccountmanager.host.json');
  ExePath := ExpandConstant('{app}\NativeHost\OutlookAccountManager.NativeHost.exe');
  // JSON needs backslashes escaped. StringChange returns Integer (the
  // replacement count) and edits ExePath in place via its var param,
  // so it must be called as a statement, NOT assigned to a String.
  StringChange(ExePath, '\', '\\');
  Json := '{' + #13#10 +
    '  "name": "com.outlookaccountmanager.host",' + #13#10 +
    '  "description": "Outlook Account Manager native messaging host",' + #13#10 +
    '  "path": "' + ExePath + '",' + #13#10 +
    '  "type": "stdio",' + #13#10 +
    '  "allowed_origins": ["chrome-extension://{#MyExtensionId}/"]' + #13#10 +
    '}';
  if SaveStringToFile(ManifestPath, Json, False) then
    Log('Native host manifest written: ' + ManifestPath)
  else
    Log('WARNING: could not write native host manifest: ' + ManifestPath);
end;

// Firefox host manifest (v0.06): same host exe, Firefox format
// (allowed_extensions with the Gecko ID instead of allowed_origins).
procedure WriteFirefoxHostManifest();
var
  ManifestPath: String;
  ExePath: String;
  Json: String;
begin
  ManifestPath := ExpandConstant('{app}\NativeHost\com.outlookaccountmanager.host.firefox.json');
  ExePath := ExpandConstant('{app}\NativeHost\OutlookAccountManager.NativeHost.exe');
  // JSON needs backslashes escaped. StringChange returns Integer (the
  // replacement count) and edits ExePath in place via its var param,
  // so it must be called as a statement, NOT assigned to a String.
  StringChange(ExePath, '\', '\\');
  Json := '{' + #13#10 +
    '  "name": "com.outlookaccountmanager.host",' + #13#10 +
    '  "description": "Outlook Account Manager native messaging host",' + #13#10 +
    '  "path": "' + ExePath + '",' + #13#10 +
    '  "type": "stdio",' + #13#10 +
    '  "allowed_extensions": ["outlook-am@shoaibazeez.com"]' + #13#10 +
    '}';
  if SaveStringToFile(ManifestPath, Json, False) then
    Log('Firefox host manifest written: ' + ManifestPath)
  else
    Log('WARNING: could not write Firefox host manifest: ' + ManifestPath);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    WriteNativeHostManifest();
    WriteFirefoxHostManifest();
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
