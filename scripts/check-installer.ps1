# Installer audit (v0.10, Tasks 8+9, part of the local-first gate).
# Catches the uninstall bugs at build time instead of on the user's PC:
#   Task 8 — uninstall left the app running in the taskbar (files were
#   deleted but the in-memory process lived on): the installer killed
#   the running app in InitializeSetup, the uninstaller never did.
#   Task 9 — uninstall left the app's folders behind: no
#   [UninstallDelete] entries existed for the runtime data.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. AppMutex is set in [Setup] and matches the app's single-instance
#     Mutex name (SingleInstanceService.MutexName) exactly.
#  2. CloseApplications=yes is set (Restart Manager closes apps using
#     files being replaced/deleted).
#  3. InitializeUninstall exists and force-closes the app exe AND the
#     native host exe (taskkill /F /IM ...); it does NOT kill external
#     browsers or msedgewebview2.exe (other apps use WebView2).
#  4. [UninstallDelete] deletes the app's own runtime data — the whole
#     %LocalAppData%\OutlookAccountManager folder (accounts.db,
#     settings.json, logs, NativeHost manifests, native-host pending
#     fill, WebView2 Profiles incl. -px variants) — plus {app} and the
#     Temp leftovers (updater downloads, helper .bat, log fallbacks,
#     Temp database fallback dir).
#  5. No UninstallDelete entry touches a broad/shared path: no bare
#     {localappdata}, no {pf}, no {win}, no bare {userdocs}. (v0.15:
#     {userdocs}\Outlook Accounts IS deleted now — the user's explicit
#     order 2026-11-28, "koi bhi folder nahi bachna chahiye" — so it
#     is no longer forbidden here; see Rule 8.)
#  6. Registry cleanup: CurUninstallStepChanged(usUninstall) removes the
#     runtime-written ExtensionInstallForcelist values — only OUR entry
#     (value "1" starting with our extension ID), never another
#     extension's entry; the key is deleted only when empty.
#  7. Pascal Script registry identifiers must exist in Inno Setup.
#     CI 2026-11-28 (run 46132900593, "Build installer"): ISCC aborted
#     with "Unknown identifier 'RegDeleteKey'" — Inno Setup Pascal
#     Script has NO RegDeleteKey at all; a key is deleted with
#     RegDeleteKeyIncludingSubkeys. Every Reg* call in the .iss is
#     checked against the documented Inno Setup function list, so a
#     typo'd or invented identifier fails the gate instead of CI.
#  8. (v0.15, Shoaib 2026-11-28) [UninstallDelete] deletes
#     {userdocs}\Outlook Accounts too — his explicit order: no folder
#     of the app is left behind on uninstall, "koi bhi folder nahi
#     bachna chahiye". The exported files in Documents are deleted
#     with it — that is his decision.
# NOTE: ISCC itself cannot run on this Linux machine — the CI build is
# the real proof that the .iss compiles. This script is the structural
# audit that runs in the local-first gate.
# Negative test: run with -Negative to verify the script FAILS on the
# old (v0.09) pattern — no AppMutex and no InitializeUninstall — and on
# the pre-v0.15 pattern (no Documents folder in [UninstallDelete]).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$iss = Get-Content -Raw (Join-Path $Root 'installer/OutlookAccountManager.iss')
$sis = Get-Content -Raw (Join-Path $src 'Services/SingleInstanceService.cs')

if ($Negative) {
  # Simulate the v0.09 .iss: no AppMutex, no InitializeUninstall.
  $iss = $iss -replace 'AppMutex=Local\\OutlookAccountManager-SingleInstance-v1', ''
  $iss = $iss -replace 'function InitializeUninstall\(\): Boolean;', 'function InitializeUninstall_REMOVED(): Boolean;'
  # Simulate the CI failure of 2026-11-28 (run 46132900593): the
  # invented identifier RegDeleteKey in place of the real
  # RegDeleteKeyIncludingSubkeys — rule 7 must catch it.
  $iss = $iss -replace 'RegDeleteKeyIncludingSubkeys', 'RegDeleteKey'
  # Simulate the pre-v0.15 pattern: no Documents folder in
  # [UninstallDelete] — rule 8 must catch it.
  $iss = $iss -replace '(?m)^Type: filesandordirs; Name: "\{userdocs\}\\Outlook Accounts"\r?$', ''
}

