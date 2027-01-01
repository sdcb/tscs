// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// internal/ast/ast.go and internal/ast/ast_generated.go.
// Apache-2.0 modifications: structural reader for the TypeScriptCS AST generator.

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.AstGenerator;

internal sealed class GoAstReader
{
    private static readonly Regex AliasLine = new(
        @"^[ \t]*(\w+)[ \t]*=[ \t]*(\w+)(?:[ \t]*//[ \t]*(.*?))?[ \t]*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex FactoryFunctionPattern = new(
        @"^func \(f \*NodeFactory\) (New\w+|Update\w+)\(([^)]*)\) \*Node \{",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex GuardFunction = new(
        @"^func (Is\w+)\(node \*Node\) bool \{",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex StructStart = new(
        @"^type (\w+) struct[ \t]*",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex KindToken = new(
        @"\bKind[A-Z][A-Za-z0-9_]*\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex NodeHeading = new(
        @"^// ([A-Za-z0-9_]+)\n// ─+",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private readonly string _sourceDirectory;
    private readonly Dictionary<string, string> _arenaTargets = new(StringComparer.Ordinal);
    private string _ast = "";
    private string _generated = "";

    public GoAstReader(string sourceDirectory)
    {
        _sourceDirectory = Path.GetFullPath(sourceDirectory);
    }

    public AstSchema Read()
    {
        var astPath = Path.Combine(_sourceDirectory, "ast.go");
        var generatedPath = Path.Combine(_sourceDirectory, "ast_generated.go");
        EnsureFile(astPath);
        EnsureFile(generatedPath);

        var astBytes = File.ReadAllBytes(astPath);
        var generatedBytes = File.ReadAllBytes(generatedPath);
        _ast = Normalize(Encoding.UTF8.GetString(astBytes));
        _generated = Normalize(Encoding.UTF8.GetString(generatedBytes));
        foreach (Match match in Regex.Matches(
                     _generated,
                     @"(?m)^[ \t]*(\w+Arena)[ \t]+core\.Arena\[(\w+)\]",
                     RegexOptions.CultureInvariant))
        {
            _arenaTargets[match.Groups[1].Value] = match.Groups[2].Value;
        }

        var nodeHeader = RequireStructure(_ast, "Node", "ast.go");
        var supportNames = new[] { "NodeList", "ModifierList", "NodeFactoryHooks" };
        var support = supportNames
            .Select(name => RequireStructure(_ast, name, "ast.go"))
            .ToList();

        var baseStructures = ReadBaseStructures();
        var baseMap = baseStructures.ToDictionary(item => item.Name, StringComparer.Ordinal);
        var closure = new Dictionary<string, List<FieldDefinition>>(StringComparer.Ordinal)
        {
            ["NodeBase"] = new(),
        };

        var pending = new List<int>();
        for (var index = 1; index < baseStructures.Count; index++)
        {
            pending.Add(index);
        }

        while (pending.Count > 0)
        {
            var progressed = false;
            for (var pendingIndex = 0; pendingIndex < pending.Count;)
            {
                var index = pending[pendingIndex];
                var item = baseStructures[index];
                if (!item.Embeds.All(embed => closure.ContainsKey(embed)))
                {
                    pendingIndex++;
                    continue;
                }

                var effective = FlattenFields(item.Name, item.Embeds, item.Fields, baseMap, closure);
                baseStructures[index] = new StructureDefinition
                {
                    Name = item.Name,
                    Source = item.Source,
                    Embeds = item.Embeds,
                    Fields = item.Fields,
                    EffectiveFields = effective,
                };
                closure[item.Name] = effective;
                pending.RemoveAt(pendingIndex);
                progressed = true;
            }

            if (!progressed)
            {
                var unresolved = string.Join(", ", pending.Select(index => baseStructures[index].Name));
                throw new GeneratorException($"Unresolved or cyclic base structures: {unresolved}.");
            }
        }

        nodeHeader = new StructureDefinition
        {
            Name = nodeHeader.Name,
            Source = nodeHeader.Source,
            Embeds = nodeHeader.Embeds,
            Fields = nodeHeader.Fields,
            EffectiveFields = nodeHeader.Fields,
        };
        var supportClosure = new Dictionary<string, List<FieldDefinition>>(StringComparer.Ordinal);
        for (var index = 0; index < support.Count; index++)
        {
            var item = support[index];
            var effective = FlattenFields(item.Name, item.Embeds, item.Fields, baseMap, supportClosure);
            support[index] = new StructureDefinition
            {
                Name = item.Name,
                Source = item.Source,
                Embeds = item.Embeds,
                Fields = item.Fields,
                EffectiveFields = effective,
            };
            supportClosure[item.Name] = effective;
        }

        var nodeAliases = ReadAliases(
            ExtractBetween(_generated, "// Node type aliases", "// Node union aliases"),
            "Node");
        var listAliases = ReadAliases(
            ExtractBetween(_generated, "// Node type aliases", "// Node union aliases"),
            "NodeList");
        var unionAliases = ReadAliases(
            ExtractBetween(_generated, "// Node union aliases", "// Token\n// ─"),
            "Node");

        var nodes = ReadNodes(baseMap, closure);
        Validate(nodeHeader, support, baseStructures, nodeAliases, listAliases, unionAliases, nodes);

        return new AstSchema
        {
            Source = new SourceInfo
            {
                FileSha256 = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["internal/ast/ast.go"] = Sha256(astBytes),
                    ["internal/ast/ast_generated.go"] = Sha256(generatedBytes),
                },
            },
            NodeHeader = nodeHeader,
            SupportStructures = support,
            BaseStructures = baseStructures,
            NodeAliases = nodeAliases,
            ListAliases = listAliases,
            UnionAliases = unionAliases,
            Nodes = nodes,
        };
    }

    private List<StructureDefinition> ReadBaseStructures()
    {
        var section = ExtractBetween(
            _generated,
            "// Base struct definitions",
            "// Node type aliases");
        var parsed = ParseStructures(section, "ast_generated.go");
        var result = new List<StructureDefinition>
        {
            new()
            {
                Name = "NodeBase",
                Source = "ast.go",
                Embeds = new(),
                Fields = new(),
                EffectiveFields = new(),
            },
        };
        result.AddRange(parsed);
        return result;
    }

    private List<NodeDefinition> ReadNodes(
        Dictionary<string, StructureDefinition> baseMap,
        Dictionary<string, List<FieldDefinition>> closure)
    {
        var startMarker = "// Token\n// ─";
        var endMarker = "// ForEachChild dispatch";
        var start = IndexOfRequired(_generated, startMarker);
        var end = IndexOfRequired(_generated, endMarker);
        var body = _generated[start..end];
        var headings = NodeHeading.Matches(body);
        if (headings.Count == 0)
        {
            throw new GeneratorException("No generated AST node headings were found.");
        }

        var sourceFile = RequireStructure(_ast, "SourceFile", "ast.go");
        var astFactories = ParseFactoryFunctions(_ast);
        var nodes = new List<NodeDefinition>();

        for (var index = 0; index < headings.Count; index++)
        {
            var heading = headings[index];
            var name = heading.Groups[1].Value;
            var sectionEnd = index + 1 < headings.Count ? headings[index + 1].Index : body.Length;
            var section = body[heading.Index..sectionEnd];

            StructureDefinition structure;
            if (name == "SourceFile")
            {
                structure = sourceFile;
            }
            else
            {
                structure = ParseStructure(section, name, "ast_generated.go");
            }

            var effective = FlattenFields(
                structure.Name,
                structure.Embeds,
                structure.Fields,
                baseMap,
                closure);

            var factories = name == "SourceFile"
                ? astFactories
                    .Where(item => item.Name is "NewSourceFile" or "UpdateSourceFile")
                    .ToList()
                : ParseFactoryFunctions(section);
            var constructors = new List<ConstructorDefinition>();
            var updaters = new List<string>();
            foreach (var factory in factories)
            {
                if (factory.Name.StartsWith("New", StringComparison.Ordinal))
                {
                    constructors.Add(ToConstructor(factory, structure.Name, _arenaTargets));
                }
                else
                {
                    updaters.Add(factory.Name);
                }
            }

            var guards = ReadGuards(section);
            if (name == "Token")
            {
                var tokenGuard = guards.Single(guard => guard.Name == "IsToken");
                constructors = constructors
                    .Select(constructor => constructor.Name == "NewToken"
                        ? CopyConstructorWithKinds(constructor, tokenGuard.Kinds)
                        : constructor)
                    .ToList();
            }

            var (children, delegated) = ReadChildren(
                name == "SourceFile" ? _ast : section,
                structure.Name);
            nodes.Add(new NodeDefinition
            {
                Name = structure.Name,
                Source = structure.Source,
                Embeds = structure.Embeds,
                Fields = structure.Fields,
                EffectiveFields = effective,
                Constructors = constructors,
                Updaters = updaters,
                Guards = guards,
                Children = children,
                DelegatedChildren = delegated,
                VisitEachChild = ReadVisitEachChild(section, structure.Name),
            });
        }

        return nodes;
    }

    private static List<FieldDefinition> FlattenFields(
        string owner,
        List<string> embeds,
        List<FieldDefinition> directFields,
        Dictionary<string, StructureDefinition> baseMap,
        Dictionary<string, List<FieldDefinition>> closure)
    {
        var result = new List<FieldDefinition>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var embed in embeds)
        {
            List<FieldDefinition> inherited;
            if (!closure.TryGetValue(embed, out inherited!))
            {
                if (!baseMap.ContainsKey(embed))
                {
                    throw new GeneratorException($"Unknown embedded base '{embed}' on '{owner}'.");
                }

                throw new GeneratorException($"Base '{embed}' used by '{owner}' has not been resolved.");
            }

            foreach (var field in inherited)
            {
                if (!names.Add(field.Name))
                {
                    throw new GeneratorException($"Duplicate inherited field '{field.Name}' on '{owner}'.");
                }

                result.Add(field);
            }
        }

        foreach (var field in directFields)
        {
            if (!names.Add(field.Name))
            {
                throw new GeneratorException($"Duplicate field '{field.Name}' on '{owner}'.");
            }

            result.Add(new FieldDefinition
            {
                Name = field.Name,
                GoType = field.GoType,
                Optional = field.Optional,
                Exported = field.Exported,
                Origin = owner,
            });
        }

        return result;
    }

    private static List<AliasDefinition> ReadAliases(string section, string expectedTarget)
    {
        var result = new List<AliasDefinition>();
        foreach (Match match in AliasLine.Matches(section))
        {
            var target = match.Groups[2].Value;
            if (!string.Equals(target, expectedTarget, StringComparison.Ordinal))
            {
                continue;
            }

            var description = match.Groups[3].Success ? match.Groups[3].Value.Trim() : null;
            result.Add(new AliasDefinition
            {
                Name = match.Groups[1].Value,
                Target = target,
                Description = string.IsNullOrEmpty(description) ? null : description,
            });
        }

        return result;
    }

    private static List<FactoryFunction> ParseFactoryFunctions(string text)
    {
        var result = new List<FactoryFunction>();
        foreach (Match match in FactoryFunctionPattern.Matches(text))
        {
            var openBrace = match.Index + match.Length - 1;
            var body = ExtractBraceBlock(text, openBrace);
            result.Add(new FactoryFunction(
                match.Groups[1].Value,
                match.Groups[2].Value.Trim(),
                body));
        }

        return result;
    }

    private static ConstructorDefinition ToConstructor(
        FactoryFunction factory,
        string nodeName,
        Dictionary<string, string> arenaTargets)
    {
        var parameters = ParseParameters(factory.ParameterText);
        var kinds = ReadConstructorKinds(factory, nodeName);
        string allocation;
        if (factory.Name == "NewToken")
        {
            allocation = "dispatch";
        }
        else if (Regex.IsMatch(factory.Body, @"\bf\.\w+Arena\.New\("))
        {
            allocation = "arena";
        }
        else if (Regex.IsMatch(factory.Body, @"(?m)^\s*data\s*:=\s*&[A-Za-z0-9_]+\{\}"))
        {
            allocation = "heap";
        }
        else
        {
            throw new GeneratorException($"Unrecognized allocation in {factory.Name} for {nodeName}.");
        }

        var dispatch = new List<ConstructorDispatch>();
        string? defaultNode = null;
        if (factory.Name == "NewToken")
        {
            (dispatch, defaultNode) = ReadTokenDispatch(factory.Body, arenaTargets);
        }

        return new ConstructorDefinition
        {
            Name = factory.Name,
            Parameters = parameters,
            Kinds = kinds,
            Dispatch = dispatch,
            DefaultNode = defaultNode,
            Assignments = ReadAssignments(factory.Body),
            DefaultTokens = ReadDefaultTokens(factory.Body),
            PostNodeMutations = ReadPostNodeMutations(factory.Body),
            Allocation = allocation,
            IncrementsTextCount = factory.Body.Contains("f.textCount++", StringComparison.Ordinal),
        };
    }

    private static List<FieldAssignment> ReadAssignments(string body)
    {
        var assignments = new List<FieldAssignment>();
        foreach (var rawLine in body.Split('\n'))
        {
            var match = Regex.Match(
                rawLine.Trim(),
                @"^data\.(\w+)\s*=\s*(.+)$",
                RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                continue;
            }

            assignments.Add(new FieldAssignment
            {
                Field = match.Groups[1].Value,
                Expression = Regex.Replace(match.Groups[2].Value.Trim(), @"\s+", " "),
            });
        }

        return assignments;
    }

    private static List<DefaultTokenInitialization> ReadDefaultTokens(string body)
    {
        var result = new List<DefaultTokenInitialization>();
        foreach (Match match in Regex.Matches(
                     body,
                     @"if\s+(\w+)\s*==\s*nil\s*\{\s*\1\s*=\s*f\.NewToken\((Kind[A-Z][A-Za-z0-9_]*)\)\s*\}",
                     RegexOptions.CultureInvariant))
        {
            result.Add(new DefaultTokenInitialization
            {
                Parameter = match.Groups[1].Value,
                Kind = match.Groups[2].Value,
            });
        }

        return result;
    }

    private static List<NodeConstructionMutation> ReadPostNodeMutations(string body)
    {
        var result = new List<NodeConstructionMutation>();
        foreach (var rawLine in body.Split('\n'))
        {
            var match = Regex.Match(
                rawLine.Trim(),
                @"^node\.(\w+)\s*(\|=|=)\s*(.+)$",
                RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                continue;
            }

            result.Add(new NodeConstructionMutation
            {
                Field = match.Groups[1].Value,
                Operator = match.Groups[2].Value,
                Expression = Regex.Replace(match.Groups[3].Value.Trim(), @"\s+", " "),
            });
        }

        return result;
    }

    private static ConstructorDefinition CopyConstructorWithKinds(
        ConstructorDefinition constructor,
        List<string> kinds)
    {
        return new ConstructorDefinition
        {
            Name = constructor.Name,
            Parameters = constructor.Parameters,
            Kinds = kinds,
            Dispatch = constructor.Dispatch,
            DefaultNode = constructor.DefaultNode,
            Assignments = constructor.Assignments,
            DefaultTokens = constructor.DefaultTokens,
            PostNodeMutations = constructor.PostNodeMutations,
            Allocation = constructor.Allocation,
            IncrementsTextCount = constructor.IncrementsTextCount,
        };
    }

    private static (List<ConstructorDispatch> Dispatch, string? DefaultNode) ReadTokenDispatch(
        string body,
        Dictionary<string, string> arenaTargets)
    {
        var switchMatch = Regex.Match(body, @"switch\s+kind\s*\{", RegexOptions.CultureInvariant);
        if (!switchMatch.Success)
        {
            throw new GeneratorException("NewToken has no kind switch.");
        }

        var block = ExtractBraceBlock(body, switchMatch.Index + switchMatch.Length - 1);
        var dispatch = new List<ConstructorDispatch>();
        string? defaultNode = null;
        List<string>? currentKinds = null;
        var currentIsDefault = false;
        string? currentTarget = null;

        void Flush()
        {
            if (currentKinds is null && !currentIsDefault)
            {
                return;
            }

            if (currentTarget is null)
            {
                throw new GeneratorException("NewToken switch branch has no recognized allocation target.");
            }

            if (currentIsDefault)
            {
                defaultNode = currentTarget;
            }
            else
            {
                dispatch.Add(new ConstructorDispatch
                {
                    Kinds = currentKinds!,
                    Node = currentTarget,
                });
            }

            currentKinds = null;
            currentIsDefault = false;
            currentTarget = null;
        }

        foreach (var rawLine in block.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("case ", StringComparison.Ordinal) && line.EndsWith(':'))
            {
                Flush();
                currentKinds = new List<string>();
                foreach (Match kind in KindToken.Matches(line))
                {
                    AddUnique(currentKinds, kind.Value);
                }

                continue;
            }

            if (line == "default:")
            {
                Flush();
                currentIsDefault = true;
                continue;
            }

            var heap = Regex.Match(line, @"^data\s*:=\s*&(\w+)\{\}$", RegexOptions.CultureInvariant);
            if (heap.Success)
            {
                currentTarget = heap.Groups[1].Value;
                continue;
            }

            var arena = Regex.Match(line, @"^data\s*:=\s*f\.(\w+Arena)\.New\(\)$", RegexOptions.CultureInvariant);
            if (arena.Success)
            {
                var arenaField = arena.Groups[1].Value;
                if (!arenaTargets.TryGetValue(arenaField, out currentTarget!))
                {
                    throw new GeneratorException($"Unknown NodeFactory arena '{arenaField}' in NewToken.");
                }
            }
        }

        Flush();
        if (dispatch.Count == 0 || defaultNode is null)
        {
            throw new GeneratorException("NewToken dispatch was not parsed completely.");
        }

        return (dispatch, defaultNode);
    }

    private static List<string> ReadConstructorKinds(FactoryFunction factory, string nodeName)
    {
        var literal = Regex.Match(factory.Body, @"f\.newNode\(\s*(Kind[A-Z][A-Za-z0-9_]*)\s*,");
        if (literal.Success)
        {
            return new List<string> { literal.Groups[1].Value };
        }

        if (!Regex.IsMatch(factory.Body, @"f\.newNode\(\s*kind\s*,"))
        {
            throw new GeneratorException($"Unable to determine allocated kind for {factory.Name} ({nodeName}).");
        }

        var kinds = new List<string>();
        foreach (Match caseMatch in Regex.Matches(
                     factory.Body,
                     @"(?m)^[ \t]*case[ \t]+([^:\r\n]+):",
                     RegexOptions.CultureInvariant))
        {
            foreach (Match kindMatch in KindToken.Matches(caseMatch.Groups[1].Value))
            {
                AddUnique(kinds, kindMatch.Value);
            }
        }

        if (kinds.Count == 0)
        {
            throw new GeneratorException($"No allowed kinds found in {factory.Name} ({nodeName}).");
        }

        return kinds;
    }

    private static List<ParameterDefinition> ParseParameters(string text)
    {
        var result = new List<ParameterDefinition>();
        foreach (var part in SplitTopLevel(text, ','))
        {
            var item = part.Trim();
            if (item.Length == 0)
            {
                continue;
            }

            var boundary = 0;
            while (boundary < item.Length && !char.IsWhiteSpace(item[boundary]))
            {
                boundary++;
            }

            if (boundary == 0 || boundary == item.Length)
            {
                throw new GeneratorException($"Invalid factory parameter '{item}'.");
            }

            result.Add(new ParameterDefinition
            {
                Name = item[..boundary],
                GoType = item[(boundary + 1)..].Trim(),
            });
        }

        return result;
    }

    private static IEnumerable<string> SplitTopLevel(string text, char separator)
    {
        var start = 0;
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var value = text[index];
            switch (value)
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                default:
                    if (value == separator && depth == 0)
                    {
                        yield return text[start..index];
                        start = index + 1;
                    }

                    break;
            }
        }

