#!/usr/bin/env node
// v0.50 — key deactivation (item 3, Shoaib 2026-12-02 12:02 EST).
// Usage: node scripts/test-v050-deactivate.js [MainWindow.xaml]
//        [LicenseService.cs] [MainWindow.xaml.cs] [docs-dir]
//        [Strings-dir] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT: a user who reinstalls Windows gets a NEW hardware id. The
// old device row stays bound to the key, so the 1-device limit stays
// used up and re-activation on the fresh install fails with
// "limit_reached". The fix is a "Deactivate Key" button in Settings ->
// About (near the license rows) so the user deactivates BEFORE
// reinstalling, freeing the slot.
//
// PIECES (all must hold):
//  1. Migration 3 SQL (docs/supabase-migration-deactivate-license.sql,
//     copy in delivery/license-system/): SECURITY DEFINER RPC
//     deactivate_license(p_key text, p_hwid text) deleting the matching
//     devices row. No deactivate RPC existed before (grep-verified
//     2026-12-02 12:02 EST — the schema has activate/validate/heartbeat
//     only). The body qualifies license_id as public.devices.license_id
//     (migration 2 lesson — Postgres 42702 ambiguity).
//  2. LicenseService.DeactivateAsync + ParseDeactivateResponse +
//     DeactivateResult. ORDER MATTERS: the local cached activation
//     (Credential Manager target OutlookAccountManager:license) is wiped
//     ONLY after the server confirms (DeleteLicense after result.Ok).
//     Server unreachable / RPC missing (Postgres 42883 — migration
//     never run) -> the real failure reason, everything stays as-is.
//  3. About button (LicenseDeactivateKeyBtn, next to Change Key) +
//     handler: confirm dialog first, loud error on failure, app
//     unlicensed again on success (activation window re-opens, FORAN
//     LOCK). Disabled while no key is active.
//  4. i18n: 7 new Lic_Deactivate* keys in all 4 languages (807 x 4 at v0.50 items 1-8; 809 x 4 since items 9-11 added Bw_NoticeBanner + Verify_Notice; 811 x 4 since v0.51 added Log_WaitingForFmt + Msg_BuiltinBlockFallbackGuidance).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const mainXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const svcPath = process.argv[3] || path.join(root, 'src/OutlookAccountManager/Services/LicenseService.cs');
const csPath = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const docsDir = process.argv[5] || path.join(root, 'docs');
const stringsDir = process.argv[6] || path.join(root, 'src/OutlookAccountManager/Strings');
const versionFile = process.argv[7] || path.join(root, 'VERSION');
const appVersionCs = process.argv[8] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');

function read(p) { return fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : ''; }
const xaml = read(mainXaml);
const svc = read(svcPath);
const cs = read(csPath);
const ver = read(versionFile).trim();
const av = read(appVersionCs);
const migration = read(path.join(docsDir, 'supabase-migration-deactivate-license.sql'));

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}

// --- 1. Migration 3 SQL. ---
check('migration 3 file exists (docs/)', migration.length > 0,
  migration.length > 0 ? 'docs/supabase-migration-deactivate-license.sql present' : 'MISSING — Shoaib runs it in the Supabase SQL Editor like migration 2');
check('RPC deactivate_license(p_key text, p_hwid text) defined',
  migration.includes('deactivate_license(p_key text, p_hwid text)'),
  'exact signature (key + hardware id)');
check('RPC is SECURITY DEFINER',
  /deactivate_license[\s\S]*?security definer/i.test(migration),
  'anon cannot delete from devices directly (RLS)');
check('deletes the matching devices row (qualified license_id)',
  migration.includes('delete from public.devices where public.devices.license_id'),
  'public.devices.license_id qualified — migration 2 lesson (Postgres 42702)');
check("returns 'not_bound' when no device row matches",
  migration.includes("'not_bound'"),
  'nothing to free is reported, not silently ok');
check("returns 'invalid' / 'revoked' / 'expired' for bad keys",
  migration.includes("'invalid'") && migration.includes("'revoked'") && migration.includes("'expired'"),
  'same reason vocabulary as activate/validate');

// --- 2. LicenseService. ---
check('DeactivateAsync() exists',
  svc.includes('public async Task<DeactivateResult> DeactivateAsync()'),
  'the service method');
check('DeactivateAsync calls the deactivate_license RPC',
  svc.includes('CallRpcAsync("deactivate_license"'),
  'same multi-route CallRpcAsync as activate/validate (proxy-aware)');
