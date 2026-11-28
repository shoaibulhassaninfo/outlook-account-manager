# XAML sanity check (v0.05, part of the local-first gate).
# 1. Parses MainWindow.xaml + BrowserWindow.xaml + UpdateWindow.xaml +
#    AppDialog.xaml + AppToast.xaml as XML.
# 2. Every DynamicResource / StaticResource key must exist:
#      - StaticResource keys must be defined in App.xaml (strict).
#      - DynamicResource keys must exist in ALL FOUR Strings dictionaries
#        (a key missing from one language breaks the i18n check at runtime).
#    A missing key = a crash or a blank label on the user's PC.
# 3. Flags fixed Height attributes inside ScrollViewer subtrees (they can
#    clip content on short screens) — warnings, triaged by hand.
# 4. Every Click="Handler" in XAML must have a matching method in the
#    window's .cs file (no dead buttons).
# 5. (v0.11 Task 3) The TabItem IsSelected trigger must never set
#    Foreground on the TabItem itself — Foreground inherits into the tab
#    CONTENT, so every content element without an explicit Foreground
#    renders white-on-white (the Settings Data card title + values went
#    invisible on Shoaib's 0.10 screenshot). White belongs on the header
#    pill only (TargetName="Bd", TextElement.Foreground).
# 6. (v0.15 Tasks 3+4) ListBox item templates must not overlap or clip:
#    (a) no two children of a multi-column Grid inside an ItemTemplate
#        may land in column 0 together — a child with no Grid.Column
#        defaults to column 0, so two such children (or one implicit +
#        one explicit Grid.Column="0") pile on top of each other
#        (LogsList: icon + time + pill all in column 0);
#    (b) every ListBox with an ItemTemplate must stretch its items
#        (HorizontalContentAlignment="Stretch" on the ListBox and/or
#        its ItemContainerStyle) — a ListBoxItem does NOT stretch by
#        default, so a long value (browser path) sizes the item wider
#        than the list and pushes the right-hand pill off the visible
#        edge (DetectedBrowsersList).
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns - LogsList Time TextBlock without Grid.Column, and the
# stretch attributes/styles stripped from the templated ListBoxes.
# Exit code 1 on any error, 0 when clean (warnings do not fail the gate).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()
$warnings = @()

