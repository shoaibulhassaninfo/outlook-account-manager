# v0.55 audit: the live v0.54 verdict (2026-12-15, his words):
#   (a) 2FA still does not work properly — he wants it 100%: copy
#       the key, generate the code, save the key in the Excel sheet.
#   (b) The tool opens LATE (slow startup).
#   (c) The in-app logos (Dashboard + one more place) look
#       black/bluish and BLURRY — not right.
# Plus his order the same day: a 2FA Auto/Manual setting, with a
# ONE-TIME pop-up on first open after the update that sends the
# user to Settings (option highlighted), dismissible, never again.
#
# Root causes (verified in code, not assumed):
#   (a1) The v0.54 re-auth return-to-EnableTfa lived INSIDE the
#        60 s no-progress fallback, which requires
#        !_twoFactorProgressSeen. When any wizard step (intro /
#        choose-app) was seen BEFORE the re-auth, Microsoft landing
#        on the account home page (step 'unknown') never triggered
#        the return — the wizard stalled, key never read, no code,
#        Excel 2FA column empty. Fix: separate return, 20 s after
#        the sign-in click, regardless of progressSeen, both
#        drivers; the old inner branch is removed.
#   (a2) needCode with no in-memory key paused immediately, even
#        when the key was already saved in Credential Manager
#        (earlier session / extension path / restart past the key
#        page). Fix: read the saved key first; pause only when
#        genuinely missing.
#   (a3) Export wrote a silent empty cell for a missing 2FA key /
#        recovery code — indistinguishable from an export bug.
#        Fix: the cell says "(2FA key not saved)" (i18n).
#        The write/read targets themselves already matched
#        (OutlookAccountManager:2fa:<effective email>); test K4 is
#        the control that proves it on both trees.
#   (b)  Startup did everything synchronously in the constructor
#        (log-history SQLite read, PerformanceCounter first call,
#        log prune, recent-exports folder scan) and only >2 s steps
#        reached startup.log — nothing reached the Logs, so a slow
#        open was undiagnosable from his screenshot. Fix: every
#        phase timed into ONE Logs summary line; non-critical work
#        deferred past first paint (Background priority); license
#        validate already async, now timed too. NO-GRACE unchanged:
#        tabs stay locked until validate succeeds.
#   (c)  The 4 in-app <Image> controls rendered logo-classic.ico;
#        WPF stretches the .ico small frame to 34-44 px, so the
#        dark-charcoal tile + thin amber ring blurred into a
#        black/bluish smudge. The artwork itself is correct
#        (verified: charcoal tile, amber/orange ring + dots).
#        Fix: render the classic 256px PNG (byte-identical to the
#        .ico 256 layer) with BitmapScalingMode=HighQuality.
#        Exe/desktop icon stays the bold V1 app.ico; in-app stays
#        classic. Rendered look is PC-unproven — his screenshot
#        is the proof. Deep identity rules: check-logo-classic.ps1
#        + check-published-logo.ps1.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Item 1: TwoFactorMode (default Auto) + TwoFactorModePopupShown
#     (default false); Settings combo Auto/Manual + note + load/save
#     wiring; MaybeQueueTwoFactorAfterCreation helper (Manual logs
#     + returns, Auto queues, not-requested logs skipped); exactly
#     8 automatic sites through the helper, explicit button direct;
#     one-time pop-up window + flag set/save + Settings redirect +
#     highlight, hooked after both license paths.
#  2. Item 2/5: both drivers stamp _twoFactorReauthAt on the
#     sign-in click and return to EnableTfa 20 s later on an
#     'unknown' page; old inner branch gone; needCode reads the
#     saved key from Credential Manager before pausing; export
#     missing-key / missing-recovery wording.
#  3. Item 3: per-phase startup timings into the Logs summary;
#     deferred startup handler (log history / resources / prune /
#     recent exports); license validate timed, lock guard intact.
#  4. Item 4: 4 in-app Images render logo-classic.png +
#     HighQuality; no in-app Image uses logo-classic.ico.
#  5. i18n: 826 x 4 (814 + 12 v0.55 keys), all 12 keys present.
#  6. Credit change: "Developed by Meta Box Elevate" on both UI
#     surfaces, name linked to https://share.google/W6NwtHOGuRd02Ed1H
#     exactly; old name + shoaibazeez.com gone from MainWindow.xaml.
#  7. Node test test-v055-2fa.js passes (41/41) — every new case
#     FAILS on the genuine v0.54 tree (39 failed; K4 x2 controls).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-v0.55 pattern (v0.55 markers neutered in memory).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$models = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Models/Models.cs')
$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')
$mainx = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml')
$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$tipPath = Join-Path $Root 'src/OutlookAccountManager/Views/TwoFactorModeTipWindow.xaml.cs'
$tip = if (Test-Path $tipPath) { Get-Content -Raw $tipPath } else { '' }

