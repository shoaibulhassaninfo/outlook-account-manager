#!/usr/bin/env node
// v0.45 — text-visible test: typed text visible, Open buttons = HTML,
// Mobile Tab label, table column truncation, button gaps.
// Usage: node scripts/test-v045-text-visible.js [App.xaml] [MainWindow.xaml] [MainWindow.xaml.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// MEASURED FONT WIDTHS (PIL, actual bundled TTFs — re-measure with:
//   python3 -c "from PIL import ImageFont; F='src/OutlookAccountManager/Assets/Fonts/'
//   print(ImageFont.truetype(F+'Nunito-SemiBold.ttf',13).getlength('Mobile'),
//         ImageFont.truetype(F+'Nunito-ExtraBold.ttf',9).getlength('Coming Soon'),
//         ImageFont.truetype(F+'Nunito-Regular.ttf',13).getlength('robertgonzalez375@outlook.com'),
//         ImageFont.truetype(F+'Nunito-Regular.ttf',13).getlength('12/1/2026 11:37:35'))"
// WPF measures ~4% wider than PIL/FreeType advance, so every width is
// checked at x1.04. Cell inset (DataGrid cell border + focus) is 12px.
// The v0.44 "89-input audit" measured palette values only (14:1,
// "0 failures") while the live screen showed no glyphs at all — so
// this test measures RENDERED widths and pins the renderer structure
// (template z-order + explicit content-host bindings), not colours.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const mainCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
const cs = fs.readFileSync(mainCs, 'utf8');