function Get-Keys([string]$path) {
  $x = [xml](Get-Content -Raw $path)
  $keys = @{}
  # Namespace-aware walk: x:Key lives in the x namespace.
  $ns = New-Object System.Xml.XmlNamespaceManager($x.NameTable)
  $ns.AddNamespace('x', 'http://schemas.microsoft.com/winfx/2006/xaml')
  foreach ($n in $x.SelectNodes('//*[@x:Key]', $ns)) {
    $keys[$n.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')] = $true
  }
  return $keys
}

$appKeys = Get-Keys (Join-Path $src 'App.xaml')
$dictKeys = @{}
foreach ($lang in 'en','ur','bn','es') {
  $dictKeys[$lang] = Get-Keys (Join-Path $src "Strings/Strings.$lang.xaml")
}
$allDictKeys = @{}
foreach ($lang in $dictKeys.Keys) { foreach ($k in $dictKeys[$lang].Keys) { $allDictKeys[$k] = $true } }

$csFiles = @{
  'MainWindow.xaml'    = (Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs'))
  'BrowserWindow.xaml' = (Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs'))
  'UpdateWindow.xaml'  = (Get-Content -Raw (Join-Path $src 'Views/UpdateWindow.xaml.cs'))
  'AppDialog.xaml'     = (Get-Content -Raw (Join-Path $src 'Views/AppDialog.xaml.cs'))
  'AppToast.xaml'      = (Get-Content -Raw (Join-Path $src 'Views/AppToast.xaml.cs'))
}

foreach ($file in 'MainWindow.xaml', 'Views/BrowserWindow.xaml', 'Views/UpdateWindow.xaml', 'Views/AppDialog.xaml', 'Views/AppToast.xaml') {
  $path = Join-Path $src $file
  $base = Split-Path -Leaf $file
  try { $x = [xml](Get-Content -Raw $path) } catch {
    $errors += "$base : XML parse failed: $($_.Exception.Message)"; continue
  }
  $raw = Get-Content -Raw $path
  # Keys defined in THIS file's own Resources are also valid StaticResource targets.
  $ownKeys = Get-Keys $path
  # --- resource keys ---
  foreach ($m in [regex]::Matches($raw, '(DynamicResource|StaticResource)\s+([A-Za-z0-9_]+)')) {
    $kind = $m.Groups[1].Value; $key = $m.Groups[2].Value
    if ($kind -eq 'StaticResource') {
      if (-not $appKeys.ContainsKey($key) -and -not $ownKeys.ContainsKey($key)) { $errors += "$base : StaticResource '$key' not defined in App.xaml or $base" }
    } else {
      if ($appKeys.ContainsKey($key)) { continue }  # App.xaml brushes/styles are fine too
      foreach ($lang in 'en','ur','bn','es') {
        if (-not $dictKeys[$lang].ContainsKey($key)) { $errors += "$base : DynamicResource '$key' missing in Strings.$lang.xaml" }
      }
    }
  }
  # --- fixed Heights inside ScrollViewer subtrees (warnings) ---
  $ns = New-Object System.Xml.XmlNamespaceManager($x.NameTable)
  $ns.AddNamespace('w', 'http://schemas.microsoft.com/winfx/2006/xaml/presentation')
  foreach ($sv in $x.SelectNodes('//w:ScrollViewer', $ns)) {
    foreach ($el in $sv.SelectNodes('.//*[@Height]', $ns)) {
      $tag = $el.LocalName
      if ($tag -in 'ListBox','DataGrid','ScrollViewer') { continue }  # scrolls internally
      $nm = $el.GetAttribute('x:Name'); if (-not $nm) { $nm = $el.GetAttribute('Name') }
      $warnings += "$base : fixed Height='$($el.GetAttribute('Height'))' on <$tag> '$nm' inside a ScrollViewer — check it cannot clip on a short screen"
    }
  }
  # --- Click handlers exist in the .cs ---
  $cs = $csFiles[$base]
  foreach ($m in [regex]::Matches($raw, 'Click="([A-Za-z0-9_]+)"')) {
    $h = $m.Groups[1].Value
    if ($cs -notmatch [regex]::Escape($h)) { $errors += "$base : Click handler '$h' has no method in $base.cs" }
  }
  # --- LostFocus handlers exist ---
  foreach ($m in [regex]::Matches($raw, 'LostFocus="([A-Za-z0-9_]+)"')) {
    $h = $m.Groups[1].Value
    if ($cs -notmatch [regex]::Escape($h)) { $errors += "$base : LostFocus handler '$h' has no method in $base.cs" }
  }
}

# --- Rule 5 (v0.11 Task 3): TabItem IsSelected trigger must not set an
#     unscoped Foreground (it leaks white into the tab content). ---
$appRaw = Get-Content -Raw (Join-Path $src 'App.xaml')
$tiStart = $appRaw.IndexOf('<Style TargetType="TabItem">')
if ($tiStart -ge 0) {
  $tiEnd = $appRaw.IndexOf('</Style>', $tiStart)
  $tiStyle = $appRaw.Substring($tiStart, $tiEnd - $tiStart)
  foreach ($m in [regex]::Matches($tiStyle, '<Trigger Property="IsSelected"[^>]*>([\s\S]*?)</Trigger>')) {
    if ($m.Groups[1].Value -match '<Setter Property="Foreground"') {
      $errors += "App.xaml : TabItem IsSelected trigger sets Foreground on the TabItem — it leaks white into tab content (v0.11 Task 3); scope it to the header (TargetName=Bd, TextElement.Foreground)"
    }
  }
} else {
  $errors += "App.xaml : TabItem style not found"
}

# --- Rule 6 (v0.15 Tasks 3+4): ListBox item templates — Grid.Column
#     coverage + item stretch (see header). Plain string lists
#     (QueueList, DashLogsList, EmulatorList, InstanceList) have no
#     ItemTemplate and are skipped. ---
$mwRaw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
if ($Negative) {
  # Simulate the pre-0.15 patterns: LogsList Time TextBlock back in
  # column 0, and every templated ListBox un-stretched.
  $mwRaw = $mwRaw.Replace('Grid.Column="1" Text="{Binding Time', 'Text="{Binding Time')
  $mwRaw = $mwRaw.Replace(' HorizontalContentAlignment="Stretch"', '')
  $mwRaw = $mwRaw.Replace('<Setter Property="HorizontalContentAlignment" Value="Stretch"/>', '')
}
try { $mwXml = [xml]$mwRaw } catch {
  $errors += "MainWindow.xaml : XML parse failed (Rule 6): $($_.Exception.Message)"; $mwXml = $null
}
if ($mwXml -ne $null) {
  $ns6 = New-Object System.Xml.XmlNamespaceManager($mwXml.NameTable)
  $ns6.AddNamespace('w', 'http://schemas.microsoft.com/winfx/2006/xaml/presentation')
  foreach ($lb in $mwXml.SelectNodes('//w:ListBox', $ns6)) {
    $lbName = $lb.GetAttribute('x:Name'); if (-not $lbName) { $lbName = $lb.GetAttribute('Name') }
    if (-not $lbName) { $lbName = '(unnamed)' }
    $tmpl = $lb.SelectSingleNode('.//w:ListBox.ItemTemplate/w:DataTemplate', $ns6)
    if ($tmpl -eq $null) { continue }
    foreach ($grid in $tmpl.SelectNodes('.//w:Grid', $ns6)) {
      $cols = $grid.SelectSingleNode('w:Grid.ColumnDefinitions', $ns6)
      if ($cols -eq $null) { continue }
      $colCount = @($cols.ChildNodes | Where-Object { $_.NodeType -eq [System.Xml.XmlNodeType]::Element }).Count
      if ($colCount -le 1) { continue }
      # A child with no Grid.Column lands in column 0 — that is only an
      # overlap when ANOTHER child also lands in column 0 (explicit
      # Grid.Column="0" or also missing). One implicit column-0 child
      # (e.g. a leading icon) is fine and idiomatic.
      $col0 = @()
      foreach ($child in $grid.ChildNodes) {
        if ($child.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
        if ($child.LocalName -eq 'Grid.ColumnDefinitions' -or $child.LocalName -eq 'Grid.RowDefinitions') { continue }
        $c = $child.GetAttribute('Grid.Column')
        if ([string]::IsNullOrEmpty($c) -or $c -eq '0') { $col0 += $child.LocalName }
      }
      if ($col0.Count -gt 1) {
        $errors += "MainWindow.xaml : ListBox '$lbName' item template — $($col0.Count) children land in column 0 of a $colCount-column Grid ($($col0 -join ', ')) (v0.15 Rule 6a); they pile on top of each other — give each an explicit Grid.Column"
      }
    }
    $lbXml = $lb.OuterXml
    if ($lbXml -notmatch 'HorizontalContentAlignment\s*=\s*"Stretch"' -and $lbXml -notmatch 'Property\s*=\s*"HorizontalContentAlignment"\s+Value\s*=\s*"Stretch"') {
      $errors += "MainWindow.xaml : ListBox '$lbName' has an ItemTemplate but its items do not stretch (v0.15 Rule 6b) — set HorizontalContentAlignment=`"Stretch`" on the ListBox and/or its ItemContainerStyle, or a long value will push the right-hand pill off the edge"
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-xaml NEGATIVE TEST FAILED: script passed on the old (unfixed) patterns'; exit 1 }
  Write-Host "check-xaml negative test OK (script correctly fails on the old patterns: $($errors.Count) error(s))."
  exit 0
}

if ($warnings.Count -gt 0) {
  Write-Host "WARNINGS ($($warnings.Count)):" -ForegroundColor Yellow
  $warnings | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
}
if ($errors.Count -gt 0) {
  $uniq = $errors | Sort-Object -Unique
  Write-Host "ERRORS ($($uniq.Count)):" -ForegroundColor Red
  $uniq | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
  exit 1
}
Write-Host "XAML sanity check: OK (no missing resource keys, no dead handlers)."
