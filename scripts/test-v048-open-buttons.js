#!/usr/bin/env node
// v0.49 — Open buttons = mockup flat pills (his 08:43 EST order, FINAL) + row fits the button.
// Usage: node scripts/test-v048-open-buttons.js [App.xaml] [MainWindow.xaml]
//        [mockup.html] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// DIAGNOSIS PINNED HERE (pixel-measured from his live 0.47 screenshot
// image-fd38b886.png, 1053x454 — NOT guessed):
// - Row pitch 40px (separator h-lines y=155,187,227,267,307,347,387). Orange
//   button bands y=199-215, 239-255, 279-295, 319-335, 359-375 -> only ~17px
//   of the 28px button visible (top ~60%, "Open" text half-sliced); the
//   chevron is NOT visible at all.
// - ROOT CAUSE: global DataGrid style sets RowHeight="40" (App.xaml) and the
//   cell template DarkGridCell sets Padding="10,11" (22px vertical inset)
//   -> only 40-22 = 18px of content height for a 28px button/chevron.
//   The v0.47 column math (762 <= 767) was ALSO wrong: it measured only the
//   table's minimum column total, never the row-height slot.
// - FIX: RowHeight 40 -> 52 (slot 52-22 = 30 >= 28 button/chevron, 1px each
//   side; mockup row pitch ~51). Action column 120 -> 128 on BOTH grids
//   (Urdu split "Kholein" 43.7px at 12px ExtraBold + 28px chevron + 6px gap
//   + 20px cell padding = 103.7 x1.04 + 20 = ~127.8). The Manager grid had
//   NO chevron at all (single button) — it gets the Dashboard split.
// - v0.49 REVERT (his 08:43 EST order, FINAL — screenshot image-0ffeb5df.png):
//   the orange gradient is WRONG ("tune button ko color wala bana diya hai,
//   usko sahi kar") — the v0.47 gradient was an overcorrection of the v0.46
//   "pale" complaint. Open buttons are the mockup flat pills again, exactly
//   per .open-btn CSS (#FFF7E8 / #F3D9AE / #D97A16, radius 8, hover #FDF0D5),
//   via the theme-aware OpenBtn*Brush tokens. The mockup is reverted too.
//   Honest note: light #D97A16 on #FFF7E8 = 2.92:1 (the mockup's own value,
//   ordered) — the v0.47/v0.48 >= 3:1 pins must NOT be re-imposed here.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const mockup = process.argv[4] || path.join(root, '..', 'your_files/dashboard-clean-redesign/dashboard-clean-redesign.html');
const versionFile = process.argv[5] || path.join(root, 'VERSION');
const appVersionCs = process.argv[6] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
// CI FIX (v0.48 CI failure, run 46889240108): the mockup lives OUTSIDE
// the repo (~/workspace/your_files/...) — it exists on the dev machine
// but NOT on CI, so a bare readFileSync here crashed with ENOENT and
// failed the whole gate (check-text-visible). When the file is missing,
// SKIP the two mockup-dependent checks (section 2f) loudly and run every
// in-repo check; when it IS present, the comparison still runs in full.
let mk = null;
if (fs.existsSync(mockup)) { mk = fs.readFileSync(mockup, 'utf8'); }
else { console.log('SKIP mockup checks — mockup file not found (CI: the mockup lives outside the repo): ' + mockup); }
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, detail) {
  console.log((ok ? 'PASS' : 'FAIL') + ' ' + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures++;
}
function styleSection(text, key) {
  const s = text.indexOf(key);
  if (s < 0) return '';
  const e = text.indexOf('</Style>', s);
  return text.substring(s, e < 0 ? text.length : e);
}
// Setter form: <Setter Property="X" Value="..."/> (NOT an attribute).
function setter(block, prop) {
  const m = block.match(new RegExp('Property="' + prop + '" Value="([^"]+)"'));
  return m ? m[1] : null;
}
// Minimum width of a column: fixed Width, or MinWidth when Width is a star.
function colMin(block, resKey) {
  const i = block.indexOf('Header="{DynamicResource ' + resKey + '}"');
  if (i < 0) return null;
  const seg = block.substring(i, i + 400);
  const w = (seg.match(/Width="([^"]+)"/) || [])[1];
  if (w === undefined) return null;
  if (w.includes('*')) {
    const mw2 = (seg.match(/MinWidth="(\d+)"/) || [])[1];
    return mw2 ? +mw2 : null;
  }
  return +w;
}
function gridBlock(name) {
  const i = mw.indexOf('x:Name="' + name + '"');
  if (i < 0) return '';
  const e = mw.indexOf('</DataGrid>', i);
  return mw.substring(i, e < 0 ? mw.length : e);
}
// Measured widths (bundled Nunito TTFs, PIL): "Open" 12px ExtraBold 30.6px,
// "Kholein" 43.7px, "Login Required" 11px ExtraBold 78.9px (pill 96.9px),
// "Robert Gonzalez" 12.5px Regular 93.1px, longest login 142.8px.
// WPF measures ~4% wider than PIL; DataGrid cell inset is 20px.
const WPF = 1.04, CELLPAD = 20;

// --- Item 2a: row height fits the button (the root cause). ---
const gridStyle = styleSection(app, '<Style TargetType="DataGrid">');
const rowH = setter(gridStyle, 'RowHeight');
const cellStyle = styleSection(app, 'x:Key="DarkGridCell"');
const pad = setter(cellStyle, 'Padding');
const padV = pad ? 2 * (+pad.split(',')[1]) : null;
check('DataGrid RowHeight is 52 (was 40 — the clip)',
  rowH === '52', `got RowHeight=${rowH}`);
check('DarkGridCell vertical Padding is still 10,11 (the slot math assumes it)',
  pad === '10,11', `got Padding ${pad}`);
const slot = rowH !== null && padV !== null ? (+rowH) - padV : null;
check('row content slot (RowHeight - cell padding) is >= 28px button height',
  slot !== null && slot >= 28, `slot = ${rowH} - ${padV} = ${slot}px (0.47: 40 - 22 = 18px — the button clipped to ~17px live)`);
check('slot leaves 1px breathing room each side (30 = 28 + 2)',
  slot === 30, `slot ${slot}px — mockup row pitch is ~51, so 52 keeps the mockup look`);

// --- Item 2b: button + chevron sizes. ---
const openStyle = styleSection(app, 'x:Key="TableOpenButton"');
const splitStyle = styleSection(app, 'x:Key="TableOpenSplitButton"');
const chevStyle = styleSection(app, 'x:Key="TableOpenChevronButton"');
check('TableOpenButton MinHeight 28 + Padding 12,4',
  setter(openStyle, 'MinHeight') === '28' && setter(openStyle, 'Padding') === '12,4',
  'the 28px button must fit the 30px slot');
check('TableOpenSplitButton inherits TableOpenButton (MinHeight 28 + Padding 12,4 via BasedOn)',
  splitStyle.includes('BasedOn="{StaticResource TableOpenButton}"'),
  'the split Open is the same 28px tall — it inherits, it does not repeat the setters');
check('TableOpenChevronButton Width 28 (square 28x28; MinHeight 28 inherited)',
  setter(chevStyle, 'Width') === '28',
  'the chevron is 28px wide and 28px tall — it fits the slot exactly');
check('chevron has a 6px gap from the Open button (Margin 6,0,0,0)',
  (mw.match(/Margin="6,0,0,0" Style="\{StaticResource TableOpenChevronButton\}"/g) || []).length === 2,
  'the 6px gap is part of the measured 128px Action column — on BOTH grids');

// --- Item 2c: flat pill (v0.49 — his 08:43 EST order, FINAL). The v0.47
// orange gradient was an overcorrection of the v0.46 "pale" complaint;
// the mockup flat pill is the order now, exactly per .open-btn CSS.
check('Open buttons are the mockup flat pill (OpenBtn*Brush, NOT the gradient)',
  openStyle.includes('Background" Value="{DynamicResource OpenBtnBgBrush}"') &&
  openStyle.includes('Foreground" Value="{DynamicResource OpenBtnFgBrush}"') &&
  openStyle.includes('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"') &&
  openStyle.includes('Background" Value="{DynamicResource OpenBtnHoverBrush}"') &&
  splitStyle.includes('BasedOn="{StaticResource TableOpenButton}"'),
  'the orange gradient was reverted per his 08:43 EST order — do not reintroduce it');
check('Open templates carry NO DropShadowEffect (the mockup .open-btn is flat)',
  !openStyle.includes('DropShadowEffect') && !splitStyle.includes('DropShadowEffect') && !chevStyle.includes('DropShadowEffect'),
  'v0.46 shadow removed with the gradient');
check('chevron is the SAME flat pill (cream bg, #F3D9AE border, #D97A16 glyph)',
  setter(chevStyle, 'Background') === '{DynamicResource OpenBtnBgBrush}' &&
  setter(chevStyle, 'BorderBrush') === '{DynamicResource OpenBtnBorderBrush}' &&
  setter(chevStyle, 'Foreground') === '{DynamicResource OpenBtnFgBrush}',
  'chevron colours are the flat pill (gate check-buttons-html-parity pins the same)');
check('chevron glyph is static Fill #D97A16 (not a theme brush that washes out in Dark)',
  mw.includes('GeoChevronDown}" Fill="#D97A16"'),
  'the #F5B74B theme brush washed out on the white chevron in Dark (v0.47 gate Rule 9)');

// --- Item 2d: Action columns fit the split + chevron, both grids. ---
const dashGrid = gridBlock('DashboardGrid');
const mgrGrid = gridBlock('AccountsGrid');
const dashAction = colMin(dashGrid, 'Dash_ColAction');
const mgrAction = colMin(mgrGrid, 'Dash_ColAction');
check('Dashboard Action column is 128',
  dashAction === 128, `got ${dashAction} — Urdu split needs ~127.8 (Kholein 43.7 + chevron 28 + gap 6 + 20 pad, x1.04)`);
check('Manager Action column is 128',
  mgrAction === 128, `got ${mgrAction} — Manager had no chevron before; same width as Dashboard`);
check('Manager Action cell HAS the split button + chevron (was a lone button)',
  mgrGrid.includes('TableOpenSplitButton') && mgrGrid.includes('TableOpenChevronButton') &&
  mgrGrid.includes('MgrRowOpenBtn_Click') && mgrGrid.includes('MgrRowMenuBtn_Click'),
  'the Manager chevron handler (MgrRowMenuBtn_Click) existed in code-behind — now it is in the cell');
check('Dashboard Action cell has split + chevron + 6px gap',
  dashGrid.includes('TableOpenSplitButton') && dashGrid.includes('TableOpenChevronButton') &&
  dashGrid.includes('DashRowOpenBtn_Click') && dashGrid.includes('DashRowMenuBtn_Click'),
  'the split is the same shape on both grids');

// --- Item 2e: column totals fit his 1365 window (measured, not assumed). ---
const dashCols = { '#': colMin(dashGrid, 'Col_Num'), Client: colMin(dashGrid, 'Col_Client'), Email: colMin(dashGrid, 'Col_Email'), Status: colMin(dashGrid, 'Col_Status'), 'Last Login': colMin(dashGrid, 'Col_Login'), Action: dashAction };
const dashTotal = Object.values(dashCols).reduce((a, b) => a + (b || 0), 0);
check('Dashboard columns: # 32 / Client 115 / Email 207 / Status 118 / Last Login 165 / Action 128',
  dashCols['#'] === 32 && dashCols.Client === 115 && dashCols.Email === 207 &&
  dashCols.Status === 118 && dashCols['Last Login'] === 165 && dashAction === 128,
  `got ${JSON.stringify(dashCols)}`);
check('Dashboard minimum column total 765 <= 767 available at his 1365 window',
  dashTotal === 765 && dashTotal <= 767,
  `total ${dashTotal} — Email is a star column, so MinWidth is only the overflow floor; the refit keeps 2px slack`);
const mgrCols = { '#': colMin(mgrGrid, 'Col_Num'), Client: colMin(mgrGrid, 'Col_Client'), Email: colMin(mgrGrid, 'Col_Email'), Status: colMin(mgrGrid, 'Col_Status'), Browser: colMin(mgrGrid, 'Col_Browser'), '2FA': colMin(mgrGrid, 'Col_TwoFactor'), 'Last Login': colMin(mgrGrid, 'Col_Login'), Action: mgrAction };
const mgrCheck = (mgrGrid.match(/<DataGridTemplateColumn Width="40">/g) || []).length;
const mgrTotal = 40 + Object.values(mgrCols).reduce((a, b) => a + (b || 0), 0);
check('Manager minimum column total 973 <= 1019 (screenshot-proven grid width)',
  mgrTotal === 973 && mgrTotal <= 1019 && mgrCheck === 1,
  `got ${mgrTotal} (checkbox 40 + ${JSON.stringify(mgrCols)})`);
check('Status 118 fits the "Login Required" pill (96.9px content x1.04 + 20 pad = ~120.8 incl. slack)',
  dashCols.Status === 118,
  'v0.47 Status 108 clipped the pill — the 118 restores it');

// --- Item 2f: mockup in sync (flat pill again, v0.49). ---
// SKIPPED (not failed) when the mockup file is absent — it lives outside
// the repo, so CI never has it; the in-repo checks above are the gate.
if (mk === null) {
  console.log('SKIP mockup .open-btn is the flat pill — mockup file absent');
  console.log('SKIP mockup .open-btn hover is #FDF0D5 — mockup file absent');
} else {
  check('mockup .open-btn is the flat pill (cream bg, #F3D9AE border, #D97A16 text)',
    mk.includes('border:1px solid #F3D9AE') && mk.includes('background:#FFF7E8') && mk.includes('color:#D97A16'),
    'the mockup must show what the live tool shows — the gradient is gone');
  check('mockup .open-btn hover is #FDF0D5',
    mk.includes('.open-btn:hover{ background:#FDF0D5; }'),
    'hover must match the live OpenBtnHoverBrush (light)');
}

// --- Version. ---
check('VERSION is 0.51', ver === '0.51', `got ${ver}`);
check('AppVersion Display is v0.51', av.includes('Display = "v0.51"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
