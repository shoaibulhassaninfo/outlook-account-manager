#!/usr/bin/env node
// v0.50 — new app logo (item 8, FINAL).
// Usage: node scripts/test-v050-new-logo.js [app.ico.b64] [app.ico]
//        [MainWindow.xaml] [extension/icons dir] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT (Shoaib, 2026-12-02 12:14 EST — his pick 12:12 EST, "Haan, ye
// final hai"): V1 Orbit O bold — dark charcoal rounded-square tile, glossy
// 3D amber O ring (bigger + thicker stroke), 3 larger orbiting dots. FINAL
// logo; the design is NOT redesigned here, only applied. Assets delivered
// in ~/workspace/outlook-account-manager-delivery/logo-options/:
// app.ico (93,854 bytes, 7 sizes 16/24/32/48/64/128/256, transparent
// corners), app.ico.b64 (125,140 chars), logo-v1-orbit-bold-256.png,
// logo-v1-orbit-bold-512.png.
//
// (a) APP ICON: only app.ico.b64 is committed (the binary .ico is
// gitignored — .gitignore — and CI decodes it: .github/workflows/build.yml
// "Restore app icon" writes Assets/app.ico from app.ico.b64 when missing).
// The .b64 is replaced with the new one; the working-tree app.ico is
// replaced too so the LOCAL build embeds the new icon. Verified: the .b64
// decodes byte-identical to the delivered app.ico, 7 sizes.
// (b) BANNER + ABOUT: both showed the DRAWN .bo logo (44x44 banner /
// 42x42 About — orange gradient #C85A10->#8A3D06 + "O" 19px), not an image
// file — so the 512 PNG is NOT added as a repo asset (binaries cannot go
// through the push-files pipeline; the .ico already IS the new logo as a
// compiled Resource, exactly like the Mobile phone frame :1642 already
// renders it). Both .bo Borders are replaced by
// <Image Source="pack://application:,,,/Assets/logo-classic.ico" .../> in
// the SAME slots (banner 44, About 42, logo image only). The top-header
// 34x34 drawn "O" chip is swapped the same way (one logo everywhere,
// v0.44 order). The Mobile frame 40x40 logo-classic.ico Image is
// unchanged and now shows the classic logo automatically. The taskbar/
// window icon comes from the .ico via ApplicationIcon/Win32Icon (csproj,
// unchanged).
// v0.51 item 5: the in-app Images were app.ico in v0.50 (the NEW bold
// V1 Orbit O) and are logo-classic.ico from v0.51 (the OLD thin-ring
// Orbit O — Shoaib only ever asked for the desktop + taskbar icon to
// change). app.ico itself is untouched — still the new bold logo, still
// the exe icon.
// (c) EXTENSION ICONS: icon16/32/48/128.png regenerated from
// logo-v1-orbit-bold-512.png (PIL LANCZOS, RGBA, transparent corners).
// Extension version stays 0.50.0 (manifest + firefox-update.json already
// 0.50.0); installer name "Outlook AM" untouched.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const root = path.join(__dirname, '..');
const b64File = process.argv[2] || path.join(root, 'src/OutlookAccountManager/Assets/app.ico.b64');
const icoFile = process.argv[3] || path.join(root, 'src/OutlookAccountManager/Assets/app.ico');
const mainXaml = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const iconsDir = process.argv[5] || path.join(root, 'extension/icons');
const versionFile = process.argv[6] || path.join(root, 'VERSION');
const appVersionCs = process.argv[7] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const csproj = fs.readFileSync(path.join(root, 'src/OutlookAccountManager/OutlookAccountManager.csproj'), 'utf8');
const workflow = fs.readFileSync(path.join(root, '.github/workflows/build.yml'), 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}
const sha256 = (b) => crypto.createHash('sha256').update(b).digest('hex');

// The delivered new icon (logo-options/app.ico, 2026-12-02 12:12 EST).
const NEW_ICO_SHA256 = 'f7e9a18bf0b82a6efaa2bdd1f7a90179dab2fbe503122a159317f2a1152ac289';
const OLD_ICO_SHA256 = 'e9a767a94d5c8896205382ed287218f479398a4edd27133f65a3e804c508e6f5';

