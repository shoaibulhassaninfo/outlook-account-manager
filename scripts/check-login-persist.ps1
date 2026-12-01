# Login-persistence audit (v0.42 — the 13:25 + 13:30 live reports:
# Dashboard Open after a create + update shows the Microsoft Sign in
# page instead of the inbox, on v0.41 + Microsoft Edge). Two proven
# mechanisms, both pinned here:
#   (a) The extension path launched Firefox with "-profile <dir>" and
#       NO -no-remote — the same swallow the CDP path fixed in
#       0.14/0.15. A running foreign Firefox absorbed the launch into
#       the DEFAULT profile (sign-in saved there); the per-account
#       dir stayed empty, so a later Open asked to sign in again.
#       Fix: FirefoxProfileArgs — -no-remote when the profile is
#       free, plain -profile only when the tool's own Firefox
#       already holds this dir (IsProfileLockLive).
#   (b) "Stay signed in?" was answered NO (v0.25 order) — a
#       session-only cookie that dies on browser close. Pinned in
#       check-post-creation.ps1 (YES since v0.42), not here.
#   (c) A pre-open warning: a Dashboard/Manager Open on a profile
#       dir with no browser state at all says so BEFORE the browser
#       opens (info dialog, open still proceeds) instead of leaving
#       the user on a bare sign-in page. Pinned: ProfileHasSavedLogin
#       (markers at depth <= 2 + -px* siblings for the built-in
#       proxy env dir) + WarnIfNoSavedLogin at the three plain-open
#       call sites only (OpenBtn_Click, DashRowOpenBtn_Click,
#       MgrRowOpenBtn_Click — NOT creation / 2FA / Add-form opens).
# Stale-log guard: no "fresh temp profile" text may remain in
# CdpBrowserService (the temp path died in v0.41 Item G).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. BrowserService.FirefoxProfileArgs exists, probes
#     IsProfileLockLive, returns "-no-remote -profile" when free
#     and plain "-profile" only when live-locked.
#  2. Both Firefox launch sites (OpenAccount, OpenBrowserToUrl) use
#     FirefoxProfileArgs (no bare -profile launch left).
#  3. No "fresh temp profile" text in CdpBrowserService.cs.
#  4. ProfileHasSavedLogin exists (markers + -px* siblings) and
#     WarnIfNoSavedLogin is wired at the three plain-open sites.
#  5. i18n keys Msg_OpenNoSavedLogin + Title_NoSavedLogin exist x 4.
# Negative test: run with -Negative to verify the script FAILS when
# the FirefoxProfileArgs helper is removed.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$browserSvc = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/BrowserService.cs')
$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$mwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')

if ($Negative) {
  $browserSvc = $browserSvc.Replace('private static string FirefoxProfileArgs(string profile)', 'private static string FirefoxProfileArgsXXX(string profile)')
}

# 1. The helper: live-lock probe + -no-remote when free.
if (-not $browserSvc.Contains('private static string FirefoxProfileArgs(string profile)')) { $errors += 'Services/BrowserService.cs : FirefoxProfileArgs(profile) missing (v0.42: the extension path must not launch Firefox without -no-remote)' }
if (-not $browserSvc.Contains('CdpBrowserService.IsProfileLockLive(profile, out _)')) { $errors += 'Services/BrowserService.cs : FirefoxProfileArgs must probe IsProfileLockLive (v0.42: a live-locked own profile opens in the existing window)' }
if (-not $browserSvc.Contains('"-no-remote -profile')) { $errors += 'Services/BrowserService.cs : FirefoxProfileArgs must launch WITH -no-remote when the profile is free (v0.42: a foreign Firefox must not swallow the launch)' }

# 2. Both Firefox launch sites use the helper (no bare -profile
# switch arm left — the helper itself holds the only two -profile
# strings: live-locked plain and free -no-remote).
$uses = ([regex]::Matches($browserSvc, [regex]::Escape('FirefoxProfileArgs(profile)'))).Count
if ($uses -lt 2) { $errors += "Services/BrowserService.cs : FirefoxProfileArgs must be used by BOTH Firefox launch sites (OpenAccount + OpenBrowserToUrl; found $uses)" }
if ($browserSvc.Contains('"Firefox" => $"-profile')) { $errors += 'Services/BrowserService.cs : a bare -profile Firefox switch arm remains (v0.42: every Firefox launch goes through FirefoxProfileArgs)' }

# 3. No stale temp-profile log text.
if ($cdp.Contains('fresh temp profile')) { $errors += 'Services/CdpBrowserService.cs : stale "fresh temp profile" text remains (v0.42: the temp path died in v0.41 Item G — the text misleads diagnosis)' }

# 4. The pre-open warning wiring.
if (-not $browserSvc.Contains('public static bool ProfileHasSavedLogin(string profileDir)')) { $errors += 'Services/BrowserService.cs : ProfileHasSavedLogin(profileDir) missing (v0.42: the empty-profile pre-open check)' }
if (-not $browserSvc.Contains('"-px*"')) { $errors += 'Services/BrowserService.cs : ProfileHasSavedLogin must scan -px* siblings (v0.42: the built-in proxy env dir is <base>-px<hash>)' }
if (-not $mwcs.Contains('private void WarnIfNoSavedLogin(Account a)')) { $errors += 'MainWindow.xaml.cs : WarnIfNoSavedLogin(a) missing (v0.42: say so before the browser opens)' }
foreach ($site in @('OpenBtn_Click', 'DashRowOpenBtn_Click', 'MgrRowOpenBtn_Click')) {
  $at = $mwcs.IndexOf("void $site")
  if ($at -lt 0) { $errors += "MainWindow.xaml.cs : $site missing" }
  else {
    $body = $mwcs.Substring($at, [Math]::Min(600, $mwcs.Length - $at))
    if ($body.IndexOf('WarnIfNoSavedLogin(a)') -lt 0) { $errors += "MainWindow.xaml.cs : $site must call WarnIfNoSavedLogin(a) (v0.42: Dashboard/Manager Open only)" }
  }
}

# 5. The two new i18n keys exist in all four languages.
foreach ($k in @('Msg_OpenNoSavedLogin', 'Title_NoSavedLogin')) {
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing (v0.42: pre-open no-saved-login message)" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-login-persist NEGATIVE TEST FAILED: script passed without FirefoxProfileArgs'; exit 1 }
  Write-Host "check-login-persist negative test OK (script correctly fails without FirefoxProfileArgs: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-login-persist FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-login-persist OK (FirefoxProfileArgs -no-remote + live-lock branch on both launch sites, no stale temp-profile text, ProfileHasSavedLogin + WarnIfNoSavedLogin at the three plain-open sites, Msg_OpenNoSavedLogin + Title_NoSavedLogin x 4).'
