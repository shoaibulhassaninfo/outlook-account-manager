# Bulk-retry gate (v0.16 Task 6).
# A FAILED bulk-queue entry gets a Retry button: pressing it re-runs
# creation with the SAME saved details (name, username, password,
# DOB, IP mode, recovery email) through the SAME StartBulkEntry flow
# — no re-typing, no second creation path. While a batch is still
# running the entry just goes back to Pending for the next Start;
# otherwise it retries at once in its own window. The failure reason
# is recorded on the entry and logged again at retry time, so the
# status clears but the history does not. This is a WHOLE-ENTRY
# re-attempt — NOT the username-taken variant retry INSIDE one
# attempt (0.12/0.15 rules), which must never be mixed in.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. BulkEntry carries the failure reason (FailureReason string
#     property with PropertyChanged) + IsFailed (Status == "Failed"),
#     and the Status setter notifies IsFailed.
#  2. XAML: the queue row has a Retry button (Click
#     BulkRetryBtn_Click, Tag={Binding}, GeoRefresh Path from the
#     Task 1 library, Bulk_Retry text, Bulk_RetryTip tooltip) that is
#     Visible ONLY on Failed and Blocked rows. v0.43: the visibility
#     lives in the shared QueueRetryButton style (App.xaml, BasedOn
#     SmallSecondaryButton) — default Collapsed, one DataTrigger
#     Status == "Failed" -> Visible AND one Status == "Blocked" ->
#     Visible, no other status shows it. The button itself only
#     carries Style="{StaticResource QueueRetryButton}".
#     (v0.27 Item 3e: a Blocked row retries with a rotated IP +
#     fresh profile, never the same proxy/profile the block was
#     seen on — the button must be there for it too.)
#  3. Retry guard: RetryBulkEntryAsync returns at once unless the
#     entry is retriable (Failed or Blocked — IsRetriable; a stale
#     click never restarts a live/finished entry).
#  4. Failure reason survives the retry IN THE LOG: the retry log
#     line names the previous failure BEFORE FailureReason is cleared
#     and the status goes back to Pending.
#  5. Retry reuses the one creation path: RetryBulkEntryAsync calls
#     StartBulkEntry(entry, resolved, true, retryIpMode) and builds NO
#     BrowserFillData, calls NO StartSignupAsync, and reads NO bulk
#     form field (no re-typed details, no second path). A plain
#     Failed retry passes retryIpMode = null (same IP as before);
#     a Blocked retry passes the rotated mode (Custom -> System).
#  6. Batch running -> Pending only: the _bulkRunning branch sets
#     the queued status text (Bulk_RetryQueuedFmt) and returns BEFORE
#     any StartBulkEntry call.
#  7. Every failure site records its reason: all 7 bulk failure
#     sites go through FailBulkEntry(entry, reason) and all 3 bulk
#     BLOCK sites go through BlockBulkEntry(entry, reason) (v0.27
#     Item 3e — a Microsoft block is a "Blocked" row, never a
#     generic "Failed"); the ONLY direct 'entry.Status = "Failed"'
#     left is inside FailBulkEntry, and the ONLY direct
#     'entry.Status = "Blocked"' is inside BlockBulkEntry.
#  8. 2FA parity: StartBulkEntry still queues 2FA per finished entry
#     (Task 5 flow) and RetryBulkEntryAsync contains NO
#     QueueTwoFactorSetup of its own (no parallel 2FA path).
#  9. Taken-retry separation: RetryBulkEntryAsync contains no
#     username-variant machinery (MakeVariant / TryUsernameVariant /
#     ApplyAcceptedUsername) — whole-entry retry only.
# 10. The 4 new keys exist in all 4 languages.
# Negative test: run with -Negative to verify the script FAILS on
# the pre-Task-6 pattern (no Retry button, no FailBulkEntry helper,
# no previous-failure log line, no StartBulkEntry call in retry).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$appx = Get-Content -Raw (Join-Path $src 'App.xaml')

if ($Negative) {
  # Simulate the pre-Task-6 pattern: no Retry button, no helper, no
  # previous-failure log line, no StartBulkEntry call from retry.
  $xaml = $xaml.Replace('Click="BulkRetryBtn_Click"', 'XXXNoRetryXXX')
  $mwcs = $mwcs.Replace('private void FailBulkEntry', 'XXXNoHelperXXX')
  $mwcs = $mwcs.Replace('(previous failure: ', '(XXXNoReasonXXX ')
  $mwcs = $mwcs.Replace('await StartBulkEntry(entry, resolved, true, retryIpMode);', '// no retry start')
}

