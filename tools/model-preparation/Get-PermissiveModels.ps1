[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ModelId,

    [string]$LedgerPath = (Join-Path (Split-Path $PSScriptRoot -Parent | Split-Path -Parent) 'docs\model-sources.md'),

    [string]$DestinationDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent | Split-Path -Parent) 'Data\ModelDownloads'),

    [switch]$DevelopmentMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $DevelopmentMachine) {
    throw 'This acquisition tool is development-only. Re-run with -DevelopmentMachine on an approved connected development workstation; never run it on production.'
}

if (-not (Test-Path -LiteralPath $LedgerPath -PathType Leaf)) {
    throw "Model source ledger not found: $LedgerPath"
}

$ledgerText = Get-Content -LiteralPath $LedgerPath -Raw
$ledgerMatch = [regex]::Match(
    $ledgerText,
    '<!-- MODEL_SOURCES_JSON_BEGIN -->(.*?)<!-- MODEL_SOURCES_JSON_END -->',
    [System.Text.RegularExpressions.RegexOptions]::Singleline)
if (-not $ledgerMatch.Success) {
    throw 'The model source ledger does not contain the required machine-readable source block.'
}

$entries = @($ledgerMatch.Groups[1].Value | ConvertFrom-Json)
$entry = @($entries | Where-Object { $_.Id -eq $ModelId })
if ($entry.Count -ne 1) {
    throw "The ledger must contain exactly one entry for model '$ModelId'."
}
$entry = $entry[0]

if ($entry.Purpose -eq 'HelmetDetector' -and $entry.RedistributionStatus -ne 'Confirmed') {
    throw 'Helmet weight redistribution is not confirmed. Do not download or substitute community weights; train and export from the enterprise-approved dataset after legal review.'
}
if ([string]::IsNullOrWhiteSpace([string]$entry.ExpectedSha256)) {
    throw "The expected SHA-256 is blank for '$ModelId'; download is blocked before any network request."
}
if ([string]$entry.ExpectedSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
    throw "The expected SHA-256 for '$ModelId' is not a 64-character hexadecimal value."
}
if ($entry.DownloadApproved -ne $true) {
    throw "Download approval is not recorded for '$ModelId'."
}
if ([string]::IsNullOrWhiteSpace([string]$entry.DownloadUrl)) {
    throw "No explicit download URL is recorded for '$ModelId'."
}

New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
$temporaryPath = Join-Path $DestinationDirectory ('.' + [Guid]::NewGuid().ToString('N') + '.download')
$finalPath = Join-Path $DestinationDirectory ($ModelId + '.onnx')
try {
    Invoke-WebRequest -Uri ([string]$entry.DownloadUrl) -OutFile $temporaryPath -UseBasicParsing
    $actualHash = (Get-FileHash -LiteralPath $temporaryPath -Algorithm SHA256).Hash
    if (-not $actualHash.Equals([string]$entry.ExpectedSha256, [StringComparison]::OrdinalIgnoreCase)) {
        throw "SHA-256 mismatch for '$ModelId'. Expected $($entry.ExpectedSha256), received $actualHash."
    }
    Move-Item -LiteralPath $temporaryPath -Destination $finalPath -Force
    Write-Output $finalPath
}
finally {
    if (Test-Path -LiteralPath $temporaryPath -PathType Leaf) {
        Remove-Item -LiteralPath $temporaryPath -Force
    }
}
