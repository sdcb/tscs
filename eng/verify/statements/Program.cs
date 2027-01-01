// Apache-2.0 modifications: differential verifier for the statement parser slice
// ported from microsoft/TypeScript v7.1.2 internal/parser/parser.go.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace StatementsVerifier;

internal static class Program
{
    private static readonly StatementFixture[] Sources =
    [
        S(StatementEntry.Block, "{ x; }"),
        S(StatementEntry.Block, "{ const x = 1; x + 2; }"),
        S(StatementEntry.Block, "{\nx;\n}"),
        S(StatementEntry.Block, "{ /* leading */ \"é😀\"; }"),
        S(StatementEntry.Block, "/** docs */ { x; }"),
        S(StatementEntry.Block, "/** @deprecated */ { x; }"),
        S(StatementEntry.If, "if (a) b;"),
        S(StatementEntry.If, "if (a) b; else c;"),
        S(StatementEntry.If, "if (a)\n b;\nelse\n c;"),
        S(StatementEntry.If, "if (a && b) c = 1; else c = 2;"),
        S(StatementEntry.If, "if (a) ; else ;"),
        S(StatementEntry.If, "if (\"é\") \"😀\";"),
        S(StatementEntry.Break, "break;"),
        S(StatementEntry.Break, "break label;"),
        S(StatementEntry.Break, "break /*c*/ label;"),
        S(StatementEntry.Continue, "continue;"),
        S(StatementEntry.Continue, "continue label;"),
        S(StatementEntry.Return, "return;"),
        S(StatementEntry.Return, "return value;"),
        S(StatementEntry.Return, "return 1 + 2;"),
        S(StatementEntry.Return, "return a, b;"),
        S(StatementEntry.Return, "return \"é😀\";"),
        S(StatementEntry.Return, "return\tvalue;"),
        S(StatementEntry.Return, "/** docs */ return value;"),
        S(StatementEntry.Return, "/** @deprecated */ return;"),
        S(StatementEntry.Return, "/** @see Other */ return;", eagerJSDoc: true),
        S(StatementEntry.With, "with (x) y;"),
        S(StatementEntry.With, "with (a && b) y = 1;"),
        S(StatementEntry.Switch, "switch (x) {}"),
        S(StatementEntry.Switch, "switch (x) { case 1: y; case 2: z; default: w; }"),
        S(StatementEntry.Switch, "switch (a ? b : c) { case 1: ; default: ; }"),
        S(StatementEntry.Switch, "switch (x) { case \"é\": \"😀\"; }"),
        S(StatementEntry.Throw, "throw x;"),
        S(StatementEntry.Throw, "throw 1 + 2;"),
        S(StatementEntry.Throw, "throw \"é😀\";"),
        S(StatementEntry.Try, "try { x; } catch (e) { y; }"),
        S(StatementEntry.Try, "try { x; } catch { y; }"),
        S(StatementEntry.Try, "try { x; } finally { y; }"),
        S(StatementEntry.Try, "try { x; } catch (e) { y; } finally { z; }"),
        S(StatementEntry.Try, "/** docs */ try { x; } finally { y; }"),
        S(StatementEntry.Debugger, "debugger;"),
        S(StatementEntry.Debugger, "\n debugger\t;"),
        S(StatementEntry.Debugger, "/** docs */ debugger;"),
    ];

