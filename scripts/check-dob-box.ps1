# Date of birth box audit (v0.29, Item 5 — Shoaib 2026-11-30
# 03:33 EST, screenshot image-adc164d0.png: "date of birth wala
# box ajeeb lag raha hai — jahan-jahan par bhi hai, ye box inko
# sahi karo").
#
# The causes, verified in MainWindow.xaml + App.xaml: all three
# DOB pickers (DashCrDob, CrDob, BulkDob) were bare <DatePicker/>
# on the WPF DEFAULT template — the global style gave them height
# 40 + fonts + border colour, but the template still drew SQUARE
# corners, the date in the ragged US format ("5/29/1984", no
# leading zeros) and a cramped mini-square calendar button. The
# regen button next to the Dashboard picker was half-cut at the
# card's right edge.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Shared template: the App.xaml DatePicker style carries a
#     ControlTemplate — rounded 9px border (HTML input radius 9, v0.43 — was 8),
#     PART_TextBox + PART_Button + PART_Popup + PART_Calendar
#     (the named parts the control needs to open its calendar).
#  2. Calendar button: PART_Button is 32px wide with the 16px
#     GeoCalendar glyph — never the cramped mini square.
#  3. Format: all three pickers are SelectedDateFormat="Long"
#     Language="en-GB" — "29 May 1984", never ragged "5/29/1984".
#  4. No clip: all three pickers have MinWidth="0" so the row
#     Grid (* + Auto) can shrink; the regen buttons keep their 8px
#     gap. v0.42: the three icon-only 40px regen buttons became
#     text MiniButtons ("Regenerate", HTML .mini-btn, Height 36) —
#     the Width-40 pin is gone with them; the Margin 8 + tooltip +
#     handler pin stays.
#  5. Read path untouched: the DOB is still read via SelectedDate
#     only — no .Text read on any picker (the format change must
#     not break the fill path).
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - template removed, Long format removed from one
# picker, MinWidth removed.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.29 pickers: drop the whole template (the
  # style goes back to bare setters), strip the Long format from
  # CrDob and the MinWidth from BulkDob.
  $app = $app -replace '(?s)<Setter Property="Template">\s*<Setter\.Value>\s*<ControlTemplate TargetType="DatePicker">.*?</ControlTemplate>\s*</Setter\.Value>\s*</Setter>', ''
  $mw = $mw -replace 'x:Name="CrDob" SelectedDateFormat="Long" Language="en-GB" MinWidth="0"', 'x:Name="CrDob"'
  $mw = $mw -replace 'x:Name="BulkDob" SelectedDateFormat="Long" Language="en-GB" MinWidth="0"', 'x:Name="BulkDob" SelectedDateFormat="Long" Language="en-GB"'
}

# 1. Shared template with the rounded border + all named parts.
if ($app -notmatch '(?s)<Style TargetType="DatePicker">.*?<ControlTemplate TargetType="DatePicker">') { $errors += 'App.xaml : the DatePicker style must carry a ControlTemplate (the WPF default template is square + cramped)' }
if ($app -notmatch '(?s)<ControlTemplate TargetType="DatePicker">.*?<Border x:Name="Bd"[^>]*CornerRadius="9"') { $errors += 'App.xaml : DatePicker template border must be CornerRadius 9 (HTML input radius, v0.43)' }
foreach ($part in 'PART_TextBox', 'PART_Button', 'PART_Popup', 'PART_Calendar') {
  if ($app -notmatch [regex]::Escape($part)) { $errors += "App.xaml : DatePicker template is missing the named part $part (the calendar will not open without it)" }
}

# 2. Calendar button: proper 36px button + GeoCalendar glyph.
if ($app -notmatch 'x:Name="PART_Button"[^>]*Width="32" Height="32"') { $errors += 'App.xaml : DatePicker calendar button (PART_Button) must be 32px (HTML input height 36 — button fits inside, v0.43)' }
if ($app -notmatch 'Data="\{StaticResource GeoCalendar\}" Fill="\{DynamicResource MutedBrush\}" Width="16" Height="16"') { $errors += 'App.xaml : DatePicker calendar button must show the 16px GeoCalendar glyph' }
if ($app -notmatch 'x:Key="GeoCalendar"') { $errors += 'App.xaml : GeoCalendar geometry missing' }

# 3. Format: all three pickers Long + en-GB ("29 May 1984").
foreach ($picker in 'DashCrDob', 'CrDob', 'BulkDob') {
  if ($mw -notmatch "x:Name=`"$picker`" SelectedDateFormat=`"Long`" Language=`"en-GB`"") {
    $errors += "MainWindow.xaml : $picker must be SelectedDateFormat=""Long"" Language=""en-GB"" (""29 May 1984"", never ragged ""5/29/1984"")"
  }
  # 4. No clip: MinWidth 0 so the * column can shrink.
  if ($mw -notmatch "x:Name=`"$picker`"[^>]*MinWidth=`"0`"") {
    $errors += "MainWindow.xaml : $picker must have MinWidth=""0"" (the row Grid * + Auto must be able to shrink, or the regen button clips)"
  }
}
# Regen buttons: v0.42 text MiniButtons ("Regenerate") + 8px gap, all three.
$regen = ([regex]::Matches($mw, 'Style="\{StaticResource MiniButton\}" Margin="8,0,0,0" ToolTip="\{DynamicResource Cr_DobRegenTip\}" Click="[A-Za-z]+DobRegenBtn_Click"><TextBlock Text="\{DynamicResource Cr_DobRegen\}"')).Count
if ($regen -ne 3) { $errors += "MainWindow.xaml : all three DOB regen buttons must be MiniButtons 'Regenerate' + Margin 8 (found $regen)" }

# 5. Read path untouched: SelectedDate only, never .Text.
foreach ($picker in 'DashCrDob', 'CrDob', 'BulkDob') {
  if ($mwcs -match "$picker\.Text") { $errors += "MainWindow.xaml.cs : $picker must be read via SelectedDate, never .Text (the Long format is display-only)" }
}
if ($mwcs -notmatch 'Dob = CrDob\.SelectedDate' -or $mwcs -notmatch 'Dob = BulkDob\.SelectedDate' -or $mwcs -notmatch 'Dob = DashCrDob\.SelectedDate') {
  $errors += 'MainWindow.xaml.cs : DOB creation paths must still read the pickers via SelectedDate'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-dob-box NEGATIVE TEST FAILED: script passed on the old (bare-DatePicker) pattern'; exit 1 }
  Write-Host "check-dob-box negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-dob-box FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-dob-box OK (shared rounded DatePicker template + 32px calendar button + "29 May 1984" on all three pickers + MinWidth 0, v0.42 regen MiniButtons intact, SelectedDate read path untouched).'
