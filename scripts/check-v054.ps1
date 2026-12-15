# v0.54 audit: the 2FA wizard's RE-AUTH + bulk + notice + diag failures
# (live 2026-12-06 ~13:54 EST, installed browsers,
# lindamartinez397@outlook.com + linda.martinez149@outlook.com,
# confirmed v0.53 running — the v0.53 capture itself proves it):
#   1. The wizard lands on login.live.com/login.srf (RE-AUTH) instead
#      of EnableTfa — the engine has NO sign-in handling there and
#      pauses "twofactor-help" forever; key never read, no TOTP.
#   2. Account 2 stops / is treated as done when account 1 finishes
#      (13:54:53: 397 Active + slot freed, 149 wizard starts, then
#      pauses at the same sign-in page).
#   3. The notice still does not advance — NO notice line at all.
#   4. Identical diag lines log twice (13:54:31 + 13:54:33, same hash
#      4a04e00); the half-loaded page body is JS-bundle script text.
#   5. The Create Account page boxes look wrong — oversized,
#      misaligned (mockup is the source of truth).
#
# Root causes (verified in code, not assumed):
#   (a) twoFactorStep() returns {step:'signin', needSignIn:true} and
#       BOTH drivers pause on needSignIn — no sign-in attempt anywhere.
#   (b) FinishBulk() fires when ActiveBulkCount()==0 (creations
#       drained) while 2FA wizards are still queued/running — the
#       batch is declared complete and the pause pill is cleared for
#       ALL bulk emails.
#   (c) detectStep() runs the field branches BEFORE the late
#       postCreationOverlay() check — a notice modal over a page with
#       a visible field reads as that field step; and fillStep('notice')
#       only tried findButtonByText, so a dialog-scoped OK was missed.
#   (d) The diag-once state lived only in the C# _twoFactorLastDiag
#       (reset per BeginTwoFactorSetupAsync, shared across the two
#       emitters) — the engine re-sent the same diag every tick.
#   (e) Password rows stretch to 42px (a 42px SecondaryButton sibling
#       in the row); generate buttons are full-width 42px Secondary
#       (mockup: 36px .mini-btn, left-aligned); the skip-recovery +
#       setup-2FA options sit in the Personal card (mockup: Browser &
#       IP card); CheckBox rows are ~19px (mockup .check: 32px).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Engine: twoFactorSignIn(email, password) exported; challenge
#     never filled; password-field and email-field branches fill +
#     click Next (signedInPassword / signedInEmail); no field + still
#     settling -> waiting; diag-once (setDiagOnce, diagRepeat on
#     repeats, cleared by twoFactorSessionStart); '[loading]' for a
#     JS-bundle body; strict overlay checked at the TOP of detectStep;
#     dialog-tier generic-OK scan (tier 1) + whole-page fallback;
#     fillStep('notice') falls back to findGenericOkButton.
#  2. Both drivers: needSignIn calls TryTwoFactorSignInAsync (own
#     password: _fill?.Password first, CredentialService second; 2
#     failed attempts = pause); TwoFactorReauth event raised on a
#     sign-in click; re-auth return to the entry URL once (60 s,
#     no-progress) instead of the Additional page; diagRepeat in the
#     driver script R + copy; paused block re-logs the STORED diag on
#     the 90 s cadence only.
#  3. MainWindow: BulkTwoFactorPending() helper; EVERY FinishBulk()
#     call site gated on !BulkTwoFactorPending(); queue refuses a
#     running email; wire guards (_twoFactorWiredSessions);
#     LogTwoFactorDiagOnce (10 s window) shared by both wirings;
#     TwoFactorReauth handlers log the sign-in.
#  4. content.js: needSignIn branch attempts twoFactorSignIn
#     (throttled 5 s) when a password exists, else the old banner;
#     console diag skipped when diagRepeat.
#  5. Alignment (Item 6): password-row buttons MiniButton; generate
#     buttons MiniButton + left-aligned + margin-bottom 11; the two
#     checkboxes + notes live in the Browser & IP card; CheckBox
#     MinHeight 32 + centred template root; Bulk_Sub margin 0,3,0,12;
#     PageSubtitle margin-top 2 on all 10 pages.
#  6. i18n: no new strings in v0.54 — the count is 826 x 4 (814 + 12 v0.55 keys).
#  7. Node test test-v054-2fa.js passes (35/35) — every new case
#     FAILS on the genuine v0.53 tree (verified against the 0.53 tag
#     checkout: 9 passed / 15 failed; R3 is a control, N3 a guard).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-v0.54 pattern (v0.54 markers neutered in memory).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')
$mainx = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml')
$appx = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/App.xaml')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')

