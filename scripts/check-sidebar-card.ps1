# Sidebar license card audit (v0.32 — Shoaib 2026-11-30 07:02 EST,
# screenshot: "sidebar bottom wala branding box hatao, HTML jaisa rakho").
#
# The v0.29 bottom card (36x36 amber "O" box + "Outlook / Automation"
# + "Developed for Your Productivity" + version pill) is GONE. The HTML
# mockup shows a small license card in its place:
#   Row 1: "License:" + "Active" (green #4ADE80, ExtraBold 800 —
#     v0.33: Bold/700 was one step too heavy vs the HTML .ok)
#   Row 2: "Device:" + machine name (bold #F3E7D3)
#   Row 3 (dim #A68F73, 11.5px): "1 of 2 devices"
#   Row 4 (v0.36; v0.55 renamed): "Developed by Meta Box
#     Elevate" — only the NAME is a link (amber #F5A623) to
#     https://share.google/W6NwtHOGuRd02Ed1H; prefix i18n.
# Style: margin-top auto (8px gap above, v0.36 — was 14), translucent-white tint +
# faint border, radius 10, padding 11x12, 12px, text #CBB99F.
# Wiring is LIVE from LicenseService — never hardcoded: status from
# the stored activation, device = machine name, count = activated
# devices vs key limit; no key -> the count row collapses (never "—").
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Gap above the card: the card (Grid.Row="1") has
#     Margin="0,8,0,0" (v0.36 — was 14; the card moved slightly UP
#     to make room for the credit line inside it).
#  2. Every nav button carries the 4px bottom margin, NavSettings
#     included (all eleven pinned).
#  3. NO branding box: no VersionText, no Side_Sub, no
#     "Outlook"/"Automation" runs anywhere in the XAML.
#  4. License card structure: three named TextBlocks
#     (SideLicenseStatus / SideDeviceName / SideLicenseCount),
#     labels Lic_StatusLabel + Mob_Device, colours #CBB99F / #4ADE80 /
#     #F3E7D3 / #A68F73, Padding="11,12", translucent #14FFFFFF bg +
#     #24FFFFFF border, CornerRadius 10.
#  5. Wiring in the code-behind: RefreshSidebarLicense exists, sets
#     all three sidebar texts from LicenseService (DeviceName() +
#     stored activation), the count row collapses when stored == null,
#     and no VersionText.Text assignment survives in the .cs.
#  6. No NavScrollViewer anywhere in the sidebar XAML (v0.32).
#  7. Its wheel handler is gone from the code-behind too (v0.32).
#  8. Nav is a fixed StackPanel in Grid.Row="0" (v0.32 — tabs stick).
#  9. Window tall enough that the fixed sidebar never clips:
#     MinHeight >= 740 (28 margin + 440 nav + 8 gap + ~108 card = ~584,
#     + 56 header = ~640 needed; 740 leaves 100px slack).
# 10. Content scroll stays — only the SIDEBAR scroll was removed.
# 11. "Active" is LIGHT green like the HTML mockup (v0.33 —
#     Shoaib's order): SideLicenseStatus FontWeight ExtraBold (800,
#     HTML .license-card .ok) + Foreground #4ADE80, and the activated
#     branch in RefreshSidebarLicense sets that green EXPLICITLY —
#     no ClearValue back to a theme brush (a theme brush or
#     ClearValue chain must never dull it). Unkeyed amber branch
#     unchanged.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern — branding box back in, license wiring removed,
# NavScrollViewer back, MinHeight 620, wheel handler back.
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
  # Simulate the pre-0.32 sidebar: branding box returns (kills the
  # license card's named texts + padding pin), the sidebar wiring
  # goes away, and the scroll box + short window return.
  $xaml = $xaml -replace 'x:Name="SideLicenseStatus"', 'x:Name="VersionText"'
  $xaml = $xaml -replace 'Padding="11,12"', 'Padding="14,16"'
  $cs = $cs -replace 'private void RefreshSidebarLicense\(LicenseService\.StoredActivation\? stored\)', 'private void RefreshSidebarLicenseOld()'
  $xaml = $xaml -replace '<StackPanel Grid.Row="0" VerticalAlignment="Top">', '<ScrollViewer x:Name="NavScrollViewer" Grid.Row="0" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" PreviewMouseWheel="NavScrollViewer_PreviewMouseWheel"><StackPanel>'
  $xaml = $xaml -replace 'MinHeight="740"', 'MinHeight="620"'
  $cs = $cs + "`n    private void NavScrollViewer_PreviewMouseWheel(object s, System.Windows.Input.MouseWheelEventArgs e) { }`n"
  # Old pattern (v0.33 rule 11): "Active" back to Bold + ClearValue.
  $xaml = $xaml -replace 'x:Name="SideLicenseStatus" Grid.Column="1" FontSize="12" FontWeight="ExtraBold"', 'x:Name="SideLicenseStatus" Grid.Column="1" FontSize="12" FontWeight="Bold"'
  $cs = $cs -replace 'SideLicenseStatus\.Foreground = new System\.Windows\.Media\.SolidColorBrush\(System\.Windows\.Media\.Color\.FromRgb\(0x4A, 0xDE, 0x80\)\);', 'SideLicenseStatus.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);'
}

