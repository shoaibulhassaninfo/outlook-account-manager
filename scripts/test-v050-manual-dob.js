#!/usr/bin/env node
// v0.50 (Item 10) — MANUAL DOB mode source pins.
// Usage: node scripts/test-v050-manual-dob.js [MainWindow.xaml.cs]
//        [CdpBrowserService.cs] [BrowserWindow.xaml.cs] [content.js]
//        [background.js] [NativeHost Program.cs] [NativeHostBridge.cs]
//        [fill-engine.js] [Strings.en.xaml]
// Defaults to the repo files. Exit 1 on any failure. The path args let
// the gate run the FAIL-BEFORE against the v0.49 tree.
//
// CONTEXT (Shoaib, 2026-12-02 12:22 EST): DOB stuck again after 8
// versions of DOB fixes (v0.35-v0.43). His order: fix the flow if
// possible, otherwise remove it — he inputs the date of birth
// himself. DECISION: REMOVE DOB auto-fill. The engine fills everything
// else, pauses at DOB, he types the DOB + clicks Next himself, the
// engine resumes. This SUPERSEDES item 7's "do not touch DOB auto-fill"
// constraint (that was for the calendar-popup styling fix; the popup
// styling from item 7 STAYS untouched).
//
// PINS (behaviour is pinned by scripts/test-dob-fill.js):
//   1. no resetDobNext() call anywhere (engine / content.js / drivers)
//   2. no dobNextStuck flag read or field in either driver script
//   3. FillDriverScript returns early on needDob BEFORE the clickNext line
//   4. no startup AutoDob, no BulkAdd auto-DOB; dice buttons kept
//   5. ApplyTypedDob + PollDobTyped + FillDobTyped/NoticeNoButton wiring
//   6. content.js handles needDob, has no pausedForDobNext, sends dobTyped
//   7. background.js forwards dobTyped; NativeHost writes dob-typed.json;
//      NativeHostBridge exposes TryTakeDobTyped
//   8. i18n DOB strings are manual-DOB wording
//   9. RandomDob18Plus still exists (dice regeneration on demand)
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const mainCs = process.argv[2] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const cdpCs = process.argv[3] || path.join(root, 'src/OutlookAccountManager/Services/CdpBrowserService.cs');
const bwCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs');
const contentJs = process.argv[5] || path.join(root, 'extension/content.js');
const backgroundJs = process.argv[6] || path.join(root, 'extension/background.js');
const nativeHostCs = process.argv[7] || path.join(root, 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs');
const bridgeCs = process.argv[8] || path.join(root, 'src/OutlookAccountManager/Services/NativeHostBridge.cs');
const engineJs = process.argv[9] || path.join(root, 'extension/fill-engine.js');
const stringsEn = process.argv[10] || path.join(root, 'src/OutlookAccountManager/Strings/Strings.en.xaml');
const mw = fs.readFileSync(mainCs, 'utf8');
const cdp = fs.readFileSync(cdpCs, 'utf8');
const bw = fs.readFileSync(bwCs, 'utf8');
const ct = fs.readFileSync(contentJs, 'utf8');
const bg = fs.readFileSync(backgroundJs, 'utf8');
const nh = fs.readFileSync(nativeHostCs, 'utf8');
const br = fs.readFileSync(bridgeCs, 'utf8');
const eng = fs.readFileSync(engineJs, 'utf8');
const sen = fs.readFileSync(stringsEn, 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}

// 1. No resetDobNext() call anywhere (the old engine counter is gone).
for (const [label, text] of [['fill-engine.js', eng], ['content.js', ct], ['CdpBrowserService.cs', cdp], ['BrowserWindow.xaml.cs', bw]]) {
  check(`1 no resetDobNext() call in ${label}`, !/resetDobNext\s*\(\)/.test(text), 'the old engine counter is DELETED with the auto-fill');
}

// 2. No dobNextStuck flag read or R-field in either driver script.
for (const [label, text] of [['CdpBrowserService.cs', cdp], ['BrowserWindow.xaml.cs', bw]]) {
  check(`2a no Flag("dobNextStuck") in ${label}`, !/Flag\("dobNextStuck"\)/.test(text), 'the retry-cap trigger is gone');
  check(`2b no dobNextStuck:false in ${label}`, text.indexOf('dobNextStuck:false') === -1, 'the R field is gone');
}

// 3. FillDriverScript returns early on needDob BEFORE the clickNext line.
for (const [label, text] of [['CdpBrowserService.cs', cdp], ['BrowserWindow.xaml.cs', bw]]) {
  const iNeed = text.indexOf('if(res.needDob)return JSON.stringify(R);');
  const iClick = text.indexOf('E.clickNext()');
  check(`3 needDob early return precedes clickNext in ${label}`, iNeed !== -1 && iClick !== -1 && iNeed < iClick, 'Next is never clicked on an empty DOB');
}

// 4. No startup AutoDob, no BulkAdd auto-DOB; dice buttons kept.
check('4a no startup AutoDob block', mw.indexOf('SafeStartupStep("AutoDob"') === -1, 'the DOB fields start empty');
check('4b no BulkAdd auto-DOB', mw.indexOf('if (BulkDob.SelectedDate == null) BulkDob.SelectedDate = RandomDob18Plus();') === -1, 'an empty bulk DOB stays empty');
for (const btn of ['CrDobRegenBtn', 'BulkDobRegenBtn', 'DashCrDobRegenBtn']) {
  check(`4c dice button ${btn} kept`, mw.indexOf(btn) !== -1, 'regenerate on demand still exists');
}

// 5. ApplyTypedDob + PollDobTyped + FillDobTyped/NoticeNoButton wiring.
check('5a ApplyTypedDob exists', mw.indexOf('private void ApplyTypedDob(') !== -1, 'typed DOB sets the record');
check('5b PollDobTyped exists', mw.indexOf('private void PollDobTyped()') !== -1, 'extension typed-DOB marker polled');
check('5c PollDobTyped is wired on the timer', mw.indexOf('PollDobTyped();') !== -1, 'polled on the 2-second timer');
check('5d FillDobTyped wired on both drivers', (mw.match(/FillDobTyped \+=/g) || []).length === 2, 'window + CDP');
check('5e NoticeNoButton wired on both drivers', (mw.match(/NoticeNoButton \+=/g) || []).length === 2, 'window + CDP');

// 6. content.js: needDob handling, no pausedForDobNext, dobTyped sent.
check('6a content.js pauses on needDob', ct.indexOf('res.needDob') !== -1, 'pause with guidance');
check('6b content.js has no pausedForDobNext', ct.indexOf('pausedForDobNext') === -1, 'the old latch is gone');
check('6c content.js sends dobTyped', ct.indexOf("type: 'dobTyped'") !== -1, 'typed DOB reported to the app');
check('6d content.js has no resetDobNext', ct.indexOf('resetDobNext') === -1, 'no stale engine call');

// 7. background.js + NativeHost + bridge dobTyped chain.
check('7a background.js forwards dobTyped', bg.indexOf("msg.type === 'dobTyped'") !== -1, 'extension -> native host');
check('7b NativeHost handles "dobTyped"', nh.indexOf('case "dobTyped"') !== -1, 'writes dob-typed.json');
check('7c NativeHost has DobTypedPath', nh.indexOf('DobTypedPath') !== -1, 'marker path');
check('7d bridge exposes TryTakeDobTyped', br.indexOf('TryTakeDobTyped()') !== -1, 'app polls the marker');
check('7e bridge has DobTypedPath', br.indexOf('DobTypedPath') !== -1, 'marker path');

// 8. i18n DOB strings are manual-DOB wording (en pin; identical-count
// across languages is pinned by check-license.ps1 / check-vpn-tip.ps1).
function strVal(text, key) {
  const m = text.match(new RegExp(`<system:String x:Key="${key}">([\\s\\S]*?)</system:String>`));
  return m ? m[1] : '';
}
check('8a Bw_DobNextBanner is manual wording', /yourself/i.test(strVal(sen, 'Bw_DobNextBanner')), strVal(sen, 'Bw_DobNextBanner').slice(0, 60));
check('8b Verify_DobNext is manual wording', /yourself/i.test(strVal(sen, 'Verify_DobNext')), strVal(sen, 'Verify_DobNext'));
check('8c Bw_NoticeBanner exists', strVal(sen, 'Bw_NoticeBanner').length > 0, 'item 9 banner key');
check('8d Verify_Notice exists', strVal(sen, 'Verify_Notice').length > 0, 'item 9 pill key');

// 9. RandomDob18Plus still exists (dice regeneration on demand).
check('9 RandomDob18Plus kept', /RandomDob18Plus\(\)/.test(mw), 'the generator stays for the dice buttons');

if (failures > 0) { console.log('test-v050-manual-dob FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-v050-manual-dob OK (v0.50 item 10: no auto-fill paths, needDob guard before Next, form starts empty, typed-DOB chain end to end, manual i18n wording).');
