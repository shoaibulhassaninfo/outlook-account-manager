# Font scale gate (v0.25 Item 4).
#
# Shoaib (2026-11-29, live 0.24 test): poore tool ke fonts thoda-thoda
# chhote karo, KHAAS taur par sidebar nav (tabs) — display clean, neat,
# premium ho. Measured, consistent scale-down, hierarchy barkarar
# (titles > card titles > body/nav > captions):
#   nav labels 14.5 -> 13.5 (11 labels + Mob coming text)
#   card titles 16 -> 15, section title 15 -> 14, headings 14 -> 13.5
#   display titles 22 -> 20, 21 -> 19, 20 -> 18, 18 -> 17 (titles only)
#   logo "O" 32 -> 30, 28 -> 26, 26 -> 24; stat numbers 26 -> 24
#   style setters the same way (22 -> 20, 17 -> 16, 16 -> 15, 14.5 -> 13.5)
# Body (13.5/13) and captions (12.5/12) stay — shrinking them would
# hurt readability, and the base AppFontSize (Normal 13.5 / Large 15.0)
# is a user choice, not an oversized element.
#
# EXCEPTION (his word, 0.24 verdict): the Activation key field stays
# FontSize 18 — it was just approved readable. It is a Style Setter
# (Value="18"), not a FontSize="18" attribute, and Rule 4 pins it.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. No FontSize="14.5" anywhere in any XAML (the old nav size is gone).
#  2. All 11 nav label TextBlocks (Nav_Dashboard ... Nav_Settings) are 13.5.
#  3. No FontSize attribute above 30, and none of the old oversized
#     values {16,21,22,28,32,13.8} remains as an attribute.
#  4. The Activation key field Setter (Value="18") is present.
#  5. Base sizes unchanged: FontService SizeFor Normal 13.5 / Large 15.0.
#  6. No style Setter Value above 20, and none of the old setter
#     values {14.5,17,22} remains.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (a nav label back to 14.5, the KeyBox setter shrunk).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$aw = Get-Content -Raw (Join-Path $src 'Views/ActivationWindow.xaml')
$fontCs = Get-Content -Raw (Join-Path $src 'Services/FontService.cs')
$xamlTexts = @{}
foreach ($xf in (Get-ChildItem -Path $src -Filter '*.xaml' -Recurse)) {
  $xamlTexts[$xf.FullName] = Get-Content -Raw $xf.FullName
}

if ($Negative) {
  # Old pattern: a nav label back to 14.5; the KeyBox setter shrunk.
  $mw = $mw -replace 'Text="\{DynamicResource Nav_Dashboard\}" FontSize="13.5"', 'Text="{DynamicResource Nav_Dashboard}" FontSize="14.5"'
  $aw = $aw -replace 'Property="FontSize" Value="18"', 'Property="FontSize" Value="16"'
  $xamlTexts[(Join-Path $src 'MainWindow.xaml')] = $mw
  $xamlTexts[(Join-Path $src 'Views/ActivationWindow.xaml')] = $aw
}

# ---- Rule 1: no 14.5 anywhere ----
foreach ($f in $xamlTexts.Keys) {
  if ($xamlTexts[$f] -match 'FontSize="14\.5"') { $errors += "Rule 1: $f still has FontSize 14.5 (old nav size)" }
}

# ---- Rule 2: all 11 nav labels are 13.5 ----
$navKeys = @('Nav_Dashboard','Nav_Manager','Nav_Add','Nav_Create','Nav_Multi','Nav_Browser','Nav_Builtin','Nav_MobileTab','Nav_Export','Nav_Logs','Nav_Settings')
foreach ($k in $navKeys) {
  $m = [regex]::Match($mw, "Text=`"\{DynamicResource $k\}`" FontSize=`"([\d.]+)`"")
  if (-not $m.Success) { $errors += "Rule 2: nav label $k not found with an explicit FontSize" }
  elseif ($m.Groups[1].Value -ne '13.5') { $errors += "Rule 2: nav label $k is FontSize $($m.Groups[1].Value), must be 13.5" }
}

# ---- Rule 3: caps + old oversized attribute values gone ----
foreach ($f in $xamlTexts.Keys) {
  foreach ($m in [regex]::Matches($xamlTexts[$f], 'FontSize="([\d.]+)"')) {
    $v = [double]$m.Groups[1].Value
    if ($v -gt 30) { $errors += "Rule 3: $f has FontSize $($m.Groups[1].Value) above the 30 cap" }
  }
  foreach ($old in @('16','21','22','28','32','13.8')) {
    if ($xamlTexts[$f] -match [regex]::Escape("FontSize=`"$old`"")) { $errors += "Rule 3: $f still has old FontSize $old" }
  }
}

# ---- Rule 4: the Activation key field stays 18 ----
if ($aw -notmatch 'Property="FontSize" Value="18"') { $errors += 'Rule 4: Activation key field Setter is not FontSize 18 (it was approved readable — never shrink it)' }

# ---- Rule 5: base sizes unchanged ----
if ($fontCs -notmatch '15\.0 : 13\.5') { $errors += 'Rule 5: FontService SizeFor is not Normal 13.5 / Large 15.0' }

# ---- Rule 6: style setters capped, old values gone ----
foreach ($f in $xamlTexts.Keys) {
  foreach ($m in [regex]::Matches($xamlTexts[$f], 'Property="FontSize" Value="([\d.]+)"')) {
    $v = [double]$m.Groups[1].Value
    if ($v -gt 20) { $errors += "Rule 6: $f has a FontSize Setter above 20: $($m.Groups[1].Value)" }
  }
  foreach ($old in @('14.5','17','22')) {
    # The KeyBox Value="18" is exempt (Rule 4); 17/22/14.5 must be gone.
    if ($xamlTexts[$f] -match [regex]::Escape("Property=`"FontSize`" Value=`"$old`"")) { $errors += "Rule 6: $f still has an old FontSize Setter $old" }
  }
}
# The KeyBox Value="18" is the ONE allowed Setter above... no: 18 <= 20,
# so Rule 6's cap never trips on it. (Kept explicit so a future edit
# that raises the cap does not silently swallow the exception.)

if ($errors.Count -gt 0) {
  Write-Host "check-fonts FAILED ($($errors.Count) errors):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-fonts OK'
