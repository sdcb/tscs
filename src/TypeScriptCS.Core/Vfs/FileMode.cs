// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/vfs.go, and Go standard-library io/fs.FileMode.
// Apache-2.0 modifications: preserved the Go uint32 bit layout, predicates,
// masks, permission bits, and String formatting as a C# enum and extensions.

using System.Text;

namespace TypeScriptCS.Vfs;

/// <summary>Represents the portable Go <c>io/fs.FileMode</c> bits in a 32-bit value.</summary>
[Flags]
public enum FileMode : uint
{
    /// <summary>No bits set; describes a regular file with no permission bits.</summary>
    None = 0,

    /// <summary>The path is a directory.</summary>
    Dir = 1u << 31,

    /// <summary>The file is append-only.</summary>
    Append = 1u << 30,

    /// <summary>The file is exclusive-use.</summary>
    Exclusive = 1u << 29,

    /// <summary>The file is temporary.</summary>
    Temporary = 1u << 28,

    /// <summary>The path is a symbolic link.</summary>
    Symlink = 1u << 27,

    /// <summary>The path is a device file.</summary>
    Device = 1u << 26,

    /// <summary>The path is a named pipe (FIFO).</summary>
    NamedPipe = 1u << 25,

    /// <summary>The path is a Unix domain socket.</summary>
    Socket = 1u << 24,

    /// <summary>The setuid bit is set.</summary>
    Setuid = 1u << 23,

    /// <summary>The setgid bit is set.</summary>
    Setgid = 1u << 22,

    /// <summary>The path is a Unix character device when <see cref="Device"/> is also set.</summary>
    CharDevice = 1u << 21,

    /// <summary>The sticky bit is set.</summary>
    Sticky = 1u << 20,

    /// <summary>The path is irregular and no more specific type is known.</summary>
    Irregular = 1u << 19,

    /// <summary>The mask covering all type bits.</summary>
    Type = Dir | Symlink | NamedPipe | Socket | Device | CharDevice | Irregular,

    /// <summary>The standard Unix permission bits.</summary>
    Perm = 0x1FFu,
}

/// <summary>Implements the methods of Go's <c>io/fs.FileMode</c>.</summary>
public static class FileModeExtensions
{
    /// <summary>Reports whether the directory bit is set.</summary>
    public static bool IsDir(this FileMode mode) => (mode & FileMode.Dir) != 0;

    /// <summary>Reports whether no type bits are set.</summary>
    public static bool IsRegular(this FileMode mode) => (mode & FileMode.Type) == 0;

    /// <summary>Returns the Unix permission bits.</summary>
    public static FileMode Perm(this FileMode mode) => mode & FileMode.Perm;

    /// <summary>Returns the type bits.</summary>
    public static FileMode Type(this FileMode mode) => mode & FileMode.Type;

    /// <summary>Returns the exact Go <c>FileMode.String</c> representation.</summary>
    public static string String(this FileMode mode)
    {
        const string highBits = "dalTLDpSugct?";
        const string rwx = "rwxrwxrwx";
        var builder = new StringBuilder(10);

        for (int index = 0; index < highBits.Length; index++)
        {
            uint bit = 1u << (31 - index);
            if (((uint)mode & bit) != 0)
            {
                builder.Append(highBits[index]);
            }
        }

        if (builder.Length == 0)
        {
            builder.Append('-');
        }

        for (int index = 0; index < rwx.Length; index++)
        {
            uint bit = 1u << (8 - index);
            builder.Append(((uint)mode & bit) != 0 ? rwx[index] : '-');
        }

        return builder.ToString();
    }
}
