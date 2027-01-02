// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/parser/jsdoc.go,
// parser/parser.go, and scanner/scanner.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verifies bounded raw UTF-8 JSDoc source views,
// scanner/parser state restoration, invalid-byte offsets, Go parity, and allocation gates.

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
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;

namespace DocPerfVerifier;

internal static class Program
{
    private const string Usage = "Usage: DocPerfVerifier --upstream <tsc/internal> [--oracle <main.go>]";
    private const int AllocationPrefixLength = 1 << 20;
    private const int AllocationCommentCopies = 32;
    private const long MaxAllocatedBytesForCommentParses = 1_000_000;
    private const int ScannerAllocationCalls = 2048;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            int byteCountCases = VerifyUtf8ByteCountContract();
            int viewChecks = VerifyConstrainedByteView();
            int stateChecks = VerifyStateRestoration();
            VerifyRawInvalidByteOffsets();
            AllocationReport allocations = VerifyAllocationGates();

            Fixture[] fixtures = BuildFixtures();
            List<OracleResponse> actual = new(fixtures.Length);
            foreach (Fixture fixture in fixtures)
            {
                actual.Add(CaptureCSharp(fixture));
            }

            List<OracleResponse> expected = await RunGoOracleAsync(options, fixtures);
            Require(expected.Count == actual.Count, $"Go oracle response count mismatch: {expected.Count} != {actual.Count}");
            for (int index = 0; index < fixtures.Length; index++)
            {
                CompareResponse(expected[index], actual[index], fixtures[index].Name);
            }

            Console.Out.WriteLine(
                $"PASS docperf: {fixtures.Length} Go-matched JSDoc/whole-file fixtures; "
                + $"{byteCountCases} UTF-8 byte-count cases; {viewChecks} bounded-view checks; "
                + $"{stateChecks} state checks; invalid-byte offsets preserved; "
                + $"scanner bounded view allocated {allocations.ScannerBytes} bytes over {ScannerAllocationCalls} calls; "
                + $"ParseJSDocComment allocated {allocations.JSDocBytes} bytes over {AllocationCommentCopies} calls "
                + $"on a {AllocationPrefixLength}-byte source (gate {MaxAllocatedBytesForCommentParses}).");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static int VerifyUtf8ByteCountContract()
    {
        int cases = 0;
        void Check(string text)
        {
            int expected = ScannerUTF8.Encode(text).Length;
            int actual = Parser.Utf8ByteLength(text);
            if (actual != expected)
            {
                string encoded = string.Join(' ', text.EnumerateRunes().Select(static rune => $"U+{rune.Value:X4}"));
                throw new InvalidOperationException(
                    $"Parser.Utf8ByteLength mismatch for [{encoded}]: expected {expected}, got {actual}.");
            }
            cases++;
        }

        for (int value = 0; value <= char.MaxValue; value++)
        {
            Check(((char)value).ToString());
        }

        string[] sequences =
        [
            string.Empty,
            "ASCII",
            "caf\u00E9",
            "\uD83D\uDE00",
            "a\uD800b",
            "a\uDC00b",
            "\uD800\uD800\uDC00",
            "\uDC00\uD800",
            "x\uD83D\uDE00y",
            "\uD800z\uDC00",
        ];
        foreach (string sequence in sequences)
        {
            Check(sequence);
        }

        return cases;
    }

