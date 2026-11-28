# Builds the Chrome/Edge .crx (CRX3) for the browser extension + the
# update manifest (extension-update.xml) used by the
# ExtensionInstallForcelist policy (Task 5, v0.07).
#
# CRX3 format (Chromium spec): "Cr24" + LE32(3) + LE32(header size) +
# CrxFileHeader protobuf + zip archive. The signature covers
# "CRX3 SignedData\0" + LE32(len) + SignedData{crx_id} + archive, where
# crx_id is the first 16 bytes of SHA-256 of the DER public key. The
# extension ID is the first 32 hex chars of that hash, a-p encoded — it
# MUST match the stable ID olehidhfohbflniiddcfibgjmebaikpn (from the
# manifest "key"); a different key would silently change the ID, so a
# mismatch FAILS the build.
#
# The private key is NEVER in the repo. Pass it via -KeyFile or the
# EXTENSION_PRIVATE_KEY_PEM env var. With neither, the script SKIPS
# gracefully (warning, exit 0) — CI has no key, so the .crx is only
# built when the key is present.
#
# The .crx + update.xml must ALSO be uploaded by the release job for
# the policy to work — that needs a workflow edit (repo owner, web UI);
# see extension/README.md for the exact snippet.
param(
  [string]$Version = "",
  [string]$ExtensionVersion = "",
  [string]$ExtensionDir = "",
  [string]$OutDir = "",
  [string]$KeyFile = ""
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Version) { $Version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim() }
if (-not $ExtensionDir) { $ExtensionDir = Join-Path $root 'extension' }
if (-not $OutDir) { $OutDir = Join-Path $root 'out' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

function Add-Varint([System.Collections.Generic.List[byte]]$buf, [long]$v) {
  do {
    $b = $v -band 0x7F
    $v = $v -shr 7
    if ($v -ne 0) { $b = $b -bor 0x80 }
    $buf.Add([byte]$b)
  } while ($v -ne 0)
}
function Add-BytesField([System.Collections.Generic.List[byte]]$buf, [int]$field, [byte[]]$data) {
  Add-Varint $buf (($field -shl 3) -bor 2)
  Add-Varint $buf $data.Length
  $buf.AddRange($data)
}
function Get-Le32([int]$v) { return ,([System.BitConverter]::GetBytes([int32]$v)) }

# --- private key (never in the repo) ---
$pem = ""
if ($KeyFile) {
  if (-not (Test-Path $KeyFile)) { throw "CRX: key file not found: $KeyFile" }
  $pem = Get-Content $KeyFile -Raw
} elseif ($env:EXTENSION_PRIVATE_KEY_PEM) {
  $pem = $env:EXTENSION_PRIVATE_KEY_PEM
}
if ([string]::IsNullOrWhiteSpace($pem)) {
  Write-Host "CRX: no private key (set -KeyFile or EXTENSION_PRIVATE_KEY_PEM) — skipping .crx build (not a failure)."
  exit 0
}

# --- manifest version + key check ---
$manifestPath = Join-Path $ExtensionDir 'manifest.json'
if (-not (Test-Path $manifestPath)) { throw "CRX: manifest not found: $manifestPath" }
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
if (-not $ExtensionVersion) { $ExtensionVersion = $manifest.version }
if (-not $ExtensionVersion) { throw "CRX: manifest has no version" }

$rsa = [System.Security.Cryptography.RSA]::Create()
$rsa.ImportFromPem($pem.ToCharArray())
$der = $rsa.ExportSubjectPublicKeyInfo()
if ($manifest.key -and $manifest.key -ne [Convert]::ToBase64String($der)) {
  throw "CRX: manifest 'key' does not match the private key's public key — refusing to build (the extension ID would change)."
}
$sha = [System.Security.Cryptography.SHA256]::Create().ComputeHash($der)
$hex = ($sha | ForEach-Object { $_.ToString('x2') }) -join ''
$map = 'abcdefghijklmnop'
$extId = -join ($hex.Substring(0, 32).ToCharArray() | ForEach-Object { $map[[Convert]::ToInt32($_.ToString(), 16)] })
$expectedId = 'olehidhfohbflniiddcfibgjmebaikpn'
if ($extId -ne $expectedId) { throw "CRX: computed extension ID $extId != stable ID $expectedId — wrong private key." }

# --- zip the extension (Chrome files only; no Firefox manifest/README) ---
$zipMs = New-Object System.IO.MemoryStream
$zip = New-Object System.IO.Compression.ZipArchive($zipMs, [System.IO.Compression.ZipArchiveMode]::Create, $true)
$files = Get-ChildItem -Recurse -File $ExtensionDir | Where-Object {
  $_.Name -ne 'manifest.firefox.json' -and $_.Extension -ne '.md' -and $_.DirectoryName -notmatch '\\firefox$'
} | Sort-Object { $_.FullName.Substring($ExtensionDir.Length + 1) }
foreach ($f in $files) {
  $rel = $f.FullName.Substring($ExtensionDir.Length + 1) -replace '\\', '/'
  $entry = $zip.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
  $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
  $src = [System.IO.File]::OpenRead($f.FullName)
  $dest = $entry.Open()
  try { $src.CopyTo($dest) } finally { $dest.Dispose(); $src.Dispose() }
}
$zip.Dispose()
$zipBytes = $zipMs.ToArray()
$zipMs.Dispose()

# --- CRX3 header + signature ---
$crxId = $sha[0..15]
$signed = New-Object System.Collections.Generic.List[byte]
Add-BytesField $signed 1 $crxId
$signedBytes = $signed.ToArray()
$toSign = New-Object System.Collections.Generic.List[byte]
$toSign.AddRange([System.Text.Encoding]::ASCII.GetBytes("CRX3 SignedData`0"))
$toSign.AddRange((Get-Le32 $signedBytes.Length))
$toSign.AddRange($signedBytes)
$toSign.AddRange($zipBytes)
$sig = $rsa.SignData($toSign.ToArray(), [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$proof = New-Object System.Collections.Generic.List[byte]
Add-BytesField $proof 1 $der
Add-BytesField $proof 2 $sig
$header = New-Object System.Collections.Generic.List[byte]
Add-BytesField $header 1 $proof.ToArray()
Add-BytesField $header 3 $signedBytes
$headerBytes = $header.ToArray()
$crx = New-Object System.Collections.Generic.List[byte]
$crx.AddRange([System.Text.Encoding]::ASCII.GetBytes("Cr24"))
$crx.AddRange((Get-Le32 3))
$crx.AddRange((Get-Le32 $headerBytes.Length))
$crx.AddRange($headerBytes)
$crx.AddRange($zipBytes)
$crxPath = Join-Path $OutDir "OutlookAccountManager-Extension-$Version.crx"
[System.IO.File]::WriteAllBytes($crxPath, $crx.ToArray())
Write-Host "CRX OK: $crxPath ($([System.IO.FileInfo]::new($crxPath).Length) bytes, ID $extId, version $ExtensionVersion)"

# --- update manifest (the URL the forcelist policy points at) ---
$crxUrl = "https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/download/$Version/OutlookAccountManager-Extension-$Version.crx"
$xmlPath = Join-Path $OutDir 'extension-update.xml'
$xml = @"
<?xml version='1.0' encoding='UTF-8'?>
<gupdate xmlns='http://www.google.com/update2/response' protocol='2.0'>
  <app appid='$extId'>
    <updatecheck codebase='$crxUrl' version='$ExtensionVersion' />
  </app>
</gupdate>
"@
Set-Content -Path $xmlPath -Value $xml -Encoding UTF8
Write-Host "Update manifest OK: $xmlPath"
Write-Host "Policy value: $extId;https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/download/$Version/extension-update.xml"
Write-Host "NOTE: the release job must upload BOTH files above (workflow edit, repo owner via web UI) — see extension/README.md."
