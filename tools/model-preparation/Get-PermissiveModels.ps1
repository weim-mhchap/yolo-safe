[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ModelId,
    [string]$DestinationDirectory,
    [switch]$DevelopmentMachine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$ledgerPath = Join-Path $repositoryRoot 'docs\model-sources.md'
$modulePath = Join-Path $PSScriptRoot 'ModelSourceLedger.psm1'
Import-Module $modulePath -Force
if ([string]::IsNullOrWhiteSpace($DestinationDirectory)) {
    $DestinationDirectory = Join-Path $repositoryRoot 'Data\ModelDownloads'
}

if (-not $DevelopmentMachine) {
    throw 'This acquisition tool is development-only. Re-run with -DevelopmentMachine on an approved connected development workstation; never run it on production.'
}

$entries = @(Read-ModelSourceLedger -LedgerPath $ledgerPath)
$matches = @($entries | Where-Object { $_.Id -eq $ModelId })
if ($matches.Count -ne 1) {
    throw "The canonical committed ledger must contain exactly one entry for model '$ModelId'."
}
$entry = $matches[0]
Test-ModelSourcePolicy -Entry $entry

New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
$temporaryPath = Join-Path $DestinationDirectory ('.' + [Guid]::NewGuid().ToString('N') + '.download')
$finalPath = Join-Path $DestinationDirectory ($ModelId + '.onnx')
try {
    Invoke-WebRequest -Uri ([string]$entry.DownloadUrl) -OutFile $temporaryPath -UseBasicParsing
    Assert-ModelFileHash -Path $temporaryPath -ExpectedSha256 ([string]$entry.ExpectedSha256) -ModelId $ModelId
    Move-Item -LiteralPath $temporaryPath -Destination $finalPath -Force
    Write-Output $finalPath
}
finally {
    if (Test-Path -LiteralPath $temporaryPath -PathType Leaf) {
        Remove-Item -LiteralPath $temporaryPath -Force
    }
}
