// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go.
// Apache-2.0 modifications: validates and reads the pinned Go Unicode property tables for C# generation.

using System.Text.RegularExpressions;

namespace TypeScriptCS.Generators.RegExp;

internal sealed record UnicodePropertyAlias(string Name, string CanonicalName);

internal sealed record UnicodePropertiesDocument(
    IReadOnlyList<UnicodePropertyAlias> NonBinaryProperties,
    IReadOnlyList<string> BinaryProperties,
    IReadOnlyList<string> BinaryPropertiesOfStrings,
    IReadOnlyList<string> ScriptValues,
    IReadOnlyList<string> GeneralCategoryValues);

internal static class UnicodePropertiesReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Singleline;

    private static readonly Regex NonBinaryEntryRegex = new(
        "\"([A-Za-z][A-Za-z0-9_]*)\"\\s*:\\s*\"([A-Za-z][A-Za-z0-9_]*)\"",
        Options);

    private static readonly Regex StringLiteralRegex = new(
        "\"([A-Za-z][A-Za-z0-9_]*)\"",
        Options);

    private static readonly Regex AnyQuoteRegex = new("\"", Options);

    private static readonly Regex GeneralCategoryRegex = new(
        "\"General_Category\"\\s*:\\s*collections\\.NewSetFromItems\\((?<items>.*?)\\)\\s*,",
        Options);

    private static readonly Regex ScriptExtensionsRegex = new(
        "\"Script_Extensions\"\\s*:\\s*scriptValues\\s*,",
        Options);

    private static readonly Regex ScriptRegex = new(
        "\"Script\"\\s*:\\s*scriptValues\\s*,",
        Options);

    private static readonly Regex ValuesMapKeyRegex = new(
        "\"([A-Za-z][A-Za-z0-9_]*)\"\\s*:",
        Options);

    private static readonly (string Name, string CanonicalName)[] ExpectedNonBinaryAliases =
    [
        ("General_Category", "General_Category"),
        ("gc", "General_Category"),
        ("Script", "Script"),
        ("sc", "Script"),
        ("Script_Extensions", "Script_Extensions"),
        ("scx", "Script_Extensions"),
    ];

    internal static UnicodePropertiesDocument Read(string source)
    {
        var nonBinaryBody = ExtractDelimitedBody(
            source,
            "var nonBinaryUnicodeProperties = map[string]string{",
            '{',
            '}');
        var binaryBody = ExtractDelimitedBody(
            source,
            "var binaryUnicodeProperties = collections.NewSetFromItems(",
            '(',
            ')');
        var binaryStringsBody = ExtractDelimitedBody(
            source,
            "var binaryUnicodePropertiesOfStrings = collections.NewSetFromItems(",
            '(',
            ')');
        var scriptsBody = ExtractDelimitedBody(
            source,
            "var scriptValues = collections.NewSetFromItems(",
            '(',
            ')');
        var valuesBody = ExtractDelimitedBody(
            source,
            "var valuesOfNonBinaryUnicodeProperties = map[string]*collections.Set[string]{",
            '{',
            '}');

        var nonBinaryProperties = ReadNonBinaryProperties(nonBinaryBody);
        var binaryProperties = ReadStringSet(binaryBody, "binaryUnicodeProperties", 98);
        var binaryPropertiesOfStrings = ReadStringSet(binaryStringsBody, "binaryUnicodePropertiesOfStrings", 7);
        var scriptValues = ReadStringSet(scriptsBody, "scriptValues", 324);
        var generalCategoryValues = ReadGeneralCategoryValues(valuesBody);

        ValidateNonBinaryAliases(nonBinaryProperties);
        ValidateOrderedInventory(binaryProperties, "binaryUnicodeProperties", "ASCII", "XIDS");
        ValidateOrderedInventory(binaryPropertiesOfStrings, "binaryUnicodePropertiesOfStrings", "Basic_Emoji", "RGI_Emoji");
        ValidateOrderedInventory(scriptValues, "scriptValues", "Adlm", "Unknown");
        ValidateOrderedInventory(generalCategoryValues, "General_Category", "C", "Space_Separator");

        return new UnicodePropertiesDocument(
            nonBinaryProperties,
            binaryProperties,
            binaryPropertiesOfStrings,
            scriptValues,
            generalCategoryValues);
    }

    private static IReadOnlyList<UnicodePropertyAlias> ReadNonBinaryProperties(string body)
    {
        MatchCollection matches = NonBinaryEntryRegex.Matches(body);
        if (matches.Count != 6 || AnyQuoteRegex.Matches(body).Count != matches.Count * 4)
        {
            throw new InvalidDataException("nonBinaryUnicodeProperties must contain exactly six string pairs.");
        }

        var entries = new List<UnicodePropertyAlias>(matches.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in matches)
        {
            string name = match.Groups[1].Value;
            if (!names.Add(name))
            {
                throw new InvalidDataException($"Duplicate non-binary Unicode property alias '{name}'.");
            }

            entries.Add(new UnicodePropertyAlias(name, match.Groups[2].Value));
        }

        return entries;
    }

    private static IReadOnlyList<string> ReadStringSet(string body, string label, int expectedCount)
    {
        MatchCollection matches = StringLiteralRegex.Matches(body);
        if (matches.Count != expectedCount || AnyQuoteRegex.Matches(body).Count != expectedCount * 2)
        {
            throw new InvalidDataException($"{label} must contain exactly {expectedCount} string item(s).");
        }

        var items = new List<string>(expectedCount);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in matches)
        {
            string item = match.Groups[1].Value;
            if (!seen.Add(item))
            {
                throw new InvalidDataException($"Duplicate item '{item}' in {label}.");
            }

            items.Add(item);
        }

        return items;
    }

    private static IReadOnlyList<string> ReadGeneralCategoryValues(string valuesBody)
    {
        MatchCollection keyMatches = ValuesMapKeyRegex.Matches(valuesBody);
        string[] keys = keyMatches.Select(match => match.Groups[1].Value).ToArray();
        string[] expectedKeys = ["General_Category", "Script", "Script_Extensions"];
        if (!keys.SequenceEqual(expectedKeys, StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"valuesOfNonBinaryUnicodeProperties keys must be [{string.Join(", ", expectedKeys)}], found [{string.Join(", ", keys)}].");
        }

        Match generalCategoryMatch = GeneralCategoryRegex.Match(valuesBody);
        Match scriptMatch = ScriptRegex.Match(valuesBody);
        Match scriptExtensionsMatch = ScriptExtensionsRegex.Match(valuesBody);
        if (!generalCategoryMatch.Success || !scriptMatch.Success || !scriptExtensionsMatch.Success)
        {
            throw new InvalidDataException("valuesOfNonBinaryUnicodeProperties must map General_Category to inline values and Script/Script_Extensions to scriptValues.");
        }

        if (!(generalCategoryMatch.Index < scriptMatch.Index && scriptMatch.Index < scriptExtensionsMatch.Index))
        {
            throw new InvalidDataException("valuesOfNonBinaryUnicodeProperties entries are out of upstream order.");
        }

        MatchCollection itemMatches = StringLiteralRegex.Matches(generalCategoryMatch.Groups["items"].Value);
        if (itemMatches.Count != 80)
        {
            throw new InvalidDataException($"General_Category must contain exactly 80 values, found {itemMatches.Count}.");
        }

        var items = new List<string>(itemMatches.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in itemMatches)
        {
            string item = match.Groups[1].Value;
            if (!seen.Add(item))
            {
                throw new InvalidDataException($"Duplicate General_Category value '{item}'.");
            }

            items.Add(item);
        }

        return items;
    }

    private static void ValidateNonBinaryAliases(IReadOnlyList<UnicodePropertyAlias> actual)
    {
        if (actual.Count != ExpectedNonBinaryAliases.Length)
        {
            throw new InvalidDataException("Unexpected non-binary Unicode property alias count.");
        }

        for (var index = 0; index < ExpectedNonBinaryAliases.Length; index++)
        {
            if (actual[index] != new UnicodePropertyAlias(
                    ExpectedNonBinaryAliases[index].Name,
                    ExpectedNonBinaryAliases[index].CanonicalName))
            {
                throw new InvalidDataException(
                    $"Unexpected non-binary Unicode property alias at index {index}: {actual[index].Name} -> {actual[index].CanonicalName}.");
            }
        }
    }

    private static void ValidateOrderedInventory(
        IReadOnlyList<string> values,
        string label,
        string expectedFirst,
        string expectedLast)
    {
        if (!string.Equals(values[0], expectedFirst, StringComparison.Ordinal)
            || !string.Equals(values[^1], expectedLast, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{label} endpoints must be '{expectedFirst}' and '{expectedLast}', found '{values[0]}' and '{values[^1]}'.");
        }
    }

    private static string ExtractDelimitedBody(string source, string marker, char openDelimiter, char closeDelimiter)
    {
        int markerIndex = source.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            throw new InvalidDataException($"Upstream declaration not found: {marker}");
        }

        int openIndex = markerIndex + marker.Length - 1;
        if (openIndex < 0 || source[openIndex] != openDelimiter)
        {
            throw new InvalidDataException($"Expected '{openDelimiter}' after upstream declaration: {marker}");
        }

        var depth = 0;
        for (var index = openIndex; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment while reading Unicode properties.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '"' or '\'' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while reading Unicode properties.");
                }

                continue;
            }

            if (current == openDelimiter)
            {
                depth++;
            }
            else if (current == closeDelimiter)
            {
                depth--;
                if (depth == 0)
                {
                    return source[(openIndex + 1)..index];
                }
            }
        }

        throw new InvalidDataException($"Unterminated upstream declaration: {marker}");
    }
}
