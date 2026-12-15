# Dashboard permanent-delete gate (2026-12-15 — Shoaib: revoked keys
# dashboard se permanent delete hon, server (Supabase) se bhi).
#
# Design: dashboard (Supabase Auth login = authenticated) Delete button
# sirf REVOKED key par dikhata hai; asal delete server-side
# delete_license(p_license_id) RPC karta hai (migration 4,
# docs/supabase-migration-delete-license.sql) — key + devices +
# usage_daily rows. Server guard: ACTIVE key delete nahi hogi
# (still_active) — pehle Revoke, phir Delete. RPC execute sirf
# authenticated ko; anon/public ko NAHI (app ye RPC kabhi call nahi
# karta). RPC missing (SQL abhi nahi chalaya) par dashboard saaf
# message deta hai, kuch delete nahi hota.
#
# Standalone gate (build.ps1 mein abhi wired nahi — v0.55 delivery ke
# baad parent wire kare to check-license.ps1 ke saath chalaye).
# -Negative: mutated copies par gate ko fail hona chahiye.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'

function Read-File([string]$path) {
  if (Test-Path -LiteralPath $path) { return [IO.File]::ReadAllText($path) }
  return ''
}

function Test-DashboardDelete([string]$dash, [string]$sql) {
  $errors = @()

  if ([string]::IsNullOrEmpty($dash)) {
    $errors += "docs/license-dashboard/index.html missing"; return $errors
  }
  if ([string]::IsNullOrEmpty($sql)) {
    $errors += "docs/supabase-migration-delete-license.sql missing (migration 4 — delete_license RPC; Shoaib runs it in the Supabase SQL Editor)"
    return $errors
  }

  # SQL: function + security definer + guard + dependent deletes + grants.
  if ($sql -notmatch 'delete_license\(p_license_id uuid\)') {
    $errors += "migration 4 : delete_license(p_license_id uuid) missing"
  }
  if ($sql -notmatch 'security definer') {
    $errors += "migration 4 : delete_license must be SECURITY DEFINER"
  }
  if ($sql -notmatch "'still_active'") {
    $errors += "migration 4 : still_active guard missing (active key delete nahi hogi)"
  }
  if ($sql -notmatch "status = 'active'") {
    $errors += "migration 4 : guard must check status = 'active'"
  }
  if ($sql -notmatch 'delete from public\.usage_daily') {
    $errors += "migration 4 : usage_daily rows explicit delete missing (FK is ON DELETE SET NULL)"
  }
  if ($sql -notmatch 'delete from public\.devices') {
    $errors += "migration 4 : devices rows delete missing"
  }
  if ($sql -notmatch 'delete from public\.licenses') {
    $errors += "migration 4 : licenses row delete missing"
  }
  if ($sql -notmatch 'grant execute on function public\.delete_license\(uuid\) to authenticated') {
    $errors += "migration 4 : grant execute to authenticated missing (dashboard login)"
  }
  if ($sql -match 'grant execute on function public\.delete_license\(uuid\) to (anon|public)') {
    $errors += "migration 4 : delete_license must NEVER be granted to anon/public (publishable key wala koi bhi revoked key delete kar sakta)"
  }
  if ($sql -notmatch 'revoke execute on function public\.delete_license\(uuid\) from public') {
    $errors += "migration 4 : revoke execute from public missing (Postgres default PUBLIC execute band karo)"
  }

  # Dashboard: button sirf revoked par, confirm, RPC call, missing-RPC message.
  if ($dash -notmatch 'data-act="delete"') {
    $errors += "dashboard : Delete button (data-act=delete) missing"
  }
  if ($dash -notmatch 'st === ''Revoked''[\s\S]{0,200}?data-act="delete"') {
    $errors += "dashboard : Delete button sirf Revoked key par aana chahiye"
  }
  if ($dash -notmatch "act === 'delete'") {
    $errors += "dashboard : delete click handler missing"
  }
  if ($dash -notmatch 'PERMANENT delete ho jayegi') {
    $errors += "dashboard : confirm dialog mein permanent + server se delete wali warning missing"
  }
  if ($dash -notmatch "sb\.rpc\('delete_license', \{ p_license_id: lic\.id \}\)") {
    $errors += "dashboard : deleteKey must call sb.rpc('delete_license', { p_license_id: lic.id })"
  }
  if ($dash -notmatch 'supabase-migration-delete-license\.sql') {
    $errors += "dashboard : RPC-missing message mein SQL file ka naam missing (Shoaib ko pata chale konsa SQL chalana hai)"
  }
  if ($dash -notmatch 'still_active') {
    $errors += "dashboard : still_active reason handle missing"
  }
  if ($dash -match 'service_role') {
    # Comment mein zikr theek hai; asal key pattern kabhi nahi.
    if ($dash -match 'sb_secret_|service_role.{0,40}eyJ') {
      $errors += "dashboard : service_role key kabhi dashboard mein nahi"
    }
  }

  return $errors
}

$dash = Read-File (Join-Path $Root 'docs/license-dashboard/index.html')
$sql  = Read-File (Join-Path $Root 'docs/supabase-migration-delete-license.sql')

if ($Negative) {
  $mutations = @(
    @{ Name = 'SQL guard removed';        Dash = $dash; Sql = ($sql -replace "'still_active'", "'gone'") },
    @{ Name = 'anon grant injected';      Dash = $dash; Sql = ($sql + "`ngrant execute on function public.delete_license(uuid) to anon;") },
    @{ Name = 'usage delete removed';     Dash = $dash; Sql = ($sql -replace 'delete from public\.usage_daily', 'select 1 --') },
    @{ Name = 'Delete button renamed';    Dash = ($dash -replace 'data-act="delete"', 'data-act="gone"'); Sql = $sql },
    @{ Name = 'RPC call removed';         Dash = ($dash -replace "sb\.rpc\('delete_license'", "sb.rpc('gone'"); Sql = $sql },
    @{ Name = 'confirm warning removed';  Dash = ($dash -replace 'PERMANENT delete ho jayegi', 'delete ho jayegi'); Sql = $sql }
  )
  $caught = 0
  foreach ($m in $mutations) {
    $e = @(Test-DashboardDelete $m.Dash $m.Sql)
    if ($e.Count -gt 0) { $caught++ }
    else { Write-Host "  NEGATIVE MISS: $($m.Name) not caught" }
  }
  if ($caught -ne $mutations.Count) {
    Write-Host "check-dashboard-delete NEGATIVE FAILED: only $caught/$($mutations.Count) mutations caught"
    exit 1
  }
  Write-Host "check-dashboard-delete NEGATIVE OK: all $($mutations.Count) mutations caught (guard removal, anon grant, usage-delete removal, button rename, RPC removal, confirm-warning removal)"
  exit 0
}

$errors = @(Test-DashboardDelete $dash $sql)
if ($errors.Count -gt 0) {
  Write-Host "check-dashboard-delete FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-dashboard-delete OK (migration 4 RPC + still_active guard + devices/usage explicit deletes + authenticated-only grant, anon/public band + dashboard Delete button sirf revoked par + permanent confirm + RPC-missing saaf message)"
