# Built-in block fallback audit (v0.51, Item 6 — new evidence 2026-12-03).
#
# EVIDENCE (Shoaib, 2026-12-03 00:32:44 EST, eviewilson63@outlook.com
# on the Built-in browser, ~10 min after the 66/75 batch): Microsoft
# blocked creation in the Built-in browser ("Account creation has
# been blocked") and the log shows the fallback to installed Edge.
# CORRECTION (2026-12-03 00:39 EST): he CLOSED the Edge fallback
# before the account finished — so the fallback outcome is UNKNOWN,
# not failed. His experience is that installed-Edge creations never
# get blocked (66/75 and earlier ones all worked on Edge), so the
# fallback probably works — but nobody has seen it run to completion.
# VERIFIED IN CODE (v0.51 item 6): the fallback RESTARTS creation from
# scratch on Edge with the SAME fill data (same username/password/
# name/DOB/country/recovery; the blocked session's partial progress is
# discarded — correct, a new session — and a taken-rename stays
# renamed since _fill.Username was updated). The GAP was UX, not the
# fallback itself: the fallback waited on a MODAL MessageBox
# (DialogService.Show — ShowDialog, Topmost) before starting Edge,
# and the block case got NO pacing/IP guidance at all (the VPN tip
# popup is skipped when the fallback runs).
# FIX (v0.51 item 6): the modal is replaced by a non-modal Toast +
# a guidance log line (Msg_BuiltinBlockFallbackGuidance: Microsoft-
# side block, likely IP reputation/velocity after 3 accounts in
# ~20 min from one IP — wait / change IP / different browser is the
# remedy, not code), and the Edge attempt starts immediately.
# NO evasion: no fingerprint spoofing, no CAPTCHA automation — the
# standing boundaries hold; the live proof comes from his next test.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Single fallback: no modal DialogService.Show; non-modal Toast
#     + guidance log; StartSignupAsync still called with Edge + the
#     same fill.
#  2. Bulk fallback: no modal DialogService.Show; Toast + guidance
#     log; StartBulkEntry still called with the same entry on Edge.
#  3. The guidance key exists in all four language files.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (modal Show back in the fallback paths).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')

if ($Negative) {
  $main = $main.Replace('DialogService.Toast(L.T("Msg_BuiltinBlockFallbackFmt", ev.Text), L.T("Title_BuiltinBlockFallback"));', 'DialogService.Show(L.T("Msg_BuiltinBlockFallbackFmt", ev.Text), L.T("Title_BuiltinBlockFallback"));')
}

# The fallback block: from the fallback log line to the Edge start call.
$fbStart = $main.IndexOf('Built-in browser blocked ')
if ($fbStart -lt 0) { $errors += 'MainWindow: single fallback log line missing (v0.51 Item 6)' }
else {
  $fbBlock = $main.Substring($fbStart, [Math]::Min(1800, $main.Length - $fbStart))
  if ($fbBlock.Contains('DialogService.Show(')) { $errors += 'MainWindow: single fallback still waits on a MODAL DialogService.Show before Edge starts (v0.51 Item 6 — the fallback must start immediately)' }
  if (-not $fbBlock.Contains('DialogService.Toast(')) { $errors += 'MainWindow: single fallback has no non-modal Toast (v0.51 Item 6 — the user must see the block without a blocking dialog)' }
  if (-not $fbBlock.Contains('Msg_BuiltinBlockFallbackGuidance')) { $errors += 'MainWindow: single fallback logs no pacing/IP guidance (v0.51 Item 6)' }
  if (-not $fbBlock.Contains('StartSignupAsync(fill, displayName, "Edge"')) { $errors += 'MainWindow: single fallback does not restart the SAME fill on Edge (v0.51 Item 6 — state must not be lost)' }
}

$bulkStart = $main.IndexOf('Built-in browser blocked ')
$bulkIdx = $main.IndexOf('entry.Browser = "Edge"')
if ($bulkIdx -lt 0) { $errors += 'MainWindow: bulk fallback Edge assignment missing (v0.51 Item 6)' }
else {
  $bulkBlock = $main.Substring([Math]::Max(0, $bulkIdx - 1200), [Math]::Min(1800, $main.Length - [Math]::Max(0, $bulkIdx - 1200)))
  if ($bulkBlock.Contains('DialogService.Show(')) { $errors += 'MainWindow: bulk fallback still waits on a MODAL DialogService.Show before Edge starts (v0.51 Item 6)' }
  if (-not $bulkBlock.Contains('DialogService.Toast(')) { $errors += 'MainWindow: bulk fallback has no non-modal Toast (v0.51 Item 6)' }
  if (-not $bulkBlock.Contains('Msg_BuiltinBlockFallbackGuidance')) { $errors += 'MainWindow: bulk fallback logs no pacing/IP guidance (v0.51 Item 6)' }
  if (-not $bulkBlock.Contains('StartBulkEntry(entry, null, false)')) { $errors += 'MainWindow: bulk fallback does not restart the SAME entry on Edge (v0.51 Item 6 — state must not be lost)' }
}

# Guidance key in all four language files.
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $strings = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  if (-not $strings.Contains('x:Key="Msg_BuiltinBlockFallbackGuidance"')) { $errors += "Strings.$lang.xaml: Msg_BuiltinBlockFallbackGuidance missing (v0.51 Item 6 — i18n must stay 811x4)" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-builtin-fallback-v051 NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-builtin-fallback-v051 negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-builtin-fallback-v051 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-builtin-fallback-v051 OK (no modal in either fallback path, non-modal Toast + pacing/IP guidance in both, same fill/entry restarts on Edge, guidance key x4).'
