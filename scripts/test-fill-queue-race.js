// Per-entry FIFO fill-queue race test (v0.17, Task 1).
// Run: node scripts/test-fill-queue-race.js
// (Build the host first: dotnet build src/NativeHost/... -c Release.
// The gate script scripts/check-dob-autofill.ps1 does that.)
//
// The old bug: ONE shared pending-fill.json + a 4s launch stagger.
// A browser slower than ~4s to start fetched the NEXT entry's fill
// (or none) — data.dob empty -> fillDobFields returned at once and
// the DOB was never filled. The fix: the app enqueues one file per
// entry (pending-fills/queue/) and the native host ATOMICALLY CLAIMS
// the oldest unclaimed file per getFill (File.Move into claimed/).
//
// This test drives the REAL built host over its stdio native-
// messaging protocol (4-byte LE length + UTF-8 JSON), with an
// isolated LocalApplicationData, and proves:
//   1. two hosts asking at the SAME time claim DIFFERENT entries —
//      the oldest first, no duplicates, no cross-fill (the race).
//   2. a slow starter still gets ITS OWN entry: entry A enqueued
//      first, entry B second — the host that connects LATE still
//      claims A (oldest unclaimed), never B.
//   3. reclaim by claimId returns the SAME fill (service-worker
//      restart) and never consumes the next entry.
//   4. an unknown claimId returns null — never another entry's fill.
//   5. fillDone deletes ONLY that entry's claimed fill; the other
//      entry's claimed fill stays.
//   6. an expired (>30 min) unclaimed fill is pruned, never handed out.
//   7. legacy fallback: an empty queue + legacy pending-fill.json
//      still returns the legacy fill (older app builds keep working).
'use strict';

var fs = require('fs');
var os = require('os');
var path = require('path');
var crypto = require('crypto');
var child_process = require('child_process');

var ROOT = path.resolve(__dirname, '..');
var DLL = path.join(ROOT, 'src', 'NativeHost', 'OutlookAccountManager.NativeHost',
  'bin', 'Release', 'net8.0', 'OutlookAccountManager.NativeHost.dll');

var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

// ---------- isolated LocalApplicationData ----------
// .NET on Linux: %LocalApplicationData% = $HOME/.local/share.
// On Windows it is %LOCALAPPDATA% — BUT the shell known-folder API
// ignores a LOCALAPPDATA env var set on the child process, so the
// test CANNOT redirect a Windows host that way (v0.17 CI red: every
// getFill returned null, marker landed in the real profile). The host
// honours OAM_HOST_DATADIR on both platforms instead (Program.cs) —
// that is the redirect this test relies on; HOME/XDG/LOCALAPPDATA
// below are belt-and-braces for the Linux path only.
var TMP = fs.mkdtempSync(path.join(os.tmpdir(), 'oam-queue-race-'));
var LOCAL_APP_DATA = path.join(TMP, 'localappdata');
fs.mkdirSync(LOCAL_APP_DATA, { recursive: true });
var PENDING_DIR = path.join(LOCAL_APP_DATA, 'OutlookAccountManager', 'native-host');
var QUEUE_DIR = path.join(PENDING_DIR, 'pending-fills', 'queue');
var CLAIMED_DIR = path.join(PENDING_DIR, 'pending-fills', 'claimed');
fs.mkdirSync(QUEUE_DIR, { recursive: true });
fs.mkdirSync(CLAIMED_DIR, { recursive: true });

function queueFile(claimId, originalEmail, createdAtUtc) {
  var payload = {
    email: originalEmail, username: originalEmail.split('@')[0], password: 'Pw123456',
    firstName: 'Test', lastName: 'User', dob: '1998-05-14', country: 'USA',
    recoveryEmail: '', skipRecovery: 'true', originalEmail: originalEmail,
    lang: 'en', claimId: claimId, createdAtUtc: createdAtUtc
  };
  var name = 'fill-' + createdAtUtc.replace(/[-:T.Z]/g, '').slice(0, 17) + '-' + claimId.slice(0, 8) + '.json';
  var p = path.join(QUEUE_DIR, name);
  fs.writeFileSync(p, JSON.stringify(payload));
  return p;
}

