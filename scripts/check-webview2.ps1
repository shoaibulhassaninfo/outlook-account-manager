# WebView2 init audit (v0.09 Tasks 7+8, part of the local-first gate).
# Catches the 0.08 Refresh crash at build time instead of on the user's PC:
#   InvalidOperationException: Attempted to use WebView functionality which
#   requires its CoreWebView2 prior to the CoreWebView2 being initialized.
# Root cause: RefreshButton_Click called WebView2.Reload() with no init
# check — the `?.` only guards a null WebView, not an uninitialized one.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Every WebView2 call site in Views/BrowserWindow.xaml.cs —
#     Reload(), GoBack(), GoForward(), ExecuteScriptAsync(...),
#     EnsureCoreWebView2Async(...) — must sit inside a method that
#     contains an EnsureBrowserReadyAsync call, a `CoreWebView2 == null`
#     check, or a CreateSharedEnvAsync call. (AddTab's env creation and
#     the fill engine's own guarded paths satisfy this.)
#  2. The --proxy-server flag must never be built with string
#     concatenation from a raw value (the ERR_NO_SUPPORTED_PROXIES cause):
#     the only allowed construction is "--proxy-server=" + _proxyArg
#     where _proxyArg comes from the normalized ResolvedProxy, and a
#     "--no-proxy-server" literal must exist for System IP mode.
#  3. No "http://user:pass@" / credential-bearing proxy string may be
#     built anywhere in the C# sources (Chrome 156+ rejects the whole
#     proxy with ERR_NO_SUPPORTED_PROXIES).
#  4. Desktop Edge UA (v0.13, Task 4): every WebView2 tab pins an
#     explicit standard desktop Edge UA after init (no reliance on the
#     runtime default) — the const, the Settings.UserAgent assignment,
#     and a call on every EnsureCoreWebView2Async path (new tab,
#     proxy-fallback recreate, lazy init).
# Exit code 1 on any error, 0 when clean.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()
$bw = Join-Path $src 'Views/BrowserWindow.xaml.cs'
$text = Get-Content -Raw $bw
$lines = $text -split "`n"

# --- Split the file into methods (naive: brace counting from a method header) ---
$methods = @()
$current = $null
$depth = 0
for ($i = 0; $i -lt $lines.Count; $i++) {
  $line = $lines[$i]
  if ($null -eq $current) {
    if ($line -match '^\s+(private|public|protected|internal)\s+(async\s+)?(void|Task|Task<[^>]+>|bool|string|WebView2|BrowserWindow)\s+\w+\s*\(') {
      $current = @{ Name = $Matches[0].Trim(); Start = $i; Body = @() }
      $depth = 0
    }
  }
  if ($null -ne $current) {
    $current.Body += $line
    $depth += ([regex]::Matches($line, '\{')).Count - ([regex]::Matches($line, '\}')).Count
    if ($depth -le 0 -and $current.Body.Count -gt 1) {
      $current.End = $i
      $methods += $current
      $current = $null
    }
  }
}

# Rule 1: every WebView2 call site must be inside a guarded method.
$callPattern = '\.(Reload|GoBack|GoForward)\(\)|ExecuteScriptAsync\s*\(|EnsureCoreWebView2Async\s*\('
foreach ($m in $methods) {
  $body = ($m.Body -join "`n")
  if ($body -match $callPattern) {
    # v0.43 (Item 10): `CoreWebView2 != null` counts as a guard too — the
    # ResumeAutoFill reset uses `if (wv?.CoreWebView2 != null)` plus
    # try/catch; the intent is "null-checked before use", either form.
    $guarded = $body -match 'EnsureBrowserReadyAsync' -or $body -match 'CoreWebView2\s*(==|!=)\s*null' -or $body -match 'CreateSharedEnvAsync' -or $body -match 'EnsureFillEngineAsync'
    if (-not $guarded) {
      $errors += "UNGUARDED WebView2 call in method starting line $($m.Start + 1): $($m.Name)"
    }
  }
}

