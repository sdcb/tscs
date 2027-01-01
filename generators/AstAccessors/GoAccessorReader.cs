// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.
// Apache-2.0 modifications: reads Go shared Node accessors and the existing AST schema directly.

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TypeScriptCS.AstAccessors;

internal sealed partial class GoAccessorReader
{
    private static readonly string[] RequiredAstGoAccessors =
    [
        "ParameterList", "Parameters", "Decorators", "Body", "Text", "Expression", "RawText",
        "ArgumentList", "Arguments", "TypeArgumentList", "TypeArguments", "TypeParameterList",
        "TypeParameters", "MemberList", "Members", "StatementList", "Statements", "CanHaveStatements",
        "ModifierFlags", "ModifierNodes", "Type", "Initializer", "TagName", "PropertyName",
        "PropertyNameOrName", "IsTypeOnly", "CommentList", "Comments", "Label", "Attributes", "Children",
        "ModuleSpecifier", "ImportClause", "Statement", "PropertyList", "Properties", "ElementList",
        "Elements", "PostfixToken", "QuestionToken", "QuestionDotToken", "TypeExpression", "ClassName",
        "IterChildren",
    ];

    private static readonly string[] RequiredGeneratedAccessors =
    [
        "CaseOrDefaultClauseData", "FlowNodeData", "DeclarationData", "ExportableData",
        "LocalsContainerData", "FunctionLikeData", "ClassLikeData", "BodyData", "LiteralLikeData",
        "TemplateLiteralLikeData", "Name", "Modifiers",
    ];

    private static readonly HashSet<string> SwitchAccessorNames = new(StringComparer.Ordinal)
    {
        "Text", "Expression", "RawText", "ArgumentList", "TypeArgumentList", "TypeParameterList",
        "MemberList", "StatementList", "CanHaveStatements", "Type", "Initializer", "TagName",
        "PropertyName", "IsTypeOnly", "CommentList", "Label", "Attributes", "Children", "ModuleSpecifier",
        "ImportClause", "Statement", "PropertyList", "ElementList", "PostfixToken", "QuestionToken",
        "QuestionDotToken", "TypeExpression", "ClassName", "CaseOrDefaultClauseData", "FlowNodeData",
        "DeclarationData", "ExportableData", "LocalsContainerData", "FunctionLikeData", "ClassLikeData",
        "BodyData", "LiteralLikeData", "TemplateLiteralLikeData", "Name", "Modifiers",
    };

    private readonly string _sourceDirectory;
    private readonly string _schemaPath;

    public GoAccessorReader(string sourceDirectory, string schemaPath)
    {
        _sourceDirectory = sourceDirectory;
        _schemaPath = schemaPath;
    }

    public AccessorDocument Read()
    {
        var astGoPath = Path.Combine(_sourceDirectory, "ast.go");
        var generatedGoPath = Path.Combine(_sourceDirectory, "ast_generated.go");
        if (!File.Exists(astGoPath) || !File.Exists(generatedGoPath))
        {
            throw new GeneratorException(
                $"Expected ast.go and ast_generated.go under '{_sourceDirectory}'.");
        }

        var astGo = File.ReadAllText(astGoPath);
        var generatedGo = File.ReadAllText(generatedGoPath);
        var functions = new List<GoFunctionInfo>();
        functions.AddRange(ReadNodeFunctions(astGo, "ast.go"));
        functions.AddRange(ReadNodeFunctions(generatedGo, "ast_generated.go"));
        var functionMap = functions.ToDictionary(function => function.Name, StringComparer.Ordinal);

        foreach (var name in RequiredAstGoAccessors)
        {
            if (!functionMap.ContainsKey(name))
            {
                throw new GeneratorException($"Missing Go Node accessor '{name}' in ast.go.");
            }
        }

        foreach (var name in RequiredGeneratedAccessors)
        {
            if (!functionMap.TryGetValue(name, out var function)
                || function.FileName != "ast_generated.go")
            {
                throw new GeneratorException(
                    $"Missing generated Go Node accessor '{name}' in ast_generated.go.");
            }
        }

        var dispatchTables = ParseDispatchTables(generatedGo);
        var switches = new Dictionary<string, SwitchAccessorInfo>(StringComparer.Ordinal);
        foreach (var name in SwitchAccessorNames)
        {
            switches[name] = ParseSwitchAccessor(functionMap[name], dispatchTables);
        }

        var schema = ReadSchema(_schemaPath);
        var casts = ParseCasts(functions, schema);
        ValidateGuardSources(astGo);

        return new AccessorDocument
        {
            Functions = functionMap,
            SwitchAccessors = switches,
            Casts = casts,
            Schema = schema,
        };
    }

