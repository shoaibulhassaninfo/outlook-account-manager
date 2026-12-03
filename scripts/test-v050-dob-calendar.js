#!/usr/bin/env node
// v0.50 — DOB calendar popup design in Dark mode (item 7).
// Usage: node scripts/test-v050-dob-calendar.js [App.xaml] [MainWindow.xaml]
//        [MainWindow.xaml.cs] [VERSION] [AppVersion.cs]
// Defaults to the repo files. Exit 1 on any failure.
//
// CONTEXT (Shoaib, 2026-12-02 12:08 EST): clicking the Date of Birth box
// opens a BIG calendar popup whose design is wrong in Dark mode. The three
// DatePickers share one control — DashCrDob (MainWindow.xaml:575,
// Dashboard quick-create), CrDob (:914, Create Account / Single Create —
// the one he means), BulkDob (:1010, Bulk form) — all SelectedDateFormat=
// "Long", Language="en-GB" (v0.29 item 5).
//
// ROOT CAUSE (traced in App.xaml): DarkDayButton + DarkCalButton were
// themed, and the DatePicker template DOES apply DarkCalendar to the popup
// Calendar (CalendarStyle setter + PART_Calendar) — but DarkCalendar never
// set CalendarItemStyle, so the popup used the WPF DEFAULT CalendarItem
// template. That template hardcodes its day titles to #FF333333 (its
// DayTitleTemplate DataTemplate), its prev/next arrows to #FF333333 Paths,
// and its header + nav buttons wear the default LIGHT Button chrome. On
// the dark CardBrush popup (#232833) that is dark-on-dark: unreadable
// weekday row, invisible arrows, light-grey pills. (The hardcoded colours
// live in the framework template, not in our files — that is why grep for
// 333333 across the repo finds nothing.)
//
// FIX: a full CalendarItem template (DarkCalendarItem, App.xaml) rendering
// every part with theme-aware brushes — day titles MutedBrush, arrows +
// month/year header TextBrush, transparent buttons with HoverBrush hover,
// Nunito throughout, rounded 6 inside the popup's rounded-9 Border —
// wired via DarkCalendar.CalendarItemStyle. Selected day stays AmberBrush
// (the theme accent token — blue #0F6CBD in Dark, amber in Amber /
// LightBlue / Green — the same token every other selected state uses).
//
// HARD CONSTRAINT (his explicit order, SUPERSEDED v0.50 Item 10):
// DOB AUTO-FILL IS REMOVED — the engine never writes the DOB and
// the form never auto-generates one (startup auto-DOB block +
// BulkAdd auto-generate deleted). What REMAINS: RandomDob18Plus()
// (MainWindow.xaml.cs:3050) + the explicit dice buttons
// (CrDobRegenBtn / BulkDobRegenBtn / DashCrDobRegenBtn_Click) —
// the user asks for a random DOB by clicking. Popup UI styling
// ONLY (this test's calendar pins above).
const fs = require('fs');
const path = require('path');

const root = path.join(__dirname, '..');
const appXaml = process.argv[2] || path.join(root, 'src/OutlookAccountManager/App.xaml');
const mainXaml = process.argv[3] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml');
const mainCs = process.argv[4] || path.join(root, 'src/OutlookAccountManager/MainWindow.xaml.cs');
const versionFile = process.argv[5] || path.join(root, 'VERSION');
const appVersionCs = process.argv[6] || path.join(root, 'src/OutlookAccountManager/AppVersion.cs');
const app = fs.readFileSync(appXaml, 'utf8');
const mw = fs.readFileSync(mainXaml, 'utf8');
const cs = fs.readFileSync(mainCs, 'utf8');
const ver = fs.readFileSync(versionFile, 'utf8').trim();
const av = fs.readFileSync(appVersionCs, 'utf8');

let failures = 0;
function check(name, ok, why) {
  if (ok) { console.log(`PASS ${name} — ${why}`); }
  else { failures++; console.log(`FAIL ${name} — ${why}`); }
}
function styleBlock(text, key) {
  const m = text.match(new RegExp(`<Style x:Key="${key}"[\\s\\S]*?</Style>`));
  return m ? m[0] : '';
}

// --- The three DatePickers share the implicit DatePicker style. ---
for (const name of ['DashCrDob', 'CrDob', 'BulkDob']) {
  const tag = mw.match(new RegExp(`<DatePicker x:Name="${name}"[^>]*/?>`));
  check(`${name} DatePicker exists`, !!tag, tag ? 'found' : 'MISSING from MainWindow.xaml');
  if (tag) {
    check(`${name} keeps SelectedDateFormat="Long" + Language="en-GB" (v0.29 item 5)`,
      tag[0].includes('SelectedDateFormat="Long"') && tag[0].includes('Language="en-GB"'),
      'the DOB control contract is unchanged');
    check(`${name} does NOT override CalendarStyle (shares the implicit DatePicker style)`,
      !tag[0].includes('CalendarStyle'), 'one popup style for all three pickers');
  }
}

