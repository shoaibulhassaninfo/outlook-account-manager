# License system gate (v0.20 — Shoaib, 2026-11-29: license-key
# activation + web dashboard, Supabase free tier, FORAN LOCK).
#
# Design: the app talks to Supabase ONLY through the three SECURITY
# DEFINER RPCs (activate_license / validate_license / heartbeat)
# with the publishable (anon) key. Direct table reads are BLOCKED by
# RLS (anon gets 401) and there is NO service_role key anywhere —
# a service_role key in the shipped app would bypass RLS for anyone
# who decompiles it. The activated KEY lives ONLY in Windows
# Credential Manager (target OutlookAccountManager:license). The
# hardware id is a SHA256 hash — raw identifiers never leave the
# machine. Launch validates online; offline trusts a cached
# activation < 7 days old only. No key = activation window FIRST and
# no tab/function works until activated (FORAN LOCK — his explicit
# decision, no grace, he gives keys manually).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. LicenseService.cs exists; ProjectUrl is the live Supabase URL;
#     AnonKey is present and is a publishable key (sb_publishable_).
#  2. No service_role key anywhere in src/ (any spelling) — the
#     publishable key is the ONLY Supabase credential in the app.
#  3. Only the three RPC names are called (activate_license /
#     validate_license / heartbeat); no direct table REST
#     (/rest/v1/licenses, /devices, /installs, /usage_daily).
#  4. Credential target OutlookAccountManager:license exists
#     (LicenseTarget + SaveLicense + ReadLicense) and is used by
#     LicenseService (SaveStored / ReadStored).
#  5. Activation window exists (Views/ActivationWindow.xaml + .cs)
#     with KeyBox + Activate button + StatusText; MainWindow validates
#     on Loaded (EnsureLicensedAsync), gates ShowPage and
#     NavBuiltin_Click while unlicensed, and shuts down when the
#     activation window is dismissed without a key.
#  6. HWID is a SHA256 hash (SHA256 in LicenseService); offline grace
#     is exactly 7 days (TimeSpan.FromDays(7) + IsCacheFresh).
#  7. Heartbeat: 5-minute timer + final beat on close (Closed
#     handler calls SendHeartbeatAsync); InstallId setting exists.
#  8. i18n: all 15 Lic_* keys exist in all 4 languages; key counts
#     equal across en/ur/bn/es (718 each for v0.20).
#  9. tests/LicenseTest runs green (dotnet run --project).
#
# Negative test: run with -Negative. It mutates in-memory copies (the
# AnonKey line removed, a service_role string injected, the English
# Lic_Title key removed) and expects the gate to catch every one
# (>= 3 errors). If the mutated copy passes, the gate is blind and
# the negative test itself FAILS (exit 1).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'

$licKeys = @('Lic_Title', 'Lic_Prompt', 'Lic_Activate', 'Lic_Invalid',
  'Lic_Revoked', 'Lic_Expired', 'Lic_LimitReached', 'Lic_Offline',
  'Lic_NotBound', 'Lic_Activating', 'Lic_StatusLabel', 'Lic_StatusActive',
  'Lic_StatusInactive', 'Lic_ChangeKey', 'Lic_CloseNote')