# BulkEntry lives inside MainWindow.xaml.cs — slice it out.
$bulkEntry = $mwcs.Substring($mwcs.IndexOf('private sealed class BulkEntry'))
$bulkEntry = $bulkEntry.Substring(0, $bulkEntry.IndexOf("`n    }"))

# Retry method slice (handler + RetryBulkEntryAsync).
$retry = $mwcs.Substring($mwcs.IndexOf('private async void BulkRetryBtn_Click'))
$retry = $retry.Substring(0, $retry.IndexOf("`n    private async Task StartBulkEntry"))

# 1. BulkEntry: FailureReason + IsFailed + Status notifies IsFailed.
if ($bulkEntry -notmatch 'public string FailureReason') {
  $errors += "MainWindow.xaml.cs : BulkEntry.FailureReason property missing (the WHY of the failure, kept for the retry log line)"
}
if ($bulkEntry -notmatch 'PropertyChanged\?\.Invoke\(this, new PropertyChangedEventArgs\(nameof\(FailureReason\)\)\);') {
  $errors += "MainWindow.xaml.cs : BulkEntry.FailureReason setter must raise PropertyChanged"
}
if ($bulkEntry -notmatch 'public bool IsFailed => Status == "Failed";') {
  $errors += "MainWindow.xaml.cs : BulkEntry.IsFailed (Status == ""Failed"") missing"
}
$statusSetter = $bulkEntry.Substring($bulkEntry.IndexOf('public string Status'))
$statusSetter = $statusSetter.Substring(0, $statusSetter.IndexOf("`n        }"))
if ($statusSetter -notmatch 'nameof\(IsFailed\)') {
  $errors += "MainWindow.xaml.cs : BulkEntry.Status setter must notify IsFailed (the retry guard / visibility depends on it)"
}

# 2. XAML Retry button — Failed AND Blocked rows only (v0.27 Item 3e).
$queue = $xaml.Substring($xaml.IndexOf('x:Name="BulkQueueList"'))
$queue = $queue.Substring(0, $queue.IndexOf('</ListBox>'))
if ($queue -notmatch 'Click="BulkRetryBtn_Click"') {
  $errors += "MainWindow.xaml : Retry button (Click=""BulkRetryBtn_Click"") missing from the bulk queue template"
}
$btnStart = $queue.IndexOf('<!-- v0.16 (Task 6): Retry')
if ($btnStart -lt 0) {
  $errors += "MainWindow.xaml : Retry button block (v0.16 Task 6 comment) missing from the bulk queue template"
} else {
  $btn = $queue.Substring($btnStart)
  $btn = $btn.Substring(0, $btn.IndexOf('</Button>'))
  if ($btn -notmatch 'Tag="\{Binding\}"') {
    $errors += "MainWindow.xaml : Retry button must carry Tag=""{Binding}"" (the clicked entry)"
  }
  if ($btn -notmatch 'Data="\{StaticResource GeoRefresh\}"') {
    $errors += "MainWindow.xaml : Retry button icon must be GeoRefresh from the Task 1 geometry library"
  }
  if ($btn -notmatch 'Text="\{DynamicResource Bulk_Retry\}"') {
    $errors += "MainWindow.xaml : Retry button text must be the i18n Bulk_Retry key (never hardcoded)"
  }
  if ($btn -notmatch 'ToolTip="\{DynamicResource Bulk_RetryTip\}"') {
    $errors += "MainWindow.xaml : Retry button tooltip must be the i18n Bulk_RetryTip key"
  }
  if ($btn -notmatch 'Style="\{StaticResource QueueRetryButton\}"') {
    $errors += "MainWindow.xaml : Retry button must use Style=""{StaticResource QueueRetryButton}"" (shared style, v0.43 — no inline style)"
  }
  # v0.43: visibility lives in the shared QueueRetryButton style
  # (App.xaml), not inline on the button.
  $styleStart = $appx.IndexOf('x:Key="QueueRetryButton"')
  if ($styleStart -lt 0) {
    $errors += 'App.xaml : shared QueueRetryButton style missing (v0.43 — the bulk Retry button uses it)'
  } else {
    $style = $appx.Substring($styleStart, [Math]::Min(600, $appx.Length - $styleStart))
    if ($style -notmatch '<Setter Property="Visibility" Value="Collapsed"/>') {
      $errors += "App.xaml : QueueRetryButton must default to Collapsed (hidden on Pending/Creating/Waiting/Done rows)"
    }
    if ($style -notmatch '<DataTrigger Binding="\{Binding Status\}" Value="Failed"><Setter Property="Visibility" Value="Visible"/></DataTrigger>') {
      $errors += "App.xaml : QueueRetryButton must become Visible on a Status == ""Failed"" DataTrigger"
    }
    if ($style -notmatch '<DataTrigger Binding="\{Binding Status\}" Value="Blocked"><Setter Property="Visibility" Value="Visible"/></DataTrigger>') {
      $errors += "App.xaml : QueueRetryButton must become Visible on a Status == ""Blocked"" DataTrigger (v0.27 Item 3e — a blocked row retries with a rotated IP + fresh profile)"
    }
    $visibleTriggers = ([regex]::Matches($style, 'Value="Visible"')).Count
    if ($visibleTriggers -ne 2) {
      $errors += "App.xaml : QueueRetryButton must have exactly TWO Visible triggers (Failed + Blocked) — found $visibleTriggers"
    }
  }
}

