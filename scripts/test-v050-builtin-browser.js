#!/usr/bin/env node
// v0.50 — Built-in Browser opens external Edge (item 6, Shoaib
// 2026-12-02 12:04 EST, screenshot image-0e178600.png: he clicked the
// Built-in Browser tile with an Edge account selected and the tool
// opened Edge, not its own window).
// Usage: node scripts/test-v050-builtin-browser.js [MainWindow.xaml.cs]
//        [DatabaseService.cs] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// ROOT CAUSE (parent-verified in code): OpenBuiltinBrowser() passed the
// SELECTED account straight to OpenAccountAsync(a, OutlookLoginUrl),
// and OpenAccountAsync honours the account's SAVED browser — so an Edge
// account opened in Edge. Only the no-selection path opened the in-tool
// BrowserWindow.
//
// FIX (same copy pattern as the row ▾ menu + Multi-Window override):
// the Built-in path now opens a one-off COPY with Browser="BuiltIn",
// the saved browser is never touched (the copy is never persisted),
// and bookkeeping is the targeted UpdateAccessInfo (LastAccessed +
// EffectiveProfileDir ONLY — a full UpdateAccount would persist the
// overridden Browser as the saved preference). The two access fields
// are synced back onto the real in-memory account afterwards, so the
// dashboard reopen (v0.41 Item G) keeps using the profile dir this
// window ran on. BOTH entry points are pinned: the sidebar/nav
// OpenBuiltinBrowser() AND the Dashboard Quick Access tile
// (TileBuiltInBtn_Click -> LaunchSelectedWindows("BuiltIn")).
// CRLF RULE (see .gitattributes): extraction patterns must end '\n    }',
// NEVER '\n    }\n' — v0.50 CI run #139 failed 9 checks on CRLF checkouts.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const csPath = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const dbPath = process.argv[3] || path.join(root, 'src/OutlookAccountManager/Services/DatabaseService.cs');
const versionFile = process.argv[4] || path.join(root, 'VERSION');
const appVersionCs = process.argv[5] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');

function read(p) { return fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : ''; }
const cs = read(csPath);
const db = read(dbPath);
const ver = read(versionFile).trim();
const av = read(appVersionCs);

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}
function method(name, re) {
  const m = cs.match(re);
  return m ? m[0] : '';
}

// --- Entry point 1: OpenBuiltinBrowser(). ---
const obb = method('OpenBuiltinBrowser', /private async void OpenBuiltinBrowser\(\)[\s\S]*?\n    \}/);
check('OpenBuiltinBrowser() exists', obb.length > 0, 'the sidebar/nav entry point');
check('selected account is read via the safe helper',
  obb.includes('SelectedAccounts().FirstOrDefault()'),
  'OfType — the item 5 crash cannot fire here either');
check('opens a one-off COPY with Browser="BuiltIn"',
  /var openAs = new Account[\s\S]*?Browser = "BuiltIn"/.test(obb),
  'the copy forces the in-tool window regardless of the saved browser');
check('the copy is passed to OpenAccountAsync (never the original)',
  obb.includes('await OpenAccountAsync(openAs, BrowserService.OutlookLoginUrl)'),
  'OpenAccountAsync routes Browser="BuiltIn" to the BrowserWindow');
check('the ORIGINAL account is never passed to OpenAccountAsync',
  !obb.includes('OpenAccountAsync(a,'),
  'the v0.49 bug was exactly OpenAccountAsync(a, ...) with the saved browser');
check('the saved Browser is never assigned',
  !/a\.Browser\s*=/.test(obb),
  'no a.Browser = anywhere in the method');
check('the copy is never persisted',
  !/UpdateAccount\(openAs\)|AddAccount\(openAs\)|SaveAccount\(openAs\)/.test(obb),
  'no DB write of the copy — the saved browser stays as it was');
check('only LastAccessed + EffectiveProfileDir sync back onto the real account',
  obb.includes('a.LastAccessed = openAs.LastAccessed;') && obb.includes('a.EffectiveProfileDir = openAs.EffectiveProfileDir;'),
  'dashboard reopen (v0.41 Item G) keeps the profile dir this window ran on');
check('no-selection path opens a blank BrowserWindow directly',
  /var blank = new Account \{ Email = "", Browser = "BuiltIn"/.test(obb) && obb.includes('new BrowserWindow(blank,'),
  'blank in-tool window, never an external browser');

// --- Entry point 2: the Dashboard Quick Access tile. ---
check('TileBuiltInBtn_Click routes through LaunchSelectedWindows("BuiltIn")',
  cs.includes('TileBuiltInBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows("BuiltIn")'),
  'the tile does not have its own open path');
const lsw = method('LaunchSelectedWindows', /private async void LaunchSelectedWindows\(string\? browserOverride = null\)[\s\S]*?\n    \}/);
check('LaunchSelectedWindows() exists', lsw.length > 0, 'the multi-window / tile launcher');
check('LaunchSelectedWindows builds a copy with Browser = browser (the override)',
  /var copy = new Account \{[\s\S]*?Browser = browser/.test(lsw),
  'browserOverride "BuiltIn" from the tile becomes the copy Browser');
check('LaunchSelectedWindows passes the COPY to OpenAccountAsync',
  lsw.includes('await OpenAccountAsync(copy, BrowserService.OutlookLoginUrl)'),
  'never the original account');

// --- The router: OpenAccountAsync honours Browser="BuiltIn". ---
check('OpenAccountAsync routes Browser="BuiltIn" to the in-tool window',
  cs.includes('if (a.Browser == "BuiltIn" || twoFactorSetup)'),
  'the branch that creates the BrowserWindow');
const route = method('OpenAccountAsync', /if \(a\.Browser == "BuiltIn" \|\| twoFactorSetup\)[\s\S]*?return \(w, null\);/);
check('the BuiltIn branch creates a BrowserWindow and returns it',
  route.includes('new BrowserWindow(a, profileDir, url, fill, proxy, twoFactorSetup)') && route.includes('w.Show();'),
  'in-tool window, shown, tracked in _builtInWindows');

// --- Bookkeeping writes only the two access fields. ---
const upd = (db.match(/public void UpdateAccessInfo[\s\S]*?\n    \}/) || [''])[0];
check('UpdateAccessInfo exists', upd.length > 0, 'the targeted bookkeeping call');
check('UpdateAccessInfo SQL writes ONLY LastAccessed + EffectiveProfileDir',
  upd.includes('UPDATE Accounts SET LastAccessed=$la,EffectiveProfileDir=$epd WHERE Id=$id'),
  'a full UpdateAccount would persist the copy Browser as the saved preference');
const updSites = (cs.match(/_db\.UpdateAccessInfo\(/g) || []).length;
check('exactly 3 UpdateAccessInfo call sites in MainWindow.xaml.cs',
  updSites === 3,
  `got ${updSites} (the BuiltIn branch + the two external-browser branches)`);

// --- Version. ---
check('VERSION is 0.51', ver === '0.51', `got ${ver}`);
check('AppVersion Display is v0.51', av.includes('Display = "v0.51"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
