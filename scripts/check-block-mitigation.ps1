# Block-mitigation gate (v0.27 Items 3, 3-ext, 4, 5).
# Microsoft blocks signups — the app lowers the ratio with LEGIT
# mitigations only (no fingerprint spoofing / detection evasion, ever):
# pacing, fresh profiles, per-account IP rotation, a flagged-proxy
# warning, saved proxy credentials reaching the browser, and a VPN
# tip/pop-up. A block is its own status ("Blocked", never a generic
# "Failed") and a blocked row never retries on the same IP/profile.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Firefox-first creation order: RecommendedCreateBrowser returns
#     Firefox when installed, then Edge, then Chrome, then BuiltIn.
#  2. Blocked status: BlockBulkEntry(entry, reason) sets
#     Status = "Blocked" (+ _bulkHadBlock + ledger record), and the
#     XAML queue pill shows Blocked in red with the Bulk_Blocked text.
#     The ONLY direct 'entry.Status = "Blocked"' is inside that helper.
#  3. No-same-IP retry: a Blocked retry rotates the IP (Custom ->
#     System; Free -> a fresh free proxy; System -> System) and runs
#     on a FRESH profile (UseFreshProfile, consumed once by
#     StartBulkEntry; ProfileDirForFresh in BrowserService; the fresh
#     dir applies to BuiltIn + CDP only — the extension path keeps
#     its persistent profile, the extension lives in it).
#  4. Block ledger: ProxyService carries RecordProxyBlock /
#     IsProxyFlagged / ProxyBlockCount / BlockLedgerKey (scheme +
#     userinfo stripped, "host:port" only — never credentials), the
#     ledger file lives under %LocalAppData%\OutlookAccountManager,
#     and all 5 block sites record (3 bulk via BlockBulkEntry, 2
#     single-create via RecordProxyBlock).
#  5. Batch pacing: CreationGapSeconds (default 30) in AppSettings;
#     FinishBulk sets _bulkNextStartAt (doubled after a block) and
#     BulkStartBtn_Click waits it out with Bulk_NextBatchWaitFmt.
#  6. Flagged-proxy warning: resolving a Custom proxy that is in the
#     ledger logs the Roman Urdu warning and shows Msg_ProxyFlagged
#     once per session (_proxyFlaggedWarned) — the setting is NOT
#     changed, only warned.
#  7. Proxy auth, all three routes: built-in WebView2 answers
#     BasicAuthenticationRequested with the saved credentials (and
#     shows Bw_ProxyAuthMissing when none are saved); the CDP launch
#     call site passes proxy.User/proxy.Pass; the extension answers
#     webRequest.onAuthRequired (asyncBlocking, isProxy ONLY — a
#     website's own login is never answered with the proxy password)
#     via the native host's getProxyCredentials round-trip (10 s
#     timeout, {cancel:false} fallback, loop guard); both manifests
#     carry "webRequest" + "webRequestAuthProvider". Credentials are
#     NEVER logged: CdpBrowserService redacts them, background.js
#     never logs username/password, the native host never logs them.
#  8. Block VPN pop-up (Item 5): ShowBlockedVpnPopup is called from
#     all 5 block sites, carries the custom labels Btn_BlockedVpnOk /
#     Btn_BlockedVpnLater, names the source via BlockSourceLabel
#     (Apni Proxy / Free IP / System IP — NEVER the raw host:port),
#     and is throttled (30 minutes) so one block event = one pop-up.
#  9. VPN tip frequency (Item 5): LastVpnTipShownDate in AppSettings;
#     MaybeShowDailyVpnTip shows at most once a day (same-day
#     relaunch suppressed, stamp + Save) and is hooked in the
#     already-activated branch of EnsureLicensedAsync;
#     ShowVpnTipAfterActivation shows once right after activation
#     (and stamps today) and is hooked in the dialog-success branch.
# 10. Default language English: AppSettings.Language defaults to
#     "English"; LanguageService maps anything unknown to "en" and
#     falls back to English on a missing dictionary; App.xaml merges
#     Strings.en.xaml by default; NOTHING reads the OS language
#     (no CurrentUICulture/CurrentCulture assignment to Language).
# 11. Pop-up copy, recommendation FIRST (Shoaib 2026-11-30): in all
#     4 languages Title_BlockedVpn, Msg_BlockedVpnFmt and Msg_VpnTip
#     START with the VPN recommendation, and both messages still
#     carry the no-guarantee line (suggestion only, never a promise
#     that blocks stop).
# 12. The 15 new keys exist in all 4 languages (parity: identical
#     key sets).
# Negative test: run with -Negative to verify the script FAILS when
# the Blocked status, the VPN pop-up call, the tip stamp, or the
# English default are removed.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$proxySvc = Get-Content -Raw (Join-Path $src 'Services/ProxyService.cs')
$browserSvc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$langSvc = Get-Content -Raw (Join-Path $src 'Services/LanguageService.cs')
$appxaml = Get-Content -Raw (Join-Path $src 'App.xaml')
$bgjs = Get-Content -Raw (Join-Path $Root 'extension/background.js')
$hostcs = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')
$manifest = Get-Content -Raw (Join-Path $Root 'extension/manifest.json')
$manifestFf = Get-Content -Raw (Join-Path $Root 'extension/manifest.firefox.json')