function Test-License([string]$svc, [string]$cred, [string]$models,
  [string]$xaml, [string]$cs, [string]$actXaml, [string]$actCs,
  [string]$allSrc, [hashtable]$dicts)
{
  $errors = @()

  # 1. Service + live project + publishable key.
  if ([string]::IsNullOrEmpty($svc)) { $errors += "Services/LicenseService.cs missing"; return $errors }
  if ($svc -notmatch 'ProjectUrl = "https://yqfkynhbwlxjslyetdpt\.supabase\.co"') {
    $errors += "LicenseService.cs : ProjectUrl must be the live Supabase project URL"
  }
  if ($svc -notmatch 'AnonKey = "sb_publishable_') {
    $errors += "LicenseService.cs : AnonKey must be the publishable (anon) key, never a service_role key"
  }

  # 2. No service_role key anywhere in the shipped source — checked
  # on COMMENT-STRIPPED code (the LicenseService header comments name
  # the ban; a comment must never trip this rule — 0.19 nav-ink lesson).
  $codeOnly = $allSrc -replace '(?m)^\s*//.*$', '' -replace '/\*[\s\S]*?\*/', '' -replace '<!--[\s\S]*?-->', ''
  foreach ($pat in 'service_role', 'serviceRole', 'service-role') {
    if ($codeOnly -match [regex]::Escape($pat)) {
      $errors += "src/ : '$pat' must never appear in the app source (it would bypass RLS for anyone who decompiles it)"
    }
  }

  # 3. RPCs only — no direct table REST.
  foreach ($rpc in 'activate_license', 'validate_license', 'heartbeat') {
    if ($svc -notmatch [regex]::Escape($rpc)) { $errors += "LicenseService.cs : RPC '$rpc' missing" }
  }
  foreach ($t in 'rest/v1/licenses', 'rest/v1/devices', 'rest/v1/installs', 'rest/v1/usage_daily') {
    if ($svc -match [regex]::Escape($t)) { $errors += "LicenseService.cs : direct table REST '$t' is blocked by RLS — use the RPCs only" }
  }

  # 4. Credential Manager target.
  if ($cred -notmatch 'LicenseTarget => Prefix \+ "license"') {
    $errors += "CredentialService.cs : LicenseTarget must be OutlookAccountManager:license"
  }
  if ($cred -notmatch 'SaveLicense\(string json\)') { $errors += "CredentialService.cs : SaveLicense missing" }
  if ($cred -notmatch 'ReadLicense\(\)') { $errors += "CredentialService.cs : ReadLicense missing" }
  if ($svc -notmatch 'CredentialService\.SaveLicense' -or $svc -notmatch 'CredentialService\.ReadLicense') {
    $errors += "LicenseService.cs : must store/read the key via CredentialService (never settings.json / DB / logs)"
  }

  # 5. Activation window + MainWindow gating.
  if ([string]::IsNullOrEmpty($actXaml)) { $errors += "Views/ActivationWindow.xaml missing" }
  else {
    if ($actXaml -notmatch 'x:Name="KeyBox"') { $errors += "ActivationWindow.xaml : KeyBox missing" }
    if ($actXaml -notmatch 'x:Name="ActivateBtn"') { $errors += "ActivationWindow.xaml : ActivateBtn missing" }
    if ($actXaml -notmatch 'x:Name="StatusText"') { $errors += "ActivationWindow.xaml : StatusText missing" }
  }
  if ([string]::IsNullOrEmpty($actCs)) { $errors += "Views/ActivationWindow.xaml.cs missing" }
  elseif ($actCs -notmatch 'ActivateAsync') { $errors += "ActivationWindow.xaml.cs : must call LicenseService.ActivateAsync" }
  if ($cs -notmatch 'EnsureLicensedAsync\(\)') { $errors += "MainWindow.xaml.cs : EnsureLicensedAsync missing" }
  if ($cs -notmatch 'Loaded \+= MainWindow_Loaded_License') { $errors += "MainWindow.xaml.cs : license check must run on Loaded (activation window needs a visible owner)" }
  if ($cs -notmatch 'if \(!_licenseActivated && _initialized\)') { $errors += "MainWindow.xaml.cs : ShowPage must gate on !_licenseActivated" }
  if ($cs -notmatch 'NavBuiltin_Click[\s\S]{0,400}?if \(!_licenseActivated && _initialized\)') {
    $errors += "MainWindow.xaml.cs : NavBuiltin_Click must gate on !_licenseActivated (built-in browser is a function too)"
  }
  if ($cs -notmatch 'Application\.Current\.Shutdown\(\)') { $errors += "MainWindow.xaml.cs : dismissing activation without a key must shut the app down (FORAN LOCK)" }

  # 6. HWID hash + 7-day offline grace.
  if ($svc -notmatch 'SHA256') { $errors += "LicenseService.cs : HWID must be a SHA256 hash (raw identifiers never leave the machine)" }
  if ($svc -notmatch 'TimeSpan\.FromDays\(7\)') { $errors += "LicenseService.cs : offline grace must be exactly 7 days" }
  if ($svc -notmatch 'IsCacheFresh') { $errors += "LicenseService.cs : IsCacheFresh missing" }

  # 7. Heartbeat: 5-minute timer + close flush + InstallId.
  if ($cs -notmatch '_heartbeatTimer = new\(\) \{ Interval = TimeSpan\.FromMinutes\(5\) \}') {
    $errors += "MainWindow.xaml.cs : heartbeat timer must tick every 5 minutes"
  }
  if ($cs -notmatch 'SendHeartbeatAsync') { $errors += "MainWindow.xaml.cs : SendHeartbeatAsync missing (timer + close flush)" }
  if ($models -notmatch 'public string InstallId \{ get; set; \} = ""') {
    $errors += "Models.cs : AppSettings.InstallId missing (heartbeat install guid)"
  }

  # 8. i18n: all Lic_* keys in all 4 languages, counts equal.
  $counts = @{}
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = $dicts[$lang]
    foreach ($k in $licKeys) {
      if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing" }
    }
    $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
  }
  if ($counts['en'] -ne $counts['ur'] -or $counts['en'] -ne $counts['bn'] -or $counts['en'] -ne $counts['es']) {
    $errors += "i18n counts differ: en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']) (must be equal)"
  }
  if ($counts['en'] -ne 718) { $errors += "i18n en count is $($counts['en']), expected 718 (703 + 15 Lic_* keys)" }

  return $errors
}

