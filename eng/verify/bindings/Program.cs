// Apache-2.0 modifications: differential verifier for the binding-pattern and
// binding-element slice ported from microsoft/TypeScript v7.1.2 internal/parser/parser.go.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace BindingsVerifier;

internal static class Program
{
    private static readonly string[] Sources =
    [
        "const [] = 0;",
        "const [a] = 0;",
        "const [a, b] = 0;",
        "const [,] = 0;",
        "const [, a] = 0;",
        "const [a, , b] = 0;",
        "const [a,] = 0;",
        "const [...rest] = 0;",
        "const [a = 1, ...rest] = 0;",
        "const [a = b in c] = 0;",
        "const [{x}, [y = 2]] = 0;",
        "const [café, 名字 = \"😀\"] = 0;",
        "const [ /* lead */ x ,\n  y = 1 ] = 0;",
        "const [a, /* trailing */] = 0;",
        "const {} = 0;",
        "const {a} = 0;",
        "const {a, b} = 0;",
        "const {a,} = 0;",
        "const {a: x} = 0;",
        "const {a: x = 1, b = 2} = 0;",
        "const {x = left in right} = 0;",
        "const {\"a\": x, 0: y, 1n: z} = 0;",
        "const {...rest} = 0;",
        "const {default: value, type = 1} = 0;",
        "const {[key]: value} = 0;",
        "const {[a + b]: value} = 0;",
        "const {a: [b, {c}], d: {e = 1}} = 0;",
        "const {\n a: b,\n ...rest\n} = 0;",
        "let {\"café\": café} = 0; var [名字] = 1;",
    ];

