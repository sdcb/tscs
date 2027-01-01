// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/commandlineoption.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.TsOptions;

/// <summary>Path handling category for a command-line option value.</summary>
/// <remarks>The underlying byte preserves the upstream uint8 width and numeric values.</remarks>
internal enum CommandLineOptionPathKind : byte
{
    None = 0,
    File = 1,
    Directory = 2,
    FileOrDirectory = 3,
    SourceMapLocation = 4,
    FileSpec = 5,
    PathPattern = 6,
    ResolvedPathPattern = 7,
    ConfigLocator = 8,
}

internal static class CommandLineOptionPathKindExtensions
{
    /// <summary>Returns whether the path kind denotes a rooted path.</summary>
    internal static bool IsRooted(this CommandLineOptionPathKind kind) => kind is
        CommandLineOptionPathKind.File or
        CommandLineOptionPathKind.Directory or
        CommandLineOptionPathKind.FileOrDirectory or
        CommandLineOptionPathKind.ResolvedPathPattern;

    /// <summary>Returns whether the path kind denotes a filesystem path.</summary>
    internal static bool IsFileSystemPath(this CommandLineOptionPathKind kind) => kind is
        CommandLineOptionPathKind.File or
        CommandLineOptionPathKind.Directory or
        CommandLineOptionPathKind.FileOrDirectory;
}
