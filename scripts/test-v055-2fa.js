// test-v055-2fa.js — v0.55 regression tests (live v0.54 verdict
// 2026-12-15: 2FA still not 100% — key copy / code / Excel save;
// slow startup; in-app logos black/bluish + blurry).
//
//   M1  2FA mode setting exists, default Auto; pop-up flag default
//       false (Models.cs)
//   M2  Settings combo (Auto/Manual + note) + load/save wiring
//   M3  MaybeQueueTwoFactorAfterCreation: Manual logs + never
//       queues; Auto queues; setup-not-requested logs skipped
//   M4  all 8 automatic post-creation sites go through the helper
//       (single/bulk/extension/external parity); the explicit
//       'Set up 2FA' button still queues directly (both modes)
//   M5  one-time pop-up: flag check -> show -> set flag -> save;
//       Settings button -> Settings page + highlight; hooked after
//       BOTH license paths (existing user + fresh activation)
//   K1  re-auth return-to-EnableTfa fires 20 s after the sign-in
//       click on an 'unknown' page REGARDLESS of progressSeen (the
//       v0.54 hole: return nested in the 60 s no-progress fallback,
//       so intro-seen -> re-auth -> account home stalled forever),
//       in BOTH drivers; the old inner branch is gone
//   K2  needCode with no in-memory key reads the saved key from
//       Credential Manager before pausing, in BOTH drivers
//   K3  export: missing 2FA key / recovery code cell SAYS so
//       (Exp_TwoFactorKeyMissing / Exp_RecoveryCodeMissing), never
//       silently empty
//   K4  CONTROL (passes on v0.54 too): wizard write target ==
//       export read target (CredentialService 2fa:/recovery: under
//       the effective email; UpdateEmail re-keys _originalEmail)
//   S1  startup: every phase timed into one Logs summary line;
//       log history / resource counters / prune / recent-exports
//       deferred past first paint; license validate async + timed,
//       lock guard intact (NO-GRACE unchanged)
//   L1  in-app logos render the classic 256px PNG with
//       BitmapScalingMode=HighQuality (4 Images, no .ico stretch);
//       logo-classic.png.b64 decodes to the pinned classic PNG
//   I1  12 new keys x 4 languages; 826 keys each
//   V1  VERSION 0.55; extension manifests 0.55.0
//   C1  credit change: "Developed by Meta Box Elevate" on both UI
//       surfaces (sidebar card + Settings About), name linked to
//       https://share.google/W6NwtHOGuRd02Ed1H exactly as given;
//       old name + old URL gone from MainWindow.xaml
//
// Every case must FAIL on the v0.54 tree and PASS on v0.55 (K4 is
// the deliberate exception: a control, it passes on both).
// Secrets in this file: none — no key/code/password values at all.
//
// Usage: node scripts/test-v055-2fa.js [--tree <dir>]
//        --tree defaults to the repo root (this tree). Pass the
//        v0.54 tree (release tag checkout / staged v0.54-push files)
//        to prove the cases FAIL there.
// Exit 1 on any failure.
'use strict';
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

let root = path.resolve(__dirname, '..');
for (let i = 2; i < process.argv.length; i++) {
  if (process.argv[i] === '--tree') root = path.resolve(process.argv[++i]);
}
function read(rel) {
  const p = path.join(root, rel);
  return fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : '';
}
let pass = 0, fail = 0;
function check(name, cond, extra) {
  if (cond) { pass++; console.log('PASS: ' + name); }
  else { fail++; console.log('FAIL: ' + name + (extra ? ' — ' + extra : '')); }
}
function count(hay, needle) { return hay.split(needle).length - 1; }

const models = read('src/OutlookAccountManager/Models/Models.cs');
const mainXaml = read('src/OutlookAccountManager/MainWindow.xaml');
const mainCs = read('src/OutlookAccountManager/MainWindow.xaml.cs');
const cdp = read('src/OutlookAccountManager/Services/CdpBrowserService.cs');
const bw = read('src/OutlookAccountManager/Views/BrowserWindow.xaml.cs');
const cred = read('src/OutlookAccountManager/Services/CredentialService.cs');
const tipXaml = read('src/OutlookAccountManager/Views/TwoFactorModeTipWindow.xaml');
const tipCs = read('src/OutlookAccountManager/Views/TwoFactorModeTipWindow.xaml.cs');

// M1: setting + flag, safe defaults (old settings files -> Auto,
// pop-up not yet shown).
check('M1 TwoFactorMode setting defaults to Auto',
  /public string TwoFactorMode \{ get; set; \} = "Auto";/.test(models));
check('M1 TwoFactorModePopupShown flag defaults false',
  /public bool TwoFactorModePopupShown \{ get; set; \} = false;/.test(models));

