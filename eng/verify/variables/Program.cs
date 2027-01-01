// Apache-2.0 modifications: differential verifier for the variable declaration
// slice ported from microsoft/TypeScript v7.1.2 internal/parser/parser.go,
// including ordered production diagnostics, UTF-8 ranges, deduplication, and recovery.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace VariablesVerifier;

internal static class Program
{
    private static readonly string[] Sources =
    [
        "const x=1;",
        "let alpha = 2;",
        "var beta = \"hi\";",
        "const x = 1, y = 2;",
        "let x! = 1;",
        "const café = \"😀\";",
        "let lonely;",
        "const /*note*/ x = 1;",
        "const /** inner */ x = 1;",
        "/** docs */ const annotated = 1;",
        "/** @deprecated */ let old = 2;",
        "const x = 1\nlet y = 2;",
        "const x = 1; let y = 2; var z = \"ok\";",
        "using resource = 1;",
        "await using resource = 1;",
        "let first, second, third;",
        "const [x] = 1;",
        "const {x} = 1;",
        "const [first, , third];",
        "let {alpha, beta: gamma, ...rest};",
        "let {a: [b, c]};",
        "let annotated: number;",
        "const typed: string = \"hi\";",
        "let unionType: string | number;",
        "var arrayType: number[];",
        "let café: number;",
    ];

    private static readonly string[] DiagnosticSources =
    [
        "const = ; let y = 2;",
        "const x = ; const y = 2;",
        "var x y = 1;",
        "const x = 1 ) y = 2;",
        "const 名 = ; const 值 = 2;",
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
            VerifyDirectConstSlice();
            VerifyDefaultIntegratedNodes();
            VerifyExplicitNullCallbackBranches();
            VerifyDeclarationListContextOrdering();
            VerifyExclamationPosition();
            VerifyForOfMissingListPath();
            VerifyAwaitUsingLookahead();
            await VerifyAgainstGoOracleAsync(internalDirectory);

            await Console.Out.WriteLineAsync(
                $"PASS variables ({Sources.Length} Go-oracle AST comparisons, {DiagnosticSources.Length} diagnostic/recovery comparisons, const/let/var/using/await using, default type annotations, lists, binding-pattern nodes, parent links, context ordering, and explicit null-callback branches)");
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
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("ast", "kind_generated.go"),
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        return internalDirectory;
    }

    private static void VerifyDirectConstSlice()
    {
        const string source = "const x=1;";
        Parser parser = CreateParser(source);
        Node statementNode = parser.ParseVariableStatement(
            parser.NodePos(),
            parser.GetJSDocScannerInfo(),
            null);

        Require(parser.Token == Kind.EndOfFile, "const x=1; must consume the semicolon and finish at EOF");
        var statement = (VariableStatement)statementNode;
        var list = (VariableDeclarationList)statement.DeclarationList!;
        Node[] declarations = list.Declarations!.Nodes!;
        var declaration = (VariableDeclaration)declarations[0];
        var name = (Identifier)declaration.Name!;
        var initializer = (NumericLiteral)declaration.Initializer!;

        Require(statement.Parent is null, "variable statement root must remain unparented before source-file integration");
        Require(ReferenceEquals(list.Parent, statement), "declaration list parent must be the variable statement");
        Require(ReferenceEquals(declaration.Parent, list), "variable declaration parent must be the declaration list");
        Require(ReferenceEquals(name.Parent, declaration), "binding identifier parent must be the variable declaration");
        Require(ReferenceEquals(initializer.Parent, declaration), "initializer parent must be the variable declaration");

        Require(statement.Kind == Kind.VariableStatement, "statement kind");
        Require(list.Kind == Kind.VariableDeclarationList, "declaration list kind");
        Require(declaration.Kind == Kind.VariableDeclaration, "declaration kind");
        Require(statement.Modifiers is null, "unmodified declaration must have a null modifier list");
        Require(list.Flags == NodeFlags.Const, $"declaration list flags: {list.Flags}");
        Require(statement.Loc == new TextRange(0, 10), $"statement range: {statement.Loc}");
        Require(list.Loc == new TextRange(0, 9), $"list range: {list.Loc}");
        Require(
            declaration.Loc == new TextRange(5, 9),
            $"declaration range: [{declaration.Loc.Pos},{declaration.Loc.End})");
        Require(name.Text == "x", $"binding name text: {name.Text}");
        Require(name.Loc == new TextRange(5, 7), $"name range: [{name.Loc.Pos},{name.Loc.End})");
        Require(initializer.Text == "1", $"initializer text: {initializer.Text}");
        Require(initializer.Loc == new TextRange(8, 9), $"initializer range: [{initializer.Loc.Pos},{initializer.Loc.End})");
        Require(declaration.ExclamationToken is null, "const x=1; has no exclamation token");
        Require(declaration.Type is null, "const x=1; has no type annotation");
        Require(declarations.Length == 1, $"declaration count: {declarations.Length}");
        Require(parser.IdentifierCount == 1, $"identifier count: {parser.IdentifierCount}");
        Require(parser.Factory.NodeCount() == 5, $"factory node count: {parser.Factory.NodeCount()}");
        Require(parser.Factory.TextCount() == 2, $"factory text count: {parser.Factory.TextCount()}");
    }