// --- DarkCalendar wires the item template. ---
const cal = styleBlock(app, 'DarkCalendar');
check('DarkCalendar style exists', cal !== '', 'the popup Calendar style');
check('DarkCalendar sets CalendarItemStyle to DarkCalendarItem',
  cal.includes('CalendarItemStyle" Value="{StaticResource DarkCalendarItem}"'),
  'without this the popup falls back to the WPF default CalendarItem template (the bug)');
check('DarkCalendar still sets CalendarDayButtonStyle + CalendarButtonStyle',
  cal.includes('CalendarDayButtonStyle" Value="{StaticResource DarkDayButton}"')
    && cal.includes('CalendarButtonStyle" Value="{StaticResource DarkCalButton}"'),
  'day + month/year buttons stay themed (unchanged)');
check('DarkCalendar background/foreground stay theme-aware (CardBrush/TextBrush)',
  cal.includes('Background" Value="{DynamicResource CardBrush}"')
    && cal.includes('Foreground" Value="{DynamicResource TextBrush}"'),
  'popup card reads in both themes');

// --- DarkCalendarItem: the full template. ---
const item = styleBlock(app, 'DarkCalendarItem');
check('DarkCalendarItem style exists (TargetType CalendarItem)',
  item !== '' && item.includes('TargetType="CalendarItem"'),
  item === '' ? 'MISSING from App.xaml' : 'found');
if (item !== '') {
  // Required named parts of the WPF CalendarItem contract.
  for (const part of ['PART_HeaderButton', 'PART_PreviousButton', 'PART_NextButton', 'PART_MonthView']) {
    check(`DarkCalendarItem template has ${part}`,
      item.includes(`x:Name="${part}"`),
      part === 'PART_MonthView' ? 'the Grid the code-behind fills with day titles + day buttons' : 'required CalendarItem part');
  }
  const monthView = item.slice(item.indexOf('x:Name="PART_MonthView"'));
  check('PART_MonthView is a 7-column Grid (one column per weekday)',
    (monthView.match(/<ColumnDefinition Width="\*"\/>/g) || []).length === 7,
    '7 weekday columns');
  check('PART_MonthView has 7 rows (weekday titles + 6 weeks)',
    (monthView.match(/<RowDefinition Height="(Auto|\*)"\/>/g) || []).length === 7,
    'row 0 = titles, rows 1-6 = weeks');

  // Day titles: the proven Dark-mode bug — the default template hardcodes
  // #FF333333; ours must be a theme-aware brush.
  const dayTitle = item.match(/DayTitleTemplateResourceKey[\s\S]*?<\/DataTemplate>/);
  check('DayTitleTemplate (CalendarItem.DayTitleTemplateResourceKey) is overridden',
    !!dayTitle, dayTitle ? 'found in the template resources' : 'MISSING — default #FF333333 titles return');
  if (dayTitle) {
    check('day titles use MutedBrush (theme-aware, reads in Dark + Light)',
      dayTitle[0].includes('Foreground="{DynamicResource MutedBrush}"'),
      'MutedBrush: Dark #9AA8C0 on #232833, Light #5B6B84 on white');
    check('day titles use Nunito (AppFontFamily, clean design)',
      dayTitle[0].includes('FontFamily="{DynamicResource AppFontFamily}"'), 'same font as the rest of the app');
  }

  // Nav arrows: the default template hardcodes #FF333333 Path fills.
  const fills = [...item.matchAll(/<Path[^>]*Fill="([^"]+)"[^>]*>/g)].map(m => m[1]);
  check('nav chevron Paths use Fill="{DynamicResource TextBrush}" (theme-aware arrows)',
    fills.length === 2 && fills.every(f => f === '{DynamicResource TextBrush}'),
    `found ${fills.length} Path fill(s): ${fills.join(', ') || 'none'}`);
  check('header button (PART_HeaderButton) foreground is TextBrush',
    /x:Name="PART_HeaderButton"[^>]*Foreground="\{DynamicResource TextBrush\}"/.test(item),
    'month/year title reads in Dark + Light');
  check('header + nav buttons are transparent (no default light Button chrome)',
    (item.match(/Background="Transparent"/g) || []).length >= 3,
    'PART_HeaderButton + both nav buttons transparent; hover is HoverBrush');
  check('nav/header hover uses HoverBrush (theme-aware)',
    item.includes('IsMouseOver" Value="True"><Setter Property="Background" Value="{DynamicResource HoverBrush}"'),
    'no light-grey hover blob in Dark mode');

  // No hardcoded dark colour anywhere in the calendar section
  // (comments stripped — they name the old hardcoded value to explain it).
  const calSection = app.slice(app.indexOf('DatePicker (theme-aware calendar)'), app.indexOf('<Style TargetType="DatePickerTextBox">')).replace(/<!--[\s\S]*?-->/g, '');
  check('no hardcoded dark foreground in the calendar styles (#FF333333 / #2B2118 / #17233B)',
    !/#FF333333|#2B2118|#17233B/.test(calSection),
    'every calendar colour is a theme-aware DynamicResource');
  check('DarkCalendarItem itself uses theme-aware brushes only (CardBrush/TextBrush/BorderBrush)',
    item.includes('Background" Value="{DynamicResource CardBrush}"')
      && item.includes('Foreground" Value="{DynamicResource TextBrush}"')
      && item.includes('BorderBrush" Value="{DynamicResource BorderBrush}"'),
    'root Border follows the theme');
}