if ($Negative) {
  # Simulate the pre-0.27 pattern: no Blocked status, no VPN pop-up,
  # no tip stamp, no English default.
  $mwcs = $mwcs.Replace('private void BlockBulkEntry', 'XXXNoBlockHelperXXX')
  $mwcs = $mwcs.Replace('ShowBlockedVpnPopup(entry.IpMode);', '// no popup')
  $mwcs = $mwcs.Replace('ShowBlockedVpnPopup(ipModeOverride);', '// no popup')
  $models = $models.Replace('public DateTime LastVpnTipShownDate', 'XXXNoTipStampXXX')
  $models = $models.Replace('public string Language { get; set; } = "English";', 'public string Language { get; set; } = "Roman Urdu";')
}

# 1. Firefox-first creation order.
$rec = $mwcs.Substring($mwcs.IndexOf('private string RecommendedCreateBrowser()'))
$rec = $rec.Substring(0, $rec.IndexOf("`n    }"))
$ffAt = $rec.IndexOf('if (kinds.Contains("Firefox")) return "Firefox";')
$edgeAt = $rec.IndexOf('if (kinds.Contains("Edge")) return "Edge";')
$chromeAt = $rec.IndexOf('if (kinds.Contains("Chrome")) return "Chrome";')
if ($ffAt -lt 0 -or $edgeAt -lt 0 -or $chromeAt -lt 0 -or -not ($ffAt -lt $edgeAt -and $edgeAt -lt $chromeAt)) {
  $errors += "MainWindow.xaml.cs : RecommendedCreateBrowser must return Firefox first, then Edge, then Chrome (Firefox-first order — his own test: Firefox blocks least)"
}
if ($rec -notmatch 'return "BuiltIn";') {
  $errors += "MainWindow.xaml.cs : RecommendedCreateBrowser must fall back to BuiltIn when no installed browser is found"
}