# Rule 2: proxy flag construction.
if ($text -notmatch '--no-proxy-server') {
  $errors += 'System IP mode has no --no-proxy-server (null options inherit the OS proxy).'
}
# The only allowed form is "--proxy-server=" + _proxyArg (the normalized
# value). Every concatenation is captured and its token checked, so no
# regex backtracking can let a raw value slip through.
foreach ($m in [regex]::Matches($text, '--proxy-server="\s*\+\s*([A-Za-z_][A-Za-z0-9_]*|")')) {
  if ($m.Groups[1].Value -ne '_proxyArg') {
    $errors += "Raw string-concatenated --proxy-server with '$($m.Groups[1].Value)' in BrowserWindow.xaml.cs (only _proxyArg is allowed)."
  }
}
$allCs = Get-ChildItem -Recurse -Filter '*.cs' $src | ForEach-Object { Get-Content -Raw $_.FullName }
$joined = $allCs -join "`n"

# Rule 3: credentials must never be embedded in a proxy string.
if ($joined -match 'http://\{[^}]*user[^}]*\}@|http://[^"\s]*:[^"\s]*@[^"\s]*:[0-9]+') {
  $errors += 'Credential-bearing proxy string (user:pass@host) found in C# sources.'
}
if ($joined -match 'BuildProxyArg\([^)]*user[^)]*\)') {
  $errors += 'BuildProxyArg is still called with a username (credentials must not go in the browser flag).'
}
# The normalized resolver must be the only path that builds a browser proxy arg.
if ($joined -notmatch 'NormalizeProxyArg') {
  $errors += 'ProxyService.NormalizeProxyArg is not referenced anywhere.'
}

# Rule 4: desktop Edge UA on every WebView2 init path.
# v0.16 (Task 8): the UA is DYNAMIC now, not a frozen constant in
# BrowserWindow — Services/DesktopUserAgent.cs picks the version
# (WebView2 runtime, then installed Edge, then frozen 158.0.0.0) and
# builds the standard desktop Edge UA; BrowserWindow assigns it via
# ResolveDesktopEdgeUserAgent() inside ApplyDesktopUserAgent.
$dua = Get-Content -Raw (Join-Path $src 'Services/DesktopUserAgent.cs')
if ($dua -notmatch 'FrozenVersion = "158\.0\.0\.0"') { $errors += 'DesktopUserAgent has no frozen 158.0.0.0 fallback version.' }
if ($dua -notmatch 'Mozilla/5\.0 \(Windows NT 10\.0; Win64; x64\) AppleWebKit/537\.36 \(KHTML, like Gecko\) Chrome/"') { $errors += 'DesktopUserAgent.BuildUserAgent is not the standard desktop Edge UA form.' }
if ($dua -notmatch 'Safari/537\.36 Edg/" \+ v') { $errors += 'DesktopUserAgent.BuildUserAgent does not end with the matching Edg/<version> part.' }
if ($text -notmatch 'Settings\.UserAgent = ResolveDesktopEdgeUserAgent\(\)') { $errors += 'BrowserWindow never assigns the desktop UA to CoreWebView2.Settings.UserAgent.' }
$uaCalls = ([regex]::Matches($text, 'ApplyDesktopUserAgent\(wv\)')).Count
if ($uaCalls -lt 3) { $errors += "ApplyDesktopUserAgent called only $uaCalls time(s) — expected 3 (new tab, proxy-fallback recreate, lazy init)." }

if ($joined -notmatch 'NormalizeProxyArg') {
  $errors += 'ProxyService.NormalizeProxyArg is not referenced anywhere.'
}

if ($errors.Count -gt 0) {
  Write-Host 'check-webview2 FAILED:'
  $errors | ForEach-Object { Write-Host "  ERROR: $_" }
  exit 1
}
Write-Host 'check-webview2 OK: all WebView2 call sites guarded; proxy flag clean; desktop Edge UA dynamic (runtime/Edge/frozen).'
exit 0
