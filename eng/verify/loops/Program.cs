// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: differential verification of Parser.Loops.cs against the locked Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace LoopsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly Fixture[] Fixtures =
    [
        new("while-empty-body", "while (x) ;"),
        new("while-block", "while (x < y) { ; ; }"),
        new("while-nested", "while (outer) while (inner) ;"),
        new("while-parenthesized-in", "while ((x in y)) ;"),
        new("while-utf8-comments", "/* 前置 */\nwhile (café && 条件) { ; }"),
        new("while-jsdoc", "/** docs */\nwhile (x) ;"),
        new("while-jsdoc-deprecated", "/** @deprecated */\nwhile (x) ;"),
        new("do-no-semicolon", "do ; while (x)"),
        new("do-semicolon", "do ; while (x);"),
        new("do-block", "do { ; } while (x < 1)"),
        new("do-continuation", "do ; while (false)\nx"),
        new("do-nested-while", "do while (x) ; while (y)"),
        new("for-empty", "for (;;) ;"),
        new("for-var", "for (var i = 0; i < 3; i = i + 1) ;"),
        new("for-let-multiple", "for (let i = 0, j = 1; i < j; i = i + 1, j = j + 1) ;"),
        new("for-const", "for (const x = 1; x; ) ;"),
        new("for-expression-init", "for (i = 0; i < n; i = i + 1) ;"),
        new("for-conditional-in-initializer", "for (x = a ? b in c : d; ; ) ;"),
        new("for-parenthesized-in-initializer", "for (let i = (a in b); i; ) ;"),
        new("for-typed-declaration", "for (let i: number = 0; i < 1; i = i + 1) ;"),
        new("for-using", "for (using x = y; ; ) ;"),
        new("for-in-expression", "for (k in obj) ;"),
        new("for-in-var", "for (var k in obj) ;"),
        new("for-in-let", "for (let k in obj) ;"),
        new("for-in-assignment", "for (a = b in c) ;"),
        new("for-in-comma-init", "for (a, b in c) ;"),
        new("for-of-const", "for (const x of xs) ;"),
        new("for-of-let", "for (let x of xs) ;"),
        new("for-of-var", "for (var x of xs) ;"),
        new("for-of-expression", "for (x of xs) ;"),
        new("for-of-typed-let", "for (let x: number of xs) ;"),
        new("for-of-array-binding", "for (const [a, b] of xs) ;"),
        new("for-of-let-of-binding", "for (let of of xs) ;"),
        new("for-of-const-of-binding", "for (const of of xs) ;"),
        new("for-of-let-missing-list", "for (let of xs) ;"),
        new("for-of-using", "for (using x of xs) ;"),
        new("for-of-using-identifier", "for (using of xs) ;"),
        new("for-await-of-const", "for await (const x of xs) ;"),
        new("for-await-of-let", "for await (let x of xs) ;"),
        new("for-await-of-using", "for (await using x of xs) ;"),
        new("for-await-of-using-after-await", "for await (using x of xs) ;"),
        new("for-await-of-expression", "for await (x of xs) ;"),
        new("for-trivia", "for /*a*/ ( /*b*/ let /*c*/ x /*d*/ of /*e*/ xs /*f*/ ) /*g*/ ;"),
        new("for-loop-body", "for (let i = 0; i < 2; i = i + 1) do ; while (x)"),
        new("for-block-expression-body", "for (;;) { x; let y = 1; }"),
        new("js-while", "while (x) ;", ScriptKind.JS),
        new("js-do", "do ; while (x);", ScriptKind.JS),
        new("js-for", "for (let i = 0; i < 2; i = i + 1) ;", ScriptKind.JS),
        new("js-for-of", "for (const x of xs) ;", ScriptKind.JS),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ParseArguments(args);
            List<CSharpResult> csharpResults = VerifyCSharpFixtures();
            List<OracleResponse> oracleResults = await RunGoOracleAsync(internalDirectory, Fixtures);
            VerifyOracleResults(csharpResults, oracleResults);
            VerifyDependencyGuards();
            VerifyLoopInvariants();
            VerifyUnsupportedPaths();

            await Console.Out.WriteLineAsync(
                $"PASS loops: {Fixtures.Length} Go-oracle AST comparisons, UTF-8 offsets, context restoration, "
                + "missing-list identity, parent links, and explicit unsupported paths verified");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ParseArguments(string[] args)
    {
        string? upstreamDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] != "--upstream")
            {
                throw new ArgumentException(
                    $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }

            if (index + 1 >= args.Length)
            {
                throw new ArgumentException("--upstream requires a path to tsc/internal.");
            }

            upstreamDirectory = args[++index];
        }

        upstreamDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        upstreamDirectory = Path.GetFullPath(upstreamDirectory);
        Require(Directory.Exists(upstreamDirectory), $"Upstream internal directory not found: {upstreamDirectory}");
        Require(
            File.Exists(Path.Combine(upstreamDirectory, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        string? tscRoot = Directory.GetParent(upstreamDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return upstreamDirectory;
    }

    private static List<CSharpResult> VerifyCSharpFixtures()
    {
        var results = new List<CSharpResult>(Fixtures.Length);
        foreach (Fixture fixture in Fixtures)
        {
            ParserContext context = CreateParserContext(fixture.Source, fixture.ScriptKind);
            Parser parser = context.Parser;
            NodeFlags initialFlags = parser.ContextFlags;
            var statements = new List<Snapshot>();
            try
            {
                while (parser.Token != Kind.EndOfFile)
                {
                    int before = parser.Scanner.TokenStart();
                    Node statement = context.ParseStatement();
                    Require(statement.Parent is null, $"{fixture.Name}: top-level statement must have a null parent");
                    statements.Add(Capture(statement, fixture.Name));
                    Require(parser.Scanner.TokenStart() > before, $"{fixture.Name}: statement parser did not advance");
                }
            }
            catch (Exception exception) when (exception is not InvalidOperationException)
            {
                throw new InvalidOperationException(
                    $"{fixture.Name}: C# parse failed: {exception.Message}",
                    exception);
            }

            int utf8Length = Encoding.UTF8.GetByteCount(fixture.Source);
            TypeScriptCS.Core.TextRange eofRange = parser.Scanner.TokenRange();
            Require(parser.Scanner.TokenStart() == utf8Length, $"{fixture.Name}: EOF token start must be the UTF-8 byte length");
            Require(eofRange.End == utf8Length, $"{fixture.Name}: EOF token end must be the UTF-8 byte length");
            Require(parser.ContextFlags == initialFlags, $"{fixture.Name}: context flags were not restored after parsing");
            Require(parser.ParsingContexts == ParsingContexts.None, $"{fixture.Name}: parsing contexts were not restored");
            Require(!parser.StatementHasAwaitIdentifier, $"{fixture.Name}: unexpected await-identifier state");
            results.Add(new CSharpResult(fixture, statements, parser.NodePos(), eofRange.End));
        }

        return results;
    }

    private static ParserContext CreateParserContext(
        string source,
        ScriptKind scriptKind,
        bool wireMissingList = true)
    {
        var parser = new Parser();
        parser.InitializeState(source, scriptKind);
        parser.NextToken();
        AssignmentExpressionParseDependencies expressionDependencies = CreateExpressionDependencies();
        var context = new ParserContext(parser, expressionDependencies);
        WireParserHooks(context, wireMissingList);
        return context;
    }

    private static void WireParserHooks(ParserContext context, bool wireMissingList)
    {
        Parser parser = context.Parser;
        AssignmentExpressionParseDependencies expressionDependencies = context.ExpressionDependencies;
        parser.ParseArrayBindingPatternHook = parser.ParseArrayBindingPatternCore;
        parser.ParseAssignmentExpressionOrHigherHook = () => parser.ParseAssignmentExpressionOrHigher(expressionDependencies);
        parser.ParseTypeHook = () => ParseTypeForVerification(parser);
        if (wireMissingList)
        {
            parser.CreateMissingListNodeListHook = parser.CreateMissingList;
        }

        parser.LoopDependencies = new LoopStatementParseDependencies(
            context.ParseEmbeddedStatement,
            expressionDependencies);
    }

    private static Node ParseStatementForVerification(ParserContext context, Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.SemicolonToken:
                return ParseEmptyStatementForVerification(parser);
            case Kind.OpenBraceToken:
                return ParseBlockForVerification(context, parser);
            case Kind.VarKeyword:
            case Kind.LetKeyword:
            case Kind.ConstKeyword:
            case Kind.UsingKeyword:
                return parser.ParseVariableStatement(parser.NodePos(), parser.GetJSDocScannerInfo(), null);
            case Kind.DoKeyword:
                return parser.ParseDoStatement();
            case Kind.WhileKeyword:
                return parser.ParseWhileStatement();
            case Kind.ForKeyword:
                return parser.ParseForOrForInOrForOfStatement();
            default:
                return ParseExpressionStatementForVerification(context, parser);
        }
    }

    private static Node ParseEmptyStatementForVerification(Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        parser.ParseExpected(Kind.SemicolonToken);
        Node result = parser.FinishNode(parser.Factory.NewEmptyStatement(), pos);
        parser.WithJSDoc(result, jsdoc);
        return result;
    }

    private static Node ParseBlockForVerification(ParserContext context, Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        bool openBraceParsed = parser.ParseExpected(Kind.OpenBraceToken);
        bool multiline = false;
        if (openBraceParsed)
        {
            multiline = parser.HasPrecedingLineBreak();
            NodeList statements = parser.ParseList(
                ParsingContext.BlockStatements,
                current => ParseStatementForVerification(context, current));
            parser.ParseExpected(Kind.CloseBraceToken);
            Node result = parser.FinishNode(parser.Factory.NewBlock(statements, multiline), pos);
            parser.WithJSDoc(result, jsdoc);
            if (parser.Token == Kind.EqualsToken)
            {
                throw new NotSupportedException(
                    "The verification statement subset does not handle a block followed by an assignment token.");
            }

            return result;
        }

        Node missing = parser.FinishNode(
            parser.Factory.NewBlock(parser.CreateMissingList(), multiline),
            pos);
        parser.WithJSDoc(missing, jsdoc);
        return missing;
    }

    private static Node ParseExpressionStatementForVerification(ParserContext context, Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        bool hasParen = parser.Token == Kind.OpenParenToken;
        Node expression = parser.ParseExpression(context.ExpressionDependencies);
        if (expression.Kind == Kind.Identifier && parser.ParseOptional(Kind.ColonToken))
        {
            throw new NotSupportedException(
                "Labeled statements are outside the loop verification statement subset.");
        }

        if (!parser.TryParseSemicolon())
        {
            parser.ParseSemicolon();
        }

        Node result = parser.FinishNode(parser.Factory.NewExpressionStatement(expression), pos);
        if (hasParen)
        {
            jsdoc &= ~JSDocScannerInfo.HasJSDoc;
        }

        parser.WithJSDoc(result, jsdoc);
        return result;
    }

    private static Snapshot Capture(Node node, string fixtureName)
    {
        string? text = node switch
        {
            Identifier identifier => identifier.Text,
            PrivateIdentifier privateIdentifier => privateIdentifier.Text,
            StringLiteral stringLiteral => stringLiteral.Text,
            NumericLiteral numericLiteral => numericLiteral.Text,
            BigIntLiteral bigIntLiteral => bigIntLiteral.Text,
            RegularExpressionLiteral regularExpressionLiteral => regularExpressionLiteral.Text,
            NoSubstitutionTemplateLiteral templateLiteral => templateLiteral.Text,
            _ => null,
        };
        int tokenFlags = node switch
        {
            StringLiteral stringLiteral => unchecked((int)stringLiteral.TokenFlags),
            NumericLiteral numericLiteral => unchecked((int)numericLiteral.TokenFlags),
            BigIntLiteral bigIntLiteral => unchecked((int)bigIntLiteral.TokenFlags),
            RegularExpressionLiteral regularExpressionLiteral => unchecked((int)regularExpressionLiteral.TokenFlags),
            NoSubstitutionTemplateLiteral templateLiteral => unchecked((int)templateLiteral.TokenFlags),
            _ => 0,
        };

        ListSnapshot? listLoc = null;
        if (node is VariableDeclarationList { Declarations: { } declarations })
        {
            listLoc = CaptureList(declarations);
        }
        else if (node is Block { Statements: { } blockStatements })
        {
            listLoc = CaptureList(blockStatements);
        }

        var children = new List<Snapshot>();
        node.ForEachChild(child =>
        {
            Require(
                ReferenceEquals(child.Parent, node),
                $"{fixtureName}: child {child.Kind} does not point to its parent {node.Kind}");
            children.Add(Capture(child, fixtureName));
            return false;
        });

        return new Snapshot(
            (int)(short)node.Kind,
            node.Pos(),
            node.End(),
            unchecked((int)(uint)node.Flags),
            text,
            tokenFlags,
            listLoc,
            children);
    }

    private static ListSnapshot CaptureList(NodeList list)
    {
        return new ListSnapshot(
            list.Pos(),
            list.End(),
            list.Nodes?.Length ?? 0,
            list.Nodes is null);
    }

    private static AssignmentExpressionParseDependencies CreateExpressionDependencies()
    {
        AssignmentExpressionParseDependencies? dependencies = null;
        dependencies = new AssignmentExpressionParseDependencies(
            (parser, precedence) => ParseVerificationBinaryExpressionOrHigher(parser, precedence, dependencies!),
            MakeVerificationBinaryExpression,
            NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine,
            NextTokenIsIdentifier,
            IsVerificationStartOfExpression,
            IsVerificationStartOfExpression,
            ParseVerificationTypeParameters,
            ParseVerificationParametersWorker,
            ParseVerificationReturnType,
            ParseVerificationFunctionBlock,
            static parser => parser.ParseModifiersForArrowFunction(),
            static parser => parser.CreateMissingList(),
            Parser.IsMissingNodeList,
            static (parser, node, info) => parser.WithJSDoc(node, info),
            CheckVerificationJSSyntax);
        return dependencies;
    }

    private static Node ParseVerificationBinaryExpressionOrHigher(
        Parser parser,
        OperatorPrecedence precedence,
        AssignmentExpressionParseDependencies dependencies)
    {
        int pos = parser.NodePos();
        Node leftOperand = ParseVerificationUnaryExpressionOrHigher(parser, dependencies);
        while (true)
        {
            Kind @operator = parser.ReScanGreaterThanToken();
            OperatorPrecedence newPrecedence = AstHelpers.GetBinaryOperatorPrecedence(@operator);
            if (!AstHelpers.ShouldConsumeBinaryOperator(@operator, newPrecedence, precedence))
            {
                break;
            }

            bool leftOperandIsPresent = leftOperand.Pos() != leftOperand.End()
                || leftOperand.Pos() < 0
                || leftOperand.Kind == Kind.EndOfFile;
            if (parser.HasPrecedingLineBreak()
                && (parser.Scanner.HasUnicodeEscape() || parser.Scanner.HasExtendedUnicodeEscape())
                && leftOperandIsPresent)
            {
                break;
            }

            if (@operator == Kind.InKeyword && parser.InDisallowInContext())
            {
                break;
            }

            if (@operator == Kind.AsKeyword || @operator == Kind.SatisfiesKeyword)
            {
                throw new NotSupportedException(
                    "The loop verification expression adapter does not exercise as or satisfies operands.");
            }

            Node operatorToken = parser.ParseTokenNode();
            Node rightOperand = ParseVerificationBinaryExpressionOrHigher(parser, newPrecedence, dependencies);
            leftOperand = MakeVerificationBinaryExpression(parser, leftOperand, operatorToken, rightOperand, pos);
        }

        return leftOperand;
    }

    private static Node ParseVerificationUnaryExpressionOrHigher(
        Parser parser,
        AssignmentExpressionParseDependencies dependencies)
    {
        switch (parser.Token)
        {
            case Kind.Identifier:
                return parser.ParseIdentifier();
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return parser.ParseLiteralExpression();
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.ThisKeyword:
                return parser.ParseKeywordExpression();
            case Kind.OpenParenToken:
            {
                int pos = parser.NodePos();
                JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
                parser.ParseExpected(Kind.OpenParenToken);
                Node expression = parser.ParseExpressionAllowIn(dependencies);
                parser.ParseExpected(Kind.CloseParenToken);
                Node parenthesized = parser.FinishNode(
                    parser.Factory.NewParenthesizedExpression(expression),
                    pos);
                parser.WithJSDoc(parenthesized, jsdoc);
                return parenthesized;
            }
            default:
                if (parser.IsIdentifier())
                {
                    return parser.ParseIdentifier();
                }

                throw new NotSupportedException(
                    $"The loop verification expression adapter does not support operand token {parser.Token} at UTF-8 byte {parser.NodePos()}.");
        }
    }

    private static Node MakeVerificationBinaryExpression(
        Parser parser,
        Node left,
        Node operatorToken,
        Node right,
        int pos)
    {
        return parser.MakeBinaryExpression(
            left,
            operatorToken,
            right,
            pos,
            static (_, node) => node);
    }

    private static bool NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine(Parser parser)
    {
        bool identifierOrKeyword = ParserUtilities.TokenIsIdentifierOrKeyword(parser.NextToken());
        return (identifierOrKeyword
                || parser.Token == Kind.NumericLiteral
                || parser.Token == Kind.BigIntLiteral
                || parser.Token == Kind.StringLiteral)
            && !parser.HasPrecedingLineBreak();
    }

    private static bool NextTokenIsIdentifier(Parser parser)
    {
        parser.NextToken();
        return parser.IsIdentifier();
    }

    private static bool IsVerificationStartOfExpression(Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.ThisKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.OpenParenToken:
            case Kind.Identifier:
            case Kind.AsyncKeyword:
            case Kind.YieldKeyword:
            case Kind.AwaitKeyword:
                return true;
            default:
                return parser.IsIdentifier();
        }
    }

    private static NodeList? ParseVerificationTypeParameters(Parser parser)
    {
        if (parser.Token != Kind.LessThanToken)
        {
            return null;
        }

        throw new NotSupportedException(
            "The loop verification expression adapter does not parse arrow type parameters.");
    }

    private static NodeList ParseVerificationParametersWorker(Parser parser, ParseFlags flags, bool allowAmbiguity)
    {
        _ = allowAmbiguity;
        NodeFlags saveContextFlags = parser.ContextFlags;
        parser.SetContextFlags(NodeFlags.YieldContext, (flags & ParseFlags.Yield) != 0);
        parser.SetContextFlags(NodeFlags.AwaitContext, (flags & ParseFlags.Await) != 0);
        int pos = parser.NodePos();
        var parameters = new List<Node>();
        while (parser.Token != Kind.CloseParenToken && parser.Token != Kind.EndOfFile)
        {
            if (!parser.IsBindingIdentifier())
            {
                throw new NotSupportedException(
                    $"The loop verification expression adapter only parses simple binding parameters, found {parser.Token}.");
            }

            int parameterPos = parser.NodePos();
            Node name = parser.ParseBindingIdentifier();
            Node parameter = parser.FinishNode(
                parser.Factory.NewParameterDeclaration(null, null, name, null, null, null),
                parameterPos);
            parameters.Add(parameter);
            if (!parser.ParseOptional(Kind.CommaToken))
            {
                break;
            }
        }

        NodeList result = parser.NewNodeList(
            new TypeScriptCS.Core.TextRange(pos, parser.NodePos()),
            parameters.Count == 0 ? null : parameters.ToArray());
        parser.ContextFlags = saveContextFlags;
        return result;
    }

    private static Node? ParseVerificationReturnType(Parser parser, Kind returnToken, bool isType)
    {
        _ = isType;
        if (returnToken != Kind.ColonToken || !parser.ParseOptional(Kind.ColonToken))
        {
            return null;
        }

        return parser.DoInContext(
            NodeFlags.DisallowConditionalTypesContext,
            false,
            ParseTypeForVerification);
    }

    private static Node ParseTypeForVerification(Parser parser)
    {
        int pos = parser.NodePos();
        switch (parser.Token)
        {
            case Kind.AnyKeyword:
            case Kind.BooleanKeyword:
            case Kind.NumberKeyword:
            case Kind.StringKeyword:
            case Kind.UnknownKeyword:
                Kind kind = parser.Token;
                parser.NextToken();
                return parser.FinishNode(parser.Factory.NewKeywordTypeNode(kind), pos);
        }

        if (parser.IsIdentifier())
        {
            Node typeName = parser.ParseIdentifier();
            return parser.FinishNode(parser.Factory.NewTypeReferenceNode(typeName, null), pos);
        }

        throw new NotSupportedException(
            $"The loop verification adapter only parses simple types, found {parser.Token}.");
    }

    private static Node ParseVerificationFunctionBlock(Parser parser, ParseFlags flags, Message? diagnosticMessage)
    {
        _ = parser;
        _ = flags;
        _ = diagnosticMessage;
        throw new NotSupportedException(
            "The loop verification expression adapter does not parse arrow block bodies.");
    }

    private static Node CheckVerificationJSSyntax(Parser parser, Node node)
    {
        _ = parser;
        return node;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string internalDirectory,
        Fixture[] fixtures)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = ResolveRepositoryFile("eng", "verify", "loops", "oracle", "main.go");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-loops-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/loopsverify\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(replacePath)
                + "\n",
                utf8);
            string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"), overwrite: true);
            }

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["CGO_ENABLED"] = "0",
                ["GO111MODULE"] = "on",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
                ["GOWORK"] = "off",
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "loops-oracle.exe" : "loops-oracle");
            ProcessResult build = await RunProcessAsync(
                goExecutable,
                ["build", "-mod=mod", "-trimpath", "-o", oracleBinary, "."],
                temporaryDirectory,
                environment,
                standardInput: null,
                timeoutMilliseconds: 120_000);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle build failed (exit {build.ExitCode}).\n{build.StandardOutput}\n{build.StandardError}");
            }

            object[] requests = fixtures.Select(fixture => new
            {
                name = fixture.Name,
                source = fixture.Source,
                scriptKind = fixture.ScriptKind == ScriptKind.JS ? "JS" : "TS",
            }).ToArray<object>();
            string input = JsonSerializer.Serialize(requests, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                input,
                timeoutMilliseconds: 60_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle run failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned no JSON response.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput);
        }

        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Process '{fileName}' exceeded {timeoutMilliseconds} ms.");
        }

        return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
    }

    private static string ResolveRepositoryFile(params string[] relativeParts)
    {
        var roots = new List<string> { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        foreach (string root in roots)
        {
            DirectoryInfo? directory = new(root);
            while (directory is not null)
            {
                string candidate = Path.Combine([directory.FullName, .. relativeParts]);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }
        }

        throw new FileNotFoundException(
            $"Could not find {Path.Combine(relativeParts)} under the current directory or verifier output directory.");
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

    private static void VerifyOracleResults(
        List<CSharpResult> csharpResults,
        List<OracleResponse> oracleResults)
    {
        Require(oracleResults.Count == csharpResults.Count, "Go oracle returned the wrong number of results");
        for (int index = 0; index < csharpResults.Count; index++)
        {
            CSharpResult csharp = csharpResults[index];
            OracleResponse oracle = oracleResults[index];
            Require(
                oracle.DiagnosticCodes.Count == 0,
                $"{csharp.Fixture.Name}: upstream reported parser diagnostics: {string.Join(',', oracle.DiagnosticCodes)}");
            Require(
                oracle.Statements.Count == csharp.Statements.Count,
                $"{csharp.Fixture.Name}: top-level statement count mismatch; C#={csharp.Statements.Count}, Go={oracle.Statements.Count}");
            Require(
                oracle.EofPos == csharp.EofPos && oracle.EofEnd == csharp.EofEnd,
                $"{csharp.Fixture.Name}: EOF range mismatch; C#={csharp.EofPos}..{csharp.EofEnd}, Go={oracle.EofPos}..{oracle.EofEnd}");
            for (int statementIndex = 0; statementIndex < csharp.Statements.Count; statementIndex++)
            {
                string csharpJson = JsonSerializer.Serialize(csharp.Statements[statementIndex], JsonOptions);
                string oracleJson = JsonSerializer.Serialize(oracle.Statements[statementIndex], JsonOptions);
                JsonNode? csharpNode = JsonNode.Parse(csharpJson);
                JsonNode? oracleNode = JsonNode.Parse(oracleJson);
                if (!JsonNode.DeepEquals(csharpNode, oracleNode))
                {
                    throw new InvalidOperationException(
                        $"{csharp.Fixture.Name}: statement {statementIndex} AST mismatch.\nC#: {csharpJson}\nGo: {oracleJson}");
                }
            }
        }
    }

    private static void VerifyDependencyGuards()
    {
        Parser parser = NewInitializedParser("while (x) ;", ScriptKind.TS);
        ExpectNotSupported(() => parser.ParseWhileStatement(), "LoopDependencies");
        ExpectArgumentNull(() => parser.ParseDoStatement(null!));
        ExpectArgumentNull(() => parser.ParseWhileStatement(null!));
        ExpectArgumentNull(() => parser.ParseForOrForInOrForOfStatement(null!));
        AssignmentExpressionParseDependencies expressionDependencies = CreateExpressionDependencies();
        ExpectArgumentNull(() => new LoopStatementParseDependencies(null!, expressionDependencies));
        ExpectArgumentNull(() => new LoopStatementParseDependencies(static _ => throw new InvalidOperationException(), null!));
    }

    private static void VerifyLoopInvariants()
    {
        ParserContext emptyForContext = CreateParserContext("for (;;) ;", ScriptKind.TS);
        Node emptyForStatement = emptyForContext.ParseStatement();
        var emptyFor = (ForStatement)emptyForStatement;
        Require(emptyFor.Kind == Kind.ForStatement, "empty for kind");
        Require(emptyFor.Initializer is null && emptyFor.Condition is null && emptyFor.Incrementor is null, "empty for optionals");
        Require(emptyFor.Statement is not null && emptyFor.Statement.Kind == Kind.EmptyStatement, "empty for body");
        Require(ReferenceEquals(emptyFor.Statement!.Parent, emptyFor), "empty for body parent");

        ParserContext forInContext = CreateParserContext("for (a = b in c) ;", ScriptKind.TS);
        NodeFlags initialFlags = forInContext.Parser.ContextFlags;
        LoopStatementParseDependencies dependencies = forInContext.Parser.LoopDependencies!;
        Node forInStatement = forInContext.Parser.ParseForOrForInOrForOfStatement(dependencies);
        Require(forInContext.Parser.Token == Kind.EndOfFile, "direct for-in entry must end at EOF");
        Require(forInContext.Parser.ContextFlags == initialFlags, "direct for-in entry must restore context flags");
        var forIn = (ForInOrOfStatement)forInStatement;
        Require(forIn.Kind == Kind.ForInStatement, "for-in kind");
        Require(forIn.AwaitModifier is null, "for-in await modifier");
        Require(forIn.Initializer is not null, "for-in initializer");
        Require((forIn.Initializer!.Flags & NodeFlags.DisallowInContext) != 0, "for-in initializer disallow-in flag");
        Require((forIn.Expression!.Flags & NodeFlags.DisallowInContext) == 0, "for-in RHS must allow in");
        Require((forIn.Flags & NodeFlags.DisallowInContext) == 0, "for-in statement must not keep disallow-in");
        Require(ReferenceEquals(forIn.Initializer!.Parent, forIn), "for-in initializer parent");
        Require(ReferenceEquals(forIn.Expression.Parent, forIn), "for-in expression parent");
        Require(ReferenceEquals(forIn.Statement!.Parent, forIn), "for-in statement parent");

        ParserContext markedContext = CreateParserContext("for (x = (a in b); x; x = x + 1) ;", ScriptKind.TS);
        markedContext.Parser.ContextFlags |= NodeFlags.YieldContext | NodeFlags.DecoratorContext;
        NodeFlags markedFlags = markedContext.Parser.ContextFlags;
        Node markedLoop = markedContext.ParseStatement();
        Require(markedContext.Parser.ContextFlags == markedFlags, "nested for contexts must restore caller flags");
        Require((markedLoop.Flags & NodeFlags.YieldContext) != 0, "finished loop must retain outer yield flag");
        Require((markedLoop.Flags & NodeFlags.DecoratorContext) != 0, "finished loop must retain outer decorator flag");
        Require((markedLoop.Flags & NodeFlags.DisallowInContext) == 0, "finished loop must clear temporary disallow-in flag");

        ParserContext awaitContext = CreateParserContext("for await (const x of xs) ;", ScriptKind.TS);
        var forOf = (ForInOrOfStatement)awaitContext.ParseStatement();
        Require(forOf.Kind == Kind.ForOfStatement, "for-await-of kind");
        Require(forOf.AwaitModifier is not null && forOf.AwaitModifier.Kind == Kind.AwaitKeyword, "for-await-of modifier kind");
        Require(ReferenceEquals(forOf.AwaitModifier!.Parent, forOf), "for-await-of modifier parent");
        Require(forOf.Initializer is VariableDeclarationList { Flags: NodeFlags.Const }, "for-await-of const initializer");

        ParserContext missingListContext = CreateParserContext("for (let of xs) ;", ScriptKind.TS);
        var missingListLoop = (ForInOrOfStatement)missingListContext.ParseStatement();
        var missingListDeclaration = (VariableDeclarationList)missingListLoop.Initializer!;
        Require(missingListDeclaration.Declarations is not null, "missing declaration list must exist");
        Require(Parser.IsMissingNodeList(missingListDeclaration.Declarations), "declaration list must use missing sentinel");
        Require(missingListDeclaration.Declarations!.Nodes is { Length: 0 }, "missing declaration list must have non-null empty backing array");
        ParserContext repeatContext = CreateParserContext("for (let of xs) ;", ScriptKind.TS);
        var repeatedLoop = (ForInOrOfStatement)repeatContext.ParseStatement();
        var repeatedDeclaration = (VariableDeclarationList)repeatedLoop.Initializer!;
        Require(!ReferenceEquals(missingListLoop, repeatedLoop), "separate parses must allocate separate loop nodes");
        Require(!ReferenceEquals(missingListDeclaration, repeatedDeclaration), "separate parses must allocate separate declaration lists");
        Require(!ReferenceEquals(missingListDeclaration.Declarations, repeatedDeclaration.Declarations), "separate parses must allocate separate node lists");
        Require(
            ReferenceEquals(missingListDeclaration.Declarations!.Nodes, repeatedDeclaration.Declarations!.Nodes),
            "missing declaration lists must share the upstream sentinel backing array");
    }

    private static void VerifyUnsupportedPaths()
    {
        ParserContext malformedContext = CreateParserContext("while (x ;", ScriptKind.TS);
        ExpectNotSupported(() => malformedContext.ParseStatement(), "Parser diagnostics are not integrated yet");

        ParserContext missingSemicolonContext = CreateParserContext("for (x y; ; ) ;", ScriptKind.TS);
        ExpectNotSupported(() => missingSemicolonContext.ParseStatement(), "Parser diagnostics are not integrated yet");

        ParserContext eagerTsJSDocContext = CreateParserContext("/** @see other */\nwhile (x) ;", ScriptKind.TS);
        ExpectNotSupported(() => eagerTsJSDocContext.ParseStatement(), "Eager JSDoc parsing is not integrated");

        ParserContext eagerJsJSDocContext = CreateParserContext("/** docs */\nwhile (x) ;", ScriptKind.JS);
        ExpectNotSupported(() => eagerJsJSDocContext.ParseStatement(), "Eager JSDoc parsing is not integrated");

        ParserContext missingListHookContext = CreateParserContext("for (let of xs) ;", ScriptKind.TS, wireMissingList: false);
        ExpectNotSupported(() => missingListHookContext.ParseStatement(), "CreateMissingList is not integrated yet");

        ParserContext objectPatternContext = CreateParserContext("for (const {x} of xs) ;", ScriptKind.TS);
        objectPatternContext.Parser.ParseObjectBindingPatternHook = objectPatternContext.Parser.ParseObjectBindingPatternCore;
        ExpectNotSupported(() => objectPatternContext.ParseStatement(), "ParsePropertyName is not integrated yet");
    }

    private static Parser NewInitializedParser(string source, ScriptKind scriptKind)
    {
        var parser = new Parser();
        parser.InitializeState(source, scriptKind);
        parser.NextToken();
        return parser;
    }

    private static void ExpectNotSupported(Action action, string messageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(messageFragment, StringComparison.Ordinal))
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Expected NotSupportedException containing '{messageFragment}', got {exception.GetType().Name}: {exception.Message}");
        }

        throw new InvalidOperationException(
            $"Expected NotSupportedException containing '{messageFragment}'.");
    }

    private static void ExpectArgumentNull(Action action)
    {
        try
        {
            action();
        }
        catch (ArgumentNullException)
        {
            return;
        }

        throw new InvalidOperationException("Expected ArgumentNullException.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record Fixture(string Name, string Source, ScriptKind ScriptKind = ScriptKind.TS);

    private sealed record ListSnapshot(int Pos, int End, int Count, bool NodesNull);

    private sealed record Snapshot(
        int Kind,
        int Pos,
        int End,
        int Flags,
        string? Text,
        int TokenFlags,
        ListSnapshot? ListLoc,
        List<Snapshot> Children);

    private sealed record OracleResponse(
        List<Snapshot> Statements,
        int EofPos,
        int EofEnd,
        List<int> DiagnosticCodes);

    private sealed record CSharpResult(
        Fixture Fixture,
        List<Snapshot> Statements,
        int EofPos,
        int EofEnd);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class ParserContext
    {
        internal ParserContext(Parser parser, AssignmentExpressionParseDependencies expressionDependencies)
        {
            Parser = parser;
            ExpressionDependencies = expressionDependencies;
        }

        internal Parser Parser { get; }

        internal AssignmentExpressionParseDependencies ExpressionDependencies { get; }

        internal Node ParseStatement()
        {
            return ParseStatementForVerification(this, Parser);
        }

        internal Node ParseEmbeddedStatement(Parser parser)
        {
            Require(ReferenceEquals(parser, Parser), "Embedded statement parser received an unexpected Parser instance.");
            return ParseStatementForVerification(this, parser);
        }
    }
}
