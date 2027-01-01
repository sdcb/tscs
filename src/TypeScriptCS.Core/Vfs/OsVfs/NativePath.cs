// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/nativepath/network.go, symlink_other.go, symlink_windows.go,
// realpath_linux.go, realpath_other.go, realpath_windows.go, and
// tsc/internal/vfs/osvfs/ospath.go and ospath_wasip1.go.
// Apache-2.0 modifications: cross-platform network-path rejection, reparse
// detection, canonical path resolution, and WASI path translation in C#.

using System.Runtime.InteropServices;
using System.Text;
using IoDirectoryInfo = System.IO.DirectoryInfo;
using IoFile = System.IO.File;
using IoFileAttributes = System.IO.FileAttributes;
using IoFileInfo = System.IO.FileInfo;
using IoPath = System.IO.Path;

namespace TypeScriptCS.Vfs.OsVfs;

internal static class NativePath
{
    private const uint FileShareReadWriteDelete = 0x00000007u;
    private const uint OpenExisting = 3u;
    private const uint FileFlagBackupSemantics = 0x02000000u;
    private static readonly IntPtr InvalidHandleValue = new(-1);
    private static readonly bool IsWasiRuntime = RuntimeInformation.RuntimeIdentifier.StartsWith("wasi", StringComparison.OrdinalIgnoreCase);
    private static readonly string RelativeRoot = InitializeRelativeRoot();

    internal static bool IsNetworkPath(string path)
    {
        if (path.Length < 2 || !IsAnyDirectorySeparator(path[0]))
        {
            return false;
        }

        if (IsAnyDirectorySeparator(path[1]))
        {
            return true;
        }

        return path.Length >= 3 &&
               path[1] == '?' &&
               path[2] == '?' &&
               (path.Length == 3 || IsAnyDirectorySeparator(path[3]));
    }

    internal static bool IsSymlinkOrReparsePoint(string compilerPath)
    {
        if (IsNetworkPath(compilerPath))
        {
            return false;
        }

        try
        {
            IoFileAttributes attributes = IoFile.GetAttributes(FromSlash(compilerPath));
            return (attributes & IoFileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            return false;
        }
    }

    internal static string FromSlash(string path)
        => IoPath.DirectorySeparatorChar == '/' ? path : path.Replace('/', IoPath.DirectorySeparatorChar);

    internal static string? Realpath(string nativePath)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsRealpath(nativePath);
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.Wasm)
        {
            return ManagedRealpath(nativePath);
        }

