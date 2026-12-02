# Search placeholder gate (v0.50 item 2 — Shoaib, 2026-12-02 11:59 EST:
# the three search boxes stand empty with nothing inside them. The
# placeholder text is ALREADY wired (Tag="{DynamicResource
# Ph_SearchAccounts}" / Ph_SearchLogs + i18n keys in all 4 languages) but
# never renders — the v0.47 bare-host TextBox template DROPPED the
# Watermark element that used to show the Tag.
#
# Fix (parent-Border/overlay route ONLY): an overlay TextBlock in the SAME
# parent Grid as each search TextBox (column 1, over the TextBox): text
# bound to the TextBox's Tag, MutedBrush, IsHitTestVisible="False",
# visible ONLY while the box is empty (DataTrigger on Text.Length == 0).
# The bare-host template stays bare — NO Watermark element inside it, or
# the v0.47 invisible-text defect returns.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Each of the 3 search boxes (DashSearchBox / SearchBox /
#     LogSearchBox) has an overlay TextBlock bound to its Tag, in column 1,
#     MutedBrush, click-through, Margin 11 (matches the TextBox Padding
#     11,8), AppFontSize/AppFontFamily.
#  2. Each overlay defaults to Collapsed and becomes Visible ONLY at
#     Text.Length == 0 (hides on the first character, returns on clear).
#  3. The bare-host TextBox template (App.xaml, comments stripped)
#     contains NO Watermark element, and its root is still the bare
#     PART_ContentHost ScrollViewer.
#  4. Ph_SearchAccounts + Ph_SearchLogs exist in all 4 languages.
#  5. The measured JS test (scripts/test-v050-search-placeholder.js)
#     exits 0.
#
# Negative test: run with -Negative to verify the script FAILS on the old
# patterns (overlays stripped AND a Watermark element injected into the
# template — the v0.49 tree plus the forbidden template change).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')

if ($Negative) {
  # Strip the three overlays (v0.49: Tag wired, nothing visible) and
  # inject the FORBIDDEN Watermark element into the bare-host template.
  $xaml = [regex]::Replace($xaml, '(?s)\s*<!-- v0\.50 \(item 2\): placeholder overlay.*?</TextBlock>', '')
  $app = $app.Replace('<ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Stretch"', '<TextBlock x:Name="Watermark" Text="placeholder"/><ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Stretch"')
}

# 1 + 2. Overlay per search box.
foreach ($box in @(
  @{ Name = 'DashSearchBox'; Tag = 'Ph_SearchAccounts' },
  @{ Name = 'SearchBox'; Tag = 'Ph_SearchAccounts' },
  @{ Name = 'LogSearchBox'; Tag = 'Ph_SearchLogs' }
)) {
  $tb = $xaml.IndexOf("x:Name=`"$($box.Name)`"")
  if ($tb -lt 0) { $errors += "Rule 1: $($box.Name) missing from MainWindow.xaml"; continue }
  $end = $xaml.IndexOf('</TextBlock>', $tb)
  if ($end -lt 0) { $errors += "Rule 1: $($box.Name) has no overlay TextBlock after it"; continue }
  $ov = $xaml.Substring($tb, $end - $tb)
  foreach ($pin in @(
    @("Text=`"{Binding Tag, ElementName=$($box.Name)}`"", 'Text bound to its Tag'),
    @('Grid.Column="1"', 'column 1 (over the TextBox)'),
    @('Foreground="{DynamicResource MutedBrush}"', 'MutedBrush foreground'),
    @('IsHitTestVisible="False"', 'click-through'),
    @('Margin="11,0,0,0"', 'Margin 11 (matches TextBox Padding 11,8)'),
    @('FontSize="{DynamicResource AppFontSize}"', 'AppFontSize'),
    @('FontFamily="{DynamicResource AppFontFamily}"', 'AppFontFamily (Nunito)')
  )) {
    if ($ov -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 1: $($box.Name) overlay $($pin[1]) missing (v0.50 item 2)" }
  }
  foreach ($pin in @(
    @('Visibility" Value="Collapsed"', 'default Collapsed'),
    @("Binding=`"{Binding Text.Length, ElementName=$($box.Name)}`"", 'DataTrigger on Text.Length'),
    @('Value="0"', 'trigger fires at length 0'),
    @('Visibility" Value="Visible"', 'Visible inside the trigger')
  )) {
    if ($ov -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 2: $($box.Name) overlay $($pin[1]) missing — it would not hide when text is typed (v0.50 item 2)" }
  }
}

# 3. Bare-host template: no Watermark element (comments stripped first —
# the template carries a long comment that mentions the word).
$appNoComments = [regex]::Replace($app, '<!--[\s\S]*?-->', '')
$tplStart = $appNoComments.IndexOf('<ControlTemplate TargetType="TextBox">')
if ($tplStart -lt 0) { $errors += 'Rule 3: bare-host TextBox template missing from App.xaml' }
else {
  $tplEnd = $appNoComments.IndexOf('</ControlTemplate>', $tplStart)
  $tpl = $appNoComments.Substring($tplStart, $tplEnd - $tplStart)
  if ($tpl -match 'Watermark') { $errors += 'Rule 3: Watermark element inside the bare-host TextBox template — the v0.47 invisible-text defect returns (v0.50 item 2)' }
  if ($tpl -notmatch '<ScrollViewer x:Name="PART_ContentHost"') { $errors += 'Rule 3: template root is no longer the bare PART_ContentHost ScrollViewer' }
}

# 4. i18n keys in all 4 languages.
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $s = Get-Content -Raw (Join-Path $src "Strings\Strings.$lang.xaml")
  if ($s -notmatch 'x:Key="Ph_SearchAccounts"') { $errors += "Rule 4: Ph_SearchAccounts missing in $lang" }
  if ($s -notmatch 'x:Key="Ph_SearchLogs"') { $errors += "Rule 4: Ph_SearchLogs missing in $lang" }
}

# 5. The measured JS test.
if (-not $Negative) {
  $node = 'node'
  $test = Join-Path $PSScriptRoot 'test-v050-search-placeholder.js'
  & $node $test 2>&1 | ForEach-Object { Write-Host $_ }
  if ($LASTEXITCODE -ne 0) { $errors += "Rule 5: test-v050-search-placeholder.js failed (exit $LASTEXITCODE)" }
}

if ($errors.Count -gt 0) {
  Write-Host 'check-search-placeholder FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-search-placeholder OK (3/3 search overlays Tag-bound + muted + click-through + hide-on-type; bare-host template has no Watermark; i18n keys in 4 languages).'
exit 0
