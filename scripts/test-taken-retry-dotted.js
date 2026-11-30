// Engine test — taken-retry dotted variant (v0.15, Task 10).
// Run: node scripts/test-taken-retry-dotted.js  (exit 1 on any failure)
// Covers the shared sequence every host must run identically:
//   retries 1-3 PLAIN (firstname+lastname + digits, NO dot),
//   retries 4-8 DOTTED (firstname.lastname + fresh 2-4 digits),
//   max 8 attempts, suffix ALWAYS 2-4 digits, retry fill BARE
//   (no .com / @outlook.com — v0.12 rule), first fill stays FULL.
// The C# mirrors (BrowserWindow.MakeVariant / CdpBrowserService.
// MakeVariant) carry the same sequence — verified by the build +
// code-path trace, not by this Node test. BuildUsername (first fill
// / name picker) stays dot-free and is NOT touched by this task.
'use strict';

var E = require('../extension/fill-engine.js');

var failures = 0;
function check(name, cond, extra) {
  if (cond) { console.log('PASS: ' + name); }
  else { failures++; console.log('FAIL: ' + name + (extra !== undefined ? ' — ' + JSON.stringify(extra) : '')); }
}

function trailingDigits(s) {
  var m = /(\d+)$/.exec(s || '');
  return m ? m[1] : '';
}

// 1. Max attempts is 8 (3 plain + 5 dotted).
check('1 MAX_USERNAME_ATTEMPTS is 8', E.MAX_USERNAME_ATTEMPTS === 8, E.MAX_USERNAME_ATTEMPTS);

// 2-4. Plain retries 1-3: no dot, suffix lengths 2 / 3 / 2.
var p1 = E.makeVariant('emmawilson', 1, 'Emma', 'Wilson');
check('2 plain retry 1 is emmawilson + 2 digits, no dot', /^emmawilson\d{2}$/.test(p1), p1);
var p2 = E.makeVariant('emmawilson', 2, 'Emma', 'Wilson');
check('3 plain retry 2 is emmawilson + 3 digits, no dot', /^emmawilson\d{3}$/.test(p2), p2);
var p3 = E.makeVariant('emmawilson', 3, 'Emma', 'Wilson');
check('4 plain retry 3 is emmawilson + 2 digits, no dot', /^emmawilson\d{2}$/.test(p3), p3);

// 5. Plain retries never contain a dot, even over many runs.
var plainHasDot = false;
for (var i = 0; i < 50; i++) {
  for (var a = 1; a <= 3; a++) {
    if (E.makeVariant('emmawilson', a, 'Emma', 'Wilson').indexOf('.') !== -1) plainHasDot = true;
  }
}
check('5 plain retries 1-3 never contain a dot (50 runs x 3)', plainHasDot === false);

// 6-9. Dotted retries 4-8: firstname.lastname + 2-4 digits.
[4, 5, 6, 7, 8].forEach(function (a) {
  var v = E.makeVariant('emmawilson', a, 'Emma', 'Wilson');
  check('dotted retry ' + a + ' is emma.wilson + 2-4 digits', /^emma\.wilson\d{2,4}$/.test(v), v);
});

// 10. Dotted suffix is ALWAYS 2-4 digits, never 5+ (50 runs x 5 attempts).
var badSuffix = null;
for (var j = 0; j < 50; j++) {
  for (var b = 4; b <= 8; b++) {
    var dv = E.makeVariant('emmawilson', b, 'Emma', 'Wilson');
    var d = trailingDigits(dv);
    if (d.length < 2 || d.length > 4) badSuffix = dv;
  }
}
check('10 dotted suffix always 2-4 digits, never 5+ (50 runs x 5)', badSuffix === null, badSuffix);

// 11. Dotted variants change digits every time (fresh suffix per retry).
var seen = {};
for (var k = 0; k < 20; k++) seen[E.makeVariant('emmawilson', 4, 'Emma', 'Wilson')] = true;
check('11 dotted retry 4 produces varied digits (20 calls)', Object.keys(seen).length >= 10, Object.keys(seen).length);

// 12. Retry fill is BARE — dotted variant, no .com / @outlook.com.
check('12a retry fill of emma.wilson47 is bare (no domain)',
  E.usernameValueForRetry({ username: 'emma.wilson47' }) === 'emma.wilson47',
  E.usernameValueForRetry({ username: 'emma.wilson47' }));
check('12b retry fill strips a full address to the bare dotted username',
  E.usernameValueForRetry({ username: 'emma.wilson47@outlook.com' }) === 'emma.wilson47',
  E.usernameValueForRetry({ username: 'emma.wilson47@outlook.com' }));