function Read-File([string]$p) { if (Test-Path $p) { return Get-Content -Raw $p } return '' }

$svcPath = Join-Path $src 'Services\LicenseService.cs'
$svc = Read-File $svcPath
$cred = Read-File (Join-Path $src 'Services\CredentialService.cs')
$models = Read-File (Join-Path $src 'Models\Models.cs')
$xaml = Read-File (Join-Path $src 'MainWindow.xaml')
$cs = Read-File (Join-Path $src 'MainWindow.xaml.cs')
$actXaml = Read-File (Join-Path $src 'Views\ActivationWindow.xaml')
$actCs = Read-File (Join-Path $src 'Views\ActivationWindow.xaml.cs')
$allSrc = (Get-ChildItem -Recurse -File $src -Include *.cs, *.xaml |
  Where-Object { $_.FullName -notmatch '[\\/]bin[\\/]' -and $_.FullName -notmatch '[\\/]obj[\\/]' } |
  ForEach-Object { Get-Content -Raw $_.FullName }) -join "`n"
$dicts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') { $dicts[$lang] = Get-Content -Raw (Join-Path $src "Strings\Strings.$lang.xaml") }

if ($Negative) {
  # Mutate IN-MEMORY copies and run the SAME checks — the gate must
  # catch every mutation (>= 3 errors). Disk is never touched.
  $negSvc = $svc -replace 'AnonKey = "sb_publishable_[^"]*"', 'AnonKey = ""'
  # Injected as CODE (a string literal), not a comment — rule 2
  # checks comment-stripped code, so a comment injection would be
  # stripped and the negative would prove nothing.
  $negAll = $allSrc + "`nvar leaked = `"service_role`";"
  $negDicts = @{}
  foreach ($lang in 'en', 'ur', 'bn', 'es') { $negDicts[$lang] = $dicts[$lang] }
  $negDicts['en'] = $dicts['en'] -replace '  <system:String x:Key="Lic_Title">[^<]*</system:String>\r?\n', ''
  $negErrors = Test-License $negSvc $cred $models $xaml $cs $actXaml $actCs $negAll $negDicts
  $caught = 0
  if ($negErrors -match 'AnonKey must be the publishable') { $caught++ }
  if ($negErrors -match "service_role") { $caught++ }
  if ($negErrors -match "key 'Lic_Title' missing") { $caught++ }
  if ($caught -ne 3) {
    Write-Host "check-license NEGATIVE FAILED: only $caught/3 mutations caught"
    $negErrors | ForEach-Object { Write-Host "  - $_" }
    exit 1
  }
  Write-Host "check-license NEGATIVE OK: all 3 mutations caught (AnonKey removal, service_role injection, Lic_Title removal)"
  exit 0
}

$errors = Test-License $svc $cred $models $xaml $cs $actXaml $actCs $allSrc $dicts

# 9. LicenseTest runs green (real service code, not a duplicate).
$testOut = & dotnet run --project (Join-Path $Root 'tests\LicenseTest\LicenseTest.csproj') -c Release 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { $errors += "tests/LicenseTest FAILED (see output above)`n$testOut" }
elseif ($testOut -notmatch 'LicenseTest OK') { $errors += "tests/LicenseTest did not report OK`n$testOut" }

if ($errors.Count -gt 0) {
  Write-Host "check-license FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-license OK (service + no service_role + RPC-only + CredMan target + activation gate + HWID hash + 7-day grace + heartbeat + i18n 718x4 + LicenseTest green)"