# 2. Blocked status — helper + pill.
if ($mwcs -notmatch 'private void BlockBulkEntry\(BulkEntry entry, string reason\)') {
  $errors += "MainWindow.xaml.cs : BlockBulkEntry(BulkEntry entry, string reason) helper missing"
}
if ($mwcs -notmatch 'entry\.Status = "Blocked";') {
  $errors += "MainWindow.xaml.cs : BlockBulkEntry must set entry.Status = ""Blocked"" (a block is its own status, never a generic Failed)"
}
if ($mwcs -notmatch '_bulkHadBlock = true;') {
  $errors += "MainWindow.xaml.cs : BlockBulkEntry must set _bulkHadBlock (the batch cooldown doubles after a block)"
}
$directBlocked = ([regex]::Matches($mwcs, 'entry\.Status = "Blocked";')).Count
if ($directBlocked -ne 1) {
  $errors += "MainWindow.xaml.cs : exactly ONE direct 'entry.Status = ""Blocked""' may remain (inside BlockBulkEntry itself) — found $directBlocked"
}
$queue = $xaml.Substring($xaml.IndexOf('x:Name="BulkQueueList"'))
$queue = $queue.Substring(0, $queue.IndexOf('</ListBox>'))
if ($queue -notmatch '<DataTrigger Binding="\{Binding Status\}" Value="Blocked"><Setter Property="Background" Value="\{DynamicResource PillRedBgBrush\}"/></DataTrigger>') {
  $errors += "MainWindow.xaml : the queue pill must show Blocked on the red background (PillRedBgBrush)"
}
if ($queue -notmatch '<DataTrigger Binding="\{Binding Status\}" Value="Blocked"><Setter Property="Foreground" Value="\{DynamicResource PillRedFgBrush\}"/><Setter Property="Text" Value="\{DynamicResource Bulk_Blocked\}"/></DataTrigger>') {
  $errors += "MainWindow.xaml : the queue pill must show Blocked with the i18n Bulk_Blocked text in red"
}

# 3. No-same-IP retry — rotation + fresh profile.
if ($mwcs -notmatch 'public bool IsRetriable => Status is "Failed" or "Blocked";') {
  $errors += "MainWindow.xaml.cs : BulkEntry.IsRetriable (Failed or Blocked) missing"
}
if ($mwcs -notmatch 'public bool UseFreshProfile \{ get; set; \}') {
  $errors += "MainWindow.xaml.cs : BulkEntry.UseFreshProfile missing (a blocked retry runs on a fresh profile)"
}
if ($mwcs -notmatch 'public string RetryIpMode \{ get; set; \} = "";') {
  $errors += "MainWindow.xaml.cs : BulkEntry.RetryIpMode missing (a queued blocked retry must keep its rotated IP mode until the next Start)"
}
if ($mwcs -notmatch 'retryIpMode = effective == ProxyModes\.Custom \? ProxyModes\.System : effective;') {
  $errors += "MainWindow.xaml.cs : a blocked retry must rotate Custom -> System IP (never retry on the proxy the block was seen on)"
}
if ($mwcs -notmatch 'entry\.UseFreshProfile = true;') {
  $errors += "MainWindow.xaml.cs : a blocked retry must set UseFreshProfile (never reuse the profile the block was seen on)"
}
if ($browserSvc -notmatch 'public string ProfileDirForFresh\(Account a\)') {
  $errors += "Services/BrowserService.cs : ProfileDirForFresh(Account) missing (fresh per-retry profile dir)"
}
if ($mwcs -notmatch 'freshProfile \? _browsers\.ProfileDirForFresh\(a\) : _browsers\.ProfileDirFor\(a\)') {
  $errors += "MainWindow.xaml.cs : OpenAccountAsync must use ProfileDirForFresh when freshProfile is set (BuiltIn + CDP branches)"
}
if ($mwcs -notmatch 'bool freshProfile = false') {
  $errors += "MainWindow.xaml.cs : OpenAccountAsync/StartSignupAsync must carry the freshProfile flag (default false — the extension path never sees it)"
}

# 4. Block ledger.
foreach ($m in 'public static void RecordProxyBlock', 'public static bool IsProxyFlagged',
           'public static int ProxyBlockCount', 'public static string BlockLedgerKey') {
  if ($proxySvc -notmatch [regex]::Escape($m)) {
    $errors += "Services/ProxyService.cs : $m missing (block ledger)"
  }
}
if ($proxySvc -notmatch 'proxy-blocks\.json') {
  $errors += "Services/ProxyService.cs : the ledger file (proxy-blocks.json) must live under %LocalAppData%\OutlookAccountManager"
}
if ($proxySvc -notmatch 'BlockLedgerKey\(string\? [a-zA-Z]+\)') {
  $errors += "Services/ProxyService.cs : BlockLedgerKey must strip scheme + userinfo (""host:port"" only — never credentials in the ledger)"
}
$ledgerCalls = ([regex]::Matches($mwcs, 'RecordProxyBlock\(')).Count
if ($ledgerCalls -lt 3) {
  $errors += "MainWindow.xaml.cs : every block must be recorded in the ledger (BlockBulkEntry + both single-create handlers) — found $ledgerCalls RecordProxyBlock call(s)"
}

