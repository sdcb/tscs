// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: exact C# state restoration checks for every ScannerState
// field, managed reference identity, nested Mark/Rewind stacks, and nested parser LookAhead.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;

namespace RewindPerfVerifier;

internal static class StateVerifier
{
    private static int _checks;

    public static int Verify()
    {
        _checks = 0;
        VerifyExactFieldRestore();
        VerifyNullAndEmptyReferenceRestore();
        VerifyMarkSnapshotsAndReferenceIdentity();
        VerifyNestedMarkRewindAndTokenStream();
        VerifyConfigurationRetention();
        VerifyNestedParserLookAhead();
        return _checks;
    }

    private static void VerifyExactFieldRestore()
    {
        string tokenA = new('a', 11);
        string tokenB = new('b', 13);
        CommentDirective[] directivesA =
        [
            new CommentDirective(new TextRange(3, 9), CommentDirectiveKind.Ignore),
            new CommentDirective(new TextRange(21, 34), CommentDirectiveKind.ExpectError),
        ];
        CommentDirective[] directivesB =
        [
            new CommentDirective(new TextRange(41, 57), CommentDirectiveKind.Unknown),
        ];
        var stateA = new ScannerState
        {
            Pos = 101,
            FullStartPos = 53,
            TokenStart = 71,
            Token = Kind.PlusToken,
            TokenValue = tokenA,
            TokenFlags = TokenFlags.Scientific | TokenFlags.Octal,
            CommentDirectives = directivesA,
            SkipJSDocLeadingAsterisks = 7,
        };
        var stateB = new ScannerState
        {
            Pos = 211,
            FullStartPos = 127,
            TokenStart = 163,
            Token = Kind.CloseBraceToken,
            TokenValue = tokenB,
            TokenFlags = TokenFlags.UnicodeEscape | TokenFlags.ExtendedUnicodeEscape,
            CommentDirectives = directivesB,
            SkipJSDocLeadingAsterisks = -3,
        };

        var scanner = new Scanner();
        scanner.Rewind(stateB);
        AssertState(scanner.Mark(), stateB, matchScene: "exact fields B", requireReferenceIdentity: true);
        Require(scanner.Token() == Kind.CloseBraceToken, "Token getter after B restore");
        Require(scanner.TokenEnd() == 211, "TokenEnd getter after B restore");
        Require(scanner.TokenStart() == 163, "TokenStart getter after B restore");
        Require(scanner.TokenFullStart() == 127, "TokenFullStart getter after B restore");
        Require(scanner.TokenFlags() == stateB.TokenFlags, "TokenFlags getter after B restore");
        Require(scanner.CommentDirectives().Count == 1, "CommentDirectives getter after B restore");

        scanner.Rewind(stateA);
        AssertState(scanner.Mark(), stateA, matchScene: "exact fields A", requireReferenceIdentity: true);
        Require(ReferenceEquals(scanner.Mark().TokenValue, tokenA), "TokenValue identity after A restore");
        Require(ReferenceEquals(scanner.Mark().CommentDirectives, directivesA), "CommentDirectives identity after A restore");
        Require(ReferenceEquals(scanner.CommentDirectives(), directivesA), "public CommentDirectives identity after A restore");

        scanner.Rewind(stateB);
        AssertState(scanner.Mark(), stateB, matchScene: "exact fields B again", requireReferenceIdentity: true);
    }

    private static void VerifyNullAndEmptyReferenceRestore()
    {
        var scanner = new Scanner();
        scanner.SetText("alpha");
        ScannerState initial = scanner.Mark();
        Require(initial.TokenValue is null, "initial TokenValue is null");
        Require(initial.CommentDirectives is null, "initial CommentDirectives is null");
        Require(scanner.Scan() == Kind.Identifier, "scan alpha after initial mark");
        Require(scanner.Mark().TokenValue == "alpha", "alpha token value recorded");
        scanner.Rewind(initial);
        ScannerState restored = scanner.Mark();
        Require(restored.TokenValue is null, "Rewind restored null TokenValue");
        Require(restored.CommentDirectives is null, "Rewind restored null CommentDirectives");

        scanner.SetText("beta");
        scanner.ResetTokenState(0);
        ScannerState emptyState = scanner.Mark();
        Require(ReferenceEquals(emptyState.TokenValue, string.Empty), "ResetTokenState uses string.Empty");
        Require(scanner.Scan() == Kind.Identifier, "scan beta after empty state");
        Require(scanner.Mark().TokenValue == "beta", "beta token value recorded");
        scanner.Rewind(emptyState);
        Require(ReferenceEquals(scanner.Mark().TokenValue, string.Empty), "Rewind restored empty-string identity");
    }