# 1. Gap above the card.
if ($xaml -notmatch '<Border Grid.Row="1" CornerRadius="10" Background="#14FFFFFF" BorderBrush="#24FFFFFF" BorderThickness="1" Margin="0,8,0,0" Padding="11,12">') {
  $errors += 'MainWindow.xaml : sidebar license card must have Margin="0,8,0,0" + Padding="11,12" (gap above + mockup padding)'
}

# 2. Every nav button carries the 2px bottom margin, NavSettings included (v0.43 — HTML .nav-item gap, was 4px).
$navButtons = ([regex]::Matches($xaml, 'x:Name="Nav\w+"[^>]*Margin="0,0,0,2"')).Count
if ($navButtons -lt 11) { $errors += "MainWindow.xaml : all 11 nav buttons must have Margin=""0,0,0,2"" — found $navButtons (NavSettings was the missing one)" }
if ($xaml -notmatch 'x:Name="NavSettings"[^>]*Margin="0,0,0,2"') { $errors += 'MainWindow.xaml : NavSettings must have Margin="0,0,0,2" like the other nav buttons' }

# 3. NO branding box (v0.32 — Shoaib's order).
if ($xaml -match 'x:Name="VersionText"') { $errors += 'MainWindow.xaml : VersionText must be GONE — the sidebar branding box (with its version pill) was removed in v0.32' }
if ($xaml -match 'Side_Sub') { $errors += 'MainWindow.xaml : Side_Sub must be GONE — the sidebar branding box was removed in v0.32' }
if ($xaml -match '<Run Text="Outlook"') { $errors += 'MainWindow.xaml : the "Outlook" branding run must be GONE — the sidebar branding box was removed in v0.32' }
if ($xaml -match '<Run Text="Automation"') { $errors += 'MainWindow.xaml : the "Automation" branding run must be GONE — the sidebar branding box was removed in v0.32' }

