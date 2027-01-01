// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/parser/parser.go, internal/parser/utilities.go, internal/ast/kind_generated.go,
// internal/ast/ast_generated.go, internal/ast/nodeflags.go, internal/core/scriptkind.go, and internal/core/languagevariant.go.
// Apache-2.0 modifications: builds a temporary Go oracle from the selected parser functions and compares parser decisions.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;

namespace ParserVerifier;

internal static class Program
{
    private static readonly (string GoName, ParsingContext Context, ParsingContexts Flag)[] ContextEntries =
    [
        ("PCSourceElements", ParsingContext.SourceElements, ParsingContexts.SourceElements),
        ("PCBlockStatements", ParsingContext.BlockStatements, ParsingContexts.BlockStatements),
        ("PCSwitchClauses", ParsingContext.SwitchClauses, ParsingContexts.SwitchClauses),
        ("PCSwitchClauseStatements", ParsingContext.SwitchClauseStatements, ParsingContexts.SwitchClauseStatements),
        ("PCTypeMembers", ParsingContext.TypeMembers, ParsingContexts.TypeMembers),
        ("PCClassMembers", ParsingContext.ClassMembers, ParsingContexts.ClassMembers),
        ("PCEnumMembers", ParsingContext.EnumMembers, ParsingContexts.EnumMembers),
        ("PCHeritageClauseElement", ParsingContext.HeritageClauseElement, ParsingContexts.HeritageClauseElement),
        ("PCVariableDeclarations", ParsingContext.VariableDeclarations, ParsingContexts.VariableDeclarations),
        ("PCObjectBindingElements", ParsingContext.ObjectBindingElements, ParsingContexts.ObjectBindingElements),
        ("PCArrayBindingElements", ParsingContext.ArrayBindingElements, ParsingContexts.ArrayBindingElements),
        ("PCArgumentExpressions", ParsingContext.ArgumentExpressions, ParsingContexts.ArgumentExpressions),
        ("PCObjectLiteralMembers", ParsingContext.ObjectLiteralMembers, ParsingContexts.ObjectLiteralMembers),
        ("PCJsxAttributes", ParsingContext.JsxAttributes, ParsingContexts.JsxAttributes),
        ("PCJsxChildren", ParsingContext.JsxChildren, ParsingContexts.JsxChildren),
        ("PCArrayLiteralMembers", ParsingContext.ArrayLiteralMembers, ParsingContexts.ArrayLiteralMembers),
        ("PCParameters", ParsingContext.Parameters, ParsingContexts.Parameters),
        ("PCJSDocParameters", ParsingContext.JSDocParameters, ParsingContexts.JSDocParameters),
        ("PCRestProperties", ParsingContext.RestProperties, ParsingContexts.RestProperties),
        ("PCTypeParameters", ParsingContext.TypeParameters, ParsingContexts.TypeParameters),
        ("PCTypeArguments", ParsingContext.TypeArguments, ParsingContexts.TypeArguments),
        ("PCTupleElementTypes", ParsingContext.TupleElementTypes, ParsingContexts.TupleElementTypes),
        ("PCHeritageClauses", ParsingContext.HeritageClauses, ParsingContexts.HeritageClauses),
        ("PCImportOrExportSpecifiers", ParsingContext.ImportOrExportSpecifiers, ParsingContexts.ImportOrExportSpecifiers),
        ("PCImportAttributes", ParsingContext.ImportAttributes, ParsingContexts.ImportAttributes),
        ("PCJSDocComment", ParsingContext.JSDocComment, ParsingContexts.JSDocComment),
    ];

    private static readonly string[] TokenCheckNames =
    [
        "IsTypeHeritageClause(false)",
        "IsTypeHeritageClause(true)",
        "IsContextualTypePrefixKeyword",
        "IsReservedWord",
        "IsBindingIdentifier",
        "IsImportAttributeName",
        "IsLiteralPropertyName",
        "IsBindingIdentifierOrPrivateIdentifierOrPattern",
        "IsParameterNameStart",
        "IsHeritageClause",
        "IsTemplateStartOfTaggedTemplate",
        "CanFollowExportModifier",
        "CanFollowModifier",
        "CanFollowGetOrSetKeyword",
        "IsIdentifier(None)",
        "IsIdentifier(Yield)",
        "IsIdentifier(Await)",
        "IsIdentifier(Yield|Await)",
        "IsUpdateExpression(Standard)",
        "IsUpdateExpression(JSX)",
        "TokenAfterImportDefinitelyProducesImportDeclaration",
        "TokenAfterImportedIdentifierAllowsImportEqualsDeclaration",
        "CanParseModuleExportName",
        "TokenIsIdentifierOrKeyword",
        "TokenIsIdentifierOrKeywordOrGreaterThan",
        "IsKeywordOrPunctuation",
    ];

    private static readonly int[] ScriptKindValues = [-1, 0, 1, 2, 3, 4, 5, 6, 7, 100];

    private static readonly string[] JSDocLikeCases =
    [
        string.Empty,
        "/",
        "/**",
        "/**/",
        "/***/",
        "/** doc */",
        "/*x*/",
        "é/**",
        "é/**/",
        "😀/**",
        "/**😀",
        " /**",
    ];

    private static readonly string[] ExpressionOracleLines =
    [
        "this;",
        "super.member;",
        "super[alpha];",
        "null;",
        "true;",
        "false;",
        "alpha;",
        "async;",
        "/** doc */ (alpha);",
        "café;",
        "\"hi\";",
        "\"😀\";",
        "0x1_f;",
        "1_000n;",
        "`tmpl`;",
        "/ab+c/gi;",
        "(import.meta);",
        "(import.source);",
        "(import.defer);",
        "(import('x'));",
        "(import<T>('x'));",
        "(a);",
        "((a));",
        "(a.b);",
        "(a!);",
        "(alpha + beta);",
        "((alpha + beta) * gamma);",
        "(alpha = beta);",
        "(alpha ? beta : gamma);",
        "(alpha, beta);",
        "(alpha) => alpha;",
        "((alpha) => alpha);",
        "(alpha, beta) => alpha;",
        "(alpha = beta) => alpha;",
        "(alpha: T) => alpha;",
        "(alpha): T => alpha;",
        "(alpha): alpha is T => alpha;",
        "async (alpha) => alpha;",
        "(alpha) => {};",
        "(alpha) => { alpha; };",
        "(alpha) => { alpha; beta; };",
        "(alpha) => { alpha = beta; };",
        "(alpha) => { café; };",
        "(alpha): T => { alpha; };",
        "alpha => { alpha; };",
        "async (alpha) => { alpha; };",
        "async alpha => { alpha; };",
        "async (alpha) => { await alpha; };",
        "+alpha;",
        "-alpha;",
        "~alpha;",
        "!alpha;",
        "-+~!alpha;",
        "delete alpha;",
        "delete alpha.beta;",
        "typeof alpha;",
        "typeof alpha.beta;",
        "void alpha;",
        "void delete alpha;",
        "await alpha;",
        "alpha + beta * gamma;",
        "alpha ** beta ** gamma;",
        "alpha ** -beta;",
        "alpha = beta = gamma;",
        "alpha += beta * gamma;",
        "alpha ? beta : gamma;",
        "alpha, beta, gamma;",
        "alpha < beta;",
        "alpha < beta > gamma;",
        "alpha as T;",
        "alpha satisfies T;",
        "<T>alpha;",
        "<T>alpha + beta;",
        "<T>alpha as U;",
        "(<T>alpha);",
        "(<T>alpha + beta);",
        "++alpha;",
        "--alpha.member;",
        "++(alpha);",
        "++alpha.beta;",
        "alpha++;",
        "alpha--;",
        "alpha.beta--;",
        "alpha.beta;",
        "alpha.beta.gamma;",
        "alpha?.beta;",
        "alpha?.beta.gamma;",
        "alpha?.beta!.gamma;",
        "alpha!.beta;",
        "alpha!;",
        "alpha[beta];",
        "alpha[beta.gamma];",
        "alpha?.beta[gamma];",
        "alpha?.[beta];",
        "(alpha).beta;",
        "(alpha)++;",
        "alpha++ ** beta;",
        "delete alpha[beta];",
        "alpha[+beta + gamma];",
        "typeof new Foo;",
        "void new.target;",
        "new Foo;",
        "new Foo.bar;",
        "new new Foo;",
        "new Foo();",
        "new Foo(beta, gamma);",
        "new Foo<T>();",
        "new.target;",
        "(new.target);",
        "new Foo!;",
        "new Foo!.bar;",
        "super();",
        "super(alpha);",
        "alpha();",
        "alpha(beta);",
        "alpha(beta, gamma);",
        "alpha(beta = gamma);",
        "alpha(...beta);",
        "alpha?.(beta);",
        "alpha.beta(gamma);",
        "alpha?.beta(gamma);",
        "alpha?.beta?.(gamma);",
        "alpha<T>(beta);",
        "alpha<T, U>(beta);",
        "`a${b}`;",
        "`a${b + c}d${e = f}`;",
        "`a${<T>b}`;",
        "tag`plain`;",
        "tag`a${b}c`;",
        "tag<T>`a${b}`;",
        "tag?.`a`;",
        "[alpha, beta];",
        "[];",
        "[alpha, , ...beta];",
        "[alpha + beta, gamma()];",
        "[<T>alpha];",
        "café + 名;",
        "<T>café;",
        "`é${café}`;",
        "café.名;",
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            string astDirectory = Path.Combine(internalDirectory, "ast");
            string coreDirectory = Path.Combine(internalDirectory, "core");
            string parserDirectory = Path.Combine(internalDirectory, "parser");

            VerifyParseFlags();
            VerifyParsingContexts(Path.Combine(parserDirectory, "parser.go"));
            VerifyParserUtilities();
            VerifyParserCore();
            VerifyPrimaryExpressions();
            VerifyArrowBlockBodies();
            await VerifyUpstreamParserNodesAsync(internalDirectory);
            await VerifyUpstreamExpressionNodesAsync(internalDirectory);
            string oracleSource = BuildOracleSource(astDirectory, coreDirectory, parserDirectory);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-parser-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string coreOutputDirectory = Path.Combine(temporaryDirectory, "core");
                Directory.CreateDirectory(coreOutputDirectory);
                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "go.mod"),
                    "module parseroracle\n\ngo 1.26\n",
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await File.WriteAllTextAsync(
                    Path.Combine(coreOutputDirectory, "core.go"),
                    BuildCoreOracleSource(coreDirectory),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "main.go"),
                    oracleSource,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                string output = await RunGoOracleAsync(temporaryDirectory);
                VerifyOracleOutput(output);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            await Console.Out.WriteLineAsync(
                $"PASS parser core, identifier/literal nodes (20 Go-oracle AST comparisons), {ExpressionOracleLines.Length} expression Go-oracle comparisons including arrow block bodies, primary/unary/update/LHS behavior, ParseFlags, 26 ParsingContext values/flags, 26 checks x 65536 Kind values, 10 ScriptKind values, 32 context states, and utility/comment scenarios");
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
            Path.Combine("ast", "nodeflags.go"),
            Path.Combine("core", "languagevariant.go"),
            Path.Combine("core", "scriptkind.go"),
            Path.Combine("parser", "parser.go"),
            Path.Combine("parser", "utilities.go"),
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