# 5. Batch pacing.
if ($models -notmatch 'public int CreationGapSeconds \{ get; set; \} = 30;') {
  $errors += "Models/Models.cs : CreationGapSeconds must default to 30 seconds (Chrome pacing — bigger gap between creations)"
}
if ($mwcs -notmatch 'if \(_bulkHadBlock\) gapSeconds \*= 2;') {
  $errors += "MainWindow.xaml.cs : FinishBulk must DOUBLE the gap after a block (rate pressure, not a reason to fire again at once)"
}
if ($mwcs -notmatch '_bulkNextStartAt = gapSeconds > 0 \? DateTime\.Now\.AddSeconds\(gapSeconds\) : DateTime\.MinValue;') {
  $errors += "MainWindow.xaml.cs : FinishBulk must stamp _bulkNextStartAt from the gap"
}
if ($mwcs -notmatch 'Bulk_NextBatchWaitFmt') {
  $errors += "MainWindow.xaml.cs : BulkStartBtn_Click must show the countdown (Bulk_NextBatchWaitFmt) while waiting out the gap"
}

# 6. Flagged-proxy warning.
if ($mwcs -notmatch 'if \(ProxyService\.IsProxyFlagged\(target\)\)') {
  $errors += "MainWindow.xaml.cs : resolving a Custom proxy must check IsProxyFlagged (a flagged proxy warns, it does not silently block again)"
}
if ($mwcs -notmatch 'Msg_ProxyFlagged') {
  $errors += "MainWindow.xaml.cs : the flagged-proxy warning must use the i18n Msg_ProxyFlagged text"
}
if ($mwcs -notmatch 'private bool _proxyFlaggedWarned;') {
  $errors += "MainWindow.xaml.cs : the flagged-proxy dialog must show at most once per session (_proxyFlaggedWarned)"
}

# 7. Proxy auth, all three routes.
if ($bwcs -notmatch 'CoreWebView2\.BasicAuthenticationRequested') {
  $errors += "Views/BrowserWindow.xaml.cs : built-in WebView2 must answer BasicAuthenticationRequested with the saved proxy credentials"
}
if ($bwcs -notmatch 'e\.Response\.UserName = _proxyUser;') {
  $errors += "Views/BrowserWindow.xaml.cs : the auth handler must supply the saved username (never the browser's own dialog when credentials exist)"
}
if ($bwcs -notmatch 'Bw_ProxyAuthMissing') {
  $errors += "Views/BrowserWindow.xaml.cs : a proxy auth challenge with NO saved credentials must show the in-window Bw_ProxyAuthMissing status (why, and where to save it)"
}
if ($mwcs -notmatch 'await session\.LaunchAsync\(a\.Browser, requestedProfile, url, fill, a\.Email, proxy\.Arg, proxy\.User, proxy\.Pass\);') {
  $errors += "MainWindow.xaml.cs : the CDP launch call site must pass proxy.User/proxy.Pass (CDP Fetch auth answers the challenge — no dialog)"
}
if ($bgjs -notmatch 'chrome\.webRequest\.onAuthRequired\.addListener') {
  $errors += "extension/background.js : the extension must listen on webRequest.onAuthRequired (external Chrome/Edge/Firefox proxy auth)"
}
if ($bgjs -notmatch '\[.asyncBlocking.\]') {
  $errors += "extension/background.js : onAuthRequired must use asyncBlocking (MV3 — Chrome does NOT accept a Promise return here)"
}
if ($bgjs -notmatch 'if \(!details \|\| !details\.isProxy\)') {
  $errors += "extension/background.js : only proxy challenges (isProxy) may be answered — a website's own login is NEVER answered with the proxy password"
}
if ($bgjs -notmatch "type: 'getProxyCredentials'") {
  $errors += "extension/background.js : the auth challenge must ask the native host for the saved credentials (getProxyCredentials round-trip)"
}
if ($bgjs -notmatch "if \(msg\.type === 'proxyCredentials'\)") {
  $errors += "extension/background.js : the host's proxyCredentials reply must be handled (answer the waiting request, use once, drop)"
}
if ($hostcs -notmatch 'case "getProxyCredentials":') {
  $errors += "src/NativeHost/Program.cs : the getProxyCredentials case is missing (serve the saved proxy password from Credential Manager)"
}
if ($hostcs -notmatch 'OutlookAccountManager:Proxy:') {
  $errors += "src/NativeHost/Program.cs : getProxyCredentials must read the OutlookAccountManager:Proxy:<host>:<user> target (same shape as the app saves)"
}
if ($hostcs -notmatch 'OperatingSystem\.IsWindows\(\)') {
  $errors += "src/NativeHost/Program.cs : the credential read must be Windows-guarded (Linux dev builds have no Credential Manager)"
}
foreach ($mf in @($manifest, $manifestFf)) {
  if ($mf -notmatch '"webRequest"') { $errors += "extension manifests : the ""webRequest"" permission is missing (proxy auth needs it)" }
  if ($mf -notmatch '"webRequestAuthProvider"') { $errors += "extension manifests : the ""webRequestAuthProvider"" permission is missing (MV3 async auth — Chrome + Firefox 126+)" }
}
if ($bgjs -match 'log\([^)]*(username|password)') {
  $errors += "extension/background.js : credentials must NEVER be logged"
}
if ($hostcs -match 'WriteLine\([^)]*\b(user|pass)\b') {
  $errors += "src/NativeHost/Program.cs : credentials must NEVER be logged (no WriteLine may interpolate the user/pass locals)"
}

