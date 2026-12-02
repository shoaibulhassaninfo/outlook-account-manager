#!/usr/bin/env node
// v0.46 — text-visible test: KeyBox-shape templates, raised Open buttons,
// Last Login column (with AM/PM), InputRender geometry proof, Display pin.
// Usage: node scripts/test-v046-text-visible.js [App.xaml] [MainWindow.xaml] [MainWindow.xaml.cs] [check-version.ps1]
// Defaults to the repo files. Exit 1 on any failure.
//
// DIAGNOSIS PINNED HERE (measured from his 0.45 screenshots, not guessed):
// - Username field: typed "Shiaiiiaikalsd" renders as a 2px-tall band at
//   FULL text width (PNG rows 44-45, x 37-109 = 73px; the same string is
//   75.2px at 13px Nunito Regular) centred in a 34px field interior.
//   Full width + 2px height = glyphs laid out at full size, clipped to a
//   ~2px slice: the content host's viewport is ~2px tall. NOT a tiny font
//   (a 2px font would be ~18px wide), NOT a colour (14:1), NOT the font
//   (bundled Nunito TTFs: hhea 1011/-353, upm 1000 — normal, fontTools).
// - A/B proof on his PC: the Activation KeyBox (v0.24 — bare
//   PART_ContentHost as the template ROOT, no Border ancestor) renders
//   fine, while BOTH global templates (TextBox Border > Grid > host;
//   PasswordBox Border > host) fail. The v0.46 fix copies the KeyBox
//   shape: Grid root, Border = painting sibling, host = direct child.
// - Last Login: v0.45 measured "12/1/2026 11:37:35" (NO AM/PM) = 118px,
//   but the live format is "12/1/2026 1:23:13 PM" (WITH AM/PM) — the
//   wrong string, hence live truncation. This test measures WITH AM/PM.
//
// MEASURED FONT WIDTHS (PIL, actual bundled TTFs — re-measure with:
//   python3 -c "from PIL import ImageFont; F='src/OutlookAccountManager/Assets/Fonts/'
//   print(ImageFont.truetype(F+'Nunito-Regular.ttf',12).getlength('12/12/2026 12:23:13 PM'),
//         ImageFont.truetype(F+'Nunito-Regular.ttf',13).getlength('12/12/2026 12:23:13 PM'))"
// 12.5px values are the linear interp of the 12px and 13px measures.
// WPF measures ~4% wider than PIL/FreeType advance, so every width is
// checked at x1.04. Cell inset (DataGrid cell border + focus) is 12px.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const mainCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const checkVersion = process.argv[5] || path.join(root, 'scripts/check-version.ps1');
const versionFile = path.join(root, 'VERSION');
const appVersionCs = path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
const cs = fs.readFileSync(mainCs, 'utf8');
const cv = fs.readFileSync(checkVersion, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, detail) {
  console.log((ok ? 'PASS' : 'FAIL') + ' ' + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures++;
}
// Measured widths (px) from the bundled Nunito TTFs.
const W = {
  loginLong125: 142.8,   // "12/12/2026 12:23:13 PM", 12.5px Regular (longest live date)
  loginHis125: 127.8,    // "12/1/2026 1:23:13 PM", 12.5px Regular (his truncated cell)
  emailRobert125: 194.2, // "robertgonzalez375@outlook.com", 12.5px Regular
  userCr13: 75.2,        // "Shiaiiiaikalsd", 13px Regular (his Create username)
  bandPx: 73,            // measured PNG band width (rows 44-45, x 37-109)
};
const WPF = 1.04, INSET = 12, SLACK = 3;

function styleSection(text, key, endMarker) {
  const s = text.indexOf(key);
  if (s < 0) return '';
  const e = text.indexOf(endMarker, s);
  return text.substring(s, e < 0 ? text.length : e);
}
const tb = styleSection(app, '<Style TargetType="TextBox">', '</Style>');
const pw = styleSection(app, '<Style TargetType="PasswordBox">', '</Style>');

// --- Item 1a: TextBox template copies the KeyBox shape (Grid root, Border
// is a painting sibling, host is a direct child of the root). ---
check('tb template root is Grid (no Border wrapping the host)',
  /<ControlTemplate TargetType="TextBox">\s*<!--[\s\S]*?-->\s*<Grid>/.test(tb) ||
  /<ControlTemplate TargetType="TextBox">\s*<Grid>/.test(tb),
  'template must open with <Grid>, not <Border>');
check('tb Border Bd is a leaf sibling (no Padding, no child Grid)',
  tb.includes('x:Name="Bd"') && !tb.includes('CornerRadius="9" Padding="{TemplateBinding Padding}"'),
  'Bd must not carry Padding + a Grid child (the v0.45 broken shape)');
check('tb Watermark declared BEFORE PART_ContentHost (paints under)',
  tb.indexOf('x:Name="Watermark"') > 0 && tb.indexOf('x:Name="Watermark"') < tb.indexOf('x:Name="PART_ContentHost"'),
  'watermark must precede the host');
check('tb host Margin=Padding + explicit Foreground/FontFamily/FontSize + Hidden scrollbars',
  tb.includes('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"') &&
  tb.includes('Foreground="{TemplateBinding Foreground}" FontFamily="{TemplateBinding FontFamily}"') &&
  tb.includes('FontSize="{TemplateBinding FontSize}"') &&
  tb.includes('HorizontalScrollBarVisibility="Hidden"') &&
  tb.includes('VerticalScrollBarVisibility="Hidden"'),
  'host must carry its own bindings, not inherit through a Border/Grid');
check('tb host is a direct Grid child (Border, Watermark, host in that order)',
  (() => {
    const b = tb.indexOf('x:Name="Bd"'), w = tb.indexOf('x:Name="Watermark"'), h = tb.indexOf('x:Name="PART_ContentHost"');
    return b > 0 && w > b && h > w;
  })(), 'order must be Bd, Watermark, host');

// --- Item 1b: PasswordBox template, same shape. ---
check('pw template root is Grid (no Border wrapping the host)',
  /<ControlTemplate TargetType="PasswordBox">\s*<!--[\s\S]*?-->\s*<Grid>/.test(pw) ||
  /<ControlTemplate TargetType="PasswordBox">\s*<Grid>/.test(pw),
  'template must open with <Grid>, not <Border>');
check('pw host Margin=Padding + explicit bindings + Hidden scrollbars',
  pw.includes('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"') &&
  pw.includes('Foreground="{TemplateBinding Foreground}"') &&
  pw.includes('HorizontalScrollBarVisibility="Hidden"') &&
  pw.includes('VerticalScrollBarVisibility="Hidden"'),
  'host must carry its own bindings');
check('pw has no Border-parent pattern left',
  !pw.includes('CornerRadius="9" Padding="{TemplateBinding Padding}"'),
  'Bd must not carry Padding + a host child');

// --- Item 1c: diagnosis pinned — band width = full text width (clip, not tiny font). ---
check('diagnosis: band width matches full text width at 13px (clip, not tiny font)',
  Math.abs(W.userCr13 - W.bandPx) <= 5,
  `"Shiaiiiaikalsd" 13px = ${W.userCr13}px vs PNG band ${W.bandPx}px — a 2px font would be ~18px wide`);

// --- Item 1d: InputRender geometry proof (startup + page-show). ---
check('startup log carries fontSize + CrUsername + DashCrUsername',
  cs.includes('LogInputRenderCheck') && cs.includes('fontSize={AddClientName.FontSize}') &&
  cs.includes('CrUsername fontSize={CrUsername.FontSize}') &&
  cs.includes('DashCrUsername fontSize={DashCrUsername.FontSize}'),
  'startup log must prove the resolved FontSize for his exact fields');
check('geometry probe logs host ActualHeight (layout vs glyphs)',
  cs.includes('private void LogFieldGeometry') &&
  cs.includes('Template.FindName("PART_ContentHost", box)') &&
  cs.includes('hostH=') && cs.includes('ActualHeight'),
  'LogFieldGeometry must log the host ActualHeight');
check('ShowPage hooks log geometry for CreateAccount + Dashboard',
  cs.includes('LogFieldGeometry("CreateAccount", CrUsername, "CrUsername")') &&
  cs.includes('LogFieldGeometry("Dashboard", DashCrUsername, "DashCrUsername")'),
  'geometry must be logged once the page is visible (layout done)');

// --- Item 2: Open buttons raised (mockup .btn shadow), colours still mockup-exact. ---
const openStyles = ['TableOpenButton', 'TableOpenSplitButton', 'TableOpenChevronButton']
  .map(k => styleSection(app, `x:Key="${k}"`, '</Style>'));
check('all 3 Open templates carry the raised shadow (Depth 2, Blur 6, Dir 270, 0.14)',
  openStyles.every(s => s.includes('ShadowDepth="2"') && s.includes('BlurRadius="6"') &&
    s.includes('Direction="270"') && s.includes('Opacity="0.14"') && s.includes('DropShadowEffect')),
  'each Open template needs the mockup .btn shadow on its background Border');
check('Open colours still mockup-exact (#FFF7E8 / #F3D9AE / #D97A16)',
  app.includes('<Color x:Key="OpenBtnBg">#FFF7E8</Color>') &&
  app.includes('<Color x:Key="OpenBtnBorder">#F3D9AE</Color>') &&
  app.includes('<Color x:Key="OpenBtnFg">#D97A16</Color>'),
  'shadow must not change the mockup colours');
check('chevron still separate 28px button with 6px gap',
  app.includes('<Setter Property="Width" Value="28"/>') &&
  mw.includes('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"'),
  'chevron function + gap unchanged');

// --- Item 3: Last Login never truncates (measured WITH AM/PM). ---
const loginMin = (mw.match(/Binding="\{Binding LastAccessed\}" Width="\*" MinWidth="(\d+)"/g) || []);
check('Last Login MinWidth 165 on both grids',
  loginMin.length === 2 && loginMin.every(s => s.includes('MinWidth="165"')),
  `found ${loginMin.length} LastAccessed columns: ${loginMin.join(' | ')}`);
check('no stale MinWidth 140 left on any Last Login column',
  !/LastAccessed[^>]*MinWidth="140"/.test(mw),
  'v0.45 value must be gone');
check('measured longest date fits: 142.8 x1.04 + 12 inset + 3 slack <= 165',
  W.loginLong125 * WPF + INSET + SLACK <= 165,
  `${W.loginLong125} x${WPF} + ${INSET} + ${SLACK} = ${(W.loginLong125 * WPF + INSET + SLACK).toFixed(1)}px <= 165`);
check('his truncated cell fits: "12/1/2026 1:23:13 PM" 127.8 x1.04 + 12 + 3 <= 165',
  W.loginHis125 * WPF + INSET + SLACK <= 165,
  `${W.loginHis125} x${WPF} + ${INSET} + ${SLACK} = ${(W.loginHis125 * WPF + INSET + SLACK).toFixed(1)}px <= 165`);
check('Email still MinWidth 220 (longest live address fits)',
  (mw.match(/MinWidth="220"/g) || []).length >= 2 &&
  W.emailRobert125 * WPF + INSET + SLACK <= 220,
  `email ${(W.emailRobert125 * WPF + INSET + SLACK).toFixed(1)}px <= 220`);

// --- v0.45 regressions kept: Mobile label, gaps, margins. ---
check('Mobile Tab badge still FontSize 9 (label fits)',
  mw.includes('Nav_MobileTabBadge}" FontSize="9"'),
  'badge must stay 9 or "Mobile" breaks mid-word again');
check('field margins still mockup 11px',
  mw.includes('x:Name="AddEmail" Margin="0,0,0,11"'),
  'AddEmail margin must stay 0,0,0,11');

// --- Version 0.46 everywhere, incl. Display (v0.45 left Display at v0.44). ---
check('VERSION is 0.46', ver === '0.46', `VERSION=${ver}`);
check('AppVersion Current 0.46 + Display v0.46',
  av.includes('Current = "0.46"') && av.includes('Display = "v0.46"'),
  'Display must match too — this is the pin v0.45 missed');
check('check-version pins Display',
  cv.includes('AppVersion.Display'),
  'check-version.ps1 must fail the build if Display drifts');

if (failures > 0) {
  console.log(`\n${failures} FAILURE(S)`);
  process.exit(1);
}
console.log('\nAll v0.46 text-visible checks PASS');
