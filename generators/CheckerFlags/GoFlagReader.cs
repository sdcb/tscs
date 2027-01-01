// Apache-2.0 modifications for the TypeScriptCS port.
// Strict reader for checker-owned numeric enums and flags in the pinned Go source.

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Generators.CheckerFlags;

internal sealed class GoFlagReader
{
    private static readonly Regex TypePattern = new(
        @"^type\s+(?<name>[A-Za-z_]\w*)\s+(?<underlying>u?int(?:8|16|32|64)?|byte)\s*(?://.*)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex SimpleConstPattern = new(
        @"^const\s+(?<name>[A-Za-z_]\w*)\s*=\s*(?<value>-?(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|0[oO][0-7_]+|[0-9][0-9_]*))\s*(?://.*)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex SpecPattern = new(
        @"^(?<name>[A-Za-z_]\w*)(?:\s+(?<type>[A-Za-z_]\w*))?(?:\s*=\s*(?<expr>.+))?$",
        RegexOptions.CultureInvariant);

    private static readonly HashSet<string> FlagTypes = new(StringComparer.Ordinal)
    {
        "ParseFlags",
        "ContextFlags",
        "TypeFormatFlags",
        "SymbolFormatFlags",
        "ExternalEmitHelpers",
        "VarianceFlags",
        "AccessFlags",
        "NodeCheckFlags",
        "TypeFlags",
        "ObjectFlags",
        "ElementFlags",
        "IndexFlags",
        "SignatureFlags",
        "CheckMode",
        "InferenceFlags",
        "InferencePriority",
        "DeclarationMeaning",
        "DeclarationSpaces",
        "MappedTypeModifiers",
        "TypeFacts",
        "IterationUse",
        "PredicateSemantics",
        "IntersectionFlags",
        "SignatureCheckMode",
        "MinArgumentCountFlags",
        "IntersectionState",
        "RecursionFlags",
        "ExpandingFlags",
        "RelationComparisonResult",
        "JsxFlags",
    };

    private static readonly HashSet<string> AstOwnedFlagNames = new(StringComparer.Ordinal)
    {
        "CheckFlags",
        "FlowFlags",
        "FunctionFlags",
        "ModifierFlags",
        "NodeFlags",
        "OperatorPrecedenceFlags",
        "PragmaKindFlags",
        "SymbolFlags",
        "TokenFlags",
    };

    private readonly string _sourceDirectory;

    internal GoFlagReader(string sourceDirectory)
    {
        _sourceDirectory = Path.GetFullPath(sourceDirectory);
    }