    private static readonly string[] DefaultProductionSources =
    [
        "const [];",
        "const [a, b];",
        "const [, a, , ...rest, [b, {c}]];",
        "const [café, 名字];",
        "const {a, b: c};",
        "const {default: value, type};",
        "const {\"a\": x, 0: y, 1n: z};",
        "const {...rest};",
        "const {a: [b, {c}], d: {...tail}};",
        "const {\"café\": café};",
        "const [ /* lead */ a, /* omitted */ , b,];",
        "let {a: x}; var [y, z];",
        "const [a = 1, ...rest] = 0;",
        "const [a = b in c] = 0;",
        "const [{x}, [y = 2]] = 0;",
        "const {a: x = 1, b = 2} = 0;",
        "const {x = left in right} = 0;",
        "const {a: [b, {c}], d: {e = 1}} = 0;",
        "let target = source;",
        "const [café] = \"😀\";",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            VerifyDefaultProductionPath();
            VerifyContextAndOrdering();
            VerifyNodeIdentityAndFields();
            VerifyVariableAndIdentifierIntegration();
            await VerifyAgainstGoOracleAsync(internalDirectory);

            await Console.Out.WriteLineAsync(
                $"PASS bindings ({Sources.Length} Go-oracle delegate cases, {DefaultProductionSources.Length} Go-oracle default-production cases without external delegates, array/object patterns, elisions, rest elements, nested patterns, UTF-8 byte offsets, parent links/identity, and context restoration)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveInternalDirectory(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(internalDirectory);
        if (!File.Exists(Path.Combine(candidate, "parser", "parser.go")))
        {
            string nested = Path.Combine(candidate, "internal");
            if (File.Exists(Path.Combine(nested, "parser", "parser.go")))
            {
                candidate = nested;
            }
            else
            {
                throw new DirectoryNotFoundException(
                    "The --upstream argument must identify a tsc/internal directory containing parser/parser.go.");
            }
        }

        return candidate;
    }

    private static void VerifyDefaultProductionPath()
    {
        Parser arrayParser = NewInitializedParser("[]");
        var arrayPattern = (BindingPattern)arrayParser.ParseIdentifierOrPattern();
        Require(arrayPattern.Kind == Kind.ArrayBindingPattern, "default array pattern kind");
        Require(arrayPattern.Elements is not null && arrayPattern.Elements.Nodes is null, "empty array pattern must use real list parsing");
        Require(arrayParser.Token == Kind.EndOfFile, "default array pattern token position");
        Require(
            arrayParser.ParseDelimitedListHook is null
                && arrayParser.ParseArrayBindingPatternHook is null
                && arrayParser.ParseObjectBindingPatternHook is null
                && arrayParser.ParsePropertyNameHook is null,
            "default array path must not install external delegates");

        Parser objectParser = NewInitializedParser("{a, b: c, ...rest}");
        var objectPattern = (BindingPattern)objectParser.ParseIdentifierOrPattern();
        Require(objectPattern.Kind == Kind.ObjectBindingPattern, "default object pattern kind");
        Node[] objectElements = objectPattern.Elements!.Nodes!;
        Require(objectElements.Length == 3, $"default object element count: {objectElements.Length}");
        var shorthand = (BindingElement)objectElements[0];
        Require(shorthand.PropertyName is null && shorthand.Name is Identifier { Text: "a" }, "default object shorthand");
        var renamed = (BindingElement)objectElements[1];
        Require(renamed.PropertyName is Identifier { Text: "b" } && renamed.Name is Identifier { Text: "c" }, "default object rename");
        var rest = (BindingElement)objectElements[2];
        Require(rest.DotDotDotToken is { Kind: Kind.DotDotDotToken } && rest.Name is Identifier { Text: "rest" }, "default object rest");
        Require(objectParser.Token == Kind.EndOfFile, "default object pattern token position");
        Require(
            objectParser.ParseDelimitedListHook is null
                && objectParser.ParseArrayBindingPatternHook is null
                && objectParser.ParseObjectBindingPatternHook is null
                && objectParser.ParsePropertyNameHook is null,
            "default object path must not install external delegates");

        Parser initializerParser = NewInitializedParser("[a = 1]");
        var initializerPattern = (BindingPattern)initializerParser.ParseIdentifierOrPattern();
        var initializerElement = (BindingElement)initializerPattern.Elements!.Nodes![0];
        Require(initializerPattern.Kind == Kind.ArrayBindingPattern, "default initializer array pattern kind");
        Require(initializerElement.Name is Identifier { Text: "a" }, "default initializer array binding name");
        Require(initializerElement.Initializer is NumericLiteral { Text: "1" }, "default array initializer value");
        Require(initializerParser.Token == Kind.EndOfFile, "default array initializer token position");
        Require(
            initializerParser.ParseAssignmentExpressionOrHigherHook is null,
            "default array initializer must use the real assignment-expression entry");

        Parser objectInitializerParser = NewInitializedParser("{a = 1}");
        var objectInitializerPattern = (BindingPattern)objectInitializerParser.ParseIdentifierOrPattern();
        var objectInitializerElement = (BindingElement)objectInitializerPattern.Elements!.Nodes![0];
        Require(objectInitializerPattern.Kind == Kind.ObjectBindingPattern, "default initializer object pattern kind");
        Require(objectInitializerElement.PropertyName is null, "default initializer shorthand property name");
        Require(objectInitializerElement.Name is Identifier { Text: "a" }, "default initializer object binding name");
        Require(objectInitializerElement.Initializer is NumericLiteral { Text: "1" }, "default object initializer value");
        Require(objectInitializerParser.Token == Kind.EndOfFile, "default object initializer token position");
        Require(
            objectInitializerParser.ParseAssignmentExpressionOrHigherHook is null,
            "default object initializer must use the real assignment-expression entry");

        Parser computedProperty = NewInitializedParser("{[key]: value}");
        ExpectNotSupported(() => computedProperty.ParseIdentifierOrPattern(), "ParsePropertyName");
    }

    private static void VerifyContextAndOrdering()
    {
        const NodeFlags savedArrayFlags = NodeFlags.DisallowInContext | NodeFlags.AwaitContext;
        Parser arrayParser = NewInitializedParser("[a = b in c]");
        arrayParser.ContextFlags = savedArrayFlags;
        arrayParser.ParseArrayBindingPatternHook = arrayParser.ParseArrayBindingPatternCore;
        bool arrayListChecked = false;
        bool arrayAssignmentChecked = false;
        arrayParser.ParseDelimitedListHook = (kind, parseElement) =>
        {
            Require(kind == ParsingContext.ArrayBindingElements, $"array list context: {kind}");
            Require(!arrayParser.InDisallowInContext(), "array elements must parse with disallow-in cleared");
            Require(
                (arrayParser.ContextFlags & NodeFlags.AwaitContext) != 0,
                "array elements must retain unrelated context flags");
            arrayListChecked = true;
            return ParseDelimitedListForSlice(arrayParser, kind, parseElement);
        };
        arrayParser.ParseAssignmentExpressionOrHigherHook = () =>
        {
            Require(!arrayParser.InDisallowInContext(), "array initializer must parse with disallow-in cleared");
            arrayAssignmentChecked = true;
            return arrayParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        };

        Node arrayPatternNode = arrayParser.ParseIdentifierOrPattern();
        Require(arrayListChecked, "array list delegate was not called");
        Require(arrayAssignmentChecked, "array initializer delegate was not called");
        Require(arrayParser.Token == Kind.EndOfFile, $"array pattern stopped at {arrayParser.Token}");
        Require(arrayParser.ContextFlags == savedArrayFlags, "array pattern must restore saved context flags");
        Require(
            (arrayPatternNode.Flags & NodeFlags.DisallowInContext) != 0,
            "array binding pattern must finish after disallow-in is restored");
        Require(
            (arrayPatternNode.Flags & NodeFlags.AwaitContext) != 0,
            "array binding pattern must keep unrelated context flags");

        var arrayPattern = (BindingPattern)arrayPatternNode;
        var arrayElement = (BindingElement)arrayPattern.Elements!.Nodes![0];
        Require((arrayElement.Flags & NodeFlags.DisallowInContext) == 0, "array element must clear disallow-in");
        Require(
            arrayElement.Initializer is BinaryExpression
            {
                OperatorToken.Kind: Kind.InKeyword,
            },
            "array default initializer must consume the in operator while context is cleared");

        const NodeFlags savedObjectFlags = NodeFlags.DisallowInContext | NodeFlags.DecoratorContext;
        Parser objectParser = NewInitializedParser("{key: [value = left in right]}");
        objectParser.ContextFlags = savedObjectFlags;
        objectParser.ParseArrayBindingPatternHook = objectParser.ParseArrayBindingPatternCore;
        objectParser.ParseObjectBindingPatternHook = objectParser.ParseObjectBindingPatternCore;
        bool objectPropertyChecked = false;
        bool objectListChecked = false;
        bool nestedArrayListChecked = false;
        bool objectAssignmentChecked = false;
        objectParser.ParseDelimitedListHook = (kind, parseElement) =>
        {
            Require(
                kind is ParsingContext.ObjectBindingElements or ParsingContext.ArrayBindingElements,
                $"object/nested list context: {kind}");
            Require(!objectParser.InDisallowInContext(), "object elements must parse with disallow-in cleared");
            Require(
                (objectParser.ContextFlags & NodeFlags.DecoratorContext) != 0,
                "object elements must retain unrelated context flags");
            if (kind == ParsingContext.ObjectBindingElements)
            {
                objectListChecked = true;
            }
            else
            {
                nestedArrayListChecked = true;
            }

            return ParseDelimitedListForSlice(objectParser, kind, parseElement);
        };
        objectParser.ParsePropertyNameHook = () =>
        {
            Require(!objectParser.InDisallowInContext(), "object property names must parse with disallow-in cleared");
            objectPropertyChecked = true;
            return ParsePropertyNameForSlice(objectParser);
        };
        objectParser.ParseAssignmentExpressionOrHigherHook = () =>
        {
            Require(!objectParser.InDisallowInContext(), "nested initializer must parse with disallow-in cleared");
            objectAssignmentChecked = true;
            return objectParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        };

        Node objectPatternNode = objectParser.ParseIdentifierOrPattern();
        Require(objectListChecked, "object list delegate was not called");
        Require(nestedArrayListChecked, "nested array list delegate was not called");
        Require(objectPropertyChecked, "property-name delegate was not called");
        Require(objectAssignmentChecked, "nested initializer delegate was not called");
        Require(objectParser.Token == Kind.EndOfFile, $"object pattern stopped at {objectParser.Token}");
        Require(objectParser.ContextFlags == savedObjectFlags, "object pattern must restore saved context flags");
        Require(
            (objectPatternNode.Flags & NodeFlags.DisallowInContext) != 0,
            "object binding pattern must finish after disallow-in is restored");
        Require(
            (objectPatternNode.Flags & NodeFlags.DecoratorContext) != 0,
            "object binding pattern must keep unrelated context flags");

        var objectPattern = (BindingPattern)objectPatternNode;
        var objectElement = (BindingElement)objectPattern.Elements!.Nodes![0];
        Require((objectElement.Flags & NodeFlags.DisallowInContext) == 0, "object element must clear disallow-in");
        Require(objectElement.Name is BindingPattern { Kind: Kind.ArrayBindingPattern }, "object value must be array pattern");
        Require(
            ((BindingElement)((BindingPattern)objectElement.Name!).Elements!.Nodes![0]).Initializer
                is BinaryExpression { OperatorToken.Kind: Kind.InKeyword },
            "object nested default must consume in while context is cleared");
    }

    private static void VerifyNodeIdentityAndFields()
    {
        const string source = "const [first = 1, , ...rest, { key, \"renamed\": target = 2, ...tail }] = 0;";
        Parser parser = CreateParser(source);
        var statement = (VariableStatement)parser.ParseVariableStatement(
            parser.NodePos(),
            parser.GetJSDocScannerInfo(),
            null);
        Require(parser.Token == Kind.EndOfFile, $"statement stopped at {parser.Token}");
        Require(statement.Loc == new TextRange(0, source.Length), $"statement range: {statement.Loc}");

        var declarationList = (VariableDeclarationList)statement.DeclarationList!;
        var declaration = (VariableDeclaration)declarationList.Declarations!.Nodes![0];
        var pattern = (BindingPattern)declaration.Name!;
        Require(pattern.Kind == Kind.ArrayBindingPattern, "declaration name must be array binding pattern");
        Require(ReferenceEquals(declarationList.Parent, statement), "declaration list parent");
        Require(ReferenceEquals(declaration.Parent, declarationList), "declaration parent");
        Require(ReferenceEquals(pattern.Parent, declaration), "binding pattern parent");
        Require(ReferenceEquals(declaration.Initializer!.Parent, declaration), "declaration initializer parent");

        Node[] arrayElements = pattern.Elements!.Nodes!;
        Require(arrayElements.Length == 4, $"array element count: {arrayElements.Length}");
        var first = (BindingElement)arrayElements[0];
        var omitted = (BindingElement)arrayElements[1];
        var rest = (BindingElement)arrayElements[2];
        var nestedElement = (BindingElement)arrayElements[3];
        Require(first.DotDotDotToken is null && first.PropertyName is null, "ordinary array element must have no rest/property name");
        Require(first.Name is Identifier { Text: "first" }, "ordinary array binding name");
        Require(first.Initializer is NumericLiteral { Text: "1" }, "ordinary array initializer");
        Require(ReferenceEquals(first.Name!.Parent, first), "array binding name parent");
        Require(ReferenceEquals(first.Initializer!.Parent, first), "array initializer parent");

        Require(omitted.Kind == Kind.BindingElement, "array elision must remain a BindingElement");
        Require(
            omitted.DotDotDotToken is null && omitted.PropertyName is null && omitted.Name is null && omitted.Initializer is null,
            "array elision fields must all be null");

        Require(rest.DotDotDotToken is { Kind: Kind.DotDotDotToken }, "rest element token");
        Require(rest.PropertyName is null && rest.Name is Identifier { Text: "rest" }, "rest element name");
        Require(ReferenceEquals(rest.DotDotDotToken!.Parent, rest), "rest token parent");
        Require(ReferenceEquals(rest.Name!.Parent, rest), "rest name parent");

        var nestedPattern = (BindingPattern)nestedElement.Name!;
        Require(nestedPattern.Kind == Kind.ObjectBindingPattern, "nested object binding pattern");
        Require(nestedElement.PropertyName is null, "nested object element has no property name");
        Require(ReferenceEquals(nestedPattern.Parent, nestedElement), "nested pattern parent");
        Require(nestedPattern.Elements!.Nodes!.Length == 3, "nested object element count");

        var shorthand = (BindingElement)nestedPattern.Elements.Nodes[0];
        Require(shorthand.PropertyName is null && shorthand.Name is Identifier { Text: "key" }, "object shorthand fields");
        Require(ReferenceEquals(shorthand.Name!.Parent, shorthand), "shorthand name parent");

        var renamed = (BindingElement)nestedPattern.Elements.Nodes[1];
        Require(renamed.PropertyName is StringLiteral { Text: "renamed" }, "renamed property-name node");
        Require(renamed.Name is Identifier { Text: "target" }, "renamed binding node");
        Require(!ReferenceEquals(renamed.PropertyName, renamed.Name), "renamed property and binding must be distinct nodes");
        Require(renamed.Initializer is NumericLiteral { Text: "2" }, "renamed default initializer");
        Require(ReferenceEquals(renamed.PropertyName!.Parent, renamed), "renamed property parent");
        Require(ReferenceEquals(renamed.Name!.Parent, renamed), "renamed binding parent");
        Require(ReferenceEquals(renamed.Initializer!.Parent, renamed), "renamed initializer parent");

        var nestedRest = (BindingElement)nestedPattern.Elements.Nodes[2];
        Require(nestedRest.DotDotDotToken is { Kind: Kind.DotDotDotToken }, "nested rest token");
        Require(nestedRest.PropertyName is null && nestedRest.Name is Identifier { Text: "tail" }, "nested rest fields");
        Require(ReferenceEquals(nestedRest.DotDotDotToken!.Parent, nestedRest), "nested rest token parent");
        Require(ReferenceEquals(nestedRest.Name!.Parent, nestedRest), "nested rest name parent");

        var identities = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        int visited = CollectIdentities(statement, identities);
        Require(identities.Count == visited, "binding-pattern tree must not share node instances");
        Require(visited == parser.Factory.NodeCount(), $"walked node count {visited}, factory {parser.Factory.NodeCount()}");
        Require(parser.IdentifierCount == 5, $"identifier count: {parser.IdentifierCount}");
    }

    private static void VerifyVariableAndIdentifierIntegration()
    {
        Parser arrayParser = CreateParser("[a]");
        Node arrayPattern = arrayParser.ParseIdentifierOrPattern();
        Require(arrayPattern.Kind == Kind.ArrayBindingPattern, "wired array pattern through ParseIdentifierOrPattern");
        Require(arrayParser.Token == Kind.EndOfFile, "wired array pattern token position");

        Parser objectParser = CreateParser("{a}");
        Node objectPattern = objectParser.ParseIdentifierOrPattern();
        Require(objectPattern.Kind == Kind.ObjectBindingPattern, "wired object pattern through ParseIdentifierOrPattern");
        Require(objectParser.Token == Kind.EndOfFile, "wired object pattern token position");

        Parser declarationParser = CreateParser("[a] = 1");
        var declaration = (VariableDeclaration)declarationParser.ParseVariableDeclarationWorker(false /*allowExclamation*/);
        Require(declaration.Name is BindingPattern { Kind: Kind.ArrayBindingPattern }, "variable declaration binding pattern");
        Require(declaration.Initializer is NumericLiteral { Text: "1" }, "variable declaration initializer");
        Require(declarationParser.Token == Kind.EndOfFile, "variable declaration token position");
        Require(ReferenceEquals(declaration.Name!.Parent, declaration), "variable declaration pattern parent");

        Parser defaultDeclarationParser = NewInitializedParser("[a, {b: c, ...rest}]");
        var defaultDeclaration = (VariableDeclaration)defaultDeclarationParser.ParseVariableDeclarationWorker(false /*allowExclamation*/);
        Require(
            defaultDeclaration.Name is BindingPattern { Kind: Kind.ArrayBindingPattern },
            "default variable declaration binding pattern");
        Require(defaultDeclaration.Initializer is null, "default variable declaration must not need assignment hook");
        Require(defaultDeclarationParser.Token == Kind.EndOfFile, "default variable declaration token position");

        const string forOfSource = "const [a = left in right] of values";
        Parser forOfParser = CreateParser(forOfSource);
        var declarationList = (VariableDeclarationList)forOfParser.ParseVariableDeclarationList(true /*inForStatementInitializer*/);
        Require(forOfParser.Token == Kind.OfKeyword, $"for-of list stopped at {forOfParser.Token}");
        Require(forOfParser.ContextFlags == NodeFlags.None, "for-of context flags restored");
        Require((declarationList.Flags & NodeFlags.DisallowInContext) == 0, "for-of list finishes after restoring context");
        var forDeclaration = (VariableDeclaration)declarationList.Declarations!.Nodes![0];
        var forPattern = (BindingPattern)forDeclaration.Name!;
        Require((forDeclaration.Flags & NodeFlags.DisallowInContext) != 0, "for-of declaration carries disallow-in");
        Require((forPattern.Flags & NodeFlags.DisallowInContext) != 0, "for-of pattern finishes with disallow-in restored");
        var forElement = (BindingElement)forPattern.Elements!.Nodes![0];
        Require((forElement.Flags & NodeFlags.DisallowInContext) == 0, "for-of element clears disallow-in");
        Require(
            forElement.Initializer is BinaryExpression { OperatorToken.Kind: Kind.InKeyword },
            "for-of default initializer must parse in while disallow-in is cleared");

        const string defaultForOfSource = "const [a, {b: c}] of values";
        Parser defaultForOfParser = NewInitializedParser(defaultForOfSource);
        var defaultForOfList = (VariableDeclarationList)defaultForOfParser.ParseVariableDeclarationList(true /*inForStatementInitializer*/);
        Require(defaultForOfParser.Token == Kind.OfKeyword, $"default for-of list stopped at {defaultForOfParser.Token}");
        Require(defaultForOfParser.ContextFlags == NodeFlags.None, "default for-of context flags restored");
        Require(
            defaultForOfList.Declarations!.Nodes![0] is VariableDeclaration
            {
                Name: BindingPattern { Kind: Kind.ArrayBindingPattern },
            },
            "default for-of declaration binding pattern");
    }

    private static int CollectIdentities(Node node, HashSet<Node> identities)
    {
        Require(identities.Add(node), $"node identity repeated at {node.Kind} [{node.Pos()},{node.End()})");
        int visited = 1;
        node.ForEachChild(child =>
        {
            Require(ReferenceEquals(child.Parent, node), $"missing parent link below {node.Kind}");
            visited += CollectIdentities(child, identities);
            return false;
        });
        return visited;
    }

    private static async Task VerifyAgainstGoOracleAsync(string internalDirectory)
    {
        string[] allSources = [.. Sources, .. DefaultProductionSources];
        string json = await RunGoOracleAsync(internalDirectory, allSources);
        OracleResponse? response = JsonSerializer.Deserialize<OracleResponse>(json, JsonOptions)
            ?? throw new InvalidDataException("Go oracle returned an empty response.");
        Require(response.Trees.Length == allSources.Length, "Go oracle returned the wrong number of trees");

        for (int sourceIndex = 0; sourceIndex < allSources.Length; sourceIndex++)
        {
            string source = allSources[sourceIndex];
            OracleNode[] oracleTree = response.Trees[sourceIndex];
            Require(oracleTree.Length >= 3, $"Go oracle tree too short for source: {source}");
            Require(oracleTree[0].Kind == (short)Kind.SourceFile, "Go oracle tree must begin with SourceFile");
            Require(oracleTree[^1].Kind == (short)Kind.EndOfFile, "Go oracle tree must end with EndOfFile");
            OracleNode[] expected = oracleTree[1..^1];
            Require(expected.Length > 0, $"Go oracle tree has no statements for source: {source}");
            Require(
                expected[0].Kind == (short)Kind.VariableStatement,
                $"first Go oracle node is not a VariableStatement: {source}");
            for (int index = 0; index < expected.Length; index++)
            {
                if (expected[index].ParentKind == (short)Kind.SourceFile)
                {
                    expected[index] = expected[index] with { ParentKind = -1 };
                }
            }

            Parser parser = sourceIndex < Sources.Length
                ? CreateParser(source)
                : NewInitializedParser(source);
            var actual = new List<OracleNode>();
            int statementCount = 0;
            while (parser.Token != Kind.EndOfFile)
            {
                Require(
                    parser.Token is Kind.ConstKeyword or Kind.LetKeyword or Kind.VarKeyword,
                    $"unexpected statement-start token {parser.Token} in source: {source}");
                Node statement = parser.ParseVariableStatement(
                    parser.NodePos(),
                    parser.GetJSDocScannerInfo(),
                    null);
                WalkActual(statement, actual);
                statementCount++;
            }

            Require(statementCount > 0, $"C# parser produced no statements for source: {source}");
            Require(
                actual.Count == expected.Length,
                $"AST node count mismatch for source `{source}`: Go={expected.Length}, C#={actual.Count}");
            for (int index = 0; index < expected.Length; index++)
            {
                Require(
                    expected[index] == actual[index],
                    $"AST node {index} differs for source `{source}`: Go={expected[index]}, C#={actual[index]}");
            }
        }
    }

    private static Parser NewInitializedParser(string source)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        return parser;
    }