    private static void VerifyMarkSnapshotsAndReferenceIdentity()
    {
        const string source =
            "// @ts-ignore\n/** @deprecated @see value */\nconst alpha = \"beta\";\nlet gamma = 1;";
        var scanner = new Scanner();
        scanner.SetText(source);

        ScannerState captured = default;
        bool found = false;
        for (int i = 0; i < 32; i++)
        {
            Kind token = scanner.Scan();
            ScannerState current = scanner.Mark();
            if (token == Kind.Identifier &&
                current.TokenValue is { Length: > 0 } &&
                current.CommentDirectives is { Length: >= 1 })
            {
                captured = current;
                found = true;
                break;
            }

            if (token == Kind.EndOfFile)
            {
                break;
            }
        }

        Require(found, "real scanner produced identifier with value and comment directive");
        ScannerState snapshot = scanner.Mark();
        string savedValue = snapshot.TokenValue!;
        CommentDirective[] savedDirectives = snapshot.CommentDirectives!;
        Require(ReferenceEquals(savedValue, captured.TokenValue), "captured TokenValue identity");
        Require(ReferenceEquals(savedDirectives, captured.CommentDirectives), "captured CommentDirectives identity");

        for (int i = 0; i < 6; i++)
        {
            _ = scanner.Scan();
        }
        scanner.SetSkipJSDocLeadingAsterisks(true);
        scanner.SetSkipJSDocLeadingAsterisks(true);
        AssertState(snapshot, captured, matchScene: "snapshot immutability", requireReferenceIdentity: true);
        Require(scanner.Mark().Pos != snapshot.Pos, "scan advanced away from saved snapshot");
        Require(!ReferenceEquals(scanner.Mark().TokenValue, savedValue) || scanner.Mark().TokenValue != savedValue,
            "scanner produced a different token value before rewind");

        scanner.Rewind(snapshot);
        ScannerState restored = scanner.Mark();
        AssertState(restored, snapshot, matchScene: "snapshot restore", requireReferenceIdentity: true);
        Require(ReferenceEquals(restored.TokenValue, savedValue), "Rewind preserved TokenValue reference identity");
        Require(ReferenceEquals(restored.CommentDirectives, savedDirectives), "Rewind preserved CommentDirectives reference identity");
        Require(ReferenceEquals(scanner.TokenValue(), savedValue), "TokenValue getter uses restored reference");
        Require(ReferenceEquals(scanner.CommentDirectives(), savedDirectives), "CommentDirectives getter uses restored reference");
    }

