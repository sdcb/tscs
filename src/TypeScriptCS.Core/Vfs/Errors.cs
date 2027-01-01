// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/vfs.go, and Go standard-library io/fs and internal/oserror.
// Apache-2.0 modifications: represented Go sentinel error values as stable
// exception instances and provided errors.Is-style unwrapping by identity.

namespace TypeScriptCS.Vfs;

/// <summary>Represents an error value returned by a VFS operation.</summary>
public class VfsError : Exception
{
    /// <summary>Initializes an error with the supplied message.</summary>
    public VfsError(string message)
        : base(message)
    {
    }

    /// <summary>Initializes an error with the supplied message and wrapped cause.</summary>
    public VfsError(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Holds the sentinel errors re-exported by the Go <c>vfs</c> package.</summary>
public static class Errors
{
    /// <summary>The path argument is invalid.</summary>
    public static readonly VfsError ErrInvalid = new("invalid argument");

    /// <summary>The operation is not permitted.</summary>
    public static readonly VfsError ErrPermission = new("permission denied");

    /// <summary>The file already exists.</summary>
    public static readonly VfsError ErrExist = new("file already exists");

    /// <summary>The file does not exist.</summary>
    public static readonly VfsError ErrNotExist = new("file does not exist");

    /// <summary>The file is already closed.</summary>
    public static readonly VfsError ErrClosed = new("file already closed");

    /// <summary>Stops all remaining files and directories without returning an error from <see cref="Vfs.WalkDir"/>.</summary>
    public static readonly VfsError SkipAll = new("skip everything and stop the walk");

    /// <summary>Skips the current directory, or the remaining siblings for a non-directory.</summary>
    public static readonly VfsError SkipDir = new("skip this directory");

    /// <summary>
    /// Reports whether <paramref name="err"/> is, or wraps through its inner
    /// exception chain, the sentinel <paramref name="target"/>.
    /// </summary>
    public static bool Is(Exception? err, Exception target)
    {
        ArgumentNullException.ThrowIfNull(target);

        for (Exception? current = err; current is not null; current = current.InnerException)
        {
            if (ReferenceEquals(current, target))
            {
                return true;
            }

            if (current is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    if (Is(inner, target))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
