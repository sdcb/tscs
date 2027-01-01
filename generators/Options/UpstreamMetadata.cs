// Apache-2.0 modifications for the TypeScriptCS port.
// Reads upstream option metadata and the immutable numeric definitions it references.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Generators.Options;

internal sealed record CoreEnumValue(
    string TypeName,
    string MemberName,
    long NumericValue,
    int BitWidth);

internal static class UpstreamFiles
{
    internal const string Version = "v7.1.2";
    internal const string Commit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

    internal static readonly IReadOnlyDictionary<string, string> ExpectedSha256 =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tsoptions/declarations_generated.go"] = "b9c0543e63355cd67b44b47779177b6223801ebe5527950246c90d2c6ef8b98d",
            ["diagnostics/diagnostics_generated.go"] = "9107be662f4894f2cba78aacebc3ce55ab909c613a76985b1f36036e9f31f9f8",
            ["core/options_generated.go"] = "d27196daa7e5d5e1bd57a68c68ba6e678208514135cdb37ce957d6c3c7f2acd8",
            ["core/tristate.go"] = "0e0a4dbe70e80b031f85988ae78c19ba3e3eeaa0d631aaa55cf0fbb48b80ede0",
        };

    internal static string ReadNormalized(string internalRoot, string relativePath)
    {
        if (!ExpectedSha256.TryGetValue(relativePath, out var expectedHash))
        {
            throw new InvalidOperationException($"No pinned hash exists for '{relativePath}'.");
        }

        var path = Path.Combine(internalRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Upstream Go source was not found: {path}", path);
        }

        var text = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        var actualHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Upstream file '{relativePath}' does not match pinned TypeScript {Version} ({Commit}). " +
                $"Expected SHA-256 {expectedHash}, got {actualHash}. " +
                "Review the upstream change and update the generator deliberately.");
        }

        return text;
    }
}

internal static class UpstreamDiagnosticsReader
{
    private static readonly Regex MessagePattern = new(
        """^var (?<name>[A-Za-z0-9_]+) = &Message\{""",
        RegexOptions.CultureInvariant);

    internal static IReadOnlyList<string> ReadReferencedSymbols(
        string source,
        IReadOnlySet<string> referencedSymbols)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        foreach (var line in source.Split('\n'))
        {
            var match = MessagePattern.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var name = match.Groups["name"].Value;
            if (referencedSymbols.Contains(name) && found.Add(name))
            {
                ordered.Add(name);
            }
        }

        var missing = referencedSymbols.Where(symbol => !found.Contains(symbol)).OrderBy(symbol => symbol).ToArray();
        if (missing.Length != 0)
        {
            throw new InvalidDataException(
                $"Referenced diagnostics were not found upstream: [{string.Join(", ", missing)}].");
        }

        return ordered;
    }
}

internal static class DiagnosticCatalogReader
{
    private static readonly Regex MemberPattern = new(
        @"^\s*public static readonly Message (?<name>[A-Za-z_][A-Za-z0-9_]*) = new\(",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    internal static IReadOnlySet<string> ReadMemberNames(string source)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in MemberPattern.Matches(source))
        {
            names.Add(match.Groups["name"].Value);
        }

        if (names.Count == 0)
        {
            throw new InvalidDataException("No DiagnosticMessages members were found in the mainline generated diagnostics source.");
        }

        return names;
    }
}

internal static class UpstreamCoreEnumReader
{
    private static readonly HashSet<string> SupportedTypes = new(StringComparer.Ordinal)
    {
        "Tristate",
        "ModuleDetectionKind",
        "ModuleKind",
        "ModuleResolutionKind",
        "NewLineKind",
        "ScriptTarget",
        "JsxEmit",
    };

    private static readonly Regex TypePattern = new(
        @"^type\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s+(?<underlying>[A-Za-z_][A-Za-z0-9_]*)\s*$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ConstLinePattern = new(
        @"^(?<name>[A-Za-z_][A-Za-z0-9_]*)(?:\s+(?<type>[A-Za-z_][A-Za-z0-9_]*))?(?:\s*=\s*(?<expr>.+))?$",
        RegexOptions.CultureInvariant);

