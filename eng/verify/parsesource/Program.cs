// Apache-2.0 modifications: standalone verifier for the migrated Parser.Source slice.
// The verifier exercises the real mainline Parser, Ast.SourceFile, NodeFactory, Scanner, and pragma code.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;

namespace ParseSourceVerifier;

internal static class Program
{
    private static readonly SourceFileParserDependencies Dependencies = new(
        ParseSourceElementsSubset,
        ParseStatementSubset);

    private static readonly OracleFixture[] OracleFixtures =
    [
        Fixture("empty-ts", string.Empty, CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("empty-whitespace-ts", " \t\n", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("semicolon-ts", ";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("two-semicolons-ts", ";;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("numeric-ts", "42;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("hex-ts", "0x10;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("string-utf8-ts", "\"é\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("single-quoted-string-ts", "'x';", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("keyword-true-ts", "true;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("keyword-false-null-ts", "false;null;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("asi-two-numbers", "1\n2", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("trailing-trivia", "1;  ", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("js-number", "42;", CoreScriptKind.JS, "/oracle/input.js"),
        Fixture("tsx-number", "1;", CoreScriptKind.TSX, "/oracle/input.tsx"),
        Fixture("declaration-empty", string.Empty, CoreScriptKind.TS, "/oracle/input.d.ts"),
        Fixture("declaration-semicolon", ";", CoreScriptKind.TS, "/oracle/input.d.ts"),
        Fixture("forced-module-empty", string.Empty, CoreScriptKind.TS, "/oracle/input.ts", force: true),
        Fixture("declaration-forced-module", string.Empty, CoreScriptKind.TS, "/oracle/input.d.ts", force: true),
        Fixture("json-empty", " \n", CoreScriptKind.JSON, "/oracle/input.json"),
        Fixture("ts-check-directive", "// @ts-check\n// @ts-nocheck\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("ts-check-only", "// @ts-check\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("ts-ignore-directive", "// @ts-ignore\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("expect-error-directive", "// @ts-expect-error\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-path", "/// <reference path='a.ts' preserve='true'/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-utf8", "/// <reference path=\"é.ts\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-lib", "/// <reference lib=\"dom\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-types", "/// <reference types=\"node\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-resolution-import", "/// <reference types=\"node\" resolution-mode=\"import\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-resolution-require", "/// <reference types=\"node\" resolution-mode=\"require\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-no-default-lib", "/// <reference no-default-lib=\"true\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("comment-jsx-pragmas", "/* @jsx h\n@jsxfrag Fragment\n@jsximportsource preact\n@jsxruntime automatic */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-lazy", "/** docs */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-deprecated", "/** @deprecated */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-eof", "/** docs */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-deprecated-eof", "/** @deprecated */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-after-statement", ";/** docs */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("identifier-ts", "abc;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("unicode-identifier-ts", "é;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("await-identifier-script", "await;", CoreScriptKind.TS, "/oracle/input.ts"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = UpstreamOracle.ResolveUpstreamInternal(args);
            var checks = new Checks();
            RunDirectChecks(checks);
            await RunOracleChecksAsync(checks, upstreamInternal);
            await Console.Out.WriteLineAsync(
                $"PASS {checks.Count} Parser.Source checks across {OracleFixtures.Length} Go-oracle fixtures and explicit unsupported paths");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static OracleFixture Fixture(
        string name,
        string text,
        CoreScriptKind scriptKind,
        string fileName,
        bool force = false,
        bool jsx = false)
    {
        return new OracleFixture(name, text, (int)scriptKind, fileName, force, jsx);
    }

    private static SourceFileParseOptions CreateOptions(OracleFixture fixture)
    {
        return new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fixture.FileName),
            PathKey = new PathKey(fixture.FileName),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions
            {
                Force = fixture.Force,
                JSX = fixture.Jsx,
            },
        };
    }

    private static SourceFile ParseFixture(
        OracleFixture fixture,
        SourceFileParserDependencies? dependencies = null)
    {
        return Parser.ParseSourceFile(
            CreateOptions(fixture),
            fixture.Text,
            (CoreScriptKind)fixture.ScriptKind,
            dependencies ?? Dependencies);
    }

    private static void RunDirectChecks(Checks checks)
    {
        VerifyEmptyFile(checks);
        VerifyEmptyWhitespace(checks);
        VerifySemicolons(checks);
        VerifyLiteralTreeAndIdentity(checks);
        VerifyUtf8Offsets(checks);
        VerifyAsiOffsets(checks);
        VerifyTrailingTrivia(checks);
        VerifyScriptKindsAndFlags(checks);
        VerifyModuleIndicators(checks);
        VerifyPragmasAndDirectives(checks);
        VerifyJSDocLazyFlags(checks);
        VerifyIdentifiers(checks);
        VerifyExplicitUnsupportedPaths(checks);
    }

    private static void VerifyEmptyFile(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[0]);
        checks.Equal(Kind.SourceFile, file.Kind, "empty source kind");
        checks.Equal(new TextRange(0, 0), file.Loc, "empty source range");
        checks.Equal(NodeFlags.None, file.Flags, "empty source flags");
        checks.True(file.Statements is not null, "empty source has statement list");
        checks.Equal(new TextRange(0, 0), file.Statements!.Loc, "empty statement list range");
        checks.Null(file.Statements.Nodes, "empty statement list keeps upstream nil slice");
        checks.True(file.EndOfFileToken is not null, "empty source has EOF token");
        checks.Equal(Kind.EndOfFile, file.EndOfFileToken!.Kind, "EOF kind");
        checks.Equal(new TextRange(0, 0), file.EndOfFileToken.Loc, "EOF range");
        checks.Same(file, file.EndOfFileToken.Parent, "EOF parent is source");
        checks.Equal(2, file.NodeCount, "empty node count");
        checks.Equal(0, file.TextCount, "empty text count");
        checks.Equal(0, file.IdentifierCount, "empty identifier count");
        checks.True(!file.IsDeclarationFile, "empty TS is not declaration");
        checks.Equal(LanguageVariant.Standard, file.LanguageVariant, "empty TS language variant");
        checks.Equal(CoreScriptKind.TS, file.ScriptKind, "empty TS script kind");
        checks.Null(file.CommentDirectives, "empty comment directives nil");
        checks.Null(file.Pragmas, "empty pragmas nil");
        checks.Null(file.ReferencedFiles, "empty referenced files nil");
        checks.Null(file.TypeReferenceDirectives, "empty type references nil");
        checks.Null(file.LibReferenceDirectives, "empty lib references nil");
        checks.Null(file.ReparsedClones, "empty reparsed clones nil");
        checks.Null(file.ExternalModuleIndicator, "empty external module indicator nil");
        checks.Null(file.CommonJSModuleIndicator, "empty CommonJS module indicator nil");
        checks.True(file.HasLazyJSDoc(), "TS file enables lazy JSDoc");
        checks.Equal("/oracle/input.ts", file.FileName.AsString(), "source file name");
        checks.Equal(string.Empty, file.Text, "source text");

        var visited = new List<Node>();
        checks.True(!file.ForEachChild(node => { visited.Add(node); return false; }), "ForEachChild completes");
        checks.Equal(1, visited.Count, "empty source child count");
        checks.Same(file.EndOfFileToken, visited[0], "empty source child order");
        visited.Clear();
        checks.True(file.ForEachChild(node => { visited.Add(node); return true; }), "ForEachChild stops early");
        checks.Equal(1, visited.Count, "early stop child count");
    }

    private static void VerifyEmptyWhitespace(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[1]);
        checks.Equal(new TextRange(0, 3), file.Loc, "whitespace source range");
        checks.Equal(new TextRange(0, 0), file.Statements!.Loc, "whitespace list excludes EOF trivia");
        checks.Null(file.Statements.Nodes, "whitespace list nil");
        checks.Equal(new TextRange(0, 3), file.EndOfFileToken!.Loc, "whitespace EOF includes trivia");
        checks.Same(file, file.EndOfFileToken.Parent, "whitespace EOF parent");
    }

    private static void VerifySemicolons(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[2]);
        Node[] statements = file.Statements!.Nodes!;
        checks.Equal(1, statements.Length, "semicolon statement count");
        CheckTree(file, checks, "semicolon");
        Node statement = statements[0];
        checks.Equal(Kind.EmptyStatement, statement.Kind, "semicolon empty statement");
        checks.Equal(new TextRange(0, 1), statement.Loc, "semicolon statement range");
        checks.Equal(NodeFlags.None, statement.Flags, "semicolon statement flags");
        checks.Same(file, statement.Parent, "semicolon statement parent");
        checks.Equal(new TextRange(0, 1), file.Statements.Loc, "semicolon list range");
        checks.Equal(new TextRange(1, 1), file.EndOfFileToken!.Loc, "semicolon EOF range");
        checks.Equal(new TextRange(0, 1), file.Loc, "semicolon source range");
        checks.Equal(3, file.NodeCount, "semicolon node count");

        SourceFile two = ParseFixture(OracleFixtures[3]);
        Node[] twoStatements = two.Statements!.Nodes!;
        checks.Equal(2, twoStatements.Length, "two semicolon statement count");
        checks.Equal(new TextRange(0, 1), twoStatements[0].Loc, "first semicolon range");
        checks.Equal(new TextRange(1, 2), twoStatements[1].Loc, "second semicolon range");
        checks.Equal(new TextRange(2, 2), two.EndOfFileToken!.Loc, "two semicolon EOF range");
        checks.Equal(new TextRange(0, 2), two.Loc, "two semicolon source range");
        CheckTree(two, checks, "two-semicolons");
    }

    private static void VerifyLiteralTreeAndIdentity(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[4]);
        Node statement = file.Statements!.Nodes![0];
        checks.Equal(Kind.ExpressionStatement, statement.Kind, "numeric expression statement kind");
        checks.Equal(new TextRange(0, 3), statement.Loc, "numeric expression statement range");
        checks.Same(file, statement.Parent, "numeric statement parent");
        var expressionStatement = (ExpressionStatement)statement;
        checks.Equal(Kind.NumericLiteral, expressionStatement.Expression!.Kind, "numeric literal kind");
        checks.Equal(new TextRange(0, 2), expressionStatement.Expression.Loc, "numeric literal range");
        checks.Same(statement, expressionStatement.Expression.Parent, "numeric literal parent");
        checks.Equal("42", ((NumericLiteral)expressionStatement.Expression).Text, "numeric literal text");
        checks.Equal(TokenFlags.None, ((NumericLiteral)expressionStatement.Expression).TokenFlags, "numeric flags");
        checks.Equal(new TextRange(0, 3), file.Statements.Loc, "numeric list range");
        checks.Equal(new TextRange(3, 3), file.EndOfFileToken!.Loc, "numeric EOF range");
        checks.Equal(new TextRange(0, 3), file.Loc, "numeric source range");
        checks.Equal(4, file.NodeCount, "numeric node count");
        checks.Equal(1, file.TextCount, "numeric text count");
        checks.Equal(0, file.IdentifierCount, "numeric identifier count");
        CheckTree(file, checks, "numeric");

        SourceFile other = ParseFixture(OracleFixtures[4]);
        checks.True(!ReferenceEquals(file, other), "separate parses allocate separate SourceFile identities");
        checks.True(!ReferenceEquals(file.EndOfFileToken, other.EndOfFileToken), "separate parses allocate separate EOF identities");
        checks.True(!ReferenceEquals(file.Statements, other.Statements), "separate parses allocate separate NodeList identities");

        SourceFile keywords = ParseFixture(OracleFixtures[9]);
        Node[] keywordStatements = keywords.Statements!.Nodes!;
        checks.Equal(2, keywordStatements.Length, "false/null statement count");
        checks.Equal(Kind.FalseKeyword, ((ExpressionStatement)keywordStatements[0]).Expression!.Kind, "false keyword literal kind");
        checks.Equal(Kind.NullKeyword, ((ExpressionStatement)keywordStatements[1]).Expression!.Kind, "null keyword literal kind");
        checks.Equal(new TextRange(0, 6), keywordStatements[0].Loc, "false expression statement range");
        checks.Equal(new TextRange(6, 11), keywordStatements[1].Loc, "null expression statement range");
        checks.Equal(6, keywords.NodeCount, "two keyword expressions node count");
        checks.Equal(0, keywords.TextCount, "keyword literals do not increment text count");
        CheckTree(keywords, checks, "keywords");
    }

    private static void VerifyUtf8Offsets(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[6]);
        Node statement = file.Statements!.Nodes![0];
        Node literal = ((ExpressionStatement)statement).Expression!;
        checks.Equal(new TextRange(0, 4), literal.Loc, "UTF-8 string literal range");
        checks.Equal(new TextRange(0, 5), statement.Loc, "UTF-8 expression statement range");
        checks.Equal(new TextRange(5, 5), file.EndOfFileToken!.Loc, "UTF-8 EOF range");
        checks.Equal(new TextRange(0, 5), file.Loc, "UTF-8 source range");
        checks.Equal("é", ((StringLiteral)literal).Text, "decoded string literal text");
        CheckTree(file, checks, "utf8-string");
    }

    private static void VerifyAsiOffsets(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[10]);
        Node[] statements = file.Statements!.Nodes!;
        checks.Equal(2, statements.Length, "ASI statement count");
        checks.Equal(new TextRange(0, 1), statements[0].Loc, "ASI first statement range");
        checks.Equal(new TextRange(1, 3), statements[1].Loc, "ASI second statement includes leading trivia");
        checks.Equal(new TextRange(1, 3), ((ExpressionStatement)statements[1]).Expression!.Loc, "ASI second literal range");
        checks.Equal(new TextRange(0, 3), file.Statements.Loc, "ASI list range");
        checks.Equal(new TextRange(3, 3), file.EndOfFileToken!.Loc, "ASI EOF range");
        checks.Equal(new TextRange(0, 3), file.Loc, "ASI source range");
        CheckTree(file, checks, "asi");
    }

