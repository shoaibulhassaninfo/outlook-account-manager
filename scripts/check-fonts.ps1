# Font scale gate (v0.25 Item 4; v0.31 clean mockup scale).
#
# Shoaib (2026-11-29, live 0.24 test): poore tool ke fonts thoda-thoda
# chhote karo, KHAAS taur par sidebar nav (tabs) — display clean, neat,
# premium ho. v0.31 approved all-tabs mockup (dashboard-clean-redesign)
# locks the scale exactly (CSS :root / type scale, verbatim):
#   base 13px, page title 17px/800, card titles 14px/800,
#   labels 12px, stat numbers 22px/900 (dashboard) + 19px/900
#   (Logs chips, v0.43), table 12.5px,
#   buttons 13px, sidebar 13px.
#   nav labels 13.5 -> 13 (11 labels + Mob coming text)
#   card titles 15 -> 14, page titles 20 -> 17, field labels 13 -> 12
#   stat numbers 24 -> 22, base AppFontSize Normal 13.5 -> 13.0
#   (Large stays 15.0 — a user choice, not an oversized element).
#
# EXCEPTION (his word, 0.24 verdict): the Activation key field stays
# FontSize 18 — it was just approved readable. It is a Style Setter
# (Value="18"), not a FontSize="18" attribute, and Rule 4 pins it.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. No FontSize="14.5" anywhere in any XAML (the old nav size is gone).
#  2. All 11 nav label TextBlocks (Nav_Dashboard ... Nav_Settings) are 13.
#  3. No FontSize attribute above 30, and none of the old oversized
#     values {21,24,28,32,13.8} remains as an attribute (22 is the
#     mockup stat number now, so it is allowed; 24 is gone; 16 is the
#     mockup banner text / header logo "O" size now, so it is allowed).
#  4. The Activation key field Setter (Value="18") is present.
#  5. Base sizes: FontService SizeFor Compact 12.0 / Normal 13.0 /
#     Large 15.0 (v0.32 adds Compact from the HTML mockup list).
#  6. No style Setter Value above 20, and none of the old setter
#     values {14.5,20,22} remains (17 is the mockup page title now).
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
  $mw = $mw -replace 'Text="\{DynamicResource Nav_Dashboard\}" FontSize="13"', 'Text="{DynamicResource Nav_Dashboard}" FontSize="14.5"'
  $aw = $aw -replace 'Property="FontSize" Value="18"', 'Property="FontSize" Value="16"'
  $xamlTexts[(Join-Path $src 'MainWindow.xaml')] = $mw
  $xamlTexts[(Join-Path $src 'Views/ActivationWindow.xaml')] = $aw
}

# ---- Rule 1: no 14.5 anywhere ----
foreach ($f in $xamlTexts.Keys) {
  if ($xamlTexts[$f] -match 'FontSize="14\.5"') { $errors += "Rule 1: $f still has FontSize 14.5 (old nav size)" }
}

# ---- Rule 2: all 11 nav labels are 13 (mockup sidebar 13px) ----
$navKeys = @('Nav_Dashboard','Nav_Manager','Nav_Add','Nav_Create','Nav_Multi','Nav_Browser','Nav_Builtin','Nav_MobileTab','Nav_Export','Nav_Logs','Nav_Settings')
foreach ($k in $navKeys) {
  $m = [regex]::Match($mw, "Text=`"\{DynamicResource $k\}`" FontSize=`"([\d.]+)`"")
  if (-not $m.Success) { $errors += "Rule 2: nav label $k not found with an explicit FontSize" }
  elseif ($m.Groups[1].Value -ne '13') { $errors += "Rule 2: nav label $k is FontSize $($m.Groups[1].Value), must be 13" }
}

# ---- Rule 3: caps + old oversized attribute values gone ----
foreach ($f in $xamlTexts.Keys) {
  foreach ($m in [regex]::Matches($xamlTexts[$f], 'FontSize="([\d.]+)"')) {
    $v = [double]$m.Groups[1].Value
    if ($v -gt 30) { $errors += "Rule 3: $f has FontSize $($m.Groups[1].Value) above the 30 cap" }
  }
  foreach ($old in @('21','24','28','32','13.8')) {
    if ($xamlTexts[$f] -match [regex]::Escape("FontSize=`"$old`"")) { $errors += "Rule 3: $f still has old FontSize $old" }
  }
}

# ---- Rule 4: the Activation key field stays 18 ----
if ($aw -notmatch 'Property="FontSize" Value="18"') { $errors += 'Rule 4: Activation key field Setter is not FontSize 18 (it was approved readable — never shrink it)' }

# ---- Rule 5: base sizes unchanged ----
if ($fontCs -notmatch '"Large" => 15\.0' -or $fontCs -notmatch '"Compact" => 12\.0' -or $fontCs -notmatch '_ => 13\.0') { $errors += 'Rule 5: FontService SizeFor is not Compact 12.0 / Normal 13.0 / Large 15.0' }

# ---- Rule 6: style setters capped, old values gone ----
foreach ($f in $xamlTexts.Keys) {
  foreach ($m in [regex]::Matches($xamlTexts[$f], 'Property="FontSize" Value="([\d.]+)"')) {
    $v = [double]$m.Groups[1].Value
    if ($v -gt 20) { $errors += "Rule 6: $f has a FontSize Setter above 20: $($m.Groups[1].Value)" }
  }
  foreach ($old in @('14.5','20','22')) {
    # The KeyBox Value="18" is exempt (Rule 4); 20/22/14.5 must be gone.
    # 17 is the mockup page-title setter now, so it is allowed.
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
