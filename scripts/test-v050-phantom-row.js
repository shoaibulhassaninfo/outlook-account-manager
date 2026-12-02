#!/usr/bin/env node
// v0.50 — phantom empty row in the Accounts Manager table.
// Usage: node scripts/test-v050-phantom-row.js [MainWindow.xaml] [VERSION]
//        [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT (Shoaib, 2026-12-02 11:58 EST, screenshot
// Screenshot_2026-12-02_115603.png): he deleted ALL accounts from the
// Accounts Manager ("Your Outlook Accounts" page) — the delete WORKED
// (all real accounts gone, "0 selected") — but ONE empty row remains and
// will not go away: blank checkbox, blank #, Client, Email, Browser/
// Profile, Status, 2FA, Last Login — only the Open button + chevron
// visible on the right.
//
// DIAGNOSIS (parent-verified in code): the row is the WPF DataGrid's
// built-in "new item" placeholder row. AccountsGrid (MainWindow.xaml:686)
// is IsReadOnly="False" and CanUserAddRows is NEVER set anywhere in
// MainWindow.xaml or App.xaml, so the WPF default (True) applies — the
// grid always appends one empty placeholder row so a user could type a
// new row directly into the grid. Template columns render their templates
// on that placeholder (hence the checkbox + Open + chevron visible)
// while text columns are blank. It was always there (one empty row after
// the last account); with all accounts deleted it is the ONLY row left,
// so it stands out. The app NEVER adds accounts by typing into the grid
// — accounts come from the Add/Create forms — so the placeholder is pure
// dead UI. The Dashboard grid (427) and Export preview grid (1748) are
// IsReadOnly="True", which already suppresses it — but the attribute is
// set explicitly on all three grids anyway (future-proof).
//
// FIX: CanUserAddRows="False" on AccountsGrid, DashboardGrid and
// ExportPreviewGrid. Nothing else changes: no column, style, button or
// behaviour change; the delete flow itself is NOT touched (it works —
// RemoveBtn_Click, MainWindow.xaml.cs:1218, confirms, then per account
// _db.DeleteAccount(a.Id) + CredentialService.Delete + DeleteTwoFactorKey
// + DeleteRecoveryCode + ClearVerificationFor, then LoadAccounts() reloads
// the in-memory ObservableCollection from the DB; DatabaseService.
// DeleteAccount, Services/DatabaseService.cs:211, is DELETE FROM Accounts
// WHERE Id=$id — app-only, never the real Microsoft account).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const mainXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const versionFile = process.argv[3] || path.join(root, 'VERSION');
const appVersionCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const xaml = fs.readFileSync(mainXaml, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}

// All <DataGrid ...> opening tags in the app (exactly 3: Dashboard,
// Accounts, Export preview — grep-verified across every *.xaml).
const grids = [...xaml.matchAll(/<DataGrid\s+x:Name="(\w+)"[^>]*>/g)];
check('exactly 3 DataGrids in the app (Dashboard / Accounts / Export)',
  grids.length === 3, `got ${grids.length}: ${grids.map(g => g[1]).join(', ')}`);

const wanted = ['DashboardGrid', 'AccountsGrid', 'ExportPreviewGrid'];
for (const name of wanted) {
  const tag = grids.find(g => g[1] === name);
  check(`${name} exists`,
    !!tag, tag ? 'found' : 'MISSING from MainWindow.xaml');
  if (tag) {
    check(`${name} has CanUserAddRows="False" (no phantom placeholder row)`,
      tag[0].includes('CanUserAddRows="False"'),
      'the WPF "new item" row is suppressed; an empty grid shows zero rows');
  }
}
// No DataGrid anywhere without the attribute (a future grid must opt out
// explicitly — the default True is what created the phantom row).
const bare = grids.filter(g => !g[0].includes('CanUserAddRows="False"'));
check('no DataGrid without CanUserAddRows="False"',
  bare.length === 0, bare.length === 0 ? 'all grids opt out explicitly'
    : `bare grids: ${bare.map(g => g[1]).join(', ')}`);

// The fix must not have changed anything else on the grids.
const accounts = grids.find(g => g[1] === 'AccountsGrid');
check('AccountsGrid stays editable (IsReadOnly="False" — its checkbox column needs it)',
  accounts && accounts[0].includes('IsReadOnly="False"'),
  'only the placeholder is removed, not the grid behaviour');
const dash = grids.find(g => g[1] === 'DashboardGrid');
check('DashboardGrid stays read-only (IsReadOnly="True")',
  dash && dash[0].includes('IsReadOnly="True"'),
  'unchanged');
const exp = grids.find(g => g[1] === 'ExportPreviewGrid');
check('ExportPreviewGrid stays read-only (IsReadOnly="True")',
  exp && exp[0].includes('IsReadOnly="True"'),
  'unchanged');

// --- Version. ---
check('VERSION is 0.50', ver === '0.50', `got ${ver}`);
check('AppVersion Display is v0.50', av.includes('Display = "v0.50"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
