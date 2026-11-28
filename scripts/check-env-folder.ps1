# WebView2 environment-folder audit (v0.10, Task 7, part of the local-first gate).
# Catches the "Browser could not start — The group or resource is not in
# the correct state..." (0x8007139F) failure at build time instead of on
# the user's PC: ONE user-data folder cannot host two WebView2
# environments with DIFFERENT options in the same process. A window for
# the same account opened with System IP, then another with a custom
# proxy (or the v0.09 proxy auto-fallback recreating the env without the
# proxy on the SAME folder), failed CreateAsync on the second env.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. CreateAsync is called with EnvProfileDir(), never with the raw
#     _profileDir — the folder depends on the proxy config.
#  2. EnvProfileDir returns the plain folder for System IP (no proxy)
#     and a "-px" + hash suffix otherwise (same config => same folder).
#  3. The hash input is the normalized proxy arg only — credentials are
#     never in the arg, so the hash leaks nothing.
#  4. RecreateTabWithoutProxyAsync goes through CreateSharedEnvAsync
#     (which now resolves the folder per config) — it never creates an
#     env on a fixed folder itself.
#  5. ShowInitFailed appends the Bw_EnvProxyHint guidance for the
#     invalid-state error, and the key exists in all 4 Strings files.
#  6. Proxy auth is still answered via BasicAuthenticationRequested,
#     scoped to the proxy host (never embedded in the --proxy-server
#     flag) — the env error is NOT an auth error, and the two must not
#     be confused.
# Negative test: run with -Negative to verify the script FAILS on the
# old (v0.09) pattern — CreateAsync on the raw _profileDir.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')

if ($Negative) {
  # Simulate the v0.09 bug: env created on the raw profile folder.
  $bw = $bw -replace 'CreateAsync\(null, EnvProfileDir\(\),', 'CreateAsync(null, _profileDir,'
}

# 1. CreateAsync uses the per-config folder.
if ($bw -match 'CreateAsync\(null, _profileDir,') { $errors += "BrowserWindow: CreateAsync still uses the raw _profileDir (v0.09 bug — same folder + different proxy options = 0x8007139F)" }
if ($bw -notmatch 'CreateAsync\(null, EnvProfileDir\(\),') { $errors += "BrowserWindow: CreateAsync does not use EnvProfileDir()" }
# 2. EnvProfileDir: plain folder for System IP, -px hash otherwise.
if ($bw -notmatch '(?s)string EnvProfileDir\(\).*?if \(string\.IsNullOrWhiteSpace\(_proxyArg\)\) return _profileDir;') { $errors += "BrowserWindow: EnvProfileDir does not return the plain folder for System IP" }
if ($bw -notmatch 'return _profileDir \+ "-px" \+ hex;') { $errors += "BrowserWindow: EnvProfileDir has no -px hash suffix for proxied configs" }
# 3. Hash input is the proxy arg (no credentials — the arg never carries them).
if ($bw -notmatch 'SHA256\.Create\(\)') { $errors += "BrowserWindow: EnvProfileDir does not hash the proxy config" }
if ($bw -notmatch 'ComputeHash\(System\.Text\.Encoding\.UTF8\.GetBytes\(_proxyArg\.Trim\(\)\)\)') { $errors += "BrowserWindow: env-folder hash input is not the normalized proxy arg" }
# 4. Fallback recreate goes through the shared creator (per-config folder).
if ($bw -notmatch '(?s)RecreateTabWithoutProxyAsync.*?await CreateSharedEnvAsync\(\);') { $errors += "BrowserWindow: RecreateTabWithoutProxyAsync does not go through CreateSharedEnvAsync" }
if ($bw -match '(?s)RecreateTabWithoutProxyAsync.*?CreateAsync\(') { $errors += "BrowserWindow: RecreateTabWithoutProxyAsync creates an env directly instead of via CreateSharedEnvAsync" }
# 5. Init-failure guidance for the invalid-state error + key in all 4 languages.
if ($bw -notmatch 'Bw_EnvProxyHint') { $errors += "BrowserWindow: ShowInitFailed does not append Bw_EnvProxyHint for the invalid-state error" }
if ($bw -notmatch 'correct state') { $errors += "BrowserWindow: ShowInitFailed does not detect the 'correct state' (0x8007139F) error" }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  if ($sx -notmatch 'Bw_EnvProxyHint') { $errors += "Strings.${lang}: Bw_EnvProxyHint key missing" }
}
# 6. Proxy auth stays on BasicAuthenticationRequested, host-scoped.
if ($bw -notmatch 'BasicAuthenticationRequested') { $errors += "BrowserWindow: proxy auth handler (BasicAuthenticationRequested) missing" }
if ($bw -notmatch 'ProxyHostOf\(_proxyArg\)') { $errors += "BrowserWindow: proxy auth is not scoped to the proxy host" }

if ($errors.Count -gt 0) {
  Write-Host "check-env-folder FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-env-folder OK (env folder is per-proxy-config, System IP keeps the plain folder, invalid-state error carries guidance, proxy auth host-scoped)."
