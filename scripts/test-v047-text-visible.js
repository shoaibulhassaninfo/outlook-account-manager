#!/usr/bin/env node
// v0.47 — text-visible test: bare-host KeyBox templates (decisive experiment),
// orange-gradient Open buttons + white chevron, Dashboard Action column
// (chevron no longer clipped), Last Login kept at 165, version 0.47.
// Usage: node scripts/test-v047-text-visible.js [App.xaml] [MainWindow.xaml] [MainWindow.xaml.cs] [check-version.ps1]
// Defaults to the repo files. Exit 1 on any failure.
//
// DIAGNOSIS PINNED HERE (measured from his screenshots, not guessed):
// - Username field: typed "Shiaiiiaikalsd" renders as a 2px-tall band at
//   FULL text width (PNG rows 44-45, x 37-109 = 73px; the same string is
//   75.2px at 13px Nunito Regular) centred in a 34px field interior.
//   Full width + 2px height = glyphs laid out at full size, clipped to a
//   ~2px slice. NOT a tiny font (a 2px font would be ~18px wide), NOT a
//   colour (14:1), NOT the font (bundled Nunito TTFs: hhea 1011/-353,
//   upm 1000 — normal, fontTools).
// - v0.46 Border-ancestor theory DISPROVEN live (version CONFIRMED 0.46):
//   templates rebuilt in "KeyBox shape" (Grid root + Border painting
//   sibling + host direct child) still sliced. hostH RECEIVED 05:31 EST:
//   "Dashboard DashCrUsername fontSize=12 hostH=20 hostW=369 boxH=36" —
//   hostH=20 is in the 18-20 GOOD range, fontSize=12 normal: LAYOUT IS
//   EXONERATED. LINE-HEIGHT DEAD (parent checked 05:33 EST): no
//   LineHeight/LineStackingStrategy on ANY TextBox (only VpnTipWindow
//   TextBlocks, 20-23, irrelevant); FontService sets only family+size.
// - THE REMAINING DIFFERENCE (parent verified in code): the Activation
//   KeyBox does NOT use the global template — its OWN inline template is
//   ONLY `<ScrollViewer x:Name="PART_ContentHost"/>` as the ROOT (no Grid,
//   no Border, no Watermark, no Margin, no explicit bindings) and it
//   renders FINE. v0.46 did NOT copy that. v0.47 IS the copy: bare host
//   root for both global templates. If text STILL slices live with this
//   template, the template is definitively exonerated — do NOT ship
//   another variant (RETRY-PUSH.md carries the next-suspect order).
// - PC branch CLOSED by Shoaib (05:35 EST): fields were FINE before;
//   they broke only after the HTML-design change — a code regression
//   from the design work, NOT his PC. No clean-reinstall route.
// - Open buttons: live v0.46 showed the mockup-exact flat pill
//   (#FFF7E8/#F3D9AE/#D97A16) washing out on white/tinted rows (a label,
//   not a button) + the chevron half-cut at the table edge. Columns
//   minimum total 815 vs DataGrid available ~767 at his 1365-wide
//   window (window - sidebar 196 - ScrollViewer padding 36 - QA 318 -
//   gaps 14 - card padding/border 34) = ~48px overflow -> Action
//   column (rightmost) clipped, chevron (28px, far right of its 120px
//   column) only a sliver. Fix: columns 36/118/215/108/165/115 = 757.
//
// MEASURED FONT WIDTHS (PIL, actual bundled TTFs — re-measured
// 2026-12-02: 12px values scale linearly to 12.5px by x12.5/12.
//   "Open" 12px ExtraBold = 30.6; "Not Ready" 11px ExtraBold = 54.5;
//   "Robert Gonzalez" 12.5px Regular = 93.1; "robertgonzalez375@
//   outlook.com" 12.5px Regular = 186.8; longest login "12/12/2026
//   12:23:13 PM" 12.5px Regular = 142.8.
// WPF measures ~4% wider than PIL/FreeType advance, so every width is
// checked at x1.04. DataGrid cell inset is 20px (Padding 10,11 both
// sides); pill Padding is 18px horizontal; dot 6px + gap 6px.
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const mainCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const checkVersion = process.argv[5] || path.join(root, 'scripts/check-version.ps1');
const versionFile = path.join(root, 'VERSION');
const appVersionCs = path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const activationXaml = path.join(root, 'src/OutlookAccountManager/Views/ActivationWindow.xaml');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
const cs = fs.readFileSync(mainCs, 'utf8');
const cv = fs.readFileSync(checkVersion, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');
const act = fs.readFileSync(activationXaml, 'utf8');

let failures = 0;
function check(name, ok, detail) {
  console.log((ok ? 'PASS' : 'FAIL') + ' ' + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures++;
}
const W = {
  loginLong125: 142.8,   // "12/12/2026 12:23:13 PM", 12.5px Regular (longest live date)
  emailRobert125: 186.8, // "robertgonzalez375@outlook.com", 12.5px Regular
  clientRobert125: 93.1, // "Robert Gonzalez", 12.5px Regular
  open12XB: 30.6,        // "Open", 12px ExtraBold
  notReady11XB: 54.5,    // "Not Ready", 11px ExtraBold
  userCr13: 75.2,        // "Shiaiiiaikalsd", 13px Regular (his Create username)
  bandPx: 73,            // measured PNG band width (rows 44-45, x 37-109)
};
const WPF = 1.04, CELLPAD = 20, INSET = 12, SLACK = 3;

function styleSection(text, key, endMarker) {
  const s = text.indexOf(key);
  if (s < 0) return '';
  const e = text.indexOf(endMarker, s);
  return text.substring(s, e < 0 ? text.length : e);
}
const tb = styleSection(app, '<Style TargetType="TextBox">', '</Style>');
const pw = styleSection(app, '<Style TargetType="PasswordBox">', '</Style>');
function templateOf(style) {
  const s = style.indexOf('<ControlTemplate');
  if (s < 0) return '';
  const e = style.indexOf('</ControlTemplate>', s);
  return style.substring(s, e < 0 ? style.length : e);
}
const tbTpl = templateOf(tb);
const pwTpl = templateOf(pw);

// --- Item 1a: TextBox template IS the KeyBox shape (bare host root). ---
check('tb template root is the bare ScrollViewer (no Grid, no Border, no Watermark)',
  /<ControlTemplate TargetType="TextBox">\s*<!--[\s\S]*?-->\s*<ScrollViewer x:Name="PART_ContentHost"/.test(tb) &&
  !tbTpl.includes('<Grid>') && !tbTpl.includes('<Border') && !tbTpl.includes('x:Name="Watermark"'),
  'template must open with the bare <ScrollViewer x:Name="PART_ContentHost" — the v0.46 Grid/Border/Watermark shape failed live');
check('tb host has NO Margin=Padding (the KeyBox has none)',
  !tbTpl.includes('Margin="{TemplateBinding Padding}"'),
  'Margin=Padding was the v0.46 shape — the KeyBox proves the host needs none');
check('tb host has NO explicit font bindings (inherits like the KeyBox)',
  !tbTpl.includes('Foreground="{TemplateBinding Foreground}"') &&
  !tbTpl.includes('FontFamily="{TemplateBinding FontFamily}"') &&
  !tbTpl.includes('FontSize="{TemplateBinding FontSize}"'),
  'explicit host font bindings were the v0.45/v0.46 shape — drop them');
check('tb host paints the themed field edge (bg/border/thickness TemplateBindings)',
  tbTpl.includes('Background="{TemplateBinding Background}"') &&
  tbTpl.includes('BorderBrush="{TemplateBinding BorderBrush}"') &&
  tbTpl.includes('BorderThickness="{TemplateBinding BorderThickness}"'),
  'the KeyBox gets its edge from its parent Border; here the host IS the box, so it must bind the edge');
check('tb host stretches to fill the field (KeyBox centres because its parent draws the box)',
  tbTpl.includes('VerticalAlignment="Stretch"'),
  'a centred host would float as a small box inside the 36px field');
check('tb host keeps Hidden scrollbars (long text must scroll)',
  tbTpl.includes('HorizontalScrollBarVisibility="Hidden"') &&
  tbTpl.includes('VerticalScrollBarVisibility="Hidden"'),
  'without Hidden, long emails cannot scroll horizontally');
check('tb hover/focus recolour the host border (no Bd to target any more)',
  tbTpl.includes('TargetName="PART_ContentHost" Property="BorderBrush" Value="{DynamicResource HoverBorderBrush}"') &&
  tbTpl.includes('TargetName="PART_ContentHost" Property="BorderBrush" Value="{DynamicResource AmberBrush}"'),
  'focus/hover must target PART_ContentHost BorderBrush');
check('tb style setters kept (Height/Padding/FontSize/Foreground/Background/BorderBrush/CaretBrush/SelectionBrush)',
  tb.includes('Height" Value="36"') && tb.includes('FontSize" Value="{DynamicResource AppFontSize}"') &&
  tb.includes('Foreground" Value="{DynamicResource TextBrush}"') &&
  tb.includes('CaretBrush" Value="{DynamicResource TextBrush}"') &&
  tb.includes('SelectionBrush" Value="{DynamicResource AmberPressedBrush}"'),
  'the KeyBox proves these values render fine — keep them');

// --- Item 1b: PasswordBox template, same bare-host shape. ---
check('pw template root is the bare ScrollViewer (no Grid, no Border)',
  /<ControlTemplate TargetType="PasswordBox">\s*<!--[\s\S]*?-->\s*<ScrollViewer x:Name="PART_ContentHost"/.test(pw) &&
  !pwTpl.includes('<Grid>') && !pwTpl.includes('<Border'),
  'PasswordBox must match the TextBox experiment exactly');
check('pw host has no Margin=Padding, no explicit font bindings, Hidden scrollbars',
  !pwTpl.includes('Margin="{TemplateBinding Padding}"') &&
  !pwTpl.includes('Foreground="{TemplateBinding Foreground}"') &&
  pwTpl.includes('HorizontalScrollBarVisibility="Hidden"') &&
  pwTpl.includes('VerticalScrollBarVisibility="Hidden"'),
  'same shape as the TextBox template');

// --- Item 1c: the reference control — the KeyBox still uses its own bare-host template. ---
check('KeyBox still has its own bare-host template (the working reference)',
  act.includes('<ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Center"/>'),
  'if the KeyBox template changed, the experiment has no control');

// --- Item 1d: line-height is dead — no line-height setter on any TextBox. ---
check('no LineHeight/LineStackingStrategy setter on the global TextBox/PasswordBox styles',
  !/LineHeight="/.test(tb) && !/LineHeight="/.test(pw) &&
  !/LineStackingStrategy="/.test(tb) && !/LineStackingStrategy="/.test(pw),
  'line-height was checked and ruled out 05:33 EST — it must not creep back (comment mentions do not count)');

// --- Item 1e: diagnosis pinned — band width = full text width (clip, not tiny font). ---
check('diagnosis: band width matches full text width at 13px (clip, not tiny font)',
  Math.abs(W.userCr13 - W.bandPx) <= 5,
  `"Shiaiiiaikalsd" 13px = ${W.userCr13}px vs PNG band ${W.bandPx}px — a 2px font would be ~18px wide`);

// --- Item 1f: InputRender geometry proof kept (startup + page-show). ---
check('startup log still carries fontSize + CrUsername + DashCrUsername',
  cs.includes('LogInputRenderCheck') && cs.includes('fontSize={AddClientName.FontSize}') &&
  cs.includes('CrUsername fontSize={CrUsername.FontSize}') &&
  cs.includes('DashCrUsername fontSize={DashCrUsername.FontSize}'),
  'the geometry log is the live verdict instrument — do not remove it');
check('geometry probe still logs host ActualHeight (layout vs glyphs)',
  cs.includes('private void LogFieldGeometry') &&
  cs.includes('Template.FindName("PART_ContentHost", box)') &&
  cs.includes('hostH=') && cs.includes('ActualHeight'),
  'LogFieldGeometry must log the host ActualHeight');

// --- Item 2a: Open buttons are proper raised buttons (orange gradient + white text). ---
const openStyles = ['TableOpenButton', 'TableOpenSplitButton', 'TableOpenChevronButton']
  .map(k => styleSection(app, `x:Key="${k}"`, '</Style>'));
check('Open button is the orange gradient, not the pale flat pill',
  app.includes('Background" Value="{StaticResource PrimaryGradientBrush}"') &&
  app.includes('BorderBrush" Value="#B34F0C"') &&
  app.includes('Foreground" Value="#FFFFFF"'),
  'v0.47: PrimaryGradientBrush #D96C1B->#C85A10 + white text + #B34F0C border (live verdict over mockup)');
check('Open hover is the orange hover gradient',
  app.includes('Background" Value="{StaticResource PrimaryHoverGradientBrush}"'),
  'hover must be PrimaryHoverGradientBrush #E07A28->#B34F0C');
check('no OpenBtn*Brush left in any Open style (the pale palette is gone from the styles)',
  openStyles.every(s => !s.includes('OpenBtnBgBrush') && !s.includes('OpenBtnBorderBrush') &&
    !s.includes('OpenBtnFgBrush') && !s.includes('OpenBtnHoverBrush')),
  'the #FFF7E8/#F3D9AE/#D97A16 flat pill washed out live on 0.46');
check('all 3 Open templates still carry the raised shadow (Depth 2, Blur 6, Dir 270, 0.14)',
  openStyles.every(s => s.includes('ShadowDepth="2"') && s.includes('BlurRadius="6"') &&
    s.includes('Direction="270"') && s.includes('Opacity="0.14"') && s.includes('DropShadowEffect')),
  'each Open template needs the mockup .btn shadow on its background Border');
check('chevron is a white button with amber border + dark-orange glyph',
  app.includes('Background" Value="#FFFFFF"') &&
  app.includes('BorderBrush" Value="#D97A16"') &&
  mw.includes('Fill="#D97A16"'),
  'chevron: white bg, #D97A16 border, #D97A16 glyph — readable on white AND dark rows');
check('chevron hover is the light tint #FFFBF1',
  app.includes('Background" Value="#FFFBF1"'),
  'chevron hover must stay light on its white button');
check('chevron still separate 28px button with 6px gap',
  app.includes('<Setter Property="Width" Value="28"/>') &&
  mw.includes('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"'),
  'chevron function + gap unchanged');

// --- Item 2b: Dashboard columns fit — the chevron can no longer clip. ---
check('Dashboard columns are 36 / 118 / 215 / 108 / 165 / 120 (min total 762)',
  mw.includes('Binding="{Binding Id}" Width="36"') &&
  mw.includes('Binding="{Binding ClientName}" Width="*" MinWidth="118"') &&
  mw.includes('Binding="{Binding Email}" Width="1.6*" MinWidth="215"') &&
  mw.includes('Header="{DynamicResource Col_Status}" Width="108"') &&
  mw.includes('Header="{DynamicResource Dash_ColAction}" Width="120"'),
  'min total 36+118+215+108+165+120 = 762');
check('column minimum total 762 fits the DataGrid available width ~767 at his 1365 window',
  36 + 118 + 215 + 108 + 165 + 120 <= 767,
  'available = 1365 - sidebar 196 - ScrollViewer padding 36 - QA 318 - gaps 14 - card padding/border 34 = 767');
check('Client fits: "Robert Gonzalez" 93.1 x1.04 + 20 cell pad <= 118',
  W.clientRobert125 * WPF + CELLPAD <= 118,
  `${W.clientRobert125} x${WPF} + ${CELLPAD} = ${(W.clientRobert125 * WPF + CELLPAD).toFixed(1)}px <= 118`);
check('Email fits: longest live address 186.8 x1.04 + 20 <= 215',
  W.emailRobert125 * WPF + CELLPAD <= 215,
  `${W.emailRobert125} x${WPF} + ${CELLPAD} = ${(W.emailRobert125 * WPF + CELLPAD).toFixed(1)}px <= 215`);
check('Status pill fits: "Not Ready" 54.5 x1.04 + dot 6 + gap 6 + pill pad 18 + cell pad 20 <= 108',
  W.notReady11XB * WPF + 6 + 6 + 18 + CELLPAD <= 108,
  `${W.notReady11XB} x${WPF} + 6 + 6 + 18 + ${CELLPAD} = ${(W.notReady11XB * WPF + 6 + 6 + 18 + CELLPAD).toFixed(1)}px <= 108`);
check('Action cell fits: Open 30.6 x1.04 + pad 24 + border 2 + gap 6 + chevron 28 + cell pad 20 <= 120',
  W.open12XB * WPF + 24 + 2 + 6 + 28 + CELLPAD <= 120,
  `${W.open12XB} x${WPF} + 24 + 2 + 6 + 28 + ${CELLPAD} = ${(W.open12XB * WPF + 24 + 2 + 6 + 28 + CELLPAD).toFixed(1)}px <= 120`);
check('Last Login MinWidth 165 kept on both grids (item 3 PASSED — do not regress)',
  (mw.match(/Binding="\{Binding LastAccessed\}" Width="\*" MinWidth="165"/g) || []).length === 2,
  'both grids must keep MinWidth 165');
check('measured longest date fits: 142.8 x1.04 + 12 inset + 3 slack <= 165',
  W.loginLong125 * WPF + INSET + SLACK <= 165,
  `${W.loginLong125} x${WPF} + ${INSET} + ${SLACK} = ${(W.loginLong125 * WPF + INSET + SLACK).toFixed(1)}px <= 165`);
check('no stale MinWidth 140 left on any Last Login column',
  !/LastAccessed[^>]*MinWidth="140"/.test(mw),
  'v0.45 value must be gone');
check('Manager grid untouched (# 40, Action 90 — it already fit)',
  mw.includes('Binding="{Binding Id}" Width="40" IsReadOnly="True"') &&
  mw.includes('Header="{DynamicResource Dash_ColAction}" Width="90" IsReadOnly="True"'),
  'only the Dashboard grid needed the column fix');

// --- v0.45 regressions kept: Mobile label, field margins. ---
check('Mobile Tab badge still FontSize 9 (label fits)',
  mw.includes('Nav_MobileTabBadge}" FontSize="9"'),
  'badge must stay 9 or "Mobile" breaks mid-word again');
check('field margins still mockup 11px',
  mw.includes('x:Name="AddEmail" Margin="0,0,0,11"'),
  'AddEmail margin must stay 0,0,0,11');

// --- Version 0.47 everywhere, incl. Display (v0.45 left Display at v0.44). ---
check('VERSION is 0.47', ver === '0.47', `VERSION=${ver}`);
check('AppVersion Current 0.47 + Display v0.47',
  av.includes('Current = "0.47"') && av.includes('Display = "v0.47"'),
  'Display must match too — this is the pin v0.45 missed');
check('check-version pins Display',
  cv.includes('AppVersion.Display'),
  'check-version.ps1 must fail the build if Display drifts');

if (failures > 0) {
  console.log(`\n${failures} FAILURE(S)`);
  process.exit(1);
}
console.log('\nAll v0.47 text-visible checks PASS');