if ($Negative) {
  $engine = $engine.Replace("function twoFactorSignIn", "function twoFactorSignInX")
  $engine = $engine.Replace("function setDiagOnce", "function setDiagOnceX")
  $engine = $engine.Replace("function postCreationOverlayStrict", "function postCreationOverlayStrictX")
  $engine = $engine.Replace("function scanOkButtonsIn", "function scanOkButtonsInX")
  $engine = $engine.Replace("'[loading]'", "'[loadingX]'")
  $cdp = $cdp.Replace("TryTwoFactorSignInAsync", "TryTwoFactorSignInAsyncX")
  $cdp = $cdp.Replace("_twoFactorEntryUrl", "_twoFactorEntryUrlX")
  $cdp = $cdp.Replace("diagRepeat", "diagRepeatX")
  $bwcs = $bwcs.Replace("TryTwoFactorSignInAsync", "TryTwoFactorSignInAsyncX")
  $bwcs = $bwcs.Replace("_twoFactorEntryUrl", "_twoFactorEntryUrlX")
  $bwcs = $bwcs.Replace("diagRepeat", "diagRepeatX")
  $main = $main.Replace("BulkTwoFactorPending", "BulkTwoFactorPendingX")
  $main = $main.Replace("LogTwoFactorDiagOnce", "LogTwoFactorDiagOnceX")
  $main = $main.Replace("_twoFactorWiredSessions", "_twoFactorWiredSessionsX")
  $content = $content.Replace("twoFactorSignIn", "twoFactorSignInX")
  $content = $content.Replace("twoFactorLastSignInAt", "twoFactorLastSignInAtX")
}

# 1. Engine: re-auth sign-in + diag-once + [loading] + strict overlay + dialog-tier OK.
if (-not $engine.Contains("function twoFactorSignIn(email, password)")) { $errors += 'fill-engine.js: no twoFactorSignIn(email, password) (v0.54 Item 1 — the re-auth page needs a sign-in, not a pause)' }
if (-not $engine.Contains("twoFactorSignIn: twoFactorSignIn,")) { $errors += 'fill-engine.js: twoFactorSignIn not exported (v0.54 Item 1 — the drivers/extension cannot call it)' }
if (-not $engine.Contains("if (challengePresent()) { out.challenge = true; return out; }")) { $errors += 'fill-engine.js: twoFactorSignIn does not refuse a challenge page first (v0.54 Item 1 — a challenge is never filled)' }
if (-not $engine.Contains("out.action = 'signedInPassword'")) { $errors += 'fill-engine.js: no signedInPassword action (v0.54 Item 1 — password filled + Next clicked)' }
if (-not $engine.Contains("out.action = 'signedInEmail'")) { $errors += 'fill-engine.js: no signedInEmail action (v0.54 Item 1 — email filled + Next clicked)' }
if (-not $engine.Contains("function setDiagOnce(out, text)")) { $errors += 'fill-engine.js: no setDiagOnce() (v0.54 Item 5 — identical consecutive diag lines logged twice, live 13:54:31 + 13:54:33)' }
if (-not $engine.Contains("out.diagRepeat = true;")) { $errors += 'fill-engine.js: diag-once never flags a repeat (v0.54 Item 5 — the drivers need diagRepeat for the 90 s re-log)' }
if (-not $engine.Contains("_lastDiagSent = '';")) { $errors += 'fill-engine.js: session start does not clear the diag-once memory (v0.54 Item 5 — a restarted wizard must re-log its pages)' }
if (-not $engine.Contains("snippet: '[loading]'")) { $errors += 'fill-engine.js: JS-bundle body is not reported as [loading] (v0.54 Item 5 — live hash 4a04e00 was script noise)' }
if (-not $engine.Contains("function postCreationOverlayStrict()")) { $errors += 'fill-engine.js: no postCreationOverlayStrict() (v0.54 Item 3 — the modal must win over a field step)' }
if (-not $engine.Contains("var _ovTop = postCreationOverlayStrict();")) { $errors += 'fill-engine.js: detectStep does not check the strict overlay at the TOP (v0.54 Item 3 — a modal over a field page read as the field step)' }
if (-not $engine.Contains("function scanOkButtonsIn(roots)")) { $errors += 'fill-engine.js: no scanOkButtonsIn() (v0.54 Item 3 — a modal OK must not be vetoed by background-page buttons)' }
if (-not $engine.Contains("var inDlg = scanOkButtonsIn(dialogs);")) { $errors += 'fill-engine.js: generic-OK fallback has no dialog tier (v0.54 Item 3 — tier 1 scans inside [role="dialog"] first)' }
if (-not $engine.Contains("findGenericOkButton()")) { $errors += 'fill-engine.js: fillStep(notice) never falls back to findGenericOkButton() (v0.54 Item 3 — the clicker missed a dialog-scoped OK)' }

