#!/usr/bin/env node
// v0.48 — field borders via parent FieldBorderStyle Border (KeyBox way).
// Usage: node scripts/test-v048-field-border.js [App.xaml] [MainWindow.xaml]
//        [BrowserWindow.xaml] [ActivationWindow.xaml] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// DIAGNOSIS PINNED HERE (measured from his live 0.47 screenshot, not guessed):
// - Typed text PASSED live on 0.47 (bare-host template was the fix) — but the
//   fields have NO visible border: text floats ("hawa hawa"). The v0.47
//   assumption was WRONG: the default WPF ScrollViewer template has NO Border
//   element, so Background/BorderBrush/BorderThickness bound onto
//   PART_ContentHost paint NOTHING. Live 0.47 pixels prove it: no border on
//   any field; the search-box parent Border paints only its pale BorderBrush
//   #D5E8E2 in Green (~1.25:1) — effectively invisible.
// - The fix is the PROVEN KeyBox shape: the edge comes from the PARENT Border
//   (ActivationWindow.xaml: parent Border CornerRadius 8 draws the edge,
//   TextBox Transparent + BorderThickness 0) — NOT from the template.
//   The bare-host template is UNTOUCHED (still the v0.47 shape that fixed
//   the text). Rounded corners come back WITH the parent Border (radius 9
//   = mockup .field), which also answers his "kone gol kyun nahi" question.
// - Password show/hide pairs (PasswordBox + Collapsed visible TextBox) share
//   ONE Border with an inner Grid: the code-behind toggles the CHILDREN's
//   Visibility, so each child must NOT have its own Border (a visible empty
//   Border would cover the field).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const bwXaml = process.argv[4] || path.join(root, 'src/OutlookAccountManager/Views/BrowserWindow.xaml');
const actXaml = process.argv[5] || path.join(root, 'src/OutlookAccountManager/Views/ActivationWindow.xaml');
const versionFile = process.argv[6] || path.join(root, 'VERSION');
const appVersionCs = process.argv[7] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
const bw = fs.readFileSync(bwXaml, 'utf8');
const act = fs.readFileSync(actXaml, 'utf8');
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
const tb = styleSection(app, '<Style TargetType="TextBox">');
const pw = styleSection(app, '<Style TargetType="PasswordBox">');
function templateOf(style) {
  const s = style.indexOf('<ControlTemplate');
  if (s < 0) return '';
  const e = style.indexOf('</ControlTemplate>', s);
  return style.substring(s, e < 0 ? style.length : e);
}
const tbTpl = templateOf(tb);
const pwTpl = templateOf(pw);

// --- Item 1a: FieldBorderStyle exists with the KeyBox values. ---
const fbs = styleSection(app, 'x:Key="FieldBorderStyle"');
check('FieldBorderStyle exists (shared parent-Border style)',
  fbs.length > 0, 'App.xaml must define x:Key="FieldBorderStyle"');
check('FieldBorderStyle: Background CardBrush + BorderBrush InputBorderBrush + Thickness 1 + Radius 9',
  fbs.includes('Background" Value="{DynamicResource CardBrush}"') &&
  fbs.includes('BorderBrush" Value="{DynamicResource InputBorderBrush}"') &&
  fbs.includes('BorderThickness" Value="1"') &&
  fbs.includes('CornerRadius" Value="9"'),
  'radius 9 = mockup .field; brush InputBorderBrush = the field token (Green #97BFAE ~2.1:1, Amber #C9B78E, Dark #4E5A70)');
check('FieldBorderStyle: hover HoverBorderBrush + focus-within AmberBrush (old template triggers, moved out)',
  fbs.includes('IsMouseOver" Value="True"><Setter Property="BorderBrush" Value="{DynamicResource HoverBorderBrush}"') &&
  fbs.includes('IsKeyboardFocusWithin" Value="True"><Setter Property="BorderBrush" Value="{DynamicResource AmberBrush}"'),
  'the old template hover/focus recolour must live on the parent Border now');
check('FieldBorderStyle is a Border style (TargetType="Border")',
  /<Style x:Key="FieldBorderStyle" TargetType="Border">/.test(app),
  'it wraps fields, so it must target Border');

// --- Item 1b: global styles are Transparent + BorderThickness 0 (KeyBox-like). ---
for (const [nm, st] of [['TextBox', tb], ['PasswordBox', pw]]) {
  check(`${nm} style Background is Transparent (parent Border paints CardBrush)`,
    st.includes('Background" Value="Transparent"'),
    'a CardBrush background on the TextBox would paint a square edge inside the rounded parent Border');
  check(`${nm} style BorderThickness is 0 (parent Border draws the edge)`,
    st.includes('BorderThickness" Value="0"'),
    'a 1px border on the TextBox would double-draw inside the parent Border');
  check(`${nm} style keeps Height 36 + Padding 11,8 + caret/selection (values proven by 0.47 live)`,
    st.includes('Height" Value="36"') && st.includes('Padding" Value="11,8"') &&
    st.includes('CaretBrush" Value="{DynamicResource TextBrush}"') &&
    st.includes('SelectionBrush" Value="{DynamicResource AmberPressedBrush}"'),
    'only Background/BorderThickness change — everything else stays');
}

