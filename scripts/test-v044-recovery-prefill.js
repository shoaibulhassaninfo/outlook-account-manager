// test-v044-recovery-prefill.js — v0.44 item (7).
// Replays the DefaultRecoveryEmail wiring rules WITHOUT the WPF UI (no render
// exists on Linux): LoadSettingsIntoUi prefill + SetDefaultRecovery_TextChanged
// + SyncRecoveryBoxesFromSetting + ShowPage refill, for BOTH the pre-fix logic
// (exact-match sync, no refill on navigation) and the post-fix logic (Trim +
// case-insensitive old-default match, empty-box refill when the form opens).
//
// The test PASSES only if: NEW logic passes every scenario AND OLD logic fails
// exactly the break scenarios (b2, b3, d2, e, f) — proving the test can detect
// the break (fail-before) and the fix removes it (pass-after).
//
// Run:  node scripts/test-v044-recovery-prefill.js
// Exit: 0 = new-logic green + old-logic fails where expected; 1 otherwise.

'use strict';

const isBlank = (s) => s == null || s.trim() === '';

// --- Logic under test: faithful mirrors of MainWindow.xaml.cs ---
// LoadSettingsIntoUi (:6357-6360) — identical old/new.
function loadSettingsIntoUi(st) {
  st.settingsBox = st.settings.defaultRecoveryEmail;
  for (const k of ['cr', 'bulk', 'dash'])
    if (isBlank(st.boxes[k])) st.boxes[k] = st.settings.defaultRecoveryEmail;
}
// SetDefaultRecovery_TextChanged (:6426-6435) + save (in-memory here).
function textChanged(st, newText, sync) {
  if (!st.initialized) return;
  const oldDefault = st.settings.defaultRecoveryEmail ?? '';
  const next = (newText ?? '').trim();
  if (next === oldDefault) return;
  st.settings.defaultRecoveryEmail = next;
  st.settingsBox = newText; // the box itself keeps the typed text
  sync(st, oldDefault);
}
// SyncRecoveryBoxesFromSetting — OLD (:6437-6445): exact match, no Trim.
function syncOld(st, oldDefault) {
  const next = st.settings.defaultRecoveryEmail ?? '';
  for (const k of ['cr', 'bulk', 'dash']) {
    const box = st.boxes[k];
    if (isBlank(box) || box === oldDefault) st.boxes[k] = next;
  }
}
// SyncRecoveryBoxesFromSetting — NEW (v0.44): Trim + case-insensitive.
function syncNew(st, oldDefault) {
  const next = st.settings.defaultRecoveryEmail ?? '';
  const oldNorm = (oldDefault ?? '').trim();
  for (const k of ['cr', 'bulk', 'dash']) {
    const box = st.boxes[k];
    if (isBlank(box) ||
        (oldNorm !== '' && box.trim().toLowerCase() === oldNorm.toLowerCase()))
      st.boxes[k] = next;
  }
}
// CaptureDefaultRecoveryEmail (:6450-6458) — first typed address becomes default.
function capture(st, typed, sync) {
  typed = (typed ?? '').trim();
  if (typed === '') return;
  if (!isBlank(st.settings.defaultRecoveryEmail)) return;
  st.settings.defaultRecoveryEmail = typed;
  st.settingsBox = typed;
  sync(st, '');
}
// ShowPage refill — OLD: nothing. NEW (v0.44): RefillEmptyRecoveryBoxes.
function refillEmpty(st) {
  const def = st.settings.defaultRecoveryEmail ?? '';
  if (isBlank(def)) return;
  for (const k of ['cr', 'bulk', 'dash'])
    if (isBlank(st.boxes[k])) st.boxes[k] = def;
}

function freshState(savedDefault) {
  return {
    initialized: true,
    settings: { defaultRecoveryEmail: savedDefault ?? '' },
    settingsBox: '',
    boxes: { cr: '', bulk: '', dash: '' },
  };
}
function assertEq(actual, expected, label, failures) {
  if (actual !== expected)
    failures.push(`${label}: expected ${JSON.stringify(expected)}, got ${JSON.stringify(actual)}`);
}

