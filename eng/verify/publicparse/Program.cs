// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go,
// .reference/TypeScript/tsc/internal/ast/ast.go,
// .reference/TypeScript/tsc/internal/ast/parseoptions.go, and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: cross-assembly verifier for the public read-only parsing API,
// with static structural baselines generated from the read-only Go production parser.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Parsing;

namespace PublicParseVerifier;

internal static class Program
{
    private const string Usage = "Usage: PublicParseVerifier [--upstream <tsc/internal>]";
    private const NodeFlags JavaScriptFlags = NodeFlags.JavaScriptFile;
    private const NodeFlags JsonFlags = NodeFlags.JavaScriptFile | NodeFlags.JsonFile;

    private const string TsUnicodeExportSource =
        "export const 名字 = \"🦀\";\nexport function add(a: number, b: number): number {\n    return a + b;\n}\n";
    private const string TsxUnicodeSource =
        "const 视图 = <section title=\"名字\">{1 + 2}</section>;\n";
    private const string JsonObjectSource =
        "{\"name\":\"名字\",\"values\":[1,true,null]}\n";
    private const string JsVariableSource = "var answer = 42;";
    private const string TsUnicodeClassSource =
        "export class 模型 {\n    public readonly 名字: string = \"🦀\";\n" +
        "    greet(value: number): number {\n        return value + 1;\n    }\n}\n";
    private const string MissingSemicolonSource = "1 2";
    private const string UnterminatedStringSource = "const x = \"🦀";
    private const string UnicodeDiagnosticSource = "名字 2";

    private static readonly string[] RequiredUpstreamFiles =
    [
        "parser/parser.go",
        "parser/utilities.go",
        "ast/ast.go",
        "ast/ast_generated.go",
        "ast/diagnostic.go",
        "ast/nodeflags.go",
        "ast/parseoptions.go",
        "ast/tokenflags.go",
        "core/languagevariant.go",
        "core/scriptkind.go",
        "core/text.go",
        "diagnostics/diagnostics.go",
    ];

