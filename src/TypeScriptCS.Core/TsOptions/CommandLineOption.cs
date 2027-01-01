// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/commandlineoption.go
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.TsOptions;

/// <summary>Upstream string constants for extra option validation.</summary>
internal static class CommandLineOptionExtraValidation
{
    internal const string None = "";
    internal const string Locale = "locale";
}

/// <summary>
/// Metadata describing one command-line or tsconfig option. Properties remain mutable to preserve
/// the upstream declaration objects' identity and field mutability.
/// </summary>
internal sealed class CommandLineOption
{
    internal string Name { get; set; } = string.Empty;

    internal string ShortName { get; set; } = string.Empty;

    internal CommandLineOptionKind Kind { get; set; }

    internal CommandLineOptionPathKind PathKind { get; set; } = CommandLineOptionPathKind.None;

    internal bool IsFilePath { get; set; }

    internal bool IsTSConfigOnly { get; set; }

    internal bool IsCommandLineOnly { get; set; }

    internal Message? Description { get; set; }

    /// <summary>
    /// Holds bool, string, option-local Int64 (matching Go int on the amd64 port target),
    /// <see cref="Message"/>, mainline Core enum values, or <see cref="OptionEnumValue"/> for
    /// pending Core enum types, matching the upstream any-typed value categories.
    /// </summary>
    internal object? DefaultValueDescription { get; set; }

    internal bool ShowInSimplifiedHelpView { get; set; }

    internal Message? Category { get; set; }

    internal string ExtraValidation { get; set; } = CommandLineOptionExtraValidation.None;

    /// <summary>Minimum accepted number value; Go int on amd64 is preserved as Int64.</summary>
    internal long MinValue { get; set; }

    internal bool ListPreserveFalsyValues { get; set; }

    internal CommandLineOptionNameMap? ElementOptions { get; set; }

    /// <summary>Returns deprecated enum spellings for enum options, otherwise null.</summary>
    internal HashSet<string>? DeprecatedKeys()
    {
        if (Kind != CommandLineOptionKind.Enum)
        {
            return null;
        }

        return OptionMetadata.CommandLineOptionDeprecated.TryGetValue(Name, out var keys) ? keys : null;
    }

    /// <summary>Returns the ordered enum value map for enum options, otherwise null.</summary>
    internal OptionOrderedMap<string, object>? EnumMap()
    {
        if (Kind != CommandLineOptionKind.Enum)
        {
            return null;
        }

        return OptionMetadata.CommandLineOptionEnumMap.TryGetValue(Name, out var map) ? map : null;
    }

    /// <summary>Returns the element option metadata for list options, otherwise null.</summary>
    internal CommandLineOption? Elements()
    {
        if (Kind is not (CommandLineOptionKind.List or CommandLineOptionKind.ListOrElement))
        {
            return null;
        }

        return OptionMetadata.CommandLineOptionElements.TryGetValue(Name, out var element) ? element : null;
    }

    /// <summary>Returns whether null or undefined is disallowed, matching upstream extends handling.</summary>
    internal bool DisallowNullOrUndefined() => string.Equals(Name, "extends", StringComparison.Ordinal);
}
