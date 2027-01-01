// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.TsOptions;

/// <summary>
/// Dictionary keyed by both exact option spelling and lowercase spelling, matching
/// commandLineOptionsToMap and CommandLineOptionNameMap.Get.
/// </summary>
internal sealed class CommandLineOptionNameMap
{
    private readonly Dictionary<string, CommandLineOption> _options;

    private CommandLineOptionNameMap(Dictionary<string, CommandLineOption> options)
    {
        _options = options;
    }

    internal int Count => _options.Count;

    internal static CommandLineOptionNameMap FromOptions(IEnumerable<CommandLineOption> options)
    {
        var result = new Dictionary<string, CommandLineOption>(StringComparer.Ordinal);
        foreach (var option in options)
        {
            result[option.Name] = option;
            result[option.Name.ToLowerInvariant()] = option;
        }

        return new CommandLineOptionNameMap(result);
    }

    /// <summary>Looks up the exact key, then its lowercase spelling, using ordinal comparison.</summary>
    internal CommandLineOption? Get(string name)
    {
        if (_options.TryGetValue(name, out var option))
        {
            return option;
        }

        return _options.TryGetValue(name.ToLowerInvariant(), out option) ? option : null;
    }

    internal bool ContainsKey(string key) => _options.ContainsKey(key);

    internal IReadOnlyCollection<string> Keys => _options.Keys;
}