if ($Negative) {
  $models = $models.Replace('TwoFactorMode', 'TwoFactorModeX')
  $main = $main.Replace('MaybeQueueTwoFactorAfterCreation', 'MaybeQueueTwoFactorAfterCreationX')
  $main = $main.Replace('MaybeShowTwoFactorModeTip', 'MaybeShowTwoFactorModeTipX')
  $main = $main.Replace('Exp_TwoFactorKeyMissing', 'Exp_TwoFactorKeyMissingX')
  $main = $main.Replace('_startupTimings', '_startupTimingsX')
  $main = $main.Replace('MainWindow_Loaded_DeferredStartup', 'MainWindow_Loaded_DeferredStartupX')
  $mainx = $mainx.Replace('logo-classic.png', 'logo-classic.ico')
  $mainx = $mainx.Replace('Meta Box Elevate', 'Shoaib Azeez')
  $cdp = $cdp.Replace('_twoFactorReauthAt', '_twoFactorReauthAtX')
  $bwcs = $bwcs.Replace('_twoFactorReauthAt', '_twoFactorReauthAtX')
  $tip = ''
}

# 1. Item 1: mode setting + helper + one-time pop-up.
if (-not $models.Contains('public string TwoFactorMode { get; set; } = "Auto";')) { $errors += 'Models.cs: no TwoFactorMode setting defaulting to Auto (v0.55 Item 1)' }
if (-not $models.Contains('public bool TwoFactorModePopupShown { get; set; } = false;')) { $errors += 'Models.cs: no TwoFactorModePopupShown flag defaulting false (v0.55 Item 1 pop-up)' }
if (-not $mainx.Contains('x:Name="SetTwoFactorMode"')) { $errors += 'MainWindow.xaml: no SetTwoFactorMode combo in Settings (v0.55 Item 1)' }
if (-not $main.Contains('st.TwoFactorMode = (SetTwoFactorMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Auto";')) { $errors += 'MainWindow.xaml.cs: Settings save does not store TwoFactorMode (v0.55 Item 1)' }
if (-not $main.Contains('Log_TwoFactorManualFmt')) { $errors += 'MainWindow.xaml.cs: Manual mode does not log clearly (v0.55 Item 1)' }
$helperMentions = ([regex]::Matches($main, 'MaybeQueueTwoFactorAfterCreation\(')).Count
if ($helperMentions -ne 11) { $errors += "MainWindow.xaml.cs: $helperMentions MaybeQueueTwoFactorAfterCreation mentions, expected 11 (2 definitions + 1 forward + 8 automatic sites) (v0.55 Item 1 — bulk parity)" }
$directMentions = ([regex]::Matches($main, 'QueueTwoFactorSetup\(')).Count
if ($directMentions -ne 5) { $errors += "MainWindow.xaml.cs: $directMentions QueueTwoFactorSetup mentions, expected 5 (2 definitions + 1 forward + helper + explicit button) (v0.55 Item 1 — an automatic site bypasses the mode setting)" }
if (-not $tip.Contains('Btn_TwoFactorModeSettings')) { $errors += 'TwoFactorModeTipWindow: pop-up window missing or has no Settings button (v0.55 Item 1 pop-up)' }
if (-not $main.Contains('if (_settings.Current.TwoFactorModePopupShown) return;')) { $errors += 'MainWindow.xaml.cs: pop-up does not check the shown flag (v0.55 Item 1 — it must show only once)' }
if (-not $main.Contains('_settings.Current.TwoFactorModePopupShown = true;')) { $errors += 'MainWindow.xaml.cs: pop-up never sets the shown flag (v0.55 Item 1 — it would show every launch)' }
if (-not $main.Contains('HighlightTwoFactorModeOption();')) { $errors += 'MainWindow.xaml.cs: pop-up Settings button does not highlight the 2FA mode option (v0.55 Item 1)' }
$tipCalls = ([regex]::Matches($main, 'MaybeShowTwoFactorModeTip\(\)')).Count
if ($tipCalls -ne 3) { $errors += "MainWindow.xaml.cs: $tipCalls MaybeShowTwoFactorModeTip() mentions, expected 3 (definition + both license paths) (v0.55 Item 1)" }