    private static int VerifyConstrainedByteView()
    {
        int checks = 0;
        void Expect(bool condition, string message)
        {
            checks++;
            Require(condition, message);
        }

        byte[] comment = ScannerUTF8.Encode("/** @type {string} */");
        byte[] tail = ScannerUTF8.Encode("\nconst tail = 1;");
        byte[] raw = [0xFF, (byte)' ', .. comment, .. tail];
        int commentStart = 2;
        int commentEnd = commentStart + comment.Length;
        int limitedEnd = commentEnd - 2;

        var scanner = new Scanner();
        scanner.SetTextBytes(raw);
        string originalText = scanner.Text();
        SourceTextBytes fullView = scanner.SourceBytes();
        Expect(fullView.Length == raw.Length && fullView.AsSpan().SequenceEqual(raw), "initial raw view mismatch");

        Expect(ThrowsArgumentOutOfRange(() => scanner.SetTextEnd(-1)), "negative end was accepted");
        Expect(ThrowsArgumentOutOfRange(() => scanner.SetTextEnd(raw.Length + 1)), "oversized end was accepted");
        Expect(scanner.SourceBytes().Length == raw.Length, "invalid end changed the active view");

        scanner.SetTextEnd(limitedEnd);
        Expect(scanner.SourceBytes().Length == limitedEnd, "bounded view length mismatch");
        Expect(scanner.SourceBytes().Span.SequenceEqual(raw.AsSpan(0, limitedEnd)), "bounded view bytes mismatch");
        Expect(ReferenceEquals(scanner.Text(), originalText), "bounded view replaced scanner text");
        scanner.ResetPos(limitedEnd);
        Expect(scanner.CanFollowJSDocAt(), "at-sign EOF boundary check mismatch");

        scanner.ResetPos(commentStart + 3);
        int tokenCount = 0;
        while (true)
        {
            Kind token = scanner.ScanJSDocToken();
            if (token == Kind.EndOfFile)
            {
                break;
            }

            Expect(scanner.TokenStart() >= commentStart + 3 && scanner.TokenEnd() <= limitedEnd,
                $"JSDoc token escaped bounded view: {scanner.TokenStart()}..{scanner.TokenEnd()}");
            tokenCount++;
        }

        Expect(tokenCount > 0, "bounded JSDoc scan produced no tokens");
        Expect(scanner.TokenFullStart() == limitedEnd && scanner.TokenEnd() == limitedEnd,
            "bounded JSDoc scan did not stop at end - 2");
        Expect(scanner.CanFollowJSDocAt(), "at-sign check read beyond bounded end");
        Expect(scanner.ScanJSDocCommentTextToken(inBackticks: false) == Kind.EndOfFile,
            "comment-text scan did not stop at bounded end");

        byte[] directiveBytes = Encoding.ASCII.GetBytes("// @ts-ignore\nconst value = 1;");
        var directiveScanner = new Scanner();
        directiveScanner.SetTextBytes(directiveBytes);
        directiveScanner.SetTextEnd(6);
        directiveScanner.SetSkipTrivia(false);
        directiveScanner.ResetTokenState(0);
        Expect(directiveScanner.Scan() == Kind.SingleLineCommentTrivia, "bounded directive scan token mismatch");
        Expect(directiveScanner.CommentDirectives().Count == 0,
            "comment directive scan read beyond the bounded source end");
        directiveScanner.SetTextBytes(directiveBytes);
        directiveScanner.SetSkipTrivia(false);
        directiveScanner.ResetTokenState(0);
        Expect(directiveScanner.Scan() == Kind.SingleLineCommentTrivia && directiveScanner.CommentDirectives().Count == 1,
            "full directive scan did not recognize the positive control");

        byte[] invalidBounded = [0xFF, .. Encoding.ASCII.GetBytes("trailing source that must stay hidden")];
        var binaryScanner = new Scanner();
        binaryScanner.SetTextBytes(invalidBounded);
        binaryScanner.SetTextEnd(1);
        binaryScanner.ResetTokenState(0);
        Expect(binaryScanner.Scan() == Kind.NonTextFileMarkerTrivia, "bounded invalid-byte token mismatch");
        Expect(binaryScanner.TokenEnd() == 1 && binaryScanner.SourceBytes().Length == 1,
            "invalid-byte fallback escaped the bounded source end");

        scanner.SetTextEnd(raw.Length);
        Expect(scanner.SourceBytes().Length == raw.Length && scanner.SourceBytes()[0] == 0xFF,
            "restoring the source end lost original raw bytes");
        scanner.SetTextBytes(raw);
        scanner.SetTextEnd(limitedEnd);
        scanner.SetText("replacement");
        Expect(fullView.Length == raw.Length && fullView[0] == 0xFF && fullView.AsSpan().SequenceEqual(raw),
            "captured full view changed after constrain and replacement");
        return checks;
    }