    private static List<GoFunctionInfo> ReadNodeFunctions(string source, string fileName)
    {
        var result = new List<GoFunctionInfo>();
        var position = 0;
        while (position < source.Length)
        {
            var lineEnd = source.IndexOf('\n', position);
            if (lineEnd < 0)
            {
                lineEnd = source.Length;
            }

            var line = source[position..lineEnd].TrimEnd('\r');
            if (line.StartsWith("func (n *Node) ", StringComparison.Ordinal))
            {
                var open = source.IndexOf('{', position);
                if (open < 0 || open > lineEnd)
                {
                    throw new GeneratorException($"Cannot find body for '{line}' in {fileName}.");
                }

                var close = FindMatchingBrace(source, open);
                var signature = line[..line.IndexOf('{', StringComparison.Ordinal)].TrimEnd();
                const string prefix = "func (n *Node) ";
                var nameEnd = signature.IndexOf('(', prefix.Length);
                if (nameEnd < 0)
                {
                    throw new GeneratorException($"Cannot parse signature '{signature}'.");
                }

                var name = signature[prefix.Length..nameEnd];
                var paramsEnd = signature.IndexOf(')', nameEnd);
                if (paramsEnd < 0)
                {
                    throw new GeneratorException($"Cannot parse signature '{signature}'.");
                }

                var returnType = signature[(paramsEnd + 1)..].Trim();
                var body = source[(open + 1)..close];
                result.Add(new GoFunctionInfo(fileName, name, returnType, body));
                position = close + 1;
                continue;
            }

            position = lineEnd + 1;
        }

        return result;
    }

    private static int FindMatchingBrace(string source, int openIndex)
    {
        var depth = 0;
        var state = GoScanState.Normal;
        for (var index = openIndex; index < source.Length; index++)
        {
            var current = source[index];
            var next = index + 1 < source.Length ? source[index + 1] : '\0';
            switch (state)
            {
                case GoScanState.Normal:
                    if (current == '/' && next == '/')
                    {
                        state = GoScanState.LineComment;
                        index++;
                    }
                    else if (current == '/' && next == '*')
                    {
                        state = GoScanState.BlockComment;
                        index++;
                    }
                    else if (current == '"')
                    {
                        state = GoScanState.DoubleQuoted;
                    }
                    else if (current == '\'')
                    {
                        state = GoScanState.SingleQuoted;
                    }
                    else if (current == '`')
                    {
                        state = GoScanState.Raw;
                    }
                    else if (current == '{')
                    {
                        depth++;
                    }
                    else if (current == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return index;
                        }
                    }

                    break;
                case GoScanState.LineComment:
                    if (current == '\n')
                    {
                        state = GoScanState.Normal;
                    }

                    break;
                case GoScanState.BlockComment:
                    if (current == '*' && next == '/')
                    {
                        state = GoScanState.Normal;
                        index++;
                    }

                    break;
                case GoScanState.DoubleQuoted:
                case GoScanState.SingleQuoted:
                    if (current == '\\')
                    {
                        index++;
                    }
                    else if ((state == GoScanState.DoubleQuoted && current == '"')
                        || (state == GoScanState.SingleQuoted && current == '\''))
                    {
                        state = GoScanState.Normal;
                    }

                    break;
                case GoScanState.Raw:
                    if (current == '`')
                    {
                        state = GoScanState.Normal;
                    }

                    break;
            }
        }