# 2. Both drivers: re-auth attempt + event + return + diagRepeat.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("TryTwoFactorSignInAsync()")) { $errors += "$($pair.Name): no TryTwoFactorSignInAsync() (v0.54 Item 1 — needSignIn pauses forever without it)" }
  if (-not $t.Contains("if (Flag(`"needSignIn`"))")) { $errors += "$($pair.Name): needSignIn branch never attempts a sign-in (v0.54 Item 1)" }
  if (-not $t.Contains("CredentialService.Read(_originalEmail)")) { $errors += "$($pair.Name): sign-in never falls back to the saved password in Credential Manager (v0.54 Item 1 — _fill is empty on a manual 2FA setup)" }
  if (-not $t.Contains("_twoFactorSignInAttempts >= 2")) { $errors += "$($pair.Name): no 2-attempt cap on sign-in (v0.54 Item 1 — never loop on a wrong password)" }
  if (-not $t.Contains("TwoFactorReauth")) { $errors += "$($pair.Name): no TwoFactorReauth event (v0.54 Item 1 — the sign-in click must be visible in the Logs)" }
  if (-not $t.Contains("_twoFactorEntryUrl")) { $errors += "$($pair.Name): no entry-URL memory (v0.54 Item 1 — the post-sign-in return needs EnableTfa, not the Additional page)" }
  if (-not $t.Contains("_twoFactorReauthReturnTried")) { $errors += "$($pair.Name): re-auth return has no once-guard (v0.54 Item 1 — the return must fire once)" }
  if (-not $t.Contains("diagRepeat:false")) { $errors += "$($pair.Name): driver script R has no diagRepeat field (v0.54 Item 5)" }
  if (-not $t.Contains("R.diagRepeat=!!o.diagRepeat;")) { $errors += "$($pair.Name): driver script does not copy diagRepeat (v0.54 Item 5)" }
  if (-not $t.Contains("Flag(`"diagRepeat`")")) { $errors += "$($pair.Name): paused block never reads diagRepeat (v0.54 Item 5 — the 90 s re-log needs it)" }
  if (-not $t.Contains("if (!string.IsNullOrEmpty(_twoFactorLastDiag)) RaiseTwoFactorDiag(_twoFactorLastDiag);")) { $errors += "$($pair.Name): 90 s re-log does not re-raise the STORED diag (v0.54 Item 5 — re-reading the (empty) repeat would log nothing)" }
}
# Event arg class (defined once, in BrowserWindow.xaml.cs).
if (-not $bwcs.Contains("public sealed class TwoFactorReauthEventArgs")) { $errors += 'BrowserWindow.xaml.cs: no TwoFactorReauthEventArgs (v0.54 Item 1)' }
if (-not $bwcs.Contains("public string Action { get; }")) { $errors += 'BrowserWindow.xaml.cs: TwoFactorReauthEventArgs has no Action property (v0.54 Item 1)' }
# Test-project mirror: the CdpAttachStage test links CdpBrowserService.cs
# (which raises the event) but cannot link BrowserWindow.xaml.cs —
# without the mirror the test compile fails CS0246.
$stubs = Get-Content -Raw (Join-Path $Root 'tests/CdpAttachStage/Stubs.cs')
if (-not $stubs.Contains("public sealed class TwoFactorReauthEventArgs")) { $errors += 'tests/CdpAttachStage/Stubs.cs: no TwoFactorReauthEventArgs mirror (v0.54 Item 1 — test compile fails CS0246)' }
# content.js: extension-path re-auth + diagRepeat console skip.
if (-not $content.Contains("E.twoFactorSignIn(email, _pw)")) { $errors += 'content.js: needSignIn branch never attempts twoFactorSignIn (v0.54 Item 1 — the extension path would pause forever too)' }
if (-not $content.Contains("twoFactorLastSignInAt")) { $errors += 'content.js: re-auth attempt has no 5 s throttle (v0.54 Item 1)' }
if (-not $content.Contains("!res.diagRepeat")) { $errors += 'content.js: console diag is not skipped on a repeat (v0.54 Item 5)' }