// --- Item 1c: bare-host template UNTOUCHED (the 0.47 win is protected). ---
for (const [nm, tpl] of [['TextBox', tbTpl], ['PasswordBox', pwTpl]]) {
  check(`${nm} template root is STILL the bare ScrollViewer (no Grid, no Border, no Watermark)`,
    /<ControlTemplate TargetType="(TextBox|PasswordBox)">\s*<!--/.test(nm === 'TextBox' ? tb : pw) &&
    !tpl.includes('<Grid>') && !tpl.includes('<Border') && !tpl.includes('x:Name="Watermark"'),
    'v0.47 proved the bare-host template fixes the text — do NOT touch it again');
  check(`${nm} host still Stretch + Hidden scrollbars`,
    tpl.includes('VerticalAlignment="Stretch"') &&
    tpl.includes('HorizontalScrollBarVisibility="Hidden"') &&
    tpl.includes('VerticalScrollBarVisibility="Hidden"'),
    'the host shape must not drift');
}

// --- Item 1d: every field in MainWindow has a FieldBorderStyle ancestor Border. ---
function walkFields(xaml, label) {
  // Lightweight stack walk: strip comments, tokenise tags, track open elements.
  const clean = xaml.replace(/<!--[\s\S]*?-->/g, '');
  const tagRe = /<\/?([A-Za-z][A-Za-z0-9_.:]*)\b((?:[^>"']|"[^"]*"|'[^']*')*?)(\/?)>/g;
  const stack = [];
  const fields = [];
  let m;
  while ((m = tagRe.exec(clean)) !== null) {
    const full = m[0], name = m[1], attrs = m[2] || '', selfClose = m[3] === '/' || full.endsWith('/>');
    const isClose = full.startsWith('</');
    if (isClose) {
      // pop to the matching open element
      for (let i = stack.length - 1; i >= 0; i--) {
        if (stack[i].name === name) { stack.length = i; break; }
      }
      continue;
    }
    if (name === 'TextBox' || name === 'PasswordBox') {
      const nm = (attrs.match(/x:Name="([^"]+)"/) || [])[1] || '?';
      fields.push({ name: nm, tag: name, stack: stack.slice() });
    }
    if (!selfClose) stack.push({ name, attrs });
  }
  return fields;
}
const fields = walkFields(mw, 'MainWindow');
check('MainWindow has 53 TextBox/PasswordBox fields (48 TextBox + 5 PasswordBox)',
  fields.length === 53 && fields.filter(f => f.tag === 'TextBox').length === 48 &&
  fields.filter(f => f.tag === 'PasswordBox').length === 5,
  `got ${fields.length} fields (${fields.filter(f => f.tag === 'TextBox').length} TextBox, ${fields.filter(f => f.tag === 'PasswordBox').length} PasswordBox)`);
let unwrapped = [];
for (const f of fields) {
  // nearest ancestor Border must carry FieldBorderStyle
  let ok = false;
  for (let i = f.stack.length - 1; i >= 0; i--) {
    if (f.stack[i].name === 'Border') {
      ok = f.stack[i].attrs.includes('Style="{StaticResource FieldBorderStyle}"');
      break;
    }
  }
  if (!ok) unwrapped.push(f.name);
}
check('every MainWindow field has a FieldBorderStyle ancestor Border',
  unwrapped.length === 0,
  unwrapped.length ? 'unwrapped: ' + unwrapped.join(', ') : 'all 53 fields wrapped');
const fbsCount = (mw.match(/<Border Style="\{StaticResource FieldBorderStyle\}"/g) || []).length;
check('MainWindow has 48 FieldBorderStyle Borders (45 field + 3 search)',
  fbsCount === 48, `got ${fbsCount}`);
const pairGrids = (mw.match(/<Border Style="\{StaticResource FieldBorderStyle\}"[^>]*>\s*<Grid>\s*<PasswordBox/g) || []).length;
check('5 password show/hide pairs share ONE Border with an inner Grid',
  pairGrids === 5, `got ${pairGrids} — a Collapsed visible TextBox must not have its own Border (it would cover the field)`);
const noOwnBorder = !/FieldBorderStyle[^>]*>\s*<TextBox[^>]*Visibility="Collapsed"/.test(mw);
check('no Collapsed visible TextBox has its own Border',
  noOwnBorder, 'the eye toggle changes the CHILDREN — the Border must stay shared');

// --- Item 1e: search boxes + address bar + KeyBox. ---
check('Dashboard/Manager/Logs search Borders use FieldBorderStyle (not pale BorderBrush)',
  (mw.match(/<Border Style="\{StaticResource FieldBorderStyle\}"[^>]*Padding="10,0" Width="230" Height="32"/g) || []).length === 3,
  'the 0.47 search edge was BorderBrush #D5E8E2 in Green (~1.25:1, invisible) — it must be the field token now');
check('BrowserWindow address pill edge is InputBorderBrush (radius 5 + TintBg kept, v0.19)',
  bw.includes('BorderBrush="{DynamicResource InputBorderBrush}"') &&
  bw.includes('CornerRadius="5"') && bw.includes('Background="{DynamicResource TintBgBrush}"'),
  'the address pill keeps its deliberate shape; only its pale LineBrush edge becomes the visible field token');
const keyIdx = act.indexOf('x:Name="KeyBox"');
const borderIdx = act.lastIndexOf('<Border', keyIdx);
const keyBorderBlock = borderIdx >= 0 ? act.substring(borderIdx, keyIdx) : '';
check('Activation KeyBox keeps its OWN parent Border (proven reference — do not touch)',
  borderIdx >= 0 && keyBorderBlock.includes('CornerRadius" Value="8"') &&
  keyBorderBlock.includes('BorderBrush" Value="{DynamicResource InputBorderBrush}"') &&
  act.includes('BorderThickness" Value="0"'),
  'the KeyBox is the proof the parent-Border shape works — leave it exactly as it is');

// --- Version. ---
check('VERSION is 0.48', ver === '0.48', `got ${ver}`);
check('AppVersion Display is v0.48', av.includes('Display = "v0.48"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