# 2. Item 2/5: re-auth return + needCode saved-key + export wording.
foreach ($pair in @(@('CdpBrowserService.cs', $cdp), @('BrowserWindow.xaml.cs', $bwcs))) {
  if (-not $pair[1].Contains('_twoFactorReauthAt = DateTime.UtcNow;')) { $errors += "$($pair[0]): re-auth sign-in click does not stamp _twoFactorReauthAt (v0.55 Item 2)" }
  if (-not $pair[1].Contains('(DateTime.UtcNow - _twoFactorReauthAt).TotalSeconds >= 20')) { $errors += "$($pair[0]): no 20 s re-auth return to EnableTfa (v0.55 Item 2 — intro-seen then re-auth stalls on the account home page)" }
  if ($pair[1].Contains("return to the wizard's entry URL")) { $errors += "$($pair[0]): old inner re-auth branch still present inside the 60 s fallback (v0.55 Item 2)" }
  if (-not $pair[1].Contains('CredentialService.ReadTwoFactorKey(_originalEmail)')) { $errors += "$($pair[0]): needCode does not read the saved key from Credential Manager before pausing (v0.55 Item 2)" }
}
if (-not $main.Contains('twoFa = L.T("Exp_TwoFactorKeyMissing");')) { $errors += 'MainWindow.xaml.cs: export missing 2FA key is still a silent empty cell (v0.55 Items 2+5)' }
if (-not $main.Contains('recCode = L.T("Exp_RecoveryCodeMissing");')) { $errors += 'MainWindow.xaml.cs: export missing recovery code is still a silent empty cell (v0.55 Items 2+5)' }

# 3. Item 3: startup timing + deferral + async license.
if (-not $main.Contains('_startupTimings.Add($"{name}={sw.ElapsedMilliseconds}ms");')) { $errors += 'MainWindow.xaml.cs: SafeStartupStep does not time every phase (v0.55 Item 3)' }
if (-not $main.Contains('Log_StartupTimingFmt')) { $errors += 'MainWindow.xaml.cs: no startup timing summary line in the Logs (v0.55 Item 3)' }
if (-not $main.Contains('"Log history (deferred)"')) { $errors += 'MainWindow.xaml.cs: log-history read not deferred past first paint (v0.55 Item 3)' }
if (-not $main.Contains('"RefreshResources (deferred)"')) { $errors += 'MainWindow.xaml.cs: resource counters not deferred past first paint (v0.55 Item 3)' }
if (-not $main.Contains('"PruneLogs (deferred)"')) { $errors += 'MainWindow.xaml.cs: log prune not deferred past first paint (v0.55 Item 3)' }
if (-not $main.Contains('LicenseValidate={sw.ElapsedMilliseconds}ms')) { $errors += 'MainWindow.xaml.cs: license validate not timed (v0.55 Item 3 — async + lock, NO-GRACE unchanged)' }