# 1. AppMutex matches the app's single-instance Mutex name exactly.
if ($iss -notmatch '(?m)^AppMutex=(.+?)\s*$') { $errors += ".iss: AppMutex missing from [Setup]" }
else {
  $issMutex = $Matches[1].Trim()
  if ($sis -notmatch [regex]::Escape($issMutex)) { $errors += ".iss: AppMutex '$issMutex' does not match SingleInstanceService.MutexName" }
}
# 2. CloseApplications=yes.
if ($iss -notmatch '(?m)^CloseApplications=yes\s*$') { $errors += ".iss: CloseApplications=yes missing from [Setup]" }
# 3. InitializeUninstall kills the app + the native host, nothing else by name.
if ($iss -notmatch 'function InitializeUninstall\(\): Boolean;') { $errors += ".iss: InitializeUninstall missing (uninstaller never closed the running app)" }
if ($iss -notmatch 'taskkill\.exe'', ''/F /IM OutlookAccountManager\.exe''') { $errors += ".iss: InitializeUninstall does not taskkill OutlookAccountManager.exe" }
if ($iss -notmatch 'taskkill\.exe'', ''/F /IM OutlookAccountManager\.NativeHost\.exe''') { $errors += ".iss: InitializeUninstall does not taskkill OutlookAccountManager.NativeHost.exe" }
if ($iss -match 'taskkill\.exe'', ''/F /IM (msedgewebview2|chrome|msedge|firefox)\.exe''') { $errors += ".iss: uninstaller kills a browser/WebView2 process by name (must not — other apps use them)" }
# 4. [UninstallDelete] covers the runtime data.
if ($iss -notmatch '(?s)\[UninstallDelete\].*?Type: filesandordirs; Name: "\{localappdata\}\\OutlookAccountManager"') { $errors += ".iss: [UninstallDelete] does not delete {localappdata}\OutlookAccountManager" }
if ($iss -notmatch '(?s)\[UninstallDelete\].*?Type: filesandordirs; Name: "\{app\}"') { $errors += ".iss: [UninstallDelete] does not delete {app}" }
if ($iss -notmatch '(?s)\[UninstallDelete\].*?OutlookAccountManager-Setup-\*\.exe') { $errors += ".iss: [UninstallDelete] does not delete the Temp updater downloads" }
if ($iss -notmatch '(?s)\[UninstallDelete\].*?OAM-Update-\*\.bat') { $errors += ".iss: [UninstallDelete] does not delete the Temp updater helper .bat files" }
if ($iss -notmatch '(?s)\[UninstallDelete\].*?\{tmp\}\\OutlookAccountManager"') { $errors += ".iss: [UninstallDelete] does not delete the Temp database fallback dir" }
# 5. No broad path in [UninstallDelete]. Only real entries count
# (Type: lines). (v0.15: {userdocs}\Outlook Accounts is deleted on
# purpose now — the user's explicit order — so it is NOT forbidden
# here; Rule 8 requires it.)
$udSection = ''
if ($iss -match '(?s)\[UninstallDelete\](.*?)(?:\r?\n\[|\z)') { $udSection = $Matches[1] }
if ($udSection -match 'Name: "\{localappdata\}"') { $errors += ".iss: [UninstallDelete] deletes bare {localappdata} (too broad)" }
if ($udSection -match 'Name: "\{(pf|win|userdocs|commonappdata)\}"') { $errors += ".iss: [UninstallDelete] deletes a broad/shared path ($($Matches[1]))" }
# 6. Registry cleanup for the runtime-written forcelist values.
if ($iss -notmatch 'CurUninstallStepChanged\(CurStep: TUninstallStep\)') { $errors += ".iss: CurUninstallStepChanged missing (forcelist registry cleanup)" }
if ($iss -notmatch 'RemoveForcelistValue\(') { $errors += ".iss: RemoveForcelistValue missing" }
if ($iss -notmatch "Pos\('\{#MyExtensionId\};', Value\) = 1") { $errors += ".iss: forcelist cleanup does not check the value starts with our extension ID (could delete another extension's entry)" }
if ($iss -notmatch 'Software\\Policies\\Google\\Chrome\\ExtensionInstallForcelist') { $errors += ".iss: Chrome forcelist key not cleaned on uninstall" }
if ($iss -notmatch 'Software\\Policies\\Microsoft\\Edge\\ExtensionInstallForcelist') { $errors += ".iss: Edge forcelist key not cleaned on uninstall" }
# 7. Every Reg* call must be a real Inno Setup Pascal Script function.
#    Comments are stripped first so prose never trips the check.
$regAllow = @('RegDeleteKeyIncludingSubkeys','RegDeleteValue','RegGetSubkeyNames','RegGetValueNames','RegKeyExists','RegQueryBinaryValue','RegQueryDWordValue','RegQueryMultiStringValue','RegQueryStringValue','RegValueExists','RegWriteBinaryValue','RegWriteDWordValue','RegWriteExpandStringValue','RegWriteMultiStringValue','RegWriteStringValue')
$codeOnly = ($iss -split "`n" | ForEach-Object { $_ -replace '//.*$', '' }) -join "`n"
$usedReg = [regex]::Matches($codeOnly, '\b(Reg[A-Za-z0-9_]+)\s*\(') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($fn in $usedReg) {
  if ($regAllow -notcontains $fn) { $errors += ".iss: unknown Pascal Script registry identifier '$fn' (ISCC aborts on unknown identifiers — e.g. RegDeleteKey does not exist; use RegDeleteKeyIncludingSubkeys to delete a key)" }
}
# 8. (v0.15) [UninstallDelete] deletes the Documents exports folder too.
if ($iss -notmatch '(?s)\[UninstallDelete\].*?Type: filesandordirs; Name: "\{userdocs\}\\Outlook Accounts"') { $errors += ".iss: [UninstallDelete] does not delete {userdocs}\Outlook Accounts (v0.15: no folder left behind on uninstall)" }

if ($errors.Count -gt 0) {
  Write-Host "check-installer FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-installer OK (AppMutex matches single-instance Mutex, uninstall closes the app, full cleanup incl. LocalAppData + Temp + Documents\Outlook Accounts (v0.15: no folder left behind), forcelist values removed only when ours, all Reg* identifiers are real Inno Setup functions)."
