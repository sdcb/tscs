// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.
// Apache-2.0 modifications: static and runtime verification of generated C# AST factories and child order.

using System.Text.RegularExpressions;
using TypeScriptCS.Ast;

namespace AstNodesVerifier;

internal static class Program
{
    private static readonly string[] GeneratedFiles =
    [
        "CoreNodeTypes.g.cs",
        "CoreNodeFactory.g.cs",
        "CoreNodeGuards.g.cs",
        "AstNodeInterfaces.g.cs",
        "SourceFileBinderFields.g.cs",
    ];

    public static int Main(string[] args)
    {
        try
        {
            string upstream = ResolveUpstreamDirectory(args);
            string root = Directory.GetCurrentDirectory();
            string generatedDirectory = Path.Combine(root, "src", "TypeScriptCS.Core", "Ast", "Generated");
            foreach (string file in GeneratedFiles)
            {
                RequireFile(Path.Combine(generatedDirectory, file));
            }

            string go = Normalize(File.ReadAllText(Path.Combine(upstream, "ast_generated.go")));
            string types = File.ReadAllText(Path.Combine(generatedDirectory, "CoreNodeTypes.g.cs"));
            string factory = File.ReadAllText(Path.Combine(generatedDirectory, "CoreNodeFactory.g.cs"));
            string interfaces = File.ReadAllText(Path.Combine(generatedDirectory, "AstNodeInterfaces.g.cs"));
            string sourceFileBinder = File.ReadAllText(Path.Combine(generatedDirectory, "SourceFileBinderFields.g.cs"));
            VerifyFactorySignatures(go, factory);
            VerifyFactoryBodies(go, factory);
            VerifyForEachChildOrder(go, types);
            VerifyUpdateAndCloneSignatures(go, factory, types);
            VerifyVisitEachChildMetadata(go, types);
            VerifyBinderFlowLayout(types, interfaces, sourceFileBinder);
            VerifyRuntimeBehavior();
            Console.WriteLine("PASS 194 factories, 167 updates, 192 clones, 167 ForEachChild/VisitEachChild orders, binder/flow/locals layout, and runtime semantics");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifyFactorySignatures(string go, string factory)
    {
        var goMethods = Regex.Matches(
            go,
            @"(?m)^func \(f \*NodeFactory\) (New\w+)\(([^)]*)\) \*Node \{",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ParseGoParameterNames(match.Groups[2].Value), StringComparer.Ordinal);
        var csharpMethods = Regex.Matches(
            factory,
            @"(?m)^    public Node (New\w+)\(([^)]*)\)$",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ParseCSharpParameterNames(match.Groups[2].Value), StringComparer.Ordinal);

        if (goMethods.Count != 194 || csharpMethods.Count != 194)
        {
            throw new InvalidDataException($"Expected 194 constructors, Go={goMethods.Count}, C#={csharpMethods.Count}.");
        }

        foreach (var pair in goMethods)
        {
            if (!csharpMethods.TryGetValue(pair.Key, out var parameters))
            {
                throw new InvalidDataException($"Missing C# constructor {pair.Key}.");
            }

            if (!pair.Value.SequenceEqual(parameters, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"Parameter mismatch in {pair.Key}: Go=[{string.Join(", ", pair.Value)}], C#=[{string.Join(", ", parameters)}].");
            }
        }
    }

    private static void VerifyFactoryBodies(string go, string factory)
    {
        var csharpBodies = Regex.Matches(
            factory,
            @"(?ms)^    public Node (New\w+)\([^\n]*\)\n    \{\n(.*?)^    \}",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);

        foreach (Match match in Regex.Matches(
                     go,
                     @"(?m)^func \(f \*NodeFactory\) (New\w+)\([^\n]*\) \*Node \{",
                     RegexOptions.CultureInvariant))
        {
            string name = match.Groups[1].Value;
            string goBody = ExtractBraceBlock(go, go.IndexOf('{', match.Index));
            string csharpBody = csharpBodies[name];
            string goAssignments = string.Join(
                "|",
                Regex.Matches(goBody, @"(?m)^\s*data\.(\w+)\s*=", RegexOptions.CultureInvariant)
                    .Cast<Match>()
                    .Select(item => Pascal(item.Groups[1].Value)));
            string csharpAssignments = string.Join(
                "|",
                Regex.Matches(csharpBody, @"(?m)^\s*data\.(\w+)\s*=", RegexOptions.CultureInvariant)
                    .Cast<Match>()
                    .Select(item => item.Groups[1].Value));
            if (goAssignments != csharpAssignments)
            {
                throw new InvalidDataException($"Assignment order mismatch in {name}: Go={goAssignments}, C#={csharpAssignments}.");
            }

            bool goTextCount = goBody.Contains("f.textCount++", StringComparison.Ordinal);
            bool csharpTextCount = csharpBody.Contains("IncrementTextCount();", StringComparison.Ordinal);
            if (goTextCount != csharpTextCount)
            {
                throw new InvalidDataException($"textCount mismatch in {name}.");
            }

            bool goPostNode = goBody.Contains("node := f.newNode(", StringComparison.Ordinal);
            int csharpNewNode = csharpBody.IndexOf("NewNode(", StringComparison.Ordinal);
            int csharpMutation = csharpBody.IndexOf("node.Flags", StringComparison.Ordinal);
            if (goPostNode != (csharpMutation > csharpNewNode && csharpNewNode >= 0))
            {
                throw new InvalidDataException($"Post-NewNode flag timing mismatch in {name}.");
            }

            bool goDefaultToken = goBody.Contains("equalsGreaterThanToken == nil", StringComparison.Ordinal);
            bool csharpDefaultToken = csharpBody.Contains("if (equalsGreaterThanToken is null)", StringComparison.Ordinal);
            if (goDefaultToken != csharpDefaultToken)
            {
                throw new InvalidDataException($"Default token mismatch in {name}.");
            }
        }
    }

    private static void VerifyForEachChildOrder(string go, string types)
    {
        var goOrders = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(
                     go,
                     @"(?m)^func \(node \*(\w+)\) ForEachChild\(v Visitor\) bool \{",
                     RegexOptions.CultureInvariant))
        {
            string node = match.Groups[1].Value;
            string body = ExtractBraceBlock(go, go.IndexOf('{', match.Index));
            if (body.Contains("forEachChild_JSDocParameterOrPropertyTag", StringComparison.Ordinal))
            {
                goOrders[node] = new List<string> { "<dynamic:JSDocParameterOrPropertyTag>" };
                continue;
            }

            goOrders[node] = Regex.Matches(
                body,
                @"visit(?:Modifiers|NodeList|Nodes)?\(v,\s*node\.(\w+)\)",
                RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(item => Pascal(item.Groups[1].Value))
                .ToList();
        }

        var csharpClasses = Regex.Matches(
            types,
            @"(?ms)^internal partial class (\w+) : [^\n]+\n\{\n(.*?)^\}",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);

        int checkedOrders = 0;
        foreach (var pair in goOrders)
        {
            string body = csharpClasses[pair.Key];
            int methodAt = body.IndexOf("public override bool ForEachChild(Visitor visitor)", StringComparison.Ordinal);
            if (methodAt < 0)
            {
                throw new InvalidDataException($"Missing C# ForEachChild override on {pair.Key}.");
            }

            string csharpBody = body[methodAt..];
            if (pair.Value.Count == 1 && pair.Value[0] == "<dynamic:JSDocParameterOrPropertyTag>")
            {
                if (!csharpBody.Contains("if (IsNameFirst)", StringComparison.Ordinal)
                    || !csharpBody.Contains("var commentNodes = Comment?.Nodes;", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("JSDocParameterOrPropertyTag dynamic traversal was not generated.");
                }

                checkedOrders++;
                continue;
            }

            var csharpOrder = Regex.Matches(
                csharpBody,
                @"(?:if \((\w+) is not null && visitor\(\1\)\)|var \w+Nodes = (\w+)\?\.Nodes;|if \((\w+) is not null\)\n\s*\{\n\s*foreach \(var child in \3\))",
                RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(item => item.Groups[1].Success ? item.Groups[1].Value : item.Groups[2].Success ? item.Groups[2].Value : item.Groups[3].Value)
                .Where(name => name.Length > 0 && char.IsUpper(name[0]))
                .ToList();
            if (!pair.Value.SequenceEqual(csharpOrder, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"Child order mismatch in {pair.Key}: Go=[{string.Join(", ", pair.Value)}], C#=[{string.Join(", ", csharpOrder)}].");
            }

            checkedOrders++;
        }

        if (checkedOrders != 167)
        {
            throw new InvalidDataException($"Expected 167 ForEachChild methods, checked {checkedOrders}.");
        }
    }

    private static void VerifyUpdateAndCloneSignatures(string go, string factory, string types)
    {
        var goUpdates = Regex.Matches(
            go,
            @"(?m)^func \(f \*NodeFactory\) (Update\w+)\(([^)]*)\) \*Node \{",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ParseGoParameterNames(match.Groups[2].Value), StringComparer.Ordinal);
        var csharpUpdates = Regex.Matches(
            factory,
            @"(?m)^    public Node (Update\w+)\(([^)]*)\)$",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ParseCSharpParameterNames(match.Groups[2].Value), StringComparer.Ordinal);
        if (goUpdates.Count != 167 || csharpUpdates.Count != 167)
        {
            throw new InvalidDataException($"Expected 167 updaters, Go={goUpdates.Count}, C#={csharpUpdates.Count}.");
        }

        foreach (var pair in goUpdates)
        {
            if (!csharpUpdates.TryGetValue(pair.Key, out var parameters))
            {
                throw new InvalidDataException($"Missing C# updater {pair.Key}.");
            }

            if (!pair.Value.SequenceEqual(parameters, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Updater parameter mismatch in {pair.Key}.");
            }
        }

        var goUpdateBodies = Regex.Matches(
            go,
            @"(?m)^func \(f \*NodeFactory\) (Update\w+)\([^\n]*\) \*Node \{",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ExtractBraceBlock(go, go.IndexOf('{', match.Index)), StringComparer.Ordinal);
        var csharpUpdateBodies = Regex.Matches(
            factory,
            @"(?ms)^    public Node (Update\w+)\([^\n]*\)\n    \{\n(.*?)^    \}",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);
        foreach (var pair in goUpdateBodies)
        {
            string csharpBody = csharpUpdateBodies[pair.Key];
            string goCondition = Regex.Match(pair.Value, @"if (.*?) \{", RegexOptions.Singleline | RegexOptions.CultureInvariant).Groups[1].Value;
            string csharpCondition = Regex.Match(csharpBody, @"if \((.*?)\)\n", RegexOptions.Singleline | RegexOptions.CultureInvariant).Groups[1].Value;
            var goFields = Regex.Matches(goCondition, @"node\.(\w+)", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => Pascal(match.Groups[1].Value))
                .ToList();
            var csharpFields = Regex.Matches(csharpCondition, @"node\.(\w+)", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .ToList();
            if (!goFields.SequenceEqual(csharpFields, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Updater condition order mismatch in {pair.Key}.");
            }

            var goCalls = Regex.Matches(pair.Value, @"f\.(New\w+)\(", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .ToList();
            var csharpCalls = Regex.Matches(csharpBody, @"\b(New\w+)\(", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .ToList();
            if (!goCalls.SequenceEqual(csharpCalls, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Updater constructor call mismatch in {pair.Key}.");
            }
        }

        var goCloneNodes = Regex.Matches(
            go,
            @"(?m)^func \(node \*(\w+)\) Clone\(f NodeFactoryCoercible\) \*Node \{",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        var csharpCloneNodes = Regex.Matches(
            types,
            @"(?ms)^internal partial class (\w+) : [^\n]+\n\{\n(.*?)^\}",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Where(match => match.Groups[2].Value.Contains(
                "public override Node? Clone(NodeFactoryCoercible f)",
                StringComparison.Ordinal))
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        if (goCloneNodes.Count != 192
            || csharpCloneNodes.Count != 192
            || !goCloneNodes.SetEquals(csharpCloneNodes))
        {
            throw new InvalidDataException("Clone method coverage does not match the 192 generated Go node types.");
        }
    }

    private static void VerifyVisitEachChildMetadata(string go, string types)
    {
        var goMethods = Regex.Matches(
            go,
            @"(?m)^func \(node \*(\w+)\) VisitEachChild\(v \*NodeVisitor\) \*Node \{",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => ExtractBraceBlock(go, go.IndexOf('{', match.Index)), StringComparer.Ordinal);
        var csharpClasses = Regex.Matches(
            types,
            @"(?ms)^internal partial class (\w+) : [^\n]+\n\{\n(.*?)^\}",
            RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);
        if (goMethods.Count != 167)
        {
            throw new InvalidDataException($"Expected 167 Go VisitEachChild methods, found {goMethods.Count}.");
        }

        foreach (var pair in goMethods)
        {
            string csharpBody = csharpClasses[pair.Key];
            int methodAt = csharpBody.IndexOf("public override Node? VisitEachChild(NodeVisitor v)", StringComparison.Ordinal);
            if (methodAt < 0)
            {
                throw new InvalidDataException($"Missing C# VisitEachChild override on {pair.Key}.");
            }

            string csharpMethod = csharpBody[methodAt..];
            if (pair.Key == "JSDocParameterOrPropertyTag")
            {
                if (!csharpMethod.Contains("if (IsNameFirst)", StringComparison.Ordinal)
                    || !csharpMethod.Contains("UpdateJSDocParameterOrPropertyTag", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("JSDoc VisitEachChild dynamic traversal was not generated.");
                }

                continue;
            }

            if (pair.Key is "SyntaxList" or "JSDocTypeLiteral")
            {
                if (!csharpMethod.Contains("NodeVisitor.VisitRequiredNodeArray", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{pair.Key} VisitEachChild is missing required-node array mapping.");
                }

                continue;
            }

            var goVisitors = Regex.Matches(pair.Value, @"\bv\.(visit\w+)\(", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .ToList();
            var csharpVisitors = Regex.Matches(csharpMethod, @"\bv\.(Visit\w+WithHooks)\(", RegexOptions.CultureInvariant)
                .Cast<Match>()
                .Select(match => FromVisitMethod(match.Groups[1].Value))
                .ToList();
            if (!goVisitors.SequenceEqual(csharpVisitors, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    $"VisitEachChild visitor order mismatch in {pair.Key}: Go=[{string.Join(", ", goVisitors)}], C#=[{string.Join(", ", csharpVisitors)}].");
            }

            string goUpdater = Regex.Match(pair.Value, @"v\.Factory\.(Update\w+)\(", RegexOptions.CultureInvariant).Groups[1].Value;
            string csharpUpdater = Regex.Match(csharpMethod, @"v\.Factory\.(Update\w+)\(", RegexOptions.CultureInvariant).Groups[1].Value;
            if (goUpdater != csharpUpdater)
            {
                throw new InvalidDataException($"VisitEachChild updater mismatch in {pair.Key}.");
            }
        }
    }

    private static void VerifyBinderFlowLayout(string types, string interfaces, string sourceFileBinder)
    {
        foreach (string generated in new[] { types, interfaces, sourceFileBinder })
        {
            if (generated.Contains("Deferred fields requiring unported Go types", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Generated AST still contains deferred binder/flow/locals fields.");
            }
        }

        RequireInterfaceMembers(interfaces, "IDeclarationBase", "Symbol? Symbol { get; set; }");
        RequireInterfaceMembers(interfaces, "IExportableBase", "Symbol? LocalSymbol { get; set; }");
        RequireInterfaceMembers(
            interfaces,
            "ILocalsContainerBase",
            "SymbolTable? Locals { get; set; }",
            "Node? NextContainer { get; set; }");
        RequireInterfaceMembers(interfaces, "IFlowNodeBase", "FlowNode? FlowNode { get; set; }");
        RequireInterfaceMembers(interfaces, "IBodyBase", "FlowNode? EndFlowNode { get; set; }");
        RequireInterfaceMembers(interfaces, "ICaseOrDefaultClauseBase", "FlowNode? FallthroughFlowNode { get; set; }");

        RequireClassMembers(types, "Identifier", "FlowNode? FlowNode { get; set; }");
        RequireClassMembers(
            types,
            "VariableDeclaration",
            "Symbol? Symbol { get; set; }",
            "Symbol? LocalSymbol { get; set; }");
        RequireClassMembers(
            types,
            "ForStatement",
            "FlowNode? FlowNode { get; set; }",
            "SymbolTable? Locals { get; set; }",
            "Node? NextContainer { get; set; }");
        RequireClassMembers(
            types,
            "FunctionDeclaration",
            "FlowNode? FlowNode { get; set; }",
            "Symbol? Symbol { get; set; }",
            "Symbol? LocalSymbol { get; set; }",
            "SymbolTable? Locals { get; set; }",
            "Node? NextContainer { get; set; }",
            "FlowNode? EndFlowNode { get; set; }",
            "FlowNode? ReturnFlowNode { get; set; }");
        RequireClassMembers(types, "CaseClause", "FlowNode? FallthroughFlowNode { get; set; }");
        RequireClassMembers(types, "DefaultClause", "FlowNode? FallthroughFlowNode { get; set; }");
        if (!sourceFileBinder.Contains("internal sealed partial class SourceFile", StringComparison.Ordinal)
            || !sourceFileBinder.Contains("public Symbol? Symbol { get; set; }", StringComparison.Ordinal)
            || !sourceFileBinder.Contains("public SymbolTable? Locals { get; set; }", StringComparison.Ordinal))
        {
            throw new InvalidDataException("SourceFile binder fields partial is incomplete.");
        }
    }

    private static void RequireInterfaceMembers(string text, string interfaceName, params string[] members)
    {
        var match = Regex.Match(
            text,
            @"(?ms)^internal interface " + Regex.Escape(interfaceName) + @"[^\n]*\n\{\n(.*?)^\}",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            throw new InvalidDataException($"Missing interface {interfaceName}.");
        }

        foreach (string member in members)
        {
            if (!match.Groups[1].Value.Contains(member, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Interface {interfaceName} is missing '{member}'.");
            }
        }
    }

    private static void RequireClassMembers(string text, string className, params string[] members)
    {
        var match = Regex.Match(
            text,
            @"(?ms)^internal partial class " + Regex.Escape(className) + @" : [^\n]+\n\{\n(.*?)^\}",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            throw new InvalidDataException($"Missing class {className}.");
        }

        foreach (string member in members)
        {
            if (!match.Groups[1].Value.Contains(member, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Class {className} is missing '{member}'.");
            }
        }
    }

    private static string FromVisitMethod(string name) => name switch
    {
        "VisitNodeWithHooks" => "visitNode",
        "VisitEmbeddedStatementWithHooks" => "visitEmbeddedStatement",
        "VisitIterationBodyWithHooks" => "visitIterationBody",
        "VisitFunctionBodyWithHooks" => "visitFunctionBody",
        "VisitTokenWithHooks" => "visitToken",
        "VisitNodesWithHooks" => "visitNodes",
        "VisitModifiersWithHooks" => "visitModifiers",
        "VisitParametersWithHooks" => "visitParameters",
        "VisitTopLevelStatementsWithHooks" => "visitTopLevelStatements",
        _ => name,
    };

    private static void VerifyRuntimeBehavior()
    {
        var factory = new NodeFactory();
        var identifier = Require<Identifier>(factory.NewIdentifier("alpha"));
        Check(identifier.Kind == Kind.Identifier && identifier.Text == "alpha", "identifier factory");
        Check(factory.NodeCount() == 1 && factory.TextCount() == 1, "identifier counts");

        var masked = Require<NumericLiteral>(factory.NewNumericLiteral("1", TokenFlags.Scientific | TokenFlags.PrecedingLineBreak));
        Check(masked.TokenFlags == TokenFlags.Scientific, "numeric flags mask");
        var template = Require<TemplateHead>(factory.NewTemplateHead("a", "raw", TokenFlags.HexEscape | TokenFlags.SingleQuote));
        Check(template.TemplateFlags == TokenFlags.HexEscape && template.RawText == "raw", "template flags and raw text");

        NodeFlags flagsAtCreate = NodeFlags.ContainsThis;
        var hooked = new NodeFactory(new NodeFactoryHooks
        {
            OnCreate = node =>
            {
                if (node is PropertyAccessExpression)
                {
                    flagsAtCreate = node.Flags;
                }
            },
        });
        var access = Require<PropertyAccessExpression>(
            hooked.NewPropertyAccessExpression(identifier, null, identifier, NodeFlags.OptionalChain));
        Check(flagsAtCreate == NodeFlags.None && access.Flags == NodeFlags.OptionalChain, "post-NewNode flags");

        var arrowFactory = new NodeFactory();
        var parameters = arrowFactory.NewNodeList([]);
        var arrow = Require<ArrowFunction>(arrowFactory.NewArrowFunction(null, null, parameters, null, null, null, identifier));
        Check(arrow.EqualsGreaterThanToken is Token { Kind: Kind.EqualsGreaterThanToken }, "default arrow token");
        Check(arrowFactory.NodeCount() == 2 && arrowFactory.TextCount() == 0, "default token counts");

        ExpectInvalid(() => factory.NewBindingPattern(Kind.Identifier, null), "binding kind validation");
        ExpectInvalid(() => factory.NewForInOrOfStatement(Kind.Identifier, null, null, null, null), "for-in kind validation");

        var dispatch = new NodeFactory();
        int tokenCount = 0;
        for (int raw = short.MinValue; raw <= short.MaxValue; raw++)
        {
            var kind = (Kind)raw;
            if (!Ast.IsTokenKind(kind))
            {
                continue;
            }

            Node token = dispatch.NewToken(kind);
            tokenCount++;
            Check(token.Kind == kind && IsExpectedToken(kind, token), $"token dispatch {kind}");
        }

        Check(tokenCount == 167 && dispatch.NodeCount() == 167 && dispatch.TextCount() == 0, "exhaustive token dispatch counts");
        ExpectInvalid(() => dispatch.NewToken(Kind.QualifiedName), "invalid token kind");

        var modifierList = new ModifierList { Nodes = [factory.NewToken(Kind.ExportKeyword)] };
        var returnStatement = Require<ReturnStatement>(factory.NewReturnStatement(identifier));
        var block = Require<Block>(factory.NewBlock(factory.NewNodeList([returnStatement]), true));
        var function = Require<FunctionDeclaration>(
            factory.NewFunctionDeclaration(
                modifierList,
                factory.NewToken(Kind.AsteriskToken),
                identifier,
                null,
                factory.NewNodeList([Require<ParameterDeclaration>(factory.NewParameterDeclaration(null, null, identifier, null, null, null))]),
                null,
                null,
                block));
        var visited = Visit(function);
        Check(
            visited.Count == 5
            && visited[0].Kind == Kind.ExportKeyword
            && visited[1].Kind == Kind.AsteriskToken
            && ReferenceEquals(visited[2], identifier)
            && visited[3] is ParameterDeclaration
            && ReferenceEquals(visited[4], block),
            "function traversal order");

        var typeArgument = factory.NewKeywordTypeNode(Kind.StringKeyword);
        var firstArgument = factory.NewNumericLiteral("0", TokenFlags.None);
        var secondArgument = factory.NewNumericLiteral("1", TokenFlags.None);
        var call = Require<CallExpression>(
            factory.NewCallExpression(
                access,
                factory.NewToken(Kind.QuestionDotToken),
                factory.NewNodeList([typeArgument]),
                factory.NewNodeList([firstArgument, secondArgument]),
                NodeFlags.None));
        visited = Visit(call);
        Check(visited.Count == 5 && ReferenceEquals(visited[0], access) && ReferenceEquals(visited[2], typeArgument), "call traversal order");
        var callList = new List<Node>();
        Check(call.ForEachChild(child => { callList.Add(child); return ReferenceEquals(child, access); }), "traversal early stop");
        Check(callList.Count == 1, "traversal early stop count");

        var rawChildren = new Node[] { identifier, null!, typeArgument };
        var syntaxList = Require<SyntaxList>(factory.NewSyntaxList(rawChildren));
        visited = Visit(syntaxList);
        Check(visited.Count == 2 && ReferenceEquals(visited[0], identifier) && ReferenceEquals(visited[1], typeArgument), "syntax list traversal");

        var nameNode = factory.NewIdentifier("name");
        var typeNode = factory.NewKeywordTypeNode(Kind.StringKeyword);
        var commentList = factory.NewNodeList([factory.NewIdentifier("comment")]);
        var nameFirst = Require<JSDocParameterOrPropertyTag>(
            factory.NewJSDocParameterOrPropertyTag(Kind.JSDocParameterTag, identifier, nameNode, false, typeNode, true, commentList));
        visited = Visit(nameFirst);
        Check(ReferenceEquals(visited[1], nameNode) && ReferenceEquals(visited[2], typeNode), "JSDoc name-first order");
        var typeFirst = Require<JSDocParameterOrPropertyTag>(
            factory.NewJSDocParameterOrPropertyTag(Kind.JSDocPropertyTag, identifier, nameNode, false, typeNode, false, commentList));
        visited = Visit(typeFirst);
        Check(ReferenceEquals(visited[1], typeNode) && ReferenceEquals(visited[2], nameNode), "JSDoc type-first order");

        VerifyUpdateAndCloneRuntime(factory);
        VerifyVisitorRuntime(factory);
        VerifySourceFileVisitorRuntime(factory);
        VerifyBinderFlowLayoutRuntime(factory);
    }

    private static void VerifyUpdateAndCloneRuntime(NodeFactory factory)
    {
        var left = factory.NewIdentifier("left");
        var right = factory.NewIdentifier("right");
        var access = Require<PropertyAccessExpression>(
            factory.NewPropertyAccessExpression(left, null, left, NodeFlags.OptionalChain));
        access.Loc = new TypeScriptCS.Core.TextRange(5, 9);
        int nodesBefore = factory.NodeCount();
        int textBefore = factory.TextCount();
        Node unchanged = factory.UpdatePropertyAccessExpression(access, left, null, left, NodeFlags.OptionalChain);
        Check(ReferenceEquals(unchanged, access), "update identity fast path");
        Check(factory.NodeCount() == nodesBefore && factory.TextCount() == textBefore, "update fast path counts");

        var events = new List<string>();
        var hooked = new NodeFactory(new NodeFactoryHooks
        {
            OnCreate = node => events.Add($"create:{node.Kind}"),
            OnUpdate = (updated, original) => events.Add($"update:{original.Kind}:{(uint)updated.Flags}:{updated.Loc.Pos}"),
            OnClone = (updated, original) => events.Add($"clone:{original.Kind}:{(uint)updated.Flags}:{updated.Loc.Pos}"),
        });
        var oldExpression = Require<Identifier>(hooked.NewIdentifier("old"));
        var newExpression = Require<Identifier>(hooked.NewIdentifier("new"));
        var hookedAccess = Require<PropertyAccessExpression>(
            hooked.NewPropertyAccessExpression(oldExpression, null, oldExpression, NodeFlags.OptionalChain));
        hookedAccess.Loc = new TypeScriptCS.Core.TextRange(7, 12);
        events.Clear();
        nodesBefore = hooked.NodeCount();
        textBefore = hooked.TextCount();
        var updated = Require<PropertyAccessExpression>(
            hooked.UpdatePropertyAccessExpression(hookedAccess, newExpression, null, newExpression, NodeFlags.OptionalChain));
        Check(!ReferenceEquals(updated, hookedAccess), "update allocates changed node");
        Check(ReferenceEquals(updated.Expression, newExpression) && ReferenceEquals(updated.Name, newExpression), "update replaces children");
        Check(updated.Flags == NodeFlags.OptionalChain && updated.Loc == new TypeScriptCS.Core.TextRange(7, 12), "update copies flags and loc");
        Check(events.SequenceEqual(new[] { "create:PropertyAccessExpression", "update:PropertyAccessExpression:32:7" }), "update hook order and copied state");
        Check(hooked.NodeCount() == nodesBefore + 1 && hooked.TextCount() == textBefore, "update allocation counts");

        var original = Require<Identifier>(hooked.NewIdentifier("original"));
        original.Flags = NodeFlags.Let;
        original.Loc = new TypeScriptCS.Core.TextRange(3, 8);
        events.Clear();
        nodesBefore = hooked.NodeCount();
        textBefore = hooked.TextCount();
        var clone = Require<Identifier>(original.Clone(hooked));
        Check(!ReferenceEquals(clone, original) && clone.Text == "original", "clone creates equal identity field");
        Check(clone.Flags == NodeFlags.Let && clone.Loc == new TypeScriptCS.Core.TextRange(3, 8), "clone copies flags and loc");
        Check(events.SequenceEqual(new[] { "create:Identifier", "update:Identifier:1:3", "clone:Identifier:1:3" }), "clone hook order");
        Check(hooked.NodeCount() == nodesBefore + 1 && hooked.TextCount() == textBefore + 1, "clone counts");

        var plainToken = Require<Token>(hooked.NewToken(Kind.EqualsToken));
        plainToken.Loc = new TypeScriptCS.Core.TextRange(11, 12);
        events.Clear();
        nodesBefore = hooked.NodeCount();
        textBefore = hooked.TextCount();
        var tokenClone = Require<Token>(plainToken.Clone(hooked));
        Check(tokenClone.Kind == Kind.EqualsToken && tokenClone.Loc == new TypeScriptCS.Core.TextRange(11, 12), "token clone fields");
        Check(events.SequenceEqual(new[] { "create:EqualsToken", "update:EqualsToken:0:11", "clone:EqualsToken:0:11" }), "token clone hook order");
        Check(hooked.NodeCount() == nodesBefore + 1 && hooked.TextCount() == textBefore, "token clone counts");

        var aliasName = factory.NewIdentifier("Alias");
        var jsAlias = Require<TypeAliasDeclaration>(factory.NewJSTypeAliasDeclaration(null, aliasName, null, null));
        var aliasSame = Require<TypeAliasDeclaration>(factory.UpdateTypeAliasDeclaration(jsAlias, null, aliasName, null, null));
        Check(ReferenceEquals(aliasSame, jsAlias), "variant update identity");
        var otherAliasName = factory.NewIdentifier("Other");
        var aliasChanged = Require<TypeAliasDeclaration>(
            factory.UpdateTypeAliasDeclaration(jsAlias, null, otherAliasName, null, null));
        Check(aliasChanged.Kind == Kind.JSTypeAliasDeclaration && ReferenceEquals(aliasChanged.Name, otherAliasName), "variant update preserves kind");
        var aliasClone = Require<TypeAliasDeclaration>(jsAlias.Clone(factory));
        Check(aliasClone.Kind == Kind.JSTypeAliasDeclaration && ReferenceEquals(aliasClone.Name, aliasName), "variant clone preserves kind");

        var arrowParameters = factory.NewNodeList([]);
        var arrow = Require<ArrowFunction>(factory.NewArrowFunction(null, null, arrowParameters, null, null, null, left));
        var arrowToken = arrow.EqualsGreaterThanToken;
        nodesBefore = factory.NodeCount();
        var arrowClone = Require<ArrowFunction>(arrow.Clone(factory));
        Check(ReferenceEquals(arrowClone.EqualsGreaterThanToken, arrowToken), "arrow clone keeps token identity");
        Check(factory.NodeCount() == nodesBefore + 1, "arrow clone does not recreate supplied token");

        var sharedChildren = new Node[] { left, right };
        var syntaxList = Require<SyntaxList>(factory.NewSyntaxList(sharedChildren));
        syntaxList.Flags = NodeFlags.Let;
        syntaxList.Loc = new TypeScriptCS.Core.TextRange(2, 6);
        Check(ReferenceEquals(factory.UpdateSyntaxList(syntaxList, sharedChildren), syntaxList), "slice update same reference");
        var equalContent = new Node[] { left, right };
        var changedList = Require<SyntaxList>(factory.UpdateSyntaxList(syntaxList, equalContent));
        Check(!ReferenceEquals(changedList, syntaxList) && ReferenceEquals(changedList.Children, equalContent), "slice update compares backing identity");
        Check(changedList.Flags == NodeFlags.Let && changedList.Loc == new TypeScriptCS.Core.TextRange(2, 6), "slice update copies flags and loc");
        var emptyList = Require<SyntaxList>(factory.NewSyntaxList(Array.Empty<Node>()));
        Check(ReferenceEquals(factory.UpdateSyntaxList(emptyList, null), emptyList), "empty and nil slices compare equal");
        var listClone = Require<SyntaxList>(syntaxList.Clone(factory));
        Check(ReferenceEquals(listClone.Children, sharedChildren) && listClone.Flags == NodeFlags.Let, "slice clone shares array and copies flags");

        var synthetic = Require<SyntheticExpression>(factory.NewSyntheticExpression("value", false, null));
        Check(ReferenceEquals(factory.UpdateSyntheticExpression(synthetic, "value", false, null), synthetic), "interface value equality update");
        Check(!ReferenceEquals(factory.UpdateSyntheticExpression(synthetic, "other", false, null), synthetic), "interface value inequality update");

        var textA = new[] { "a" };
        var textB = new[] { "a" };
        var link = Require<JSDocLink>(factory.NewJSDocLink(null, textA));
        Check(ReferenceEquals(factory.UpdateJSDocLink(link, null, textA), link), "string slice update identity");
        Check(!ReferenceEquals(factory.UpdateJSDocLink(link, null, textB), link), "string slice update backing identity");

        var exportToken = factory.NewToken(Kind.ExportKeyword);
        var declareToken = factory.NewToken(Kind.DeclareKeyword);
        var modifierNodes = new Node[] { exportToken, declareToken };
        var modifierList = factory.NewModifierList(modifierNodes);
        Check(ReferenceEquals(modifierList.Nodes, modifierNodes), "modifier list node identity");
        Check(modifierList.ModifierFlags == (ModifierFlags.Export | ModifierFlags.Ambient), "modifier list flags");
        modifierList.Loc = new TypeScriptCS.Core.TextRange(0, 4);
        var modifierClone = modifierList.Clone(factory);
        Check(ReferenceEquals(modifierClone.Nodes, modifierNodes) && modifierClone.ModifierFlags == modifierList.ModifierFlags && modifierClone.Loc == modifierList.Loc, "modifier list clone");
    }

    private static void VerifyVisitorRuntime(NodeFactory factory)
    {
        var a = factory.NewIdentifier("a");
        var b = factory.NewIdentifier("b");
        var access = Require<PropertyAccessExpression>(
            factory.NewPropertyAccessExpression(a, null, a, NodeFlags.OptionalChain));
        access.Loc = new TypeScriptCS.Core.TextRange(2, 9);
        var identity = new NodeVisitor(node => node, factory);
        Check(ReferenceEquals(identity.VisitEachChild(access), access), "identity VisitEachChild");
        Check(ReferenceEquals(identity.VisitEachChild(a), a), "leaf VisitEachChild identity");

        var replacer = new NodeVisitor(node => ReferenceEquals(node, a) ? b : node, factory);
        var replaced = Require<PropertyAccessExpression>(replacer.VisitEachChild(access));
        Check(!ReferenceEquals(replaced, access), "visitor allocates changed node");
        Check(ReferenceEquals(replaced.Expression, b) && ReferenceEquals(replaced.Name, b), "visitor replaces required children");
        Check(replaced.Flags == access.Flags && replaced.Loc == access.Loc, "visitor preserves flags and loc");

        var dropper = new NodeVisitor(node => ReferenceEquals(node, a) ? null : node, factory);
        ExpectInvalidOperation(
            () => dropper.VisitEachChild(access),
            "Visitor returned nil for a required child",
            "required child nil");

        var oneList = Require<SyntaxList>(factory.NewSyntaxList(new Node[] { a }));
        Check(ReferenceEquals(identity.VisitNode(oneList), a), "VisitNode lifts single SyntaxList child");
        var twoList = Require<SyntaxList>(factory.NewSyntaxList(new Node[] { a, b }));
        ExpectInvalidOperation(
            () => identity.VisitNode(twoList),
            "Expected only a single node to be written to output",
            "VisitNode rejects multi-child SyntaxList");

        var embedded = new NodeVisitor(node => node is Identifier ? twoList : node, factory);
        var liftedBlock = Require<Block>(embedded.VisitEmbeddedStatement(a));
        Check(liftedBlock.MultiLine, "embedded SyntaxList lifts to multi-line Block");
        Check(liftedBlock.Statements?.Nodes is { Length: 2 } liftedNodes
            && ReferenceEquals(liftedNodes[0], a)
            && ReferenceEquals(liftedNodes[1], b), "lifted block children");

        var nodeList = factory.NewNodeList(new Node[] { a });
        nodeList.Loc = new TypeScriptCS.Core.TextRange(4, 8);
        Check(ReferenceEquals(identity.VisitNodes(nodeList), nodeList), "unchanged VisitNodes identity");
        var remover = new NodeVisitor(node => ReferenceEquals(node, a) ? null : node, factory);
        var removed = remover.VisitNodes(nodeList)
            ?? throw new InvalidDataException("VisitNodes returned null.");
        Check(!ReferenceEquals(removed, nodeList), "removed VisitNodes allocates");
        Check(removed.Nodes is { Length: 0 } && removed.Loc == nodeList.Loc, "removed VisitNodes preserves loc");
        var flattener = new NodeVisitor(node => ReferenceEquals(node, a) ? twoList : node, factory);
        var flattened = flattener.VisitNodes(nodeList);
        Check(flattened?.Nodes is { Length: 2 } flatNodes
            && ReferenceEquals(flatNodes[0], a)
            && ReferenceEquals(flatNodes[1], b), "VisitNodes flattens SyntaxList");

        var exportToken = factory.NewToken(Kind.ExportKeyword);
        var declareToken = factory.NewToken(Kind.DeclareKeyword);
        var modifiers = factory.NewModifierList(new Node[] { exportToken, declareToken });
        modifiers.Loc = new TypeScriptCS.Core.TextRange(1, 3);
        Check(ReferenceEquals(identity.VisitModifiers(modifiers), modifiers), "unchanged VisitModifiers identity");
        var modifierVisitor = new NodeVisitor(node => ReferenceEquals(node, exportToken) ? a : node, factory);
        var updatedModifiers = modifierVisitor.VisitModifiers(modifiers)
            ?? throw new InvalidDataException("VisitModifiers returned null.");
        Check(!ReferenceEquals(updatedModifiers, modifiers), "changed VisitModifiers allocates");
        Check(updatedModifiers.Nodes is { Length: 2 } modifierItems
            && ReferenceEquals(modifierItems[0], a)
            && ReferenceEquals(modifierItems[1], declareToken), "VisitModifiers children");
        Check(updatedModifiers.ModifierFlags == ModifierFlags.Ambient && updatedModifiers.Loc == modifiers.Loc, "VisitModifiers flags and loc");

        var children = new Node[] { a, b };
        var syntaxList = Require<SyntaxList>(factory.NewSyntaxList(children));
        Check(ReferenceEquals(identity.VisitEachChild(syntaxList), syntaxList), "SameMap unchanged identity");
        var changedSyntax = Require<SyntaxList>(replacer.VisitEachChild(syntaxList));
        Check(!ReferenceEquals(changedSyntax, syntaxList) && !ReferenceEquals(changedSyntax.Children, children), "SameMap allocates on change");
        Check(changedSyntax.Children is { Length: 2 } changedChildren
            && ReferenceEquals(changedChildren[0], b)
            && ReferenceEquals(changedChildren[1], b), "SameMap mapped children");
        Check(ReferenceEquals(children[0], a) && ReferenceEquals(children[1], b), "SameMap leaves source array unchanged");

        var tagName = factory.NewIdentifier("tag");
        var qualifiedName = Require<QualifiedName>(factory.NewQualifiedName(a, b));
        var typeExpression = factory.NewKeywordTypeNode(Kind.StringKeyword);
        var commentNode = factory.NewNumericLiteral("1", TokenFlags.None);
        var commentList = factory.NewNodeList(new Node[] { commentNode });
        var order = new List<Kind>();
        var orderVisitor = new NodeVisitor(node => { order.Add(node!.Kind); return node; }, factory);
        var nameFirst = Require<JSDocParameterOrPropertyTag>(
            factory.NewJSDocParameterOrPropertyTag(Kind.JSDocParameterTag, tagName, qualifiedName, false, typeExpression, true, commentList));
        orderVisitor.VisitEachChild(nameFirst);
        Check(order.SequenceEqual(new[] { Kind.Identifier, Kind.QualifiedName, Kind.StringKeyword, Kind.NumericLiteral }), "VisitEachChild name-first order");
        order.Clear();
        var typeFirst = Require<JSDocParameterOrPropertyTag>(
            factory.NewJSDocParameterOrPropertyTag(Kind.JSDocPropertyTag, tagName, qualifiedName, false, typeExpression, false, commentList));
        orderVisitor.VisitEachChild(typeFirst);
        Check(order.SequenceEqual(new[] { Kind.Identifier, Kind.StringKeyword, Kind.QualifiedName, Kind.NumericLiteral }), "VisitEachChild type-first order");

        int nodeHookHits = 0;
        var hookedVisitor = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks
            {
                VisitNode = (node, _) =>
                {
                    nodeHookHits++;
                    return ReferenceEquals(node, a) ? b : node;
                },
            });
        var hookResult = Require<PropertyAccessExpression>(hookedVisitor.VisitEachChild(access));
        Check(nodeHookHits >= 2 && ReferenceEquals(hookResult.Expression, b) && ReferenceEquals(hookResult.Name, b), "VisitNode hook dispatch");

        int embeddedHits = 0;
        var ifStatement = Require<IfStatement>(factory.NewIfStatement(a, a, b));
        var embeddedHookVisitor = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks
            {
                VisitEmbeddedStatement = (node, _) =>
                {
                    embeddedHits++;
                    return node;
                },
            });
        embeddedHookVisitor.VisitEachChild(ifStatement);
        Check(embeddedHits == 2, "VisitEmbeddedStatement hook dispatch");

        var parameter = Require<ParameterDeclaration>(factory.NewParameterDeclaration(null, null, a, null, null, null));
        var parameters = factory.NewNodeList(new Node[] { parameter });
        var block = Require<Block>(factory.NewBlock(factory.NewNodeList(Array.Empty<Node>()), true));
        var function = Require<FunctionDeclaration>(
            factory.NewFunctionDeclaration(null, null, a, null, parameters, null, null, block));
        int parameterHits = 0;
        int bodyHits = 0;
        int modifierHookHits = 0;
        int tokenHookHits = 0;
        var functionHookVisitor = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks
            {
                VisitParameters = (nodes, _) =>
                {
                    parameterHits++;
                    return nodes;
                },
                VisitFunctionBody = (node, _) =>
                {
                    bodyHits++;
                    return node;
                },
                VisitModifiers = (nodes, _) =>
                {
                    modifierHookHits++;
                    return nodes;
                },
                VisitToken = (node, _) =>
                {
                    tokenHookHits++;
                    return node;
                },
            });
        functionHookVisitor.VisitEachChild(function);
        Check(parameterHits == 1 && bodyHits == 1, "parameter and function body hook dispatch");
        modifierHookHits = 0;
        functionHookVisitor.VisitModifiersWithHooks(modifiers);
        functionHookVisitor.VisitTokenWithHooks(exportToken);
        Check(modifierHookHits == 1 && tokenHookHits == 1, "modifier and token hook dispatch");

        var noVisit = new NodeVisitor(null, factory, new NodeVisitorHooks { VisitNode = (node, _) => b });
        Check(ReferenceEquals(noVisit.VisitEachChild(access), access), "nil Visit bypasses hooks and traversal");
        var (_, sliceChanged) = identity.VisitSlice(null);
        Check(!sliceChanged, "nil VisitSlice returns unchanged");
    }

    private static void VerifySourceFileVisitorRuntime(NodeFactory factory)
    {
        var statementA = factory.NewExpressionStatement(factory.NewIdentifier("a"));
        var statementB = factory.NewExpressionStatement(factory.NewIdentifier("b"));
        var statements = factory.NewNodeList(new Node[] { statementA });
        var endOfFile = factory.NewToken(Kind.EndOfFile);
        var source = Require<SourceFile>(factory.NewSourceFile(default, "a", statements, endOfFile));
        source.Loc = new TypeScriptCS.Core.TextRange(0, 1);
        source.Flags = NodeFlags.JavaScriptFile;
        source.ScriptKind = TypeScriptCS.Core.ScriptKind.TS;
        source.IsDeclarationFile = true;
        var imports = new Node[] { factory.NewStringLiteral("import", TokenFlags.None) };
        source.Imports = imports;

        var identity = new NodeVisitor(node => node, factory);
        int nodesBefore = factory.NodeCount();
        Check(ReferenceEquals(identity.VisitEachChild(source), source), "SourceFile identity VisitEachChild");
        Check(ReferenceEquals(new NodeVisitor(node => node, factory).VisitEachChild(source), source), "NodeVisitor dispatch to SourceFile");
        Check(factory.NodeCount() == nodesBefore, "SourceFile identity visit count");

        var replacer = new NodeVisitor(node => ReferenceEquals(node, statementA) ? statementB : node, factory);
        var updated = Require<SourceFile>(replacer.VisitEachChild(source));
        Check(!ReferenceEquals(updated, source), "SourceFile visitor allocates on change");
        Check(updated.Statements?.Nodes is { Length: 1 } updatedStatements
            && ReferenceEquals(updatedStatements[0], statementB), "SourceFile visitor replaces statement");
        Check(ReferenceEquals(updated.EndOfFileToken, endOfFile), "SourceFile visitor preserves EOF identity");
        Check(updated.Text == source.Text && ReferenceEquals(updated.Imports, imports), "SourceFile visitor copies metadata");
        Check(updated.ScriptKind == source.ScriptKind && updated.IsDeclarationFile, "SourceFile visitor copies parser metadata");
        Check(updated.Flags == source.Flags && updated.Loc == source.Loc, "SourceFile visitor copies flags and loc");
        Check(ReferenceEquals(statements.Nodes?[0], statementA), "SourceFile visitor leaves source list unchanged");

        int topLevelHits = 0;
        var replacementStatements = factory.NewNodeList(new Node[] { statementA, statementB });
        var topLevelVisitor = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks
            {
                VisitTopLevelStatements = (nodes, _) =>
                {
                    topLevelHits++;
                    return replacementStatements;
                },
            });
        var topLevelUpdated = Require<SourceFile>(topLevelVisitor.VisitEachChild(source));
        Check(topLevelHits == 1 && ReferenceEquals(topLevelUpdated.Statements, replacementStatements), "SourceFile top-level statement hook");

        var replacementEof = factory.NewToken(Kind.EndOfFile);
        int tokenHits = 0;
        var tokenVisitor = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks
            {
                VisitToken = (node, _) =>
                {
                    tokenHits++;
                    return replacementEof;
                },
            });
        var tokenUpdated = Require<SourceFile>(tokenVisitor.VisitEachChild(source));
        Check(tokenHits == 1 && ReferenceEquals(tokenUpdated.EndOfFileToken, replacementEof), "SourceFile token hook");
        Check(ReferenceEquals(tokenUpdated.Statements, statements), "SourceFile token-only update keeps statements");

        var dropStatements = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks { VisitTopLevelStatements = (_, _) => null });
        ExpectInvalidOperation(
            () => dropStatements.VisitEachChild(source),
            "Visitor returned nil for a required child",
            "SourceFile required statements");
        var dropEof = new NodeVisitor(
            node => node,
            factory,
            new NodeVisitorHooks { VisitToken = (_, _) => null });
        ExpectInvalidOperation(
            () => dropEof.VisitEachChild(source),
            "Visitor returned nil for a required child",
            "SourceFile required EOF");

        var visitedNodes = new List<Node>();
        var visitSourceVisitor = new NodeVisitor(
            node =>
            {
                visitedNodes.Add(node!);
                return node;
            },
            factory);
        Check(ReferenceEquals(visitSourceVisitor.VisitSourceFile(source), source), "VisitSourceFile extension identity");
        Check(visitedNodes.Count == 1 && ReferenceEquals(visitedNodes[0], source), "VisitSourceFile callback");

        var cloned = Require<SourceFile>(((Node)source).Clone(factory));
        Check(!ReferenceEquals(cloned, source) && ReferenceEquals(cloned.Statements, statements), "SourceFile Clone through Node interface");
        Check(ReferenceEquals(cloned.EndOfFileToken, endOfFile) && ReferenceEquals(cloned.Imports, imports), "SourceFile Clone shares children and metadata");
        Check(cloned.Text == source.Text && cloned.Flags == source.Flags && cloned.Loc == source.Loc, "SourceFile Clone copies core fields");
    }

    private static void VerifyBinderFlowLayoutRuntime(NodeFactory factory)
    {
        Symbol symbol = Symbol.NewSymbol();
        SymbolTable table = SymbolTable.NewSymbolTable();
        var identifier = Require<Identifier>(factory.NewIdentifier("name"));
        var identifierFlow = new FlowNode { Node = identifier };
        identifier.FlowNode = identifierFlow;
        IFlowNodeBase flowBase = identifier;
        Check(ReferenceEquals(flowBase.FlowNode, identifierFlow), "Identifier FlowNode interface slot");
        var identifierClone = Require<Identifier>(identifier.Clone(factory));
        Check(identifierClone.FlowNode is null, "Clone does not copy binder FlowNode slot");

        var variable = Require<VariableDeclaration>(
            factory.NewVariableDeclaration(identifier, null, null, null));
        variable.Symbol = symbol;
        variable.LocalSymbol = symbol;
        IDeclarationBase declarationBase = variable;
        IExportableBase exportableBase = variable;
        Check(ReferenceEquals(declarationBase.Symbol, symbol), "DeclarationBase Symbol slot");
        Check(ReferenceEquals(exportableBase.LocalSymbol, symbol), "ExportableBase LocalSymbol slot");

        var block = Require<Block>(factory.NewBlock(factory.NewNodeList(Array.Empty<Node>()), true));
        block.Locals = table;
        block.NextContainer = identifier;
        ILocalsContainerBase localsBase = block;
        Check(ReferenceEquals(localsBase.Locals, table) && ReferenceEquals(localsBase.NextContainer, identifier), "LocalsContainerBase slots");

        var parameter = Require<ParameterDeclaration>(
            factory.NewParameterDeclaration(null, null, identifier, null, null, null));
        var parameters = factory.NewNodeList(new Node[] { parameter });
        var function = Require<FunctionDeclaration>(
            factory.NewFunctionDeclaration(null, null, identifier, null, parameters, null, null, block));
        var functionFlow = new FlowNode { Node = function };
        var endFlow = new FlowNode();
        var returnFlow = new FlowNode();
        function.FlowNode = functionFlow;
        function.Symbol = symbol;
        function.LocalSymbol = symbol;
        function.Locals = table;
        function.NextContainer = identifier;
        function.EndFlowNode = endFlow;
        function.ReturnFlowNode = returnFlow;
        IFunctionLikeWithBodyBase functionBase = function;
        IFlowNodeBase functionFlowBase = function;
        IBodyBase bodyBase = function;
        ILocalsContainerBase functionLocals = function;
        Check(ReferenceEquals(functionBase.EndFlowNode, endFlow), "FunctionLike EndFlowNode slot");
        Check(ReferenceEquals(functionFlowBase.FlowNode, functionFlow), "FunctionDeclaration FlowNode slot");
        Check(ReferenceEquals(bodyBase.Body, block) && ReferenceEquals(bodyBase.EndFlowNode, endFlow), "BodyBase EndFlowNode slot");
        Check(ReferenceEquals(functionLocals.Locals, table) && ReferenceEquals(functionLocals.NextContainer, identifier), "Function locals slots");
        Check(ReferenceEquals(function.Symbol, symbol) && ReferenceEquals(function.LocalSymbol, symbol) && ReferenceEquals(function.ReturnFlowNode, returnFlow), "FunctionDeclaration binder fields");

        var caseClause = Require<CaseClause>(
            factory.NewCaseClause(identifier, factory.NewNodeList(Array.Empty<Node>())));
        var fallthroughFlow = new FlowNode();
        caseClause.FallthroughFlowNode = fallthroughFlow;
        ICaseOrDefaultClauseBase clauseBase = caseClause;
        Check(ReferenceEquals(clauseBase.FallthroughFlowNode, fallthroughFlow), "CaseOrDefaultClauseBase FallthroughFlowNode slot");

        var source = Require<SourceFile>(
            factory.NewSourceFile(default, "", factory.NewNodeList(Array.Empty<Node>()), factory.NewToken(Kind.EndOfFile)));
        source.Symbol = symbol;
        source.Locals = table;
        source.NextContainer = identifier;
        declarationBase = source;
        localsBase = source;
        Check(ReferenceEquals(declarationBase.Symbol, symbol), "SourceFile Symbol slot");
        Check(ReferenceEquals(localsBase.Locals, table) && ReferenceEquals(localsBase.NextContainer, identifier), "SourceFile locals slots");
        var sourceClone = Require<SourceFile>(((Node)source).Clone(factory));
        Check(sourceClone.Symbol is null && sourceClone.Locals is null, "SourceFile Clone does not copy binder slots");
    }

    private static bool IsExpectedToken(Kind kind, Node token) => kind switch
    {
        Kind.NumericLiteral => token is NumericLiteral,
        Kind.BigIntLiteral => token is BigIntLiteral,
        Kind.StringLiteral => token is StringLiteral,
        Kind.JsxText => token is JsxText,
        Kind.RegularExpressionLiteral => token is RegularExpressionLiteral,
        Kind.NoSubstitutionTemplateLiteral => token is NoSubstitutionTemplateLiteral,
        Kind.TemplateHead => token is TemplateHead,
        Kind.TemplateMiddle => token is TemplateMiddle,
        Kind.TemplateTail => token is TemplateTail,
        Kind.Identifier => token is Identifier,
        Kind.PrivateIdentifier => token is PrivateIdentifier,
        Kind.FalseKeyword or Kind.ImportKeyword or Kind.NullKeyword or Kind.SuperKeyword or Kind.ThisKeyword or Kind.TrueKeyword => token is KeywordExpression,
        Kind.VoidKeyword or Kind.AnyKeyword or Kind.BooleanKeyword or Kind.IntrinsicKeyword or Kind.NeverKeyword or Kind.NumberKeyword or Kind.ObjectKeyword or Kind.StringKeyword or Kind.SymbolKeyword or Kind.UndefinedKeyword or Kind.UnknownKeyword or Kind.BigIntKeyword => token is KeywordTypeNode,
        _ => token is Token,
    };

    private static List<Node> Visit(Node node)
    {
        var result = new List<Node>();
        node.ForEachChild(child => { result.Add(child); return false; });
        return result;
    }

    private static T Require<T>(Node? node) where T : Node =>
        node is T typed ? typed : throw new InvalidDataException($"Unexpected node type; expected {nameof(T)}.");

    private static void ExpectInvalid(Action action, string description)
    {
        try
        {
            action();
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }

        throw new InvalidDataException($"Expected ArgumentOutOfRangeException: {description}.");
    }

    private static void ExpectInvalidOperation(Action action, string expectedMessage, string description)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException exception) when (exception.Message == expectedMessage)
        {
            return;
        }

        throw new InvalidDataException($"Expected InvalidOperationException: {description}.");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidDataException(description);
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
    {
        string? path = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] != "--upstream" || index + 1 >= args.Length)
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal/ast>");
            }

            path = args[++index];
        }

        path ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal", "ast");
        path = Path.GetFullPath(path);
        RequireFile(Path.Combine(path, "ast_generated.go"));
        return path;
    }

    private static List<string> ParseGoParameterNames(string text) =>
        string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim().Split(' ', 2)[0])
                .ToList();

    private static List<string> ParseCSharpParameterNames(string text) =>
        string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim().Split(' ', 2)[1].TrimStart('@'))
                .ToList();

    private static string ExtractBraceBlock(string text, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < text.Length; index++)
        {
            if (text[index] == '{')
            {
                depth++;
            }
            else if (text[index] == '}' && --depth == 0)
            {
                return text[openBrace..(index + 1)];
            }
        }

        throw new InvalidDataException("Unterminated Go block.");
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string Pascal(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private static void RequireFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Required file was not found: {path}");
        }
    }
}