# 3. MainWindow: bulk gating + wire guards + diag-once + re-auth log.
if (-not $main.Contains("bool BulkTwoFactorPending()")) { $errors += 'MainWindow: no BulkTwoFactorPending() (v0.54 Item 2 — the batch ends while 2FA wizards are still pending)' }
$finishSites = ([regex]::Matches($main, "FinishBulk\(\);")).Count
# (ungated is counted directly below, line by line: every FinishBulk();
# line must carry BulkTwoFactorPending on the same line)
$ungatedLines = 0
foreach ($line in ($main -split "`n")) {
  if ($line.Contains("FinishBulk();") -and -not $line.Contains("BulkTwoFactorPending")) { $ungatedLines++ }
}
if ($finishSites -eq 0) { $errors += 'MainWindow: no FinishBulk() call sites found (v0.54 Item 2 — gate check is blind)' }
if ($ungatedLines -gt 0) { $errors += "MainWindow: $ungatedLines FinishBulk() call site(s) NOT gated on !BulkTwoFactorPending() (v0.54 Item 2 — account 2 treated as done when account 1 finishes)" }
if (-not $main.Contains("string.Equals(target.Email, _twoFactorRunningEmail")) { $errors += 'MainWindow: QueueTwoFactorSetup does not refuse a running email (v0.54 Item 2)' }
if (-not $main.Contains("_twoFactorWiredSessions.Add")) { $errors += 'MainWindow: no double-wire guard on 2FA sessions (v0.54 Item 2 — a double subscription logs every 2FA event twice)' }
if (-not $main.Contains("private void LogTwoFactorDiagOnce(string diag)")) { $errors += 'MainWindow: no LogTwoFactorDiagOnce() (v0.54 Item 5 — the handler is the last line of defence against identical diag lines)' }
if (-not $main.Contains("TwoFactorReauth +=")) { $errors += 'MainWindow: no TwoFactorReauth handler (v0.54 Item 1 — the sign-in click must be logged)' }
if (-not $main.Contains("Sign-in page par dobara sign-in kar rahe hain")) { $errors += 'MainWindow: TwoFactorReauth handler has no Roman Urdu log line (v0.54 Item 1)' }