    private static void VerifyTrailingTrivia(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[11]);
        checks.Equal(new TextRange(0, 4), file.Loc, "trailing trivia source range");
        checks.Equal(new TextRange(0, 2), file.Statements!.Loc, "trailing trivia list range");
        checks.Equal(new TextRange(0, 2), file.Statements.Nodes![0].Loc, "trailing trivia statement range");
        checks.Equal(new TextRange(2, 4), file.EndOfFileToken!.Loc, "trailing trivia EOF range");
        CheckTree(file, checks, "trailing-trivia");
    }

    private static void VerifyScriptKindsAndFlags(Checks checks)
    {
        SourceFile js = ParseFixture(OracleFixtures[12]);
        checks.Equal(NodeFlags.JavaScriptFile, js.Flags, "JS source flag");
        checks.Equal(NodeFlags.JavaScriptFile, js.Statements!.Nodes![0].Flags, "JS statement flag");
        checks.Equal(NodeFlags.JavaScriptFile, js.EndOfFileToken!.Flags, "JS EOF flag");
        checks.Equal(CoreScriptKind.JS, js.ScriptKind, "JS script kind");
        checks.Equal(LanguageVariant.JSX, js.LanguageVariant, "JS language variant");
        checks.True(!js.HasLazyJSDoc(), "JS disables lazy JSDoc");

        SourceFile tsx = ParseFixture(OracleFixtures[13]);
        checks.Equal(CoreScriptKind.TSX, tsx.ScriptKind, "TSX script kind");
        checks.Equal(LanguageVariant.JSX, tsx.LanguageVariant, "TSX language variant");
        checks.Equal(NodeFlags.None, tsx.Flags, "TSX source flags");

        SourceFile declaration = ParseFixture(OracleFixtures[15]);
        checks.True(declaration.IsDeclarationFile, "d.ts declaration flag");
        checks.Equal(NodeFlags.Ambient, declaration.Flags, "d.ts source ambient flag");
        checks.Equal(NodeFlags.Ambient, declaration.Statements!.Nodes![0].Flags, "d.ts statement ambient flag");
        checks.Equal(NodeFlags.Ambient, declaration.EndOfFileToken!.Flags, "d.ts EOF ambient flag");
        checkAmbientChildren(declaration.Statements.Nodes[0]);

        SourceFile json = ParseFixture(OracleFixtures[18]);
        NodeFlags jsonFlags = NodeFlags.JavaScriptFile | NodeFlags.JsonFile;
        checks.Equal(jsonFlags, json.Flags, "JSON source flags");
        checks.Equal(jsonFlags, json.EndOfFileToken!.Flags, "JSON EOF flags");
        checks.Equal(CoreScriptKind.JSON, json.ScriptKind, "JSON script kind");
        checks.Equal(LanguageVariant.JSX, json.LanguageVariant, "JSON language variant");
        checks.True(!json.IsDeclarationFile, "JSON not declaration");
        checks.True(json.HasLazyJSDoc(), "JSON enables lazy JSDoc");
        checks.Equal(new TextRange(0, 2), json.Loc, "JSON whitespace source range");
        checks.Equal(new TextRange(0, 0), json.Statements!.Loc, "JSON whitespace list range");
        checks.Equal(new TextRange(0, 2), json.EndOfFileToken.Loc, "JSON whitespace EOF range");

        static void checkAmbientChildren(Node node)
        {
            node.ForEachChild(child =>
            {
                if ((child.Flags & NodeFlags.Ambient) == 0)
                {
                    throw new InvalidOperationException("A descendant of a declaration-file parse is missing Ambient.");
                }

                checkAmbientChildren(child);
                return false;
            });
        }
    }

    private static void VerifyModuleIndicators(Checks checks)
    {
        SourceFile forced = ParseFixture(OracleFixtures[16]);
        checks.Same(forced, forced.ExternalModuleIndicator, "forced module indicator is the SourceFile identity");
        checks.Null(forced.CommonJSModuleIndicator, "forced module has no CommonJS indicator");

        SourceFile declarationForced = ParseFixture(OracleFixtures[17]);
        checks.Null(declarationForced.ExternalModuleIndicator, "declaration file ignores Force module option");
        checks.Null(declarationForced.CommonJSModuleIndicator, "declaration file has no CommonJS indicator");
    }

    private static void VerifyPragmasAndDirectives(Checks checks)
    {
        SourceFile directives = ParseFixture(OracleFixtures[19]);
        checks.True(directives.CheckJsDirective is not null, "ts-check/ts-nocheck parsed");
        checks.True(!directives.CheckJsDirective!.Enabled, "last ts-check directive wins");
        checks.Equal(13, directives.CheckJsDirective.Range.Pos, "ts-nocheck comment pos");
        checks.Equal(27, directives.CheckJsDirective.Range.End, "ts-nocheck comment end");
        checks.True(directives.CheckJsDirective.Range.HasTrailingNewLine, "ts-nocheck comment newline");

        SourceFile ignored = ParseFixture(OracleFixtures[21]);
        checks.True(ignored.CommentDirectives is not null && ignored.CommentDirectives.Length == 1, "ts-ignore directive count");
        checks.Equal(CommentDirectiveKind.Ignore, ignored.CommentDirectives![0].Kind, "ts-ignore directive kind");
        checks.Equal(0, ignored.CommentDirectives[0].Loc.Pos, "ts-ignore directive pos");
        checks.Equal(13, ignored.CommentDirectives[0].Loc.End, "ts-ignore directive end");

        SourceFile expectError = ParseFixture(OracleFixtures[22]);
        checks.True(expectError.CommentDirectives is not null && expectError.CommentDirectives.Length == 1, "ts-expect-error directive count");
        checks.Equal(CommentDirectiveKind.ExpectError, expectError.CommentDirectives![0].Kind, "ts-expect-error directive kind");

        SourceFile pathRef = ParseFixture(OracleFixtures[23]);
        checks.True(pathRef.ReferencedFiles is not null && pathRef.ReferencedFiles.Length == 1, "path reference count");
        FileReference path = pathRef.ReferencedFiles![0];
        checks.Equal("a.ts", path.FileName, "path reference value");
        checks.True(path.Preserve, "path reference preserve");
        checks.Equal(21, path.Pos, "path reference byte pos");
        checks.Equal(25, path.End, "path reference byte end");
        checks.Equal(ModuleKind.None, path.ResolutionMode, "path reference resolution mode");

        SourceFile utf8Ref = ParseFixture(OracleFixtures[24]);
        FileReference utf8 = utf8Ref.ReferencedFiles![0];
        checks.Equal("é.ts", utf8.FileName, "UTF-8 path reference value");
        checks.Equal(21, utf8.Pos, "UTF-8 path reference pos");
        checks.Equal(26, utf8.End, "UTF-8 path reference byte length");

        SourceFile libRef = ParseFixture(OracleFixtures[25]);
        checks.Equal("dom", libRef.LibReferenceDirectives![0].FileName, "lib reference value");

        SourceFile typesRef = ParseFixture(OracleFixtures[26]);
        checks.Equal("node", typesRef.TypeReferenceDirectives![0].FileName, "types reference value");
        checks.Equal(ModuleKind.None, typesRef.TypeReferenceDirectives[0].ResolutionMode, "types reference default mode");

        SourceFile importMode = ParseFixture(OracleFixtures[27]);
        checks.Equal(ModuleKind.ESNext, importMode.TypeReferenceDirectives![0].ResolutionMode, "resolution-mode import");

        SourceFile requireMode = ParseFixture(OracleFixtures[28]);
        checks.Equal(ModuleKind.CommonJS, requireMode.TypeReferenceDirectives![0].ResolutionMode, "resolution-mode require");

        SourceFile noDefaultLib = ParseFixture(OracleFixtures[29]);
        checks.Null(noDefaultLib.ReferencedFiles, "no-default-lib creates no path directive");
        checks.Null(noDefaultLib.TypeReferenceDirectives, "no-default-lib creates no type directive");
        checks.Null(noDefaultLib.LibReferenceDirectives, "no-default-lib creates no lib directive");
        checks.True(noDefaultLib.Pragmas is not null && noDefaultLib.Pragmas.Length == 1, "no-default-lib pragma retained");

        SourceFile jsx = ParseFixture(OracleFixtures[30]);
        checks.Equal(4, jsx.Pragmas!.Length, "multiline JSX pragma count");
        string[] expectedNames = ["jsx", "jsxfrag", "jsximportsource", "jsxruntime"];
        string[] expectedValues = ["h", "Fragment", "preact", "automatic"];
        for (int index = 0; index < expectedNames.Length; index++)
        {
            checks.Equal(expectedNames[index], jsx.Pragmas[index].Name, $"JSX pragma name {index}");
            checks.Equal(expectedValues[index], jsx.Pragmas[index].Args!["factory"].Value, $"JSX pragma value {index}");
        }
    }

    private static void VerifyJSDocLazyFlags(Checks checks)
    {
        SourceFile docs = ParseFixture(OracleFixtures[31]);
        Node statement = docs.Statements!.Nodes![0];
        checks.Equal(NodeFlags.HasJSDoc, statement.Flags, "lazy JSDoc sets HasJSDoc");
        checks.Equal(NodeFlags.None, docs.EndOfFileToken!.Flags, "EOF does not inherit statement JSDoc");

        SourceFile deprecated = ParseFixture(OracleFixtures[32]);
        Node deprecatedStatement = deprecated.Statements!.Nodes![0];
        checks.True(
            (deprecatedStatement.Flags & NodeFlags.HasJSDoc) != 0 &&
            (deprecatedStatement.Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0,
            "lazy JSDoc sets deprecated marker");

        SourceFile eofDocs = ParseFixture(OracleFixtures[33]);
        checks.Equal(NodeFlags.HasJSDoc, eofDocs.EndOfFileToken!.Flags, "EOF receives lazy JSDoc flag");
        checks.Equal(NodeFlags.None, eofDocs.Flags, "SourceFile itself does not receive JSDoc flag");
        checks.Null(eofDocs.Statements!.Nodes, "JSDoc-only file has no statements");

        SourceFile deprecatedEof = ParseFixture(OracleFixtures[34]);
        checks.Equal(
            NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag,
            deprecatedEof.EndOfFileToken!.Flags,
            "EOF receives lazy deprecated marker");

        SourceFile afterStatement = ParseFixture(OracleFixtures[35]);
        checks.Equal(NodeFlags.HasJSDoc, afterStatement.EndOfFileToken!.Flags, "trailing JSDoc attaches to EOF");
        checks.Equal(NodeFlags.None, afterStatement.Statements!.Nodes![0].Flags, "semicolon does not inherit trailing JSDoc");
    }

    private static void VerifyIdentifiers(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[36]);
        Node statement = file.Statements!.Nodes![0];
        Node identifier = ((ExpressionStatement)statement).Expression!;
        checks.Equal(Kind.Identifier, identifier.Kind, "identifier expression kind");
        checks.Equal(new TextRange(0, 3), identifier.Loc, "identifier range");
        checks.Equal(new TextRange(0, 4), statement.Loc, "identifier statement range");
        checks.Equal("abc", ((Identifier)identifier).Text, "identifier text");
        checks.Equal(1, file.IdentifierCount, "identifier count");
        checks.Equal(1, file.TextCount, "identifier text count");
        CheckTree(file, checks, "identifier");

        SourceFile unicode = ParseFixture(OracleFixtures[37]);
        Node unicodeIdentifier = ((ExpressionStatement)unicode.Statements!.Nodes![0]).Expression!;
        checks.Equal(new TextRange(0, 2), unicodeIdentifier.Loc, "UTF-8 identifier range");
        checks.Equal(new TextRange(0, 3), unicode.Statements.Nodes[0].Loc, "UTF-8 identifier statement range");
        checks.Equal("é", ((Identifier)unicodeIdentifier).Text, "UTF-8 identifier text");
        checks.Equal(new TextRange(3, 3), unicode.EndOfFileToken!.Loc, "UTF-8 identifier EOF range");

        SourceFile awaitIdentifier = ParseFixture(OracleFixtures[38]);
        checks.Equal(
            "await",
            ((Identifier)((ExpressionStatement)awaitIdentifier.Statements!.Nodes![0]).Expression!).Text,
            "await remains an identifier in script context");
        checks.Equal(1, awaitIdentifier.IdentifierCount, "await identifier count");
    }

    private static void VerifyExplicitUnsupportedPaths(Checks checks)
    {
        OracleFixture defaultDependencyFixture = Fixture("default-deps", string.Empty, CoreScriptKind.TS, "/oracle/input.ts");
        NotSupportedException defaultFailure = checks.Throws<NotSupportedException>(
            () => Parser.ParseSourceFile(
                CreateOptions(defaultDependencyFixture),
                defaultDependencyFixture.Text,
                CoreScriptKind.TS),
            "default ParseSourceFile rejects missing list parser");
        checks.Contains(defaultFailure.Message, "ParseListIndex", "default list dependency message");

        NotSupportedException isolatedFailure = checks.Throws<NotSupportedException>(
            () => Parser.ParseIsolatedEntityName("name"),
            "default ParseIsolatedEntityName rejects missing entity parser");
        checks.Contains(isolatedFailure.Message, "ParseEntityName", "default entity dependency message");

        var entityDependencies = new SourceFileParserDependencies(ParseSourceElementsSubset, ParseStatementSubset)
        {
            ParseEntityName = ParseEntityNameSubset,
        };
        Node? entity = Parser.ParseIsolatedEntityName("name", entityDependencies);
        checks.True(entity is not null, "isolated entity-name entry returns parsed entity");
        checks.Equal(Kind.Identifier, entity!.Kind, "isolated entity-name kind");
        checks.Equal(new TextRange(0, 4), entity.Loc, "isolated entity-name range");
        checks.Equal("name", ((Identifier)entity).Text, "isolated entity-name text");
        checks.Null(entity.Parent, "isolated entity name remains unparented");
        checks.Null(
            Parser.ParseIsolatedEntityName("name;", entityDependencies),
            "isolated entity-name entry rejects trailing tokens");

        OracleFixture jsonNonEmpty = Fixture("json-nonempty", "true", CoreScriptKind.JSON, "/oracle/input.json");
        NotSupportedException jsonFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(jsonNonEmpty),
            "non-empty JSON path stays explicitly unsupported");
        checks.Contains(jsonFailure.Message, "JSON expression parser slice", "JSON unsupported message");

        SourceFile defaultJson = Parser.ParseSourceFile(
            CreateOptions(OracleFixtures[18]),
            OracleFixtures[18].Text,
            CoreScriptKind.JSON);
        checks.Equal(new TextRange(0, 2), defaultJson.Loc, "empty JSON works without statement dependencies");
        checks.Null(defaultJson.Statements!.Nodes, "default JSON parse has nil statements");

        OracleFixture invalidReference = Fixture(
            "invalid-reference",
            "/// <reference />\n;",
            CoreScriptKind.TS,
            "/oracle/input.ts");
        NotSupportedException referenceFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(invalidReference),
            "invalid reference pragma routes through current diagnostic boundary");
        checks.Contains(referenceFailure.Message, "TS1084", "invalid reference diagnostic code");

        OracleFixture invalidResolution = Fixture(
            "invalid-resolution",
            "/// <reference types='node' resolution-mode='bad' />\n;",
            CoreScriptKind.TS,
            "/oracle/input.ts");
        NotSupportedException resolutionFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(invalidResolution),
            "invalid resolution-mode routes through current diagnostic boundary");
        checks.Contains(resolutionFailure.Message, "TS1453", "invalid resolution-mode diagnostic code");

        OracleFixture jsJSDoc = Fixture("js-jsdoc", "/** docs */\n;", CoreScriptKind.JS, "/oracle/input.js");
        NotSupportedException jsJSDocFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(jsJSDoc),
            "eager JS JSDoc parsing stays explicitly unsupported");
        checks.Contains(jsJSDocFailure.Message, "JSDoc", "JS JSDoc unsupported message");

        OracleFixture seeLink = Fixture("jsdoc-see", "/** @see x */\n;", CoreScriptKind.TS, "/oracle/input.ts");
        NotSupportedException seeLinkFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(seeLink),
            "eager TS @see JSDoc parsing stays explicitly unsupported");
        checks.Contains(seeLinkFailure.Message, "JSDoc", "TS eager JSDoc unsupported message");

        OracleFixture forcedAwait = Fixture(
            "forced-await",
            "await;",
            CoreScriptKind.TS,
            "/oracle/input.ts",
            force: true);
        NotSupportedException reparseFailure = checks.Throws<NotSupportedException>(
            () => ParseFixture(forcedAwait),
            "top-level await reparse reaches the current diagnostic boundary");
        checks.Contains(reparseFailure.Message, "TS1109", "top-level await reparse diagnostic code");

        InvalidOperationException unknownKind = checks.Throws<InvalidOperationException>(
            () => Parser.ParseSourceFile(default, string.Empty, CoreScriptKind.Unknown, Dependencies),
            "unknown ScriptKind rejected");
        checks.Contains(unknownKind.Message, "ScriptKind must be specified when parsing source file", "unknown kind message");

        int diagnosticCalls = 0;
        int javaScriptDiagnosticCalls = 0;
        var instrumented = new SourceFileParserDependencies(ParseSourceElementsSubset, ParseStatementSubset)
        {
            AttachDiagnostics = (parser, file) => diagnosticCalls++,
            AttachJavaScriptDiagnostics = (parser, file) => javaScriptDiagnosticCalls++,
        };
        _ = ParseFixture(OracleFixtures[0], instrumented);
        checks.Equal(1, diagnosticCalls, "TS finish invokes diagnostics attachment once");
        checks.Equal(0, javaScriptDiagnosticCalls, "TS finish does not invoke JavaScript diagnostics");
        _ = ParseFixture(OracleFixtures[12], instrumented);
        checks.Equal(2, diagnosticCalls, "JS finish invokes common diagnostics attachment once");
        checks.Equal(1, javaScriptDiagnosticCalls, "JS finish invokes JavaScript diagnostics attachment once");
    }

    private static async Task RunOracleChecksAsync(Checks checks, string upstreamInternal)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        string[] expectedOutputs = await UpstreamOracle.RunAsync(
            OracleFixtures,
            upstreamInternal,
            timeout.Token);
        for (int index = 0; index < OracleFixtures.Length; index++)
        {
            OracleFixture fixture = OracleFixtures[index];
            SourceFile actualFile = ParseFixture(fixture);
            JsonNode expected = JsonNode.Parse(expectedOutputs[index])
                ?? throw new InvalidDataException($"Oracle returned null for {fixture.Name}.");
            JsonObject actual = BuildActualOutput(actualFile);
            JsonDiff.RequireEqual(expected, actual, fixture.Name);
            checks.Count++;
        }
    }

    private static Node[]? ParseSourceElementsSubset(
        Parser parser,
        ParsingContext kind,
        Func<Parser, int, Node> parseElement)
    {
        if (kind != ParsingContext.SourceElements)
        {
            throw new NotSupportedException($"Verifier list dependency only supports SourceElements, not {kind}.");
        }

        var list = new List<Node>();
        for (int index = 0; parser.Token != Kind.EndOfFile; index++)
        {
            if (!CanStartSupportedStatement(parser))
            {
                throw new NotSupportedException(
                    $"Verifier dependency does not implement statement token {parser.Token}.");
            }

            list.Add(parseElement(parser, index));
        }

        return list.Count == 0 ? null : list.ToArray();
    }

    private static bool CanStartSupportedStatement(Parser parser)
    {
        Kind token = parser.Token;
        return token is Kind.SemicolonToken
            or Kind.NumericLiteral
            or Kind.BigIntLiteral
            or Kind.StringLiteral
            or Kind.RegularExpressionLiteral
            or Kind.NoSubstitutionTemplateLiteral
            or Kind.TrueKeyword
            or Kind.FalseKeyword
            or Kind.NullKeyword
            || parser.IsIdentifier();
    }

    private static Node ParseStatementSubset(Parser parser)
    {
        if (parser.Token == Kind.SemicolonToken)
        {
            return ParseEmptyStatementSubset(parser);
        }

        if (parser.Token is Kind.TrueKeyword or Kind.FalseKeyword or Kind.NullKeyword)
        {
            return ParseExpressionStatementSubset(parser, parser.ParseKeywordExpression);
        }

        if (parser.Token is Kind.NumericLiteral or Kind.BigIntLiteral or Kind.StringLiteral
            or Kind.RegularExpressionLiteral or Kind.NoSubstitutionTemplateLiteral)
        {
            return ParseExpressionStatementSubset(parser, parser.ParseLiteralExpression);
        }

        if (parser.IsIdentifier() || parser.Token == Kind.AwaitKeyword)
        {
            return ParseExpressionStatementSubset(
                parser,
                () => parser.ParseIdentifierWithDiagnostic(
                    TypeScriptCS.Diagnostics.DiagnosticMessages.ExpressionExpected,
                    privateIdentifierDiagnosticMessage: null));
        }

        throw new NotSupportedException($"Verifier dependency does not implement statement token {parser.Token}.");
    }

    private static Node ParseEntityNameSubset(
        Parser parser,
        bool allowReservedWords,
        bool allowPrivateName,
        TypeScriptCS.Diagnostics.Message? diagnosticMessage)
    {
        if (!allowReservedWords || allowPrivateName || diagnosticMessage is not null)
        {
            throw new NotSupportedException("Verifier entity-name dependency only implements the isolated entry arguments.");
        }

        return parser.ParseIdentifier();
    }

    private static Node ParseEmptyStatementSubset(Parser parser)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        parser.ParseExpected(Kind.SemicolonToken);
        Node result = parser.FinishNode(parser.Factory.NewEmptyStatement(), pos);
        parser.WithJSDoc(result, jsdoc);
        return result;
    }

    private static Node ParseExpressionStatementSubset(Parser parser, Func<Node> parseExpression)
    {
        int pos = parser.NodePos();
        JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
        Node expression = parseExpression();
        if (!TryParseSemicolonSubset(parser))
        {
            throw new NotSupportedException(
                "Missing-semicolon diagnostics are not supported by the verifier dependency.");
        }

        Node result = parser.FinishNode(parser.Factory.NewExpressionStatement(expression), pos);
        parser.WithJSDoc(result, jsdoc);
        return result;
    }

    private static bool TryParseSemicolonSubset(Parser parser)
    {
        bool canParseSemicolon = parser.Token == Kind.SemicolonToken
            || parser.Token == Kind.CloseBraceToken
            || parser.Token == Kind.EndOfFile
            || parser.HasPrecedingLineBreak();
        if (!canParseSemicolon)
        {
            return false;
        }

        if (parser.Token == Kind.SemicolonToken)
        {
            parser.NextToken();
        }

        return true;
    }

    private static void CheckTree(SourceFile file, Checks checks, string label)
    {
        int count = 0;
        void Visit(Node node)
        {
            count++;
            node.ForEachChild(child =>
            {
                if (!ReferenceEquals(child.Parent, node))
                {
                    throw new InvalidOperationException($"{label}: child parent mismatch at {child.Kind}.");
                }

                Visit(child);
                return false;
            });
        }

        Visit(file);
        checks.True(count >= 2, $"{label}: non-empty tree visited");
    }

    private static JsonObject BuildActualOutput(SourceFile file)
    {
        var result = new JsonObject
        {
            ["kind"] = file.KindValue(),
            ["pos"] = file.Pos(),
            ["end"] = file.End(),
            ["flags"] = (uint)file.Flags,
            ["nodeCount"] = file.NodeCount,
            ["textCount"] = file.TextCount,
            ["identifierCount"] = file.IdentifierCount,
            ["isDeclarationFile"] = file.IsDeclarationFile,
            ["scriptKind"] = (int)file.ScriptKind,
            ["languageVariant"] = (int)file.LanguageVariant,
            ["statementsPos"] = file.Statements?.Loc.Pos ?? -1,
            ["statementsEnd"] = file.Statements?.Loc.End ?? -1,
            ["statementCount"] = file.Statements?.Nodes?.Length ?? 0,
            ["eof"] = file.EndOfFileToken is null ? null : BuildNode(file.EndOfFileToken, 0),
            ["externalModuleIndicator"] = file.ExternalModuleIndicator is null
                ? null
                : BuildNode(file.ExternalModuleIndicator, 0),
            ["commonJSModuleIndicator"] = file.CommonJSModuleIndicator is null
                ? null
                : BuildNode(file.CommonJSModuleIndicator, 0),
            ["usesUriStyleNodeCoreModules"] = (int)file.UsesUriStyleNodeCoreModules,
            ["commentDirectives"] = file.CommentDirectives is null
                ? null
                : BuildDirectives(file.CommentDirectives),
            ["pragmas"] = file.Pragmas is null ? null : BuildPragmas(file.Pragmas),
            ["referencedFiles"] = file.ReferencedFiles is null
                ? null
                : BuildFileReferences(file.ReferencedFiles),
            ["typeReferenceDirectives"] = file.TypeReferenceDirectives is null
                ? null
                : BuildFileReferences(file.TypeReferenceDirectives),
            ["libReferenceDirectives"] = file.LibReferenceDirectives is null
                ? null
                : BuildFileReferences(file.LibReferenceDirectives),
            ["checkJsDirective"] = file.CheckJsDirective is null
                ? null
                : BuildCheckJsDirective(file.CheckJsDirective),
            ["nodes"] = BuildNodes(file),
        };
        return result;
    }

    private static JsonNode? BuildNode(Node node, int depth)
    {
        GetNodeData(node, out int tokenFlags, out int templateFlags, out string rawText, out string text);
        return new JsonObject
        {
            ["kind"] = node.KindValue(),
            ["pos"] = node.Pos(),
            ["end"] = node.End(),
            ["flags"] = (uint)node.Flags,
            ["tokenFlags"] = tokenFlags,
            ["templateFlags"] = templateFlags,
            ["rawText"] = rawText,
            ["text"] = text,
            ["depth"] = depth,
        };
    }

    private static void GetNodeData(
        Node node,
        out int tokenFlags,
        out int templateFlags,
        out string rawText,
        out string text)
    {
        tokenFlags = 0;
        templateFlags = 0;
        rawText = string.Empty;
        text = string.Empty;
        switch (node)
        {
            case StringLiteral stringLiteral:
                tokenFlags = (int)stringLiteral.TokenFlags;
                text = stringLiteral.Text;
                break;
            case NumericLiteral numericLiteral:
                tokenFlags = (int)numericLiteral.TokenFlags;
                text = numericLiteral.Text;
                break;
            case BigIntLiteral bigIntLiteral:
                tokenFlags = (int)bigIntLiteral.TokenFlags;
                text = bigIntLiteral.Text;
                break;
            case RegularExpressionLiteral regularExpressionLiteral:
                tokenFlags = (int)regularExpressionLiteral.TokenFlags;
                text = regularExpressionLiteral.Text;
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                templateFlags = (int)templateLiteral.TemplateFlags;
                rawText = templateLiteral.RawText;
                text = templateLiteral.Text;
                break;
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                text = privateIdentifier.Text;
                break;
        }
    }

    private static JsonArray BuildNodes(SourceFile file)
    {
        var nodes = new JsonArray();
        void Visit(Node node, int depth)
        {
            nodes.Add(BuildNode(node, depth));
            node.ForEachChild(child =>
            {
                Visit(child, depth + 1);
                return false;
            });
        }

        Visit(file, 0);
        return nodes;
    }

    private static JsonArray BuildDirectives(CommentDirective[] directives)
    {
        var result = new JsonArray();
        foreach (CommentDirective directive in directives)
        {
            result.Add(new JsonObject
            {
                ["pos"] = directive.Loc.Pos,
                ["end"] = directive.Loc.End,
                ["kind"] = (int)directive.Kind,
            });
        }

        return result;
    }

    private static JsonArray BuildPragmas(Pragma[] pragmas)
    {
        var result = new JsonArray();
        foreach (Pragma pragma in pragmas)
        {
            JsonNode? args = null;
            if (pragma.Args is not null)
            {
                var argObject = new JsonObject();
                foreach (string key in pragma.Args.Keys.OrderBy(static key => key, StringComparer.Ordinal))
                {
                    PragmaArgument argument = pragma.Args[key];
                    argObject[key] = new JsonObject
                    {
                        ["pos"] = argument.TextRange.Pos,
                        ["end"] = argument.TextRange.End,
                        ["name"] = argument.Name,
                        ["value"] = argument.Value,
                    };
                }

                args = argObject;
            }

            result.Add(new JsonObject
            {
                ["pos"] = pragma.CommentRange.Pos,
                ["end"] = pragma.CommentRange.End,
                ["kind"] = (int)pragma.CommentRange.Kind,
                ["hasTrailingNewLine"] = pragma.CommentRange.HasTrailingNewLine,
                ["name"] = pragma.Name,
                ["args"] = args,
            });
        }

        return result;
    }

    private static JsonArray BuildFileReferences(FileReference[] references)
    {
        var result = new JsonArray();
        foreach (FileReference reference in references)
        {
            result.Add(new JsonObject
            {
                ["pos"] = reference.Pos,
                ["end"] = reference.End,
                ["fileName"] = reference.FileName,
                ["resolutionMode"] = (int)reference.ResolutionMode,
                ["preserve"] = reference.Preserve,
            });
        }

        return result;
    }

    private static JsonObject BuildCheckJsDirective(CheckJsDirective directive)
    {
        return new JsonObject
        {
            ["enabled"] = directive.Enabled,
            ["pos"] = directive.Range.Pos,
            ["end"] = directive.Range.End,
            ["kind"] = (int)directive.Range.Kind,
            ["hasTrailingNewLine"] = directive.Range.HasTrailingNewLine,
        };
    }

    private sealed class Checks
    {
        internal int Count { get; set; }

        internal void True(bool condition, string label)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException("Check failed: " + label);
            }
        }

        internal void Null(object? value, string label)
        {
            True(value is null, label);
        }

        internal void Same(object? expected, object? actual, string label)
        {
            True(ReferenceEquals(expected, actual), label);
        }

        internal void Equal<T>(T expected, T actual, string label)
        {
            True(
                EqualityComparer<T>.Default.Equals(expected, actual),
                $"{label}: expected {FormatValue(expected)}, actual {FormatValue(actual)}");
        }

        private static string FormatValue<T>(T value)
        {
            return value switch
            {
                TextRange range => $"({range.Pos}, {range.End})",
                null => "null",
                _ => value.ToString() ?? string.Empty,
            };
        }

        internal void Contains(string actual, string expectedSubstring, string label)
        {
            True(actual.Contains(expectedSubstring, StringComparison.Ordinal), $"{label}: '{actual}'");
        }

        internal T Throws<T>(Action action, string label)
            where T : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (T exception)
            {
                return exception;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{label}: expected {typeof(T).Name}, got {exception.GetType().Name}: {exception.Message}");
            }

            throw new InvalidOperationException($"{label}: expected {typeof(T).Name}, but no exception was thrown.");
        }
    }

    private static class JsonDiff
    {
        internal static void RequireEqual(JsonNode expected, JsonNode actual, string fixture)
        {
            string? difference = FindDifference(expected, actual, "$");
            if (difference is not null)
            {
                throw new InvalidOperationException($"Go-oracle mismatch for {fixture}: {difference}");
            }
        }

        private static string? FindDifference(JsonNode? expected, JsonNode? actual, string path)
        {
            if (expected is null || actual is null)
            {
                return expected is null && actual is null
                    ? null
                    : $"{path}: expected {expected?.ToJsonString() ?? "null"}, actual {actual?.ToJsonString() ?? "null"}";
            }

            if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
            {
                string[] expectedKeys = expectedObject.Select(pair => pair.Key).OrderBy(static key => key, StringComparer.Ordinal).ToArray();
                string[] actualKeys = actualObject.Select(pair => pair.Key).OrderBy(static key => key, StringComparer.Ordinal).ToArray();
                if (!expectedKeys.SequenceEqual(actualKeys, StringComparer.Ordinal))
                {
                    return $"{path}: property names differ (expected [{string.Join(",", expectedKeys)}], actual [{string.Join(",", actualKeys)}])";
                }

                foreach (string key in expectedKeys)
                {
                    string? difference = FindDifference(expectedObject[key], actualObject[key], path + "." + key);
                    if (difference is not null)
                    {
                        return difference;
                    }
                }

                return null;
            }

            if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
            {
                if (expectedArray.Count != actualArray.Count)
                {
                    return $"{path}: array length expected {expectedArray.Count}, actual {actualArray.Count}";
                }

                for (int index = 0; index < expectedArray.Count; index++)
                {
                    string? difference = FindDifference(expectedArray[index], actualArray[index], $"{path}[{index}]");
                    if (difference is not null)
                    {
                        return difference;
                    }
                }

                return null;
            }

            string expectedValue = expected.ToJsonString();
            string actualValue = actual.ToJsonString();
            return expectedValue == actualValue
                ? null
                : $"{path}: expected {expectedValue}, actual {actualValue}";
        }
    }
}