function listDir(dir) {
  try { return fs.readdirSync(dir).sort(); } catch (e) { return []; }
}

function claimOfFile(dir, originalEmail) {
  return listDir(dir).filter(function (f) {
    try {
      var j = JSON.parse(fs.readFileSync(path.join(dir, f), 'utf8'));
      return j.originalEmail === originalEmail;
    } catch (e) { return false; }
  });
}

// ---------- native-host stdio session ----------
// dotnet is ~/.dotnet/dotnet on this machine (not always on PATH) —
// resolve it: $DOTNET_EXE, then PATH, then the usual homes.
function findDotnet() {
  if (process.env.DOTNET_EXE && fs.existsSync(process.env.DOTNET_EXE)) return process.env.DOTNET_EXE;
  var cands = [
    path.join(os.homedir(), '.dotnet', 'dotnet'),
    '/usr/share/dotnet/dotnet',
    '/usr/local/share/dotnet/dotnet'
  ];
  for (var i = 0; i < cands.length; i++) { if (fs.existsSync(cands[i])) return cands[i]; }
  return 'dotnet';
}
var DOTNET = findDotnet();
function HostSession() {
  var env = Object.assign({}, process.env, {
    HOME: TMP,
    LOCALAPPDATA: LOCAL_APP_DATA,
    // .NET on Linux: LocalApplicationData = $XDG_DATA_HOME when set,
    // else $HOME/.local/share — point it straight at the temp tree
    // so the host reads the SAME dir this test writes the queue in.
    XDG_DATA_HOME: LOCAL_APP_DATA,
    // v0.17 fix (Windows CI): on Windows the shell known-folder API
    // IGNORES the LOCALAPPDATA env var, so XDG/LOCALAPPDATA alone
    // cannot redirect the host there — OAM_HOST_DATADIR is the one
    // override the host honours on BOTH platforms (see Program.cs).
    OAM_HOST_DATADIR: LOCAL_APP_DATA
  });
  var proc = child_process.spawn(DOTNET, [DLL], { env: env, stdio: ['pipe', 'pipe', 'pipe'] });
  var buf = Buffer.alloc(0);
  var waiting = [];
  proc.stdout.on('data', function (chunk) {
    buf = Buffer.concat([buf, chunk]);
    while (buf.length >= 4) {
      var len = buf.readUInt32LE(0);
      if (buf.length < 4 + len) break;
      var msg = JSON.parse(buf.slice(4, 4 + len).toString('utf8'));
      buf = buf.slice(4 + len);
      var w = waiting.shift();
      if (w) w(msg);
    }
  });
  var stderr = '';
  proc.stderr.on('data', function (c) { stderr += c.toString(); });
  return {
    proc: proc,
    send: function (obj) {
      return new Promise(function (resolve, reject) {
        waiting.push(resolve);
        var body = Buffer.from(JSON.stringify(obj), 'utf8');
        var head = Buffer.alloc(4);
        head.writeUInt32LE(body.length, 0);
        proc.stdin.write(Buffer.concat([head, body]));
        setTimeout(function () { reject(new Error('host reply timeout for ' + JSON.stringify(obj) + ' stderr: ' + stderr)); }, 10000);
      });
    },
    kill: function () { try { proc.kill(); } catch (e) {} }
  };
}

function sleep(ms) { return new Promise(function (r) { setTimeout(r, ms); }); }