    private static void VerifyParseFlags()
    {
        Require((uint)ParseFlags.None == 0, "ParseFlags.None");
        Require((uint)ParseFlags.Yield == 1, "ParseFlags.Yield");
        Require((uint)ParseFlags.Await == 2, "ParseFlags.Await");
        Require((uint)ParseFlags.Type == 4, "ParseFlags.Type");
        Require((uint)ParseFlags.IgnoreMissingOpenBrace == 16, "ParseFlags.IgnoreMissingOpenBrace");
        Require((uint)ParseFlags.JSDoc == 32, "ParseFlags.JSDoc");
        uint combined = (uint)(
            ParseFlags.Yield
            | ParseFlags.Await
            | ParseFlags.Type
            | ParseFlags.IgnoreMissingOpenBrace
            | ParseFlags.JSDoc);
        Require(combined == 55u, "ParseFlags bit composition");
    }

    private static void VerifyParserUtilities()
    {
        var factory = new NodeFactory();

        Kind[] trailingKinds =
        [
            Kind.Parameter,
            Kind.TypeParameter,
            Kind.FunctionExpression,
            Kind.ArrowFunction,
            Kind.ParenthesizedExpression,
            Kind.VariableDeclaration,
            Kind.ExportSpecifier,
        ];
        const string trailingText = "x/**T*/";
        foreach (Kind kind in trailingKinds)
        {
            Node node = CreateNode(factory, kind, pos: 1, end: 7);
            List<CommentRange> ranges = ParserUtilities.GetJSDocCommentRanges(factory, null, node, trailingText);
            AssertRanges(ranges, (Kind.MultiLineCommentTrivia, 1, 7));
        }

        Node leadingOnlyNode = CreateNode(factory, Kind.FunctionDeclaration, pos: 1, end: 7);
        AssertRanges(ParserUtilities.GetJSDocCommentRanges(factory, null, leadingOnlyNode, trailingText));

        const string orderedText = "/**T*/\n/**L*/";
        Node parameterNode = CreateNode(factory, Kind.Parameter, pos: 0, end: 13);
        AssertRangePositions(
            ParserUtilities.GetJSDocCommentRanges(factory, null, parameterNode, orderedText),
            (Kind.MultiLineCommentTrivia, 0, 6),
            (Kind.MultiLineCommentTrivia, 0, 6),
            (Kind.MultiLineCommentTrivia, 7, 13));
        Node orderedDefaultNode = CreateNode(factory, Kind.FunctionDeclaration, pos: 0, end: 13);
        AssertRangePositions(
            ParserUtilities.GetJSDocCommentRanges(factory, null, orderedDefaultNode, orderedText),
            (Kind.MultiLineCommentTrivia, 0, 6),
            (Kind.MultiLineCommentTrivia, 7, 13));

        const string filterText = "/** doc *//*x*/ /**/ /***/";
        Node filterNode = CreateNode(factory, Kind.FunctionDeclaration, pos: 0, end: 26);
        AssertRanges(
            ParserUtilities.GetJSDocCommentRanges(factory, null, filterNode, filterText),
            (Kind.MultiLineCommentTrivia, 0, 10),
            (Kind.MultiLineCommentTrivia, 21, 26));

        Node boundaryNode = CreateNode(factory, Kind.FunctionDeclaration, pos: 0, end: 25);
        AssertRanges(
            ParserUtilities.GetJSDocCommentRanges(factory, null, boundaryNode, filterText),
            (Kind.MultiLineCommentTrivia, 0, 10));

        var supplied = new List<CommentRange>();
        List<CommentRange> returned = ParserUtilities.GetJSDocCommentRanges(factory, supplied, filterNode, filterText);
        Require(ReferenceEquals(supplied, returned), "GetJSDocCommentRanges must reuse the supplied list");
        AssertRanges(returned, (Kind.MultiLineCommentTrivia, 0, 10), (Kind.MultiLineCommentTrivia, 21, 26));

        foreach (string shortComment in new[] { "/**", "/**/", "/*x*/" })
        {
            Node shortNode = CreateNode(
                factory,
                Kind.FunctionDeclaration,
                pos: 0,
                end: ScannerUTF8.Encode(shortComment).Length);
            AssertRanges(ParserUtilities.GetJSDocCommentRanges(factory, null, shortNode, shortComment));
        }

        const string utf8Text = "\u00A0/**J*/ /**/ \u3000/**K*/";
        Node utf8Node = CreateNode(
            factory,
            Kind.FunctionDeclaration,
            pos: 0,
            end: ScannerUTF8.Encode(utf8Text).Length);
        AssertRanges(
            ParserUtilities.GetJSDocCommentRanges(factory, null, utf8Node, utf8Text),
            (Kind.MultiLineCommentTrivia, 2, 8),
            (Kind.MultiLineCommentTrivia, 17, 23));

        const string emojiText = "😀/**T*/";
        Node emojiNode = CreateNode(factory, Kind.Parameter, pos: 4, end: 10);
        AssertRanges(
            ParserUtilities.GetJSDocCommentRanges(factory, null, emojiNode, emojiText),
            (Kind.MultiLineCommentTrivia, 4, 10));
    }