# 8. Block VPN pop-up.
if ($mwcs -notmatch 'private void ShowBlockedVpnPopup\(string\? ipMode\)') {
  $errors += "MainWindow.xaml.cs : ShowBlockedVpnPopup(string? ipMode) missing (block -> VPN advice pop-up)"
}
$popupCalls = ([regex]::Matches($mwcs, 'ShowBlockedVpnPopup\(')).Count
if ($popupCalls -lt 6) {
  $errors += "MainWindow.xaml.cs : ShowBlockedVpnPopup must be called from all 5 block sites (3 bulk + 2 single-create) — found $($popupCalls - 1) call site(s)"
}
if ($mwcs -notmatch 'TotalMinutes < 30') {
  $errors += "MainWindow.xaml.cs : the block pop-up must be throttled (30 minutes — one block event = one pop-up, no stack on retries)"
}
if ($mwcs -notmatch 'VpnTipWindow\.ShowBlocked\(.*?okText: L\.T\("Btn_BlockedVpnOk"\), laterText: L\.T\("Btn_BlockedVpnLater"\)') {
  $errors += "MainWindow.xaml.cs : the block pop-up must carry the custom labels Btn_BlockedVpnOk (""VPN use karo — samajh gaya"") / Btn_BlockedVpnLater (""Baad mein"") via VpnTipWindow.ShowBlocked (v0.29 Item 3 — the premium window, not DialogService.Show)"
}
if ($mwcs -notmatch 'private string BlockSourceLabel\(string\? ipMode\)') {
  $errors += "MainWindow.xaml.cs : BlockSourceLabel missing (the pop-up names Apni Proxy / Free IP / System IP — never the raw host:port)"
}
if ($mwcs -match 'Msg_BlockedVpnFmt", [^)]*LastProxyTarget|Msg_BlockedVpnFmt", [^)]*target') {
  $errors += "MainWindow.xaml.cs : the block pop-up must NEVER show the raw proxy host:port (source label only)"
}