    private static int VerifyStateRestoration()
    {
        int checks = 0;
        void Expect(bool condition, string message)
        {
            checks++;
            Require(condition, message);
        }

        const string comment = "/** @type {string} */";
        string source = "identifier " + comment + "\nconst value = 1;";
        int commentStart = source.IndexOf("/**", StringComparison.Ordinal);
        int commentEnd = commentStart + comment.Length;
        SourceFile file = CreateSourceFile(source, CoreScriptKind.TS, "/docperf/state.ts");
        Parser parser = Parser.CreateJSDocParser(file);

        Require(parser.NextToken() == Kind.Identifier, "initial identifier token mismatch");
        ScannerState savedState = parser.Scanner.Mark();
        Kind savedToken = parser.Token;
        NodeFlags savedContextFlags = parser.ContextFlags;
        ParsingContexts savedParsingContexts = parser.ParsingContexts;
        bool savedHasParseError = parser.HasParseError;
        bool savedAwaitIdentifier = parser.StatementHasAwaitIdentifier;
        bool savedDiagnosticsAllocated = parser.ParseDiagnosticsIsAllocated;
        int savedDiagnosticsCount = parser.ParseDiagnostics.Count;
        int savedJSDocDiagnosticsCount = parser.JSDocDiagnostics.Count;
        string sourceTextReference = parser.SourceText;
        string scannerTextReference = parser.Scanner.Text();
        SourceTextBytes savedBytes = parser.Scanner.SourceBytes();

        Node? parsed = parser.ParseJSDocComment(parent: null, commentStart, commentEnd, commentStart);
        Expect(parsed is not null && parsed.Pos() == commentStart && parsed.End() == commentEnd,
            "state restoration parse produced the wrong comment span");
        Expect(ReferenceEquals(parser.SourceText, sourceTextReference), "parser SourceText was replaced");
        Expect(ReferenceEquals(parser.Scanner.Text(), scannerTextReference), "scanner Text was replaced");
        Expect(parser.Token == savedToken, "parser Token was not restored");
        Expect(parser.ContextFlags == savedContextFlags, "parser ContextFlags were not restored");
        Expect(parser.ParsingContexts == savedParsingContexts, "parser ParsingContexts were not restored");
        Expect(parser.HasParseError == savedHasParseError, "parser HasParseError was not restored");
        Expect(parser.StatementHasAwaitIdentifier == savedAwaitIdentifier,
            "parser StatementHasAwaitIdentifier was not restored");
        Expect(parser.ParseDiagnosticsIsAllocated == savedDiagnosticsAllocated,
            "parse diagnostic allocation marker was not restored");
        Expect(parser.ParseDiagnostics.Count == savedDiagnosticsCount, "parse diagnostics were not restored");
        Expect(parser.JSDocDiagnostics.Count == savedJSDocDiagnosticsCount, "JSDoc diagnostics were not restored");

        ScannerState restored = parser.Scanner.Mark();
        checks += RequireScannerStateEqual(restored, savedState);
        SourceTextBytes restoredBytes = parser.Scanner.SourceBytes();
        Expect(restoredBytes.Length == savedBytes.Length
            && restoredBytes.AsSpan().SequenceEqual(savedBytes.AsSpan()),
            "scanner source view was not restored");
        return checks;
    }