    private static Parser CreateParser(string source)
    {
        Parser parser = NewInitializedParser(source);
        WireDelegates(parser);
        return parser;
    }

    private static void WireDelegates(Parser parser)
    {
        parser.ParseArrayBindingPatternHook = parser.ParseArrayBindingPatternCore;
        parser.ParseObjectBindingPatternHook = parser.ParseObjectBindingPatternCore;
        parser.ParseDelimitedListHook = (kind, parseElement) =>
            ParseDelimitedListForSlice(parser, kind, parseElement);
        parser.ParseAssignmentExpressionOrHigherHook = () => ParseAssignmentExpressionForSlice(parser);
        parser.ParsePropertyNameHook = () => ParsePropertyNameForSlice(parser);
    }

    // Verification collaborator standing in for the separately owned ParseDelimitedList.
    // It implements only the error-free comma-separated list paths exercised by this slice.
    private static NodeList? ParseDelimitedListForSlice(
        Parser parser,
        ParsingContext kind,
        Func<Parser, Node> parseElement)
    {
        Require(
            kind is ParsingContext.VariableDeclarations
                or ParsingContext.ArrayBindingElements
                or ParsingContext.ObjectBindingElements,
            $"unexpected parsing context: {kind}");
        int pos = parser.NodePos();
        var nodes = new List<Node>();
        while (true)
        {
            if (IsListElement(parser, kind))
            {
                nodes.Add(parseElement(parser));
                if (parser.ParseOptional(Kind.CommaToken))
                {
                    continue;
                }

                if (IsListTerminator(parser, kind))
                {
                    break;
                }

                throw new InvalidDataException(
                    $"expected comma or list terminator for {kind}, got {parser.Token} at byte {parser.NodePos()}");
            }

            if (IsListTerminator(parser, kind))
            {
                break;
            }

            throw new InvalidDataException(
                $"unexpected token {parser.Token} in {kind} at byte {parser.NodePos()}");
        }

        return parser.NewNodeList(new TextRange(pos, parser.NodePos()), nodes.ToArray());
    }

