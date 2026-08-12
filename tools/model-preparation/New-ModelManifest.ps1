[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$PackageDirectory,
    [Parameter(Mandatory = $true)][ValidateSet('PersonPhoneDetector', 'HelmetDetector')][string]$Purpose,
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OnnxPath,
    [Parameter(Mandatory = $true)][string]$LabelsPath,
    [Parameter(Mandatory = $true)][string]$LicensePath,
    [Parameter(Mandatory = $true)][string]$License,
    [Parameter(Mandatory = $true)][string]$Source,
    [ValidateSet('BaselineOnly', 'ProductionValidated')][string]$ValidationStatus = 'BaselineOnly',
    [ValidateSet('YoloX')][string]$Decoder = 'YoloX',
    [ValidateSet('YoloX.Raw')][string]$OutputContract = 'YoloX.Raw',
    [string]$InputName = 'images',
    [long[]]$InputShape = @(1, 3, 640, 640),
    [string]$OutputName = 'output',
    [long[]]$OutputShape = @(-1, -1, 85),
    [string]$DatasetCaveats = '',
    [string]$ThirdPartyNotices = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $PackageDirectory -PathType Container)) {
    throw "Package directory not found: $PackageDirectory"
}

$packageRoot = [IO.Path]::GetFullPath($PackageDirectory).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)

function Resolve-PackageFile {
    param([Parameter(Mandatory = $true)][string]$RelativePath)

    if ([IO.Path]::IsPathRooted($RelativePath)) {
        throw "Manifest paths must be relative to the package: $RelativePath"
    }
    $resolved = [IO.Path]::GetFullPath((Join-Path $packageRoot $RelativePath))
    $prefix = $packageRoot + [IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Manifest path resolves outside the package: $RelativePath"
    }
    if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) {
        throw "Required package file not found: $RelativePath"
    }
    return $resolved
}

$resolvedOnnx = Resolve-PackageFile -RelativePath $OnnxPath
$null = Resolve-PackageFile -RelativePath $LabelsPath
$null = Resolve-PackageFile -RelativePath $LicensePath

$manifest = [ordered]@{
    PackageId = [Guid]::NewGuid()
    Purpose = $Purpose
    Name = $Name
    Version = $Version
    OnnxPath = $OnnxPath
    LabelsPath = $LabelsPath
    LicensePath = $LicensePath
    Sha256 = (Get-FileHash -LiteralPath $resolvedOnnx -Algorithm SHA256).Hash
    License = $License
    Source = $Source
    Decoder = $Decoder
    OutputContract = $OutputContract
    InputName = $InputName
    InputShape = @($InputShape)
    OutputName = $OutputName
    OutputShape = @($OutputShape)
    ValidationStatus = $ValidationStatus
    DatasetCaveats = $DatasetCaveats
    ThirdPartyNotices = $ThirdPartyNotices
}

$manifestPath = Join-Path $packageRoot 'manifest.json'
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
Write-Output $manifestPath