    private static void VerifyRawInvalidByteOffsets()
    {
        byte[] prefix = [0xFF, (byte)' '];
        byte[] commentBytes =
        [
            .. Encoding.ASCII.GetBytes("/** "),
            0xFF,
            .. Encoding.ASCII.GetBytes(" @param {string} name */"),
        ];
        byte[] suffix = [.. Encoding.ASCII.GetBytes("\nconst value = 1;")];
        byte[] raw = [.. prefix, .. commentBytes, .. suffix];
        string decoded = ScannerUTF8.Decode(raw);
        int commentStart = prefix.Length;
        int commentEnd = commentStart + commentBytes.Length;

        var parser = new Parser();
        parser.InitializeState(decoded, CoreScriptKind.JS);
        parser.Scanner.SetTextBytes(raw);
        string sourceTextReference = parser.SourceText;
        Node parsed = parser.ParseJSDocComment(parent: null, commentStart, commentEnd, commentStart)
            ?? throw new InvalidOperationException("invalid-byte JSDoc parse returned null");
        Require(parsed.Pos() == commentStart && parsed.End() == commentEnd,
            $"invalid-byte root span mismatch: {parsed.Pos()}..{parsed.End()} != {commentStart}..{commentEnd}");

        NodeList? tags = (parsed as JSDoc)?.Tags;
        Node? parameterTag = null;
        if (tags?.Nodes is { } tagNodes)
        {
            foreach (Node tag in tagNodes)
            {
                if (tag.Kind == Kind.JSDocParameterTag)
                {
                    parameterTag = tag;
                    break;
                }
            }
        }

        int expectedTagPos = commentStart + 6;
        parameterTag = parameterTag
            ?? throw new InvalidOperationException("invalid-byte JSDoc parameter tag was not created");
        Require(parameterTag.Pos() == expectedTagPos,
            $"invalid-byte tag offset mismatch: expected {expectedTagPos}, got {parameterTag.Pos()}");
        Require(parameterTag.End() <= commentEnd, "invalid-byte tag escaped comment end");
        Require(ReferenceEquals(parser.SourceText, sourceTextReference), "invalid-byte parse replaced SourceText");
        Require(parser.Scanner.SourceBytes().Length == raw.Length
            && parser.Scanner.SourceBytes().AsSpan().SequenceEqual(raw),
            "invalid-byte parse changed original raw source bytes");
    }

    private static AllocationReport VerifyAllocationGates()
    {
        string largeScannerText = new string('x', AllocationPrefixLength) + "/** @type {string} */";
        byte[] scannerBytes = ScannerUTF8.Encode(largeScannerText);
        var scanner = new Scanner();
        scanner.SetTextBytes(scannerBytes);
        int limitedEnd = scannerBytes.Length - 2;

        for (int index = 0; index < 32; index++)
        {
            scanner.SetTextEnd(limitedEnd);
            scanner.ResetPos(limitedEnd - 1);
            Require(scanner.ScanJSDocToken() == Kind.WhitespaceTrivia, "scanner allocation warmup token mismatch");
            Require(scanner.CanFollowJSDocAt(), "scanner allocation warmup boundary mismatch");
            _ = scanner.SourceBytes();
        }

        int scannerChecksum = 0;
        long scannerBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < ScannerAllocationCalls; index++)
        {
            scanner.SetTextEnd(limitedEnd);
            scanner.ResetPos(limitedEnd - 1);
            scannerChecksum += (int)scanner.ScanJSDocToken();
            scannerChecksum += scanner.CanFollowJSDocAt() ? 1 : 0;
            scannerChecksum += scanner.SourceBytes().Length;
        }
        long scannerAllocated = GC.GetAllocatedBytesForCurrentThread() - scannerBefore;
        Require(scannerChecksum != 0, "scanner allocation loop checksum was empty");
        Require(scannerAllocated == 0,
            $"bounded scanner view allocated {scannerAllocated} bytes over {ScannerAllocationCalls} calls, expected 0");

        const string comment = "/** @type {string} */";
        string source = new string(' ', AllocationPrefixLength) + comment + "\nconst value = 1;";
        SourceFile file = CreateSourceFile(source, CoreScriptKind.TS, "/docperf/allocation.ts");
        Parser parser = Parser.CreateJSDocParser(file);
        int commentStart = AllocationPrefixLength;
        int commentEnd = commentStart + comment.Length;
        for (int index = 0; index < 4; index++)
        {
            Node? warm = parser.ParseJSDocComment(parent: null, commentStart, commentEnd, commentStart);
            Require(warm is not null && warm.End() == commentEnd, "JSDoc allocation warmup mismatch");
        }