    internal IReadOnlyList<FlagEnumModel> Read()
    {
        if (!Directory.Exists(_sourceDirectory))
        {
            throw new DirectoryNotFoundException($"Checker source directory was not found: {_sourceDirectory}");
        }

        string[] files = Directory
            .EnumerateFiles(_sourceDirectory, "*.go", SearchOption.TopDirectoryOnly)
            .Where(static path => !Path.GetFileName(path).EndsWith("_test.go", StringComparison.Ordinal))
            .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();
        if (files.Length == 0)
        {
            throw new InvalidDataException("No Go source files were found in the checker directory.");
        }

        var sources = files.Select(static path => new SourceFile(
            Path.GetFileName(path),
            ReadNormalizedLines(path))).ToArray();

        var simpleConstants = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
        var typeDeclarations = new Dictionary<string, GoTypeDeclaration>(StringComparer.Ordinal);
        foreach (SourceFile source in sources)
        {
            for (int lineIndex = 0; lineIndex < source.Lines.Length; lineIndex++)
            {
                string line = source.Lines[lineIndex];
                Match simpleMatch = SimpleConstPattern.Match(line);
                if (simpleMatch.Success)
                {
                    simpleConstants[simpleMatch.Groups["name"].Value] = ParseLiteral(simpleMatch.Groups["value"].Value);
                }

                Match typeMatch = TypePattern.Match(line);
                if (typeMatch.Success)
                {
                    string name = typeMatch.Groups["name"].Value;
                    var declaration = new GoTypeDeclaration(
                        name,
                        typeMatch.Groups["underlying"].Value,
                        $"internal/checker/{source.FileName}",
                        lineIndex);
                    if (!typeDeclarations.TryAdd(name, declaration))
                    {
                        throw new InvalidDataException($"Duplicate Go numeric type declaration '{name}'.");
                    }
                }
            }
        }

        var blockByType = new Dictionary<string, ParsedConstBlock>(StringComparer.Ordinal);
        foreach (SourceFile source in sources)
        {
            for (int lineIndex = 0; lineIndex < source.Lines.Length; lineIndex++)
            {
                if (!string.Equals(source.Lines[lineIndex], "const (", StringComparison.Ordinal))
                {
                    continue;
                }

                int closeIndex = FindConstBlockEnd(source.Lines, lineIndex);
                ParsedConstBlock block = ParseConstBlock(source, lineIndex, closeIndex);
                string[] numericTypes = block.Specs
                    .Where(static spec => spec.ExplicitType is not null)
                    .Select(static spec => spec.ExplicitType!)
                    .Where(typeDeclarations.ContainsKey)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (numericTypes.Length == 0)
                {
                    lineIndex = closeIndex;
                    continue;
                }

                if (numericTypes.Length != 1)
                {
                    throw new InvalidDataException(
                        $"Const block in {source.FileName}:{lineIndex + 1} contains multiple numeric enum types: " +
                        string.Join(", ", numericTypes));
                }

                string typeName = numericTypes[0];
                if (!blockByType.TryAdd(typeName, block))
                {
                    throw new InvalidDataException($"Multiple const blocks were found for enum '{typeName}'.");
                }

                lineIndex = closeIndex;
            }
        }

        var models = new List<FlagEnumModel>();
        foreach (SourceFile source in sources)
        {
            for (int lineIndex = 0; lineIndex < source.Lines.Length; lineIndex++)
            {
                Match typeMatch = TypePattern.Match(source.Lines[lineIndex]);
                if (!typeMatch.Success)
                {
                    continue;
                }

                string typeName = typeMatch.Groups["name"].Value;
                if (!blockByType.TryGetValue(typeName, out ParsedConstBlock? block))
                {
                    throw new InvalidDataException($"Numeric type '{typeName}' has no enum const block.");
                }

                GoTypeDeclaration declaration = typeDeclarations[typeName];
                FlagEnumModel model = BuildModel(source, declaration, block, simpleConstants);
                if (AstOwnedFlagNames.Contains(model.CSharpName))
                {
                    throw new InvalidDataException(
                        $"Checker enum '{model.CSharpName}' duplicates an Ast-owned flag type.");
                }

                models.Add(model);
            }
        }

        var duplicateNames = models
            .GroupBy(static model => model.CSharpName, StringComparer.Ordinal)
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicateNames is not null)
        {
            throw new InvalidDataException($"Duplicate generated enum name '{duplicateNames.Key}'.");
        }

