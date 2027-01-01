// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go and
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
// Apache-2.0 modifications: public, immutable source-file listing and diagnostic snapshots.

using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Public.Projects;

/// <summary>Describes the outcome of loading one project configuration for file listing.</summary>
public enum ProjectFilesStatus
{
    /// <summary>The configuration was parsed and the source-loading graph was built.</summary>
    Loaded = 0,

    /// <summary>The specified project path or its directory's tsconfig.json file does not exist.</summary>
    ConfigurationNotFound = 1,

    /// <summary>The configuration exists but could not be read by the project loader.</summary>
    ConfigurationUnreadable = 2,

    /// <summary>No tsconfig.json was found while searching the current directory and its ancestors.</summary>
    ConfigurationSearchFailed = 3,
}

/// <summary>Stores one localized English message in a flattened diagnostic chain.</summary>
public sealed class ProjectDiagnosticMessage
{
    /// <summary>Initializes an immutable message node.</summary>
    public ProjectDiagnosticMessage(string text, IReadOnlyList<ProjectDiagnosticMessage>? children = null)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Children = children ?? Array.Empty<ProjectDiagnosticMessage>();
    }

    /// <summary>Gets the message text printed at this chain level.</summary>
    public string Text { get; }

    /// <summary>Gets child messages printed one indentation level deeper.</summary>
    public IReadOnlyList<ProjectDiagnosticMessage> Children { get; }
}

/// <summary>
/// Stores a detached diagnostic snapshot with UTF-8 byte offsets and the
/// upstream line and UTF-16 character displayed by the command-line writer.
/// </summary>
public sealed class ProjectDiagnostic
{
    internal ProjectDiagnostic(
        string? fileName,
        int pos,
        int end,
        int code,
        Category category,
        string source,
        string message,
        int line,
        int character,
        IReadOnlyList<ProjectDiagnosticMessage> messageChain)
    {
        FileName = fileName;
        Pos = pos;
        End = end;
        Code = code;
        Category = category;
        Source = source;
        Message = message;
        Line = line;
        Character = character;
        MessageChain = messageChain;
    }

    /// <summary>Gets the normalized source path, or null for a global diagnostic.</summary>
    public string? FileName { get; }

    /// <summary>Gets the inclusive start offset in UTF-8 bytes.</summary>
    public int Pos { get; }

    /// <summary>Gets the exclusive end offset in UTF-8 bytes.</summary>
    public int End { get; }

    /// <summary>Gets the numeric TypeScript diagnostic code.</summary>
    public int Code { get; }

    /// <summary>Gets the diagnostic severity category.</summary>
    public Category Category { get; }

    /// <summary>Gets the custom diagnostic prefix, or an empty string for the default TS prefix.</summary>
    public string Source { get; }

    /// <summary>Gets the localized English root message without its message chain.</summary>
    public string Message { get; }

    /// <summary>Gets the zero-based line for a file diagnostic, or zero for a global diagnostic.</summary>
    public int Line { get; }

    /// <summary>Gets the zero-based UTF-16 character offset on <see cref="Line"/>.</summary>
    public int Character { get; }

    /// <summary>Gets the ordered English message chain attached to this diagnostic.</summary>
    public IReadOnlyList<ProjectDiagnosticMessage> MessageChain { get; }
}

/// <summary>Stores the ordered files and diagnostics produced by the source-loading stage.</summary>
public sealed class ProjectFilesResult
{
    internal ProjectFilesResult(
        ProjectFilesStatus status,
        IReadOnlyList<string> fileNames,
        IReadOnlyList<ProjectDiagnostic> diagnostics)
    {
        Status = status;
        FileNames = fileNames;
        Diagnostics = diagnostics;
    }

    /// <summary>Gets whether loading produced a graph or failed before graph construction.</summary>
    public ProjectFilesStatus Status { get; }

    /// <summary>Gets the normalized absolute source paths in upstream program order.</summary>
    public IReadOnlyList<string> FileNames { get; }

    /// <summary>Gets the sorted, deduplicated diagnostics reported before the file list.</summary>
    public IReadOnlyList<ProjectDiagnostic> Diagnostics { get; }
}
