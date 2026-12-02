# Ready-pill location audit (v0.15 Task 9 — FINAL location).
# The "Ready" pill lived in the sidebar (above the branding box) and was
# told to move TWICE to the wrong place first ("every page", then
# "the Settings top bar") before Shoaib corrected it to the main window's
# TOP HEADER bar, beside the Settings and About buttons. This script pins
# that FINAL location so it cannot drift again.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Exactly ONE element named StatusPill exists in MainWindow.xaml.
#  2. It sits in the top header bar: inside the Grid.Column="1" StackPanel
#     of the header Grid (Grid.Row="0", HeaderGradient), BEFORE the
#     Settings button, in the SAME StackPanel as the Settings + About
#     buttons (GhostHeaderButton) — NOT in Settings, NOT on any page.
#  3. It is NOT in the sidebar: no StatusPill between the NavDashboard
#     button and the sidebar branding box (VersionText).
#  4. It keeps the live update path: MainWindow.xaml.cs still sets
#     StatusPill.Text from Pill_Ready / Pill_Paused, and both keys exist
#     in ALL FOUR Strings dictionaries (the pill text is code-driven,
#     so the keys must exist in every language).
#  5. Header buttons still work: HeaderSettingsBtn_Click and
#     HeaderAboutBtn_Click exist in the .cs (no dead buttons).
#  6. The pill is readable on the blue header: its TextBlock Foreground
#     is white (#FFFFFF) and its Border carries a translucent-white
#     background — never the old dark-sidebar green-on-navy styling.
# Negative test: run with -Negative to verify the script FAILS on the old
# pattern (pill back in the sidebar, header copy removed).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.15 pattern: pill back in the sidebar (after the
  # last nav button), header copy removed.
  # v0.43: the header pill is now Text="Ready" FontSize="12"
  # FontWeight="Bold" (was "● Ready" 12.5 SemiBold), and the nav
  # StackPanel closes with 10 spaces (was 12) — patterns updated.
  $xaml = $xaml.Replace('<TextBlock x:Name="StatusPill" Text="Ready" FontSize="12" FontWeight="Bold" Foreground="#FFFFFF" VerticalAlignment="Center"/>', '<TextBlock Text="Ready" FontSize="12" FontWeight="Bold" Foreground="#FFFFFF" VerticalAlignment="Center"/>')
  $xaml = $xaml.Replace('</Button>
          </StackPanel>', '</Button>
          <Border Margin="0,14,0,0" Padding="10,8" CornerRadius="8" Background="#14386B" BorderBrush="#1E4A7A" BorderThickness="1"><StackPanel><TextBlock x:Name="StatusPill" Text="● Ready" FontSize="12.5" FontWeight="SemiBold" Foreground="#4ADE80"/></StackPanel></Border>
          </StackPanel>')
}

