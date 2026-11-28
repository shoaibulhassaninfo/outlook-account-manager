# Binding audit (v0.06, part of the local-first gate).
# Catches the 0.05 bulk crash at build time instead of on the user's PC:
#   XamlParseException: A TwoWay or OneWayToSource binding cannot work on
#   the read-only property 'DobDisplay'
# Root cause (verified against the WPF source): Run.Text has
# FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, so
# <Run Text="{Binding DobDisplay}"/> is a TwoWay binding unless
# Mode=OneWay is written explicitly — and a TwoWay binding on a
# getter-only property throws when the template loads.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Every <Run Text="{Binding ...}"/> must say Mode=OneWay.
#  2. A DataGridTextColumn binding a getter-only property must be
#     read-only (column IsReadOnly="True" or its DataGrid
#     IsReadOnly="True") — otherwise the column's editing binding
#     is TwoWay and throws the same way.
#  3. A TextBox.Text / ComboBox.SelectedItem / SelectedValue / Text
#     binding on a getter-only property must not exist (TwoWay default).
# Getter-only properties are read from the .cs sources (expression-bodied
# `=>`, `{ get; }`, or `{ get; private set; }`).
# Exit code 1 on any error, 0 when clean.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

# --- Collect getter-only property names from all .cs files ---
$readOnlyProps = @{}
foreach ($cs in Get-ChildItem -Recurse -Filter '*.cs' $src) {
  $text = Get-Content -Raw $cs.FullName
  # Expression-bodied: public string Foo => ...
  foreach ($m in [regex]::Matches($text, 'public\s+(?:static\s+)?[\w<>\[\],\s\?]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*=>')) {
    $readOnlyProps[$m.Groups[1].Value] = $true
  }
  # { get; } only, or { get; private set; }
  foreach ($m in [regex]::Matches($text, 'public\s+(?:static\s+)?[\w<>\[\],\s\?]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*\{\s*get;\s*(private\s+set;\s*)?\}')) {
    $readOnlyProps[$m.Groups[1].Value] = $true
  }
  # Multi-line getter-only: public string Foo { get { ... } } without a setter
  # (rare in this codebase; the two patterns above cover every current case).
}

function Binding-Prop([string]$binding) {
  $m = [regex]::Match($binding, 'Binding\s+([A-Za-z_][A-Za-z0-9_]*)')
  if ($m.Success) { return $m.Groups[1].Value } else { return $null }
}

$xamlFiles = @('MainWindow.xaml', 'App.xaml', 'Views/BrowserWindow.xaml', 'Views/UpdateWindow.xaml')
foreach ($file in $xamlFiles) {
  $path = Join-Path $src $file
  if (-not (Test-Path $path)) { continue }
  $raw = Get-Content -Raw $path

  # --- Rule 1: Run bindings must be explicit OneWay ---
  foreach ($m in [regex]::Matches($raw, '<Run[^>]*Text="\{Binding[^"]*\}"')) {
    if ($m.Value -notmatch 'Mode\s*=\s*OneWay') {
      $prop = Binding-Prop $m.Value
      $errors += "$file : <Run Text=`"{Binding $prop}`"/> without Mode=OneWay (Run.Text binds TwoWay by default — crashes on a read-only property)"
    }
  }

  # --- Rule 2: DataGridTextColumn on a read-only property must be read-only ---
  # Split into DataGrid blocks so the grid-level IsReadOnly is known.
  foreach ($g in [regex]::Matches($raw, '<DataGrid\b[^>]*>.*?</DataGrid>', [System.Text.RegularExpressions.RegexOptions]::Singleline)) {
    $gridReadOnly = $g.Value -match 'IsReadOnly\s*=\s*"True"'
    foreach ($c in [regex]::Matches($g.Value, '<DataGridTextColumn\b[^>]*>')) {
      $colReadOnly = $c.Value -match 'IsReadOnly\s*=\s*"True"'
      if ($gridReadOnly -or $colReadOnly) { continue }
      $bm = [regex]::Match($c.Value, 'Binding="\{Binding\s+([A-Za-z_][A-Za-z0-9_]*)')
      if ($bm.Success -and $readOnlyProps.ContainsKey($bm.Groups[1].Value)) {
        $errors += "$file : DataGridTextColumn binds read-only property '$($bm.Groups[1].Value)' without IsReadOnly (TwoWay editing binding throws at runtime)"
      }
    }
  }

  # --- Rule 3: TwoWay-default inputs on a read-only property ---
  foreach ($m in [regex]::Matches($raw, '<(?:TextBox|ComboBox)\b[^>]*?(?:Text|SelectedItem|SelectedValue)="\{Binding\s+([A-Za-z_][A-Za-z0-9_]*)[^"]*\}"')) {
    $prop = $m.Groups[1].Value
    if ($readOnlyProps.ContainsKey($prop) -and $m.Value -notmatch 'Mode\s*=\s*OneWay') {
      $errors += "$file : TwoWay-default binding to read-only property '$prop' in '$($m.Value.Substring(0, [Math]::Min(80, $m.Value.Length)))...'"
    }
  }
  # Explicit Mode=TwoWay on a read-only property, anywhere.
  foreach ($m in [regex]::Matches($raw, '\{Binding\s+([A-Za-z_][A-Za-z0-9_]*)[^}]*Mode\s*=\s*TwoWay[^}]*\}')) {
    if ($readOnlyProps.ContainsKey($m.Groups[1].Value)) {
      $errors += "$file : explicit Mode=TwoWay on read-only property '$($m.Groups[1].Value)'"
    }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "Binding audit FAILED ($($errors.Count) error(s)):" -ForegroundColor Red
  $errors | ForEach-Object { Write-Host "  ERROR: $_" -ForegroundColor Red }
  exit 1
}
Write-Host "Binding audit passed: no TwoWay binding on a read-only property ($($readOnlyProps.Count) read-only properties tracked)."