    private static void VerifyDefaultIntegratedNodes()
    {
        Parser listParser = CreateParser("let first, second, third;");
        Require(
            listParser.ParseDelimitedListHook is null,
            "default variable list path must not install an external delimited-list hook");
        var listStatement = (VariableStatement)listParser.ParseVariableStatement(
            listParser.NodePos(),
            listParser.GetJSDocScannerInfo(),
            null);
        var declarationList = (VariableDeclarationList)listStatement.DeclarationList!;
        Node[] declarations = declarationList.Declarations!.Nodes!;
        Require(declarations.Length == 3, $"default list declaration count: {declarations.Length}");
        string[] expectedNames = ["first", "second", "third"];
        for (int index = 0; index < expectedNames.Length; index++)
        {
            var declaration = (VariableDeclaration)declarations[index];
            Require(
                declaration.Name is Identifier { Text: var name } && name == expectedNames[index],
                $"default list name {index}: expected {expectedNames[index]}");
            Require(ReferenceEquals(declaration.Parent, declarationList), $"default list parent {index}");
        }

        Parser arrayParser = CreateParser("const [x] = 1;");
        Require(
            arrayParser.ParseArrayBindingPatternHook is null
                && arrayParser.ParseObjectBindingPatternHook is null,
            "default binding-pattern paths must not install pattern hooks");
        var arrayStatement = (VariableStatement)arrayParser.ParseVariableStatement(
            arrayParser.NodePos(),
            arrayParser.GetJSDocScannerInfo(),
            null);
        var arrayDeclaration = (VariableDeclaration)((VariableDeclarationList)arrayStatement.DeclarationList!)
            .Declarations!.Nodes![0];
        var arrayPattern = (BindingPattern)arrayDeclaration.Name!;
        Require(arrayPattern.Kind == Kind.ArrayBindingPattern, $"default array pattern kind: {arrayPattern.Kind}");
        Require(arrayPattern.Elements!.Nodes is [BindingElement], "default array pattern element shape");
        var arrayElement = (BindingElement)arrayPattern.Elements!.Nodes![0];
        Require(
            arrayElement.Name is Identifier { Text: "x" },
            "default array pattern element name");
        Require(ReferenceEquals(arrayPattern.Parent, arrayDeclaration), "array pattern parent");
        Require(ReferenceEquals(arrayElement.Parent, arrayPattern), "array element parent");
        Require(arrayDeclaration.Initializer is NumericLiteral { Text: "1" }, "array declaration initializer");

        Parser objectParser = CreateParser("const {x} = 1;");
        var objectStatement = (VariableStatement)objectParser.ParseVariableStatement(
            objectParser.NodePos(),
            objectParser.GetJSDocScannerInfo(),
            null);
        var objectDeclaration = (VariableDeclaration)((VariableDeclarationList)objectStatement.DeclarationList!)
            .Declarations!.Nodes![0];
        var objectPattern = (BindingPattern)objectDeclaration.Name!;
        Require(objectPattern.Kind == Kind.ObjectBindingPattern, $"default object pattern kind: {objectPattern.Kind}");
        var shorthand = (BindingElement)objectPattern.Elements!.Nodes![0];
        Require(shorthand.PropertyName is null, "object shorthand must have no property name");
        Require(shorthand.Name is Identifier { Text: "x" }, "object shorthand binding name");
        Require(ReferenceEquals(shorthand.Parent, objectPattern), "object element parent");
        Require(ReferenceEquals(objectPattern.Parent, objectDeclaration), "object pattern parent");
        Require(objectDeclaration.Initializer is NumericLiteral { Text: "1" }, "object declaration initializer");

        Parser typeParser = CreateParser("const typed: number = 1;");
        Require(
            typeParser.ParseTypeHook is null,
            "default type-annotation path must use mainline ParseType without installing a hook");
        var typeStatement = (VariableStatement)typeParser.ParseVariableStatement(
            typeParser.NodePos(),
            typeParser.GetJSDocScannerInfo(),
            null);
        var typeDeclaration = (VariableDeclaration)((VariableDeclarationList)typeStatement.DeclarationList!)
            .Declarations!.Nodes![0];
        Node? typeNode = typeDeclaration.Type;
        Require(
            typeNode is { Kind: Kind.NumberKeyword },
            "default type annotation must produce a number keyword type node");
        Require(ReferenceEquals(typeNode!.Parent, typeDeclaration), "default type annotation parent");
        Require(typeDeclaration.Initializer is NumericLiteral { Text: "1" }, "typed declaration initializer");
        Require(typeParser.Token == Kind.EndOfFile, "typed variable statement must finish at EOF");
    }