# 1. Exactly one StatusPill.
$pillCount = ([regex]::Matches($xaml, 'x:Name="StatusPill"')).Count
if ($pillCount -ne 1) { $errors += "MainWindow.xaml : expected exactly 1 x:Name=`"StatusPill`", found $pillCount" }

$pillAt = $xaml.IndexOf('x:Name="StatusPill"')
if ($pillAt -ge 0) {
  # 2. In the header, same StackPanel as Settings/About, before Settings.
  # (Slice on the header's right StackPanel itself — the first </Border>
  # after the header is the inner logo Border, not the header's end.
  # The slice end is found by DEPTH COUNTING, not the first
  # </StackPanel>: since v0.16 Task 1 the header pill itself contains
  # a nested StackPanel (GeoDot + TextBlock), and the naive first-close
  # truncated the slice before the Settings/About buttons.)
  $hdrStackStart = $xaml.IndexOf('<StackPanel Grid.Column="1" Orientation="Horizontal"')
  $hdrStackEnd = -1
  if ($hdrStackStart -ge 0) {
    $depth = 0
    foreach ($m in [regex]::Matches($xaml.Substring($hdrStackStart), '<StackPanel[\s>]|</StackPanel>')) {
      if ($m.Value -eq '</StackPanel>') { $depth-- } else { $depth++ }
      if ($depth -eq 0) { $hdrStackEnd = $hdrStackStart + $m.Index + $m.Length; break }
    }
  }
  if ($hdrStackStart -lt 0 -or $pillAt -lt $hdrStackStart -or $pillAt -gt $hdrStackEnd) {
    $errors += "MainWindow.xaml : StatusPill is not inside the top header bar (HeaderGradient Border) — the FINAL location is the main window top header, beside Settings/About; NOT the sidebar, NOT Settings, NOT any page header"
  }
  $setAt = $xaml.IndexOf('Click="HeaderSettingsBtn_Click"')
  $aboutAt = $xaml.IndexOf('Click="HeaderAboutBtn_Click"')
  if ($pillAt -gt $setAt -or $pillAt -gt $aboutAt) {
    $errors += "MainWindow.xaml : StatusPill must sit in the header StackPanel BEFORE the Settings/About buttons (same StackPanel, Grid.Column=1)"
  }
  if ($xaml.Substring($hdrStackStart, $hdrStackEnd - $hdrStackStart) -notmatch 'GhostHeaderButton') {
    $errors += "MainWindow.xaml : header StackPanel lost its GhostHeaderButton Settings/About buttons"
  }
  # 3. Not in the sidebar.
  $navStart = $xaml.IndexOf('x:Name="NavDashboard"')
  $brandAt = $xaml.IndexOf('x:Name="VersionText"')
  if ($pillAt -gt $navStart -and $pillAt -lt $brandAt) {
    $errors += "MainWindow.xaml : StatusPill is still in the sidebar (between nav and branding box) — it was moved to the top header bar in v0.15 Task 9"
  }
  # 6. Readable on the blue header: white text, translucent-white pill.
  $pillSegStart = $xaml.LastIndexOf('<Border', $pillAt)
  $pillSeg = $xaml.Substring($pillSegStart, $pillAt - $pillSegStart + 200)
  if ($pillSeg -notmatch 'Foreground="#FFFFFF"') {
    $errors += "MainWindow.xaml : header StatusPill text must be white (#FFFFFF) to read on the blue header"
  }
  if ($pillSeg -notmatch 'Background="#29FFFFFF"') {
    $errors += "MainWindow.xaml : header StatusPill Border must carry the translucent-white pill background (#29FFFFFF — HTML .ready-pill rgba(255,255,255,.16), v0.43)"
  }
  if ($pillSeg -notmatch 'BorderBrush="#4DFFFFFF"') {
    $errors += "MainWindow.xaml : header StatusPill Border must carry the translucent-white pill border (#4DFFFFFF — HTML .ready-pill rgba(255,255,255,.30), v0.43)"
  }
}

# 4. Live update path intact (code-behind + i18n keys in all 4 languages).
if ($cs -notmatch 'StatusPill\.Text = _verification\.IsPaused \? L\.T\("Pill_Paused"\) : L\.T\("Pill_Ready"\)') {
  $errors += "MainWindow.xaml.cs : UpdateVerificationUi() must still set StatusPill.Text from Pill_Paused / Pill_Ready — the live binding is the point of the pill"
}
foreach ($lang in 'en','ur','bn','es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Pill_Ready','Pill_Paused') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing — the header pill text is code-driven from it" }
  }
}

# 5. Header buttons still wired.
foreach ($h in 'HeaderSettingsBtn_Click','HeaderAboutBtn_Click') {
  if ($xaml -notmatch [regex]::Escape("Click=`"$h`"")) { $errors += "MainWindow.xaml : header button handler '$h' missing from XAML" }
  if ($cs -notmatch [regex]::Escape($h)) { $errors += "MainWindow.xaml.cs : header button handler '$h' has no method (dead button)" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-ready-pill-header NEGATIVE TEST FAILED: script passed on the old (sidebar) pattern'; exit 1 }
  Write-Host "check-ready-pill-header negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-ready-pill-header FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-ready-pill-header OK (StatusPill exactly once, in the top header bar before Settings/About, not in the sidebar, live Pill_Ready/Pill_Paused binding intact in all 4 languages, header buttons wired, white-on-blue readable)."
