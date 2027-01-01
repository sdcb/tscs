// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go and Go standard-library os.Stat/FileInfo/FileMode.
// Apache-2.0 modifications: adapts host stat metadata, including resolved
// symlink targets, into the Vfs FileInfo and uint32 FileMode contracts.

using IoDirectoryInfo = System.IO.DirectoryInfo;
using IoFile = System.IO.File;
using IoFileAttributes = System.IO.FileAttributes;
using IoFileInfo = System.IO.FileInfo;
using IoFileSystemInfo = System.IO.FileSystemInfo;
using IoUnixFileMode = System.IO.UnixFileMode;

namespace TypeScriptCS.Vfs.OsVfs;

internal sealed class OsFileInfo : FileInfo
{
    private readonly string _name;
    private readonly long _size;
    private readonly FileMode _mode;
    private readonly DateTimeOffset _modTime;
    private readonly object? _sys;

    private OsFileInfo(string name, long size, FileMode mode, DateTimeOffset modTime, object? sys)
    {
        _name = name;
        _size = size;
        _mode = mode;
        _modTime = modTime;
        _sys = sys;
    }

    internal static OsFileInfo? TryCreate(string nativePath, string name)
    {
        try
        {
            IoFileAttributes attributes = IoFile.GetAttributes(nativePath);
            IoFileSystemInfo info = (attributes & IoFileAttributes.Directory) != 0
                ? new IoDirectoryInfo(nativePath)
                : new IoFileInfo(nativePath);

            if ((attributes & IoFileAttributes.ReparsePoint) != 0)
            {
                string? linkTarget = info.LinkTarget;
                if (linkTarget is not null)
                {
                    IoFileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null || !target.Exists)
                    {
                        return null;
                    }

                    info = target;
                }
            }

            if (!info.Exists)
            {
                return null;
            }

            IoFileAttributes finalAttributes = info.Attributes;
            bool isDirectory = (finalAttributes & IoFileAttributes.Directory) != 0 || info is IoDirectoryInfo;
            FileMode mode = ComputeMode(info, finalAttributes, isDirectory);

            long size = 0;
            if (!isDirectory && info is IoFileInfo fileInfo)
            {
                try
                {
                    size = fileInfo.Length;
                }
                catch (Exception exception) when (OsFS.IsFileSystemError(exception))
                {
                    size = 0;
                }
            }

            return new OsFileInfo(name, size, mode, new DateTimeOffset(info.LastWriteTime), info);
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            return null;
        }
    }

    private static FileMode ComputeMode(IoFileSystemInfo info, IoFileAttributes attributes, bool isDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            FileMode mode = (attributes & IoFileAttributes.ReadOnly) != 0
                ? (FileMode)0x124u
                : (FileMode)0x1B6u;
            if (isDirectory)
            {
                mode |= FileMode.Dir | (FileMode)0x49u;
            }

            if ((attributes & IoFileAttributes.ReparsePoint) != 0)
            {
                mode |= FileMode.Irregular;
            }

            return mode;
        }

        FileMode result;
        try
        {
            IoUnixFileMode unixMode = IoFile.GetUnixFileMode(info.FullName);
            result = (FileMode)((uint)unixMode & 0x1FFu);
            if ((unixMode & IoUnixFileMode.SetUser) != 0)
            {
                result |= FileMode.Setuid;
            }

            if ((unixMode & IoUnixFileMode.SetGroup) != 0)
            {
                result |= FileMode.Setgid;
            }

            if ((unixMode & IoUnixFileMode.StickyBit) != 0)
            {
                result |= FileMode.Sticky;
            }
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            result = (attributes & IoFileAttributes.ReadOnly) != 0
                ? (FileMode)0x124u
                : (FileMode)0x1B6u;
        }

        if (isDirectory)
        {
            result |= FileMode.Dir;
        }

        if ((attributes & IoFileAttributes.ReparsePoint) != 0)
        {
            result |= FileMode.Irregular;
        }

        return result;
    }

    public string Name() => _name;

    public long Size() => _size;

    public FileMode Mode() => _mode;

    public DateTimeOffset ModTime() => _modTime;

    public bool IsDir() => _mode.IsDir();

    public object? Sys() => _sys;
}