    private static void VerifyParserCore()
    {
        (ScriptKind Kind, LanguageVariant Variant, NodeFlags Flags)[] initialStates =
        [
            (ScriptKind.TS, LanguageVariant.Standard, NodeFlags.None),
            (ScriptKind.TSX, LanguageVariant.JSX, NodeFlags.None),
            (ScriptKind.JS, LanguageVariant.JSX, NodeFlags.JavaScriptFile),
            (ScriptKind.JSX, LanguageVariant.JSX, NodeFlags.JavaScriptFile),
            (ScriptKind.JSON, LanguageVariant.JSX, NodeFlags.JavaScriptFile | NodeFlags.JsonFile),
        ];
        foreach ((ScriptKind kind, LanguageVariant variant, NodeFlags flags) in initialStates)
        {
            var initialized = new Parser();
            initialized.InitializeState("", kind);
            Require(initialized.ScriptKind == kind, $"ScriptKind for {kind}");
            Require(initialized.LanguageVariant == variant, $"LanguageVariant for {kind}");
            Require(initialized.ContextFlags == flags, $"ContextFlags for {kind}");
            Require(initialized.Token == Kind.Unknown, $"initial token for {kind}");
        }

        bool rejectedUnknownKind = false;
        try
        {
            new Parser().InitializeState(string.Empty, ScriptKind.Unknown);
        }
        catch (InvalidOperationException)
        {
            rejectedUnknownKind = true;
        }

        Require(rejectedUnknownKind, "InitializeState must reject ScriptKind.Unknown");

        const string source = "  alpha\n12 \"x\"";
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        Require(parser.SourceText == source, "SourceText must preserve the supplied text");
        Require(parser.Token == Kind.Unknown, "Token must start unknown");
        Require(parser.NextToken() == Kind.Identifier, "first token kind");
        Require(parser.NodePos() == 0, "first token full start");
        Require(parser.Scanner.TokenStart() == 2, "first token UTF-8 start");
        Require(parser.Scanner.TokenEnd() == 7, "first token UTF-8 end");
        Require(parser.Scanner.TokenValue() == "alpha", "first token value");
        Require(!parser.HasPrecedingLineBreak(), "first token line-break flag");

        Require(parser.NextToken() == Kind.NumericLiteral, "second token kind");
        Require(parser.NodePos() == 7, "second token full start");
        Require(parser.Scanner.TokenStart() == 8, "second token UTF-8 start");
        Require(parser.Scanner.TokenEnd() == 10, "second token UTF-8 end");
        Require(parser.Scanner.TokenValue() == "12", "second token value");
        Require(parser.HasPrecedingLineBreak(), "second token line-break flag");

        Require(parser.NextToken() == Kind.StringLiteral, "third token kind");
        Require(parser.NodePos() == 10, "third token full start");
        Require(parser.Scanner.TokenStart() == 11, "third token UTF-8 start");
        Require(parser.Scanner.TokenEnd() == 14, "third token UTF-8 end");
        Require(parser.Scanner.TokenValue() == "x", "third token value");
        Require(parser.NextToken() == Kind.EndOfFile, "final token kind");

        var tokenParser = new Parser();
        tokenParser.InitializeState("@ ;", ScriptKind.TS);
        Require(tokenParser.NextToken() == Kind.AtToken, "at token");
        tokenParser.ContextFlags = NodeFlags.AwaitContext;
        Node atNode = tokenParser.ParseTokenNode();
        Require(atNode.Kind == Kind.AtToken, "at node kind");
        Require(atNode.Loc == new TextRange(0, 1), "at node range");
        Require((atNode.Flags & NodeFlags.AwaitContext) != NodeFlags.None, "finished node context flags");
        Require(tokenParser.Token == Kind.SemicolonToken, "token after at node");
        tokenParser.ContextFlags = NodeFlags.None;
        Node semicolonNode = tokenParser.ParseTokenNode();
        Require(semicolonNode.Kind == Kind.SemicolonToken, "semicolon node kind");
        Require(semicolonNode.Loc == new TextRange(1, 3), "semicolon node range includes leading trivia");
        Require(tokenParser.Token == Kind.EndOfFile, "token after semicolon node");

        Node left = tokenParser.Factory.NewIdentifier("left");
        left.Loc = new TextRange(0, 4);
        Node right = tokenParser.Factory.NewIdentifier("right");
        right.Loc = new TextRange(5, 10);
        Node qualifiedName = tokenParser.Factory.NewQualifiedName(left, right);
        tokenParser.FinishNodeWithEnd(qualifiedName, 0, 10);
        Require(qualifiedName.Loc == new TextRange(0, 10), "parent node range");
        Require(ReferenceEquals(left.Parent, qualifiedName), "left child parent");
        Require(ReferenceEquals(right.Parent, qualifiedName), "right child parent");

        Node errorNode = tokenParser.Factory.NewToken(Kind.OpenBraceToken);
        tokenParser.HasParseError = true;
        tokenParser.FinishNodeWithEnd(errorNode, 11, 12);
        Require((errorNode.Flags & NodeFlags.ThisNodeHasError) != NodeFlags.None, "parse-error node flag");
        Require(!tokenParser.HasParseError, "parse-error flag is consumed by FinishNode");

        parser.InitializeState("one + two", ScriptKind.TS);
        Require(parser.NextToken() == Kind.Identifier, "lookahead initial token");
        ParserState state = parser.Mark();
        Require(parser.NextToken() == Kind.PlusToken, "marked plus token");
        Require(parser.NextToken() == Kind.Identifier, "marked identifier token");
        parser.Rewind(state);
        Require(parser.Token == Kind.Identifier, "rewind token");
        Require(parser.Scanner.TokenValue() == "one", "rewind scanner value");
        Require(parser.Scanner.TokenStart() == 0, "rewind scanner start");
        bool sawPlus = parser.LookAhead(current =>
        {
            current.NextToken();
            return current.Token == Kind.PlusToken;
        });
        Require(sawPlus, "lookahead callback result");
        Require(parser.Token == Kind.Identifier && parser.Scanner.TokenValue() == "one", "lookahead restores state");

        parser.InitializeState("/** @deprecated @see x */\nvalue", ScriptKind.TS);
        Require(parser.NextToken() == Kind.Identifier, "JSDoc-prefixed token");
        Require(
            parser.GetJSDocScannerInfo()
                == (JSDocScannerInfo.HasJSDoc | JSDocScannerInfo.HasDeprecated | JSDocScannerInfo.HasSeeOrLink),
            "JSDoc scanner information");
        Require(parser.HasPrecedingLineBreak(), "JSDoc-prefixed line break");

        bool threwExpectedDiagnostic = false;
        try
        {
            parser.ParseExpected(Kind.OpenBraceToken);
        }
        catch (NotSupportedException exception)
        {
            threwExpectedDiagnostic = exception.Message.Contains("TS1005", StringComparison.Ordinal);
        }

        Require(threwExpectedDiagnostic, "parser errors must fail explicitly with diagnostic metadata");

        var identifierParser = new Parser();
        identifierParser.InitializeState("#priv missing", ScriptKind.TS);
        Require(identifierParser.NextToken() == Kind.PrivateIdentifier, "private identifier token");
        Node privateIdentifier = identifierParser.ParsePrivateIdentifier();
        Require(privateIdentifier.Kind == Kind.PrivateIdentifier, "private identifier node kind");
        Require(((PrivateIdentifier)privateIdentifier).Text == "#priv", "private identifier text");
        Require(privateIdentifier.Loc == new TextRange(0, 5), "private identifier range");
        Require(identifierParser.Token == Kind.Identifier, "token after private identifier");
        int identifierCount = identifierParser.IdentifierCount;
        Node missingIdentifier = identifierParser.CreateMissingIdentifierAt(6);
        Require(missingIdentifier.Loc == new TextRange(6, 6), "missing identifier range");
        Require(((Identifier)missingIdentifier).Text.Length == 0, "missing identifier text");
        Require(identifierParser.IdentifierCount == identifierCount + 1, "missing identifier count");
        Node identifierName = identifierParser.ParseIdentifierName();
        Require(identifierName.Kind == Kind.Identifier, "identifier name from keyword token");
        Require(((Identifier)identifierName).Text == "missing", "identifier name text");

        var keywordNameParser = new Parser();
        keywordNameParser.InitializeState("class", ScriptKind.TS);
        Require(keywordNameParser.NextToken() == Kind.ClassKeyword, "keyword identifier-name token");
        Node keywordName = keywordNameParser.ParseIdentifierName();
        Require(((Identifier)keywordName).Text == "class", "keyword identifier-name text");
        Require(keywordName.Loc == new TextRange(0, 5), "keyword identifier-name range");

        var bindingParser = new Parser();
        bindingParser.InitializeState("await", ScriptKind.TS);
        Require(bindingParser.NextToken() == Kind.AwaitKeyword, "binding identifier token");
        Node bindingIdentifier = bindingParser.ParseBindingIdentifier();
        Require(((Identifier)bindingIdentifier).Text == "await", "binding identifier text");
        Require(!bindingParser.StatementHasAwaitIdentifier, "binding identifier restores await tracking");

        var rescanParser = new Parser();
        rescanParser.InitializeState("<< >>=", ScriptKind.TS);
        Require(rescanParser.NextToken() == Kind.LessThanLessThanToken, "less-than-less-than token");
        Require(rescanParser.ReScanLessThanToken() == Kind.LessThanToken, "less-than rescan");
        Require(rescanParser.NextToken() == Kind.LessThanToken, "second less-than token");
        Require(rescanParser.NextToken() == Kind.GreaterThanToken, "greater-than token");
        Require(
            rescanParser.ReScanGreaterThanToken() == Kind.GreaterThanGreaterThanEqualsToken,
            "greater-than rescan");
    }

    private static async Task VerifyUpstreamParserNodesAsync(string internalDirectory)
    {
        const string source =
            "const alpha = 0x1_f;\n"
            + "const beta = \"hi\";\n"
            + "const gamma = 'yo';\n"
            + "const delta = 1_000n;\n"
            + "const epsilon = `tmpl`;\n"
            + "const zeta = true;\n"
            + "const eta = false;\n"
            + "const theta = null;\n"
            + "const café = \"😀\";\n"
            + "const follow = alpha;\n";

        string json = await RunUpstreamParserOracleAsync(internalDirectory, source);
        int[] targetKinds =
        [
            (short)Kind.Identifier,
            (short)Kind.StringLiteral,
            (short)Kind.NumericLiteral,
            (short)Kind.BigIntLiteral,
            (short)Kind.NoSubstitutionTemplateLiteral,
            (short)Kind.TrueKeyword,
            (short)Kind.FalseKeyword,
            (short)Kind.NullKeyword,
        ];

        var expected = new List<AstOracleNode>();
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            foreach (JsonElement element in document.RootElement.EnumerateArray())
            {
                int kind = element.GetProperty("kind").GetInt32();
                if (!targetKinds.Contains(kind))
                {
                    continue;
                }

                expected.Add(ReadOracleNode(element));
            }
        }

        Require(expected.Count == 20, $"Expected 20 comparable Go parser leaf nodes, found {expected.Count}.");

        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        var actual = new List<AstOracleNode>();
        while (parser.Token != Kind.EndOfFile)
        {
            switch (parser.Token)
            {
                case Kind.Identifier:
                    actual.Add(ToOracleNode(parser.ParseIdentifier()));
                    break;
                case Kind.StringLiteral:
                case Kind.NumericLiteral:
                case Kind.BigIntLiteral:
                case Kind.RegularExpressionLiteral:
                case Kind.NoSubstitutionTemplateLiteral:
                    actual.Add(ToOracleNode(parser.ParseLiteralExpression()));
                    break;
                case Kind.TrueKeyword:
                case Kind.FalseKeyword:
                case Kind.NullKeyword:
                    actual.Add(ToOracleNode(parser.ParseKeywordExpression()));
                    break;
                default:
                    parser.NextToken();
                    break;
            }
        }