    private static void VerifyExplicitNullCallbackBranches()
    {
        Parser directListParser = NewInitializedParser("a");
        directListParser.ParsingContexts = ParsingContexts.SourceElements;
        NodeList? nullElementList = directListParser.ParseDelimitedListCore(
            ParsingContext.VariableDeclarations,
            _ => null);
        Require(nullElementList is null, "real delimited list must return null for a null element callback");
        Require(directListParser.Token == Kind.Identifier, "null element callback must not advance the token");
        Require(
            directListParser.ParsingContexts == ParsingContexts.SourceElements,
            "null element callback must restore parsing contexts");

        Parser nullListParser = NewInitializedParser("let first, second;");
        bool listHookInvoked = false;
        nullListParser.ParseDelimitedListHook = (kind, _) =>
        {
            listHookInvoked = true;
            Require(kind == ParsingContext.VariableDeclarations, $"null list hook context: {kind}");
            return null;
        };
        var nullList = (VariableDeclarationList)nullListParser.ParseVariableDeclarationList(false);
        Require(listHookInvoked, "explicit null list callback was not invoked");
        Require(nullList.Declarations is null, "null list callback must preserve a missing declaration list");
        Require(nullListParser.Token == Kind.Identifier, "null list callback must leave the first name current");

        Parser nullInitializerParser = NewInitializedParser("x = 1;");
        bool initializerHookInvoked = false;
        nullInitializerParser.ParseAssignmentExpressionOrHigherHook = () =>
        {
            initializerHookInvoked = true;
            return null;
        };
        var nullInitializerDeclaration = (VariableDeclaration)nullInitializerParser.ParseVariableDeclarationAllowExclamation();
        Require(initializerHookInvoked, "explicit null initializer callback was not invoked");
        Require(nullInitializerDeclaration.Initializer is null, "null initializer callback must yield no initializer");
        Require(
            nullInitializerParser.Token == Kind.NumericLiteral,
            "null initializer callback must leave the expression token current");

        Parser nullTypeParser = NewInitializedParser(": number");
        bool typeHookInvoked = false;
        nullTypeParser.ParseTypeHook = () =>
        {
            typeHookInvoked = true;
            return null;
        };
        Node? nullType = nullTypeParser.ParseTypeAnnotation();
        Require(typeHookInvoked, "explicit null type callback was not invoked");
        Require(nullType is null, "null type callback must yield no type annotation");
        Require(nullTypeParser.Token == Kind.NumberKeyword, "null type callback must leave the type token current");
    }

    private static void VerifyDeclarationListContextOrdering()
    {
        Parser forInitializer = NewInitializedParser("const x in values");
        Node listNode = forInitializer.ParseVariableDeclarationList(true);

        var forList = (VariableDeclarationList)listNode;
        var forDeclaration = (VariableDeclaration)forList.Declarations!.Nodes![0];
        Require(forInitializer.Token == Kind.InKeyword, "for initializer list must stop at the in keyword");
        Require(forInitializer.ContextFlags == NodeFlags.None, "for initializer must restore context flags");
        Require((forList.Flags & NodeFlags.DisallowInContext) == 0, "declaration list finishes after restoring context flags");
        Require((forDeclaration.Flags & NodeFlags.DisallowInContext) != 0, "for initializer declaration must carry disallow-in context");
        Require((forDeclaration.Name!.Flags & NodeFlags.DisallowInContext) != 0, "for initializer name must carry disallow-in context");
        Require(forDeclaration.Initializer is null, "in token must suppress initializer parsing");

        Parser restored = CreateParser("const x = 1;");
        restored.ContextFlags = NodeFlags.DisallowInContext;
        restored.ParseAssignmentExpressionOrHigherHook = () =>
        {
            Require(
                (restored.ContextFlags & NodeFlags.DisallowInContext) == 0,
                "statement initializer must parse with disallow-in cleared temporarily");
            return restored.ParseLiteralExpression();
        };
        Node restoredListNode = restored.ParseVariableDeclarationList(false);
        var restoredList = (VariableDeclarationList)restoredListNode;
        var restoredDeclaration = (VariableDeclaration)restoredList.Declarations!.Nodes![0];
        Require(restored.ContextFlags == NodeFlags.DisallowInContext, "saved context flags must be restored");
        Require((restoredList.Flags & NodeFlags.DisallowInContext) != 0, "finishNode runs after saved context restoration");
        Require((restoredDeclaration.Flags & NodeFlags.DisallowInContext) == 0, "declaration parses under cleared context");
    }