    private static void VerifyNestedMarkRewindAndTokenStream()
    {
        const string source =
            "// @ts-expect-error\nconst delta = 0x2a + \"é😀\";\n/* @ts-ignore */ let epsilon = 7;\n";
        var scanner = new Scanner();
        scanner.SetText(source);
        var baseline = new List<ScannerState>(32) { scanner.Mark() };
        while (baseline.Count < 32)
        {
            Kind token = scanner.Scan();
            baseline.Add(scanner.Mark());
            if (token == Kind.EndOfFile)
            {
                break;
            }
        }
        Require(baseline.Count > 4 && baseline[^1].Token == Kind.EndOfFile, "baseline token stream reached EOF");

        scanner.SetText(source);
        var stack = new ScannerState[6];
        stack[0] = scanner.Mark();
        for (int depth = 1; depth < stack.Length; depth++)
        {
            _ = scanner.Scan();
            scanner.SetSkipJSDocLeadingAsterisks((depth & 1) != 0);
            stack[depth] = scanner.Mark();
        }

        for (int depth = stack.Length - 1; depth >= 0; depth--)
        {
            scanner.Rewind(stack[depth]);
            AssertState(scanner.Mark(), stack[depth], matchScene: "nested rewind " + depth, requireReferenceIdentity: true);
        }

        scanner.Rewind(stack[4]);
        AssertState(scanner.Mark(), stack[4], matchScene: "non-LIFO rewind 4", requireReferenceIdentity: true);
        scanner.Rewind(stack[1]);
        AssertState(scanner.Mark(), stack[1], matchScene: "non-LIFO rewind 1", requireReferenceIdentity: true);
        scanner.Rewind(stack[5]);
        AssertState(scanner.Mark(), stack[5], matchScene: "non-LIFO rewind 5", requireReferenceIdentity: true);
        scanner.Rewind(stack[0]);
        AssertState(scanner.Mark(), stack[0], matchScene: "outer rewind", requireReferenceIdentity: true);

        for (int index = 1; index < baseline.Count; index++)
        {
            Kind token = scanner.Scan();
            Require(token == baseline[index].Token, "replayed token kind at index " + index);
            AssertState(scanner.Mark(), baseline[index], matchScene: "replayed token state " + index, requireReferenceIdentity: false);
        }
    }

    private static void VerifyConfigurationRetention()
    {
        byte[] sourceBytes = "  alpha"u8.ToArray();
        var scanner = new Scanner();
        scanner.SetTextBytes(sourceBytes);
        string sourceText = scanner.Text();
        SourceTextBytes sourceView = scanner.SourceBytes();
        scanner.SetLanguageVariant(LanguageVariant.JSX);
        scanner.SetScriptTarget(ScriptTarget.ES2020);
        scanner.SetSkipTrivia(false);

        ScannerState initial = scanner.Mark();
        Require(scanner.Scan() == Kind.WhitespaceTrivia, "skipTrivia=false returned whitespace");
        Require(scanner.Scan() == Kind.Identifier, "scan identifier after whitespace");
        scanner.Rewind(initial);
        Require(ReferenceEquals(scanner.Text(), sourceText), "Rewind retained source text reference");
        Require(scanner.SourceBytes().AsSpan().SequenceEqual(sourceView.AsSpan()), "Rewind retained raw UTF-8 source bytes");
        Require(scanner.Scan() == Kind.WhitespaceTrivia, "Rewind retained skipTrivia=false configuration");
    }

    private static void VerifyNestedParserLookAhead()
    {
        const string source =
            "// @ts-ignore\nconst alpha = beta.gamma ?? \"😀\";\nlet delta = 1;";
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        ParserState outerBefore = parser.Mark();
        Kind outerToken = parser.Token;
        bool nestedExecuted = false;

        bool outerResult = parser.LookAhead(p =>
        {
            p.NextToken();
            ParserState middle = p.Mark();
            Kind middleToken = p.Token;
            bool innerResult = p.LookAhead(q =>
            {
                q.NextToken();
                q.Scanner.SetSkipJSDocLeadingAsterisks(true);
                q.NextToken();
                return q.Token != Kind.EndOfFile;
            });

            Require(innerResult, "nested parser LookAhead returned callback result");
            Require(p.Token == middleToken, "nested parser LookAhead restored parser token");
            AssertState(p.Scanner.Mark(), middle.ScannerState, matchScene: "middle nested LookAhead", requireReferenceIdentity: true);
            nestedExecuted = true;
            p.NextToken();
            return true;
        });

        Require(outerResult, "outer parser LookAhead returned callback result");
        Require(nestedExecuted, "outer parser LookAhead ran nested callback");
        Require(parser.Token == outerToken, "outer parser LookAhead restored parser token");
        AssertParserState(parser.Mark(), outerBefore, "outer parser LookAhead");
        AssertState(parser.Scanner.Mark(), outerBefore.ScannerState, matchScene: "outer parser LookAhead scanner", requireReferenceIdentity: true);

        ParserState beforeFalse = parser.Mark();
        bool falseResult = parser.LookAhead(p =>
        {
            p.NextToken();
            p.NextToken();
            p.Scanner.SetSkipJSDocLeadingAsterisks(true);
            return false;
        });
        Require(!falseResult, "false parser LookAhead returns false");
        AssertParserState(parser.Mark(), beforeFalse, "false parser LookAhead");
        AssertState(parser.Scanner.Mark(), beforeFalse.ScannerState, matchScene: "false parser LookAhead scanner", requireReferenceIdentity: true);
    }