        Require(
            actual.Count == expected.Count,
            $"Go oracle returned {expected.Count} parser leaf nodes, but C# produced {actual.Count}.");
        for (int index = 0; index < expected.Count; index++)
        {
            AstOracleNode left = expected[index];
            AstOracleNode right = actual[index];
            Require(
                left == right,
                $"Parser node {index} differs from Go oracle: Go={left}, C#={right}.");
        }
    }

    private static async Task VerifyUpstreamExpressionNodesAsync(string internalDirectory)
    {
        string source = string.Join("\n", ExpressionOracleLines) + "\n";
        string json = await RunUpstreamParserOracleAsync(internalDirectory, source);
        var expected = new List<AstOracleNode>();
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            foreach (JsonElement element in document.RootElement.EnumerateArray())
            {
                int kind = element.GetProperty("kind").GetInt32();
                int depth = element.GetProperty("depth").GetInt32();
                if (depth == 0 && kind == (short)Kind.SourceFile
                    || depth == 1 && kind is (short)Kind.ExpressionStatement or (short)Kind.EndOfFile)
                {
                    continue;
                }

                expected.Add(ReadOracleNode(element));
            }
        }

        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        var actual = new List<AstOracleNode>();
        int expressionCount = 0;
        while (parser.Token != Kind.EndOfFile)
        {
            Node expression = parser.ParseExpressionAllowInWithPrimaryDependencies();
            AppendOracleNodes(expression, actual);
            Require(
                parser.Token == Kind.SemicolonToken,
                $"Expression oracle line {expressionCount} did not stop at a semicolon: token={parser.Token}, value='{parser.Scanner.TokenValue()}'.");
            parser.NextToken();
            expressionCount++;
        }

        Require(
            expressionCount == ExpressionOracleLines.Length,
            $"Parsed {expressionCount} oracle expressions, expected {ExpressionOracleLines.Length}.");
        int comparableCount = Math.Min(expected.Count, actual.Count);
        for (int index = 0; index < comparableCount; index++)
        {
            AstOracleNode left = expected[index];
            AstOracleNode right = actual[index];
            Require(
                left == right,
                $"Expression AST node {index} differs from Go oracle: Go={left}, C#={right}.");
        }

        Require(
            actual.Count == expected.Count,
            $"Go expression oracle returned {expected.Count} AST nodes, but C# produced {actual.Count}.");
    }

    private static void AppendOracleNodes(Node node, List<AstOracleNode> nodes)
    {
        nodes.Add(ToOracleNode(node));
        node.ForEachChild(child =>
        {
            AppendOracleNodes(child, nodes);
            return false;
        });
    }

    private static void VerifyPrimaryExpressions()
    {
        var slashParser = new Parser();
        slashParser.InitializeState("/ab+c/gi", ScriptKind.TS);
        Require(slashParser.NextToken() == Kind.SlashToken, "slash rescan initial token");
        Require(
            slashParser.ReScanSlashToken() == Kind.RegularExpressionLiteral,
            "slash rescan regular-expression token");
        Node regex = slashParser.ParseLiteralExpression();
        Require(
            regex.Kind == Kind.RegularExpressionLiteral
                && regex is RegularExpressionLiteral { Text: "/ab+c/gi" }
                && regex.Loc == new TextRange(0, 8),
            "regular-expression literal node");

        var asyncParser = new Parser();
        asyncParser.InitializeState("async\nfunction", ScriptKind.TS);
        Require(asyncParser.NextToken() == Kind.AsyncKeyword, "async identifier token");
        Node asyncIdentifier = asyncParser.ParsePrimaryExpression();
        Require(
            asyncIdentifier is Identifier { Text: "async" },
            "async followed by a line break must be parsed as an identifier");
        Require(
            asyncParser.Token == Kind.FunctionKeyword && asyncParser.Scanner.TokenStart() == 6,
            "async negative lookahead must restore scanner position");

        var superParser = new Parser();
        superParser.InitializeState("super", ScriptKind.TS);
        Require(superParser.NextToken() == Kind.SuperKeyword, "super primary token");
        Node superPrimary = superParser.ParsePrimaryExpression();
        Require(
            superPrimary.Kind == Kind.SuperKeyword && superPrimary.Loc == new TextRange(0, 5),
            "primary super keyword expression");

        var invalidSuperParser = new Parser();
        invalidSuperParser.InitializeState("super", ScriptKind.TS);
        invalidSuperParser.NextToken();
        RequireNotSupported(
            () => { _ = invalidSuperParser.ParseUnaryExpressionOrHigher(); },
            "TS1034",
            "bare super through left-hand-side parsing");

        var awaitIdentifierParser = new Parser();
        awaitIdentifierParser.InitializeState("await", ScriptKind.TS);
        Require(awaitIdentifierParser.NextToken() == Kind.AwaitKeyword, "await identifier token");
        Node awaitIdentifier = awaitIdentifierParser.ParseUnaryExpressionOrHigher();
        Require(
            awaitIdentifier is Identifier { Text: "await" },
            "await outside an await context and without a same-line operand is an identifier");

        var awaitContextParser = new Parser();
        awaitContextParser.InitializeState("await\nvalue", ScriptKind.TS);
        awaitContextParser.ContextFlags |= NodeFlags.AwaitContext;
        awaitContextParser.NextToken();
        Node awaited = awaitContextParser.ParseUnaryExpressionOrHigher();
        Require(
            awaited is AwaitExpression
            {
                Expression: Identifier { Text: "value" }
            }
                && (awaited.Flags & NodeFlags.AwaitContext) != 0
                && awaited.Loc == new TextRange(0, 11),
            "await expression in await context");

        var postfixLineBreakParser = new Parser();
        postfixLineBreakParser.InitializeState("value\n++", ScriptKind.TS);
        Require(postfixLineBreakParser.NextToken() == Kind.Identifier, "postfix line-break token");
        Node valueBeforePostfix = postfixLineBreakParser.ParseUnaryExpressionOrHigher();
        Require(
            valueBeforePostfix is Identifier { Text: "value" }
                && postfixLineBreakParser.Token == Kind.PlusPlusToken
                && postfixLineBreakParser.HasPrecedingLineBreak()
                && valueBeforePostfix.Loc == new TextRange(0, 5),
            "postfix increment across a line break must remain a separate token");

        var postfixParser = new Parser();
        postfixParser.InitializeState("x++", ScriptKind.TS);
        postfixParser.NextToken();
        Node postfix = postfixParser.ParseUnaryExpressionOrHigher();
        Require(
            postfix is PostfixUnaryExpression
            {
                Operator: Kind.PlusPlusToken,
                Operand: Identifier { Text: "x" } operand
            } postfixExpression
                && postfixExpression.Loc == new TextRange(0, 3)
                && ReferenceEquals(operand.Parent, postfixExpression),
            "postfix update expression identity and parent");

        var prefixParser = new Parser();
        prefixParser.InitializeState("++x", ScriptKind.TS);
        prefixParser.NextToken();
        Node prefix = prefixParser.ParseUnaryExpressionOrHigher();
        Require(
            prefix is PrefixUnaryExpression
            {
                Operator: Kind.PlusPlusToken,
                Operand: Identifier { Text: "x" } prefixOperand
            } prefixExpression
                && prefixExpression.Loc == new TextRange(0, 3)
                && ReferenceEquals(prefixOperand.Parent, prefixExpression),
            "prefix update expression identity and parent");

        var optionalChainParser = new Parser();
        optionalChainParser.InitializeState("a?.b!.c", ScriptKind.TS);
        optionalChainParser.NextToken();
        Node chain = optionalChainParser.ParseUnaryExpressionOrHigher();
        Require(
            chain is PropertyAccessExpression
            {
                Expression: NonNullExpression
                {
                    Expression: PropertyAccessExpression optionalAccess
                } nonNullExpression,
                Name: Identifier { Text: "c" } outerName
            } outerAccess
                && (outerAccess.Flags & NodeFlags.OptionalChain) != 0
                && (nonNullExpression.Flags & NodeFlags.OptionalChain) != 0
                && (optionalAccess.Flags & NodeFlags.OptionalChain) != 0
                && ReferenceEquals(nonNullExpression.Parent, outerAccess)
                && ReferenceEquals(outerName.Parent, outerAccess)
                && ReferenceEquals(optionalAccess.Expression?.Parent, optionalAccess),
            "optional-chain propagation through non-null wrappers and parent identity");

        var importMetaParser = new Parser();
        importMetaParser.InitializeState("import.meta", ScriptKind.TS);
        Require(importMetaParser.NextToken() == Kind.ImportKeyword, "import meta keyword token");
        Node importMeta = importMetaParser.ParseLeftHandSideExpressionOrHigher();
        Require(
            importMeta is MetaProperty
            {
                KeywordToken: Kind.ImportKeyword,
                Name: Identifier { Text: "meta" }
            }
                && (importMetaParser.SourceFlags & NodeFlags.PossiblyContainsImportMeta) != 0
                && (importMetaParser.SourceFlags & NodeFlags.PossiblyContainsDynamicImport) == 0,
            "import.meta node and source flags");

        var importSourceParser = new Parser();
        importSourceParser.InitializeState("import.source", ScriptKind.TS);
        importSourceParser.NextToken();
        Node importSource = importSourceParser.ParseLeftHandSideExpressionOrHigher();
        Require(
            importSource is MetaProperty
            {
                KeywordToken: Kind.ImportKeyword,
                Name: Identifier { Text: "source" }
            }
                && (importSourceParser.SourceFlags
                    & (NodeFlags.PossiblyContainsImportMeta | NodeFlags.PossiblyContainsDynamicImport)) == 0,
            "import.source meta-property and source-flag behavior");

        var importSourceCallParser = new Parser();
        importSourceCallParser.InitializeState("import.source('x')", ScriptKind.TS);
        importSourceCallParser.NextToken();
        Node importSourceCall = importSourceCallParser.ParseLeftHandSideExpressionOrHigher();
        Require(
            importSourceCall is CallExpression
            {
                Expression: MetaProperty
                {
                    KeywordToken: Kind.ImportKeyword,
                    Name: Identifier { Text: "source" }
                },
                Arguments.Nodes: [StringLiteral { Text: "x" }]
            }
                && importSourceCallParser.Token == Kind.EndOfFile,
            "import.source call with parsed argument list");
        Require(
            (importSourceCallParser.SourceFlags & NodeFlags.PossiblyContainsDynamicImport) != 0,
            "import.source call must set PossiblyContainsDynamicImport before argument parsing");

        var jsdocParenthesizedParser = new Parser();
        jsdocParenthesizedParser.InitializeState("/** doc */ (a)", ScriptKind.TS);
        jsdocParenthesizedParser.NextToken();
        Node jsdocParenthesized = jsdocParenthesizedParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(
            jsdocParenthesized.Kind == Kind.ParenthesizedExpression
                && (jsdocParenthesized.Flags & NodeFlags.HasJSDoc) != 0
                && (jsdocParenthesized.Flags & NodeFlags.PossiblyContainsDeprecatedTag) == 0,
            "parenthesized expression lazy JSDoc metadata");

        var newMetaParser = new Parser();
        newMetaParser.InitializeState("new.target", ScriptKind.TS);
        Require(newMetaParser.NextToken() == Kind.NewKeyword, "new target keyword token");
        Node newMeta = newMetaParser.ParseUnaryExpressionOrHigher();
        Require(
            newMeta is MetaProperty
            {
                KeywordToken: Kind.NewKeyword,
                Name: Identifier { Text: "target" }
            },
            "new.target meta-property");

        var jsCompareParser = new Parser();
        jsCompareParser.InitializeState("a < b", ScriptKind.JS);
        jsCompareParser.NextToken();
        Node jsLeft = jsCompareParser.ParseUnaryExpressionOrHigher();
        Require(
            jsLeft is Identifier { Text: "a" } && jsCompareParser.Token == Kind.LessThanToken,
            "JavaScript member-rest parsing must not speculate on type arguments");

        NotSupportedException exponentiation = RequireNotSupported(
            () =>
            {
                var parser = new Parser();
                parser.InitializeState("-a ** b", ScriptKind.TS);
                parser.NextToken();
                _ = parser.ParseUnaryExpressionOrHigher();
            },
            "TS17006",
            "unary expression on exponentiation left") ;
        Require(
            exponentiation.Message.Contains("UTF-8 bytes 0..2", StringComparison.Ordinal),
            $"exponentiation diagnostic must trim trivia and use UTF-8 offsets: {exponentiation.Message}");

        NotSupportedException unicodeExponentiation = RequireNotSupported(
            () =>
            {
                var parser = new Parser();
                parser.InitializeState("/*é*/ -a ** b", ScriptKind.TS);
                parser.NextToken();
                _ = parser.ParseUnaryExpressionOrHigher();
            },
            "TS17006",
            "unicode-trivia exponentiation diagnostic");
        Require(
            unicodeExponentiation.Message.Contains("UTF-8 bytes 7..9", StringComparison.Ordinal),
            $"exponentiation diagnostic must include UTF-8 trivia width: {unicodeExponentiation.Message}");

        NotSupportedException unicodeNewChain = RequireNotSupported(
            () =>
            {
                var parser = new Parser();
                parser.InitializeState("new café?.bar", ScriptKind.TS);
                parser.NextToken();
                _ = parser.ParseUnaryExpressionOrHigher();
            },
            "TS1209",
            "unicode new optional-chain diagnostic");
        Require(
            unicodeNewChain.Message.Contains("'café()'", StringComparison.Ordinal),
            $"new optional-chain diagnostic must slice UTF-8 source text: {unicodeNewChain.Message}");

        (ScriptKind Kind, string Source, string Expected, string Context)[] unsupportedCases =
        [
            (ScriptKind.TS, "{}", "Object literal", "object literal"),
            (ScriptKind.TS, "function f() {}", "Function expression", "function expression"),
            (ScriptKind.TS, "class C {}", "Class expression", "class expression"),
            (ScriptKind.TS, "@dec x", "Decorated expression", "decorated expression"),
            (ScriptKind.TS, "async function f() {}", "Async function expression", "async function expression"),
            (ScriptKind.TSX, "<div />", "JSX", "JSX element"),
            (ScriptKind.TSX, "<T>x", "JSX", "JSX from less-than unary"),
            (ScriptKind.TS, "new Foo?.bar", "TS1209", "new optional-chain diagnostic"),
            (ScriptKind.TS, "super<T>()", "TS2754", "super type arguments"),
            (ScriptKind.TS, "import.sour\\u0063e", "TS1260", "escaped import phase meta-property"),
            (ScriptKind.JS, "a!", "TS8013", "non-null assertion in JavaScript"),
            (ScriptKind.JS, "a + b", "CheckCommonJSModuleIndicator", "JavaScript binary expression without CommonJS integration"),
            (ScriptKind.TS, "a?.#p", "TS18030", "optional chain with private identifier"),
            (ScriptKind.TS, "a?.", "TS1003", "question-dot without continuation"),
            (ScriptKind.TS, "a[]", "TS1011", "empty element access"),
            (ScriptKind.TS, "alpha(,beta)", "TS1135", "omitted call argument"),
            (ScriptKind.TS, "a.\nb c", "TS1003", "property name line-break ambiguity"),
            (ScriptKind.TS, "(a", "TS1005", "missing closing parenthesis"),
            (ScriptKind.TS, string.Empty, "TS1109", "missing primary expression"),
            (ScriptKind.TS, "<T>(alpha) => alpha", "Generic arrow function", "generic arrow type parameters"),
            (ScriptKind.TS, "alpha = <T>beta", "TS1005", "type assertion in recursive assignment"),
            (ScriptKind.TS, "(alpha) => <T>alpha", "TS1005", "type assertion in arrow body"),
        ];
        foreach ((ScriptKind kind, string source, string expected, string context) in unsupportedCases)
        {
            var parser = new Parser();
            parser.InitializeState(source, kind);
            parser.NextToken();
            RequireNotSupported(
                () => { _ = parser.ParseExpressionAllowInWithPrimaryDependencies(); },
                expected,
                context);
        }
    }

    private static void VerifyArrowBlockBodies()
    {
        var singleLineParser = new Parser();
        singleLineParser.InitializeState("(alpha) => { alpha; }", ScriptKind.TS);
        Require(singleLineParser.NextToken() == Kind.OpenParenToken, "arrow block body opening token");
        Node singleLineNode = singleLineParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(singleLineParser.Token == Kind.EndOfFile, "arrow block body consumes the complete input");
        Require(singleLineNode is ArrowFunction, "arrow block body creates ArrowFunction");
        var singleLineArrow = (ArrowFunction)singleLineNode;
        Require(
            singleLineArrow.Body is Block
            {
                Statements.Nodes: [ExpressionStatement { Expression: Identifier { Text: "alpha" } identifier } statement]
            } singleLineBlock
                && !singleLineBlock.MultiLine
                && singleLineArrow.Loc == new TextRange(0, 21)
                && singleLineArrow.EqualsGreaterThanToken is { Kind: Kind.EqualsGreaterThanToken } arrowToken
                && arrowToken.End() == 10
                && singleLineBlock.End() == singleLineArrow.End()
                && ReferenceEquals(singleLineBlock.Parent, singleLineArrow)
                && ReferenceEquals(statement.Parent, singleLineBlock)
                && ReferenceEquals(identifier.Parent, statement),
            "single-line arrow block body AST, ranges, and parent identity");

        const string multiLineSource = "(alpha): T => {\n  alpha;\n  alpha + beta;\n}";
        var multiLineParser = new Parser();
        multiLineParser.InitializeState(multiLineSource, ScriptKind.TS);
        Require(multiLineParser.NextToken() == Kind.OpenParenToken, "multiline arrow block opening token");
        Node multiLineNode = multiLineParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(multiLineParser.Token == Kind.EndOfFile, "multiline arrow block consumes the complete input");
        Require(multiLineNode is ArrowFunction, "multiline arrow block creates ArrowFunction");
        var multiLineArrow = (ArrowFunction)multiLineNode;
        Require(
            multiLineArrow.Body is Block
            {
                MultiLine: true,
                Statements.Nodes: [ExpressionStatement, ExpressionStatement]
            } multiLineBlock
                && multiLineArrow.Loc == new TextRange(0, Encoding.UTF8.GetByteCount(multiLineSource))
                && multiLineBlock.End() == multiLineArrow.End()
                && ReferenceEquals(multiLineBlock.Parent, multiLineArrow),
            "multiline arrow block body AST, range, and multiline flag");

        var asyncParser = new Parser();
        asyncParser.InitializeState("async (alpha) => { alpha; }", ScriptKind.TS);
        Require(asyncParser.NextToken() == Kind.AsyncKeyword, "async arrow block opening token");
        Node asyncNode = asyncParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(asyncParser.Token == Kind.EndOfFile, "async arrow block consumes the complete input");
        Require(
            asyncNode is ArrowFunction
            {
                Modifiers.Nodes: [{ Kind: Kind.AsyncKeyword }],
                Body: Block asyncBlock
            } asyncArrow
                && (asyncBlock.Flags & NodeFlags.AwaitContext) != 0
                && ReferenceEquals(asyncArrow.Body, asyncBlock)
                && ReferenceEquals(asyncBlock.Parent, asyncArrow),
            "async arrow block body AST and await-context flag");

        const string unicodeSource = "(café) => { 名; }";
        var unicodeParser = new Parser();
        unicodeParser.InitializeState(unicodeSource, ScriptKind.TS);
        Require(unicodeParser.NextToken() == Kind.OpenParenToken, "unicode arrow block opening token");
        Node unicodeNode = unicodeParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(unicodeParser.Token == Kind.EndOfFile, "unicode arrow block consumes the complete input");
        Require(
            unicodeNode is ArrowFunction
            {
                Body: Block
                {
                    Statements.Nodes: [ExpressionStatement { Expression: Identifier { Text: "名" } }]
                }
            } unicodeArrow
                && unicodeArrow.Loc == new TextRange(0, Encoding.UTF8.GetByteCount(unicodeSource)),
            "unicode arrow block body UTF-8 ranges");

        const string simpleSource = "alpha => { alpha; }";
        var simpleParser = new Parser();
        simpleParser.InitializeState(simpleSource, ScriptKind.TS);
        Require(simpleParser.NextToken() == Kind.Identifier, "simple arrow block opening token");
        Node simpleNode = simpleParser.ParseExpressionAllowInWithPrimaryDependencies();
        Require(simpleParser.Token == Kind.EndOfFile, "simple arrow block consumes the complete input");
        Require(
            simpleNode is ArrowFunction
            {
                Parameters.Nodes: [ParameterDeclaration],
                Body: Block
                {
                    Statements.Nodes: [ExpressionStatement { Expression: Identifier { Text: "alpha" } }]
                }
            } simpleArrow
                && simpleArrow.Loc == new TextRange(0, Encoding.UTF8.GetByteCount(simpleSource)),
            "unparenthesized arrow block body AST");
    }

    private static AstOracleNode ToOracleNode(Node node)
    {
        int operatorKind = 0;
        int keywordToken = 0;
        int tokenFlags = 0;
        int templateFlags = 0;
        string text = string.Empty;
        switch (node)
        {
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                text = privateIdentifier.Text;
                break;
            case MetaProperty metaProperty:
                keywordToken = (short)metaProperty.KeywordToken;
                if (metaProperty.Name is Identifier metaPropertyName)
                {
                    text = metaPropertyName.Text;
                }

                break;
            case PrefixUnaryExpression prefixUnaryExpression:
                operatorKind = (short)prefixUnaryExpression.Operator;
                break;
            case PostfixUnaryExpression postfixUnaryExpression:
                operatorKind = (short)postfixUnaryExpression.Operator;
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
                tokenFlags = (int)templateLiteral.TokenFlags;
                templateFlags = (int)templateLiteral.TemplateFlags;
                break;
            case TemplateHead templateHead:
                text = templateHead.Text;
                tokenFlags = (int)templateHead.TokenFlags;
                templateFlags = (int)templateHead.TemplateFlags;
                break;
            case TemplateMiddle templateMiddle:
                text = templateMiddle.Text;
                tokenFlags = (int)templateMiddle.TokenFlags;
                templateFlags = (int)templateMiddle.TemplateFlags;
                break;
            case TemplateTail templateTail:
                text = templateTail.Text;
                tokenFlags = (int)templateTail.TokenFlags;
                templateFlags = (int)templateTail.TemplateFlags;
                break;
        }

        return new AstOracleNode(
            (short)node.Kind,
            node.Pos(),
            node.End(),
            unchecked((int)node.Flags),
            operatorKind,
            keywordToken,
            tokenFlags,
            templateFlags,
            text);
    }

    private static AstOracleNode ReadOracleNode(JsonElement element)
    {
        return new AstOracleNode(
            element.GetProperty("kind").GetInt32(),
            element.GetProperty("pos").GetInt32(),
            element.GetProperty("end").GetInt32(),
            element.GetProperty("flags").GetInt32(),
            element.GetProperty("operatorKind").GetInt32(),
            element.GetProperty("keywordToken").GetInt32(),
            element.GetProperty("tokenFlags").GetInt32(),
            element.GetProperty("templateFlags").GetInt32(),
            element.GetProperty("text").GetString() ?? string.Empty);
    }

    private static async Task<string> RunUpstreamParserOracleAsync(string internalDirectory, string source)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "parser",
            "upstream-oracle",
            "main.go");
        if (!File.Exists(oracleMain))
        {
            throw new FileNotFoundException($"Upstream parser oracle source not found: {oracleMain}");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-upstream-parser-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/oracle/verify\n\n"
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
                throw new InvalidOperationException("Failed to start the upstream Go parser oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(source);
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go parser oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go parser oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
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

    private static void VerifyParsingContexts(string parserPath)
    {
        string source = File.ReadAllText(parserPath);
        int typeStart = source.IndexOf("type ParsingContext int", StringComparison.Ordinal);
        int constStart = source.IndexOf("const (", typeStart, StringComparison.Ordinal);
        int nextType = source.IndexOf("type ParsingContexts int", constStart, StringComparison.Ordinal);
        if (typeStart < 0 || constStart < 0 || nextType < 0)
        {
            throw new InvalidDataException("Could not locate the ParsingContext declaration in parser.go.");
        }

        string block = source[constStart..nextType];
        var names = new List<string>();
        foreach (string rawLine in block.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line == "const (" || line == ")" || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            int whitespace = line.IndexOfAny([' ', '\t']);
            if (whitespace <= 0)
            {
                throw new InvalidDataException($"Unexpected ParsingContext constant line: {line}");
            }

            names.Add(line[..whitespace]);
        }

        if (names.Count != ContextEntries.Length + 1 || names[^1] != "PCCount")
        {
            throw new InvalidDataException($"Expected {ContextEntries.Length + 1} ParsingContext declarations, found {names.Count}.");
        }

        if ((int)ParsingContexts.None != 0)
        {
            throw new InvalidDataException("ParsingContexts.None must be zero.");
        }

        for (int index = 0; index < ContextEntries.Length; index++)
        {
            (string goName, ParsingContext context, ParsingContexts flag) = ContextEntries[index];
            if (names[index] != goName)
            {
                throw new InvalidDataException(
                    $"ParsingContext order mismatch at {index}: upstream={names[index]}, C#={goName}.");
            }

            if ((int)context != index)
            {
                throw new InvalidDataException(
                    $"ParsingContext.{goName[2..]} has value {(int)context}; expected {index}.");
            }

            int flagValue = (int)flag;
            int expectedFlag = 1 << index;
            if (flagValue != expectedFlag)
            {
                throw new InvalidDataException(
                    $"ParsingContexts.{goName[2..]} has value 0x{flagValue:x}; expected 0x{expectedFlag:x}.");
            }
        }

        if ((int)ParsingContext.Count != ContextEntries.Length)
        {
            throw new InvalidDataException(
                $"ParsingContext.Count has value {(int)ParsingContext.Count}; expected {ContextEntries.Length}.");
        }

        int combined = (int)(ParsingContexts.SourceElements | ParsingContexts.JSDocComment);
        int expectedCombined = 1 | (1 << 25);
        if (combined != expectedCombined)
        {
            throw new InvalidDataException($"ParsingContexts bit composition failed: 0x{combined:x} != 0x{expectedCombined:x}.");
        }
    }

    private static string BuildCoreOracleSource(string coreDirectory)
    {
        string scriptKind = File.ReadAllText(Path.Combine(coreDirectory, "scriptkind.go"));
        string languageVariant = File.ReadAllText(Path.Combine(coreDirectory, "languagevariant.go"));
        const string packageDeclaration = "package core";
        int secondPackage = languageVariant.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (secondPackage < 0)
        {
            throw new InvalidDataException("languagevariant.go does not contain the core package declaration.");
        }

        return scriptKind + "\n" + languageVariant[(secondPackage + packageDeclaration.Length)..];
    }

    private static string BuildOracleSource(string astDirectory, string coreDirectory, string parserDirectory)
    {
        string parserSource = File.ReadAllText(Path.Combine(parserDirectory, "parser.go"));
        string utilitiesSource = File.ReadAllText(Path.Combine(parserDirectory, "utilities.go"));
        string kindSource = File.ReadAllText(Path.Combine(astDirectory, "kind_generated.go"));
        string astGeneratedSource = File.ReadAllText(Path.Combine(astDirectory, "ast_generated.go"));
        string nodeFlagsSource = File.ReadAllText(Path.Combine(astDirectory, "nodeflags.go"));

        const string packageDeclaration = "package ast";
        int kindPackageIndex = kindSource.IndexOf(packageDeclaration, StringComparison.Ordinal);
        int flagsPackageIndex = nodeFlagsSource.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (kindPackageIndex < 0 || flagsPackageIndex < 0)
        {
            throw new InvalidDataException("Could not find the ast package declaration in generated AST sources.");
        }

        kindSource = kindSource[..kindPackageIndex]
            + "package main\n\nimport (\n\t\"fmt\"\n\t\"parseroracle/core\"\n)"
            + kindSource[(kindPackageIndex + packageDeclaration.Length)..];
        nodeFlagsSource = nodeFlagsSource[(flagsPackageIndex + packageDeclaration.Length)..];

        var builder = new StringBuilder();
        builder.Append(kindSource);
        builder.AppendLine();
        builder.AppendLine("const (");
        builder.AppendLine("\tkindFlowSwitchClauseData Kind = KindCount + 1 + iota");
        builder.AppendLine("\tkindFlowReduceLabelData");
        builder.AppendLine(")");
        builder.AppendLine();
        builder.AppendLine(nodeFlagsSource);
        builder.AppendLine();
        builder.AppendLine("type ParsingContext int");
        builder.AppendLine("type ParsingContexts int");
        builder.AppendLine();
        builder.AppendLine("type Parser struct {");
        builder.AppendLine("\tscriptKind core.ScriptKind");
        builder.AppendLine("\tlanguageVariant core.LanguageVariant");
        builder.AppendLine("\ttoken Kind");
        builder.AppendLine("\tcontextFlags NodeFlags");
        builder.AppendLine("\tparsingContexts ParsingContexts");
        builder.AppendLine("}");
        builder.AppendLine();

        foreach (string functionName in new[]
        {
            "getLanguageVariant",
            "tokenIsIdentifierOrKeyword",
            "tokenIsIdentifierOrKeywordOrGreaterThan",
            "isKeywordOrPunctuation",
            "isJSDocLikeText",
        })
        {
            builder.AppendLine(StripAstQualifier(ExtractFunction(utilitiesSource, functionName)));
            builder.AppendLine();
        }
        foreach (string methodName in new[]
        {
            "isJavaScript",
            "tokenAfterImportDefinitelyProducesImportDeclaration",
            "tokenAfterImportedIdentifierAllowsImportEqualsDeclaration",
            "canParseModuleExportName",
            "isParameterNameStart",
            "canFollowExportModifier",
            "canFollowModifier",
            "canFollowGetOrSetKeyword",
            "isUpdateExpression",
            "isTemplateStartOfTaggedTemplate",
            "isLiteralPropertyName",
            "isBindingIdentifierOrPrivateIdentifierOrPattern",
            "isIdentifier",
            "isBindingIdentifier",
            "isImportAttributeName",
            "isHeritageClause",
            "setContextFlags",
            "inYieldContext",
            "inDisallowInContext",
            "inDisallowConditionalTypesContext",
            "inDecoratorContext",
            "inAwaitContext",
        })
        {
            builder.AppendLine(StripAstQualifier(ExtractMethod(parserSource, methodName)));
            builder.AppendLine();
        }

        // Go does not permit type parameters on methods, so the temporary oracle uses the same
        // method body specialized to the NodeFlags return type used by this verification.
        string doInContext = StripAstQualifier(ExtractMethod(parserSource, "doInContext"));
        doInContext = doInContext.Replace(
            "func (p *Parser) doInContext[T any](",
            "func (p *Parser) doInContextOracle(",
            StringComparison.Ordinal);
        doInContext = doInContext.Replace(
            "func(p *Parser) T) T",
            "func(p *Parser) NodeFlags) NodeFlags",
            StringComparison.Ordinal);
        builder.AppendLine(doInContext);
        builder.AppendLine();

        foreach (string functionName in new[]
        {
            "isTypeHeritageClause",
            "isContextualTypePrefixKeyword",
            "isReservedWord",
        })
        {
            builder.AppendLine(StripAstQualifier(ExtractFunction(parserSource, functionName)));
            builder.AppendLine();
        }

        foreach (string functionName in new[] { "IsKeywordKind", "IsPunctuationKind" })
        {
            builder.AppendLine(StripAstQualifier(ExtractFunction(astGeneratedSource, functionName)));
            builder.AppendLine();
        }

        builder.AppendLine("func main() {");
        builder.AppendLine("\tvar p Parser");
        builder.AppendLine("\tidContexts := []NodeFlags{NodeFlagsNone, NodeFlagsYieldContext, NodeFlagsAwaitContext, NodeFlagsYieldContext | NodeFlagsAwaitContext}");
        builder.AppendLine("\tlanguages := []core.LanguageVariant{core.LanguageVariantStandard, core.LanguageVariantJSX}");
        builder.AppendLine("\tfor i := -32768; i <= 32767; i++ {");
        builder.AppendLine("\t\tkind := Kind(i)");
        builder.AppendLine("\t\tp.token = kind");
        builder.AppendLine("\t\tvar bits uint64");
        builder.AppendLine("\t\tif isTypeHeritageClause(false, kind) { bits |= 1 << 0 }");
        builder.AppendLine("\t\tif isTypeHeritageClause(true, kind) { bits |= 1 << 1 }");
        builder.AppendLine("\t\tif isContextualTypePrefixKeyword(kind) { bits |= 1 << 2 }");
        builder.AppendLine("\t\tif isReservedWord(kind) { bits |= 1 << 3 }");
        builder.AppendLine("\t\tif p.isBindingIdentifier() { bits |= 1 << 4 }");
        builder.AppendLine("\t\tif p.isImportAttributeName() { bits |= 1 << 5 }");
        builder.AppendLine("\t\tif p.isLiteralPropertyName() { bits |= 1 << 6 }");
        builder.AppendLine("\t\tif p.isBindingIdentifierOrPrivateIdentifierOrPattern() { bits |= 1 << 7 }");
        builder.AppendLine("\t\tif p.isParameterNameStart() { bits |= 1 << 8 }");
        builder.AppendLine("\t\tif p.isHeritageClause() { bits |= 1 << 9 }");
        builder.AppendLine("\t\tif p.isTemplateStartOfTaggedTemplate() { bits |= 1 << 10 }");
        builder.AppendLine("\t\tif p.canFollowExportModifier() { bits |= 1 << 11 }");
        builder.AppendLine("\t\tif p.canFollowModifier() { bits |= 1 << 12 }");
        builder.AppendLine("\t\tif p.canFollowGetOrSetKeyword() { bits |= 1 << 13 }");
        builder.AppendLine("\t\tif p.tokenAfterImportDefinitelyProducesImportDeclaration() { bits |= 1 << 20 }");
        builder.AppendLine("\t\tif p.tokenAfterImportedIdentifierAllowsImportEqualsDeclaration() { bits |= 1 << 21 }");
        builder.AppendLine("\t\tif p.canParseModuleExportName() { bits |= 1 << 22 }");
        builder.AppendLine("\t\tif tokenIsIdentifierOrKeyword(kind) { bits |= 1 << 23 }");
        builder.AppendLine("\t\tif tokenIsIdentifierOrKeywordOrGreaterThan(kind) { bits |= 1 << 24 }");
        builder.AppendLine("\t\tif isKeywordOrPunctuation(kind) { bits |= 1 << 25 }");
        builder.AppendLine("\t\tfor contextIndex, flags := range idContexts {");
        builder.AppendLine("\t\t\tp.contextFlags = flags");
        builder.AppendLine("\t\t\tif p.isIdentifier() { bits |= uint64(1) << (14 + contextIndex) }");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tfor languageIndex, language := range languages {");
        builder.AppendLine("\t\t\tp.languageVariant = language");
        builder.AppendLine("\t\t\tif p.isUpdateExpression() { bits |= uint64(1) << (18 + languageIndex) }");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\tp.contextFlags = NodeFlagsNone");
        builder.AppendLine("\t\tp.languageVariant = core.LanguageVariantStandard");
        builder.AppendLine("\t\tfmt.Printf(\"%016x\\n\", bits)");
        builder.AppendLine("\t}");
        builder.AppendLine();
        builder.AppendLine("\tscriptKinds := []core.ScriptKind{-1, 0, 1, 2, 3, 4, 5, 6, 7, 100}");
        builder.AppendLine("\tfor _, scriptKind := range scriptKinds {");
        builder.AppendLine("\t\tp.scriptKind = scriptKind");
        builder.AppendLine("\t\tfmt.Printf(\"S:%d:%t:%d\\n\", scriptKind, p.isJavaScript(), int(getLanguageVariant(scriptKind)))");
        builder.AppendLine("\t}");
        builder.AppendLine();
        builder.AppendLine("\tcontextFlagBits := []NodeFlags{");
        builder.AppendLine("\t\tNodeFlagsDisallowInContext,");
        builder.AppendLine("\t\tNodeFlagsYieldContext,");
        builder.AppendLine("\t\tNodeFlagsDecoratorContext,");
        builder.AppendLine("\t\tNodeFlagsAwaitContext,");
        builder.AppendLine("\t\tNodeFlagsDisallowConditionalTypesContext,");
        builder.AppendLine("\t}");
        builder.AppendLine("\trelevantFlags := NodeFlagsDisallowInContext | NodeFlagsYieldContext | NodeFlagsDecoratorContext | NodeFlagsAwaitContext | NodeFlagsDisallowConditionalTypesContext");
        builder.AppendLine("\tfor mask := 0; mask < 32; mask++ {");
        builder.AppendLine("\t\tvar initial NodeFlags");
        builder.AppendLine("\t\tfor bit, flag := range contextFlagBits { if mask&(1<<bit) != 0 { initial |= flag } }");
        builder.AppendLine("\t\tp.contextFlags = initial");
        builder.AppendLine("\t\tvar boolBits uint64");
        builder.AppendLine("\t\tif p.inYieldContext() { boolBits |= 1 << 0 }");
        builder.AppendLine("\t\tif p.inDisallowInContext() { boolBits |= 1 << 1 }");
        builder.AppendLine("\t\tif p.inDisallowConditionalTypesContext() { boolBits |= 1 << 2 }");
        builder.AppendLine("\t\tif p.inDecoratorContext() { boolBits |= 1 << 3 }");
        builder.AppendLine("\t\tif p.inAwaitContext() { boolBits |= 1 << 4 }");
        builder.AppendLine("\t\tp.contextFlags = NodeFlagsNone");
        builder.AppendLine("\t\tfor _, flag := range contextFlagBits { p.setContextFlags(flag, true) }");
        builder.AppendLine("\t\tafterSet := p.contextFlags & relevantFlags");
        builder.AppendLine("\t\tp.contextFlags = relevantFlags");
        builder.AppendLine("\t\tfor _, flag := range contextFlagBits { p.setContextFlags(flag, false) }");
        builder.AppendLine("\t\tafterClear := p.contextFlags & relevantFlags");
        builder.AppendLine("\t\tp.contextFlags = initial");
        builder.AppendLine("\t\ttarget := initial&NodeFlagsYieldContext == 0");
        builder.AppendLine("\t\tinside := p.doInContextOracle(NodeFlagsYieldContext, target, func(p *Parser) NodeFlags { return p.contextFlags & relevantFlags })");
        builder.AppendLine("\t\tpost := p.contextFlags & relevantFlags");
        builder.AppendLine("\t\tfmt.Printf(\"M:%02x:%02x:%02x:%02x:%02x:%02x\\n\", mask, boolBits, uint64(afterSet), uint64(afterClear), uint64(inside), uint64(post))");
        builder.AppendLine("\t}");
        builder.AppendLine();
        builder.AppendLine("\tjsdocLikeCases := []string{");
        foreach (string text in JSDocLikeCases)
        {
            builder.Append("\t\t");
            builder.Append(ToGoByteStringLiteral(text));
            builder.AppendLine(",");
        }

        builder.AppendLine("\t}");
        builder.AppendLine("\tfor index, text := range jsdocLikeCases {");
        builder.AppendLine("\t\tfmt.Printf(\"J:%d:%t\\n\", index, isJSDocLikeText(text))");
        builder.AppendLine("\t}");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string StripAstQualifier(string source)
    {
        return source.Replace("ast.", string.Empty, StringComparison.Ordinal);
    }

    private static string ExtractMethod(string source, string methodName)
    {
        string marker = "func (p *Parser) " + methodName;
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream parser method '{methodName}' was not found.");
            }

            int nextIndex = start + marker.Length;
            if ((start == 0 || source[start - 1] == '\n')
                && nextIndex < source.Length
                && (source[nextIndex] == '(' || source[nextIndex] == '['))
            {
                int openBrace = source.IndexOf('{', nextIndex);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream parser method '{methodName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = nextIndex;
        }
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while extracting a function.");
                }

                continue;
            }

            if (current == '{')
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
        }

        throw new InvalidDataException("Unterminated Go function body.");
    }

    private static async Task<string> RunGoOracleAsync(string temporaryDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
        startInfo.Environment["GOMODCACHE"] = Path.Combine(temporaryDirectory, "gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = "local";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle did not finish within 60 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
        }

        return stdout;
    }

    private static void VerifyOracleOutput(string goOutput)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int expectedLineCount = 65536 + ScriptKindValues.Length + 32 + JSDocLikeCases.Length;
        if (lines.Length != expectedLineCount)
        {
            throw new InvalidDataException($"Go oracle returned {lines.Length} lines; expected {expectedLineCount}.");
        }

        for (int offset = 0; offset < 65536; offset++)
        {
            int rawValue = short.MinValue + offset;
            var token = (Kind)(short)rawValue;
            ulong actual = ComputeTokenMask(token);
            ulong expected = ulong.Parse(lines[offset], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (actual != expected)
            {
                ulong difference = actual ^ expected;
                var names = new List<string>();
                for (int bit = 0; bit < TokenCheckNames.Length; bit++)
                {
                    if ((difference & (1UL << bit)) != 0)
                    {
                        names.Add(TokenCheckNames[bit]);
                    }
                }

                throw new InvalidDataException(
                    $"Parser decision mismatch at Kind({rawValue}): {string.Join(", ", names)} (oracle={expected:x}, actual={actual:x}).");
            }
        }

        int lineIndex = 65536;
        for (int index = 0; index < ScriptKindValues.Length; index++, lineIndex++)
        {
            string[] parts = lines[lineIndex].Split(':');
            if (parts.Length != 4 || parts[0] != "S"
                || int.Parse(parts[1], CultureInfo.InvariantCulture) != ScriptKindValues[index])
            {
                throw new InvalidDataException($"Unexpected script-kind oracle line: {lines[lineIndex]}");
            }

            bool expected = parts[2] == "true";
            var scriptKind = (ScriptKind)ScriptKindValues[index];
            var parser = new Parser { ScriptKind = scriptKind };
            bool actual = parser.IsJavaScript();
            if (actual != expected)
            {
                throw new InvalidDataException(
                    $"IsJavaScript mismatch for ScriptKind({ScriptKindValues[index]}): oracle={expected}, actual={actual}.");
            }

            int expectedVariant = int.Parse(parts[3], CultureInfo.InvariantCulture);
            int actualVariant = (int)ParserUtilities.GetLanguageVariant(scriptKind);
            if (actualVariant != expectedVariant)
            {
                throw new InvalidDataException(
                    $"GetLanguageVariant mismatch for ScriptKind({ScriptKindValues[index]}): oracle={expectedVariant}, actual={actualVariant}.");
            }
        }

        NodeFlags[] contextFlagBits =
        [
            NodeFlags.DisallowInContext,
            NodeFlags.YieldContext,
            NodeFlags.DecoratorContext,
            NodeFlags.AwaitContext,
            NodeFlags.DisallowConditionalTypesContext,
        ];
        NodeFlags relevantFlags = NodeFlags.DisallowInContext
            | NodeFlags.YieldContext
            | NodeFlags.DecoratorContext
            | NodeFlags.AwaitContext
            | NodeFlags.DisallowConditionalTypesContext;

        for (int mask = 0; mask < 32; mask++, lineIndex++)
        {
            string[] parts = lines[lineIndex].Split(':');
            if (parts.Length != 7 || parts[0] != "M"
                || int.Parse(parts[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) != mask)
            {
                throw new InvalidDataException($"Unexpected context oracle line: {lines[lineIndex]}");
            }

            NodeFlags initial = NodeFlags.None;
            for (int bit = 0; bit < contextFlagBits.Length; bit++)
            {
                if ((mask & (1 << bit)) != 0)
                {
                    initial |= contextFlagBits[bit];
                }
            }

            var parser = new Parser { ContextFlags = initial };
            int actualBoolBits = 0;
            if (parser.InYieldContext()) actualBoolBits |= 1 << 0;
            if (parser.InDisallowInContext()) actualBoolBits |= 1 << 1;
            if (parser.InDisallowConditionalTypesContext()) actualBoolBits |= 1 << 2;
            if (parser.InDecoratorContext()) actualBoolBits |= 1 << 3;
            if (parser.InAwaitContext()) actualBoolBits |= 1 << 4;

            parser.ContextFlags = NodeFlags.None;
            foreach (NodeFlags flag in contextFlagBits)
            {
                parser.SetContextFlags(flag, true);
            }

            NodeFlags afterSet = parser.ContextFlags & relevantFlags;
            parser.ContextFlags = relevantFlags;
            foreach (NodeFlags flag in contextFlagBits)
            {
                parser.SetContextFlags(flag, false);
            }

            NodeFlags afterClear = parser.ContextFlags & relevantFlags;
            parser.ContextFlags = initial;
            bool target = (initial & NodeFlags.YieldContext) == NodeFlags.None;
            NodeFlags inside = parser.DoInContext(
                NodeFlags.YieldContext,
                target,
                current => current.ContextFlags & relevantFlags);
            NodeFlags post = parser.ContextFlags & relevantFlags;

            CompareHex(parts[2], actualBoolBits, $"context predicates for mask {mask}");
            CompareHex(parts[3], (long)afterSet, $"SetContextFlags(true) for mask {mask}");
            CompareHex(parts[4], (long)afterClear, $"SetContextFlags(false) for mask {mask}");
            CompareHex(parts[5], (long)inside, $"DoInContext result for mask {mask}");
            CompareHex(parts[6], (long)post, $"DoInContext restoration for mask {mask}");
        }

        for (int index = 0; index < JSDocLikeCases.Length; index++, lineIndex++)
        {
            string[] parts = lines[lineIndex].Split(':');
            if (parts.Length != 3 || parts[0] != "J"
                || int.Parse(parts[1], CultureInfo.InvariantCulture) != index)
            {
                throw new InvalidDataException($"Unexpected JSDoc-like oracle line: {lines[lineIndex]}");
            }

            bool expected = parts[2] == "true";
            bool actual = ParserUtilities.IsJSDocLikeText(JSDocLikeCases[index]);
            if (actual != expected)
            {
                throw new InvalidDataException(
                    $"IsJSDocLikeText mismatch for case {index} ({JSDocLikeCases[index].Length} UTF-16 chars): oracle={expected}, actual={actual}.");
            }
        }

        Require(lineIndex == lines.Length, "Go oracle lines were not fully consumed");
    }

    private static ulong ComputeTokenMask(Kind token)
    {
        ulong bits = 0;
        if (Parser.IsTypeHeritageClause(false, token)) bits |= 1UL << 0;
        if (Parser.IsTypeHeritageClause(true, token)) bits |= 1UL << 1;
        if (Parser.IsContextualTypePrefixKeyword(token)) bits |= 1UL << 2;
        if (Parser.IsReservedWord(token)) bits |= 1UL << 3;

        var parser = new Parser { Token = token };
        if (parser.IsBindingIdentifier()) bits |= 1UL << 4;
        if (parser.IsImportAttributeName()) bits |= 1UL << 5;
        if (parser.IsLiteralPropertyName()) bits |= 1UL << 6;
        if (parser.IsBindingIdentifierOrPrivateIdentifierOrPattern()) bits |= 1UL << 7;
        if (parser.IsParameterNameStart()) bits |= 1UL << 8;
        if (parser.IsHeritageClause()) bits |= 1UL << 9;
        if (parser.IsTemplateStartOfTaggedTemplate()) bits |= 1UL << 10;
        if (parser.CanFollowExportModifier()) bits |= 1UL << 11;
        if (parser.CanFollowModifier()) bits |= 1UL << 12;
        if (parser.CanFollowGetOrSetKeyword()) bits |= 1UL << 13;

        NodeFlags[] identifierContexts =
        [
            NodeFlags.None,
            NodeFlags.YieldContext,
            NodeFlags.AwaitContext,
            NodeFlags.YieldContext | NodeFlags.AwaitContext,
        ];
        for (int index = 0; index < identifierContexts.Length; index++)
        {
            parser.ContextFlags = identifierContexts[index];
            if (parser.IsIdentifier())
            {
                bits |= 1UL << (14 + index);
            }
        }

        parser.LanguageVariant = LanguageVariant.Standard;
        if (parser.IsUpdateExpression()) bits |= 1UL << 18;
        parser.LanguageVariant = LanguageVariant.JSX;
        if (parser.IsUpdateExpression()) bits |= 1UL << 19;
        if (parser.TokenAfterImportDefinitelyProducesImportDeclaration()) bits |= 1UL << 20;
        if (parser.TokenAfterImportedIdentifierAllowsImportEqualsDeclaration()) bits |= 1UL << 21;
        if (parser.CanParseModuleExportName()) bits |= 1UL << 22;
        if (ParserUtilities.TokenIsIdentifierOrKeyword(token)) bits |= 1UL << 23;
        if (ParserUtilities.TokenIsIdentifierOrKeywordOrGreaterThan(token)) bits |= 1UL << 24;
        if (ParserUtilities.IsKeywordOrPunctuation(token)) bits |= 1UL << 25;
        return bits;
    }

    private static string ToGoByteStringLiteral(string text)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        var builder = new StringBuilder((bytes.Length * 4) + 2);
        builder.Append('"');
        foreach (byte value in bytes)
        {
            builder.Append("\\x");
            builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static Node CreateNode(NodeFactory factory, Kind kind, int pos, int end)
    {
        Node node = factory.NewNode(kind, new TestNode());
        node.Loc = new TextRange(pos, end);
        return node;
    }

    private static void AssertRanges(
        List<CommentRange> actual,
        params (Kind Kind, int Pos, int End)[] expected)
    {
        if (actual.Count != expected.Length)
        {
            throw new InvalidDataException($"Expected {expected.Length} comment ranges but found {actual.Count}.");
        }

        for (int index = 0; index < expected.Length; index++)
        {
            CommentRange range = actual[index];
            (Kind kind, int pos, int end) = expected[index];
            if (range.Kind != kind || range.Pos != pos || range.End != end || range.HasTrailingNewLine)
            {
                throw new InvalidDataException(
                    $"Comment range {index} mismatch: expected {kind}[{pos},{end}) newline=False, "
                    + $"actual {range.Kind}[{range.Pos},{range.End}) newline={range.HasTrailingNewLine}.");
            }
        }
    }

    private static void AssertRangePositions(
        List<CommentRange> actual,
        params (Kind Kind, int Pos, int End)[] expected)
    {
        if (actual.Count != expected.Length)
        {
            throw new InvalidDataException($"Expected {expected.Length} comment ranges but found {actual.Count}.");
        }

        for (int index = 0; index < expected.Length; index++)
        {
            CommentRange range = actual[index];
            (Kind kind, int pos, int end) = expected[index];
            if (range.Kind != kind || range.Pos != pos || range.End != end)
            {
                throw new InvalidDataException(
                    $"Comment range {index} mismatch: expected {kind}[{pos},{end}), actual {range.Kind}[{range.Pos},{range.End}).");
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private static NotSupportedException RequireNotSupported(Action action, string expectedFragment, string context)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Require(
                exception.Message.Contains(expectedFragment, StringComparison.Ordinal),
                $"{context}: expected NotSupportedException containing '{expectedFragment}', got '{exception.Message}'.");
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"{context}: expected NotSupportedException containing '{expectedFragment}', got {exception.GetType().Name}: {exception.Message}");
        }

        throw new InvalidDataException(
            $"{context}: expected NotSupportedException containing '{expectedFragment}', but parsing succeeded.");
    }

    private static void CompareHex(string expectedText, long actual, string context)
    {
        long expected = long.Parse(expectedText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        if (actual != expected)
        {
            throw new InvalidDataException(
                $"Mismatch for {context}: oracle=0x{expected:x}, actual=0x{actual:x}.");
        }
    }

    private sealed record AstOracleNode(
        int Kind,
        int Pos,
        int End,
        int Flags,
        int OperatorKind,
        int KeywordToken,
        int TokenFlags,
        int TemplateFlags,
        string Text);

    private sealed class TestNode : Node;
}