    private static void VerifyExclamationPosition()
    {
        Parser disallowed = CreateParser("x! = 1;");
        var disallowedDeclaration = (VariableDeclaration)disallowed.ParseVariableDeclaration();
        Require(disallowedDeclaration.ExclamationToken is null, "disallow-exclamation worker must leave bang unconsumed");
        Require(disallowedDeclaration.Initializer is null, "bang is not an equals token");
        Require(disallowed.Token == Kind.ExclamationToken, "bang remains the current token");

        Parser allowed = CreateParser("x! = 1;");
        var allowedDeclaration = (VariableDeclaration)allowed.ParseVariableDeclarationAllowExclamation();
        Require(allowedDeclaration.ExclamationToken is not null, "allow-exclamation worker must consume bang");
        Require(allowedDeclaration.ExclamationToken!.Kind == Kind.ExclamationToken, "exclamation token kind");
        Require(allowedDeclaration.ExclamationToken.Loc == new TextRange(1, 2), "exclamation token range");
        Require(allowedDeclaration.Initializer is NumericLiteral { Text: "1" }, "initializer follows exclamation token");
        Require(allowed.Token == Kind.SemicolonToken, "declaration stops at semicolon");
    }

    private static void VerifyForOfMissingListPath()
    {
        Parser parser = NewInitializedParser("let of X)");
        NodeList? missing = null;
        parser.CreateMissingListNodeListHook = () =>
        {
            int pos = parser.NodePos();
            missing = parser.NewNodeList(new TextRange(pos, pos), []);
            return missing;
        };

        var list = (VariableDeclarationList)parser.ParseVariableDeclarationList(false);
        Require(missing is not null, "for-of lookahead must request a missing list");
        Require(ReferenceEquals(list.Declarations, missing), "missing list identity must be preserved");
        Require(list.Loc == new TextRange(0, 3), $"missing-list declaration range: {list.Loc}");
        Require(list.Flags == NodeFlags.Let, $"missing-list declaration flags: {list.Flags}");
        Require(parser.Token == Kind.OfKeyword, "lookahead must rewind to the of keyword");
    }

    private static void VerifyAwaitUsingLookahead()
    {
        Parser parser = CreateParser("await using resource = 1;");
        Require(parser.Token == Kind.AwaitKeyword, $"initial await token: {parser.Token}");
        Require(parser.IsAwaitUsingDeclaration(), "await using must pass same-line lookahead");
        Require(parser.Token == Kind.AwaitKeyword, "await-using lookahead must rewind the current token");

        var statement = (VariableStatement)parser.ParseVariableStatement(
            parser.NodePos(),
            parser.GetJSDocScannerInfo(),
            null);
        var list = (VariableDeclarationList)statement.DeclarationList!;
        Require(list.Flags == NodeFlags.AwaitUsing, $"await-using flags: {list.Flags}");
        Require(parser.Token == Kind.EndOfFile, "await-using statement must finish at EOF");
    }

    private static async Task VerifyAgainstGoOracleAsync(string internalDirectory)
    {
        string[] allSources = [.. Sources, .. DiagnosticSources];
        string json = await RunGoOracleAsync(internalDirectory, allSources);
        OracleResponse? response = JsonSerializer.Deserialize<OracleResponse>(json, JsonOptions)
            ?? throw new InvalidDataException("Go oracle returned an empty response.");
        Require(response.Trees.Length == allSources.Length, "Go oracle tree count mismatch");
        Require(response.Diagnostics.Length == allSources.Length, "Go oracle diagnostic count mismatch");

        int totalStatementNodes = 0;
        for (int sourceIndex = 0; sourceIndex < allSources.Length; sourceIndex++)
        {
            totalStatementNodes += VerifyOracleTree(
                allSources[sourceIndex],
                response.Trees[sourceIndex],
                response.Diagnostics[sourceIndex],
                expectsDiagnostics: sourceIndex >= Sources.Length);
        }

        Require(totalStatementNodes > 0, "Go oracle returned no variable statements");
    }

