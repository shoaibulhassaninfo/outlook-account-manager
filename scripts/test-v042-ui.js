'use strict';
// v0.42 UI TESTS — run: node scripts/test-v042-ui.js
// 1. Sidebar nav icons: every WPF nav Path Fill sequence matches the
//    clean mockup's .nav-ic SVG fills, shape by shape (multi-colour
//    filled icons, Shoaib 2026-12-01). Geometry is proven by
//    scripts/render-nav-icons.py (visual pixels) + measure-nav-ink.py
//    (bounds); this test pins the COLOUR contract.
// 2. Real browser logos: the 7 official PNGs exist in
//    Assets/BrowserLogos, are real 128x128 PNGs, and
//    Services/BrowserLogoService.cs maps every kind (+ BuiltIn).
// 3. Dashboard gap fix: the accounts-table card and the bottom-row
//    cards stretch (no VerticalAlignment="Top").
// 4. Button parity: the HTML gradient brushes + Mini/FilterPill/Seg
//    styles exist in App.xaml; the old flat-colour overrides are gone.
// 5. i18n: 791 keys x 4 languages, identical key sets (790 + Dash_SkipRecovery).
var fs = require('fs');
var path = require('path');
var ROOT = path.join(__dirname, '..');
var SRC = path.join(ROOT, 'src', 'OutlookAccountManager');

var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}
function read(p) { return fs.readFileSync(p, 'utf8'); }

// ---------- 1. Nav fills: WPF vs mockup ----------
var NAV = ['NavDashboard', 'NavAccounts', 'NavAdd', 'NavCreate', 'NavMulti',
  'NavBrowser', 'NavBuiltin', 'NavMobileTab', 'NavExport', 'NavLogs', 'NavSettings'];
var PAGE2NAV = { dashboard: 'NavDashboard', accounts: 'NavAccounts', add: 'NavAdd',
  create: 'NavCreate', multi: 'NavMulti', browsers: 'NavBrowser', builtin: 'NavBuiltin',
  mobile: 'NavMobileTab', export: 'NavExport', logs: 'NavLogs', settings: 'NavSettings' };
var mockup = read(path.join(process.env.HOME, 'workspace', 'your_files',
  'dashboard-clean-redesign', 'dashboard-clean-redesign.html'));
function normHex(h) {
  // Expand shorthand #FFF -> #FFFFFF (the mockup uses both forms).
  if (/^#[0-9A-Fa-f]{3}$/.test(h)) {
    return ('#' + h[1] + h[1] + h[2] + h[2] + h[3] + h[3]).toUpperCase();
  }
  return h.toUpperCase();
}
var mockFills = {};
var mRe = /<button[^>]*data-page="(\w+)"[^>]*>\s*<span class="nav-ic"><svg[^>]*>(.*?)<\/svg><\/span>/gs;
var mm;
while ((mm = mRe.exec(mockup)) !== null) {
  var shapes = [];
  var sRe = /<(?:rect|circle|ellipse|path)\b([^>]*?)\/?>/g;
  var sm;
  while ((sm = sRe.exec(mm[2])) !== null) {
    var fm = /fill="([^"]+)"/.exec(sm[1]);
    shapes.push(fm ? normHex(fm[1]) : null);
  }
  mockFills[PAGE2NAV[mm[1]]] = shapes;
}
check('mockup has all 11 nav icons', Object.keys(mockFills).length === 11, Object.keys(mockFills));

var xaml = read(path.join(SRC, 'MainWindow.xaml'));
var navStart = xaml.indexOf('x:Name="NavDashboard"');
var navEnd = xaml.indexOf('</Button>', xaml.indexOf('x:Name="NavSettings"')) + '</Button>'.length;
var navBlock = xaml.slice(navStart, navEnd);
check('no RenderTransform in the nav block', navBlock.indexOf('RenderTransform') === -1);
check('no nav icon Path Fill is bound/dynamic (fixed multi-colour fills, v0.42)',
  navBlock.indexOf('Fill="{') === -1);