# 9. VPN tip frequency.
if ($models -notmatch 'public DateTime LastVpnTipShownDate \{ get; set; \} = DateTime\.MinValue;') {
  $errors += "Models/Models.cs : LastVpnTipShownDate missing (the once-a-day stamp — same-day relaunch stays quiet)"
}
if ($mwcs -notmatch 'private void MaybeShowDailyVpnTip\(\)') {
  $errors += "MainWindow.xaml.cs : MaybeShowDailyVpnTip missing (existing users: first launch of the day only)"
}
if ($mwcs -notmatch 'if \(_settings\.Current\.LastVpnTipShownDate\.Date == DateTime\.Today\) return;') {
  $errors += "MainWindow.xaml.cs : the daily tip must suppress itself when the stamp is today (never every launch)"
}
if ($mwcs -notmatch 'private void ShowVpnTipAfterActivation\(\)') {
  $errors += "MainWindow.xaml.cs : ShowVpnTipAfterActivation missing (new users: the moment the key activates)"
}
$ensure = $mwcs.Substring($mwcs.IndexOf('private async Task<bool> EnsureLicensedAsync()'))
$ensure = $ensure.Substring(0, $ensure.IndexOf("`n    private void RefreshLicenseStatus"))
if ($ensure -notmatch 'MaybeShowDailyVpnTip\(\);') {
  $errors += "MainWindow.xaml.cs : the daily tip must be hooked in the already-activated branch of EnsureLicensedAsync"
}
if ($ensure -notmatch 'ShowVpnTipAfterActivation\(\);') {
  $errors += "MainWindow.xaml.cs : the activation tip must be hooked in the dialog-success branch of EnsureLicensedAsync (right after the key activates)"
}
if ($mwcs -notmatch '_settings\.Current\.LastVpnTipShownDate = DateTime\.Today;') {
  $errors += "MainWindow.xaml.cs : showing the tip must stamp today (otherwise it repeats on the next launch)"
}

# 10. Default language English.
if ($models -notmatch 'public string Language \{ get; set; \} = "English";') {
  $errors += "Models/Models.cs : the default language must be English (fresh install — the customer switches in Settings -> General if they want)"
}
if ($langSvc -notmatch '_ => "en",') {
  $errors += "Services/LanguageService.cs : an unknown language code must map to ""en"" (never to Urdu or anything else)"
}
if ($langSvc -notmatch 'if \(code != "en"\) Apply\("en"\);') {
  $errors += "Services/LanguageService.cs : a missing/broken dictionary must fall back to English"
}
if ($appxaml -notmatch 'Source="Strings/Strings\.en\.xaml"') {
  $errors += "App.xaml : Strings.en.xaml must be merged by default (English strings always available)"
}
if ($mwcs -match 'CurrentUICulture|CurrentCulture' -or $langSvc -match 'CurrentUICulture|CurrentCulture' -or $models -match 'CurrentUICulture|CurrentCulture') {
  $errors += "Language must NEVER be auto-detected from the OS language (no CurrentUICulture/CurrentCulture assignment — the default is English, the choice is the user's)"
}

# 11. Pop-up copy, recommendation FIRST (all 4 languages).
# NOTE: PowerShell single-quoted strings do NOT interpret \uXXXX
# escapes — the Bengali expectations below are literal Bengali
# characters (the file is UTF-8), never escape sequences.
$first = @{ en = 'Use a VPN'; ur = 'VPN use karo'; bn = 'VPN ব্যবহার করুন'; es = 'Usa una VPN' }
$noguar = @{ en = 'only a suggestion, not a promise'; ur = 'sirf suggestion hai'; bn = 'শুধু একটি পরামর্শ'; es = 'solo una sugerencia' }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Title_BlockedVpn', 'Msg_BlockedVpnFmt', 'Msg_VpnTip') {
    $m = [regex]::Match($dict, [regex]::Escape("x:Key=`"$k`"") + '>(.*?)</system:String>', 'Singleline')
    if (-not $m.Success) { $errors += "Strings.$lang.xaml : key '$k' missing"; continue }
    if (-not $m.Groups[1].Value.StartsWith($first[$lang])) {
      $errors += "Strings.$lang.xaml : '$k' must START with the VPN recommendation (""$($first[$lang])..."") — the recommendation is the first, loudest thing"
    }
  }
  foreach ($k in 'Msg_BlockedVpnFmt', 'Msg_VpnTip') {
    $m = [regex]::Match($dict, [regex]::Escape("x:Key=`"$k`"") + '>(.*?)</system:String>', 'Singleline')
    if ($m.Success -and $m.Groups[1].Value -notmatch [regex]::Escape($noguar[$lang])) {
      $errors += "Strings.$lang.xaml : '$k' must still carry the no-guarantee line (suggestion only — VPN is never a promise that blocks stop)"
    }
  }
}