// --- The popup Border + DatePicker template are unchanged. ---
const dpStart = app.indexOf('<Style TargetType="DatePicker">');
const dp = dpStart >= 0 ? app.slice(dpStart, app.indexOf('</Style>', dpStart)) : '';
check('DatePicker popup Border stays CardBrush + rounded 9 (clean design)',
  dp.includes('Background="{DynamicResource CardBrush}"') && dp.includes('CornerRadius="9"'),
  'popup card unchanged');
check('DatePicker template still wires PART_Popup + PART_Calendar',
  dp.includes('x:Name="PART_Popup"') && dp.includes('x:Name="PART_Calendar"'),
  'the named parts the control needs to open its calendar');
check('popup Calendar still takes Style="{TemplateBinding CalendarStyle}"',
  dp.includes('Style="{TemplateBinding CalendarStyle}"'),
  'DarkCalendar (now with the item template) reaches the popup');

// --- Selected day: theme accent token, unchanged. ---
const dayBtn = styleBlock(app, 'DarkDayButton');
check('selected day stays AmberBrush bg + white text (theme accent token, NOT literal amber in Dark)',
  dayBtn.includes('IsSelected" Value="True"><Setter Property="Background" Value="{DynamicResource AmberBrush}"/><Setter Property="Foreground" Value="#FFFFFF"'),
  'Dark accent is blue #0F6CBD by design — same token every other selected state uses');
check('today marker stays the AmberBrush border',
  dayBtn.includes('IsToday" Value="True"><Setter Property="BorderBrush" Value="{DynamicResource AmberBrush}"'),
  'unchanged');

// --- v0.50 (Item 10 — MANUAL DOB): the auto-fill is REMOVED.
// The generator stays (explicit dice buttons only); the silent
// auto-assign call sites are GONE. ---
const rand = cs.match(/private static DateTime RandomDob18Plus\(\)[\s\S]*?\n    \}/);
check('RandomDob18Plus() still exists in MainWindow.xaml.cs (generator for the explicit dice buttons)',
  !!rand, rand ? 'found' : 'MISSING — the dice buttons have no generator!');
if (rand) {
  check('RandomDob18Plus() still builds a 22–45 DOB (AddYears(-45) / AddYears(-22))',
    rand[0].includes('AddYears(-45)') && rand[0].includes('AddYears(-22)'),
    'the 18+ rule is intact (year 1981–2004, age 22–45)');
}
for (const picker of ['CrDob', 'BulkDob', 'DashCrDob']) {
  check(`${picker}.SelectedDate auto-assign call site is GONE (v0.50 Item 10 — no silent auto-DOB)`,
    !cs.includes(`if (${picker}.SelectedDate == null) ${picker}.SelectedDate = RandomDob18Plus();`),
    'the form must not auto-generate a DOB the user then overrides');
  check(`${picker} dice button still offers a random DOB on click`,
    cs.includes(`${picker}RegenBtn_Click`),
    'explicit regeneration must survive the auto-fill removal');
}
check('no SelectedDate assignment was added/changed in App.xaml (styling only)',
  !/SelectedDate\s*=/.test(app.replace(/<!--[\s\S]*?-->/g, '')), 'App.xaml carries styles, never logic');

// --- Version. ---
check('VERSION is 0.51', ver === '0.51', `got ${ver}`);
check('AppVersion Display is v0.51', av.includes('Display = "v0.51"'), 'Display must equal v<version> (v0.45 lesson)');

console.log(failures === 0 ? 'ALL PASS' : `${failures} FAILURES`);
process.exit(failures === 0 ? 0 : 1);