NAV.forEach(function (name) {
  var start = xaml.indexOf('x:Name="' + name + '"');
  check(name + ' button exists', start !== -1);
  if (start === -1) { return; }
  var seg = xaml.slice(start, xaml.indexOf('</Button>', start));
  var fills = [];
  var pRe = /<Path\b([^>]*?)\/>/g;
  var pm;
  while ((pm = pRe.exec(seg)) !== null) {
    var f = /Fill="([^"]+)"/.exec(pm[1]);
    fills.push(f ? f[1].toUpperCase() : null);
    check(name + ' nav Path has no Stroke (filled icon, not outline)',
      pm[1].indexOf('Stroke=') === -1);
  }
  // v0.42 (gate fix): nested PathGeometry form — the Settings gear is
  // <Path Fill="..."><Path.Data><PathGeometry FillRule="EvenOdd"
  // Figures="..."/></Path.Data></Path> (FillRule is a Geometry
  // property, not a Path property — MC3072). Its Fill lives on the
  // outer Path, so count it here.
  var gRe = /<Path\s+Fill="([^"]+)"[^>]*><Path\.Data><PathGeometry[^>]*Figures="[^"]+"\/>/g;
  var gm;
  while ((gm = gRe.exec(seg)) !== null) { fills.push(gm[1].toUpperCase()); }
  check(name + ' has the same shape count as the mockup',
    fills.length === (mockFills[name] || []).length,
    { wpf: fills.length, html: (mockFills[name] || []).length });
  check(name + ' fill sequence matches the mockup exactly',
    JSON.stringify(fills) === JSON.stringify(mockFills[name] || []),
    { wpf: fills, html: mockFills[name] });
  check(name + ' every Fill is a fixed #RRGGBB hex',
    fills.every(function (f) { return /^#[0-9A-F]{6}$/.test(f || ''); }), fills);
});

// ---------- 2. Real browser logos ----------
var KINDS = ['chrome', 'firefox', 'edge', 'opera', 'brave', 'vivaldi', 'duckduckgo'];
var PNG_MAGIC = Buffer.from([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
KINDS.forEach(function (kind) {
  var p = path.join(SRC, 'Assets', 'BrowserLogos', kind + '.png');
  check('logo file exists: ' + kind + '.png', fs.existsSync(p));
  if (!fs.existsSync(p)) { return; }
  var buf = fs.readFileSync(p);
  check(kind + '.png is a real PNG (magic bytes)', buf.slice(0, 8).equals(PNG_MAGIC));
  check(kind + '.png is 128x128 (IHDR)',
    buf.readUInt32BE(16) === 128 && buf.readUInt32BE(20) === 128,
    { w: buf.readUInt32BE(16), h: buf.readUInt32BE(20) });
  check(kind + '.png is a real logo, not a stub (>2KB)', buf.length > 2048, buf.length);
});
var ico = fs.readFileSync(path.join(SRC, 'Assets', 'app.ico'));
check('app.ico exists and is a real ICO (magic 00 00 01 00)',
  ico[0] === 0 && ico[1] === 0 && ico[2] === 1 && ico[3] === 0, ico.slice(0, 4));
check('app.ico.b64 exists (pushable text form of the icon)',
  fs.existsSync(path.join(SRC, 'Assets', 'app.ico.b64')));
['icon16', 'icon32', 'icon48', 'icon128'].forEach(function (n) {
  var p = path.join(ROOT, 'extension', 'icons', n + '.png');
  check('extension icon exists + real PNG: ' + n + '.png',
    fs.existsSync(p) && fs.readFileSync(p).slice(0, 8).equals(PNG_MAGIC));
});
var logoSvc = read(path.join(SRC, 'Services', 'BrowserLogoService.cs'));
KINDS.forEach(function (kind) {
  var cap = kind === 'duckduckgo' ? 'DuckDuckGo' : kind.charAt(0).toUpperCase() + kind.slice(1);
  check('BrowserLogoService maps ' + cap,
    logoSvc.indexOf('"' + cap + '"') !== -1 && logoSvc.indexOf(kind + '.png') !== -1);
});
check('BrowserLogoService maps BuiltIn to app.ico',
  logoSvc.indexOf('"BuiltIn"') !== -1 && logoSvc.indexOf('app.ico') !== -1);
check('BrowserLogoService.LogoKinds lists exactly the 7 kinds in canonical order',
  /LogoKinds[^;]*Firefox[^;]*Edge[^;]*Chrome[^;]*Brave[^;]*Opera[^;]*Vivaldi[^;]*DuckDuckGo/.test(logoSvc));
check('BrowserLogoService has GetLogo(kind, detected) with a grayscale path',
  logoSvc.indexOf('GetLogo') !== -1 && logoSvc.indexOf('ToGrayscale') !== -1);
var models = read(path.join(SRC, 'Models', 'Models.cs'));
['Logo', 'LogoPath', 'IsDetected', 'HasLogo'].forEach(function (f) {
  check('BrowserRow has ' + f, models.indexOf(f) !== -1);
});
var cs = read(path.join(SRC, 'MainWindow.xaml.cs'));
check('RefreshBrowsers uses BrowserLogoService.GetLogo',
  cs.indexOf('BrowserLogoService.GetLogo') !== -1);
check('RefreshBrowsers appends faded not-detected rows for the 7 logo kinds',
  cs.indexOf('BrowserLogoService.LogoKinds') !== -1 && cs.indexOf('IsDetected = false') !== -1);
check('RefreshBrowsers uses the Br_NotDetected key',
  cs.indexOf('Br_NotDetected') !== -1);
['en', 'ur', 'bn', 'es'].forEach(function (lang) {
  var s = read(path.join(SRC, 'Strings', 'Strings.' + lang + '.xaml'));
  check('Br_NotDetected exists in Strings.' + lang, s.indexOf('x:Key="Br_NotDetected"') !== -1);
});

// ---------- 3. Dashboard gap fix ----------
// The dashboard cards are unnamed Borders, so the checks are structural:
// the table card's inner Grid has Auto/*/Auto rows with the DataGrid
// Border on Row 1; exactly ONE VerticalAlignment="Top" remains in the
// whole dashboard page — the Quick Access card, which KEEPS it by
// design (it is the ~580px height driver; check-dashboard-gap rule 5).
var dashStart = xaml.indexOf('x:Name="PageDashboard"');
var dashEnd = xaml.indexOf('x:Name="PageAccountManager"');
var dash = xaml.slice(dashStart, dashEnd);
check('dashboard table card has an inner Grid with Auto/*/Auto rows',
  /<Grid>\s*<Grid\.RowDefinitions><RowDefinition Height="Auto"\/><RowDefinition Height="\*"\/><RowDefinition Height="Auto"\/><\/Grid\.RowDefinitions>/.test(dash));
check('dashboard DataGrid sits in the *-height row (Border Grid.Row="1")',
  /<Border Grid\.Row="1"[^>]*>\s*<DataGrid x:Name="DashboardGrid"/.test(dash));
var topCount = (dash.replace(/<!--[\s\S]*?-->/g, '').match(/VerticalAlignment="Top"/g) || []).length;
check('exactly one VerticalAlignment="Top" left on the dashboard (the Quick Access card, by design)',
  topCount === 1, topCount);
check('that one Top alignment is the Quick Access card (Grid.Column="1")',
  /<Border VerticalAlignment="Top" Grid\.Column="1"/.test(dash));
check('dashboard bottom row exists with all 3 cards + Open Logs button',
  dash.indexOf('Bottom row: Create / Export / Log') !== -1 &&
  dash.indexOf('Dash_QuickCreateTitle') !== -1 &&
  dash.indexOf('Dash_ExpTitle') !== -1 &&
  dash.indexOf('Dash_LogTitle') !== -1 &&
  dash.indexOf('Dash_OpenLogs') !== -1);

// ---------- 4. Button parity (App.xaml) ----------
var app = read(path.join(SRC, 'App.xaml'));
['PrimaryGradientBrush', 'PrimaryHoverGradientBrush', 'GreenGradientBrush',
  'GreenHoverGradientBrush', 'PurpleGradientBrush', 'PurpleHoverGradientBrush'].forEach(function (k) {
  check('App.xaml has ' + k, app.indexOf('x:Key="' + k + '"') !== -1);
});
check('Primary gradient is the HTML orange #D96C1B -> #C85A10',
  app.indexOf('#D96C1B') !== -1 && app.indexOf('#C85A10') !== -1);
check('Green gradient is the HTML green #1DB954 -> #16A34A',
  app.indexOf('#1DB954') !== -1 && app.indexOf('#16A34A') !== -1);
check('Purple gradient is the HTML purple #8B5CF6 -> #7C3AED',
  app.indexOf('#8B5CF6') !== -1 && app.indexOf('#7C3AED') !== -1);
['ActionButtonTemplate', 'MiniButton', 'FilterPillButton', 'SegButton'].forEach(function (k) {
  check('App.xaml has ' + k, app.indexOf('x:Key="' + k + '"') !== -1);
});
check('ActionButtonTemplate has radius 10 + shadow + pressed translateY(1px)',
  /x:Key="ActionButtonTemplate"[\s\S]{0,1500}CornerRadius="10"[\s\S]{0,1500}ShadowDepth="2"[\s\S]{0,1500}TranslateTransform Y="1"/.test(app));
check('no flat Background override on any Button in MainWindow.xaml (gradients only)',
  !/<Button[^>]*Background="\{StaticResource (AmberBrush|GreenBrush|PurpleBrush)\}"/.test(xaml));

// ---------- 5. i18n: 791 keys x 4, identical sets ----------
var keySets = {};
['en', 'ur', 'bn', 'es'].forEach(function (lang) {
  var s = read(path.join(SRC, 'Strings', 'Strings.' + lang + '.xaml'));
  var keys = (s.match(/x:Key="([^"]+)"/g) || []).map(function (k) { return k.slice(7, -1); });
  keySets[lang] = keys;
  check('Strings.' + lang + ' has 791 keys', keys.length === 791, keys.length);
});
var enSet = JSON.stringify(keySets.en.slice().sort());
['ur', 'bn', 'es'].forEach(function (lang) {
  check('Strings.' + lang + ' key set equals Strings.en',
    JSON.stringify(keySets[lang].slice().sort()) === enSet);
});

console.log(failures === 0 ? 'ALL PASS' : failures + ' FAILURES');
process.exit(failures === 0 ? 0 : 1);