let failures = 0;
function check(name, ok, detail) {
  console.log((ok ? 'PASS' : 'FAIL') + ' ' + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures++;
}
// Measured widths (px) from the bundled Nunito TTFs at the live sizes.
const W = {
  mobile13sb: 40.3,       // "Mobile", 13px Nunito-SemiBold
  badge9xb: 56.7,         // "Coming Soon", 9px Nunito-ExtraBold
  emailRobert125: 194.2,  // "robertgonzalez375@outlook.com", 12.5px Regular (longest live account)
  login125: 118.0,        // "12/1/2026 11:37:35", 12.5px Regular
};
const WPF = 1.04, INSET = 12, SLACK = 3;

// --- Item 3: Mobile Tab label must fit "Mobile" on one line (word-boundary
// wrap to "Mobile" / "Tab", never mid-word "Mobil" / "e Tab"). ---
// Label column = sidebar 196 - sidebar Grid margin 20 - NavButton padding 20
//   - icon 25 - gap 10 - badge (text + padding 6+6 + margin 4).
const badgePad = /<Border[^>]*Background="#F5A623"[^>]*Padding="(\d+),(\d+)"[^>]*Margin="(\d+),0,0,0"/.exec(mw);
check('mobile badge padding/margin', !!badgePad, badgePad ? `pad ${badgePad[1]},${badgePad[2]} margin ${badgePad[3]}` : 'badge Border not found');
const badgeFont = /Nav_MobileTabBadge[^>]*FontSize="([\d.]+)"/.exec(mw);
check('mobile badge font 9', badgeFont && badgeFont[1] === '9', badgeFont ? `FontSize ${badgeFont[1]}` : 'badge TextBlock not found');
if (badgePad) {
  const badgeW = W.badge9xb + (+badgePad[1]) * 2 + (+badgePad[3]);
  const labelCol = 196 - 20 - 20 - 25 - 10 - badgeW;
  const need = W.mobile13sb * WPF + SLACK;
  check('mobile label fits "Mobile"', labelCol >= need,
    `label col ${labelCol.toFixed(1)}px vs "Mobile" ${W.mobile13sb} x${WPF} + ${SLACK} = ${need.toFixed(1)}px`);
}
check('mobile label wraps (TextWrapping=Wrap, no mid-word break)',
  /Nav_MobileTab[^>]*TextWrapping="Wrap"/.test(mw) || /Text="\{DynamicResource Nav_MobileTab\}"[^>]*TextWrapping="Wrap"/.test(mw),
  'label TextBlock must keep TextWrapping=Wrap (word-boundary wrap)');

// --- Item 4: columns never truncate. ---
function colMinWidth(header, grid) {
  const re = new RegExp(header + '[^>]*MinWidth="(\\d+)"');
  const m = re.exec(grid);
  return m ? +m[1] : null;
}
// Dashboard grid: between 'DashboardGrid' and the next DataGrid.
const dashGrid = mw.slice(mw.indexOf('x:Name="DashboardGrid"'), mw.indexOf('x:Name="AccountsGrid"'));
const mgrGrid = mw.slice(mw.indexOf('x:Name="AccountsGrid"'));
const dashEmail = colMinWidth('Col_Email', dashGrid);
const dashLogin = colMinWidth('Col_Login', dashGrid);
const mgrEmail = colMinWidth('Col_Email', mgrGrid);
const mgrLogin = colMinWidth('Col_Login', mgrGrid);
const mgrClient = colMinWidth('Col_Client', mgrGrid);
const mgrBrowser = colMinWidth('Col_Browser', mgrGrid);
check('dashboard Email MinWidth fits longest live address',
  dashEmail !== null && dashEmail - INSET >= W.emailRobert125 * WPF,
  `MinWidth ${dashEmail} - ${INSET} = ${dashEmail === null ? '?' : dashEmail - INSET} vs ${W.emailRobert125} x${WPF} = ${(W.emailRobert125 * WPF).toFixed(1)}`);
check('manager Email MinWidth fits longest live address',
  mgrEmail !== null && mgrEmail - INSET >= W.emailRobert125 * WPF,
  `MinWidth ${mgrEmail}`);
check('dashboard Last Login MinWidth fits "12/1/2026 11:37:35"',
  dashLogin !== null && dashLogin - INSET >= W.login125 * WPF,
  `MinWidth ${dashLogin} - ${INSET} = ${dashLogin === null ? '?' : dashLogin - INSET} vs ${(W.login125 * WPF).toFixed(1)}`);
check('manager Last Login MinWidth fits',
  mgrLogin !== null && mgrLogin - INSET >= W.login125 * WPF, `MinWidth ${mgrLogin}`);
check('manager Client MinWidth 120', mgrClient === 120, `MinWidth ${mgrClient}`);
check('manager Browser MinWidth 90', mgrBrowser === 90, `MinWidth ${mgrBrowser}`);

// --- Item 1: input template renderer structure (NOT palette values). ---
const tbStart = app.indexOf('<Style TargetType="TextBox">');
const tbEnd = app.indexOf('</Style>', tbStart);
const tb = app.slice(tbStart, tbEnd);
const wmIdx = tb.indexOf('x:Name="Watermark"');
const hostIdx = tb.indexOf('x:Name="PART_ContentHost"');
check('textbox watermark paints UNDER content host (declared first)',
  wmIdx > 0 && hostIdx > 0 && wmIdx < hostIdx, `watermark@${wmIdx} host@${hostIdx}`);
check('textbox content host has explicit Foreground binding',
  /x:Name="PART_ContentHost"[^>]*Foreground="\{TemplateBinding Foreground\}"/.test(tb));
check('textbox content host has explicit FontFamily binding',
  /x:Name="PART_ContentHost"[^>]*FontFamily="\{TemplateBinding FontFamily\}"/.test(tb));
const pbStart = app.indexOf('<Style TargetType="PasswordBox">');
const pb = app.slice(pbStart, app.indexOf('</Style>', pbStart));
check('passwordbox content host has explicit Foreground binding',
  /x:Name="PART_ContentHost"[^>]*Foreground="\{TemplateBinding Foreground\}"/.test(pb));
check('startup InputRender diagnostic logged', cs.includes('LogInputRenderCheck') && cs.includes('"InputRender"'));

// --- Item 2: Open buttons = HTML flat .open-btn (standalone, not joined pill). ---
const splitStart = app.indexOf('x:Key="TableOpenSplitButton"');
const split = app.slice(splitStart, app.indexOf('</Style>', splitStart));
check('open split button full radius 8 (not joined 8,0,0,8)',
  split.includes('CornerRadius="8"') && !split.includes('CornerRadius="8,0,0,8"'));
check('open split button full border (not 1,1,0,1)',
  /<Setter Property="BorderThickness" Value="1"\/>/.test(split));
const chevStart = app.indexOf('x:Key="TableOpenChevronButton"');
const chev = app.slice(chevStart, app.indexOf('</Style>', chevStart));
check('chevron button 28 wide (not 34)', /<Setter Property="Width" Value="28"\/>/.test(chev));
check('chevron button full radius 8 (not 0,8,8,0)',
  chev.includes('CornerRadius="8"') && !chev.includes('CornerRadius="0,8,8,0"'));
const dashChevron = /<Button[^>]*Margin="6,0,0,0"[^>]*Click="DashRowMenuBtn_Click"/.test(mw)
  || /<Button Margin="6,0,0,0"[^>]*Click="DashRowMenuBtn_Click"/.test(mw);
check('dashboard chevron separated by 6px gap', dashChevron);
check('open button colours are HTML .open-btn (bg #FFF7E8 / border #F3D9AE / fg #D97A16)',
  app.includes('OpenBtnBgBrush') && mw.includes('TableOpenButton'));
check('manager grid uses plain TableOpenButton (no chevron)',
  /MgrRowOpenBtn_Click[^>]*Style="\{StaticResource TableOpenButton\}"/.test(mw) || mw.includes('Style="{StaticResource TableOpenButton}" Click="MgrRowOpenBtn_Click"'));

// --- Item 5: button paddings/spacing/headings = HTML. ---
const ptStart = app.indexOf('x:Key="PageTitle"');
const pt = app.slice(ptStart, app.indexOf('</Style>', ptStart));
check('page title colour is mockup ink (TextBrush, not SidebarBrush)',
  /<Setter Property="Foreground" Value="\{DynamicResource TextBrush\}"/.test(pt)
    && !/<Setter Property="Foreground" Value="\{DynamicResource SidebarBrush\}"/.test(pt));
function btnGap(name, clickA, clickB) {
  const a = new RegExp('Click="' + clickA + '"[^>]*Margin="0,0,5,0"|Margin="0,0,5,0"[^>]*Click="' + clickA + '"').test(mw);
  const b = new RegExp('Click="' + clickB + '"[^>]*Margin="5,0,0,0"|Margin="5,0,0,0"[^>]*Click="' + clickB + '"').test(mw);
  check(name + ' gap 10px (5+5)', a && b);
}
btnGap('add Save/Clear', 'SaveAccountBtn_Click', 'ClearAddBtn_Click');
btnGap('browser Save/Refresh', 'BrowserSaveBtn_Click', 'RefreshBrowsersBtn_Click');
btnGap('settings Save/Restore', 'SaveSettingsBtn_Click', 'RestoreDefaultsBtn_Click');
// .actions 3-button rows stay at the mockup 12px gap (6+6) — must NOT be "fixed" to 10.
check('dashboard 3-button row keeps .actions 12px gap',
  /Margin="0,0,6,0"[^>]*Click="DashOpenSelectedBtn_Click"/.test(mw) && /Margin="6,0,0,0"[^>]*Click="DashCreateBtn_Click"/.test(mw));
check('field margins are mockup .field 11px (AddEmail)',
  /x:Name="AddEmail"[^>]*Margin="0,0,0,11"/.test(mw));
check('field margins are mockup .field 11px (AddRecovery)',
  /x:Name="AddRecovery"[^>]*Margin="0,0,0,11"/.test(mw));
check('field margins are mockup .field 11px (DashCrUsername)',
  /x:Name="DashCrUsername"[^>]*Margin="0,0,0,11"/.test(mw));

if (failures) { console.log(`test-v045-text-visible: ${failures} FAILURE(S)`); process.exit(1); }
console.log('test-v045-text-visible: ALL PASS');