# 4. License card structure (HTML mockup, live values).
foreach ($n in 'SideLicenseStatus', 'SideDeviceName', 'SideLicenseCount') {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$n`"")) { $errors += "MainWindow.xaml : sidebar license card is missing x:Name=""$n"" (v0.32 fix)" }
}
if ($xaml -notmatch 'Text="\{DynamicResource Lic_StatusLabel\}"') { $errors += 'MainWindow.xaml : license card must label the status with Lic_StatusLabel (v0.32 fix)' }
if ($xaml -notmatch 'Text="\{DynamicResource Mob_Device\}"') { $errors += 'MainWindow.xaml : license card must label the device with Mob_Device (v0.32 fix)' }
foreach ($c in '#CBB99F', '#4ADE80', '#F3E7D3', '#A68F73') {
  if ($xaml -notmatch [regex]::Escape($c)) { $errors += "MainWindow.xaml : license card colour $c missing (HTML mockup palette, v0.32 fix)" }
}
# v0.36 (his order 11:52 EST): the credit line lives INSIDE the card —
# "Developed by" (i18n Set_AboutDevelopedBy) + the NAME as an amber
# link to his website. Only the name is clickable.
if ($xaml -notmatch 'NavigateUri="https://share.google/W6NwtHOGuRd02Ed1H" RequestNavigate="DeveloperLink_RequestNavigate" Foreground="#F5A623"><Run Text="Meta Box Elevate"/>') { $errors += 'MainWindow.xaml : sidebar license card must carry the "Developed by Meta Box Elevate" credit — name linked amber (#F5A623) to https://share.google/W6NwtHOGuRd02Ed1H (v0.36 credit, v0.55 renamed)' }
if ($xaml -match 'shoaibazeez\.com') { $errors += 'MainWindow.xaml : old credit URL shoaibazeez.com still present (v0.55 credit change)' }
if ($xaml -notmatch 'Text="\{DynamicResource Set_AboutDevelopedBy\}"') { $errors += 'MainWindow.xaml : credit line must use the i18n prefix Set_AboutDevelopedBy (v0.36)' }
if ($cs -notmatch 'private void DeveloperLink_RequestNavigate\(object sender, (System\.Windows\.Navigation\.)?RequestNavigateEventArgs e\)') { $errors += 'MainWindow.xaml.cs : DeveloperLink_RequestNavigate handler missing — the credit link would do nothing (v0.36)' }

# 5. Wiring in the code-behind (live LicenseService values, never hardcoded).
if ($cs -notmatch 'private void RefreshSidebarLicense\(LicenseService\.StoredActivation\? stored\)') { $errors += 'MainWindow.xaml.cs : RefreshSidebarLicense(StoredActivation?) missing — the sidebar license card is not wired to LicenseService (v0.32 fix)' }
if ($cs -notmatch 'SideLicenseStatus\.Text') { $errors += 'MainWindow.xaml.cs : RefreshSidebarLicense never sets SideLicenseStatus.Text (v0.32 fix)' }
if ($cs -notmatch 'SideDeviceName\.Text = LicenseService\.DeviceName\(\)') { $errors += 'MainWindow.xaml.cs : sidebar device name must come from LicenseService.DeviceName() — never hardcoded (v0.32 fix)' }
if ($cs -notmatch 'SideLicenseCount\.Text = L\.T\("Side_LicenseCountFmt"') { $errors += 'MainWindow.xaml.cs : sidebar count must use Side_LicenseCountFmt (v0.32 fix)' }
if ($cs -notmatch 'SideLicenseCount\.Visibility = Visibility\.Collapsed') { $errors += 'MainWindow.xaml.cs : sidebar count row must collapse when no key is stored (v0.32 fix)' }
if ($cs -match '(?m)^\s*VersionText\.Text =') { $errors += 'MainWindow.xaml.cs : VersionText.Text assignment must be GONE — the branding box was removed in v0.32' }

# 6. No NavScrollViewer anywhere in the sidebar XAML (v0.32).
if ($xaml -match 'NavScrollViewer') { $errors += 'MainWindow.xaml : NavScrollViewer must be GONE (v0.32 — sidebar nav is fixed, no ScrollViewer, no scroll bar, no wheel scroll)' }

# 7. Its wheel handler is gone from the code-behind too (v0.32, no dead code).
if ($cs -match 'NavScrollViewer_PreviewMouseWheel') { $errors += 'MainWindow.xaml.cs : NavScrollViewer_PreviewMouseWheel handler must be GONE (v0.32 — dead handler left behind)' }

# 8. Nav is a fixed StackPanel in Grid.Row="0" (v0.32 — tabs stick).
if ($xaml -notmatch '<StackPanel Grid.Row="0" VerticalAlignment="Top">') { $errors += 'MainWindow.xaml : sidebar nav must be a fixed <StackPanel Grid.Row="0" VerticalAlignment="Top"> (v0.32 — tabs stick, no scroll box)' }

# 9. Window tall enough that the fixed sidebar never clips (needs ~640).
if ($xaml -match 'MinHeight="(\d+)"') {
  if ([int]$Matches[1] -lt 740) { $errors += "MainWindow.xaml : MinHeight must be >= 740 (fixed sidebar needs ~640) — found $($Matches[1])" }
} else { $errors += 'MainWindow.xaml : MinHeight not found on the Window' }

# 10. Content scroll stays — only the SIDEBAR scroll was removed (v0.32).
if ($xaml -notmatch '<ScrollViewer x:Name="MainScrollViewer" Grid.Column="1" VerticalScrollBarVisibility="Auto"') { $errors += 'MainWindow.xaml : MainScrollViewer (content area) must stay — only the sidebar scroll goes (v0.32)' }

# 11. "Active" is LIGHT green like the HTML mockup (v0.33 — Shoaib's order).
if ($xaml -notmatch 'x:Name="SideLicenseStatus"[^>]*FontWeight="ExtraBold"') { $errors += 'MainWindow.xaml : SideLicenseStatus must be FontWeight="ExtraBold" (800, HTML .license-card .ok — Bold/700 is one step too heavy, v0.33 rule 11)' }
if ($xaml -notmatch 'x:Name="SideLicenseStatus"[^>]*Foreground="#4ADE80"') { $errors += 'MainWindow.xaml : SideLicenseStatus must keep Foreground="#4ADE80" (HTML .ok, v0.33 rule 11)' }
$rsStart = $cs.IndexOf('private void RefreshSidebarLicense(')
$rsEnd = if ($rsStart -lt 0) { -1 } else { $cs.IndexOf('private void LicenseChangeKeyBtn_Click', $rsStart) }
if ($rsStart -lt 0 -or $rsEnd -le $rsStart) { $errors += 'MainWindow.xaml.cs : RefreshSidebarLicense body not found for the Active-green check (v0.33 rule 11)' }
else {
  $rsBody = $cs.Substring($rsStart, $rsEnd - $rsStart)
  if ($rsBody -notmatch 'Color\.FromRgb\(0x4A, 0xDE, 0x80\)') { $errors += 'MainWindow.xaml.cs : activated branch must set SideLicenseStatus.Foreground to an explicit #4ADE80 brush — never ClearValue (v0.33 rule 11)' }
  if ($rsBody -match 'SideLicenseStatus\.ClearValue') { $errors += 'MainWindow.xaml.cs : SideLicenseStatus.ClearValue must be GONE — it lets a theme brush dull the Active green (v0.33 rule 11)' }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-sidebar-card NEGATIVE TEST FAILED: script passed on the old (branding-box + scroll) pattern'; exit 1 }
  Write-Host "check-sidebar-card negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-sidebar-card FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-sidebar-card OK (license card: 8px gap (v0.36 — moved up for the credit line), no branding box, 3 live texts + mockup colours + Padding 11,12, wired from LicenseService with count collapse; fixed nav, no NavScrollViewer, MinHeight 740; Active is light green ExtraBold #4ADE80, explicit brush, v0.33 rule 11; credit line inside the card: Developed by Meta Box Elevate, name linked amber to share.google/W6NwtHOGuRd02Ed1H (v0.55)).'
