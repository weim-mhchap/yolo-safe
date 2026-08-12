Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-ModelSourceLedger {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$LedgerPath)

    if (-not (Test-Path -LiteralPath $LedgerPath -PathType Leaf)) {
        throw "Model source ledger not found: $LedgerPath"
    }
    $text = Get-Content -LiteralPath $LedgerPath -Raw
    $match = [regex]::Match($text, '<!-- MODEL_SOURCES_JSON_BEGIN -->(.*?)<!-- MODEL_SOURCES_JSON_END -->', [Text.RegularExpressions.RegexOptions]::Singleline)
    if (-not $match.Success) {
        throw 'The model source ledger does not contain the required machine-readable source block.'
    }
    try {
        return @($match.Groups[1].Value | ConvertFrom-Json)
    }
    catch {
        throw "The model source ledger JSON is invalid: $($_.Exception.Message)"
    }
}

function Test-ModelSourcePolicy {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)]$Entry)

    if ([string]$Entry.Purpose -eq 'HelmetDetector' -and [string]$Entry.RedistributionStatus -ne 'Confirmed') {
        throw 'Helmet weight redistribution is not confirmed. Do not download or substitute community weights; train and export from the enterprise-approved dataset after legal review.'
    }
    if ([string]::IsNullOrWhiteSpace([string]$Entry.ExpectedSha256)) {
        throw "The expected SHA-256 is blank for '$($Entry.Id)'; download is blocked before any network request."
    }
    if ([string]$Entry.ExpectedSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
        throw "The expected SHA-256 for '$($Entry.Id)' is not a 64-character hexadecimal value."
    }
    if ($Entry.DownloadApproved -ne $true) {
        throw "Download approval is not recorded for '$($Entry.Id)'."
    }
    if ([string]::IsNullOrWhiteSpace([string]$Entry.DownloadUrl)) {
        throw "No explicit download URL is recorded for '$($Entry.Id)'."
    }
}

function Assert-ModelFileHash {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$ExpectedSha256,
        [Parameter(Mandatory = $true)][string]$ModelId
    )

    $actualHash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if (-not $actualHash.Equals($ExpectedSha256, [StringComparison]::OrdinalIgnoreCase)) {
        throw "SHA-256 mismatch for '$ModelId'. Expected $ExpectedSha256, received $actualHash."
    }
}

Export-ModuleMember -Function Read-ModelSourceLedger, Test-ModelSourcePolicy, Assert-ModelFileHash
