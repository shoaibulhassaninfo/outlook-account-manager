# Sidebar bottom card alignment audit (v0.29, Item 4 — Shoaib
# 2026-11-30 03:31 EST, screenshot image-caf71869.png: "iska bhi
# kuch karo — sahi se align karo, box ajeeb lag raha hai, upar tab
# mein mix ho raha hai, isko space do").
#
# The causes, verified in MainWindow.xaml: the sidebar Grid has
# RowDefinitions * / Auto with NO gap between the nav list (Row 0)
# and the bottom card (Row 1); the last nav button NavSettings had
# NO Margin while every other nav button has Margin="0,0,0,4", so
# the card looked glued to the Settings tab; the card Padding was
# 10,8 (tight inside); and its dark SidebarPanelBrush tint still
# read as a second sidebar.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Gap above the card: the card (Grid.Row="1") has
#     Margin="0,14,0,0" (12-16px per the order).
#  2. Last nav button: NavSettings has Margin="0,0,0,4" like the
#     other ten nav buttons (all eleven pinned).
#  3. Breathing room inside: card Padding="14,16"; logo bottom
#     margin 8, subtitle top margin 8, version pill top margin 10.
#  4. Subtle footer, not a second panel: card Background
#     #14FFFFFF (translucent white over the navy sidebar), border
#     #24FFFFFF, version pill #1AFFFFFF — NOT SidebarPanelBrush
#     and NOT the old #38000000 pill.
#  5. Content unchanged: logo "O", "Outlook" / "Automation",
#     Side_Sub, version pill with VersionText.
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - NavSettings margin removed, card margin 0,
# padding 10,8, dark SidebarPanelBrush background.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
  # Simulate the pre-0.29 card: NavSettings loses its margin, the
  # card loses its top gap and inner padding, dark tint returns.
  $xaml = $xaml -replace 'x:Name="NavSettings" Tag="Settings" Height="36" Margin="0,0,0,4"', 'x:Name="NavSettings" Tag="Settings" Height="36"'
  $xaml = $xaml -replace 'Margin="0,14,0,0" Padding="14,16"', 'Padding="10,8"'
  $xaml = $xaml -replace 'Background="#14FFFFFF" BorderBrush="#24FFFFFF"', 'Background="{DynamicResource SidebarPanelBrush}" BorderBrush="#24FFFFFF"'
  $xaml = $xaml -replace 'Background="#1AFFFFFF"', 'Background="#38000000"'
}

# 1. Gap above the card.
if ($xaml -notmatch '<Border Grid.Row="1" CornerRadius="10" Background="#14FFFFFF" BorderBrush="#24FFFFFF" BorderThickness="1" Margin="0,14,0,0" Padding="14,16">') {
  $errors += 'MainWindow.xaml : sidebar bottom card must have Margin="0,14,0,0" + Padding="14,16" (gap above + room inside)'
}

# 2. Every nav button carries the 4px bottom margin, NavSettings included.
$navButtons = ([regex]::Matches($xaml, 'x:Name="Nav\w+"[^>]*Margin="0,0,0,4"')).Count
if ($navButtons -lt 11) { $errors += "MainWindow.xaml : all 11 nav buttons must have Margin=""0,0,0,4"" — found $navButtons (NavSettings was the missing one)" }
if ($xaml -notmatch 'x:Name="NavSettings"[^>]*Margin="0,0,0,4"') { $errors += 'MainWindow.xaml : NavSettings must have Margin="0,0,0,4" like the other nav buttons' }

# 3. Breathing room inside the card.
if ($xaml -notmatch 'Background="\{DynamicResource AmberBrush\}" HorizontalAlignment="Center" Margin="0,0,0,8"') { $errors += 'MainWindow.xaml : card logo must have bottom margin 8' }
if ($xaml -notmatch 'Text="\{DynamicResource Side_Sub\}"[^>]*Margin="0,8,0,0"') { $errors += 'MainWindow.xaml : card subtitle must have top margin 8' }
if ($xaml -notmatch 'Margin="0,10,0,0" Padding="4" CornerRadius="6" Background="#1AFFFFFF"') { $errors += 'MainWindow.xaml : version pill must have top margin 10' }

# 4. Subtle footer, not a second panel.
if ($xaml -match '<Border Grid.Row="1"[^>]*Background="\{DynamicResource SidebarPanelBrush\}"') { $errors += 'MainWindow.xaml : card must NOT use the dark SidebarPanelBrush (it read as a second sidebar)' }
if ($xaml -match 'Margin="0,10,0,0" Padding="4" CornerRadius="6" Background="#38000000"') { $errors += 'MainWindow.xaml : version pill must NOT use the old #38000000 (too heavy)' }

# 5. Content unchanged.
foreach ($piece in '<TextBlock Text="O"', '<Run Text="Outlook"', '<Run Text="Automation"', 'Text="{DynamicResource Side_Sub}"', 'x:Name="VersionText"') {
  if ($xaml -notmatch [regex]::Escape($piece)) { $errors += "MainWindow.xaml : sidebar card content lost ($piece) — content stays, only spacing/tint change" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-sidebar-card NEGATIVE TEST FAILED: script passed on the old (glued-card) pattern'; exit 1 }
  Write-Host "check-sidebar-card negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-sidebar-card FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-sidebar-card OK (14px gap above the card + NavSettings margin 4 + Padding 14,16 + subtle #14FFFFFF tint + content unchanged).'
