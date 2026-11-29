// Live-extension version test (v0.18, Item 2).
// Run: node scripts/test-extension-version.js
// (Build the host first: dotnet build src/NativeHost/... -c Release.
// The gate script scripts/check-extension-version.ps1 does that.)
//
// The bug: a manually installed .xpi never auto-updates, so the
// browser could still run a stale 0.16 extension while the app
// shipped 0.17 — and the 0.17 DOB fix never reached the browser.
// The fix: background.js sends {"type":"hello","version":..,
// "browser":..} on connect; the host writes extension-version.json;
// the app polls it and shows the LIVE version (Browser Options page)
// + logs once when it is stale.
//
// This test drives the REAL built host over its stdio native-
// messaging protocol (4-byte LE length + UTF-8 JSON), with an
// isolated datadir, and proves:
//   1. hello -> {"type":"ok"} and extension-version.json is written
//      with the sent version + browser + timestamp.
//   2. a second hello OVERWRITES the marker (newest connect wins).
//   3. ping -> pong and does NOT touch the marker (handshake only).
//   4. an unknown message type -> error, marker untouched.
'use strict';

var fs = require('fs');
var os = require('os');
var path = require('path');
var child_process = require('child_process');

var ROOT = path.resolve(__dirname, '..');
var DLL = path.join(ROOT, 'src', 'NativeHost', 'OutlookAccountManager.NativeHost',
  'bin', 'Release', 'net8.0', 'OutlookAccountManager.NativeHost.dll');

var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

// ---------- isolated LocalApplicationData (same pattern as
// test-fill-queue-race.js: OAM_HOST_DATADIR is the one override
// the host honours on BOTH platforms) ----------
var TMP = fs.mkdtempSync(path.join(os.tmpdir(), 'oam-ext-version-'));
var LOCAL_APP_DATA = path.join(TMP, 'localappdata');
fs.mkdirSync(LOCAL_APP_DATA, { recursive: true });
var MARKER = path.join(LOCAL_APP_DATA, 'OutlookAccountManager', 'native-host', 'extension-version.json');

function readMarker() {
  try { return JSON.parse(fs.readFileSync(MARKER, 'utf8')); } catch (e) { return null; }
}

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
    XDG_DATA_HOME: LOCAL_APP_DATA,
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

async function main() {
  if (!fs.existsSync(DLL)) {
    console.log('FAIL: host dll not built: ' + DLL + ' — run: dotnet build src/NativeHost/OutlookAccountManager.NativeHost -c Release');
    process.exit(1);
  }
  var host = HostSession();
  try {
    // 1. hello (Firefox, current) writes the marker.
    var r1 = await host.send({ type: 'hello', version: '0.18.0', browser: 'Firefox' });
    check('hello replies ok', r1 && r1.type === 'ok', r1);
    var m1 = readMarker();
    check('marker written with version', m1 && m1.version === '0.18.0', m1);
    check('marker written with browser', m1 && m1.browser === 'Firefox', m1);
    check('marker has timestamp', m1 && typeof m1.at === 'string' && m1.at.length > 0, m1);

    // 2. a second hello (stale Chromium) overwrites it.
    var r2 = await host.send({ type: 'hello', version: '0.16.0', browser: 'Chromium' });
    check('second hello replies ok', r2 && r2.type === 'ok', r2);
    var m2 = readMarker();
    check('marker overwritten by newest hello', m2 && m2.version === '0.16.0' && m2.browser === 'Chromium', m2);

    // 3. ping does not touch the marker.
    var r3 = await host.send({ type: 'ping' });
    check('ping replies pong', r3 && r3.type === 'pong', r3);
    var m3 = readMarker();
    check('ping leaves marker untouched', m3 && m3.version === '0.16.0' && m3.browser === 'Chromium', m3);

    // 4. unknown type errors, marker untouched.
    var r4 = await host.send({ type: 'nonsense' });
    check('unknown type replies error', r4 && r4.type === 'error', r4);
    var m4 = readMarker();
    check('unknown type leaves marker untouched', m4 && m4.version === '0.16.0', m4);
  } finally {
    host.kill();
    try { fs.rmSync(TMP, { recursive: true, force: true }); } catch (e) {}
  }
  if (failures > 0) { console.log('test-extension-version FAILED (' + failures + ' failure(s))'); process.exit(1); }
  console.log('test-extension-version OK (hello writes/overwrites marker; ping + unknown type leave it alone).');
}

main().catch(function (e) { console.log('FAIL: ' + (e && e.message)); process.exit(1); });