// M2: Settings UI + wiring.
check('M2 Settings has the 2FA mode combo (Auto + Manual items)',
  mainXaml.includes('x:Name="SetTwoFactorMode"') &&
  mainXaml.includes('Tag="Auto"') && mainXaml.includes('Tag="Manual"') &&
  mainXaml.includes('Set_TwoFactorModeNote'));
check('M2 load wiring selects the combo by Tag',
  mainCs.includes('SetTwoFactorMode.SelectedItem'));
check('M2 save wiring stores the combo Tag (Auto fallback)',
  mainCs.includes('st.TwoFactorMode = (SetTwoFactorMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Auto";'));

// M3: the helper's three branches.
const helperAt = mainCs.indexOf('private void MaybeQueueTwoFactorAfterCreation(TwoFactorTarget target, bool setupRequested)');
const helperBody = helperAt >= 0 ? mainCs.slice(helperAt, helperAt + 1400) : '';
check('M3 helper exists', helperAt >= 0);
check('M3 Manual mode logs clearly and returns without queueing',
  helperBody.includes('Log_TwoFactorManualFmt') &&
  /TwoFactorMode, "Manual"[\s\S]*?Log_TwoFactorManualFmt[\s\S]*?return;/.test(helperBody));
check('M3 Auto mode queues the wizard',
  helperBody.includes('QueueTwoFactorSetup(target);'));
check('M3 setup not requested keeps the skipped log',
  helperBody.includes('LogTwoFactorSkipped(target.Email);'));

// M4: 8 automatic sites through the helper; button direct.
// MaybeQueueTwoFactorAfterCreation( = 2 definitions + 1 internal
// email->target forward + 8 automatic sites = 11.
// QueueTwoFactorSetup( = 2 definitions + 1 email->target forward +
// 1 helper call + 1 explicit button call = 5. Any new direct
// automatic call breaks this.
check('M4 all 8 automatic sites use the helper (11 mentions)',
  count(mainCs, 'MaybeQueueTwoFactorAfterCreation(') === 11,
  'got ' + count(mainCs, 'MaybeQueueTwoFactorAfterCreation('));
check('M4 only the helper + explicit button queue directly (5 mentions)',
  count(mainCs, 'QueueTwoFactorSetup(') === 5,
  'got ' + count(mainCs, 'QueueTwoFactorSetup('));

// M5: one-time pop-up.
check('M5 pop-up window exists with Settings + Later buttons',
  tipXaml.includes('x:Name="SettingsBtn"') && tipXaml.includes('x:Name="LaterBtn"') &&
  tipCs.includes('Title_TwoFactorModeTip') && tipCs.includes('Msg_TwoFactorModeTip') &&
  tipCs.includes('Btn_TwoFactorModeSettings') && tipCs.includes('Btn_TwoFactorModeLater'));
const tipFnAt = mainCs.indexOf('private void MaybeShowTwoFactorModeTip()');
const tipFn = tipFnAt >= 0 ? mainCs.slice(tipFnAt, tipFnAt + 1600) : '';
check('M5 pop-up shows once: flag check, then flag set + saved',
  tipFn.includes('if (_settings.Current.TwoFactorModePopupShown) return;') &&
  tipFn.includes('_settings.Current.TwoFactorModePopupShown = true;') &&
  tipFn.includes('_settings.Save();'));
check('M5 Settings button redirects to Settings + highlights the option',
  tipFn.includes('ShowPage("Settings")') && tipFn.includes('HighlightTwoFactorModeOption();') &&
  mainCs.includes('SetTwoFactorModeCard.BorderBrush'));
check('M5 hooked after both license paths (2 calls + definition)',
  count(mainCs, 'MaybeShowTwoFactorModeTip()') === 3,
  'got ' + count(mainCs, 'MaybeShowTwoFactorModeTip()'));

// K1: re-auth return, both drivers.
for (const [name, src] of [['CDP', cdp], ['BuiltIn', bw]]) {
  check(`K1 ${name}: re-auth click stamps _twoFactorReauthAt`,
    src.includes('_twoFactorReauthAt = DateTime.UtcNow;'));
  check(`K1 ${name}: return fires 20s after re-auth on unknown page`,
    /_twoFactorReauthDone && !_twoFactorReauthReturnTried && step == "unknown"[\s\S]{0,200}?\(DateTime\.UtcNow - _twoFactorReauthAt\)\.TotalSeconds >= 20/.test(src));
  check(`K1 ${name}: old inner re-auth branch removed`,
    !src.includes("return to the wizard's entry URL"));
}
// K2: needCode Credential Manager fallback, both drivers.
for (const [name, src] of [['CDP', cdp], ['BuiltIn', bw]]) {
  const at = src.indexOf('CredentialService.ReadTwoFactorKey(_originalEmail)');
  check(`K2 ${name}: needCode reads saved key before pausing`,
    at >= 0 && src.slice(at, at + 400).includes('PauseForChallenge("twofactor-help")'));
}
// K3: export missing-secret wording.
check('K3 export missing 2FA key cell says so',
  mainCs.includes('twoFa = L.T("Exp_TwoFactorKeyMissing");'));
