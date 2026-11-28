# Updater threading audit (v0.15 Task 6, part of the local-first gate).
# Catches the v0.14 updater crash at build time instead of on the user's PC.
#
# Verified cause (0.14 tree, Shoaib's Logs screenshot):
#   "Update: download failed for v0.14 — NotSupportedException: This type
#   of CollectionView does not support changes to its SourceCollection
#   from a thread different from the Dispatcher thread."
#   - UpdateService.DownloadUpdateAsync awaits EVERYTHING with
#     ConfigureAwait(false), so after the first await it runs on a
#     thread-pool thread — and every log callback (log?.Invoke, e.g.
#     "Update: download writing to ...", "Update: download complete ...",
#     the proxy-fallback line, the hash lines) fires on that pool thread.
#   - MainWindow forwards those lines to LogService.Log, which did a
#     bare Entries.Add on an ObservableCollection bound to the UI
#     (LogsList + DashLogsList ItemsSource) — WPF throws
#     NotSupportedException the moment a background thread mutates it.
#   - The Logs line Shoaib saw was only the messenger: it was logged
#     from UpdateWindow's catch, which runs on the UI thread (its await
#     has no ConfigureAwait), so THAT Add succeeded — the crash had
#     already happened inside the download, on the first
#     background-thread log call.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. LogService captures the UI Dispatcher once (Application.Current
#     ?.Dispatcher, in the constructor — LogService is built on the UI
#     thread) and marshals through a helper using CheckAccess +
#     BeginInvoke. BeginInvoke, not Invoke: a blocking Invoke from a
#     pool thread could deadlock against a UI thread waiting on the
#     download; BeginInvoke never blocks the caller.
#  2. Log() AND LoadRecent() route EVERY Entries mutation through that
#     helper — no bare Entries.Add / Entries.Clear in either method.
#     The SQLite write stays on the calling thread (InsertLog opens its
#     own connection per call); only the UI-bound collection moves.
#  3. UpdateService stays UI-free and thread-agnostic: no Dispatcher /
#     ObservableCollection / Entries in it, and no Application.Current
#     .Dispatcher (plain Application.Current.Shutdown() in
#     LaunchInstallerAndExit is the intended shutdown call, not a
#     marshal — it is allowed), and its download awaits keep
#     ConfigureAwait(false) — the fix is at the UI boundary (LogService),
#     NOT by capturing the UI context in the service (that would deadlock
#     a modal ShowDialog caller). The threading contract is documented
#     on DownloadUpdateAsync.
#  4. UpdateWindow progress is a Progress<T> built on the UI thread
#     (captures the UI SynchronizationContext, so its handler runs
#     there even though the service reports from a pool thread) and is
#     passed as the `progress` argument to DownloadUpdateAsync — never
#     a raw Action callback touching DownloadBar from the pool thread.
#  5. No direct Entries mutation anywhere outside LogService.cs — every
#     other writer in the app must go through LogService.Log /
#     LoadRecent (MainWindow's updater log delegate does).
#  6. The failure path still logs through _log (the visible "download
#     failed for v..." entry is the user's only record of a failed
#     update) — it must not be dropped while fixing the crash.
# Negative test: run with -Negative to verify the script FAILS on the
# old (v0.14) patterns — LogService with the Dispatcher marshal stripped
# (bare Entries.Add from a background thread) and UpdateWindow with the
# Progress<T> replaced by a raw Action callback.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$logPath = Join-Path $src 'Services/LogService.cs'
$updPath = Join-Path $src 'Services/UpdateService.cs'
$uwPath = Join-Path $src 'Views/UpdateWindow.xaml.cs'
$mainPath = Join-Path $src 'MainWindow.xaml.cs'
foreach ($p in $logPath, $updPath, $uwPath, $mainPath) {
  if (-not (Test-Path $p)) { Write-Host "check-updater-threading FAILED:"; Write-Host "  - missing file: $p"; exit 1 }
}
$log = Get-Content -Raw $logPath
$upd = Get-Content -Raw $updPath
$uw = Get-Content -Raw $uwPath
$main = Get-Content -Raw $mainPath

if ($Negative) {
  # Simulate the v0.14 bug: Log() does a bare Entries.Add (no Dispatcher
  # marshal) and the Dispatcher capture is gone.
  $log = $log.Replace('MarshalToUi(() => Entries.Add(entry));', 'Entries.Add(entry);')
  $log = $log.Replace('_dispatcher = Application.Current?.Dispatcher;', '// no dispatcher captured (v0.14 bug)')
  # Simulate the would-be progress crash: Progress<T> replaced by a raw
  # Action callback that would run on the download's pool thread.
  $uw = $uw.Replace('var progress = new Progress<DownloadProgress>(p =>', 'Action<DownloadProgress> progress = p =>')
}