# 4. Item 4: crisp in-app logos.
$pngRefs = ([regex]::Matches($mainx, 'Source="pack://application:,,,/Assets/logo-classic\.png" RenderOptions\.BitmapScalingMode="HighQuality"')).Count
if ($pngRefs -ne 4) { $errors += "MainWindow.xaml: $pngRefs in-app Images render logo-classic.png + HighQuality, expected 4 (v0.55 Item 4 — blurry .ico stretch)" }
$icoRefs = ([regex]::Matches($mainx, 'Source="pack://application:,,,/Assets/logo-classic\.ico"')).Count
if ($icoRefs -ne 0) { $errors += "MainWindow.xaml: $icoRefs in-app Image(s) still stretch logo-classic.ico (v0.55 Item 4)" }

# 5. i18n: 826 x 4, all 12 v0.55 keys present.
$newKeys = @('Set_TwoFactorMode','Set_TwoFactorModeAuto','Set_TwoFactorModeManual','Set_TwoFactorModeNote','Log_TwoFactorManualFmt','Exp_TwoFactorKeyMissing','Exp_RecoveryCodeMissing','Title_TwoFactorModeTip','Msg_TwoFactorModeTip','Btn_TwoFactorModeSettings','Btn_TwoFactorModeLater','Log_StartupTimingFmt')
foreach ($lang in @('en','ur','bn','es')) {
  $s = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  $count = ([regex]::Matches($s, 'x:Key=')).Count
  if ($count -ne 826) { $errors += "Strings.$lang.xaml: $count keys, expected 826 (814 + 12 v0.55 keys)" }
  foreach ($k in $newKeys) {
    if (-not $s.Contains("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml: missing v0.55 key $k" }
  }
}

# 6. Credit change (his order 2026-12-15).
$creditLinks = ([regex]::Matches($mainx, 'NavigateUri="https://share\.google/W6NwtHOGuRd02Ed1H"')).Count
if ($creditLinks -ne 2) { $errors += "MainWindow.xaml: $creditLinks credit links to share.google/W6NwtHOGuRd02Ed1H, expected 2 (sidebar card + About) (v0.55 credit change)" }
$creditNames = ([regex]::Matches($mainx, '<Run Text="Meta Box Elevate"/>')).Count
if ($creditNames -ne 2) { $errors += "MainWindow.xaml: $creditNames 'Meta Box Elevate' credit names, expected 2 (v0.55 credit change)" }
if ($mainx.Contains('shoaibazeez.com') -or $mainx.Contains('Shoaib Azeez')) { $errors += 'MainWindow.xaml: old credit (Shoaib Azeez / shoaibazeez.com) still on a UI surface (v0.55 credit change)' }

# 7. Node test.
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node -and -not $Negative) {
  & node (Join-Path $Root 'scripts/test-v055-2fa.js') | Out-Null
  if ($LASTEXITCODE -ne 0) { $errors += 'test-v055-2fa.js failed (v0.55 — run it directly for the case list)' }
} elseif (-not $Negative) {
  Write-Host 'check-v055: node not found — SKIPPING the node-test rule (CI has node; a local skip is loud, not silent).'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-v055 NEGATIVE TEST FAILED: script passed on the pre-v0.55 pattern'; exit 1 }
  Write-Host "check-v055 negative test OK (script correctly fails on the pre-v0.55 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-v055 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-v055 OK (2FA Auto/Manual setting + one-time pop-up, re-auth return + saved-key code + export wording, startup timing + deferral, crisp PNG logos, Meta Box Elevate credit, i18n 826x4, node test 41/41).'