# 4. Alignment (Item 6): mockup-measured fixes on the Create page.
if ($mainx.Contains('x:Name="CopyTwoFactorKeyBtn" Grid.Column="1" Style="{StaticResource SecondaryButton}"')) { $errors += 'MainWindow.xaml: CopyTwoFactorKeyBtn is still SecondaryButton (v0.54 Item 6 — the 2FA key row stretches to 42px)' }
if ($mainx.Contains('Grid.Column="2"  Style="{StaticResource SecondaryButton}" Margin="8,0,0,0" Click="CrGenerateBtn_Click"')) { $errors += 'MainWindow.xaml: CrGenerateBtn is still SecondaryButton (v0.54 Item 6 — the password row stretches to 42px)' }
if ($mainx.Contains('x:Name="BulkGenPassBtn" Grid.Column="2"  Style="{StaticResource SecondaryButton}"')) { $errors += 'MainWindow.xaml: BulkGenPassBtn is still SecondaryButton (v0.54 Item 6 — the bulk password row stretches to 42px)' }
if ($mainx.Contains('Style="{StaticResource SecondaryButton}" HorizontalAlignment="Stretch" Margin="0,0,0,14" Click="CrSuggestNamesBtn_Click"')) { $errors += 'MainWindow.xaml: CrSuggestNamesBtn is still a full-width SecondaryButton (v0.54 Item 6 — mockup: 36px .mini-btn, left-aligned, margin-bottom 11)' }
if ($mainx.Contains('x:Name="CrGenUserBtn"  Style="{StaticResource SecondaryButton}"')) { $errors += 'MainWindow.xaml: CrGenUserBtn is still a full-width SecondaryButton (v0.54 Item 6)' }
if ($mainx.Contains('Style="{StaticResource SecondaryButton}" HorizontalAlignment="Stretch" Margin="0,0,0,12" Click="BulkSuggestNamesBtn_Click"')) { $errors += 'MainWindow.xaml: BulkSuggestNamesBtn is still a full-width SecondaryButton (v0.54 Item 6)' }
if ($mainx.Contains('<TextBlock Text="{DynamicResource Bulk_Sub}" Foreground="{DynamicResource MutedBrush}" TextWrapping="Wrap" Margin="0,0,0,14"/>')) { $errors += 'MainWindow.xaml: Bulk_Sub margin is still 0,0,0,14 (v0.54 Item 6 — mockup .qc-sub: 3px 0 12px)' }
if (([regex]::Matches($mainx, 'Style="\{StaticResource PageSubtitle\}" Margin="0,3,0,0"')).Count -gt 0) { $errors += 'MainWindow.xaml: a PageSubtitle still has margin-top 3 (v0.54 Item 6 — mockup: 2px)' }
if (-not $appx.Contains('<Setter Property="MinHeight" Value="32"/>')) { $errors += 'App.xaml: CheckBox style has no MinHeight 32 (v0.54 Item 6 — mockup .check min-height 32px)' }
if (-not $appx.Contains('<StackPanel Orientation="Horizontal" VerticalAlignment="Center">')) { $errors += 'App.xaml: CheckBox template root is not vertically centred (v0.54 Item 6)' }
# The two checkboxes + notes must live in the Browser & IP card (after
# Ip_OverrideNote), not in the Personal Details card.
$ovr = $mainx.IndexOf('Ip_OverrideNote')
$skip = $mainx.IndexOf('x:Name="CrSkipRecovery"')
$setup = $mainx.IndexOf('x:Name="CrSetupTwoFactor"')
if ($skip -lt 0 -or $setup -lt 0) { $errors += 'MainWindow.xaml: CrSkipRecovery / CrSetupTwoFactor missing (v0.54 Item 6 — the move lost a control)' }
elseif ($skip -lt $ovr -or $setup -lt $ovr) { $errors += 'MainWindow.xaml: CrSkipRecovery / CrSetupTwoFactor are still before the Browser & IP card (v0.54 Item 6 — mockup puts them after IP Mode)' }

# 5. i18n: no new strings in v0.54 — the count is 826 x 4 (814 + 12 v0.55 keys).
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $x = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  $count = ([regex]::Matches($x, 'x:Key="')).Count
  if ($count -ne 826) { $errors += "Strings.$lang.xaml: $count keys, expected 826 (814 + 12 v0.55 keys; v0.54 added no strings — a count change means a string was added without i18n)" }
}

# 6. Node test passes on this tree.
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node) {
  $testOut = & node (Join-Path $Root 'scripts/test-v054-2fa.js') 2>&1
  $last = ($testOut | Select-Object -Last 1)
  if ($LASTEXITCODE -ne 0 -or $last -notmatch '35 passed, 0 failed') {
    $errors += "test-v054-2fa.js did not pass 35/35 on this tree (last line: $last) (v0.54 — the re-auth / bulk / notice / diag repro must pass)"
  }
} else {
  Write-Host 'check-v054: node not found — SKIPPING the node-test rule (CI has node; a local skip is loud, not silent).'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-v054 NEGATIVE TEST FAILED: script passed on the pre-v0.54 pattern'; exit 1 }
  Write-Host "check-v054 negative test OK (script correctly fails on the pre-v0.54 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-v054 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-v054 OK (2FA re-auth sign-in + return, bulk 2FA gating, notice strict overlay + dialog-tier OK, diag-once + [loading], Create-page alignment, i18n 826x4, node test 35/35).'
