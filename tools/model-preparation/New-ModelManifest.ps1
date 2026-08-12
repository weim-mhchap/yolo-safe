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

if (-not ('YoloSafe.Tools.LockedPackageFile' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace YoloSafe.Tools
{
    public sealed class LockedPackageFile : IDisposable
    {
        private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
        public FileStream Stream { get; private set; }

        public static LockedPackageFile Open(string packageRoot, string relativePath)
        {
            if (String.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidDataException("Manifest paths must be non-empty relative paths.");
            string root = Path.GetFullPath(packageRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string resolved = Path.GetFullPath(Path.Combine(root, relativePath));
            if (!resolved.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Manifest path resolves outside the package.");

            var result = new LockedPackageFile();
            try
            {
                result.handles.Add(OpenNoFollow(root, true));
                string current = root;
                string normalized = resolved.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string[] components = normalized.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                for (int index = 0; index < components.Length; index++)
                {
                    current = Path.Combine(current, components[index]);
                    bool requireDirectory = index < components.Length - 1;
                    SafeFileHandle handle = OpenNoFollow(current, requireDirectory);
                    result.handles.Add(handle);
                }
                SafeFileHandle fileHandle = result.handles[result.handles.Count - 1];
                result.handles.RemoveAt(result.handles.Count - 1);
                result.Stream = new FileStream(fileHandle, FileAccess.Read, 4096, false);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (Stream != null) Stream.Dispose();
            foreach (SafeFileHandle handle in handles) handle.Dispose();
            handles.Clear();
        }

        private static SafeFileHandle OpenNoFollow(string path, bool requireDirectory)
        {
            const uint GenericRead = 0x80000000;
            const uint OpenReparsePoint = 0x00200000;
            const uint BackupSemantics = 0x02000000;
            SafeFileHandle handle = CreateFile(path, GenericRead, FileShare.Read, IntPtr.Zero, FileMode.Open, OpenReparsePoint | BackupSemantics, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new IOException("Could not securely open package path: " + path, new Win32Exception(error));
            }
            FileAttributeTagInfo info;
            if (!GetFileInformationByHandleEx(handle, 9, out info, (uint)Marshal.SizeOf(typeof(FileAttributeTagInfo))))
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            FileAttributes attributes = (FileAttributes)info.FileAttributes;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                handle.Dispose();
                throw new InvalidDataException("Model package paths may not contain a reparse point: " + path);
            }
            bool isDirectory = (attributes & FileAttributes.Directory) != 0;
            if (isDirectory != requireDirectory)
            {
                handle.Dispose();
                throw new InvalidDataException("Package path has an unexpected filesystem type: " + path);
            }
            return handle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileAttributeTagInfo info, uint size);
        [StructLayout(LayoutKind.Sequential)]
        private struct FileAttributeTagInfo { public uint FileAttributes; public uint ReparseTag; }
    }
}
'@
}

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
    return $resolved
}

$resolvedOnnx = Resolve-PackageFile -RelativePath $OnnxPath
$null = Resolve-PackageFile -RelativePath $LabelsPath
$null = Resolve-PackageFile -RelativePath $LicensePath
$lockedOnnx = [YoloSafe.Tools.LockedPackageFile]::Open($packageRoot, $OnnxPath)
$lockedLabels = $null
$lockedLicense = $null
try {
    $lockedLabels = [YoloSafe.Tools.LockedPackageFile]::Open($packageRoot, $LabelsPath)
    $lockedLicense = [YoloSafe.Tools.LockedPackageFile]::Open($packageRoot, $LicensePath)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = ([BitConverter]::ToString($sha256.ComputeHash($lockedOnnx.Stream))).Replace('-', '')
    }
    finally {
        $sha256.Dispose()
    }
    $manifest = [ordered]@{
    PackageId = [Guid]::NewGuid()
    Purpose = $Purpose
    Name = $Name
    Version = $Version
    OnnxPath = $OnnxPath
    LabelsPath = $LabelsPath
    LicensePath = $LicensePath
    Sha256 = $hash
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
}
finally {
    if ($null -ne $lockedLicense) { $lockedLicense.Dispose() }
    if ($null -ne $lockedLabels) { $lockedLabels.Dispose() }
    $lockedOnnx.Dispose()
}