    internal static IReadOnlyDictionary<string, CoreEnumValue> Read(params string[] sources)
    {
        var bitWidths = new Dictionary<string, int>(StringComparer.Ordinal);
        var values = new Dictionary<string, CoreEnumValue>(StringComparer.Ordinal);
        var rawAliases = new List<(string TypeName, string Name, string Expr, int Width)>();

        foreach (var source in sources)
        {
            var lines = source.Split('\n');
            var inConstBlock = false;
            var currentType = string.Empty;
            var iota = 0;
            string? previousExpr = null;

            foreach (var rawLine in lines)
            {
                var line = StripLineComment(rawLine).Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var typeMatch = TypePattern.Match(line);
                if (!inConstBlock && typeMatch.Success)
                {
                    var typeName = typeMatch.Groups["name"].Value;
                    if (!SupportedTypes.Contains(typeName))
                    {
                        continue;
                    }

                    var underlying = typeMatch.Groups["underlying"].Value;
                    bitWidths[typeName] = underlying switch
                    {
                        "byte" or "uint8" => 8,
                        "int16" or "uint16" => 16,
                        "int32" or "uint32" => 32,
                        "int" or "uint" or "int64" or "uint64" => 64,
                        _ => throw new InvalidDataException($"Unsupported underlying enum type '{underlying}' for {typeName}."),
                    };
                    continue;
                }

                if (!inConstBlock && line == "const (")
                {
                    inConstBlock = true;
                    currentType = string.Empty;
                    iota = 0;
                    previousExpr = null;
                    continue;
                }

                if (!inConstBlock)
                {
                    continue;
                }

                if (line == ")")
                {
                    inConstBlock = false;
                    iota = 0;
                    previousExpr = null;
                    continue;
                }

                var constMatch = ConstLinePattern.Match(line);
                if (!constMatch.Success)
                {
                    throw new InvalidDataException($"Unsupported const declaration line: {line}");
                }

                var explicitType = constMatch.Groups["type"].Success
                    ? constMatch.Groups["type"].Value
                    : null;
                if (explicitType is not null)
                {
                    currentType = explicitType;
                }

                var expr = constMatch.Groups["expr"].Success
                    ? constMatch.Groups["expr"].Value.Trim()
                    : previousExpr ?? "iota";
                previousExpr = expr;

                if (!SupportedTypes.Contains(currentType) ||
                    !bitWidths.TryGetValue(currentType, out var width))
                {
                    iota++;
                    continue;
                }

                var constName = constMatch.Groups["name"].Value;
                if (expr == "iota")
                {
                    values[constName] = new CoreEnumValue(currentType, constName, iota, width);
                }
                else if (long.TryParse(expr, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                {
                    values[constName] = new CoreEnumValue(currentType, constName, number, width);
                }
                else
                {
                    rawAliases.Add((currentType, constName, expr, width));
                }

                iota++;
            }
        }

        foreach (var alias in rawAliases)
        {
            var expression = alias.Expr;
            if (expression.StartsWith("iota", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unsupported enum alias expression '{expression}' for {alias.Name}.");
            }

            if (long.TryParse(expression, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                values[alias.Name] = new CoreEnumValue(alias.TypeName, alias.Name, number, alias.Width);
            }
            else if (values.TryGetValue(expression, out var target) &&
                     string.Equals(target.TypeName, alias.TypeName, StringComparison.Ordinal))
            {
                values[alias.Name] = new CoreEnumValue(alias.TypeName, alias.Name, target.NumericValue, alias.Width);
            }
            else
            {
                throw new InvalidDataException(
                    $"Unable to resolve enum alias '{alias.Name} = {expression}' in {alias.TypeName}.");
            }
        }

        return values;
    }

    private static string StripLineComment(string line)
    {
        var comment = line.IndexOf("//", StringComparison.Ordinal);
        return comment >= 0 ? line[..comment] : line;
    }
}