    private static readonly DiagnosticFixture[] DiagnosticSources =
    [
        D(StatementEntry.If, "if (x { y; }"),
        D(StatementEntry.If, "if x) { y; }"),
        D(StatementEntry.With, "with x) y;"),
        D(StatementEntry.Return, "return 1 2;"),
        D(StatementEntry.Try, "try { x; }"),
        D(StatementEntry.Switch, "switch (x) { case 1 break; }"),
        D(StatementEntry.Throw, "throw 1 2;"),
        D(StatementEntry.Debugger, "debugger x;"),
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
            VerifyReturnSlice();
            VerifyBlockSlice();
            VerifyWithContextFlags();
            VerifySpecificMethodIntegration();

            string[] allSources =
            [
                .. Sources.Select(static fixture => fixture.Source),
                .. DiagnosticSources.Select(static fixture => fixture.Source),
            ];
            string json = await RunGoOracleAsync(internalDirectory, allSources);
            OracleResponse response = JsonSerializer.Deserialize<OracleResponse>(json, JsonOptions)
                ?? throw new InvalidDataException("Go oracle returned an empty response.");
            Require(response.Trees.Length == allSources.Length, "Go oracle tree count mismatch");
            Require(response.Diagnostics.Length == allSources.Length, "Go oracle diagnostic count mismatch");

            int verifiedNodeCount = VerifyOracleTrees(response);
            VerifyDiagnosticParity(response, Sources.Length);

            Console.Out.WriteLine(
                $"PASS statements: {Sources.Length} direct-method Go-oracle AST comparisons ({verifiedNodeCount} nodes), "
                + $"{DiagnosticSources.Length} Go-oracle diagnostic-sequence and recovered-AST comparisons, "
                + "and return/block/context/method/eager JSDoc integration checks");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static StatementFixture S(StatementEntry entry, string source, bool eagerJSDoc = false)
    {
        return new StatementFixture(entry, source, eagerJSDoc);
    }

    private static DiagnosticFixture D(StatementEntry entry, string source)
    {
        return new DiagnosticFixture(entry, source);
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

    private static void VerifyReturnSlice()
    {
        Parser parser = CreateParser("return value;");
        var statement = (ReturnStatement)parser.ParseReturnStatement();
        var identifier = (Identifier)RequireNode(statement.Expression);

        Require(parser.Token == Kind.EndOfFile, "return value; must consume its semicolon and stop at EOF");
        Require(statement.Kind == Kind.ReturnStatement, "return statement kind");
        Require(statement.Parent is null, "direct return statement root must remain unparented");
        Require(ReferenceEquals(identifier.Parent, statement), "return expression parent identity");
        Require(statement.Loc == new TextRange(0, 13), $"return statement range: {statement.Loc}");
        Require(identifier.Loc == new TextRange(6, 12), $"return identifier range: {identifier.Loc}");
        Require(identifier.Text == "value", $"return identifier text: {identifier.Text}");
        Require(statement.Flags == NodeFlags.None, $"return statement flags: {statement.Flags}");
        Require(parser.IdentifierCount == 1, $"return identifier count: {parser.IdentifierCount}");
        Require(parser.Factory.NodeCount() == 2, $"return factory node count: {parser.Factory.NodeCount()}");
        Require(parser.Factory.TextCount() == 1, $"return factory text count: {parser.Factory.TextCount()}");

        Parser asiParser = CreateParser("return\nvalue;");
        var asiReturn = (ReturnStatement)asiParser.ParseReturnStatement();
        Require(asiReturn.Expression is null, "return followed by a line break must omit its expression");
        Require(asiReturn.Loc == new TextRange(0, 6), $"ASI return range: {asiReturn.Loc}");
        Require(asiParser.Token == Kind.Identifier, $"ASI must leave the following token unconsumed: {asiParser.Token}");
    }

    private static void VerifyBlockSlice()
    {
        Parser parser = CreateParser("{ x; }");
        var block = (Block)parser.ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        Require(parser.Token == Kind.EndOfFile, "{ x; } must end at EOF");
        Require(block.Loc == new TextRange(0, 6), $"single-line block range: {block.Loc}");
        Require(!block.MultiLine, "{ x; } must not be marked multiline");
        Require(block.Parent is null, "direct block root must remain unparented");
        Require(block.Statements is not null, "block statements must be present");
        Require(block.Statements!.Loc == new TextRange(1, 4), $"block statement list range: {block.Statements.Loc}");
        Require(block.Statements.Nodes is { Length: 1 }, "single-line block statement count");
        Node statement = block.Statements.Nodes![0];
        Require(statement.Kind == Kind.ExpressionStatement, $"block child kind: {statement.Kind}");
        Require(ReferenceEquals(statement.Parent, block), "block child parent identity");
        Require(statement.Loc == new TextRange(1, 4), $"block child range: {statement.Loc}");

        Parser multilineParser = CreateParser("{\nx;\n}");
        var multilineBlock = (Block)multilineParser.ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        Require(multilineBlock.MultiLine, "newline after opening brace must mark the block multiline");
        Require(multilineBlock.Statements is { Nodes.Length: 1 }, "multiline block statement count");
        Require(multilineBlock.Statements!.Nodes![0].Kind == Kind.ExpressionStatement, "multiline child kind");
        Require(ReferenceEquals(multilineBlock.Statements.Nodes[0].Parent, multilineBlock), "multiline child parent");
        Require(parser.Factory.NodeCount() == 3, $"block factory node count: {parser.Factory.NodeCount()}");
        Require(parser.Factory.TextCount() == 1, $"block factory text count: {parser.Factory.TextCount()}");
    }

    private static void VerifyWithContextFlags()
    {
        Parser withParser = CreateParser("with (x) y;");
        var withStatement = (WithStatement)withParser.ParseWithStatement();
        var withExpression = (Identifier)RequireNode(withStatement.Expression);
        var embedded = (ExpressionStatement)RequireNode(withStatement.Statement);
        var embeddedIdentifier = (Identifier)RequireNode(embedded.Expression);
        Require((withExpression.Flags & NodeFlags.InWithStatement) == 0, "with condition must not carry InWithStatement");
        Require((embedded.Flags & NodeFlags.InWithStatement) != 0, "with body must carry InWithStatement");
        Require((embeddedIdentifier.Flags & NodeFlags.InWithStatement) != 0, "with body expression must carry InWithStatement");
        Require((withStatement.Flags & NodeFlags.InWithStatement) == 0, "with statement itself must not carry InWithStatement");
        Require(withParser.ContextFlags == NodeFlags.None, $"with must restore context flags: {withParser.ContextFlags}");
        AssertParentLinks(withStatement);
    }

    private static void VerifySpecificMethodIntegration()
    {
        Parser ifParser = NewInitializedParser("if (a) b; else c;");
        var ifStatement = (IfStatement)ifParser.ParseIfStatement();
        Require(ifParser.Token == Kind.EndOfFile, "direct if parse must consume else branch");
        Require(RequireNode(ifStatement.ThenStatement).Kind == Kind.ExpressionStatement, "if then branch kind");
        Require(RequireNode(ifStatement.ElseStatement).Kind == Kind.ExpressionStatement, "if else branch kind");
        AssertParentLinks(ifStatement);

        Parser blockParser = NewInitializedParser("{ const x = 1; x + 2; }");
        var block = (Block)blockParser.ParseBlock(false /*ignoreMissingOpenBrace*/, null);
        Require(blockParser.Token == Kind.EndOfFile, "direct block parse must consume closing brace");
        Require(block.Statements is { Nodes.Length: 2 }, "direct block statement count");
        Require(block.Statements!.Nodes![0].Kind == Kind.VariableStatement, "block variable child kind");
        Require(block.Statements.Nodes[1].Kind == Kind.ExpressionStatement, "block expression child kind");
        AssertParentLinks(block);

        Parser tryParser = NewInitializedParser("try { x; } catch (e) { y; } finally { z; }");
        var tryStatement = (TryStatement)tryParser.ParseTryStatement();
        Require(tryParser.Token == Kind.EndOfFile, "direct try parse must consume all clauses");
        var catchClause = (CatchClause)RequireNode(tryStatement.CatchClause);
        Require(catchClause.VariableDeclaration is VariableDeclaration, "catch binding kind");
        Require(RequireNode(catchClause.Block).Kind == Kind.Block, "catch block kind");
        Require(RequireNode(tryStatement.FinallyBlock).Kind == Kind.Block, "finally block kind");
        AssertParentLinks(tryStatement);

        Parser switchParser = NewInitializedParser("switch (x) { case 1: y; default: z; }");
        var switchStatement = (SwitchStatement)switchParser.ParseSwitchStatement();
        Require(switchParser.Token == Kind.EndOfFile, "direct switch parse must consume case block");
        var caseBlock = (CaseBlock)RequireNode(switchStatement.CaseBlock);
        Require(caseBlock.Clauses is { Nodes.Length: 2 }, "switch clause count");
        Require(caseBlock.Clauses!.Nodes![0].Kind == Kind.CaseClause, "first switch clause kind");
        Require(caseBlock.Clauses.Nodes[1].Kind == Kind.DefaultClause, "second switch clause kind");
        AssertParentLinks(switchStatement);

        Parser catchParser = NewInitializedParser("catch (e) { x; }");
        var standaloneCatch = (CatchClause)catchParser.ParseCatchClause();
        Require(catchParser.Token == Kind.EndOfFile, "direct catch parse must consume block");
        Require(standaloneCatch.VariableDeclaration is VariableDeclaration, "direct catch binding");

        Parser caseParser = NewInitializedParser("case 1: x;");
        var caseClause = (CaseClause)caseParser.ParseCaseOrDefaultClause();
        Require(caseParser.Token == Kind.EndOfFile, "direct case clause parse must consume statements");
        Require(caseClause.Statements is { Nodes.Length: 1 }, "case clause statement count");

        Parser defaultParser = NewInitializedParser("default: x;");
        var defaultClause = (DefaultClause)defaultParser.ParseDefaultClause();
        Require(defaultParser.Token == Kind.EndOfFile, "direct default clause parse must consume statements");
        Require(defaultClause.Statements is { Nodes.Length: 1 }, "default clause statement count");

        Parser caseBlockParser = NewInitializedParser("{ case 1: x; default: y; }");
        var standaloneCaseBlock = (CaseBlock)caseBlockParser.ParseCaseBlock();
        Require(caseBlockParser.Token == Kind.EndOfFile, "direct case block parse must consume closing brace");
        Require(standaloneCaseBlock.Clauses is { Nodes.Length: 2 }, "direct case block clause count");

        Parser labelParser = NewInitializedParser("label;");
        var label = (Identifier)RequireNode(labelParser.ParseIdentifierUnlessAtSemicolon());
        Require(label.Text == "label", "jump label text");
        Require(labelParser.Token == Kind.SemicolonToken, "jump label parser must leave semicolon for ASI");

        Parser breakAsiParser = NewInitializedParser("break\nlabel;");
        var breakAsi = (BreakStatement)breakAsiParser.ParseBreakStatement();
        Require(breakAsi.Label is null, "break followed by line break must omit label");
        Require(breakAsiParser.Token == Kind.Identifier, "break ASI must leave next line unconsumed");

        Parser continueAsiParser = NewInitializedParser("continue\nlabel;");
        var continueAsi = (ContinueStatement)continueAsiParser.ParseContinueStatement();
        Require(continueAsi.Label is null, "continue followed by line break must omit label");
        Require(continueAsiParser.Token == Kind.Identifier, "continue ASI must leave next line unconsumed");

        Parser throwAsiParser = NewInitializedParser("throw\nx;");
        var throwAsi = (ThrowStatement)throwAsiParser.ParseThrowStatement();
        var missingExpression = (Identifier)RequireNode(throwAsi.Expression);
        Require(missingExpression.Text.Length == 0, "throw ASI must use a missing identifier");
        Require(missingExpression.Pos() == missingExpression.End(), "missing throw expression must be zero width");
        Require(throwAsiParser.Token == Kind.Identifier, "throw ASI must leave next line unconsumed");

        Parser throwDiagnosticParser = NewInitializedParser("throw 1 2;");
        var throwDiagnostic = (ThrowStatement)throwDiagnosticParser.ParseThrowStatement();
        Require(
            (throwDiagnostic.Flags & NodeFlags.ThisNodeHasError) != 0,
            "throw missing-semicolon path must integrate Entry diagnostic recording");
        Require(throwDiagnosticParser.Token == Kind.NumericLiteral, "throw diagnostic must preserve offending token");
        Require(!throwDiagnosticParser.HasParseError, "finishing the throw statement must clear HasParseError");
        Diagnostic throwMissingSemicolon = throwDiagnosticParser.ParseDiagnostics.Single();
        Require(
            throwMissingSemicolon.Code() == 1005
                && throwMissingSemicolon.Pos() == 8
                && throwMissingSemicolon.End() == 9
                && throwMissingSemicolon.ToString() == "';' expected.",
            $"throw missing-semicolon diagnostic: TS{throwMissingSemicolon.Code()} "
                + $"[{throwMissingSemicolon.Pos()},{throwMissingSemicolon.End()})"
                + $" {throwMissingSemicolon}");

        Parser eagerJsDoc = NewInitializedParser("/** @see Other */ return;");
        var eagerReturn = (ReturnStatement)eagerJsDoc.ParseReturnStatement();
        Require(eagerJsDoc.Token == Kind.EndOfFile, "eager JSDoc return must end at EOF");
        Require(eagerReturn.Kind == Kind.ReturnStatement, "eager JSDoc return kind");
        Require(eagerReturn.Parent is null, "direct eager JSDoc return parent");
        Require(
            (eagerReturn.Flags & NodeFlags.HasJSDoc) != 0,
            "eager JSDoc return must carry HasJSDoc");
        Require(
            (eagerReturn.Flags & NodeFlags.PossiblyContainsDeprecatedTag) == 0,
            "eager @see JSDoc return must not carry a deprecated flag");
        Require(eagerJsDoc.JSDocInfoCount == 1, "eager JSDoc return must record one JSDoc attachment entry");
        Require(eagerJsDoc.ParseDiagnostics.Count == 0, "eager JSDoc return must not record parse diagnostics");
        Require(eagerJsDoc.JSDocDiagnostics.Count == 0, "eager JSDoc return must not record JSDoc diagnostics");
    }

    private static Node ParseByEntry(Parser parser, StatementEntry entry)
    {
        return entry switch
        {
            StatementEntry.Block => parser.ParseBlock(false /*ignoreMissingOpenBrace*/, null),
            StatementEntry.If => parser.ParseIfStatement(),
            StatementEntry.Break => parser.ParseBreakStatement(),
            StatementEntry.Continue => parser.ParseContinueStatement(),
            StatementEntry.Return => parser.ParseReturnStatement(),
            StatementEntry.With => parser.ParseWithStatement(),
            StatementEntry.Switch => parser.ParseSwitchStatement(),
            StatementEntry.Throw => parser.ParseThrowStatement(),
            StatementEntry.Try => parser.ParseTryStatement(),
            StatementEntry.Debugger => parser.ParseDebuggerStatement(),
            _ => throw new InvalidOperationException($"Unhandled statement entry {entry}."),
        };
    }

    private static int VerifyOracleTrees(OracleResponse response)
    {
        int totalNodes = 0;
        for (int sourceIndex = 0; sourceIndex < Sources.Length; sourceIndex++)
        {
            StatementFixture fixture = Sources[sourceIndex];
            string source = fixture.Source;
            OracleDiagnostic[] diagnostics = response.Diagnostics[sourceIndex];
            Require(
                diagnostics.Length == 0,
                $"valid source `{source}` produced Go diagnostics: {string.Join("; ", diagnostics.Select(d => $"TS{d.Code}: {d.Message}"))}");

            OracleNode[] oracleTree = response.Trees[sourceIndex];
            Require(oracleTree.Length >= 3, $"Go oracle tree too short for source `{source}`");
            Require(oracleTree[0].Kind == (short)Kind.SourceFile, $"oracle tree must begin with SourceFile: {source}");
            Require(oracleTree[^1].Kind == (short)Kind.EndOfFile, $"oracle tree must end with EndOfFile: {source}");

            OracleNode[] expected = oracleTree[1..^1];
            Require(expected.Length > 0, $"Go oracle produced no statement for `{source}`");
            Require(
                expected[0].ParentKind == (short)Kind.SourceFile,
                $"oracle statement must be parented by SourceFile for `{source}`");
            for (int index = 0; index < expected.Length; index++)
            {
                if (expected[index].ParentKind == (short)Kind.SourceFile)
                {
                    expected[index] = expected[index] with { ParentKind = -1 };
                }
            }

            Parser parser = CreateParser(source);
            Node statement = ParseByEntry(parser, fixture.Entry);
            Require(parser.Token == Kind.EndOfFile, $"direct {fixture.Entry} parser did not consume `{source}`");
            Require(parser.ParseDiagnostics.Count == 0, $"valid source `{source}` produced C# diagnostics");
            Require(statement.Parent is null, $"direct statement parent must be null for `{source}`");
            AssertParentLinks(statement);
            var actual = new List<OracleNode>();
            WalkActual(statement, actual);

            Require(
                actual.Count == expected.Length,
                $"AST node count mismatch for `{source}`: Go={expected.Length}, C#={actual.Count}");
            for (int index = 0; index < expected.Length; index++)
            {
                Require(
                    expected[index] == actual[index],
                    $"AST node {index} differs for `{source}`:{Environment.NewLine}Go={expected[index]}{Environment.NewLine}C#={actual[index]}");
            }

            if (fixture.EagerJSDoc)
            {
                VerifyEagerJSDocOracle(response, sourceIndex, source);
            }

            totalNodes += actual.Count;
        }

        return totalNodes;
    }

    private static void VerifyEagerJSDocOracle(OracleResponse response, int sourceIndex, string source)
    {
        var parseOptions = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/oracle/input.ts"),
            PathKey = new PathKey("/oracle/input.ts"),
        };
        SourceFile file = Parser.ParseSourceFile(parseOptions, source, ScriptKind.TS);
        Require((file.Diagnostics()?.Length ?? 0) == 0, $"eager JSDoc source `{source}` produced C# parse diagnostics");
        Node[] statements = file.Statements?.Nodes ?? [];
        Require(statements.Length == 1, $"eager JSDoc source `{source}` must produce one statement");
        Node statement = statements[0];
        Require(
            (statement.Flags & NodeFlags.HasJSDoc) != 0,
            $"eager JSDoc source `{source}` statement must carry HasJSDoc");
        Node[]? docs = file.ResolveJSDoc(statement);
        Require(docs is not null && docs.Length > 0, $"eager JSDoc source `{source}` must cache JSDoc nodes");
        Node[] resolvedDocs = docs!;
        Require(
            ReferenceEquals(resolvedDocs, file.ResolveJSDoc(statement)),
            $"eager JSDoc source `{source}` must preserve JSDoc cache identity");

        var actualDocs = new List<OracleNode>();
        foreach (Node doc in resolvedDocs)
        {
            Require(
                ReferenceEquals(doc.Parent, statement),
                $"eager JSDoc source `{source}` JSDoc root must point to its statement");
            WalkActual(doc, actualDocs);
        }

        OracleNode[] expectedDocs = response.JsDocs[sourceIndex];
        Require(
            actualDocs.Count == expectedDocs.Length,
            $"eager JSDoc node count mismatch for `{source}`: Go={expectedDocs.Length}, C#={actualDocs.Count}");
        for (int index = 0; index < expectedDocs.Length; index++)
        {
            Require(
                expectedDocs[index] == actualDocs[index],
                $"eager JSDoc node {index} differs for `{source}`:{Environment.NewLine}Go={expectedDocs[index]}{Environment.NewLine}C#={actualDocs[index]}");
        }

        OracleDiagnostic[] actualDiagnostics = (file.JSDocDiagnostics() ?? [])
            .Select(diagnostic => new OracleDiagnostic(
                diagnostic.Pos(),
                diagnostic.End(),
                diagnostic.Code(),
                diagnostic.ToString()))
            .ToArray();
        OracleDiagnostic[] expectedDiagnostics = response.JsDocDiagnostics[sourceIndex];
        Require(
            actualDiagnostics.SequenceEqual(expectedDiagnostics),
            $"eager JSDoc diagnostics mismatch for `{source}`:{Environment.NewLine}"
                + $"Go={FormatDiagnostics(expectedDiagnostics)}{Environment.NewLine}"
                + $"C#={FormatDiagnostics(actualDiagnostics)}");
    }

    private static void VerifyDiagnosticParity(OracleResponse response, int diagnosticOffset)
    {
        var failures = new List<string>();
        for (int index = 0; index < DiagnosticSources.Length; index++)
        {
            DiagnosticFixture fixture = DiagnosticSources[index];
            string source = fixture.Source;
            OracleDiagnostic[] expectedDiagnostics = response.Diagnostics[diagnosticOffset + index];
            try
            {
                Require(expectedDiagnostics.Length > 0, "Go oracle produced no diagnostic");
                Parser parser = CreateParser(source);
                Node? recovered = null;
                NotSupportedException? recoveryFailure = null;
                try
                {
                    recovered = ParseByEntry(parser, fixture.Entry);
                }
                catch (NotSupportedException exception)
                {
                    recoveryFailure = exception;
                }

                OracleDiagnostic[] actualDiagnostics = parser.ParseDiagnostics
                    .Select(diagnostic => new OracleDiagnostic(
                        diagnostic.Pos(),
                        diagnostic.End(),
                        diagnostic.Code(),
                        diagnostic.ToString()))
                    .ToArray();
                Require(
                    actualDiagnostics.SequenceEqual(expectedDiagnostics),
                    $"diagnostic sequence mismatch:{Environment.NewLine}"
                    + $"Go={FormatDiagnostics(expectedDiagnostics)}{Environment.NewLine}"
                    + $"C#={FormatDiagnostics(actualDiagnostics)}");

                if (recoveryFailure is not null)
                {
                    throw new InvalidDataException($"parser recovery interrupted: {recoveryFailure.Message}");
                }

                OracleNode[] expectedTree = FirstStatementTree(response.Trees[diagnosticOffset + index], source);
                CompareStatementTree(recovered!, expectedTree, source);
            }
            catch (InvalidDataException exception)
            {
                failures.Add($"`{source}` [{fixture.Entry}]: {exception.Message}");
            }
        }

        Require(
            failures.Count == 0,
            $"diagnostic recovery mismatches ({failures.Count}):{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    private static OracleNode[] FirstStatementTree(OracleNode[] oracleTree, string source)
    {
        Require(oracleTree.Length >= 3, $"Go oracle tree too short for source `{source}`");
        Require(oracleTree[0].Kind == (short)Kind.SourceFile, $"oracle tree must begin with SourceFile: {source}");
        Require(oracleTree[^1].Kind == (short)Kind.EndOfFile, $"oracle tree must end with EndOfFile: {source}");
        int end = 2;
        while (end < oracleTree.Length - 1 && oracleTree[end].ParentKind != (short)Kind.SourceFile)
        {
            end++;
        }

        Require(end > 1, $"Go oracle produced no statement for `{source}`");
        OracleNode[] expected = oracleTree[1..end];
        Require(
            expected[0].ParentKind == (short)Kind.SourceFile,
            $"oracle statement must be parented by SourceFile for `{source}`");
        expected[0] = expected[0] with { ParentKind = -1 };
        return expected;
    }

    private static void CompareStatementTree(Node statement, OracleNode[] expected, string source)
    {
        Require(statement.Parent is null, $"direct statement parent must be null for `{source}`");
        AssertParentLinks(statement);
        var actual = new List<OracleNode>();
        WalkActual(statement, actual);
        Require(
            actual.Count == expected.Length,
            $"AST node count mismatch for `{source}`: Go={expected.Length}, C#={actual.Count}");
        for (int index = 0; index < expected.Length; index++)
        {
            Require(
                expected[index] == actual[index],
                $"AST node {index} differs for `{source}`:{Environment.NewLine}Go={expected[index]}{Environment.NewLine}C#={actual[index]}");
        }
    }

    private static string FormatDiagnostics(OracleDiagnostic[] diagnostics)
    {
        return diagnostics.Length == 0
            ? "[]"
            : "[" + string.Join(", ", diagnostics.Select(diagnostic =>
                $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}:{diagnostic.Message}")) + "]";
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
        return NewInitializedParser(source);
    }

    private static void AssertParentLinks(Node node)
    {
        node.ForEachChild(child =>
        {
            Require(
                ReferenceEquals(child.Parent, node),
                $"child {child.Kind} [{child.Pos()},{child.End()}) must reference its {node.Kind} parent");
            AssertParentLinks(child);
            return false;
        });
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
        bool multiLine = false;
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
            case JSDocText jsdocText:
                text = NodeAccessors.Text(jsdocText);
                break;
            case JSDocLink jsdocLink:
                text = NodeAccessors.Text(jsdocLink);
                break;
            case JSDocLinkCode jsdocLinkCode:
                text = NodeAccessors.Text(jsdocLinkCode);
                break;
            case JSDocLinkPlain jsdocLinkPlain:
                text = NodeAccessors.Text(jsdocLinkPlain);
                break;
            case Block block:
                multiLine = block.MultiLine;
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
            text,
            multiLine);
    }

    private static async Task<string> RunGoOracleAsync(string internalDirectory, string[] sources)
    {
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Could not resolve the upstream tsc root.");
        string oracleMain = ResolveRepositoryFile("eng", "verify", "statements", "upstream-oracle", "main.go");
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-statements-oracle-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/oracle/statements\n\n"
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
                throw new InvalidOperationException("Failed to start the upstream Go statement oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(new OracleRequest(sources));
            await process.StandardInput.WriteAsync(requestJson);
            process.StandardInput.Close();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go statement oracle did not finish within 90 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go statement oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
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

    private static Node RequireNode(Node? node)
    {
        return node ?? throw new InvalidDataException("Expected a non-null AST node.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private enum StatementEntry
    {
        Block,
        If,
        Break,
        Continue,
        Return,
        With,
        Switch,
        Throw,
        Try,
        Debugger,
    }

    private sealed record StatementFixture(StatementEntry Entry, string Source, bool EagerJSDoc = false);

    private sealed record DiagnosticFixture(StatementEntry Entry, string Source);

    private sealed record OracleRequest(string[] Sources);

    private sealed record OracleResponse(
        OracleNode[][] Trees,
        OracleDiagnostic[][] Diagnostics,
        OracleNode[][] JsDocs,
        OracleDiagnostic[][] JsDocDiagnostics);

    private sealed record OracleNode(
        short Kind,
        int Pos,
        int End,
        int Flags,
        int TokenFlags,
        int TemplateFlags,
        int ParentKind,
        string RawText,
        string Text,
        bool MultiLine);

    private sealed record OracleDiagnostic(int Pos, int End, int Code, string Message);
}