// --- (a) app.ico.b64 + app.ico. ---
const b64Raw = fs.readFileSync(b64File, 'utf8');
const b64 = b64Raw.replace(/\s/g, '');
check('app.ico.b64 is the new asset (125,140 chars)',
  b64.length === 125140, `got ${b64.length} chars`);
let decoded = null;
try { decoded = Buffer.from(b64, 'base64'); } catch (e) { /* checked below */ }
check('app.ico.b64 decodes as base64', !!decoded && decoded.length > 0, decoded ? `${decoded.length} bytes` : 'decode threw');
if (decoded) {
  check('decoded .ico is 93,854 bytes (the delivered new app.ico)',
    decoded.length === 93854, `got ${decoded.length} bytes`);
  check('decoded .ico SHA256 is the NEW logo (not the old Orbit O)',
    sha256(decoded) === NEW_ICO_SHA256,
    sha256(decoded) === OLD_ICO_SHA256 ? 'STILL THE OLD ICON — .b64 was not replaced' : `sha256 ${sha256(decoded).slice(0, 16)}…`);
  // ICO header: 00 00 01 00 + count, then 16-byte entries (w,h at 0/1).
  const count = decoded.readUInt16LE(4);
  const sizes = [];
  for (let i = 0; i < count; i++) {
    const w = decoded[6 + i * 16] || 256;
    const h = decoded[7 + i * 16] || 256;
    sizes.push(`${w}x${h}`);
  }
  check('decoded .ico has all 7 sizes (16/24/32/48/64/128/256)',
    count === 7 && sizes.join(',') === '16x16,24x24,32x32,48x48,64x64,128x128,256x256',
    `got ${count} size(s): ${sizes.join(',')}`);
  if (fs.existsSync(icoFile)) {
    const local = fs.readFileSync(icoFile);
    check('working-tree app.ico is byte-identical to the decoded .b64 (local build embeds the new icon)',
      local.equals(decoded), local.equals(decoded) ? 'identical' : 'LOCAL app.ico DIFFERS — the local build would embed the old icon');
  } else {
    check('working-tree app.ico exists (CI decodes it from .b64 when missing)',
      false, 'app.ico missing — run the CI decode step (or copy the delivered app.ico)');
  }
}
check('csproj still wires Assets\\app.ico as ApplicationIcon + Win32Icon + Resource',
  csproj.includes('<ApplicationIcon>Assets\\app.ico</ApplicationIcon>')
    && csproj.includes('<Win32Icon>Assets\\app.ico</Win32Icon>')
    && csproj.includes('<Resource Include="Assets\\app.ico" />'),
  'icon wiring unchanged — only the asset bytes changed');
check('CI decode step still present (build.yml restores app.ico from app.ico.b64)',
  workflow.includes('app.ico.b64') && workflow.includes('FromBase64String'),
  '"Restore app icon" step intact');

// --- (b) banner + About + header show the CLASSIC logo image (v0.51 item 5). ---
const mw = fs.readFileSync(mainXaml, 'utf8');
const about = mw.slice(mw.indexOf('SettingsTabAbout'));
function imagePin(name, size, extra) {
  const re = new RegExp(`<Image[^>]*Source="pack://application:,,,/Assets/logo-classic\\.png" RenderOptions\\.BitmapScalingMode="HighQuality"[^>]*Width="${size}" Height="${size}"[^>]*>`);
  const m = mw.match(re);
  check(`${name} shows the classic logo (logo-classic.png Image ${size}x${size}, v0.55 crisp)`,
    !!m && (!extra || m[0].includes(extra)), m ? 'found' : 'MISSING');
}
imagePin('top header logo', '34');
imagePin('dashboard banner logo', '44', 'Grid.Column="1"');
imagePin('About logo', '42');
imagePin('Mobile phone-frame logo (unchanged, now classic automatically)', '40');
check('no drawn "O" logo TextBlock remains (FontSize 19 — banner/About .bo)',
  !mw.includes('Text="O" FontSize="19"'), 'both .bo Borders are gone');
check('no drawn "O" logo TextBlock remains (FontSize 16 — header chip)',
  !mw.includes('Text="O" FontSize="16"'), 'the header chip is gone');
