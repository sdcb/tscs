// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/kind_generated.go, internal/ast/flow.go, and internal/ast/kind_stringer_generated.go.
// Apache-2.0 modifications: parsed the Go definitions and stringer metadata for C# generation.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Generators.Kinds;

internal sealed record KindMember(
    string GoName,
    string CsName,
    string Expression,
    int? Value,
    bool IsAlias,
    bool IsFlowMember,
    IReadOnlyList<string> LeadingComments,
    string? InlineComment);

internal sealed record KindTypeAlias(string GoName, IReadOnlyList<string> MemberGoNames);

internal sealed record ParsedKindSources(
    IReadOnlyList<KindMember> EnumMembers,
    IReadOnlyList<KindMember> ConstantAliases,
    IReadOnlyList<KindTypeAlias> TypeAliases,
    IReadOnlyList<string> GoStringNames,
    int CountValue,
    int MaxValue);

internal static partial class UpstreamKindReader
{
    internal const string SourceVersion = "microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7";

    [GeneratedRegex(@"\bKind(?<name>[A-Z][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex KindIdentifierRegex();

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*Kind$", RegexOptions.CultureInvariant)]
    private static partial Regex TypeAliasRegex();

    [GeneratedRegex(@"_ = x\[([A-Za-z_][A-Za-z0-9_]*)-(\d+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex StringerAssertRegex();

    internal static ParsedKindSources Read(string sourceDirectory)
    {
        var kindPath = Path.Combine(sourceDirectory, "kind_generated.go");
        var flowPath = Path.Combine(sourceDirectory, "flow.go");
        var stringerPath = Path.Combine(sourceDirectory, "kind_stringer_generated.go");

        var kindText = File.ReadAllText(kindPath);
        var flowText = File.ReadAllText(flowPath);
        var stringerText = File.ReadAllText(stringerPath);

        var generatedMembers = ParseKindConstants(kindText, kindPath);
        var typeAliases = ParseTypeAliases(kindText, kindPath);
        var countMember = generatedMembers.SingleOrDefault(member => member.GoName == "KindCount")
            ?? throw new InvalidDataException("kind_generated.go does not declare KindCount.");
        if (countMember.Value is not int countValue)
        {
            throw new InvalidDataException("KindCount must have a numeric value.");
        }

        var flowMembers = ParseFlowKinds(flowText, flowPath, countValue);
        var goStringNames = ParseStringer(stringerText, stringerPath);

        var regularMembers = generatedMembers.Where(member => !member.IsAlias).ToList();
        var aliases = generatedMembers.Where(member => member.IsAlias).ToList();
        var numericMembers = regularMembers.Concat(flowMembers).ToList();

        ValidateNumericMembers(numericMembers, goStringNames);
        ValidateConstantAliases(aliases, numericMembers);
        ValidateTypeAliases(typeAliases, regularMembers);
        ValidateAllNamesAreUnique(numericMembers, aliases);

        var maxValue = numericMembers.Max(member => member.Value!.Value);
        return new ParsedKindSources(
            regularMembers.Concat(flowMembers).ToList(),
            aliases,
            typeAliases,
            goStringNames,
            countValue,
            maxValue);
    }

    private static IReadOnlyList<KindMember> ParseKindConstants(string source, string path)
    {
        var lines = SplitLines(source);
        var start = FindBlockStart(lines, "const (", path);
        var end = FindBlockEnd(lines, start, path);
        var members = new List<KindMember>();
        var leadingComments = new List<string>();
        var implicitExpressionIsIota = false;
        var specIndex = 0;

        for (var lineIndex = start + 1; lineIndex < end; lineIndex++)
        {
            var trimmed = lines[lineIndex].Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                leadingComments.Add(trimmed[2..].Trim());
                continue;
            }

            var (code, inlineComment) = SplitInlineComment(trimmed);
            var equalsIndex = code.IndexOf('=');
            var declaration = equalsIndex >= 0 ? code[..equalsIndex].Trim() : code.Trim();
            var rawExpression = equalsIndex >= 0 ? code[(equalsIndex + 1)..].Trim() : string.Empty;
            var declarationParts = declaration.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (declarationParts.Length == 0 || !declarationParts[0].StartsWith("Kind", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"{path}:{lineIndex + 1}: expected a Kind constant declaration.");
            }

            if (declarationParts.Length > 1 && declarationParts[1] != "Kind")
            {
                throw new InvalidDataException($"{path}:{lineIndex + 1}: unexpected declared type '{declarationParts[1]}'.");
            }

            var goName = declarationParts[0];
            var csName = StripKindPrefix(goName);
            string expression;
            int? value;
            bool isAlias;

            if (rawExpression.Length == 0)
            {
                if (!implicitExpressionIsIota)
                {
                    throw new InvalidDataException($"{path}:{lineIndex + 1}: implicit iota without a preceding iota expression.");
                }

                value = specIndex;
                expression = value.Value.ToString(CultureInfo.InvariantCulture);
                isAlias = false;
            }
            else if (rawExpression == "iota")
            {
                implicitExpressionIsIota = true;
                value = specIndex;
                expression = value.Value.ToString(CultureInfo.InvariantCulture);
                isAlias = false;
            }
            else
            {
                value = null;
                expression = RewriteKindExpression(rawExpression, path, lineIndex + 1);
                isAlias = true;
            }

            members.Add(new KindMember(
                goName,
                csName,
                expression,
                value,
                isAlias,
                IsFlowMember: false,
                leadingComments.ToArray(),
                inlineComment));
            leadingComments.Clear();
            specIndex++;
        }

        return members;
    }

    private static IReadOnlyList<KindTypeAlias> ParseTypeAliases(string source, string path)
    {
        var lines = SplitLines(source);
        var constStart = FindBlockStart(lines, "const (", path);
        var constEnd = FindBlockEnd(lines, constStart, path);
        var aliases = new List<KindTypeAlias>();
        var start = -1;

        for (var lineIndex = constEnd + 1; lineIndex < lines.Length; lineIndex++)
        {
            if (lines[lineIndex].Trim() == "type (")
            {
                start = lineIndex;
                break;
            }
        }

        if (start < 0)
        {
            throw new InvalidDataException($"{path}: missing Go type alias block.");
        }

        var end = FindBlockEnd(lines, start, path);
        for (var lineIndex = start + 1; lineIndex < end; lineIndex++)
        {
            var trimmed = lines[lineIndex].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var (code, comment) = SplitInlineComment(trimmed);
            var match = TypeAliasRegex().Match(code);
            if (!match.Success)
            {
                throw new InvalidDataException($"{path}:{lineIndex + 1}: expected a Go type alias to Kind.");
            }

            if (string.IsNullOrEmpty(comment))
            {
                throw new InvalidDataException($"{path}:{lineIndex + 1}: type alias has no member list comment.");
            }

            var members = comment.Split('|', StringSplitOptions.TrimEntries);
            if (members.Length == 0 || members.Any(member => !Regex.IsMatch(member, @"^Kind[A-Z][A-Za-z0-9_]*$")))
            {
                throw new InvalidDataException($"{path}:{lineIndex + 1}: invalid type alias member list.");
            }

            aliases.Add(new KindTypeAlias(match.Groups["name"].Value, members));
        }

        return aliases;
    }

    private static IReadOnlyList<KindMember> ParseFlowKinds(string source, string path, int countValue)
    {
        var lines = SplitLines(source);
        var flowMembers = new List<KindMember>();
        var seenFlowBlock = false;

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            if (lines[lineIndex].Trim() != "const (")
            {
                continue;
            }

            var end = FindBlockEnd(lines, lineIndex, path);
            if (!lines[(lineIndex + 1)..end].Any(line => line.TrimStart().StartsWith("kind", StringComparison.Ordinal)))
            {
                lineIndex = end;
                continue;
            }

            seenFlowBlock = true;
            int? flowBase = null;
            var implicitFlowIota = false;
            var specIndex = 0;

            for (var blockLine = lineIndex + 1; blockLine < end; blockLine++)
            {
                var trimmed = lines[blockLine].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                var (code, inlineComment) = SplitInlineComment(trimmed);
                var equalsIndex = code.IndexOf('=');
                var declaration = equalsIndex >= 0 ? code[..equalsIndex].Trim() : code.Trim();
                var rawExpression = equalsIndex >= 0 ? code[(equalsIndex + 1)..].Trim() : string.Empty;
                var declarationParts = declaration.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var goName = declarationParts[0];

                if (!goName.StartsWith("kind", StringComparison.Ordinal))
                {
                    specIndex++;
                    continue;
                }

                int value;
                if (rawExpression.Length > 0)
                {
                    if (rawExpression != "KindCount + 1 + iota")
                    {
                        throw new InvalidDataException(
                            $"{path}:{blockLine + 1}: unsupported flow Kind expression '{rawExpression}'.");
                    }

                    flowBase = countValue + 1;
                    implicitFlowIota = true;
                    value = flowBase.Value + specIndex;
                }
                else
                {
                    if (!implicitFlowIota || flowBase is null)
                    {
                        throw new InvalidDataException($"{path}:{blockLine + 1}: implicit flow Kind without iota expression.");
                    }

                    value = flowBase.Value + specIndex;
                }

                flowMembers.Add(new KindMember(
                    goName,
                    StripKindPrefix(goName),
                    value.ToString(CultureInfo.InvariantCulture),
                    value,
                    IsAlias: false,
                    IsFlowMember: true,
                    Array.Empty<string>(),
                    string.IsNullOrEmpty(inlineComment) ? null : inlineComment));
                specIndex++;
            }

            lineIndex = end;
        }

        if (!seenFlowBlock)
        {
            throw new InvalidDataException($"{path}: missing synthetic flow Kind block.");
        }

        return flowMembers;
    }

    private static IReadOnlyList<string> ParseStringer(string source, string path)
    {
        var nameMatch = Regex.Match(
            source,
            @"const _Kind_name = ""(?<value>(?:[^""\\]|\\.)*)""",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        var indexMatch = Regex.Match(
            source,
            @"var _Kind_index = \[\.\.\.\]uint16\{(?<value>[^}]*)\}",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        if (!nameMatch.Success || !indexMatch.Success)
        {
            throw new InvalidDataException($"{path}: missing generated stringer name table or index table.");
        }

        var concatenatedNames = UnescapeGoString(nameMatch.Groups["value"].Value, path);
        var indexParts = indexMatch.Groups["value"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var indexes = indexParts.Select(part =>
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                throw new InvalidDataException($"{path}: invalid stringer index '{part}'.");
            }

            return index;
        }).ToArray();

        if (indexes.Length < 2 || indexes[0] != 0 || indexes[^1] != concatenatedNames.Length)
        {
            throw new InvalidDataException($"{path}: stringer indexes do not span the name table.");
        }

        var names = new List<string>(indexes.Length - 1);
        for (var index = 0; index < indexes.Length - 1; index++)
        {
            if (indexes[index] > indexes[index + 1])
            {
                throw new InvalidDataException($"{path}: stringer indexes are not monotonic.");
            }

            var name = concatenatedNames[indexes[index]..indexes[index + 1]];
            if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            {
                throw new InvalidDataException($"{path}: stringer name '{name}' is not an ASCII Go identifier.");
            }

            names.Add(name);
        }

        var assertions = StringerAssertRegex().Matches(source)
            .ToDictionary(match => match.Groups[1].Value, match => int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        if (assertions.Count != names.Count)
        {
            throw new InvalidDataException($"{path}: stringer assertions do not cover every Kind value.");
        }

        for (var value = 0; value < names.Count; value++)
        {
            if (!assertions.TryGetValue(names[value], out var assertedValue) || assertedValue != value)
            {
                throw new InvalidDataException($"{path}: stringer assertion mismatch for value {value}.");
            }
        }

        const string fallback = "return \"Kind(\" + strconv.FormatInt(int64(i), 10) + \")\"";
        if (!source.Contains("if i < 0 || idx >= len(_Kind_index)-1", StringComparison.Ordinal)
            || !source.Contains(fallback, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{path}: unexpected Go Kind.String() fallback contract.");
        }

        return names;
    }

    private static void ValidateNumericMembers(IReadOnlyList<KindMember> numericMembers, IReadOnlyList<string> goStringNames)
    {
        if (numericMembers.Count != goStringNames.Count)
        {
            throw new InvalidDataException(
                $"Numeric Kind member count ({numericMembers.Count}) differs from stringer name count ({goStringNames.Count}).");
        }

        for (var expected = 0; expected < numericMembers.Count; expected++)
        {
            var matches = numericMembers.Where(member => member.Value == expected).ToList();
            if (matches.Count != 1)
            {
                throw new InvalidDataException($"Expected exactly one Kind member with value {expected}, found {matches.Count}.");
            }

            if (matches[0].GoName != goStringNames[expected])
            {
                throw new InvalidDataException(
                    $"Kind value {expected}: source name '{matches[0].GoName}' differs from stringer name '{goStringNames[expected]}'.");
            }
        }
    }

    private static void ValidateConstantAliases(IReadOnlyList<KindMember> aliases, IReadOnlyList<KindMember> numericMembers)
    {
        var knownNames = numericMembers.Select(member => member.CsName).ToHashSet(StringComparer.Ordinal);
        foreach (var alias in aliases)
        {
            if (Regex.IsMatch(alias.Expression, @"\bKind", RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"Constant alias {alias.GoName} still contains a Go Kind prefix.");
            }

            foreach (Match match in IdentifierRegex().Matches(alias.Expression))
            {
                if (!knownNames.Contains(match.Value))
                {
                    throw new InvalidDataException(
                        $"Constant alias {alias.GoName} references unknown Kind member '{match.Value}'.");
                }
            }

            knownNames.Add(alias.CsName);
        }
    }

    private static void ValidateTypeAliases(IReadOnlyList<KindTypeAlias> aliases, IReadOnlyList<KindMember> regularMembers)
    {
        var knownMembers = regularMembers
            .Where(member => !member.IsAlias)
            .Select(member => member.GoName)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var alias in aliases)
        {
            foreach (var member in alias.MemberGoNames)
            {
                if (!knownMembers.Contains(member))
                {
                    throw new InvalidDataException($"Type alias {alias.GoName} references unknown Kind '{member}'.");
                }
            }
        }
    }

    private static void ValidateAllNamesAreUnique(
        IReadOnlyList<KindMember> numericMembers,
        IReadOnlyList<KindMember> aliases)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in numericMembers.Concat(aliases))
        {
            if (!names.Add(member.CsName))
            {
                throw new InvalidDataException($"Duplicate C# Kind member name '{member.CsName}'.");
            }
        }
    }

    private static string RewriteKindExpression(string expression, string path, int lineNumber)
    {
        var rewritten = KindIdentifierRegex().Replace(
            expression,
            match => match.Groups["name"].Value);
        if (Regex.IsMatch(rewritten, @"\bKind[A-Z][A-Za-z0-9_]*\b"))
        {
            throw new InvalidDataException($"{path}:{lineNumber}: failed to rewrite Go Kind identifier.");
        }

        return rewritten;
    }

    private static string StripKindPrefix(string goName)
    {
        if (goName.StartsWith("Kind", StringComparison.Ordinal) && goName.Length > 4)
        {
            return goName[4..];
        }

        if (goName.StartsWith("kind", StringComparison.Ordinal) && goName.Length > 4)
        {
            return char.ToUpperInvariant(goName[4]) + goName[5..];
        }

        throw new InvalidDataException($"Cannot strip Kind prefix from '{goName}'.");
    }

    private static (string Code, string Comment) SplitInlineComment(string line)
    {
        var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
        if (commentIndex < 0)
        {
            return (line.Trim(), string.Empty);
        }

        return (line[..commentIndex].Trim(), line[(commentIndex + 2)..].Trim());
    }

    private static string UnescapeGoString(string value, string path)
    {
        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }

            index++;
            if (index >= value.Length)
            {
                throw new InvalidDataException($"{path}: trailing escape in stringer name table.");
            }

            builder.Append(value[index] switch
            {
                'a' => '\a',
                'b' => '\b',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'v' => '\v',
                '\\' => '\\',
                '"' => '"',
                '\'' => '\'',
                _ => throw new InvalidDataException($"{path}: unsupported escape '\\{value[index]}' in stringer name table."),
            });
        }

        return builder.ToString();
    }

    private static string[] SplitLines(string source) =>
        source.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

    private static int FindBlockStart(string[] lines, string header, string path)
    {
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].Trim() == header)
            {
                return index;
            }
        }

        throw new InvalidDataException($"{path}: missing block '{header}'.");
    }

    private static int FindBlockEnd(string[] lines, int start, string path)
    {
        for (var index = start + 1; index < lines.Length; index++)
        {
            if (lines[index].Trim() == ")")
            {
                return index;
            }
        }

        throw new InvalidDataException($"{path}:{start + 1}: unterminated block.");
    }
}
