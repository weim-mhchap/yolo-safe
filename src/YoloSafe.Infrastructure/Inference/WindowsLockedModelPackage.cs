using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace YoloSafe.Infrastructure.Inference;

/// <summary>Test seam at security-sensitive filesystem boundaries.</summary>
public interface IModelPackageFileSystemObserver
{
    void BeforeOpeningSourceEntry(string path);

    void BeforeCompletingImport(Guid packageId, string finalDirectory);

    void BeforeCleaningStaging(string stagingDirectory);
}

internal sealed class WindowsLockedModelPackage : IDisposable
{
    private readonly string _root;
    private readonly List<SafeFileHandle> _directories = [];
    private readonly Dictionary<string, FileStream> _files = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    private WindowsLockedModelPackage(string root) => _root = root;

    public string Root => _root;

    public IEnumerable<string> RelativeFiles => _files.Keys;

    public static WindowsLockedModelPackage Open(string root, IModelPackageFileSystemObserver? observer = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Secure model package locking requires Windows.");

        var fullRoot = Path.GetFullPath(root);
        var package = new WindowsLockedModelPackage(fullRoot);
        try
        {
            var rootHandle = OpenNoFollow(fullRoot, requireDirectory: true, FileAccess.Read);
            package.OpenDirectoryTree(fullRoot, string.Empty, rootHandle, observer);
            return package;
        }
        catch
        {
            package.Dispose();
            throw;
        }
    }

    public static void CreateSnapshot(string sourceRoot, string destinationRoot, IModelPackageFileSystemObserver? observer = null)
    {
        using var source = Open(sourceRoot, observer);
        source.CopyTo(destinationRoot);
    }

    public Stream OpenRead(string relativePath)
    {
        ThrowIfDisposed();
        var key = NormalizeAndValidateRelativePath(relativePath);
        if (!_files.TryGetValue(key, out var stream))
            throw new FileNotFoundException("A required package file is missing.", relativePath);
        stream.Position = 0;
        return new NonOwningStream(stream);
    }

    public string GetFullPath(string relativePath)
    {
        var key = NormalizeAndValidateRelativePath(relativePath);
        if (!_files.ContainsKey(key))
            throw new FileNotFoundException("A required package file is missing.", relativePath);
        return Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar));
    }

    public async Task<string> ReadAllTextAsync(string relativePath, CancellationToken cancellationToken)
    {
        using var stream = OpenRead(relativePath);
        using var reader = new StreamReader(stream, leaveOpen: false);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    public void CopyTo(string destinationRoot)
    {
        ThrowIfDisposed();
        var fullDestination = Path.GetFullPath(destinationRoot);
        Directory.CreateDirectory(fullDestination);
        foreach (var pair in _files.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var destination = Path.GetFullPath(Path.Combine(fullDestination, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsBelow(fullDestination, destination))
                throw new InvalidDataException("A locked package path escaped the publication directory.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            pair.Value.Position = 0;
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            pair.Value.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var stream in _files.Values)
            stream.Dispose();
        foreach (var directory in _directories)
            directory.Dispose();
        _files.Clear();
        _directories.Clear();
    }

    private void OpenDirectoryTree(string directoryPath, string relativeDirectory, SafeFileHandle directoryHandle, IModelPackageFileSystemObserver? observer)
    {
        _directories.Add(directoryHandle);

        foreach (var entry in Directory.EnumerateFileSystemEntries(directoryPath).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            observer?.BeforeOpeningSourceEntry(entry);
            var relative = string.IsNullOrEmpty(relativeDirectory)
                ? Path.GetFileName(entry)
                : Path.Combine(relativeDirectory, Path.GetFileName(entry));
            var handle = OpenNoFollow(entry, requireDirectory: null, FileAccess.Read);
            var attributes = GetHandleAttributes(handle);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                OpenDirectoryTree(entry, relative, handle, observer);
                continue;
            }

            var key = NormalizeAndValidateRelativePath(relative);
            _files.Add(key, new FileStream(handle, FileAccess.Read, 4096, isAsync: false));
        }
    }

    private string NormalizeAndValidateRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            throw new InvalidDataException("Model package paths must be non-empty relative paths.");
        var fullPath = Path.GetFullPath(Path.Combine(_root, relativePath));
        if (!IsBelow(_root, fullPath))
            throw new InvalidDataException("The model package path resolves outside the package.");
        return Path.GetRelativePath(_root, fullPath).Replace(Path.DirectorySeparatorChar, '/');
    }

    private static SafeFileHandle OpenNoFollow(string path, bool? requireDirectory, FileAccess access)
    {
        const uint genericRead = 0x80000000;
        const uint openReparsePoint = 0x00200000;
        const uint backupSemantics = 0x02000000;
        var desiredAccess = access == FileAccess.Read ? genericRead : 0u;
        var handle = CreateFileW(path, desiredAccess, FileShare.Read, IntPtr.Zero, FileMode.Open, openReparsePoint | backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException($"Could not securely open model package path '{path}'.", new Win32Exception(error));
        }

        var attributes = GetHandleAttributes(handle);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            handle.Dispose();
            throw new InvalidDataException($"Model packages may not contain a reparse point: '{path}'.");
        }

        var isDirectory = (attributes & FileAttributes.Directory) != 0;
        if (requireDirectory.HasValue && requireDirectory.Value != isDirectory)
        {
            handle.Dispose();
            throw new InvalidDataException($"Model package path has an unexpected filesystem type: '{path}'.");
        }
        return handle;
    }

    private static FileAttributes GetHandleAttributes(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleEx(handle, FileInfoByHandleClass.FileAttributeTagInfo, out var info, (uint)Marshal.SizeOf<FileAttributeTagInfo>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return (FileAttributes)info.FileAttributes;
    }

    private static bool IsBelow(string root, string candidate)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var normalizedCandidate = Path.GetFullPath(candidate);
        return normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        FileShare shareMode,
        IntPtr securityAttributes,
        FileMode creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle file,
        FileInfoByHandleClass fileInformationClass,
        out FileAttributeTagInfo fileInformation,
        uint bufferSize);

    private enum FileInfoByHandleClass
    {
        FileAttributeTagInfo = 9
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    private sealed class NonOwningStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { }
    }
}
