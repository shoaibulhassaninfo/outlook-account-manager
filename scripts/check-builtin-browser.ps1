# Built-in Browser gate (v0.50 item 6 — Shoaib, 2026-12-02 12:04 EST,
# screenshot image-0e178600.png: he clicked the Built-in Browser tile
# with an Edge account selected and the tool opened Edge, not its own
# window).
# CRLF RULE (see .gitattributes): extraction patterns must end '\n    }',
# NEVER '\n    }\n' — v0.50 CI run #139 failed 9 checks on CRLF checkouts.
#
# Root cause (parent-verified in code): OpenBuiltinBrowser() passed the
# SELECTED account straight to OpenAccountAsync(a, OutlookLoginUrl),
# and OpenAccountAsync honours the account's SAVED browser. Only the
# no-selection path opened the in-tool BrowserWindow.
#
# Fix (same copy pattern as the row ▾ menu + Multi-Window override):
# the Built-in path opens a one-off COPY with Browser="BuiltIn", the
# saved browser is never touched (the copy is never persisted), and
# bookkeeping is the targeted UpdateAccessInfo (LastAccessed +
# EffectiveProfileDir ONLY — a full UpdateAccount would persist the
# overridden Browser as the saved preference).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. OpenBuiltinBrowser() opens a one-off copy with Browser="BuiltIn",
#     passes the COPY to OpenAccountAsync, never passes the original,
#     never assigns a.Browser, never persists the copy, and syncs back
#     only LastAccessed + EffectiveProfileDir; the blank path opens a
#     BrowserWindow directly.
#  2. The Dashboard Quick Access tile routes through
#     LaunchSelectedWindows("BuiltIn"), which also copies with
#     Browser = browser and passes the copy.
#  3. OpenAccountAsync routes a.Browser == "BuiltIn" to the in-tool
#     BrowserWindow (and returns it).
#  4. UpdateAccessInfo writes ONLY LastAccessed + EffectiveProfileDir,
#     with exactly 3 call sites in MainWindow.xaml.cs.
#  5. The measured JS test (scripts/test-v050-builtin-browser.js)
#     exits 0.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (the original account passed straight to OpenAccountAsync
# / the copy no longer forcing BuiltIn).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$db = Get-Content -Raw (Join-Path $src 'Services/DatabaseService.cs')

if ($Negative) {
  # The v0.49 pattern: the original account straight to OpenAccountAsync.
  $cs = $cs -replace 'OpenAccountAsync\(openAs,', 'OpenAccountAsync(a,'
  # And the copy stops forcing BuiltIn (it would honour the saved Edge).
  $cs = $cs -replace 'Browser = "BuiltIn"', 'Browser = a.Browser'
}

# 1. OpenBuiltinBrowser() — the copy pattern.
$obb = ([regex]::Match($cs, 'private async void OpenBuiltinBrowser\(\)[\s\S]*?\n    \}')).Value
if ($obb -eq '') { $errors += 'Rule 1: OpenBuiltinBrowser() not found in MainWindow.xaml.cs' }
else {
  if ($obb -notmatch 'var openAs = new Account[\s\S]*?Browser = "BuiltIn"') { $errors += 'Rule 1: OpenBuiltinBrowser() must open a one-off COPY with Browser="BuiltIn" (v0.50 item 6 — the copy forces the in-tool window regardless of the saved browser)' }
  if ($obb -notmatch 'await OpenAccountAsync\(openAs, BrowserService\.OutlookLoginUrl\)') { $errors += 'Rule 1: OpenBuiltinBrowser() must pass the COPY (openAs) to OpenAccountAsync' }
  if ($obb -match 'OpenAccountAsync\(a,') { $errors += 'Rule 1: OpenBuiltinBrowser() must NEVER pass the original account (a) to OpenAccountAsync — that is the v0.49 bug (saved Edge opens Edge)' }
  if ($obb -match 'a\.Browser\s*=') { $errors += 'Rule 1: OpenBuiltinBrowser() must never assign a.Browser (the saved browser is never touched)' }
  if ($obb -match 'UpdateAccount\(openAs\)|AddAccount\(openAs\)|SaveAccount\(openAs\)') { $errors += 'Rule 1: the one-off copy (openAs) must never be persisted to the DB' }
  if ($obb -notmatch 'a\.LastAccessed = openAs\.LastAccessed;') { $errors += 'Rule 1: LastAccessed must sync back onto the real account (dashboard reopen, v0.41 Item G)' }
  if ($obb -notmatch 'a\.EffectiveProfileDir = openAs\.EffectiveProfileDir;') { $errors += 'Rule 1: EffectiveProfileDir must sync back onto the real account (dashboard reopen, v0.41 Item G)' }
  if ($obb -notmatch 'var blank = new Account \{ Email = "", Browser = "BuiltIn"') { $errors += 'Rule 1: the no-selection path must open a blank account with Browser="BuiltIn"' }
  if ($obb -notmatch 'new BrowserWindow\(blank,') { $errors += 'Rule 1: the no-selection path must open a BrowserWindow directly' }
}