# 3. Retry guard — Failed or Blocked rows only (IsRetriable, v0.27 Item 3e).
if ($retry -notmatch 'private async void BulkRetryBtn_Click') {
  $errors += "MainWindow.xaml.cs : BulkRetryBtn_Click handler missing"
}
if ($retry -notmatch 'if \(!entry\.IsRetriable\) return;') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must guard on 'if (!entry.IsRetriable) return;' (Failed or Blocked only — a stale click must never restart a live/finished entry)"
}

# 4. Failure reason survives the retry IN THE LOG (read before clear).
$logAt = $retry.IndexOf('previous failure: ')
$clearAt = $retry.IndexOf('entry.FailureReason = "";')
$pendingAt = $retry.IndexOf('entry.Status = "Pending";')
if ($logAt -lt 0 -or $retry -notmatch 'Bulk queue: retrying " \+ entry\.Email \+ " with the same details') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must log the retry with the entry's saved details (""Bulk queue: retrying <email> with the same details"")"
}
if ($logAt -lt 0 -or $clearAt -lt 0 -or $logAt -gt $clearAt) {
  $errors += "MainWindow.xaml.cs : the retry log line must name the previous failure BEFORE FailureReason is cleared (status clears, history does not)"
}
if ($clearAt -lt 0 -or $pendingAt -lt 0 -or $clearAt -gt $pendingAt) {
  $errors += "MainWindow.xaml.cs : retry must clear FailureReason and set the entry back to Pending"
}

# 5. Retry reuses the ONE creation path (no second path, no re-typing).
# v0.27 Item 3e: the call carries the rotated IP mode (null for a plain
# Failed retry = same IP as before; "System" for a Blocked Custom retry).
if ($retry -notmatch 'await StartBulkEntry\(entry, resolved, true, retryIpMode\);') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must call StartBulkEntry(entry, resolved, true, retryIpMode) — the same flow as a fresh batch entry, with the rotated IP mode for a blocked retry"
}
if ($retry -match 'new BrowserFillData') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must NOT build its own BrowserFillData (StartBulkEntry builds it from the saved entry)"
}
if ($retry -match 'StartSignupAsync\(') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must NOT call StartSignupAsync directly (only via StartBulkEntry)"
}
if ($retry -match 'Bulk(FirstName|LastName|Username|Password|Dob|Recovery|CountryCombo|BrowserCombo|IpModeCombo)') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must NOT read bulk form fields (same details come from the saved entry, nothing is re-typed)"
}

# 6. Batch running -> Pending only (queued for the next Start).
$queuedAt = $retry.IndexOf('Bulk_RetryQueuedFmt')
$startAt = $retry.IndexOf('await StartBulkEntry(entry, resolved, true, retryIpMode);')
if ($retry -notmatch 'if \(_bulkRunning\)') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must branch on _bulkRunning (batch running = queue for the next Start)"
}
if ($queuedAt -lt 0 -or $startAt -lt 0 -or $queuedAt -gt $startAt) {
  $errors += "MainWindow.xaml.cs : the _bulkRunning branch must set Bulk_RetryQueuedFmt and return BEFORE any StartBulkEntry call"
}
$runningBranch = $retry.Substring($retry.IndexOf('if (_bulkRunning)'))
$runningBranch = $runningBranch.Substring(0, $runningBranch.IndexOf("`n        }"))
if ($runningBranch -notmatch 'return;') {
  $errors += "MainWindow.xaml.cs : the _bulkRunning branch must return without starting a window (no refill mid-batch)"
}
if ($retry -notmatch 'var resolved = await ResolveProxyArgAsync\(retryIpMode \?\? entry\.IpMode\);') {
  $errors += "MainWindow.xaml.cs : the immediate retry must resolve the proxy fresh from the rotated mode, or the entry's own IP mode when there is no rotation (ResolveProxyArgAsync(retryIpMode ?? entry.IpMode))"
}