check('K3 export missing recovery code cell says so',
  mainCs.includes('recCode = L.T("Exp_RecoveryCodeMissing");'));
// K4 CONTROL: write target == read target; effective-email re-key.
check('K4 control: 2FA key target is OutlookAccountManager:2fa:<email> for save + read',
  cred.includes('Prefix + "2fa:" + email') &&
  mainCs.includes('CredentialService.ReadTwoFactorKey(a.Email)') &&
  mainCs.includes('CredentialService.SaveTwoFactorKey(email, key)'));
check('K4 control: UpdateEmail re-keys _originalEmail in both drivers',
  cdp.includes('_originalEmail = email.Trim();') && bw.includes('_originalEmail = email.Trim();'));

// S1: startup timing + deferral + async license lock.
check('S1 every startup phase timed into the Logs summary',
  mainCs.includes('_startupTimings.Add($"{name}={sw.ElapsedMilliseconds}ms");') &&
  mainCs.includes('L.T("Log_StartupTimingFmt", string.Join(", ", _startupTimings)'));
check('S1 non-critical work deferred past first paint',
  mainCs.includes('MainWindow_Loaded_DeferredStartup') &&
  mainCs.includes('"Log history (deferred)"') &&
  mainCs.includes('"RefreshResources (deferred)"') &&
  mainCs.includes('"PruneLogs (deferred)"'));
check('S1 license validate async + timed, lock guard intact',
  mainCs.includes('LicenseValidate={sw.ElapsedMilliseconds}ms') &&
  mainCs.includes('await EnsureLicensedAsync();') &&
  /_licenseActivated/.test(mainCs));

// L1: crisp in-app logos.
check('L1 4 in-app Images render logo-classic.png + HighQuality',
  count(mainXaml, 'Source="pack://application:,,,/Assets/logo-classic.png" RenderOptions.BitmapScalingMode="HighQuality"') === 4,
  'got ' + count(mainXaml, 'logo-classic.png'));
check('L1 no in-app Image stretches logo-classic.ico any more',
  count(mainXaml, 'Source="pack://application:,,,/Assets/logo-classic.ico"') === 0);
const pngB64 = read('src/OutlookAccountManager/Assets/logo-classic.png.b64').trim();
let pngHash = '';
try { pngHash = crypto.createHash('sha256').update(Buffer.from(pngB64, 'base64')).digest('hex'); } catch { }
check('L1 logo-classic.png.b64 is the classic 256px PNG (sha256 pinned)',
  pngHash === '80ddea5835a6e0cf5531ef5c2f5b218fa0dfd6fc28ab609aaaadfb118bf4ff77',
  'got ' + (pngHash || '(missing)'));

// I1: strings.
const newKeys = ['Set_TwoFactorMode', 'Set_TwoFactorModeAuto', 'Set_TwoFactorModeManual',
  'Set_TwoFactorModeNote', 'Log_TwoFactorManualFmt', 'Exp_TwoFactorKeyMissing',
  'Exp_RecoveryCodeMissing', 'Title_TwoFactorModeTip', 'Msg_TwoFactorModeTip',
  'Btn_TwoFactorModeSettings', 'Btn_TwoFactorModeLater', 'Log_StartupTimingFmt'];
for (const lang of ['en', 'ur', 'bn', 'es']) {
  const s = read(`src/OutlookAccountManager/Strings/Strings.${lang}.xaml`);
  const total = count(s, 'x:Key=');
  const missing = newKeys.filter(k => !s.includes(`x:Key="${k}"`));
  check(`I1 ${lang}: 826 keys incl. all 12 v0.55 keys`,
    total === 826 && missing.length === 0,
    `total=${total} missing=${missing.join(',')}`);
}
// V1: version (collateral pin updated v0.56: VERSION and the
// extension manifests must agree, whatever the current version).
const v1Version = read('VERSION').trim();
check('V1 VERSION present (0.55+)', /^0\.(5[5-9]|[6-9]\d)$/.test(v1Version));
check('V1 extension manifests match VERSION',
  read('extension/manifest.json').includes('"version": "' + v1Version + '.0"') &&
  read('extension/manifest.firefox.json').includes('"version": "' + v1Version + '.0"'));

// C1: credit change (his order 2026-12-15).
check('C1 both credit surfaces show Meta Box Elevate linked to the exact URL',
  count(mainXaml, 'NavigateUri="https://share.google/W6NwtHOGuRd02Ed1H"') === 2 &&
  count(mainXaml, '<Run Text="Meta Box Elevate"/>') === 2);
check('C1 old credit name + URL gone from the UI',
  !mainXaml.includes('shoaibazeez.com') && !mainXaml.includes('Shoaib Azeez'));

console.log(`test-v055-2fa: ${pass} passed, ${fail} failed (tree: ${root})`);
process.exit(fail ? 1 : 0);
