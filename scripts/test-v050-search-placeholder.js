#!/usr/bin/env node
// v0.50 item 2 — search boxes show NO placeholder text.
// Usage: node scripts/test-v050-search-placeholder.js [MainWindow.xaml]
//        [App.xaml] [Strings dir] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT (Shoaib, 2026-12-02 11:59 EST): the three search boxes stand
// empty with nothing inside them. The placeholder text is ALREADY wired
// but never renders: DashSearchBox (MainWindow.xaml:422, Dashboard),
// SearchBox (:663, Accounts Manager), LogSearchBox (:1867, Logs) — each
// has Tag="{DynamicResource Ph_SearchAccounts}" / Ph_SearchLogs, and the
// i18n keys already exist in all 4 languages ("Search accounts…" /
// "Search logs…"). Root cause: the v0.47 bare-host TextBox template
// DROPPED the Watermark element that used to show the Tag — so the Tag
// value exists but is invisible.
//
// FIX — parent-Border/overlay route ONLY (STANDING RULE): the bare-host
// template must stay bare — NO Watermark element or any element inside
// the TextBox template, or the v0.47 invisible-text defect returns.
// Instead, an overlay TextBlock sits in the SAME parent Grid as each
// search TextBox (the Grid inside the FieldBorderStyle Border, column 1,
// over the TextBox): text bound to the TextBox's Tag, MutedBrush colour,
// IsHitTestVisible="False" (clicks pass through to the TextBox), visible
// ONLY while the TextBox is empty (DataTrigger on Text.Length == 0;
// the binding re-evaluates on every Text change, including programmatic
// sets such as DashSearchBox syncing into SearchBox). Same treatment for
// all three search boxes; no other fields change (form fields have labels
// above them).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const mainXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const appXamlPath = process.argv[3] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const stringsDir = process.argv[4] || path.join(root, 'src/OutlookAccountManager/Strings');
const versionFile = process.argv[5] || path.join(root, 'VERSION');
const appVersionCs = process.argv[6] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const xaml = fs.readFileSync(mainXaml, 'utf8');
const app = fs.readFileSync(appXamlPath, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}

// The three search boxes and their placeholder keys.
const boxes = [
  { name: 'DashSearchBox', tag: 'Ph_SearchAccounts' },
  { name: 'SearchBox', tag: 'Ph_SearchAccounts' },
  { name: 'LogSearchBox', tag: 'Ph_SearchLogs' },
];

// The overlay TextBlock directly follows its TextBox inside the same
// parent Grid (declared after the TextBox so it renders on top).
function overlayAfter(boxName) {
  const tb = xaml.indexOf(`x:Name="${boxName}"`);
  if (tb < 0) return '';
  const end = xaml.indexOf('</TextBlock>', tb);
  if (end < 0) return '';
  return xaml.slice(tb, end);
}

for (const b of boxes) {
  const hasBox = xaml.includes(`x:Name="${b.name}"`);
  check(`${b.name} exists with Tag bound to ${b.tag}`,
    hasBox && xaml.includes(`x:Name="${b.name}"`) && xaml.includes(`Tag="{DynamicResource ${b.tag}}"`),
    'Tag wiring was already there — the overlay makes it visible');
  const ov = overlayAfter(b.name);
  check(`${b.name} has a visible overlay TextBlock bound to its Tag`,
    ov.includes('<TextBlock') &&
    ov.includes(`Text="{Binding Tag, ElementName=${b.name}}"`) &&
    ov.includes('Grid.Column="1"'),
    'overlay sits in the same parent Grid, column 1, over the TextBox');
  check(`${b.name} overlay is muted + click-through + aligned with typed text`,
    ov.includes('Foreground="{DynamicResource MutedBrush}"') &&
    ov.includes('IsHitTestVisible="False"') &&
    ov.includes('Margin="11,0,0,0"') &&
    ov.includes('FontSize="{DynamicResource AppFontSize}"') &&
    ov.includes('FontFamily="{DynamicResource AppFontFamily}"'),
    'MutedBrush, clicks pass through, Margin 11 matches the TextBox Padding (11,8)');
  check(`${b.name} overlay hides when text is present (DataTrigger on Text.Length)`,
    ov.includes('Visibility" Value="Collapsed"') &&
    ov.includes(`Binding="{Binding Text.Length, ElementName=${b.name}}"`) &&
    ov.includes('Value="0"') &&
    ov.includes('Visibility" Value="Visible"'),
    'default Collapsed; visible ONLY at Text.Length == 0 — first character hides it, clearing shows it again');
}

// --- (b) The bare-host TextBox template still contains NO Watermark. ---
// NOTE: the template block carries a long COMMENT that mentions the word
// "Watermark" — strip XML comments first, then look for a real element.
const appNoComments = app.replace(/<!--[\s\S]*?-->/g, '');
const tplStart = appNoComments.indexOf('<ControlTemplate TargetType="TextBox">');
const tplEnd = tplStart < 0 ? -1 : appNoComments.indexOf('</ControlTemplate>', tplStart);
const tpl = tplStart < 0 || tplEnd < 0 ? '' : appNoComments.slice(tplStart, tplEnd);
check('bare-host TextBox template exists (App.xaml)',
  tpl !== '', 'the v0.47 KeyBox-shape template is still there');
check('template contains NO Watermark element (comments stripped)',
  tpl !== '' && !tpl.includes('Watermark'),
  'a Watermark element inside the template would bring back the v0.47 invisible-text defect');
check('template root is still the bare PART_ContentHost ScrollViewer',
  tpl.includes('<ScrollViewer x:Name="PART_ContentHost"'),
  'no Grid/Border/Watermark sibling added around the host');

// --- (a2) i18n keys exist in all 4 languages (no new strings needed). ---
for (const lang of ['en', 'ur', 'bn', 'es']) {
  const s = fs.readFileSync(path.join(stringsDir, `Strings.${lang}.xaml`), 'utf8');
  check(`Ph_SearchAccounts + Ph_SearchLogs exist in ${lang}`,
    s.includes('x:Key="Ph_SearchAccounts"') && s.includes('x:Key="Ph_SearchLogs"'),
    'placeholder text is translated in every language');
}

// --- Version. ---
check('VERSION is 0.52', ver === '0.52', `got ${ver}`);
check('AppVersion Display is v0.52', av.includes('Display = "v0.52"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
