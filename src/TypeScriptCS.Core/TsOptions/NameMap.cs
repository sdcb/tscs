// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/namemap.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.TsOptions;

/// <summary>Case-insensitive option-name lookup with optional short-name translation.</summary>
internal sealed class NameMap
{
    private readonly OptionOrderedMap<string, CommandLineOption> _optionsNames;
    private readonly Dictionary<string, string> _shortOptionNames;

    private NameMap(
        OptionOrderedMap<string, CommandLineOption> optionsNames,
        Dictionary<string, string> shortOptionNames)
    {
        _optionsNames = optionsNames;
        _shortOptionNames = shortOptionNames;
    }

    /// <summary>Builds a name map and preserves ordered-map replacement semantics.</summary>
    internal static NameMap GetNameMapFromList(IEnumerable<CommandLineOption> optionDeclarations)
    {
        var optionsNames = new OptionOrderedMap<string, CommandLineOption>();
        var shortOptionNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in optionDeclarations)
        {
            optionsNames.Set(option.Name.ToLowerInvariant(), option);
            if (option.ShortName.Length != 0)
            {
                shortOptionNames[option.ShortName] = option.Name;
            }
        }

        return new NameMap(optionsNames, shortOptionNames);
    }

    /// <summary>Looks up an option by case-insensitive full name.</summary>
    internal CommandLineOption? Get(string name) =>
        _optionsNames.TryGetValue(name.ToLowerInvariant(), out var option) ? option : null;

    /// <summary>Looks up an option through an exact short-name match.</summary>
    internal CommandLineOption? GetFromShort(string shortName)
    {
        if (!_shortOptionNames.TryGetValue(shortName, out var name))
        {
            return null;
        }

        return Get(name);
    }

    /// <summary>
    /// Looks up a declaration from a name, optionally translating a short name. The input is
    /// lowercased before short-name lookup, matching upstream behavior.
    /// </summary>
    internal CommandLineOption? GetOptionDeclarationFromName(string optionName, bool allowShort)
    {
        optionName = optionName.ToLowerInvariant();
        if (allowShort &&
            _shortOptionNames.TryGetValue(optionName, out var mappedName) &&
            mappedName.Length != 0)
        {
            optionName = mappedName;
        }

        return Get(optionName);
    }
}