    private static int Main(string[] args)
    {
        try
        {
            (bool showHelp, string? upstreamDirectory) = ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            if (upstreamDirectory is not null)
            {
                VerifyUpstreamInputs(upstreamDirectory);
            }

            int baselineNodes = VerifyGoBaselineFixtures();
            VerifyDiagnostics();
            VerifyStableReadOnlyViews();
            VerifyExplicitFailures();
            Console.WriteLine(FormattableString.Invariant(
                $"PASS public parsing API (6 Go baselines, {baselineNodes} nodes, 3 diagnostics, stable read-only views, explicit failures, AOT-safe)"));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static (bool ShowHelp, string? UpstreamDirectory) ParseArguments(string[] args)
    {
        string? upstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--help":
                case "-h":
                    return (true, null);
                case "--upstream":
                    if (upstream is not null)
                    {
                        throw new ArgumentException($"Duplicate option '--upstream'. {Usage}");
                    }

                    if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
                    {
                        throw new ArgumentException($"Missing value for --upstream. {Usage}");
                    }

                    upstream = Path.GetFullPath(args[++index]);
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, upstream);
    }

    private static void VerifyUpstreamInputs(string upstreamDirectory)
    {
        if (!Directory.Exists(upstreamDirectory))
        {
            throw new DirectoryNotFoundException($"Upstream internal directory not found: {upstreamDirectory}");
        }

        foreach (string relativePath in RequiredUpstreamFiles)
        {
            string path = Path.Combine(upstreamDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Required upstream source not found: {relativePath}");
            }
        }
    }

    private static int VerifyGoBaselineFixtures()
    {
        int nodeCount = 0;
        nodeCount += VerifyBaseline(
            "empty-ts",
            string.Empty,
            "/oracle/empty.ts",
            ScriptKind.TS,
            ExpectedEmptyTree());
        nodeCount += VerifyBaseline(
            "ts-unicode-export",
            TsUnicodeExportSource,
            "/oracle/unicode.ts",
            ScriptKind.TS,
            ExpectedTsUnicodeExportTree());
        nodeCount += VerifyBaseline(
            "tsx-unicode-jsx",
            TsxUnicodeSource,
            "/oracle/view.tsx",
            ScriptKind.TSX,
            ExpectedTsxUnicodeTree());
        nodeCount += VerifyBaseline(
            "json-object",
            JsonObjectSource,
            "/oracle/data.json",
            ScriptKind.JSON,
            ExpectedJsonObjectTree());
        nodeCount += VerifyBaseline(
            "js-variable",
            JsVariableSource,
            "/oracle/variable.js",
            ScriptKind.JS,
            ExpectedJsVariableTree());
        nodeCount += VerifyBaseline(
            "ts-unicode-class",
            TsUnicodeClassSource,
            "/oracle/model.ts",
            ScriptKind.TS,
            ExpectedTsUnicodeClassTree());
        return nodeCount;
    }

    private static int VerifyBaseline(
        string label,
        string sourceText,
        string fileName,
        ScriptKind scriptKind,
        ExpectedNode expectedRoot)
    {
        ParsedSourceFile parsed = SourceParser.ParseSourceFile(sourceText, fileName, scriptKind);
        Check(parsed.FileName == fileName, $"{label}: file name was {Quote(parsed.FileName)}");
        Check(parsed.ScriptKind == scriptKind, $"{label}: script kind was {parsed.ScriptKind}");
        Check(parsed.Diagnostics.Count == 0, $"{label}: expected no diagnostics, got {parsed.Diagnostics.Count}");
        Check(
            parsed.Root.Range == new TextRange(0, Encoding.UTF8.GetByteCount(sourceText)),
            $"{label}: root range was {parsed.Root.Range.Pos}..{parsed.Root.Range.End}");
        return AssertTree(parsed.Root, expectedRoot, label);
    }

    private static void VerifyDiagnostics()
    {
        ParsedSourceFile missingSemicolon = SourceParser.ParseSourceFile(
            MissingSemicolonSource,
            "/oracle/missing.ts",
            ScriptKind.TS);
        _ = AssertTree(missingSemicolon.Root, ExpectedMissingSemicolonTree(), "missing-semicolon");
        ExpectSingleDiagnostic(
            missingSemicolon.Diagnostics,
            code: 1005,
            category: Category.Error,
            range: new TextRange(2, 3),
            message: "';' expected.",
            label: "missing-semicolon");

        ParsedSourceFile unterminated = SourceParser.ParseSourceFile(
            UnterminatedStringSource,
            "/oracle/unterminated.ts",
            ScriptKind.TS);
        _ = AssertTree(unterminated.Root, ExpectedUnterminatedStringTree(), "unterminated-string");
        ExpectSingleDiagnostic(
            unterminated.Diagnostics,
            code: 1002,
            category: Category.Error,
            range: new TextRange(15, 15),
            message: "Unterminated string literal.",
            label: "unterminated-string");

        ParsedSourceFile unicodeDiagnostic = SourceParser.ParseSourceFile(
            UnicodeDiagnosticSource,
            "/oracle/unicode-diagnostic.ts",
            ScriptKind.TS);
        _ = AssertTree(unicodeDiagnostic.Root, ExpectedUnicodeDiagnosticTree(), "unicode-diagnostic");
        ExpectSingleDiagnostic(
            unicodeDiagnostic.Diagnostics,
            code: 1434,
            category: Category.Error,
            range: new TextRange(0, 6),
            message: "Unexpected keyword or identifier.",
            label: "unicode-diagnostic");
    }

    private static void ExpectSingleDiagnostic(
        IReadOnlyList<ParseDiagnostic> diagnostics,
        int code,
        Category category,
        TextRange range,
        string message,
        string label)
    {
        Check(diagnostics.Count == 1, $"{label}: expected 1 diagnostic, got {diagnostics.Count}");
        ParseDiagnostic diagnostic = diagnostics[0];
        Check(diagnostic.Code == code, $"{label}: diagnostic code was {diagnostic.Code}");
        Check(diagnostic.Category == category, $"{label}: diagnostic category was {diagnostic.Category}");
        Check(diagnostic.Range == range, $"{label}: diagnostic range was {diagnostic.Range.Pos}..{diagnostic.Range.End}");
        Check(
            string.Equals(diagnostic.Message, message, StringComparison.Ordinal),
            $"{label}: diagnostic message was {Quote(diagnostic.Message)}");
    }

    private static void VerifyStableReadOnlyViews()
    {
        ParsedSourceFile parsed = SourceParser.ParseSourceFile(
            TsUnicodeExportSource,
            "/oracle/unicode.ts",
            ScriptKind.TS);

        IReadOnlyList<ParsedNode> children = parsed.Root.Children;
        Check(ReferenceEquals(children, parsed.Root.Children), "children collection was not reused");
        Check(children is not ParsedNode[], "children collection exposed its backing array");
        Check(children is IList<ParsedNode> { IsReadOnly: true }, "children collection was not read-only");
        Check(ReferenceEquals(children[0], parsed.Root.Children[0]), "child node view was not reused");
        IReadOnlyList<ParsedNode> nested = children[0].Children;
        Check(ReferenceEquals(nested, children[0].Children), "nested children collection was not reused");
        Check(nested is not ParsedNode[], "nested children collection exposed its backing array");
        Check(nested is IList<ParsedNode> { IsReadOnly: true }, "nested children collection was not read-only");
        ExpectThrows<NotSupportedException>(
            () => ((IList<ParsedNode>)children)[0] = parsed.Root,
            "attempting to replace a child should fail");
        Check(ReferenceEquals(children[0], parsed.Root.Children[0]), "failed child mutation changed the tree view");

        ParsedSourceFile withDiagnostic = SourceParser.ParseSourceFile(
            MissingSemicolonSource,
            "/oracle/missing.ts",
            ScriptKind.TS);
        IReadOnlyList<ParseDiagnostic> diagnostics = withDiagnostic.Diagnostics;
        Check(ReferenceEquals(diagnostics, withDiagnostic.Diagnostics), "diagnostic collection was not reused");
        Check(diagnostics is not ParseDiagnostic[], "diagnostic collection exposed its backing array");
        Check(diagnostics is IList<ParseDiagnostic> { IsReadOnly: true }, "diagnostic collection was not read-only");
        ExpectThrows<NotSupportedException>(
            () => ((IList<ParseDiagnostic>)diagnostics)[0] = default,
            "attempting to replace a diagnostic should fail");
        Check(withDiagnostic.Diagnostics.Count == 1, "failed diagnostic mutation changed the snapshot");
    }

    private static void VerifyExplicitFailures()
    {
        NotSupportedException unsupported = ExpectThrows<NotSupportedException>(
            () => SourceParser.ParseSourceFile("@dec class C {}", "/oracle/decorator.ts", ScriptKind.TS),
            "unmigrated decorator expression should fail explicitly");
        Check(
            unsupported.Message.Contains("Decorator expressions", StringComparison.Ordinal),
            "explicit unsupported failure lost the production parser reason");

        InvalidOperationException unknownKind = ExpectThrows<InvalidOperationException>(
            () => SourceParser.ParseSourceFile(string.Empty, "/oracle/unknown.ts", ScriptKind.Unknown),
            "unknown script kind should be rejected");
        Check(
            unknownKind.Message.Contains("ScriptKind must be specified", StringComparison.Ordinal),
            "unknown script kind lost the production parser reason");

        ExpectThrows<InvalidOperationException>(
            () => SourceParser.ParseSourceFile(string.Empty, "relative.ts", ScriptKind.TS),
            "relative file name should be rejected");
        ExpectThrows<ArgumentNullException>(
            () => SourceParser.ParseSourceFile(null!, "/oracle/null.ts", ScriptKind.TS),
            "null source text should be rejected");
        ExpectThrows<ArgumentNullException>(
            () => SourceParser.ParseSourceFile(string.Empty, null!, ScriptKind.TS),
            "null file name should be rejected");
    }

    private static int AssertTree(ParsedNode actual, ExpectedNode expected, string path)
    {
        Check(actual.Kind == expected.Kind, $"{path}: expected kind {expected.Kind}, actual {actual.Kind}");
        Check(
            actual.Range == new TextRange(expected.Pos, expected.End),
            $"{path}: expected range {expected.Pos}..{expected.End}, actual {actual.Range.Pos}..{actual.Range.End}");
        Check(actual.Flags == expected.Flags, $"{path}: expected flags {expected.Flags}, actual {actual.Flags}");
        Check(
            actual.Children.Count == expected.Children.Length,
            $"{path}: expected {expected.Children.Length} children, actual {actual.Children.Count}");

        int count = 1;
        for (int index = 0; index < expected.Children.Length; index++)
        {
            count += AssertTree(actual.Children[index], expected.Children[index], $"{path}/{index}");
        }

        return count;
    }

    private static ExpectedNode ExpectedEmptyTree()
    {
        return N(
            Kind.SourceFile,
            0,
            0,
            N(Kind.EndOfFile, 0, 0));
    }

    private static ExpectedNode ExpectedTsUnicodeExportTree()
    {
        return N(
            Kind.SourceFile,
            0,
            102,
            N(
                Kind.VariableStatement,
                0,
                29,
                N(Kind.ExportKeyword, 0, 6),
                N(
                    Kind.VariableDeclarationList,
                    6,
                    28,
                    NodeFlags.Const,
                    N(
                        Kind.VariableDeclaration,
                        12,
                        28,
                        N(Kind.Identifier, 12, 19),
                        N(Kind.StringLiteral, 21, 28)))),
            N(
                Kind.FunctionDeclaration,
                29,
                101,
                N(Kind.ExportKeyword, 29, 36),
                N(Kind.Identifier, 45, 49),
                N(
                    Kind.Parameter,
                    50,
                    59,
                    N(Kind.Identifier, 50, 51),
                    N(Kind.NumberKeyword, 52, 59)),
                N(
                    Kind.Parameter,
                    60,
                    70,
                    N(Kind.Identifier, 60, 62),
                    N(Kind.NumberKeyword, 63, 70)),
                N(Kind.NumberKeyword, 72, 79),
                N(
                    Kind.Block,
                    79,
                    101,
                    N(
                        Kind.ReturnStatement,
                        81,
                        99,
                        N(
                            Kind.BinaryExpression,
                            92,
                            98,
                            N(Kind.Identifier, 92, 94),
                            N(Kind.PlusToken, 94, 96),
                            N(Kind.Identifier, 96, 98))))),
            N(Kind.EndOfFile, 101, 102));
    }

    private static ExpectedNode ExpectedTsxUnicodeTree()
    {
        return N(
            Kind.SourceFile,
            0,
            58,
            N(
                Kind.VariableStatement,
                0,
                57,
                N(
                    Kind.VariableDeclarationList,
                    0,
                    56,
                    NodeFlags.Const,
                    N(
                        Kind.VariableDeclaration,
                        5,
                        56,
                        N(Kind.Identifier, 5, 12),
                        N(
                            Kind.JsxElement,
                            14,
                            56,
                            N(
                                Kind.JsxOpeningElement,
                                14,
                                39,
                                N(Kind.Identifier, 16, 23),
                                N(
                                    Kind.JsxAttributes,
                                    23,
                                    38,
                                    N(
                                        Kind.JsxAttribute,
                                        23,
                                        38,
                                        N(Kind.Identifier, 23, 29),
                                        N(Kind.StringLiteral, 30, 38)))),
                            N(
                                Kind.JsxExpression,
                                39,
                                46,
                                N(
                                    Kind.BinaryExpression,
                                    40,
                                    45,
                                    N(Kind.NumericLiteral, 40, 41),
                                    N(Kind.PlusToken, 41, 43),
                                    N(Kind.NumericLiteral, 43, 45))),
                            N(
                                Kind.JsxClosingElement,
                                46,
                                56,
                                N(Kind.Identifier, 48, 55)))))),
            N(Kind.EndOfFile, 57, 58));
    }

    private static ExpectedNode ExpectedJsonObjectTree()
    {
        return N(
            Kind.SourceFile,
            0,
            41,
            JsonFlags,
            N(
                Kind.ExpressionStatement,
                0,
                40,
                JsonFlags,
                N(
                    Kind.ObjectLiteralExpression,
                    0,
                    40,
                    JsonFlags,
                    N(
                        Kind.PropertyAssignment,
                        1,
                        16,
                        JsonFlags,
                        N(Kind.StringLiteral, 1, 7, JsonFlags),
                        N(Kind.StringLiteral, 8, 16, JsonFlags)),
                    N(
                        Kind.PropertyAssignment,
                        17,
                        39,
                        JsonFlags,
                        N(Kind.StringLiteral, 17, 25, JsonFlags),
                        N(
                            Kind.ArrayLiteralExpression,
                            26,
                            39,
                            JsonFlags,
                            N(Kind.NumericLiteral, 27, 28, JsonFlags),
                            N(Kind.TrueKeyword, 29, 33, JsonFlags),
                            N(Kind.NullKeyword, 34, 38, JsonFlags))))),
            N(Kind.EndOfFile, 40, 41, JsonFlags));
    }

    private static ExpectedNode ExpectedJsVariableTree()
    {
        return N(
            Kind.SourceFile,
            0,
            16,
            JavaScriptFlags,
            N(
                Kind.VariableStatement,
                0,
                16,
                JavaScriptFlags,
                N(
                    Kind.VariableDeclarationList,
                    0,
                    15,
                    JavaScriptFlags,
                    N(
                        Kind.VariableDeclaration,
                        3,
                        15,
                        JavaScriptFlags,
                        N(Kind.Identifier, 3, 10, JavaScriptFlags),
                        N(Kind.NumericLiteral, 12, 15, JavaScriptFlags)))),
            N(Kind.EndOfFile, 16, 16, JavaScriptFlags));
    }

    private static ExpectedNode ExpectedTsUnicodeClassTree()
    {
        return N(
            Kind.SourceFile,
            0,
            136,
            N(
                Kind.ClassDeclaration,
                0,
                135,
                N(Kind.ExportKeyword, 0, 6),
                N(Kind.Identifier, 12, 19),
                N(
                    Kind.PropertyDeclaration,
                    21,
                    66,
                    NodeFlags.AwaitContext,
                    N(Kind.PublicKeyword, 21, 32, NodeFlags.AwaitContext),
                    N(Kind.ReadonlyKeyword, 32, 41, NodeFlags.AwaitContext),
                    N(Kind.Identifier, 41, 48, NodeFlags.AwaitContext),
                    N(Kind.StringKeyword, 49, 56),
                    N(Kind.StringLiteral, 58, 65)),
                N(
                    Kind.MethodDeclaration,
                    66,
                    133,
                    NodeFlags.AwaitContext,
                    N(Kind.Identifier, 66, 76, NodeFlags.AwaitContext),
                    N(
                        Kind.Parameter,
                        77,
                        90,
                        N(Kind.Identifier, 77, 82),
                        N(Kind.NumberKeyword, 83, 90)),
                    N(Kind.NumberKeyword, 92, 99),
                    N(
                        Kind.Block,
                        99,
                        133,
                        N(
                            Kind.ReturnStatement,
                            101,
                            127,
                            N(
                                Kind.BinaryExpression,
                                116,
                                126,
                                N(Kind.Identifier, 116, 122),
                                N(Kind.PlusToken, 122, 124),
                                N(Kind.NumericLiteral, 124, 126)))))),
            N(Kind.EndOfFile, 135, 136));
    }

    private static ExpectedNode ExpectedMissingSemicolonTree()
    {
        return N(
            Kind.SourceFile,
            0,
            3,
            N(
                Kind.ExpressionStatement,
                0,
                1,
                NodeFlags.ThisNodeHasError,
                N(Kind.NumericLiteral, 0, 1)),
            N(
                Kind.ExpressionStatement,
                1,
                3,
                N(Kind.NumericLiteral, 1, 3)),
            N(Kind.EndOfFile, 3, 3));
    }

    private static ExpectedNode ExpectedUnterminatedStringTree()
    {
        return N(
            Kind.SourceFile,
            0,
            15,
            N(
                Kind.VariableStatement,
                0,
                15,
                N(
                    Kind.VariableDeclarationList,
                    0,
                    15,
                    NodeFlags.Const,
                    N(
                        Kind.VariableDeclaration,
                        5,
                        15,
                        N(Kind.Identifier, 5, 7),
                        N(Kind.StringLiteral, 9, 15, NodeFlags.ThisNodeHasError)))),
            N(Kind.EndOfFile, 15, 15));
    }

    private static ExpectedNode ExpectedUnicodeDiagnosticTree()
    {
        return N(
            Kind.SourceFile,
            0,
            8,
            N(
                Kind.ExpressionStatement,
                0,
                6,
                NodeFlags.ThisNodeHasError,
                N(Kind.Identifier, 0, 6)),
            N(
                Kind.ExpressionStatement,
                6,
                8,
                N(Kind.NumericLiteral, 6, 8)),
            N(Kind.EndOfFile, 8, 8));
    }

    private static ExpectedNode N(Kind kind, int pos, int end, params ExpectedNode[] children)
    {
        return new ExpectedNode(kind, pos, end, NodeFlags.None, children);
    }

    private static ExpectedNode N(Kind kind, int pos, int end, NodeFlags flags, params ExpectedNode[] children)
    {
        return new ExpectedNode(kind, pos, end, flags, children);
    }

    private static TException ExpectThrows<TException>(Action action, string label)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"{label}: expected {typeof(TException).Name}, got {exception.GetType().Name}: {exception.Message}",
                exception);
        }

        throw new InvalidDataException($"{label}: expected {typeof(TException).Name}, but no exception was thrown");
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Public parsing verification failed: " + message);
        }
    }

    private sealed class ExpectedNode
    {
        internal ExpectedNode(Kind kind, int pos, int end, NodeFlags flags, ExpectedNode[] children)
        {
            Kind = kind;
            Pos = pos;
            End = end;
            Flags = flags;
            Children = children;
        }

        internal Kind Kind { get; }

        internal int Pos { get; }

        internal int End { get; }

        internal NodeFlags Flags { get; }

        internal ExpectedNode[] Children { get; }
    }
}