check('ParseDeactivateResponse exists (one-row ok/reason parser)',
  svc.includes('internal static DeactivateResult ParseDeactivateResponse'),
  'unit-tested in tests/LicenseTest section 11');
check('DeactivateResult record exists',
  svc.includes('DeactivateResult(bool Ok, string Reason'),
  'Ok + Reason (+ Detail)');
check("DeactivateAsync returns 'not_activated' when nothing is stored",
  svc.includes('return new DeactivateResult(false, "not_activated")'),
  'no stored key -> nothing to deactivate');
const deact = (svc.match(/public async Task<DeactivateResult> DeactivateAsync\(\)[\s\S]*?\n    \}/) || [''])[0];
const okIdx = deact.indexOf('if (result.Ok)');
const delIdx = deact.indexOf('CredentialService.DeleteLicense()');
check('local cache wiped ONLY after the server confirms',
  okIdx >= 0 && delIdx >= 0 && delIdx > okIdx,
  okIdx >= 0 && delIdx >= 0
    ? (delIdx > okIdx ? 'DeleteLicense() sits after if (result.Ok)' : 'DeleteLicense() BEFORE the ok check — would strand the user')
    : 'DeleteLicense-after-ok pattern not found');
check('network failures map to their real reason',
  deact.includes('MapFailureReason'),
  'server unreachable is not silent (42883 surfaces via Detail)');
check('deactivate_license in the RPC-only list (no direct table REST)',
  svc.includes('deactivate_license'),
  'check-license.ps1 rule 3 pins all four RPCs');

// --- 3. About button + handler. ---
const aboutIdx = xaml.indexOf('SettingsTabAbout');
check('SettingsTabAbout exists', aboutIdx >= 0, 'the Deactivate button lives there');
const about = aboutIdx >= 0 ? xaml.slice(aboutIdx) : '';
check('LicenseDeactivateKeyBtn in About (next to Change Key)',
  about.includes('x:Name="LicenseDeactivateKeyBtn"'),
  'the button');
check('button shows Lic_Deactivate (i18n, not hardcoded)',
  about.includes('Content="{DynamicResource Lic_Deactivate}"'),
  'label is translated');
check('button wires Click=LicenseDeactivateKeyBtn_Click',
  about.includes('Click="LicenseDeactivateKeyBtn_Click"'),
  'handler wired');
check('handler exists in code-behind',
  cs.includes('private async void LicenseDeactivateKeyBtn_Click'),
  'async handler');
check('handler asks first (confirm dialog)',
  cs.includes('DialogService.Confirm(L.T("Lic_DeactivateConfirm")'),
  'no silent deactivation');
check('handler calls _license.DeactivateAsync()',
  cs.includes('_license.DeactivateAsync()'),
  'the service call');
check('success makes the app unlicensed again',
  cs.includes('_licenseActivated = false;'),
  'FORAN LOCK: activation window re-opens via EnsureLicensedAsync');
check('failure shows a loud error (nothing changes silently)',
  cs.includes('DialogService.ShowError(failText, L.T("Lic_DeactivateTitle"))'),
  'ShowError + title');
check('not_bound shows its own message',
  cs.includes('Lic_DeactivateNotBound'),
  'the device row was already gone');
check('button disabled while no key is active',
  cs.includes('LicenseDeactivateKeyBtn.IsEnabled = stored != null'),
  'RefreshLicenseStatus gates it on the stored activation');

// --- 4. i18n: 7 new keys x 4. ---
const newKeys = ['Lic_Deactivate', 'Lic_DeactivateTitle', 'Lic_DeactivateConfirm',
  'Lic_DeactivateDone', 'Lic_DeactivateFailed', 'Lic_DeactivateNotBound', 'Lic_DeactivateNoKey'];
for (const lang of ['en', 'ur', 'bn', 'es']) {
  const dict = read(path.join(stringsDir, `Strings.${lang}.xaml`));
  const missing = newKeys.filter(k => !dict.includes(`x:Key="${k}"`));
  check(`i18n ${lang}: all 7 Lic_Deactivate* keys present`,
    missing.length === 0, missing.length === 0 ? 'all 7 present' : `missing: ${missing.join(', ')}`);
  const count = (dict.match(/x:Key="/g) || []).length;
  check(`i18n ${lang}: 814 keys (811 + 3 v0.52: Log_StartedFmt + Log_TwoFactorNoButtonFmt + Log_TwoFactorDiagFmt)`,
    count === 814, `got ${count}`);
}

// --- Version. ---
check('VERSION is 0.53', ver === '0.53', `got ${ver}`);
check('AppVersion Display is v0.53', av.includes('Display = "v0.53"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