// Each scenario runs against { sync, refill } and returns failure strings.
const scenarios = [
  { id: 'a', name: 'fresh start, saved default -> all three Create boxes show it',
    run(st, L) { loadSettingsIntoUi(st); const f = [];
      assertEq(st.boxes.cr, 'recovery@example.com', 'cr', f);
      assertEq(st.boxes.bulk, 'recovery@example.com', 'bulk', f);
      assertEq(st.boxes.dash, 'recovery@example.com', 'dash', f);
      assertEq(st.settingsBox, 'recovery@example.com', 'settingsBox', f); return f; },
    setup: () => freshState('recovery@example.com') },
  { id: 'b', name: 'default changed in Settings -> empty + old-default boxes sync, typed override preserved',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.dash = 'other@x.com';
      textChanged(st, 'new@x.com', L.sync); const f = [];
      assertEq(st.boxes.cr, 'new@x.com', 'cr', f);
      assertEq(st.boxes.bulk, 'new@x.com', 'bulk', f);
      assertEq(st.boxes.dash, 'other@x.com', 'dash override kept', f); return f; },
    setup: () => freshState('old@x.com') },
  { id: 'b2', name: 'BREAK: box holds old default + trailing space -> must still sync',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.bulk = 'old@x.com ';
      textChanged(st, 'new@x.com', L.sync); const f = [];
      assertEq(st.boxes.bulk, 'new@x.com', 'bulk (trailing space)', f); return f; },
    setup: () => freshState('old@x.com') },
  { id: 'b3', name: 'BREAK: box holds old default in different case -> must still sync',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.bulk = 'Old@X.com';
      textChanged(st, 'new@x.com', L.sync); const f = [];
      assertEq(st.boxes.bulk, 'new@x.com', 'bulk (case drift)', f); return f; },
    setup: () => freshState('old@x.com') },
  { id: 'c', name: 'no default saved -> boxes stay empty, nothing invented',
    run(st, L) { loadSettingsIntoUi(st); const f = [];
      assertEq(st.boxes.cr, '', 'cr', f);
      assertEq(st.boxes.bulk, '', 'bulk', f);
      assertEq(st.boxes.dash, '', 'dash', f); return f; },
    setup: () => freshState('') },
  { id: 'd', name: 'default cleared in Settings -> boxes holding old default clear too, override preserved',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.dash = 'other@x.com';
      textChanged(st, '', L.sync); const f = [];
      assertEq(st.boxes.cr, '', 'cr', f);
      assertEq(st.boxes.bulk, '', 'bulk', f);
      assertEq(st.boxes.dash, 'other@x.com', 'dash override kept', f); return f; },
    setup: () => freshState('old@x.com') },
  { id: 'd2', name: 'BREAK: default cleared, box holds old default + trailing space -> must clear too',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.bulk = 'old@x.com ';
      textChanged(st, '', L.sync); const f = [];
      assertEq(st.boxes.bulk, '', 'bulk (trailing space)', f); return f; },
    setup: () => freshState('old@x.com') },
  { id: 'e', name: 'BREAK: Create box cleared mid-session, form reopened -> default refills (empty only)',
    run(st, L) { loadSettingsIntoUi(st); st.boxes.cr = ''; // user cleared it
      L.refill(st); const f = [];
      assertEq(st.boxes.cr, 'recovery@example.com', 'cr refilled on open', f);
      assertEq(st.boxes.bulk, 'recovery@example.com', 'bulk untouched', f); return f; },
    setup: () => freshState('recovery@example.com') },
  { id: 'f', name: 'BREAK (how the space gets in): first-time capture from a Create box typed with trailing space, then default changed',
    run(st, L) { capture(st, 'first@x.com ', L.sync); // typed "first@x.com " + Tab
      // box still shows the typed text incl. the space; setting saved trimmed
      st.boxes.cr = 'first@x.com ';
      textChanged(st, 'second@x.com', L.sync); const f = [];
      assertEq(st.settings.defaultRecoveryEmail, 'second@x.com', 'setting', f);
      assertEq(st.boxes.cr, 'second@x.com', 'cr (was old+space)', f); return f; },
    setup: () => freshState('') },
];

const OLD = { sync: syncOld, refill: () => {} };
const NEW = { sync: syncNew, refill: refillEmpty };
const expectOldFail = new Set(['b2', 'b3', 'd2', 'e', 'f']);

let exit = 0;
for (const [tag, L] of [['OLD (pre-fix)', OLD], ['NEW (post-fix)', NEW]]) {
  console.log(`--- ${tag} ---`);
  for (const s of scenarios) {
    const st = s.setup();
    const failures = s.run(st, L);
    const failed = failures.length > 0;
    const wantFail = tag.startsWith('OLD') && expectOldFail.has(s.id);
    const ok = tag.startsWith('NEW') ? !failed : (wantFail === failed);
    if (!ok) exit = 1;
    console.log(`  [${failed ? 'FAIL' : 'pass'}] (${s.id}) ${s.name}` +
      (failed ? ` -- ${failures.join('; ')}` : '') +
      (tag.startsWith('OLD') && !failed && expectOldFail.has(s.id) ? ' -- EXPECTED FAIL, got pass (test blind to break!)' : '') +
      (tag.startsWith('OLD') && failed && !expectOldFail.has(s.id) ? ' -- UNEXPECTED fail (regression in baseline)' : ''));
  }
}
console.log(exit === 0
  ? 'RESULT: PASS — new logic green on all 9 scenarios; old logic fails exactly b2/b3/d2/e/f (fail-before proven).'
  : 'RESULT: FAIL — see lines above.');
process.exit(exit);