    private static int VerifyOracleTree(
        string source,
        OracleNode[] oracleTree,
        DiagnosticSnapshot[] expectedDiagnostics,
        bool expectsDiagnostics)
    {
        Require(oracleTree.Length >= 3, $"Oracle tree too short for source: {source}");
        Require(oracleTree[0].Kind == (short)Kind.SourceFile, "oracle tree must begin with SourceFile");
        Require(oracleTree[^1].Kind == (short)Kind.EndOfFile, "oracle tree must end with EndOfFile");

        OracleNode[] expected = oracleTree[1..^1];
        Require(expected.Length > 0, $"oracle tree has no statements for source: {source}");
        Require(expected[0].Kind == (short)Kind.VariableStatement, $"first oracle statement is not a VariableStatement: {source}");

        // The C# slice produces statement subtrees before SourceFile integration, so each
        // top-level statement root is unparented in this comparison.
        for (int index = 0; index < expected.Length; index++)
        {
            if (expected[index].ParentKind == (short)Kind.SourceFile)
            {
                expected[index] = expected[index] with { ParentKind = -1 };
            }
        }

        Parser parser = expectsDiagnostics ? NewInitializedParser(source) : CreateParser(source);
        var actual = new List<OracleNode>();
        int statementCount = 0;
        while (parser.Token != Kind.EndOfFile)
        {
            Require(
                parser.Token is Kind.ConstKeyword or Kind.LetKeyword or Kind.VarKeyword or Kind.UsingKeyword or Kind.AwaitKeyword,
                $"unexpected statement-start token {parser.Token} in source: {source}");
            Node statement = parser.ParseVariableStatement(
                parser.NodePos(),
                parser.GetJSDocScannerInfo(),
                null);
            WalkActual(statement, actual);
            statementCount++;
        }

        Require(statementCount > 0, $"C# parser produced no statements for source: {source}");
        Require(parser.ParsingContexts == ParsingContexts.None, $"parsing contexts leaked for source: {source}");
        Require(parser.ContextFlags == NodeFlags.None, $"context flags leaked for source: {source}");
        Require(!parser.HasParseError, $"unfinished parse error leaked for source: {source}");
        DiagnosticSnapshot[] actualDiagnostics = parser.ParseDiagnostics
            .Select(static diagnostic => new DiagnosticSnapshot(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
        Require(
            actualDiagnostics.Length == expectedDiagnostics.Length,
            $"diagnostic count mismatch for source `{source}`: Go={expectedDiagnostics.Length}, C#={actualDiagnostics.Length}");
        for (int index = 0; index < expectedDiagnostics.Length; index++)
        {
            Require(
                expectedDiagnostics[index] == actualDiagnostics[index],
                $"diagnostic {index} differs for source `{source}`: Go={expectedDiagnostics[index]}, C#={actualDiagnostics[index]}");
        }

        if (expectsDiagnostics)
        {
            Require(actualDiagnostics.Length > 0, $"expected production diagnostics for source: {source}");
        }
        else
        {
            Require(actualDiagnostics.Length == 0, $"unexpected production diagnostics for source: {source}");
        }

        Require(
            actual.Count == expected.Length,
            $"AST node count mismatch for source `{source}`: Go={expected.Length}, C#={actual.Count}");
        for (int index = 0; index < expected.Length; index++)
        {
            Require(
                expected[index] == actual[index],
                $"AST node {index} differs for source `{source}`: Go={expected[index]}, C#={actual[index]}");
        }

        return statementCount;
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
        parser.ParseAssignmentExpressionOrHigherHook = parser.ParseLiteralExpression;
        return parser;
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
        string oracleMain = ResolveRepositoryFile("eng", "verify", "variables", "upstream-oracle", "main.go");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-variables-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/oracle/variables\n\n"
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
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go variable oracle.");
            }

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
                throw new TimeoutException("The upstream Go variable oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go variable oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleRequest(string[] Sources);

    private sealed record OracleResponse(OracleNode[][] Trees, DiagnosticSnapshot[][] Diagnostics);

    private sealed record DiagnosticSnapshot(int Code, int Pos, int End);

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
