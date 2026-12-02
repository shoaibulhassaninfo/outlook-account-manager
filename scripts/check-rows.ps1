# Phantom empty row gate (v0.50 item 1 — Shoaib, 2026-12-02 11:58 EST,
# screenshot Screenshot_2026-12-02_115603.png: he deleted ALL accounts,
# the delete worked, but ONE empty row remains in the Accounts Manager
# table and will not go away).
#
# Root cause (parent-verified in code): the row is the WPF DataGrid's
# built-in "new item" placeholder row. AccountsGrid (MainWindow.xaml:686)
# is IsReadOnly="False" and CanUserAddRows is NEVER set anywhere, so the
# WPF default (True) applies — the grid always appends one empty
# placeholder row. Template columns render on it (checkbox + Open +
# chevron) while text columns are blank. The app NEVER adds accounts by
# typing into the grid — accounts come from the Add/Create forms.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Exactly 3 <DataGrid> in the app (Dashboard / Accounts / Export),
#     each carrying CanUserAddRows="False".
#  2. AccountsGrid stays IsReadOnly="False" (its checkbox column needs
#     it); DashboardGrid + ExportPreviewGrid stay IsReadOnly="True".
#  3. The measured JS test (scripts/test-v050-phantom-row.js) exits 0.
#
# Negative test: run with -Negative to verify the script FAILS on the old
# pattern (CanUserAddRows stripped — the phantom row returns).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Strip the attribute — the v0.49 tree (phantom row present).
  $xaml = $xaml -replace ' CanUserAddRows="False"', ''
  # v0.50 item 5: SelectedAccounts() back to Cast<Account>() — the
  # v0.49 pattern that throws InvalidCastException on the placeholder.
  $cs = $cs -replace '\.OfType<Account>\(\)', '.Cast<Account>()'
}

# 1. Exactly 3 DataGrids, each with CanUserAddRows="False".
$grids = [regex]::Matches($xaml, '<DataGrid\s+x:Name="(\w+)"[^>]*>')
if ($grids.Count -ne 3) { $errors += "Rule 1: expected exactly 3 DataGrids in MainWindow.xaml, found $($grids.Count)" }
foreach ($g in $grids) {
  if ($g.Value -notmatch 'CanUserAddRows="False"') {
    $errors += "Rule 1: $($g.Groups[1].Value) is missing CanUserAddRows=""False"" (the phantom placeholder row returns)"
  }
}
foreach ($name in @('DashboardGrid', 'AccountsGrid', 'ExportPreviewGrid')) {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$name`"")) { $errors += "Rule 1: $name missing from MainWindow.xaml" }
}

# 2. Read-only flags unchanged.
if ($xaml -notmatch 'x:Name="AccountsGrid"[^>]*IsReadOnly="False"') { $errors += 'Rule 2: AccountsGrid must stay IsReadOnly="False" (only the placeholder is removed)' }
if ($xaml -notmatch 'x:Name="DashboardGrid"[^>]*IsReadOnly="True"') { $errors += 'Rule 2: DashboardGrid must stay IsReadOnly="True"' }
if ($xaml -notmatch 'x:Name="ExportPreviewGrid"[^>]*IsReadOnly="True"') { $errors += 'Rule 2: ExportPreviewGrid must stay IsReadOnly="True"' }

# 3. The measured JS test.
if (-not $Negative) {
  $node = 'node'
  $test = Join-Path $PSScriptRoot 'test-v050-phantom-row.js'
  & $node $test 2>&1 | ForEach-Object { Write-Host $_ }
  if ($LASTEXITCODE -ne 0) { $errors += "Rule 3: test-v050-phantom-row.js failed (exit $LASTEXITCODE)" }
}

# 4. v0.50 item 5 — SelectedAccounts() must use OfType, never Cast.
# (Shoaib, 2026-12-02 12:04 EST, screenshot image-0e178600.png: Built-in
# Browser click -> InvalidCastException -> tool CLOSED. Cast<Account>()
# throws on the DataGrid new-item placeholder (MS.Internal.NamedObject);
# OfType<Account>() skips it. The only Cast<Account> in the app was the
# one in SelectedAccounts() — parent-grepped.)
$sel = ([regex]::Match($cs, 'private List<Account> SelectedAccounts\(\)[\s\S]*?\n    \}')).Value
if ($sel -eq '') { $errors += 'Rule 4: SelectedAccounts() not found in MainWindow.xaml.cs' }
elseif ($sel -notmatch '\.OfType<Account>\(\)') { $errors += 'Rule 4: SelectedAccounts() must use .OfType<Account>() (Cast throws InvalidCastException on the placeholder row — v0.50 item 5)' }
if ($cs -match '\.Cast<Account>\(\)') { $errors += 'Rule 4: Cast<Account>() still present in MainWindow.xaml.cs (any Cast throws on the placeholder — v0.50 item 5)' }

# 5. The measured JS test for the crash fix.
if (-not $Negative) {
  $test5 = Join-Path $PSScriptRoot 'test-v050-builtin-crash.js'
  & node $test5 2>&1 | ForEach-Object { Write-Host $_ }
  if ($LASTEXITCODE -ne 0) { $errors += "Rule 5: test-v050-builtin-crash.js failed (exit $LASTEXITCODE)" }
}

if ($errors.Count -gt 0) {
  Write-Host 'check-rows FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-rows OK (3/3 DataGrids CanUserAddRows="False" — no phantom placeholder row; read-only flags unchanged; SelectedAccounts() OfType — no InvalidCastException on the placeholder).'
exit 0