    private static bool IsListElement(Parser parser, ParsingContext kind)
    {
        return kind switch
        {
            ParsingContext.VariableDeclarations => parser.IsBindingIdentifierOrPrivateIdentifierOrPattern(),
            ParsingContext.ArrayBindingElements => parser.Token is Kind.CommaToken or Kind.DotDotDotToken
                || parser.IsBindingIdentifierOrPrivateIdentifierOrPattern(),
            ParsingContext.ObjectBindingElements => parser.Token is Kind.OpenBracketToken or Kind.DotDotDotToken
                || parser.IsLiteralPropertyName(),
            _ => false,
        };
    }

    private static bool IsListTerminator(Parser parser, ParsingContext kind)
    {
        return kind switch
        {
            ParsingContext.VariableDeclarations => parser.Token is Kind.SemicolonToken
                or Kind.EndOfFile
                or Kind.CloseBraceToken
                or Kind.CloseParenToken
                or Kind.InKeyword
                or Kind.OfKeyword
                || parser.HasPrecedingLineBreak(),
            ParsingContext.ArrayBindingElements => parser.Token == Kind.CloseBracketToken,
            ParsingContext.ObjectBindingElements => parser.Token == Kind.CloseBraceToken,
            _ => false,
        };
    }

    // Verification collaborator for the separately owned property-name parser.
    private static Node ParsePropertyNameForSlice(Parser parser)
    {
        bool saveHasAwaitIdentifier = parser.StatementHasAwaitIdentifier;
        Node propertyName = ParsePropertyNameWorkerForSlice(parser);
        parser.StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return propertyName;
    }