# 1. Dispatcher captured once + CheckAccess + BeginInvoke marshal helper.
if ($log -notmatch 'Application\.Current\?\.Dispatcher') { $errors += "LogService: UI Dispatcher is not captured (Application.Current?.Dispatcher missing) — background log calls have nowhere to marshal to" }
if ($log -notmatch 'private readonly Dispatcher\? _dispatcher') { $errors += "LogService: _dispatcher field missing (Dispatcher must be captured once in the constructor)" }
if ($log -notmatch 'MarshalToUi') { $errors += "LogService: MarshalToUi helper missing (every Entries mutation must go through it)" }
if ($log -notmatch '_dispatcher\.CheckAccess\(\)') { $errors += "LogService: MarshalToUi does not CheckAccess (UI-thread calls must run inline)" }
if ($log -notmatch '_dispatcher\.BeginInvoke\(') { $errors += "LogService: MarshalToUi does not BeginInvoke (background calls must be queued async, never a blocking Invoke)" }
if ($log -match '_dispatcher\.Invoke\(') { $errors += "LogService: blocking Dispatcher.Invoke found — use BeginInvoke, or a pool thread can deadlock against a UI thread waiting on the download" }

# 2. Log() and LoadRecent() route every Entries mutation via MarshalToUi.
$logMethod = [regex]::Match($log, '(?s)public void Log\(string category, string message\)\s*\{(.*?)\n    \}').Groups[1].Value
if ([string]::IsNullOrEmpty($logMethod)) { $errors += "LogService: Log(category, message) method not found" }
else {
  if ($logMethod -notmatch 'MarshalToUi') { $errors += "LogService.Log: Entries mutation is not routed through MarshalToUi (v0.14 crash: bare Entries.Add from a background thread)" }
  if ($logMethod -match '(?m)^\s*Entries\.Add\(') { $errors += "LogService.Log: bare Entries.Add statement found (must be inside MarshalToUi)" }
}
$loadMethod = [regex]::Match($log, '(?s)public void LoadRecent\(int days = 30\)\s*\{(.*?)\n    \}').Groups[1].Value
if ([string]::IsNullOrEmpty($loadMethod)) { $errors += "LogService: LoadRecent method not found" }
else {
  if ($loadMethod -notmatch 'MarshalToUi') { $errors += "LogService.LoadRecent: Clear/Add are not routed through MarshalToUi (a background caller would touch the UI-bound collection)" }
  $marshalIdx = $loadMethod.IndexOf('MarshalToUi')
  $clearIdx = $loadMethod.IndexOf('Entries.Clear()')
  if ($clearIdx -ge 0 -and ($marshalIdx -lt 0 -or $clearIdx -lt $marshalIdx)) { $errors += "LogService.LoadRecent: Entries.Clear runs before (outside) MarshalToUi" }
}

# 3. UpdateService stays UI-free + keeps ConfigureAwait(false) + documents the contract.
# (Code lines only: the threading-contract comment itself names the UI
# types it warns against, so comment lines are stripped first.)
$updCode = ($upd -split "`n" | Where-Object { $_.TrimStart() -notmatch '^//' }) -join "`n"
if ($updCode -match 'Application\.Current\.Dispatcher|Dispatcher|ObservableCollection|Entries\.') { $errors += "UpdateService: service references UI types (Dispatcher/ObservableCollection/Entries) — marshalling belongs in LogService, the service must stay thread-agnostic" }
if ($upd -notmatch 'ConfigureAwait\(false\)') { $errors += "UpdateService: ConfigureAwait(false) missing from the download path (the service must not capture the UI context)" }
if ($upd -notmatch 'THREADING CONTRACT') { $errors += "UpdateService: threading contract comment missing on DownloadUpdateAsync (log/progress callbacks fire on a thread-pool thread — callers must marshal)" }
if ($upd -notmatch 'Progress(&lt;|<)T(&gt;|>)') { $errors += "UpdateService: threading contract does not name Progress<T> as the progress marshaller" }

# 4. UpdateWindow progress is Progress<T> (UI-context capture), passed to the download.
if ($uw -notmatch 'new Progress<DownloadProgress>\(p =>') { $errors += "UpdateWindow: progress is not a Progress<DownloadProgress> built on the UI thread (a raw callback would touch DownloadBar from the download pool thread)" }
if ($uw -notmatch 'DownloadUpdateAsync\(_info, progress,') { $errors += "UpdateWindow: the Progress<T> instance is not passed as the progress argument to DownloadUpdateAsync" }

# 5. No direct Entries mutation outside LogService.cs.
$csFiles = Get-ChildItem -Recurse -Filter '*.cs' $src | Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]' -and $_.FullName -notmatch '[\\/]bin[\\/]' }
foreach ($f in $csFiles) {
  if ($f.FullName -eq $logPath) { continue }
  $text = Get-Content -Raw $f.FullName
  if ($text -match 'Entries\.(Add|Clear|Remove)\(') { $errors += "$($f.Name): direct Entries mutation outside LogService (must go through LogService.Log / LoadRecent)" }
}

# 6. Failure path still logs through _log (the visible failure record).
if ($uw -notmatch '_log\?\.Invoke\("Update: download failed for v"') { $errors += "UpdateWindow: failure catch no longer logs 'Update: download failed for v...' via _log (the user loses the only record of a failed update)" }
if ($main -notmatch 'log: msg => _logs\.Log\("Update", msg\)') { $errors += "MainWindow: updater log delegate does not route through _logs.Log (must go through LogService, never a direct collection write)" }

if ($errors.Count -gt 0) {
  Write-Host "check-updater-threading FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-updater-threading OK (LogService marshals every Entries mutation to the Dispatcher via BeginInvoke; UpdateService stays UI-free with ConfigureAwait(false) + documented contract; UpdateWindow progress is Progress<T> on the UI thread; no direct Entries mutation outside LogService; failure path still logs)."