async function main() {
  if (!fs.existsSync(DLL)) {
    console.log('FAIL: host dll not built: ' + DLL + ' — run: dotnet build src/NativeHost/OutlookAccountManager.NativeHost -c Release');
    process.exit(1);
  }
  var now = new Date();
  var iso = function (d) { return d.toISOString(); };

  // Case 1: oldest-first + per-entry. A enqueued first, B second.
  var claimA = crypto.randomBytes(16).toString('hex');
  var claimB = crypto.randomBytes(16).toString('hex');
  queueFile(claimA, 'alice01@outlook.com', iso(new Date(now.getTime() - 20000)));
  queueFile(claimB, 'bob02@outlook.com', iso(new Date(now.getTime() - 10000)));
  var hostA = HostSession();
  var hostB = HostSession();
  await sleep(300);
  // The SLOW starter: A was enqueued first and its browser connects
  // late — it must still get A (oldest unclaimed), never B.
  var first = await hostA.send({ type: 'getFill' });
  check('1 oldest unclaimed claimed first (slow starter gets its OWN entry, not the next one)',
    first.data && first.data.claimId === claimA && first.data.originalEmail === 'alice01@outlook.com', first.data && first.data.claimId);
  var second = await hostB.send({ type: 'getFill' });
  check('1b second host gets the next entry B — no duplicates, no cross-fill',
    second.data && second.data.claimId === claimB && second.data.dob === '1998-05-14', second.data && second.data.claimId);
  check('1c queue files moved to claimed/ (none left unclaimed)', listDir(QUEUE_DIR).length === 0 && listDir(CLAIMED_DIR).length === 2, { queue: listDir(QUEUE_DIR), claimed: listDir(CLAIMED_DIR) });

  // Case 1d: the true race — two hosts asking at the SAME instant for
  // two fresh entries must claim DIFFERENT ones, exactly once each.
  // (The old code handed BOTH of them the last-written fill; the
  // v0.18 move-only claim duplicated on Windows CI — both got the
  // same entry, cases 2/5b/6 failing as a cascade — so this now
  // runs 5 fresh rounds with fresh host pairs, not one.)
  for (var round = 1; round <= 5; round++) {
    var claimD = crypto.randomBytes(16).toString('hex');
    var claimE = crypto.randomBytes(16).toString('hex');
    queueFile(claimD, 'dan04@outlook.com', iso(new Date(now.getTime() - 5000)));
    queueFile(claimE, 'eve05@outlook.com', iso(new Date(now.getTime() - 4000)));
    var hostG = HostSession();
    var hostH = HostSession();
    await sleep(300);
    var raced = await Promise.all([
      hostG.send({ type: 'getFill' }),
      hostH.send({ type: 'getFill' })
    ]);
    var racedClaims = raced.map(function (r) { return r.data ? r.data.claimId : null; }).sort();
    check('1d.' + round + ' two hosts racing at the same instant claim DIFFERENT entries, exactly once each',
      racedClaims.length === 2 && racedClaims[0] === [claimD, claimE].sort()[0] && racedClaims[1] === [claimD, claimE].sort()[1], racedClaims);
    hostG.kill(); hostH.kill();
  }

  // Case 2 (slow starter, explicit): a THIRD host connecting late, with
  // a fresh entry C enqueued AFTER A/B were claimed, gets C — and a
  // host that had claimed A but "restarts" reclaims A, not C.
  var claimC = crypto.randomBytes(16).toString('hex');
  queueFile(claimC, 'carol03@outlook.com', iso(new Date()));
  var hostC = HostSession();
  await sleep(200);
  var reclaimA = await hostA.send({ type: 'getFill', claimId: claimA });
  check('3 reclaim by claimId returns the SAME fill (worker restart)',
    reclaimA.data && reclaimA.data.claimId === claimA && reclaimA.data.originalEmail === 'alice01@outlook.com', reclaimA.data);
  var lateC = await hostC.send({ type: 'getFill' });
  check('2 late-connecting host claims the next unclaimed entry (C), not a repeat of A/B',
    lateC.data && lateC.data.claimId === claimC, lateC.data && lateC.data.claimId);

  // Case 4: unknown claimId -> null, never another entry's fill.
  var hostD = HostSession();
  await sleep(200);
  var unknown = await hostD.send({ type: 'getFill', claimId: 'deadbeefdeadbeefdeadbeefdeadbeef' });
  check('4 unknown claimId returns null (never another entry\'s fill)', unknown.data === null, unknown);

  // Case 5: fillDone deletes ONLY that entry's claimed fill.
  var done = await hostA.send({ type: 'fillDone', originalEmail: 'alice01@outlook.com' });
  check('5a fillDone answers ok', done.type === 'ok', done);
  check('5b fillDone deleted ONLY Alice\'s claimed fill (Bob + Carol stay)',
    claimOfFile(CLAIMED_DIR, 'alice01@outlook.com').length === 0
    && claimOfFile(CLAIMED_DIR, 'bob02@outlook.com').length === 1
    && claimOfFile(CLAIMED_DIR, 'carol03@outlook.com').length === 1,
    { claimed: listDir(CLAIMED_DIR) });
  var completedPath = path.join(PENDING_DIR, 'completed-creation.json');
  var completed = fs.existsSync(completedPath) ? JSON.parse(fs.readFileSync(completedPath, 'utf8')) : null;
  check('5c fillDone still writes the completed-creation marker', completed && completed.originalEmail === 'alice01@outlook.com', completed);

  // Case 6: expired unclaimed fill is pruned, never handed out.
  var claimOld = crypto.randomBytes(16).toString('hex');
  var claimNew = crypto.randomBytes(16).toString('hex');
  var oldFile = queueFile(claimOld, 'old99@outlook.com', iso(new Date(now.getTime() - 31 * 60000)));
  queueFile(claimNew, 'new04@outlook.com', iso(new Date()));
  var hostE = HostSession();
  await sleep(200);
  var fresh = await hostE.send({ type: 'getFill' });
  check('6 expired (>30 min) unclaimed fill is pruned, fresh entry claimed instead',
    fresh.data && fresh.data.claimId === claimNew, fresh.data && fresh.data.claimId);
  check('6b expired queue file is gone from disk', !fs.existsSync(oldFile), oldFile);

  // Case 7: legacy fallback — empty queue + legacy pending-fill.json.
  // (Drain the queue first: claim the remaining NEW entry via hostE's
  // second getFill... it is already claimed; clear dirs manually.)
  listDir(QUEUE_DIR).forEach(function (f) { fs.unlinkSync(path.join(QUEUE_DIR, f)); });
  listDir(CLAIMED_DIR).forEach(function (f) { fs.unlinkSync(path.join(CLAIMED_DIR, f)); });
  var legacy = { email: 'legacy05@outlook.com', username: 'legacy05', password: 'Pw123456', firstName: 'Leg', lastName: 'Acy', dob: '2000-01-02', country: 'USA', recoveryEmail: '', skipRecovery: 'true', originalEmail: 'legacy05@outlook.com', lang: 'en' };
  fs.writeFileSync(path.join(PENDING_DIR, 'pending-fill.json'), JSON.stringify(legacy));
  var hostF = HostSession();
  await sleep(200);
  var leg = await hostF.send({ type: 'getFill' });
  check('7 legacy single pending-fill.json still served when the queue is empty',
    leg.data && leg.data.originalEmail === 'legacy05@outlook.com' && leg.data.dob === '2000-01-02', leg.data);

  [hostA, hostB, hostC, hostD, hostE, hostF, hostG, hostH].forEach(function (h) { h.kill(); });
  try { fs.rmSync(TMP, { recursive: true, force: true }); } catch (e) {}

  if (failures > 0) { console.log('test-fill-queue-race FAILED: ' + failures + ' failure(s)'); process.exit(1); }
  console.log('test-fill-queue-race OK (7 cases: concurrent FIFO claims / slow-starter owns its entry / reclaim by claimId / unknown claimId null / fillDone deletes only its own claim + marker / expired prune / legacy fallback).');
}

main().catch(function (e) {
  console.log('FAIL: test-fill-queue-race crashed: ' + (e && e.stack || e));
  process.exit(1);
});