        try
        {
            return PosixRealpath(nativePath);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return ManagedRealpath(nativePath);
        }
    }

    internal static string FromOSPath(string path, string original)
    {
        if (!IsWasiRuntime || !IsRelativeInWasi(original))
        {
            return path;
        }

        if (!path.StartsWith(RelativeRoot, StringComparison.Ordinal))
        {
            return path;
        }

        string relative = path[RelativeRoot.Length..];
        if (relative.Length == 2 && IsDriveLetter(relative[0]) && relative[1] == ':')
        {
            relative += "/";
        }

        return IsRelativeInWasi(relative) ? relative : path;
    }

    private static string? PosixRealpath(string nativePath)
    {
        bool apple = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ||
                     OperatingSystem.IsTvOS() || OperatingSystem.IsWatchOS();
        IntPtr pointer = apple
            ? DarwinRealpath(nativePath, IntPtr.Zero)
            : LibcRealpath(nativePath, IntPtr.Zero);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(pointer) ?? string.Empty;
        }
        finally
        {
            if (apple)
            {
                DarwinFree(pointer);
            }
            else
            {
                LibcFree(pointer);
            }
        }
    }

    private static string? ManagedRealpath(string nativePath)
        => TryManagedRealpath(nativePath, 0, out string resolved) ? resolved : null;

    private static bool TryManagedRealpath(string nativePath, int depth, out string resolved)
    {
        resolved = string.Empty;
        if (depth > 40)
        {
            return false;
        }

        try
        {
            string fullPath = IoPath.TrimEndingDirectorySeparator(IoPath.GetFullPath(nativePath));
            string? root = IoPath.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }

            string current = root;
            string remainder = fullPath[root.Length..];
            foreach (string component in remainder.Split(
                         [IoPath.DirectorySeparatorChar, IoPath.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                if (component == ".")
                {
                    continue;
                }

                if (component == "..")
                {
                    current = IoPath.GetDirectoryName(current) ?? current;
                    continue;
                }

                string candidate = IoPath.Combine(current, component);
                IoFileAttributes attributes = IoFile.GetAttributes(candidate);
                System.IO.FileSystemInfo info = (attributes & IoFileAttributes.Directory) != 0
                    ? new IoDirectoryInfo(candidate)
                    : new IoFileInfo(candidate);
                string? linkTarget = info.LinkTarget;
                if (linkTarget is not null)
                {
                    string targetPath = IoPath.IsPathFullyQualified(linkTarget)
                        ? linkTarget
                        : IoPath.GetFullPath(IoPath.Combine(IoPath.GetDirectoryName(candidate)!, linkTarget));
                    if (!TryManagedRealpath(targetPath, depth + 1, out current))
                    {
                        return false;
                    }
                }
                else
                {
                    current = candidate;
                }
            }

            resolved = current;
            return true;
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            return false;
        }
    }

    private static string? WindowsRealpath(string path)
    {
        IntPtr handle = InvalidHandleValue;
        try
        {
            string openPath = path.Length < 248 ? path : ToExtendedPath(path);
            handle = CreateFileW(openPath, 0, FileShareReadWriteDelete, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
            if (handle == InvalidHandleValue && path.Length < 248 && HasReservedPathComponent(path))
            {
                openPath = ToExtendedPath(path);
                handle = CreateFileW(openPath, 0, FileShareReadWriteDelete, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
            }

            if (handle == InvalidHandleValue)
            {
                return null;
            }

            var buffer = new StringBuilder(310);
            while (true)
            {
                uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0)
                {
                    return null;
                }

                if (length < (uint)buffer.Capacity)
                {
                    break;
                }

                buffer = new StringBuilder(checked((int)length));
            }

            string result = buffer.ToString();
            if (result.Length > 4 && result.StartsWith("\\\\?\\", StringComparison.Ordinal))
            {
                result = result[4..];
                if (result.Length > 3 && result.StartsWith("UNC", StringComparison.Ordinal))
                {
                    return "\\" + result[3..];
                }

                return result;
            }

            return null;
        }
        finally
        {
            if (handle != InvalidHandleValue)
            {
                _ = CloseHandle(handle);
            }
        }
    }

    private static string ToExtendedPath(string path)
    {
        string fullPath = IoPath.GetFullPath(path);
        if (fullPath.StartsWith("\\\\?\\", StringComparison.Ordinal) ||
            fullPath.StartsWith("\\\\.\\", StringComparison.Ordinal))
        {
            return fullPath;
        }

        return fullPath.StartsWith("\\\\", StringComparison.Ordinal)
            ? "\\\\?\\UNC\\" + fullPath[2..]
            : "\\\\?\\" + fullPath;
    }

    private static bool HasReservedPathComponent(string path)
    {
        int componentStart = 0;
        for (int index = 0; index <= path.Length; index++)
        {
            if (index != path.Length && path[index] != '\\' && path[index] != '/')
            {
                continue;
            }

            string component = path[componentStart..index];
            if (IsReservedDeviceName(component))
            {
                return true;
            }

            componentStart = index + 1;
        }

        return false;
    }

    private static bool IsReservedDeviceName(string component)
    {
        string trimmed = component.TrimEnd(' ', '.');
        int dot = trimmed.IndexOf('.');
        string stem = dot >= 0 ? trimmed[..dot] : trimmed;
        if (stem.Length == 0)
        {
            return false;
        }

        string upper = stem.ToUpperInvariant();
        if (upper is "CON" or "PRN" or "AUX" or "NUL")
        {
            return true;
        }

        return upper.Length == 4 &&
               (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)) &&
               upper[3] is >= '1' and <= '9';
    }

    private static string InitializeRelativeRoot()
    {
        if (!IsWasiRuntime)
        {
            return string.Empty;
        }

        string pwd = Environment.GetEnvironmentVariable("PWD") ?? string.Empty;
        return pwd.EndsWith('/') ? pwd : pwd + "/";
    }

    private static bool IsRelativeInWasi(string path)
        => path.StartsWith("^/", StringComparison.Ordinal) || IsDriveRooted(path);

    private static bool IsDriveRooted(string path)
        => path.Length >= 3 &&
           IsDriveLetter(path[0]) &&
           path[1] == ':' &&
           (path[2] == '/' || path[2] == '\\');

    private static bool IsDriveLetter(char character)
        => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private static bool IsAnyDirectorySeparator(char character) => character is '/' or '\\';

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(IntPtr handle, StringBuilder path, uint pathLength, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
    private static extern IntPtr LibcRealpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr resolvedPath);

    [DllImport("libc", EntryPoint = "free")]
    private static extern void LibcFree(IntPtr pointer);

    [DllImport("libSystem.dylib", EntryPoint = "realpath", SetLastError = true)]
    private static extern IntPtr DarwinRealpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr resolvedPath);

    [DllImport("libSystem.dylib", EntryPoint = "free")]
    private static extern void DarwinFree(IntPtr pointer);
}
