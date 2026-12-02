#!/usr/bin/env node
// v0.49 item 2 — chevron ▾ browser menu matches the clean design.
// Usage: node scripts/test-v049-row-menu.js [App.xaml] [MainWindow.xaml.cs]
//        [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT (Shoaib, 2026-12-02 08:44 EST, screenshot image-6b59aa4c.png):
// clicking the chevron next to an Open button opened a plain default popup
// (white, sharp corners, unstyled text) — it did NOT match the clean design.
// The control is a code-built ContextMenu (DashRowMenuBtn_Click,
// MainWindow.xaml.cs — the ONLY `new ContextMenu()` in the app;
// MgrRowMenuBtn_Click delegates to it). Behaviour is unchanged; only the
// look is styled, via implicit ContextMenu + MenuItem styles in App.xaml:
// cream card (CardBrush), #EDE4D3 border (BorderBrush in Amber), radius 12
// (mockup card), Nunito 13px items, MinHeight 36, Padding 12,8, hover in
// the amber tint (OpenBtnHoverBrush), the mockup .btn shadow (Depth 2 /
// Blur 6 / Direction 270 / Opacity 0.14), and each browser's REAL logo via
// BrowserLogoService (the same assets the Browser Options page shows;
// kinds with no logo asset — Opera GX, Arc... — keep a text-only row).
// Placement is explicit Bottom so the menu opens under its chevron and
// WPF flips/shifts it on-screen at the window edge (both themes).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainCs = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const versionFile = process.argv[4] || path.join(root, 'VERSION');
const appVersionCs = process.argv[5] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const cs = fs.readFileSync(mainCs, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}
function section(text, startMarker) {
  const s = text.indexOf(startMarker);
  if (s < 0) return '';
  const e = text.indexOf('</Style>', s);
  return e < 0 ? '' : text.slice(s, e);
}
function setter(block, prop) {
  const m = block.match(new RegExp(`Property="${prop}" Value="([^"]+)"`));
  return m ? m[1] : null;
}

// --- Rule 1: ContextMenu style — clean-design card. ---
const menuStyle = section(app, '<Style TargetType="ContextMenu">');
check('ContextMenu style exists (implicit, App.xaml)',
  menuStyle !== '', 'the chevron menu is styled, not the WPF default popup');
check('menu card is CardBrush bg + BorderBrush border + 1px + Padding 6',
  setter(menuStyle, 'Background') === '{DynamicResource CardBrush}' &&
  setter(menuStyle, 'BorderBrush') === '{DynamicResource BorderBrush}' &&
  setter(menuStyle, 'BorderThickness') === '1' &&
  setter(menuStyle, 'Padding') === '6',
  'cream card (#FFFFFF on cream, border #EDE4D3 in Amber) like the mockup cards');
check('menu font is Nunito 13px (AppFontFamily)',
  setter(menuStyle, 'FontFamily') === '{DynamicResource AppFontFamily}' &&
  setter(menuStyle, 'FontSize') === '13',
  'same type as the rest of the tool');
check('menu template is a Border with CornerRadius 12 + ItemsPresenter',
  menuStyle.includes('CornerRadius="12"') && menuStyle.includes('<ItemsPresenter'),
  'radius 10-12 like the mockup cards; items render inside the rounded border');
check('menu carries the mockup .btn shadow (Depth 2 / Blur 6 / Dir 270 / 0.14)',
  menuStyle.includes('ShadowDepth="2"') && menuStyle.includes('BlurRadius="6"') &&
  menuStyle.includes('Direction="270"') && menuStyle.includes('Opacity="0.14"'),
  'subtle shadow like the mockup cards — deliberate: the .btn shadow, not --shadow-card');

// --- Rule 2: MenuItem style — 13px items, amber hover, logo + name. ---
const itemStyle = section(app, '<Style TargetType="MenuItem">');
check('MenuItem style exists (implicit, App.xaml)',
  itemStyle !== '', 'each browser row is styled, not default text');
check('menu items are Nunito 13px, MinHeight 36, Padding 12,8',
  setter(itemStyle, 'FontFamily') === '{DynamicResource AppFontFamily}' &&
  setter(itemStyle, 'FontSize') === '13' &&
  setter(itemStyle, 'MinHeight') === '36' &&
  setter(itemStyle, 'Padding') === '12,8',
  '13px items with proper padding');
check('item template shows the logo (Icon) + name (Header) side by side',
  itemStyle.includes('ContentSource="Icon"') && itemStyle.includes('ContentSource="Header"'),
  'browser logo left, name right — like the Browser Options page');
check('item hover is the amber tint (OpenBtnHoverBrush) on a rounded Border',
  itemStyle.includes('Property="IsHighlighted" Value="True"') &&
  itemStyle.includes('Value="{DynamicResource OpenBtnHoverBrush}"') &&
  itemStyle.includes('CornerRadius="6"'),
  'hover matches the sidebar/menu hovers');
check('item hides the logo host when there is no logo (text-only row)',
  itemStyle.includes('Property="Icon" Value="{x:Null}"') &&
  itemStyle.includes('Visibility" Value="Collapsed"'),
  'kinds with no logo asset (Opera GX, Arc...) stay clean text rows');

// --- Rule 3: code-behind — the ONE ContextMenu, placed + logged. ---
const menuCount = (cs.match(/new ContextMenu\(\)/g) || []).length;
check('exactly ONE `new ContextMenu()` in the app (the chevron menu)',
  menuCount === 1, `got ${menuCount} — the chevron menu is the only ContextMenu`);
check('menu Placement is explicit Bottom (opens under its chevron)',
  cs.includes('menu.Placement = PlacementMode.Bottom;'),
  'aligned with the chevron; WPF flips/shifts it on-screen at the edge');
check('menu PlacementTarget is the chevron button + IsOpen',
  cs.includes('menu.PlacementTarget = btn;') && cs.includes('menu.IsOpen = true;'),
  'the menu anchors to the chevron that opened it');
check('each browser row gets its REAL logo via BrowserLogoService.GetLogo',
  cs.includes('BrowserLogoService.GetLogo(code)') &&
  cs.includes('item.Icon = new Image'),
  'same logo assets as the Browser Options page (Built-in = Orbit O app.ico)');
check('menu lists Built-in first, then the detected installed browsers',
  cs.includes('("BuiltIn", "Built-in Browser")') && cs.includes('DetectInstalled()'),
  'Built-in Browser first, then Firefox / Edge / Chrome / DuckDuckGo as detected');
check('Mgr chevron delegates to the Dash chevron handler (one menu, both grids)',
  cs.includes('MgrRowMenuBtn_Click') && cs.includes('DashRowMenuBtn_Click(s, e);'),
  'v0.48 handler delegation kept — the menu is shared, not duplicated');

// --- Version. ---
check('VERSION is 0.49', ver === '0.49', `got ${ver}`);
check('AppVersion Display is v0.49', av.includes('Display = "v0.49"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