        int commentChecksum = 0;
        long commentBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < AllocationCommentCopies; index++)
        {
            Node? parsed = parser.ParseJSDocComment(parent: null, commentStart, commentEnd, commentStart);
            commentChecksum += parsed?.End() ?? 0;
        }
        long commentAllocated = GC.GetAllocatedBytesForCurrentThread() - commentBefore;
        Require(commentChecksum == AllocationCommentCopies * commentEnd, "JSDoc allocation checksum mismatch");
        Require(commentAllocated < MaxAllocatedBytesForCommentParses,
            $"ParseJSDocComment allocated {commentAllocated} bytes over {AllocationCommentCopies} calls "
            + $"for a {AllocationPrefixLength}-byte source (gate {MaxAllocatedBytesForCommentParses})");

        return new AllocationReport(scannerAllocated, commentAllocated);
    }

    private static Fixture[] BuildFixtures()
    {
        var fixtures = new List<Fixture>
        {
            new(
                "large-prefix-ts",
                new string(' ', 1 << 16) + "/** @type {string} */\nconst value = 1;",
                CoreScriptKind.TS),
            new(
                "unicode-prefix-js",
                "const 前缀 = \"😀\";\r\n    /**\r\n     * @param {string} name 描述\r\n     * @returns {number}\r\n     */\r\nfunction f(name) { return 1; }",
                CoreScriptKind.JS),
            new(
                "eof-default-js",
                "/** @param {string} [name=source] */const value = source;",
                CoreScriptKind.JS),
            new(
                "boundary-see-url-js",
                "/** @see foo*/://after-comment\nconst target = 1;",
                CoreScriptKind.JS),
            new(
                "boundary-at-js",
                "/** text @ */@deprecated\nconst target = 1;",
                CoreScriptKind.JS),
            new(
                "nested-links-js",
                "/** {@link Foo} and {@linkcode Bar} {@linkplain https://example.com label} */\nconst target = 1;",
                CoreScriptKind.JS),
            new(
                "unicode-whitespace-js",
                "/**\n * \u3000text\u00A0\n * @param {string} name\u3000desc\n */\nfunction f(name) { return name; }",
                CoreScriptKind.JS),
            new(
                "malformed-default-js",
                "/** @param {string} [name=source */const value = 1;",
                CoreScriptKind.JS),
            new(
                "crlf-bom-js",
                "\uFEFF/**\r\n * @param {number} [count=0] 数量\r\n */\r\nconst value = 1;",
                CoreScriptKind.JS),
            new(
                "mixed-comment-ts",
                "/** A */const x=1;\n/** B {@link X} */type Y = string;",
                CoreScriptKind.TS),
            new(
                "unclosed-default-eof-js",
                "/** @param {string} [name=source",
                CoreScriptKind.JS),
        };

        var many = new StringBuilder(new string(' ', 8192));
        many.Append('\n');
        for (int index = 0; index < 48; index++)
        {
            string number = index.ToString(CultureInfo.InvariantCulture);
            switch (index % 3)
            {
                case 0:
                    many.Append("/** Description ").Append(number).Append(". */\n");
                    many.Append("const value").Append(number).Append(" = ").Append(number).Append(";\n");
                    break;
                case 1:
                    many.Append("/** @see Symbol").Append(number).Append(" details. */\n");
                    many.Append("const ref").Append(number).Append(" = value0;\n");
                    break;
                default:
                    many.Append("/** @param {number} [count=").Append(number).Append("] Count ").Append(number).Append(". */\n");
                    many.Append("function fn").Append(number).Append("(count) { return count; }\n");
                    break;
            }
        }
        fixtures.Add(new Fixture("many-comments-ts", many.ToString(), CoreScriptKind.TS));

        var longComment = new StringBuilder("/**\n");
        for (int index = 0; index < 128; index++)
        {
            longComment.Append(" * filler text for line ").Append(index.ToString(CultureInfo.InvariantCulture)).Append("\n");
        }
        longComment.Append(" * @param {string} value the value\n */\nconst value = 'x';");
        fixtures.Add(new Fixture("long-comment-js", longComment.ToString(), CoreScriptKind.JS));
        return fixtures.ToArray();
    }

    private static OracleResponse CaptureCSharp(Fixture fixture)
    {
        string extension = fixture.ScriptKind == CoreScriptKind.TS ? ".ts" : ".js";
        string fileName = "/docperf/" + fixture.Name + extension;
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        SourceFile file = Parser.ParseSourceFile(options, fixture.Source, fixture.ScriptKind);
        return new OracleResponse
        {
            Id = fixture.Name,
            Root = CaptureNode(file, file),
            ParseDiagnostics = CaptureDiagnostics(file.Diagnostics()),
            JsdocDiagnostics = CaptureDiagnostics(file.JSDocDiagnostics()),
        };
    }

    private static NodeSnapshot CaptureNode(SourceFile? file, Node node)
    {
        NodeSnapshot[]? jsdocs = null;
        if (file is not null && (node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            Node[]? resolved = file.ResolveJSDoc(node);
            if (resolved is not null)
            {
                jsdocs = new NodeSnapshot[resolved.Length];
                for (int index = 0; index < resolved.Length; index++)
                {
                    jsdocs[index] = CaptureNode(file: null, resolved[index]);
                }
            }
        }

        var lists = new List<ListSnapshot>();
        CaptureLists(node, lists);
        var children = new List<NodeSnapshot>();
        node.ForEachChild(child =>
        {
            children.Add(CaptureNode(file, child));
            return false;
        });

        string kindString = node.KindString();
        return new NodeSnapshot
        {
            Kind = (int)node.Kind,
            KindName = kindString.StartsWith("Kind", StringComparison.Ordinal) ? kindString[4..] : kindString,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            Text = CaptureText(node),
            Lists = lists.ToArray(),
            Children = children.ToArray(),
            Jsdocs = jsdocs,
        };
    }

    private static string? CaptureText(Node node)
    {
        if (NodeAccessors.LiteralLikeData(node) is { } literal)
        {
            return literal.Text;
        }

        return node switch
        {
            Identifier identifier => identifier.Text,
            PrivateIdentifier privateIdentifier => privateIdentifier.Text,
            JSDocText jsdocText => NodeAccessors.Text(jsdocText),
            JSDocLink jsdocLink => NodeAccessors.Text(jsdocLink),
            JSDocLinkPlain jsdocLinkPlain => NodeAccessors.Text(jsdocLinkPlain),
            JSDocLinkCode jsdocLinkCode => NodeAccessors.Text(jsdocLinkCode),
            _ => null,
        };
    }

    private static void CaptureLists(Node node, List<ListSnapshot> destination)
    {
        if (node.Kind == Kind.JSDoc
            || node.Kind >= Kind.FirstJSDocTagNode && node.Kind <= Kind.LastJSDocTagNode)
        {
            AppendList(destination, "comment", NodeAccessors.CommentList(node));
        }

        switch (node)
        {
            case SourceFile sourceFile:
                AppendList(destination, "statements", sourceFile.Statements);
                break;
            case VariableDeclarationList declarationList:
                AppendList(destination, "declarations", declarationList.Declarations);
                break;
            case JSDoc jsdoc:
                AppendList(destination, "tags", jsdoc.Tags);
                break;
            case JSDocTemplateTag templateTag:
                AppendList(destination, "typeParameters", templateTag.TypeParameters);
                break;
            case JSDocSignature signature:
                AppendList(destination, "typeParameters", signature.TypeParameters);
                AppendList(destination, "parameters", signature.Parameters);
                break;
            case TypeReferenceNode typeReference:
                AppendList(destination, "typeArguments", typeReference.TypeArguments);
                break;
            case TypeLiteralNode typeLiteral:
                AppendList(destination, "members", typeLiteral.Members);
                break;
            case FunctionTypeNode functionType:
                AppendList(destination, "typeParameters", functionType.TypeParameters);
                AppendList(destination, "parameters", functionType.Parameters);
                break;
            case ConstructorTypeNode constructorType:
                AppendList(destination, "typeParameters", constructorType.TypeParameters);
                AppendList(destination, "parameters", constructorType.Parameters);
                break;
            case UnionTypeNode unionType:
                AppendList(destination, "types", unionType.Types);
                break;
            case IntersectionTypeNode intersectionType:
                AppendList(destination, "types", intersectionType.Types);
                break;
            case TupleTypeNode tupleType:
                AppendList(destination, "elements", tupleType.Elements);
                break;
            case NamedImports namedImports:
                AppendList(destination, "elements", namedImports.Elements);
                break;
            case NamedExports namedExports:
                AppendList(destination, "elements", namedExports.Elements);
                break;
        }
    }

    private static void AppendList(List<ListSnapshot> destination, string name, NodeList? list)
    {
        if (list is null)
        {
            return;
        }

        destination.Add(new ListSnapshot
        {
            Name = name,
            Pos = list.Pos(),
            End = list.End(),
            Count = list.Nodes?.Length ?? 0,
            NodesNull = list.Nodes is null,
        });
    }

    private static DiagnosticSnapshot[]? CaptureDiagnostics(IReadOnlyList<Diagnostic>? diagnostics)
    {
        if (diagnostics is null || diagnostics.Count == 0)
        {
            return null;
        }

        var result = new DiagnosticSnapshot[diagnostics.Count];
        for (int index = 0; index < diagnostics.Count; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            result[index] = new DiagnosticSnapshot
            {
                Code = diagnostic.Code(),
                Pos = diagnostic.Pos(),
                End = diagnostic.End(),
            };
        }
        return result;
    }

    private static int RequireScannerStateEqual(ScannerState actual, ScannerState expected)
    {
        (bool Condition, string Message)[] checks =
        [
            (actual.Pos == expected.Pos, "scanner Pos was not restored"),
            (actual.FullStartPos == expected.FullStartPos, "scanner FullStartPos was not restored"),
            (actual.TokenStart == expected.TokenStart, "scanner TokenStart was not restored"),
            (actual.Token == expected.Token, "scanner Token was not restored"),
            (ReferenceEquals(actual.TokenValue, expected.TokenValue), "scanner TokenValue identity was not restored"),
            (actual.TokenFlags == expected.TokenFlags, "scanner TokenFlags were not restored"),
            (ReferenceEquals(actual.CommentDirectives, expected.CommentDirectives),
                "scanner CommentDirectives identity was not restored"),
            (actual.SkipJSDocLeadingAsterisks == expected.SkipJSDocLeadingAsterisks,
                "scanner SkipJSDocLeadingAsterisks was not restored"),
        ];
        foreach ((bool condition, string message) in checks)
        {
            Require(condition, message);
        }
        return checks.Length;
    }

    private static SourceFile CreateSourceFile(string source, CoreScriptKind scriptKind, string fileName)
    {
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        var seed = new Parser();
        SourceFile file = seed.Factory.NewSourceFile(options, source, null, null).AsSourceFile();
        file.ScriptKind = scriptKind;
        return file;
    }

    private static bool ThrowsArgumentOutOfRange(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return true;
        }
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(Options options, Fixture[] fixtures)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-docperf-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = options.TscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/docperfverify\n\n",
                "go 1.27\n\n",
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n",
                "replace github.com/microsoft/TypeScript/tsc => ",
                JsonSerializer.Serialize(replacedPath),
                "\n");
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(
                Path.Combine(options.TscRoot, "go.sum"),
                Path.Combine(temporaryDirectory, "go.sum"),
                overwrite: true);
            File.Copy(
                options.OracleSourcePath,
                Path.Combine(temporaryDirectory, "main.go"),
                overwrite: true);

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "docperf-oracle.exe" : "docperf-oracle");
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

            var requests = new List<OracleRequest>(fixtures.Length);
            foreach (Fixture fixture in fixtures)
            {
                requests.Add(new OracleRequest
                {
                    Id = fixture.Name,
                    Source = fixture.Source,
                    ScriptKind = fixture.ScriptKind == CoreScriptKind.TS ? "TS" : "JS",
                });
            }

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
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"Process '{fileName}' exceeded {timeoutMilliseconds} ms.");
        }

        return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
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
        List<string> moduleCaches = [];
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

    private static Options ParseOptions(string[] args)
    {
        string upstream = Path.Combine(".reference", "TypeScript", "tsc", "internal");
        string oracle = Path.Combine("eng", "verify", "docperf", "upstream-oracle", "main.go");
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length:
                    oracle = args[++index];
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        string internalDirectory = Path.GetFullPath(upstream);
        Require(File.Exists(Path.Combine(internalDirectory, "parser", "jsdoc.go")),
            "Upstream parser/jsdoc.go was not found under --upstream.");
        Require(File.Exists(Path.Combine(internalDirectory, "scanner", "scanner.go")),
            "Upstream scanner/scanner.go was not found under --upstream.");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve the upstream tsc module root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream go.mod was not found.");
        Require(File.Exists(Path.Combine(tscRoot, "go.sum")), "Upstream go.sum was not found.");
        string oracleSourcePath = Path.GetFullPath(oracle);
        Require(File.Exists(oracleSourcePath), "Go oracle source was not found at --oracle.");
        return new Options(tscRoot, oracleSourcePath);
    }

    private static void CompareResponse(OracleResponse expected, OracleResponse actual, string name)
    {
        Require(expected.Id == name, $"Oracle order mismatch at {name}");
        Require(actual.Id == name, $"C# order mismatch at {name}");
        JsonNode? expectedNode = JsonNode.Parse(JsonSerializer.Serialize(expected, JsonOptions));
        JsonNode? actualNode = JsonNode.Parse(JsonSerializer.Serialize(actual, JsonOptions));
        string? difference = FirstDifference(expectedNode, actualNode, "$");
        if (difference is not null)
        {
            throw new InvalidOperationException($"{name}: Go/C# JSDoc AST mismatch at {difference}");
        }
    }

    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        if (expected is null || actual is null)
        {
            return expected is null && actual is null ? null : path;
        }

        if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
        {
            foreach ((string key, JsonNode? expectedValue) in expectedObject)
            {
                if (!actualObject.TryGetPropertyValue(key, out JsonNode? actualValue))
                {
                    return path + "." + key + " (missing)";
                }

                string? difference = FirstDifference(expectedValue, actualValue, path + "." + key);
                if (difference is not null)
                {
                    return difference;
                }
            }

            foreach ((string key, _) in actualObject)
            {
                if (!expectedObject.ContainsKey(key))
                {
                    return path + "." + key + " (unexpected)";
                }
            }

            return null;
        }

        if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
        {
            if (expectedArray.Count != actualArray.Count)
            {
                return $"{path}.length (expected {expectedArray.Count}, actual {actualArray.Count})";
            }

            for (int index = 0; index < expectedArray.Count; index++)
            {
                string? difference = FirstDifference(expectedArray[index], actualArray[index], $"{path}[{index}]");
                if (difference is not null)
                {
                    return difference;
                }
            }

            return null;
        }

        return JsonNode.DeepEquals(expected, actual) ? null : path;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record Fixture(string Name, string Source, CoreScriptKind ScriptKind);

    private sealed record Options(string TscRoot, string OracleSourcePath);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed record AllocationReport(long ScannerBytes, long JSDocBytes);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = string.Empty;
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public NodeSnapshot Root { get; set; } = new();

        public DiagnosticSnapshot[]? ParseDiagnostics { get; set; }

        public DiagnosticSnapshot[]? JsdocDiagnostics { get; set; }
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }

        public string KindName { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public string? Text { get; set; }

        public ListSnapshot[] Lists { get; set; } = [];

        public NodeSnapshot[] Children { get; set; } = [];

        public NodeSnapshot[]? Jsdocs { get; set; }
    }

    private sealed class ListSnapshot
    {
        public string Name { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public int Count { get; set; }

        public bool NodesNull { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }
    }
}