        throw new GeneratorException("Unbalanced brace while scanning Go source.");
    }

    private static Dictionary<string, Dictionary<int, List<string>>> ParseDispatchTables(string source)
    {
        var tables = new Dictionary<string, Dictionary<int, List<string>>>(StringComparer.Ordinal);
        foreach (Match tableMatch in DispatchTableRegex().Matches(source))
        {
            var name = "node" + tableMatch.Groups["name"].Value;
            var map = new Dictionary<int, List<string>>();
            foreach (Match entry in DispatchEntryRegex().Matches(tableMatch.Groups["body"].Value))
            {
                var kind = entry.Groups["kind"].Value;
                var number = int.Parse(entry.Groups["number"].Value, CultureInfo.InvariantCulture);
                if (!map.TryGetValue(number, out var kinds))
                {
                    kinds = [];
                    map.Add(number, kinds);
                }

                kinds.Add(kind);
            }

            tables.Add(name, map);
        }

        return tables;
    }

    private static SwitchAccessorInfo ParseSwitchAccessor(
        GoFunctionInfo function,
        IReadOnlyDictionary<string, Dictionary<int, List<string>>> dispatchTables)
    {
        var switchMatch = SwitchRegex().Match(function.Body);
        if (!switchMatch.Success)
        {
            throw new GeneratorException($"Go accessor '{function.Name}' does not contain a Kind switch.");
        }

        var open = function.Body.IndexOf('{', switchMatch.Index);
        var close = FindMatchingBrace(function.Body, open);
        var switchBody = function.Body[(open + 1)..close];
        Dictionary<int, List<string>>? dispatch = null;
        var dispatchMatch = DispatchExpressionRegex().Match(switchMatch.Groups["expr"].Value);
        if (dispatchMatch.Success)
        {
            var tableName = dispatchMatch.Groups["name"].Value;
            if (!dispatchTables.TryGetValue(tableName, out dispatch))
            {
                throw new GeneratorException(
                    $"Go accessor '{function.Name}' references unknown dispatch table '{tableName}'.");
            }
        }
        else if (!switchMatch.Groups["expr"].Value.Contains("n.Kind", StringComparison.Ordinal))
        {
            throw new GeneratorException(
                $"Go accessor '{function.Name}' switches on unsupported expression "
                + $"'{switchMatch.Groups["expr"].Value.Trim()}'.");
        }

        var matches = SwitchLabelRegex().Matches(switchBody);
        var branches = new List<SwitchBranch>();
        string? defaultReturn = null;
        for (var index = 0; index < matches.Count; index++)
        {
            var match = matches[index];
            var end = index + 1 < matches.Count ? matches[index + 1].Index : switchBody.Length;
            var block = switchBody[(match.Index + match.Length)..end];
            var label = match.Groups["label"].Value.Trim();
            var returnMatch = ReturnRegex().Match(block);
            var returnExpression = returnMatch.Success
                ? returnMatch.Groups["expr"].Value.Trim().TrimEnd(';')
                : null;
            if (label == "default")
            {
                defaultReturn = returnExpression;
                continue;
            }

            if (returnExpression is null)
            {
                throw new GeneratorException(
                    $"Go accessor '{function.Name}' has a case without a return statement.");
            }

            if (!label.StartsWith("case ", StringComparison.Ordinal))
            {
                throw new GeneratorException($"Unsupported switch label '{label}' in '{function.Name}'.");
            }

            var kinds = new List<string>();
            foreach (var token in label[5..].Split(','))
            {
                var value = token.Trim();
                if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    if (dispatch is null || !dispatch.TryGetValue(number, out var mapped))
                    {
                        throw new GeneratorException(
                            $"Cannot resolve dispatch case {number} in '{function.Name}'.");
                    }

                    kinds.AddRange(mapped);
                }
                else if (value.StartsWith("Kind", StringComparison.Ordinal))
                {
                    kinds.Add(value);
                }
                else
                {
                    throw new GeneratorException(
                        $"Unsupported case label '{value}' in '{function.Name}'.");
                }
            }

            branches.Add(new SwitchBranch(kinds, returnExpression));
        }

        if (defaultReturn is null
            && Regex.IsMatch(
                function.Body[(close + 1)..],
                @"(?m)^[ \t]*return[ \t]+nil[ \t]*\r?$",
                RegexOptions.CultureInvariant))
        {
            defaultReturn = "nil";
        }

        if (branches.Count == 0)
        {
            throw new GeneratorException($"Go accessor '{function.Name}' has no Kind cases.");
        }

        return new SwitchAccessorInfo(function.Name, branches, defaultReturn);
    }

    private static List<TypeCastInfo> ParseCasts(
        IReadOnlyList<GoFunctionInfo> functions,
        AccessorSchema schema)
    {
        var casts = new List<TypeCastInfo>();
        foreach (var function in functions)
        {
            if (!function.Name.StartsWith("As", StringComparison.Ordinal)
                || function.Name == "AsMutable")
            {
                continue;
            }

            if (function.Name == "AsNode")
            {
                casts.Add(new TypeCastInfo(function.Name, "Node", [], null, true));
                continue;
            }

            var targetMatch = CastTargetRegex().Match(function.Body);
            if (!targetMatch.Success)
            {
                throw new GeneratorException($"Cannot parse cast target in '{function.Name}'.");
            }

            var target = targetMatch.Groups["target"].Value;
            if (target is not ("FlowSwitchClauseData" or "FlowReduceLabelData")
                && !schema.NodeNames.Contains(target))
            {
                throw new GeneratorException(
                    $"Cast '{function.Name}' targets ungenerated type '{target}'.");
            }

            var panicMatch = PanicLiteralRegex().Match(function.Body);
            if (!panicMatch.Success)
            {
                throw new GeneratorException($"Cast '{function.Name}' has no panic message.");
            }

            var kinds = new List<string>();
            var singleKind = SingleKindCheckRegex().Match(function.Body);
            if (singleKind.Success)
            {
                kinds.Add(NormalizeKind(singleKind.Groups["kind"].Value));
            }
            else
            {
                var switchMatch = DirectKindSwitchRegex().Match(function.Body);
                if (!switchMatch.Success)
                {
                    throw new GeneratorException($"Cannot parse kind checks in cast '{function.Name}'.");
                }

                var open = function.Body.IndexOf('{', switchMatch.Index);
                var close = FindMatchingBrace(function.Body, open);
                var switchBody = function.Body[(open + 1)..close];
                foreach (Match label in CaseLabelRegex().Matches(switchBody))
                {
                    foreach (var token in label.Groups["kinds"].Value.Split(','))
                    {
                        var kind = NormalizeKind(token.Trim());
                        if (!kind.StartsWith("Kind", StringComparison.Ordinal))
                        {
                            throw new GeneratorException(
                                $"Unsupported kind '{kind}' in cast '{function.Name}'.");
                        }

                        kinds.Add(kind);
                    }
                }
            }

            if (kinds.Count == 0)
            {
                throw new GeneratorException($"Cast '{function.Name}' has no permitted kinds.");
            }

            foreach (var kind in kinds)
            {
                if (!schema.AllKinds.Contains(kind)
                    && kind is not ("KindFlowSwitchClauseData" or "KindFlowReduceLabelData"))
                {
                    throw new GeneratorException(
                        $"Cast '{function.Name}' uses kind '{kind}' absent from the AST schema.");
                }
            }

            casts.Add(new TypeCastInfo(
                function.Name,
                target,
                kinds,
                panicMatch.Groups["message"].Value,
                false));
        }

        if (casts.Count != 196)
        {
            throw new GeneratorException(
                $"Expected 196 Go As* accessors (including AsNode), found {casts.Count}.");
        }

        return casts;
    }

    private static AccessorSchema ReadSchema(string path)
    {
        if (!File.Exists(path))
        {
            throw new GeneratorException($"AST schema '{path}' does not exist.");
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var nodesElement = document.RootElement.GetProperty("nodes");
        var nodes = new List<SchemaNodeInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var allKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var nodeElement in nodesElement.EnumerateArray())
        {
            var name = nodeElement.GetProperty("name").GetString()
                ?? throw new GeneratorException("AST schema node has no name.");
            names.Add(name);
            var kinds = new List<string>();
            var seenKinds = new HashSet<string>(StringComparer.Ordinal);
            if (nodeElement.TryGetProperty("guards", out var guardsElement))
            {
                foreach (var guard in guardsElement.EnumerateArray())
                {
                    foreach (var kindElement in guard.GetProperty("kinds").EnumerateArray())
                    {
                        var kind = kindElement.GetString()
                            ?? throw new GeneratorException($"Node '{name}' has a null guard kind.");
                        if (seenKinds.Add(kind))
                        {
                            kinds.Add(kind);
                        }

                        allKinds.Add(kind);
                    }
                }
            }

            var children = new List<SchemaChildInfo>();
            if (nodeElement.TryGetProperty("children", out var childrenElement))
            {
                foreach (var child in childrenElement.EnumerateArray())
                {
                    children.Add(new SchemaChildInfo(
                        child.GetProperty("visitor").GetString()
                            ?? throw new GeneratorException($"Node '{name}' has a null child visitor."),
                        child.GetProperty("expression").GetString()
                            ?? throw new GeneratorException($"Node '{name}' has a null child expression.")));
                }
            }

            string? delegated = null;
            if (nodeElement.TryGetProperty("delegatedChildren", out var delegatedElement)
                && delegatedElement.ValueKind != JsonValueKind.Null)
            {
                delegated = delegatedElement.GetString();
                if (delegated != "forEachChild_JSDocParameterOrPropertyTag")
                {
                    throw new GeneratorException(
                        $"Unsupported delegated child traversal '{delegated}' on '{name}'.");
                }
            }

            nodes.Add(new SchemaNodeInfo(name, kinds, children, delegated));
        }

        if (nodes.Count != 193 || !names.Contains("SourceFile"))
        {
            throw new GeneratorException(
                $"Expected 193 concrete AST schema nodes including SourceFile, found {nodes.Count}.");
        }

        return new AccessorSchema
        {
            Nodes = nodes,
            NodeNames = names,
            AllKinds = allKinds,
        };
    }

    private static void ValidateGuardSources(string astGo)
    {
        string[] required =
        [
            "IsDeclarationNode", "IsLocalsContainer", "IsTypeOrJSTypeAliasDeclaration",
            "IsImportDeclarationOrJSImportDeclaration", "IsAnyExportAssignment",
            "IsArrayLiteralOrObjectLiteralDestructuringPattern",
        ];
        foreach (var name in required)
        {
            if (!Regex.IsMatch(
                astGo,
                $@"(?m)^func {Regex.Escape(name)}\(",
                RegexOptions.CultureInvariant))
            {
                throw new GeneratorException($"Missing Go structural guard '{name}' in ast.go.");
            }
        }
    }

    private static string NormalizeKind(string kind)
    {
        return kind switch
        {
            "kindFlowSwitchClauseData" => "KindFlowSwitchClauseData",
            "kindFlowReduceLabelData" => "KindFlowReduceLabelData",
            _ => kind,
        };
    }

    private enum GoScanState
    {
        Normal,
        LineComment,
        BlockComment,
        DoubleQuoted,
        SingleQuoted,
        Raw,
    }

    [GeneratedRegex(
        @"var\s+node(?<name>[A-Za-z0-9_]+Dispatch)\s*=\s*\[[^\]]*\]uint8\s*\{(?<body>[^}]*)\}",
        RegexOptions.CultureInvariant)]
    private static partial Regex DispatchTableRegex();

    [GeneratedRegex(@"(?<kind>Kind[A-Za-z0-9_]+)\s*:\s*(?<number>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex DispatchEntryRegex();

    [GeneratedRegex(@"switch\s+(?<expr>[^{\r\n]+)\{", RegexOptions.CultureInvariant)]
    private static partial Regex SwitchRegex();

    [GeneratedRegex(@"(?<name>node[A-Za-z0-9_]+Dispatch)\[n\.Kind\]", RegexOptions.CultureInvariant)]
    private static partial Regex DispatchExpressionRegex();

    [GeneratedRegex(
        @"(?m)^[ \t]*(?<label>case[ \t]+[^:\r\n]+|default)[ \t]*:[ \t]*\r?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SwitchLabelRegex();

    [GeneratedRegex(@"\breturn\s+(?<expr>[^\r\n;]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ReturnRegex();

    [GeneratedRegex(@"return\s+\(\*(?<target>[A-Za-z0-9_]+)\)\(unsafe\.Pointer\(n\)\)", RegexOptions.CultureInvariant)]
    private static partial Regex CastTargetRegex();

    [GeneratedRegex(@"panic\(""(?<message>[^""]+)""\)", RegexOptions.CultureInvariant)]
    private static partial Regex PanicLiteralRegex();

    [GeneratedRegex(@"if\s+n\.Kind\s*!=\s*(?<kind>(?:Kind|kind)[A-Za-z0-9_]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SingleKindCheckRegex();

    [GeneratedRegex(@"switch\s+n\.Kind\s*\{", RegexOptions.CultureInvariant)]
    private static partial Regex DirectKindSwitchRegex();

    [GeneratedRegex(@"case\s+(?<kinds>Kind[A-Za-z0-9_]+(?:\s*,\s*Kind[A-Za-z0-9_]+)*):", RegexOptions.CultureInvariant)]
    private static partial Regex CaseLabelRegex();

}