    private static Node ParsePropertyNameWorkerForSlice(Parser parser)
    {
        if (parser.Token is Kind.StringLiteral or Kind.NumericLiteral or Kind.BigIntLiteral)
        {
            return parser.ParseLiteralExpression();
        }

        if (parser.Token == Kind.OpenBracketToken)
        {
            int pos = parser.NodePos();
            parser.ParseExpected(Kind.OpenBracketToken);
            Node expression = parser.DoInContext(
                NodeFlags.DisallowInContext,
                false,
                static current => current.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest));
            parser.ParseExpected(Kind.CloseBracketToken);
            return parser.FinishNode(parser.Factory.NewComputedPropertyName(expression), pos);
        }

        if (parser.Token == Kind.PrivateIdentifier)
        {
            return parser.ParsePrivateIdentifier();
        }

        return parser.ParseIdentifierName();
    }

    private static Node ParseAssignmentExpressionForSlice(Parser parser)
    {
        return parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
    }

    private static void WalkActual(Node node, List<OracleNode> nodes)
    {
        nodes.Add(ToOracleNode(node));
        node.ForEachChild(child =>
        {
            WalkActual(child, nodes);
            return false;
        });
    }

    private static OracleNode ToOracleNode(Node node)
    {
        int tokenFlags = 0;
        int templateFlags = 0;
        string rawText = string.Empty;
        string text = string.Empty;
        switch (node)
        {
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                text = privateIdentifier.Text;
                break;
            case StringLiteral stringLiteral:
                text = stringLiteral.Text;
                tokenFlags = (int)stringLiteral.TokenFlags;
                break;
            case NumericLiteral numericLiteral:
                text = numericLiteral.Text;
                tokenFlags = (int)numericLiteral.TokenFlags;
                break;
            case BigIntLiteral bigIntLiteral:
                text = bigIntLiteral.Text;
                tokenFlags = (int)bigIntLiteral.TokenFlags;
                break;
            case RegularExpressionLiteral regularExpressionLiteral:
                text = regularExpressionLiteral.Text;
                tokenFlags = (int)regularExpressionLiteral.TokenFlags;
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                text = templateLiteral.Text;
                rawText = templateLiteral.RawText;
                tokenFlags = (int)templateLiteral.TokenFlags;
                templateFlags = (int)templateLiteral.TemplateFlags;
                break;
        }

        return new OracleNode(
            (short)node.Kind,
            node.Pos(),
            node.End(),
            unchecked((int)node.Flags),
            tokenFlags,
            templateFlags,
            node.Parent is null ? -1 : (short)node.Parent.Kind,
            rawText,
            text);
    }

    private static async Task<string> RunGoOracleAsync(string internalDirectory, string[] sources)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = ResolveRepositoryFile("eng", "verify", "bindings", "upstream-oracle", "main.go");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-bindings-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                await File.ReadAllTextAsync(oracleMain),
                utf8);
            string replacePath = tscRoot.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/oracle/bindings\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + $"replace github.com/microsoft/TypeScript/tsc => {replacePath}\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = "local";

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start the upstream Go binding-pattern oracle.");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(new OracleRequest(sources));
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go binding-pattern oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go binding-pattern oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveRepositoryFile(params string[] relativeParts)
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            string candidate = Path.Combine([directory.FullName, .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not find {Path.Combine(relativeParts)} under the current directory or its ancestors.");
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void ExpectNotSupported(Action action, string messageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Require(
                exception.Message.Contains(messageFragment, StringComparison.Ordinal),
                $"Expected NotSupportedException containing `{messageFragment}`, got `{exception.Message}`");
            return;
        }

        throw new InvalidDataException($"Expected NotSupportedException containing `{messageFragment}`.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleRequest(string[] Sources);

    private sealed record OracleResponse(OracleNode[][] Trees);

    private sealed record OracleNode(
        int Kind,
        int Pos,
        int End,
        int Flags,
        int TokenFlags,
        int TemplateFlags,
        int ParentKind,
        string RawText,
        string Text);
}
