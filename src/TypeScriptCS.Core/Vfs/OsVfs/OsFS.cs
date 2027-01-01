// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go and tsc/internal/vfs/internal/internal.go.
// Apache-2.0 modifications: host file reads/writes, directory enumeration,
// stat, realpath, remove, timestamps, case policy, and concurrency limits.

using System.Security;
using System.Text;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using IoDirectory = System.IO.Directory;
using IoDirectoryInfo = System.IO.DirectoryInfo;
using IoEnumerationOptions = System.IO.EnumerationOptions;
using IoFile = System.IO.File;
using IoFileAccess = System.IO.FileAccess;
using IoFileAttributes = System.IO.FileAttributes;
using IoFileInfo = System.IO.FileInfo;
using IoFileMode = System.IO.FileMode;
using IoFileShare = System.IO.FileShare;
using IoFileStream = System.IO.FileStream;
using IoFileSystemInfo = System.IO.FileSystemInfo;
using IoMatchType = System.IO.MatchType;
using IoPath = System.IO.Path;

namespace TypeScriptCS.Vfs.OsVfs;

internal sealed class OsFS : FS
{
    private const int BlockingOperationConcurrency = 128;
    private const int ReadConcurrency = 128;
    private const int WriteConcurrency = 32;

    private static readonly SemaphoreSlim BlockingOpSema = new(BlockingOperationConcurrency, BlockingOperationConcurrency);
    private static readonly SemaphoreSlim ReadSema = new(ReadConcurrency, ReadConcurrency);
    private static readonly SemaphoreSlim WriteSema = new(WriteConcurrency, WriteConcurrency);
    private static readonly VfsError NetworkPathError = new("network paths are not supported");
    private static readonly IoEnumerationOptions DirectoryEntryOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
        MatchType = IoMatchType.Simple,
    };

    public CaseSensitivity CaseSensitivity() => OsVfs.DetectedCaseSensitivity;

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            contents = string.Empty;
            return false;
        }

        ReadSema.Wait();
        try
        {
            return OsFileContent.TryRead(ToNativePath(path.AsString()), out contents);
        }
        finally
        {
            ReadSema.Release();
        }
    }

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return false;
        }

        BlockingOpSema.Wait();
        try
        {
            OsFileInfo? stat = StatCore(path.AsPath());
            return stat is not null && stat.IsDir();
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public bool FileExists(RootedFilePath path)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return false;
        }

        BlockingOpSema.Wait();
        try
        {
            OsFileInfo? stat = StatCore(path.AsPath());
            return stat is not null && !stat.IsDir();
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public Entries GetAccessibleEntries(RootedDirectoryPath path)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return default;
        }

        BlockingOpSema.Wait();
        try
        {
            return GetAccessibleEntriesCore(path);
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public FileInfo? Stat(RootedPath path)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return null;
        }

        BlockingOpSema.Wait();
        try
        {
            return StatCore(path);
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public RootedPath Realpath(RootedPath path)
    {
        BlockingOpSema.Wait();
        try
        {
            return OsFSRealpath(path);
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public Exception? WriteFile(RootedFilePath path, string data)
        => WriteFileEnsuringDirectory(path, data, append: false);

    public Exception? AppendFile(RootedFilePath path, string data)
        => WriteFileEnsuringDirectory(path, data, append: true);

    public Exception? Remove(RootedPath path)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return NetworkPathError;
        }

        BlockingOpSema.Wait();
        try
        {
            string nativePath = ToNativePath(path.AsString());
            return nativePath.Length == 0 ? null : DeleteEntry(nativePath);
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return NetworkPathError;
        }

        BlockingOpSema.Wait();
        try
        {
            string nativePath = ToNativePath(path.AsString());
            if (IoDirectory.Exists(nativePath))
            {
                IoDirectory.SetLastAccessTimeUtc(nativePath, aTime.UtcDateTime);
                IoDirectory.SetLastWriteTimeUtc(nativePath, mTime.UtcDateTime);
            }
            else
            {
                IoFile.SetLastAccessTimeUtc(nativePath, aTime.UtcDateTime);
                IoFile.SetLastWriteTimeUtc(nativePath, mTime.UtcDateTime);
            }

            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return exception;
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    internal static bool IsFileSystemError(Exception exception)
        => exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException;

    private static string ToNativePath(string rootedPath) => NativePath.FromSlash(rootedPath);

    private static OsFileInfo? StatCore(RootedPath path)
        => OsFileInfo.TryCreate(ToNativePath(path.AsString()), GetStatName(path));

    private static string GetStatName(RootedPath path)
    {
        (_, string relative) = TsPathApi.RootedFilePathFromPath(path).RootAndRelativePath();
        if (relative.Length == 0)
        {
            return ".";
        }

        int separator = relative.LastIndexOf('/');
        return separator < 0 ? relative : relative[(separator + 1)..];
    }

    private static Entries GetAccessibleEntriesCore(RootedDirectoryPath path)
    {
        var result = new Entries { Symlinks = new HashSet<string>(StringComparer.Ordinal) };
        string nativePath = ToNativePath(path.AsString());
        List<IoFileSystemInfo> entries;
        try
        {
            entries = new IoDirectoryInfo(nativePath).EnumerateFileSystemInfos("*", DirectoryEntryOptions).ToList();
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return result;
        }

        Func<string, string, int> compareNames = TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive.GetComparer();
        entries.Sort((left, right) => compareNames(left.Name, right.Name));

        var files = new List<string>();
        var directories = new List<string>();

        bool AddToResult(string name, FileMode mode, bool isLink)
        {
            if (mode.IsDir())
            {
                directories.Add(name);
            }
            else if (mode.IsRegular())
            {
                files.Add(name);
            }
            else
            {
                return false;
            }

            if (isLink)
            {
                result.Symlinks.Add(name);
            }

            return true;
        }

        foreach (IoFileSystemInfo entry in entries)
        {
            IoFileAttributes attributes;
            try
            {
                attributes = entry.Attributes;
            }
            catch (Exception exception) when (IsFileSystemError(exception))
            {
                continue;
            }

            bool isReparsePoint = (attributes & IoFileAttributes.ReparsePoint) != 0;
            if (isReparsePoint)
            {
                string childPath = IoPath.Combine(nativePath, entry.Name);
                OsFileInfo? target = OsFileInfo.TryCreate(childPath, entry.Name);
                if (target is not null)
                {
                    _ = AddToResult(entry.Name, target.Mode(), isLink: true);
                }

                continue;
            }

            FileMode entryMode = (attributes & IoFileAttributes.Directory) != 0 ? FileMode.Dir : FileMode.None;
            _ = AddToResult(entry.Name, entryMode, isLink: false);
        }

        if (files.Count != 0)
        {
            result.Files = [.. files];
        }

        if (directories.Count != 0)
        {
            result.Directories = [.. directories];
        }

        return result;
    }

    private static Exception? WriteFileWithFlags(string nativePath, string content, bool append)
    {
        WriteSema.Wait();
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            using var stream = new IoFileStream(
                nativePath,
                append ? IoFileMode.Append : IoFileMode.Create,
                IoFileAccess.Write,
                IoFileShare.ReadWrite | IoFileShare.Delete);
            stream.Write(bytes);
            stream.Flush();
            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return exception;
        }
        finally
        {
            WriteSema.Release();
        }
    }

    private static Exception? EnsureDirectoryExists(string rootedDirectoryPath)
    {
        BlockingOpSema.Wait();
        try
        {
            _ = IoDirectory.CreateDirectory(ToNativePath(rootedDirectoryPath));
            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return exception;
        }
        finally
        {
            BlockingOpSema.Release();
        }
    }

    private static Exception? WriteFileEnsuringDirectory(RootedFilePath path, string content, bool append)
    {
        if (NativePath.IsNetworkPath(path.AsString()))
        {
            return NetworkPathError;
        }

        string nativePath = ToNativePath(path.AsString());
        if (WriteFileWithFlags(nativePath, content, append) is null)
        {
            return null;
        }

        Exception? directoryError = EnsureDirectoryExists(path.Directory().AsString());
        if (directoryError is not null)
        {
            return directoryError;
        }

        return WriteFileWithFlags(nativePath, content, append);
    }

    private static Exception? DeleteEntry(string nativePath)
    {
        IoFileAttributes attributes;
        try
        {
            attributes = IoFile.GetAttributes(nativePath);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return exception;
        }

        bool isDirectory = (attributes & IoFileAttributes.Directory) != 0;
        bool isLink = (attributes & IoFileAttributes.ReparsePoint) != 0;
        if (!isLink)
        {
            IoFileSystemInfo info = isDirectory ? new IoDirectoryInfo(nativePath) : new IoFileInfo(nativePath);
            try
            {
                isLink = info.LinkTarget is not null;
            }
            catch (Exception exception) when (IsFileSystemError(exception))
            {
                isLink = false;
            }
        }

        if (isLink)
        {
            if (isDirectory)
            {
                try
                {
                    IoDirectory.Delete(nativePath, recursive: false);
                    return null;
                }
                catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                {
                    return null;
                }
                catch (Exception exception) when (IsFileSystemError(exception))
                {
                    return exception;
                }
            }

            return DeleteFileEntry(nativePath, attributes);
        }

        if (!isDirectory)
        {
            return DeleteFileEntry(nativePath, attributes);
        }

        string[] children;
        try
        {
            children = IoDirectory.GetFileSystemEntries(nativePath, "*", DirectoryEntryOptions);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return exception;
        }

        Exception? firstError = null;
        foreach (string child in children)
        {
            Exception? childError = DeleteEntry(child);
            firstError ??= childError;
        }

        try
        {
            IoDirectory.Delete(nativePath, recursive: false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            firstError ??= exception;
        }

        return firstError;
    }

    private static Exception? DeleteFileEntry(string nativePath, IoFileAttributes attributes)
    {
        try
        {
            IoFile.Delete(nativePath);
            return null;
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            if (!OperatingSystem.IsWindows() || (attributes & IoFileAttributes.ReadOnly) == 0)
            {
                return exception;
            }

            try
            {
                IoFile.SetAttributes(nativePath, attributes & ~IoFileAttributes.ReadOnly);
                IoFile.Delete(nativePath);
                return null;
            }
            catch (Exception retryException) when (IsFileSystemError(retryException))
            {
                return retryException;
            }
        }
    }

    private static RootedPath OsFSRealpath(RootedPath path)
    {
        RootedPath original = path;
        if (NativePath.IsNetworkPath(original.AsString()))
        {
            return original;
        }

        string nativePath = ToNativePath(path.AsString());
        string? resolved = NativePath.Realpath(nativePath);
        if (resolved is null)
        {
            return original;
        }

        string absolutePath;
        try
        {
            absolutePath = IoPath.GetFullPath(resolved);
        }
        catch (Exception exception) when (IsFileSystemError(exception))
        {
            return original;
        }

        if (NativePath.IsNetworkPath(absolutePath))
        {
            return original;
        }

        string compilerPath = NativePath.FromOSPath(absolutePath, original.AsString());
        return TsPathApi.RootedPathFromAbsolute(compilerPath);
    }
}
