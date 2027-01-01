// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/commandlineoption.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.TsOptions;

/// <summary>
/// The value category of a command-line option. Upstream models this as a string
/// alias; <see cref="CommandLineOptionKindExtensions.GetValue"/> preserves the
/// exact upstream string spelling. Zero is intentionally not a valid member,
/// matching the empty-string zero value upstream.
/// </summary>
internal enum CommandLineOptionKind
{
    String = 1,
    Number = 2,
    Boolean = 3,
    Object = 4,
    List = 5,
    ListOrElement = 6,
    Enum = 7,
}

internal static class CommandLineOptionKindExtensions
{
    /// <summary>Returns the exact lowercase value used by the Go port.</summary>
    internal static string GetValue(this CommandLineOptionKind kind) => kind switch
    {
        CommandLineOptionKind.String => "string",
        CommandLineOptionKind.Number => "number",
        CommandLineOptionKind.Boolean => "boolean",
        CommandLineOptionKind.Object => "object",
        CommandLineOptionKind.List => "list",
        CommandLineOptionKind.ListOrElement => "listOrElement",
        CommandLineOptionKind.Enum => "enum",
        _ => string.Empty,
    };
}