        return models;
    }

    private static FlagEnumModel BuildModel(
        SourceFile source,
        GoTypeDeclaration declaration,
        ParsedConstBlock block,
        IReadOnlyDictionary<string, BigInteger> simpleConstants)
    {
        if (block.Specs.Count == 0)
        {
            throw new InvalidDataException($"Enum '{declaration.Name}' has no constants.");
        }

        string strippedPrefix = DeterminePrefix(declaration.Name, block.Specs);
        string cSharpName = ToPascalCase(declaration.Name);
        string cSharpUnderlying = MapUnderlying(declaration.Underlying);
        bool isExported = char.IsUpper(declaration.Name[0]);
        bool isFlags = FlagTypes.Contains(declaration.Name);
        IReadOnlyList<string> headerComments = BuildHeaderComments(source.Lines, declaration.LineIndex, block.StartLineIndex);

        var prepared = new List<PreparedMember>();
        var cSharpMemberNames = new HashSet<string>(StringComparer.Ordinal);
        string? previousExpression = null;
        for (int specIndex = 0; specIndex < block.Specs.Count; specIndex++)
        {
            RawConstSpec spec = block.Specs[specIndex];
            if (spec.Expression is not null)
            {
                previousExpression = spec.Expression;
            }

            if (previousExpression is null)
            {
                throw new InvalidDataException($"Const '{spec.Name}' has no expression to inherit.");
            }

            string suffix = spec.Name[strippedPrefix.Length..];
            string cSharpMemberName = ToPascalCase(suffix);
            if (!cSharpMemberNames.Add(cSharpMemberName))
            {
                throw new InvalidDataException(
                    $"Duplicate C# member '{cSharpMemberName}' generated for enum '{cSharpName}'.");
            }

            prepared.Add(new PreparedMember(spec, cSharpMemberName, previousExpression, specIndex));
        }

        var indexByGoName = new Dictionary<string, int>(StringComparer.Ordinal);
        var memberNames = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 0; index < prepared.Count; index++)
        {
            indexByGoName.Add(prepared[index].Spec.Name, index);
            memberNames.Add(prepared[index].Spec.Name, prepared[index].CSharpName);
        }

        var states = new EvaluationState[prepared.Count];
        var results = new ConstantResult?[prepared.Count];
        var bindings = new MemberBinding?[prepared.Count];

        MemberBinding? ResolveMember(string goName)
        {
            if (!indexByGoName.TryGetValue(goName, out int index))
            {
                return null;
            }

            if (states[index] == EvaluationState.Done)
            {
                return bindings[index];
            }

            if (states[index] == EvaluationState.Evaluating)
            {
                throw new InvalidDataException(
                    $"Cyclic constant reference involving '{goName}' in enum '{declaration.Name}'.");
            }

            states[index] = EvaluationState.Evaluating;
            PreparedMember current = prepared[index];
            ConstantResult result = GoConstantExpression.Evaluate(
                current.Expression,
                declaration,
                cSharpUnderlying,
                current.Iota,
                simpleConstants,
                memberNames,
                ResolveMember);
            results[index] = result;
            bindings[index] = new MemberBinding(current.CSharpName, result.Value);
            states[index] = EvaluationState.Done;
            return bindings[index];
        }

        var members = new List<FlagMemberModel>();
        for (int index = 0; index < prepared.Count; index++)
        {
            PreparedMember current = prepared[index];
            ResolveMember(current.Spec.Name);
            ConstantResult result = results[index]
                ?? throw new InvalidDataException($"Failed to evaluate constant '{current.Spec.Name}'.");
            members.Add(new FlagMemberModel(
                current.Spec.Name,
                current.CSharpName,
                result.CSharpExpression,
                result.Value,
                current.Spec.TrailingComment,
                current.Spec.LeadingComments,
                current.Spec.PrecededByBlankLine));
        }

        return new FlagEnumModel(
            declaration.Name,
            cSharpName,
            declaration.Underlying,
            cSharpUnderlying,
            isExported,
            isFlags,
            declaration.SourceFile,
            strippedPrefix,
            headerComments,
            members);
    }

    private static string DeterminePrefix(string typeName, IReadOnlyList<RawConstSpec> specs)
    {
        string? candidate = null;
        if (specs.All(spec => spec.Name.StartsWith(typeName, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = typeName;
        }
        else if (typeName.EndsWith("Kind", StringComparison.Ordinal) &&
                 specs.All(spec => spec.Name.StartsWith(typeName[..^4], StringComparison.Ordinal)))
        {
            candidate = typeName[..^4];
        }
        else if (string.Equals(typeName, "symbolTableID", StringComparison.Ordinal) &&
                 specs.All(static spec => spec.Name.StartsWith("stKind", StringComparison.Ordinal)))
        {
            candidate = "stKind";
        }

        if (candidate is null)
        {
            throw new InvalidDataException(
                $"Cannot determine the constant prefix for Go enum type '{typeName}'.");
        }

        foreach (RawConstSpec spec in specs)
        {
            string suffix = spec.Name[candidate.Length..];
            if (suffix.Length == 0 || !(char.IsLetter(suffix[0]) || suffix[0] == '_'))
            {
                throw new InvalidDataException(
                    $"Constant '{spec.Name}' does not have a valid suffix after prefix '{candidate}'.");
            }
        }

        return candidate;
    }

    private static string MapUnderlying(string underlying) => underlying switch
    {
        "byte" or "uint8" => "byte",
        "int8" => "sbyte",
        "int16" => "short",
        "uint16" => "ushort",
        "int" or "int32" => "int",
        "uint" or "uint32" => "uint",
        "int64" => "long",
        "uint64" => "ulong",
        _ => throw new InvalidDataException($"Unsupported numeric underlying type '{underlying}'."),
    };

    private static int FindConstBlockEnd(string[] lines, int startIndex)
    {
        for (int index = startIndex + 1; index < lines.Length; index++)
        {
            if (string.Equals(lines[index], ")", StringComparison.Ordinal))
            {
                return index;
            }
        }

        throw new InvalidDataException($"Unterminated const block at line {startIndex + 1}.");
    }

    private static ParsedConstBlock ParseConstBlock(SourceFile source, int startLineIndex, int closeLineIndex)
    {
        var specs = new List<RawConstSpec>();
        var pendingComments = new List<string>();
        bool pendingBlank = false;
        RawSpecBuilder? current = null;

        void FinalizeCurrent()
        {
            if (current is null)
            {
                return;
            }

            specs.Add(current.Build());
            current = null;
        }

        for (int lineIndex = startLineIndex + 1; lineIndex < closeLineIndex; lineIndex++)
        {
            string line = source.Lines[lineIndex];
            if (string.IsNullOrWhiteSpace(line))
            {
                pendingBlank = true;
                continue;
            }

            if (line.StartsWith("\t\t", StringComparison.Ordinal))
            {
                if (current is null)
                {
                    throw new InvalidDataException(
                        $"Continuation line has no const spec in {source.FileName}:{lineIndex + 1}.");
                }

                (string continuationsCode, string? continuationComment) = SplitInlineComment(line.Trim());
                current.AppendContinuation(continuationsCode);
                if (continuationComment is not null)
                {
                    current.SetTrailingComment(continuationComment);
                }

                continue;
            }

            if (!line.StartsWith('\t'))
            {
                throw new InvalidDataException(
                    $"Unexpected unindented line in const block at {source.FileName}:{lineIndex + 1}.");
            }

            string trimmed = line.TrimStart('\t').TrimEnd();
            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                FinalizeCurrent();
                pendingComments.Add(trimmed);
                continue;
            }

            if (trimmed.StartsWith("/*", StringComparison.Ordinal))
            {
                FinalizeCurrent();
                pendingComments.Add(ConvertBlockComment([trimmed]));
                continue;
            }

            FinalizeCurrent();
            bool precededByBlank = pendingBlank && specs.Count > 0;
            current = new RawSpecBuilder(pendingComments.ToArray(), precededByBlank);
            pendingComments.Clear();
            pendingBlank = false;

            (string code, string? trailingComment) = SplitInlineComment(trimmed);
            current.AppendContinuation(code);
            if (trailingComment is not null)
            {
                current.SetTrailingComment(trailingComment);
            }
        }

        FinalizeCurrent();
        return new ParsedConstBlock(startLineIndex, specs);
    }

    private static (string Code, string? TrailingComment) SplitInlineComment(string text)
    {
        int commentIndex = text.IndexOf("//", StringComparison.Ordinal);
        if (commentIndex < 0)
        {
            return (text.Trim(), null);
        }

        string code = text[..commentIndex].Trim();
        string comment = text[commentIndex..].TrimEnd();
        return (code, comment);
    }

    private static IReadOnlyList<string> BuildHeaderComments(
        string[] lines,
        int typeLineIndex,
        int constLineIndex)
    {
        var result = new List<string>();
        result.AddRange(ReadLeadingComments(lines, typeLineIndex));
        foreach (string comment in ReadLeadingComments(lines, constLineIndex))
        {
            if (!result.Contains(comment, StringComparer.Ordinal))
            {
                result.Add(comment);
            }
        }

        return result;
    }

    private static IReadOnlyList<string> ReadLeadingComments(string[] lines, int declarationLineIndex)
    {
        int index = declarationLineIndex - 1;
        while (index >= 0 && string.IsNullOrWhiteSpace(lines[index]))
        {
            index--;
        }

        if (index < 0)
        {
            return Array.Empty<string>();
        }

        string lastLine = lines[index].Trim();
        if (lastLine.StartsWith("//", StringComparison.Ordinal))
        {
            var comments = new List<string>();
            while (index >= 0)
            {
                string trimmed = lines[index].Trim();
                if (!trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    break;
                }

                comments.Add(trimmed);
                index--;
            }

            comments.Reverse();
            return comments;
        }

        if (lastLine.EndsWith("*/", StringComparison.Ordinal))
        {
            int end = index;
            int start = index;
            while (start >= 0 && !lines[start].Contains("/*", StringComparison.Ordinal))
            {
                start--;
            }

            if (start < 0)
            {
                return Array.Empty<string>();
            }

            return [ConvertBlockComment(lines[start..(end + 1)])];
        }

        return Array.Empty<string>();
    }

    private static string ConvertBlockComment(IReadOnlyList<string> lines)
    {
        var converted = new List<string>();
        for (int index = 0; index < lines.Count; index++)
        {
            string text = lines[index].Trim();
            if (index == 0)
            {
                text = text.StartsWith("/**", StringComparison.Ordinal)
                    ? text[3..]
                    : text.StartsWith("/*", StringComparison.Ordinal) ? text[2..] : text;
            }

            if (index == lines.Count - 1 && text.EndsWith("*/", StringComparison.Ordinal))
            {
                text = text[..^2];
            }

            text = text.Trim();
            if (text.StartsWith('*'))
            {
                text = text[1..].Trim();
            }

            if (text.Length != 0)
            {
                converted.Add("// " + text);
            }
        }

        return converted.Count == 0 ? "//" : string.Join("\n", converted);
    }

    private static string ToPascalCase(string value)
    {
        if (value.Length == 0)
        {
            throw new InvalidDataException("Cannot convert an empty Go identifier to C# PascalCase.");
        }

        return char.ToUpperInvariant(value[0]) + value[1..];
    }

    private static string[] ReadNormalizedLines(string path)
    {
        string text = File.ReadAllText(path, Encoding.UTF8)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return text.Split('\n');
    }

    private static BigInteger ParseLiteral(string literal)
    {
        string value = literal.Replace("_", string.Empty, StringComparison.Ordinal);
        bool negative = value.StartsWith('-');
        if (negative)
        {
            value = value[1..];
        }

        BigInteger result;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            result = ParseBased(value[2..], 16);
        }
        else if (value.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            result = ParseBased(value[2..], 2);
        }
        else if (value.StartsWith("0o", StringComparison.OrdinalIgnoreCase))
        {
            result = ParseBased(value[2..], 8);
        }
        else
        {
            result = BigInteger.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return negative ? -result : result;
    }

    private static BigInteger ParseBased(string digits, int radix)
    {
        BigInteger result = BigInteger.Zero;
        foreach (char digit in digits)
        {
            int numeric = digit switch
            {
                >= '0' and <= '9' => digit - '0',
                >= 'a' and <= 'f' => digit - 'a' + 10,
                >= 'A' and <= 'F' => digit - 'A' + 10,
                _ => -1,
            };
            if (numeric < 0 || numeric >= radix)
            {
                throw new InvalidDataException($"Invalid integer literal '{digits}'.");
            }

            result = result * radix + numeric;
        }

        return result;
    }

    private sealed record SourceFile(string FileName, string[] Lines);

    private sealed record ParsedConstBlock(int StartLineIndex, IReadOnlyList<RawConstSpec> Specs);

    private sealed record RawConstSpec(
        string Name,
        string? ExplicitType,
        string? Expression,
        string? TrailingComment,
        IReadOnlyList<string> LeadingComments,
        bool PrecededByBlankLine);

    private sealed record PreparedMember(
        RawConstSpec Spec,
        string CSharpName,
        string Expression,
        int Iota);

    private enum EvaluationState
    {
        Pending,
        Evaluating,
        Done,
    }

    private sealed class RawSpecBuilder
    {
        private readonly IReadOnlyList<string> _leadingComments;
        private readonly bool _precededByBlankLine;
        private readonly StringBuilder _code = new();
        private string? _trailingComment;

        internal RawSpecBuilder(IReadOnlyList<string> leadingComments, bool precededByBlankLine)
        {
            _leadingComments = leadingComments;
            _precededByBlankLine = precededByBlankLine;
        }

        internal void AppendContinuation(string code)
        {
            string trimmed = code.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            if (_code.Length != 0)
            {
                _code.Append(' ');
            }

            _code.Append(trimmed);
        }

        internal void SetTrailingComment(string comment) => _trailingComment = comment;

        internal RawConstSpec Build()
        {
            string normalized = Regex.Replace(_code.ToString(), @"\s+", " ", RegexOptions.CultureInvariant);
            Match match = SpecPattern.Match(normalized);
            if (!match.Success)
            {
                throw new InvalidDataException($"Unsupported const spec '{normalized}'.");
            }

            string? explicitType = match.Groups["type"].Success ? match.Groups["type"].Value : null;
            string? expression = match.Groups["expr"].Success ? match.Groups["expr"].Value : null;
            return new RawConstSpec(
                match.Groups["name"].Value,
                explicitType,
                expression,
                _trailingComment,
                _leadingComments,
                _precededByBlankLine);
        }
    }
}