    private static void AssertParserState(ParserState actual, ParserState expected, string matchScene)
    {
        Require(actual.ContextFlags == expected.ContextFlags, matchScene + ": ContextFlags");
        Require(actual.ParseDiagnosticsLength == expected.ParseDiagnosticsLength, matchScene + ": ParseDiagnosticsLength");
        Require(actual.JSDiagnosticsLength == expected.JSDiagnosticsLength, matchScene + ": JSDiagnosticsLength");
        Require(actual.JSDocInfosLength == expected.JSDocInfosLength, matchScene + ": JSDocInfosLength");
        Require(actual.ReparsedClonesLength == expected.ReparsedClonesLength, matchScene + ": ReparsedClonesLength");
        Require(actual.StatementHasAwaitIdentifier == expected.StatementHasAwaitIdentifier, matchScene + ": StatementHasAwaitIdentifier");
        Require(actual.HasParseError == expected.HasParseError, matchScene + ": HasParseError");
        Require(ReferenceEquals(actual.CommonJSModuleIndicator, expected.CommonJSModuleIndicator), matchScene + ": CommonJSModuleIndicator");
        Require(actual.JSDocHasCommonJSConstruct == expected.JSDocHasCommonJSConstruct, matchScene + ": JSDocHasCommonJSConstruct");
        AssertState(actual.ScannerState, expected.ScannerState, matchScene + ": ScannerState", requireReferenceIdentity: true);
    }

    private static void AssertState(
        ScannerState actual,
        ScannerState expected,
        string matchScene,
        bool requireReferenceIdentity)
    {
        Require(actual.Pos == expected.Pos, matchScene + ": Pos");
        Require(actual.FullStartPos == expected.FullStartPos, matchScene + ": FullStartPos");
        Require(actual.TokenStart == expected.TokenStart, matchScene + ": TokenStart");
        Require(actual.Token == expected.Token, matchScene + ": Token");
        Require(actual.TokenFlags == expected.TokenFlags, matchScene + ": TokenFlags");
        Require(actual.SkipJSDocLeadingAsterisks == expected.SkipJSDocLeadingAsterisks,
            matchScene + ": SkipJSDocLeadingAsterisks");

        if (requireReferenceIdentity)
        {
            Require(ReferenceEquals(actual.TokenValue, expected.TokenValue), matchScene + ": TokenValue identity");
            Require(ReferenceEquals(actual.CommentDirectives, expected.CommentDirectives),
                matchScene + ": CommentDirectives identity");
            return;
        }

        Require(string.Equals(actual.TokenValue, expected.TokenValue, StringComparison.Ordinal),
            matchScene + ": TokenValue value");
        AssertDirectivesEqual(actual.CommentDirectives, expected.CommentDirectives, matchScene);
    }

    private static void AssertDirectivesEqual(CommentDirective[]? actual, CommentDirective[]? expected, string matchScene)
    {
        if (actual is null || expected is null)
        {
            Require(actual is null && expected is null, matchScene + ": CommentDirectives nullness");
            return;
        }

        Require(actual.Length == expected.Length, matchScene + ": CommentDirectives length");
        for (int index = 0; index < actual.Length; index++)
        {
            Require(actual[index].Loc.Pos == expected[index].Loc.Pos &&
                actual[index].Loc.End == expected[index].Loc.End &&
                actual[index].Kind == expected[index].Kind,
                matchScene + ": CommentDirectives[" + index + "]");
        }
    }

    private static void Require(bool condition, string message)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException("State check failed: " + message);
        }
    }
}