# 12. The 16 new keys exist in all 4 languages, identical sets.
$keys = @('Bulk_Blocked', 'Bulk_BlockedFmt', 'Bulk_NextBatchWaitFmt', 'Bw_ProxyAuthMissing',
  'Msg_BlockedVpnFmt', 'Msg_ProxyFlagged', 'Msg_VpnTip', 'Msg_VpnEdgeLine',
  'Title_BlockedVpn', 'Title_VpnTip',
  'Btn_BlockedVpnLater', 'Btn_BlockedVpnOk', 'Btn_VpnTipOk',
  'VpnTip_SourceFree', 'VpnTip_SourceProxy', 'VpnTip_SourceSystem')
$sets = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $sets[$lang] = ([regex]::Matches($dict, 'x:Key="([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
  foreach ($k in $keys) {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}
$ref = $sets['en'] | Sort-Object
foreach ($lang in 'ur', 'bn', 'es') {
  $other = $sets[$lang] | Sort-Object
  if (($ref -join '|') -ne ($other -join '|')) { $errors += "i18n parity broken: Strings.$lang.xaml key set differs from Strings.en.xaml" }
}

# 13. Edge recommendation (Shoaib 2026-11-30 01:26 CST) — the Edge
#     line is appended on BOTH pop-up paths (daily/activation tip via
#     ShowVpnTip, block pop-up via ShowBlockedVpnPopup), and the line
#     itself names Microsoft Edge + lowest block rate in all 4 langs.
$edgeExpect = @{ en = 'Microsoft Edge for account creation'; ur = 'Microsoft Edge use karo'; bn = 'Microsoft Edge ব্যবহার করুন'; es = 'Microsoft Edge para crear cuentas' }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $m = [regex]::Match($dict, [regex]::Escape('x:Key="Msg_VpnEdgeLine"') + '>(.*?)</system:String>', 'Singleline')
  if (-not $m.Success) { $errors += "Strings.$lang.xaml : key 'Msg_VpnEdgeLine' missing" }
  elseif ($m.Groups[1].Value -notmatch [regex]::Escape($edgeExpect[$lang])) {
    $errors += "Strings.$lang.xaml : 'Msg_VpnEdgeLine' must name Microsoft Edge as the creation browser (""$($edgeExpect[$lang])..."")"
  }
}
if ($mwcs -notmatch '(?s)private void ShowVpnTip\(string message\).*?L\.T\("Msg_VpnEdgeLine"\)') {
  $errors += 'MainWindow.xaml.cs : ShowVpnTip (daily + activation tip) must append Msg_VpnEdgeLine'
}
if ($mwcs -notmatch '(?s)private void ShowBlockedVpnPopup\(string\? ipMode\).*?L\.T\("Msg_VpnEdgeLine"\)') {
  $errors += 'MainWindow.xaml.cs : ShowBlockedVpnPopup (block pop-up) must append Msg_VpnEdgeLine'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-block-mitigation NEGATIVE TEST FAILED: script passed with Blocked status / VPN pop-up / tip stamp / English default removed'; exit 1 }
  Write-Host "check-block-mitigation negative test OK (script correctly fails on the pre-0.27 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-block-mitigation FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-block-mitigation OK (Firefox-first, Blocked status + red pill, no-same-IP retry + fresh profile, block ledger, 30s gap doubled after a block, flagged-proxy warning, proxy auth on built-in + CDP + extension with no credential logging, block VPN pop-up once per event with custom labels, tip once a day + once after activation, default language English, recommendation-first copy x4 with no-guarantee line, Edge line on both pop-up paths, 16 keys x 4 languages in parity)."