# 7. Every failure site records its reason via FailBulkEntry;
# every BLOCK site records via BlockBulkEntry (v0.27 Item 3e).
if ($mwcs -notmatch 'private void FailBulkEntry\(BulkEntry entry, string reason\)') {
  $errors += "MainWindow.xaml.cs : FailBulkEntry(BulkEntry entry, string reason) helper missing"
}
$failCalls = ([regex]::Matches($mwcs, 'FailBulkEntry\(entry,')).Count
if ($failCalls -lt 7) {
  $errors += "MainWindow.xaml.cs : all 7 bulk failure sites must go through FailBulkEntry(entry, reason) — found $failCalls"
}
if ($mwcs -notmatch 'private void BlockBulkEntry\(BulkEntry entry, string reason\)') {
  $errors += "MainWindow.xaml.cs : BlockBulkEntry(BulkEntry entry, string reason) helper missing (v0.27 Item 3e — a Microsoft block is a ""Blocked"" row, never a generic ""Failed"")"
}
$blockCalls = ([regex]::Matches($mwcs, 'BlockBulkEntry\(entry,')).Count
if ($blockCalls -ne 3) {
  $errors += "MainWindow.xaml.cs : all 3 bulk block sites (built-in window, CDP, extension poll) must go through BlockBulkEntry(entry, reason) — found $blockCalls"
}
$directFailed = ([regex]::Matches($mwcs, 'entry\.Status = "Failed";')).Count
if ($directFailed -ne 1) {
  $errors += "MainWindow.xaml.cs : exactly ONE direct 'entry.Status = ""Failed""' may remain (inside FailBulkEntry itself) — found $directFailed"
}
$directBlocked = ([regex]::Matches($mwcs, 'entry\.Status = "Blocked";')).Count
if ($directBlocked -ne 1) {
  $errors += "MainWindow.xaml.cs : exactly ONE direct 'entry.Status = ""Blocked""' may remain (inside BlockBulkEntry itself) — found $directBlocked"
}

# 8. 2FA parity — same Task 5 flow, no parallel path in retry.
# v0.55 Item 1: the site goes through MaybeQueueTwoFactorAfterCreation
# (Auto queues, Manual logs) with the same Done + SetupTwoFactor gate.
if ($mwcs -notmatch 'MaybeQueueTwoFactorAfterCreation\(entry\.Email, entry\.Status == "Done" && entry\.SetupTwoFactor\);') {
  $errors += "MainWindow.xaml.cs : StartBulkEntry must still queue 2FA per finished entry (Task 5 parity — retry included, via the same flow)"
}
if ($retry -match 'QueueTwoFactorSetup') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must NOT queue 2FA itself (it comes via StartBulkEntry's FillFinished handler, like every batch entry)"
}

# 9. Taken-retry separation — no username-variant machinery here.
if ($retry -match 'MakeVariant|TryUsernameVariant|ApplyAcceptedUsername') {
  $errors += "MainWindow.xaml.cs : RetryBulkEntryAsync must NOT contain username-variant (taken-retry) machinery — whole-entry retry only, the two retries are different things"
}

# 10. The 4 new keys exist in all 4 languages.
$keys = @('Bulk_Retry', 'Bulk_RetryQueuedFmt', 'Bulk_RetryTip', 'Bulk_RetryingFmt')
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in $keys) {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-bulk-retry NEGATIVE TEST FAILED: script passed on the pre-Task-6 pattern'; exit 1 }
  Write-Host "check-bulk-retry negative test OK (script correctly fails on the pre-Task-6 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-bulk-retry FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-bulk-retry OK (Retry button Failed+Blocked-rows-only with GeoRefresh, IsRetriable guard + Pending reset, previous failure logged before clearing, same StartBulkEntry flow + rotated IP mode, batch-running queues for next Start, all 7 failure sites record a reason + all 3 block sites via BlockBulkEntry, 2FA parity via the same flow, no taken-variant machinery, 4 keys x 4 languages)."