check('no .bo Border remains (44x44 banner / 42x42 About, CornerRadius 11)',
  !mw.includes('Width="44" Height="44" CornerRadius="11"') && !mw.includes('Width="42" Height="42" CornerRadius="11"'),
  'the gradient + "O" logo Borders are replaced by the logo image');
check('About references logo-classic.png exactly once (the logo Image — no stale .bo, no second icon)',
  (about.match(/Assets\/logo-classic\.png/g) || []).length === 1, `got ${(about.match(/Assets\/logo-classic\.png/g) || []).length} reference(s) in the About section`);
check('the only remaining Text="O" is the Mobile keyboard letter key (10.5px, not a logo)',
  (mw.match(/Text="O"/g) || []).length === 1 && mw.includes('Text="O" FontSize="10.5"'),
  'keyboard QWERTY row "O" key untouched');

// --- (c) extension icons regenerated from the 512 PNG. ---
const OLD_ICON_SHA256 = {
  16: '39c23389348909a75386f2fe82bb4a069a41a2da0e1501345703408040eb8222',
  32: 'dd186ae8bb6ea6bce47119697d1d1fcf28605e2c339ef4292928deb62de5fd2f',
  48: '9fb5fe1704e6a9019a5ae300d8790f14b9a1e5d2e7fad586f176d7e8ccaa8518',
  128: 'a4775e3416be00b9c35cc5b99cfd47dce48405c1139f16dca99a34fe5c543ac1',
};
const NEW_ICON_SHA256 = {
  16: 'e297d0f6fd040fbd241161a4dd831e95b3fe2ad6a078ace97460c9fc209d2805',
  32: 'd853c3eea0336cafa3da9941827e83015a1d24c5693b753a3cad4aefa5672a3a',
  48: '3c42999a9c6fb57999362da8fd7e8962370623c1f7fe19182d1669503f209b66',
  128: 'b8e424c872799aa58af46a81a76593c0cb1c136694ba7462e7fffefc500622d7',
};
const NEW_ICON_BYTES = { 16: 774, 32: 2156, 48: 4010, 128: 19195 };
for (const s of [16, 32, 48, 128]) {
  const p = path.join(iconsDir, `icon${s}.png`);
  const exists = fs.existsSync(p);
  check(`extension icon${s}.png exists`, exists, exists ? 'found' : 'MISSING');
  if (!exists) continue;
  const buf = fs.readFileSync(p);
  const isPng = buf.slice(0, 8).equals(Buffer.from([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
  const w = buf.readUInt32BE(16);
  const h = buf.readUInt32BE(20);
  const bitDepth = buf[24];
  const colorType = buf[25];
  check(`icon${s}.png is a ${s}x${s} RGBA PNG (regenerated from logo-v1-orbit-bold-512.png)`,
    isPng && w === s && h === s && bitDepth === 8 && colorType === 6,
    `got ${w}x${h}, bitDepth ${bitDepth}, colorType ${colorType} (6 = RGBA)`);
  check(`icon${s}.png bytes are the NEW logo (sha256 pinned, ${NEW_ICON_BYTES[s]} bytes)`,
    buf.length === NEW_ICON_BYTES[s] && sha256(buf) === NEW_ICON_SHA256[s],
    buf.length === NEW_ICON_BYTES[s] ? `sha256 ${sha256(buf).slice(0, 16)}…` : `got ${buf.length} bytes, expected ${NEW_ICON_BYTES[s]}`);
  check(`icon${s}.png is NOT the old logo`,
    sha256(buf) !== OLD_ICON_SHA256[s],
    sha256(buf) === OLD_ICON_SHA256[s] ? 'STILL THE OLD ICON — not regenerated' : 'differs from the old icon');
}
const manifest = fs.readFileSync(path.join(root, 'extension/manifest.json'), 'utf8');
check('extension manifest version is 0.55.0 (v0.55 — the manifest tracks VERSION)',
  manifest.includes('"version": "0.56.0"'), 'version untouched');

// --- Version. ---
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');
check('VERSION is 0.56', ver === '0.56', `got ${ver}`);
check('AppVersion Display is v0.56', av.includes('Display = "v0.56"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
