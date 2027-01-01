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
            VerifyFactorySignatures(go, factory);
            VerifyFactoryBodies(go, factory);
            VerifyForEachChildOrder(go, types);
            VerifyRuntimeBehavior();
            Console.WriteLine("PASS 194 factories, 167 ForEachChild orders, Token dispatch, hooks, masks, and runtime traversal");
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