// 13. First fill stays FULL (unchanged v0.10/v0.12 rule).
check('13 first fill is FULL username@outlook.com',
  E.emailValueForStep({ username: 'emmawilson05' }) === 'emmawilson05@outlook.com',
  E.emailValueForStep({ username: 'emmawilson05' }));

// 14. No first/last names => attempts 4+ fall back to PLAIN (never crash, never dot).
var fb = E.makeVariant('emmawilson', 4);
check('14 no names: attempt 4 falls back to plain, no dot', /^emmawilson\d{2,4}$/.test(fb), fb);
var fb2 = E.makeVariant('emmawilson', 8, '', '');
check('14b empty names: attempt 8 falls back to plain, no dot', /^emmawilson\d{2,4}$/.test(fb2), fb2);

// 15. dottedUsernameBase helper.
check('15a dottedUsernameBase Emma/Wilson is emma.wilson',
  E.dottedUsernameBase('Emma', 'Wilson') === 'emma.wilson', E.dottedUsernameBase('Emma', 'Wilson'));
check('15b dottedUsernameBase missing last name is empty',
  E.dottedUsernameBase('Emma', '') === '', E.dottedUsernameBase('Emma', ''));
check('15c dottedUsernameBase strips spaces/case',
  E.dottedUsernameBase('  EMMA ', "O'Brien") === 'emma.obrien', E.dottedUsernameBase('  EMMA ', "O'Brien"));

// 16. Long names: dotted variant never exceeds 64 chars.
var long = E.makeVariant('x', 6, 'AlexandrinaXXXXXXXXXXXXXXXXXXXX', 'ConstantinopoulosYYYYYYYYYYYYYYYY');
check('16 long names truncate to <= 64 chars', long.length <= 64 && long.indexOf('.') !== -1, long);

// 17. Previous-variant base (already ends in digits): digits do not stack to 5+.
var stacked = E.makeVariant('emmawilson87', 1, 'Emma', 'Wilson');
check('17 base ending in digits does not stack (plain retry 1)', /^emmawilson\d{2}$/.test(stacked), stacked);
var stackedDot = E.makeVariant('emmawilson87', 5, 'Emma', 'Wilson');
check('17b base ending in digits does not stack (dotted retry 5)', /^emma\.wilson\d{2,4}$/.test(stackedDot), stackedDot);

// 18. v0.37 (Item 2): EVERY retry 1-8 fills the BARE username only —
// base + fresh 2-4 digits, never '@', never '.com' (the standing rule).
var bareOk = true, bareBad = '';
for (var a18 = 1; a18 <= 8; a18++) {
  var v18 = E.makeVariant('emmawilson', a18, 'Emma', 'Wilson');
  var filled18 = E.usernameValueForRetry({ username: v18 });
  if (filled18 !== v18 || filled18.indexOf('@') !== -1 || filled18.indexOf('.com') !== -1 || !/^(emma\.wilson|emmawilson)\d{2,4}$/.test(filled18)) { bareOk = false; bareBad = filled18; break; }
}
check('18 retries 1-8 all fill BARE (base + 2-4 digits, no @, no .com)', bareOk, bareBad);

// 19. v0.37 (Item 2): the retry value never carries a domain, even
// when the stored username is a full address (restart / stale-data guard).
check('19a retry fill strips a full dotted address to the bare username',
  E.usernameValueForRetry({ username: 'emma.wilson47@outlook.com' }) === 'emma.wilson47',
  E.usernameValueForRetry({ username: 'emma.wilson47@outlook.com' }));
check('19b retry fill of a plain variant is bare',
  E.usernameValueForRetry({ username: 'emmawilson47', email: 'emmawilson47@outlook.com' }) === 'emmawilson47');
check('19c first fill stays FULL even for a variant username',
  E.emailValueForStep({ username: 'emmawilson47' }) === 'emmawilson47@outlook.com');

// 20. v0.37 (Item 2): the variant sequence is 1..8 only — attempt 9
// does not exist; the driver pauses after MAX_USERNAME_ATTEMPTS.
check('20 max attempts is 8 (attempt 9 is a pause, not a variant)', E.MAX_USERNAME_ATTEMPTS === 8);

if (failures > 0) { console.log('test-taken-retry-dotted FAILED: ' + failures + ' failure(s)'); process.exit(1); }
console.log('test-taken-retry-dotted OK (20 cases: max 8 / plain 1-3 / dotted 4-8 / suffix 2-4 / bare retry fill / FULL first fill / no-name fallback / truncation / v0.37: retries 1-8 all bare, no @, no .com / full-address strip / attempt-9 pause).');