# 2. The Dashboard Quick Access tile.
if ($cs -notmatch 'TileBuiltInBtn_Click\(object s, RoutedEventArgs e\) => LaunchSelectedWindows\("BuiltIn"\)') { $errors += 'Rule 2: TileBuiltInBtn_Click must route through LaunchSelectedWindows("BuiltIn") (the tile must not have its own open path)' }
$lsw = ([regex]::Match($cs, 'private async void LaunchSelectedWindows\(string\? browserOverride = null\)[\s\S]*?\n    \}')).Value
if ($lsw -eq '') { $errors += 'Rule 2: LaunchSelectedWindows() not found in MainWindow.xaml.cs' }
else {
  if ($lsw -notmatch 'var copy = new Account \{[\s\S]*?Browser = browser') { $errors += 'Rule 2: LaunchSelectedWindows() must build a copy with Browser = browser (the "BuiltIn" override from the tile)' }
  if ($lsw -notmatch 'await OpenAccountAsync\(copy, BrowserService\.OutlookLoginUrl\)') { $errors += 'Rule 2: LaunchSelectedWindows() must pass the COPY to OpenAccountAsync' }
}

# 3. OpenAccountAsync routes Browser="BuiltIn" to the in-tool window.
if ($cs -notmatch 'if \(a\.Browser == "BuiltIn" \|\| twoFactorSetup\)') { $errors += 'Rule 3: OpenAccountAsync must branch on a.Browser == "BuiltIn" (the in-tool BrowserWindow route)' }
$route = ([regex]::Match($cs, 'if \(a\.Browser == "BuiltIn" \|\| twoFactorSetup\)[\s\S]*?return \(w, null\);')).Value
if ($route -eq '') { $errors += 'Rule 3: the BuiltIn branch of OpenAccountAsync not found' }
elseif ($route -notmatch 'new BrowserWindow\(a, profileDir, url, fill, proxy, twoFactorSetup\)') { $errors += 'Rule 3: the BuiltIn branch must create a BrowserWindow' }

# 4. Bookkeeping writes only the two access fields.
$upd = ([regex]::Match($db, 'public void UpdateAccessInfo[\s\S]*?\n    \}')).Value
if ($upd -eq '') { $errors += 'Rule 4: DatabaseService.UpdateAccessInfo not found' }
elseif ($upd -notmatch 'UPDATE Accounts SET LastAccessed=\$la,EffectiveProfileDir=\$epd WHERE Id=\$id') { $errors += 'Rule 4: UpdateAccessInfo SQL must write ONLY LastAccessed + EffectiveProfileDir (a full UpdateAccount would persist the copy Browser as the saved preference)' }
$updSites = ([regex]::Matches($cs, '_db\.UpdateAccessInfo\(')).Count
if ($updSites -ne 3) { $errors += "Rule 4: expected exactly 3 UpdateAccessInfo call sites in MainWindow.xaml.cs, found $updSites" }

# 5. The measured JS test.
if (-not $Negative) {
  $test = Join-Path $PSScriptRoot 'test-v050-builtin-browser.js'
  & node $test 2>&1 | ForEach-Object { Write-Host $_ }
  if ($LASTEXITCODE -ne 0) { $errors += "Rule 5: test-v050-builtin-browser.js failed (exit $LASTEXITCODE)" }
}

if ($errors.Count -gt 0) {
  Write-Host 'check-builtin-browser FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-builtin-browser OK (Built-in path always opens the in-tool BrowserWindow via a one-off Browser="BuiltIn" copy on both entry points; saved browser never touched; bookkeeping LastAccessed + EffectiveProfileDir only).'
exit 0
