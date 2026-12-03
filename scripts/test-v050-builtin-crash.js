#!/usr/bin/env node
// v0.50 — Built-in Browser click crashes the tool (item 5, Shoaib
// 2026-12-02 12:04 EST, screenshot image-0e178600.png: error dialog
// "Something went wrong... InvalidCastException: Unable to cast object
// of type 'MS.Internal.NamedObject' to type
// 'OutlookAccountManager.Models.Account'" then the tool CLOSED).
// Usage: node scripts/test-v050-builtin-crash.js [MainWindow.xaml.cs]
//        [MainWindow.xaml] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// ROOT CAUSE (parent-verified in code): SelectedAccounts()
// (MainWindow.xaml.cs:1018 in the v0.49 tree) did
//   AccountsGrid.SelectedItems.Cast<Account>().ToList()
// Enumerable.Cast<T> THROWS on the first item that is not an Account.
// The item is the DataGrid's built-in "new item" placeholder row
// (MS.Internal.NamedObject) — the SAME phantom row as item 1: with zero
// accounts the grid holds ONLY the placeholder, it gets selected, and
// OpenBuiltinBrowser (which calls SelectedAccounts().FirstOrDefault())
// throws an unhandled InvalidCastException, closing the tool.
//
// FIX: OfType<Account>() — it SKIPS non-Account items instead of
// throwing — plus item 1's CanUserAddRows="False" so the placeholder
// row never exists in the first place. Both halves are pinned here:
// OfType alone would survive the placeholder, CanUserAddRows alone
// would remove it; together the crash is impossible either way.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const csPath = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const xamlPath = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const versionFile = process.argv[4] || path.join(root, 'VERSION');
const appVersionCs = process.argv[5] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');

function read(p) { return fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : ''; }
const cs = read(csPath);
const xaml = read(xamlPath);
const ver = read(versionFile).trim();
const av = read(appVersionCs);

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}

// --- SelectedAccounts() must skip, never throw. ---
const sel = (cs.match(/private List<Account> SelectedAccounts\(\)[\s\S]*?\n    \}/) || [''])[0];
check('SelectedAccounts() exists', sel.length > 0, 'the single selection helper every Open/Launch path uses');
check('SelectedAccounts() uses OfType<Account>()',
  sel.includes('.OfType<Account>()'),
  'OfType SKIPS non-Account items (the placeholder) instead of throwing');
check('SelectedAccounts() reads AccountsGrid.SelectedItems',
  sel.includes('AccountsGrid.SelectedItems'),
  'still the grid selection, not a different source');
check('SelectedAccounts() returns a List<Account>',
  sel.includes('.ToList()'),
  'callers get a concrete list');

// --- No Cast<Account> anywhere in the code-behind. ---
const castCount = (cs.match(/\.Cast<Account>\(\)/g) || []).length;
check('zero Cast<Account>() in MainWindow.xaml.cs',
  castCount === 0,
  castCount === 0 ? 'the only Cast<Account> in the whole app is gone (parent-grepped 2026-12-02)' : `found ${castCount} — any one of them throws on the placeholder`);
// One other .Cast<...> exists and is SAFE, not the same bug:
// _logsView.Cast<LogEntry>() (:6351) casts a homogeneous
// CollectionView<LogEntry> — no DataGrid placeholder can ever appear in
// it, so it cannot throw. Any Cast beyond that one is a regression.
const castOther = (cs.replace(/_logsView\.Cast<LogEntry>\(\)/g, '').match(/\.Cast</g) || []).length;
check('no other .Cast<...> besides the safe _logsView.Cast<LogEntry>()',
  castOther === 0,
  castOther === 0 ? 'only the homogeneous logs-view cast remains' : `found ${castOther} more`);

// --- The crash site is now safe. ---
check('OpenBuiltinBrowser calls SelectedAccounts().FirstOrDefault()',
  cs.includes('SelectedAccounts().FirstOrDefault()'),
  'the exact call that threw in v0.49 now gets an empty list instead of an exception');
check('LaunchSelectedWindows also reads SelectedAccounts()',
  cs.includes('var selected = SelectedAccounts();'),
  'the multi-window path shares the same safe helper');

// --- The placeholder row never exists (item 1, second half of the fix). ---
for (const name of ['AccountsGrid', 'DashboardGrid', 'ExportPreviewGrid']) {
  const el = (xaml.match(new RegExp('<DataGrid\\s+x:Name="' + name + '"[^>]*>')) || [''])[0];
  check(`${name} has CanUserAddRows="False"`,
    el.includes('CanUserAddRows="False"'),
    el ? 'the WPF new-item placeholder row is suppressed' : `${name} not found in MainWindow.xaml`);
}

// --- Version. ---
check('VERSION is 0.52', ver === '0.52', `got ${ver}`);
check('AppVersion Display is v0.52', av.includes('Display = "v0.52"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