        yield return text[start..];
    }

    private static List<GuardDefinition> ReadGuards(string section)
    {
        var result = new List<GuardDefinition>();
        foreach (Match match in GuardFunction.Matches(section))
        {
            var body = ExtractBraceBlock(section, match.Index + match.Length - 1);
            var kinds = new List<string>();
            foreach (Match kindMatch in KindToken.Matches(body))
            {
                AddUnique(kinds, kindMatch.Value);
            }

            result.Add(new GuardDefinition
            {
                Name = match.Groups[1].Value,
                Kinds = kinds,
            });
        }

        return result;
    }

    private static (List<ChildEdge> Children, string? Delegated) ReadChildren(string section, string nodeName)
    {
        var pattern = $"^func \\(node \\*{Regex.Escape(nodeName)}\\) ForEachChild\\(v Visitor\\) bool \\{{";
        var match = Regex.Match(section, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return (new List<ChildEdge>(), null);
        }

        var body = ExtractBraceBlock(section, match.Index + match.Length - 1);
        var delegateMatch = Regex.Match(
            body,
            @"\b(forEachChild_[A-Za-z0-9_]+)\(node,\s*v\)",
            RegexOptions.CultureInvariant);
        if (delegateMatch.Success)
        {
            return (new List<ChildEdge>(), delegateMatch.Groups[1].Value);
        }

        var children = new List<ChildEdge>();
        var visitorPattern = @"\b(visit(?:Modifiers|NodeList|Nodes)?)\(v,\s*(node\.[A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)*(?:\(\))?)\)";
        foreach (Match childMatch in Regex.Matches(body, visitorPattern, RegexOptions.CultureInvariant))
        {
            children.Add(new ChildEdge
            {
                Visitor = childMatch.Groups[1].Value,
                Expression = childMatch.Groups[2].Value,
            });
        }

        return (children, null);
    }

    private static VisitEachChildDefinition? ReadVisitEachChild(string section, string nodeName)
    {
        var pattern = $"^func \\(node \\*{Regex.Escape(nodeName)}\\) VisitEachChild\\(v \\*NodeVisitor\\) \\*Node \\{{";
        var match = Regex.Match(section, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        var body = ExtractBraceBlock(section, match.Index + match.Length - 1);
        var delegateMatch = Regex.Match(
            body,
            @"\b(visitEachChild_[A-Za-z0-9_]+)\(node,\s*v\)",
            RegexOptions.CultureInvariant);
        if (delegateMatch.Success)
        {
            return new VisitEachChildDefinition
            {
                Kind = "delegate",
                Delegate = delegateMatch.Groups[1].Value,
            };
        }

        var sameMap = Regex.Match(
            body,
            @"(\w+)\s*:=\s*core\.SameMap\(node\.(\w+),\s*func\(n \*Node\) \*Node \{\s*return requiredChild\(n,\s*v\.visitNode\(n\)\)\s*\}\)",
            RegexOptions.CultureInvariant);
        if (sameMap.Success)
        {
            var localName = sameMap.Groups[1].Value;
            var arrayCall = Regex.Match(
                body,
                @"return v\.Factory\.(Update\w+)\(([^\n]*)\)",
                RegexOptions.CultureInvariant);
            if (!arrayCall.Success)
            {
                throw new GeneratorException($"Unrecognized array VisitEachChild call for {nodeName}.");
            }

            var arrayArguments = SplitArguments(arrayCall.Groups[2].Value);
            if (arrayArguments.Count == 0 || arrayArguments[0] != "node")
            {
                throw new GeneratorException($"Array VisitEachChild on {nodeName} does not start with node.");
            }

            return new VisitEachChildDefinition
            {
                Kind = "array-map",
                Updater = arrayCall.Groups[1].Value,
                ArrayField = sameMap.Groups[2].Value,
                Arguments = arrayArguments
                    .Skip(1)
                    .Select(argument => argument == localName ? "$mapped" : argument)
                    .ToList(),
            };
        }

        var call = Regex.Match(
            body,
            @"return v\.Factory\.(Update\w+)\(([^\n]*)\)",
            RegexOptions.CultureInvariant);
        if (!call.Success)
        {
            throw new GeneratorException($"Unrecognized VisitEachChild body for {nodeName}.");
        }

        var arguments = SplitArguments(call.Groups[2].Value);
        if (arguments.Count == 0 || arguments[0] != "node")
        {
            throw new GeneratorException($"VisitEachChild on {nodeName} does not start with node.");
        }

        return new VisitEachChildDefinition
        {
            Kind = "updater",
            Updater = call.Groups[1].Value,
            Arguments = arguments.Skip(1).ToList(),
        };
    }

    private static List<string> SplitArguments(string text)
    {
        var result = new List<string>();
        var start = 0;
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    result.Add(text[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }

        result.Add(text[start..].Trim());
        return result;
    }

    private static StructureDefinition RequireStructure(string text, string name, string source)
    {
        var all = ParseStructures(text, source);
        var match = all.FirstOrDefault(item => item.Name == name);
        if (match is null)
        {
            throw new GeneratorException($"Struct '{name}' was not found in {source}.");
        }

        return match;
    }

    private static StructureDefinition ParseStructure(string section, string name, string source)
    {
        var all = ParseStructures(section, source);
        var match = all.FirstOrDefault(item => item.Name == name);
        if (match is null)
        {
            throw new GeneratorException($"Struct '{name}' was not found in {source} section.");
        }

        return match;
    }

    private static List<StructureDefinition> ParseStructures(string text, string source)
    {
        var result = new List<StructureDefinition>();
        foreach (Match startMatch in StructStart.Matches(text))
        {
            var name = startMatch.Groups[1].Value;
            var brace = text.IndexOf('{', startMatch.Index);
            if (brace < 0)
            {
                throw new GeneratorException($"Struct '{name}' has no opening brace in {source}.");
            }

            var newline = text.IndexOf('\n', brace);
            var lineEnd = newline < 0 ? text.Length : newline;
            string content;
            var sameLineClose = text.IndexOf('}', brace + 1);
            if (sameLineClose >= 0 && sameLineClose < lineEnd)
            {
                content = text[(brace + 1)..sameLineClose];
            }
            else
            {
                var closeSearch = Regex.Match(
                    text[(brace + 1)..],
                    @"(?m)^\}",
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(5));
                if (!closeSearch.Success)
                {
                    throw new GeneratorException($"Struct '{name}' has no closing brace in {source}.");
                }

                var closeAt = brace + 1 + closeSearch.Index;
                content = text[(brace + 1)..closeAt];
            }

            var (embeds, fields) = ParseStructContent(content, name);
            result.Add(new StructureDefinition
            {
                Name = name,
                Source = source,
                Embeds = embeds,
                Fields = fields,
                EffectiveFields = new(),
            });
        }

        return result;
    }

    private static (List<string> Embeds, List<FieldDefinition> Fields) ParseStructContent(string content, string owner)
    {
        var embeds = new List<string>();
        var fields = new List<FieldDefinition>();
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            string? comment = null;
            var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex >= 0)
            {
                comment = line[(commentIndex + 2)..].Trim();
                line = line[..commentIndex].TrimEnd();
            }

            var tick = line.IndexOf('`');
            if (tick >= 0)
            {
                line = line[..tick].TrimEnd();
            }

            if (Regex.IsMatch(line, @"^[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*$", RegexOptions.CultureInvariant))
            {
                embeds.Add(line);
                continue;
            }

            var fieldMatch = Regex.Match(line, @"^(\w+)\s+(.+)$", RegexOptions.CultureInvariant);
            if (!fieldMatch.Success)
            {
                throw new GeneratorException($"Unrecognized line in struct '{owner}': '{rawLine.Trim()}'.");
            }

            var name = fieldMatch.Groups[1].Value;
            var goType = Regex.Replace(fieldMatch.Groups[2].Value.Trim(), @"\s+", " ");
            fields.Add(new FieldDefinition
            {
                Name = name,
                GoType = goType,
                Optional = comment is not null
                    && comment.StartsWith("Optional", StringComparison.Ordinal),
                Exported = char.IsUpper(name[0]),
                Origin = owner,
            });
        }

        return (embeds, fields);
    }

    private static string ExtractBraceBlock(string text, int openBrace)
    {
        var depth = 0;
        var inLineComment = false;
        var inBlockComment = false;
        var quote = '\0';
        var escaped = false;
        for (var index = openBrace; index < text.Length; index++)
        {
            var value = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';

            if (inLineComment)
            {
                if (value == '\n')
                {
                    inLineComment = false;
                }

                continue;
            }

            if (inBlockComment)
            {
                if (value == '*' && next == '/')
                {
                    inBlockComment = false;
                    index++;
                }

                continue;
            }

            if (quote != '\0')
            {
                if (quote == '`')
                {
                    if (value == '`')
                    {
                        quote = '\0';
                    }

                    continue;
                }

                if (escaped)
                {
                    escaped = false;
                }
                else if (value == '\\')
                {
                    escaped = true;
                }
                else if (value == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (value == '/' && next == '/')
            {
                inLineComment = true;
                index++;
                continue;
            }

            if (value == '/' && next == '*')
            {
                inBlockComment = true;
                index++;
                continue;
            }

            if (value is '\'' or '"' or '`')
            {
                quote = value;
                continue;
            }

            if (value == '{')
            {
                depth++;
            }
            else if (value == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return text[openBrace..(index + 1)];
                }
            }
        }

        throw new GeneratorException("Unterminated Go block while reading AST source.");
    }

    private static void Validate(
        StructureDefinition nodeHeader,
        List<StructureDefinition> support,
        List<StructureDefinition> bases,
        List<AliasDefinition> nodeAliases,
        List<AliasDefinition> listAliases,
        List<AliasDefinition> unionAliases,
        List<NodeDefinition> nodes)
    {
        if (nodeHeader.Fields.Count != 5 || nodeHeader.EffectiveFields.Count != 5)
        {
            throw new GeneratorException($"Expected 5 Node header fields, found {nodeHeader.Fields.Count}.");
        }

        if (support.Count != 3
            || support[0].EffectiveFields.Count != 2
            || support[1].EffectiveFields.Count != 3
            || support[2].EffectiveFields.Count != 3)
        {
            throw new GeneratorException("Expected NodeList, ModifierList, and NodeFactoryHooks support structures.");
        }

        if (bases.Count != 36)
        {
            throw new GeneratorException($"Expected 36 base structures for v7.1.2, found {bases.Count}.");
        }

        if (nodes.Count != 193)
        {
            throw new GeneratorException($"Expected 193 concrete AST nodes for v7.1.2, found {nodes.Count}.");
        }

        if (nodeAliases.Count != 232 || listAliases.Count != 24 || unionAliases.Count != 74)
        {
            throw new GeneratorException(
                $"Unexpected alias counts: node={nodeAliases.Count}, list={listAliases.Count}, union={unionAliases.Count}.");
        }

        foreach (var node in nodes)
        {
            if (node.Constructors.Count == 0)
            {
                throw new GeneratorException($"Node '{node.Name}' has no constructor metadata.");
            }

            if (node.Guards.Count == 0)
            {
                throw new GeneratorException($"Node '{node.Name}' has no Is* guard metadata.");
            }

            if (node.Name != "SourceFile"
                && (node.Children.Count > 0 || node.DelegatedChildren is not null) != (node.VisitEachChild is not null))
            {
                throw new GeneratorException($"Node '{node.Name}' ForEachChild/VisitEachChild metadata differs.");
            }
        }
    }

    private static void AddUnique(List<string> values, string value)
    {
        if (!values.Contains(value, StringComparer.Ordinal))
        {
            values.Add(value);
        }
    }

    private static string ExtractBetween(string text, string startMarker, string endMarker)
    {
        var start = IndexOfRequired(text, startMarker);
        var end = IndexOfRequired(text, endMarker, start + startMarker.Length);
        return text[start..end];
    }

    private static int IndexOfRequired(string text, string marker, int startIndex = 0)
    {
        var index = text.IndexOf(marker, startIndex, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new GeneratorException($"Required AST source marker was not found: '{marker}'.");
        }

        return index;
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void EnsureFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new GeneratorException($"Required upstream file does not exist: {path}");
        }
    }

    private sealed record FactoryFunction(string Name, string ParameterText, string Body);
}

internal sealed class GeneratorException(string message) : Exception(message);
