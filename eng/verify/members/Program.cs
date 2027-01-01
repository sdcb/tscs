// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verifies the real production left-hand-side parser path
// against the locked Go parser with exhaustive member, call, type-argument, and template cases.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace MembersVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private sealed record TestCase(
        string Name,
        string Source,
        string ScriptKind = "ts",
        uint ContextFlags = 0);

    private static readonly TestCase[] Cases =
    [
        // Property access, element access, non-null assertions, and optional chains.
        new("member-property", "a.b"),
        new("member-property-chain", "a.b.c"),
        new("member-property-keyword", "a.default"),
        new("member-property-await-context", "a.await", ContextFlags: (uint)NodeFlags.AwaitContext),
        new("member-property-unicode-ident", "/*é*/ É.类型"),
        new("member-property-unicode-escape", "a.\\u0062"),
        new("member-private", "a.#p"),
        new("member-linebreak-before-dot", "a\n.b"),
        new("member-linebreak-after-dot", "a.\nb"),
        new("member-linebreak-after-dot-diagnostic", "a.\nb c"),
        new("member-optional-property", "a?.b"),
        new("member-optional-property-comment", "a?./*é*/b"),
        new("member-optional-property-private-diagnostic", "a?./*é*/#p + 1"),
        new("member-optional-element", "a?.[b]"),
        new("member-decorator-optional-element", "a?.[b]", ContextFlags: (uint)NodeFlags.DecoratorContext),
        new("member-decorator-element", "a[b]", ContextFlags: (uint)NodeFlags.DecoratorContext),
        new("member-element", "a[b]"),
        new("member-element-binary", "a[b + c]"),
        new("member-element-context-clearing", "a[b in c]", ContextFlags: (uint)(NodeFlags.DisallowInContext | NodeFlags.DecoratorContext | NodeFlags.AwaitContext)),
        new("member-element-comma", "a[b, c]"),
        new("member-element-conditional", "a[b ? c : d]"),
        new("member-element-empty-diagnostic", "a[]"),
        new("member-element-missing-close-diagnostic", "a[b"),
        new("member-non-null", "a!"),
        new("member-non-null-linebreak", "a\n!b"),
        new("member-optional-non-null-tail", "a?.b!"),
        new("member-optional-non-null-chain", "a?.b!.c"),
        new("member-optional-multiple-non-null-chain", "a?.b!!!.c"),
        new("member-optional-element-chain", "a?.[b]!.c"),
        new("member-optional-missing-diagnostic", "a?."),
        new("member-optional-non-identifier-diagnostic", "a?.1"),
        new("member-optional-javascript", "a?.b", ScriptKind: "js"),
        new("member-typeargs-javascript-skip", "a<T>", ScriptKind: "js"),
        new("member-typeargs-shift-javascript-skip", "a<<T>>", ScriptKind: "js"),
        new("member-non-null-javascript-diagnostic", "a!", ScriptKind: "js"),
        new("member-new-property", "new a.b"),
        new("member-new-optional-diagnostic", "new a?.b"),
        new("member-new-arguments", "new a(1, 2)"),

        // Type arguments, speculative rewind, rescans, and generic calls.
        new("typeargs-instantiation", "a<T>"),
        new("typeargs-empty", "a<>"),
        new("typeargs-union", "a<T | U, V[]>"),
        new("typeargs-nested-closing-rescan", "a<T<U>>"),
        new("typeargs-rewind-identifier", "a<T> b"),
        new("typeargs-rewind-plus", "a<T> + b"),
        new("typeargs-rewind-bracket", "a<T>[0]"),
        new("typeargs-follow-linebreak", "a<T>\nb"),
        new("typeargs-property-diagnostic", "a<T>.b"),
        new("typeargs-after-non-null", "a!<T>"),
        new("typeargs-after-optional-property", "a?.b<T>"),
        new("typeargs-call", "f<T>(x)"),
        new("typeargs-nested-call", "f<Map<string, T[]>>(x)"),
        new("typeargs-shift-rescan-call", "f<<T>>(x)"),
        new("typeargs-member-call", "obj.m<T>(x)"),
        new("typeargs-linebreak-call", "f<T>\n(x)"),
        new("typeargs-linebreak-identifier", "f<T>\nfoo"),
        new("typeargs-tagged", "tag<T>`x`"),

        // Calls, argument lists, spreads, omitted elements, and context restoration.
        new("call-empty", "f()"),
        new("call-literal", "f(1)"),
        new("call-multiple", "f(1, \"x\", true, null)"),
        new("call-trailing-comma", "f(1, 2,)"),
        new("call-omitted-leading-diagnostic", "f(,x)"),
        new("call-omitted-middle-diagnostic", "f(1,,3)"),
        new("call-missing-comma-diagnostic", "f(a b)"),
        new("call-missing-close-diagnostic", "f(a"),
        new("call-spread", "f(...a, b)"),
        new("call-spread-binary", "f(...a + b, c)"),
        new("call-spread-missing-expression-diagnostic", "f(...)"),
        new("call-nested", "f(g(1), h<T>(2))"),
        new("call-binary-conditional", "f(a + b * c, d ? e : f)"),
        new("call-assignment", "f(x = 1)"),
        new("call-context-clearing", "f(a in b, c)", ContextFlags: (uint)(NodeFlags.DisallowInContext | NodeFlags.DecoratorContext | NodeFlags.AwaitContext)),
        new("call-utf8", "f(/*é*/ 值, \"😀\")"),
        new("call-property-call-chain", "f().g(x).h"),
        new("call-optional-member", "a?.b(c)"),
        new("call-optional-call", "a?.(x)"),
        new("call-optional-element", "a?.[b](c)"),
        new("call-optional-typeargs", "a?.<T>(x)"),
        new("call-optional-chain-complex", "a?.b!.c[0](x)"),

        // Template expressions and tagged templates, including optional chains and generics.
        new("template-no-substitution", "`hello`"),
        new("template-expression", "`a${x}b`"),
        new("template-expression-utf8", "`你好${值 + 1}世界${其他}`"),
        new("template-expression-multiple", "`a${x + 1}b${y ? z : w}c`"),
        new("template-expression-nested", "`a${`b${x}c`}d`"),
        new("tagged-no-substitution", "tag`hello`"),
        new("tagged-substitution", "tag`a${x}b`"),
        new("tagged-utf8-multiple", "标签`你好${值 + 1}世界${其他}`"),
        new("tagged-after-optional-member", "obj?.tag`x`"),
        new("tagged-optional", "tag?.`a${x}b`"),
        new("tagged-optional-member", "obj?.tag<T>`x${y}`"),
        new("tagged-optional-call-chain", "tag?.`x`()"),
        new("tagged-optional-typeargs", "a?.<T>`x${y}`"),
        new("tagged-call-inside-substitution", "tag`a${obj?.x(1)}b`"),
    ];

    public static async Task<int> Main(string[] args)
    {
        var failures = new List<string>();
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            List<GoCaseResult> oracleResults = await RunGoOracleAsync(internalDirectory, Cases);
            if (oracleResults.Count != Cases.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {oracleResults.Count} results; expected {Cases.Length}.");
            }

            int validCount = 0;
            int diagnosticCount = 0;
            for (int index = 0; index < Cases.Length; index++)
            {
                TestCase testCase = Cases[index];
                GoCaseResult oracle = oracleResults[index];
                if (!string.Equals(oracle.Name, testCase.Name, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Oracle case order mismatch at {index}: {oracle.Name} != {testCase.Name}.");
                }

                CSharpResult actual = RunCSharpCase(testCase);
                if (actual.Error is not null)
                {
                    failures.Add($"{testCase.Name}: C# parse failed: {actual.Error}");
                    continue;
                }

                if (!oracle.State.ParentsValid)
                {
                    failures.Add($"{testCase.Name}: Go parent validation failed.");
                }

                Check(testCase.Name, "AST", () => RequireJsonEqual(oracle.Node, actual.Node, $"{testCase.Name} AST"));
                Check(
                    testCase.Name,
                    "diagnostics",
                    () => CompareDiagnostics(oracle.Diagnostics, actual.Diagnostics, testCase.Name));
                Check(
                    testCase.Name,
                    "parser state",
                    () => RequireJsonEqual(oracle.State, actual.State, $"{testCase.Name} parser state"));
                if (oracle.JsDiagnostics.Count != 0)
                {
                    Check(
                        testCase.Name,
                        "JS diagnostics",
                        () => VerifyJsDiagnostics(testCase, oracle.JsDiagnostics));
                }
                if (oracle.Diagnostics.Count != 0 || oracle.JsDiagnostics.Count != 0)
                {
                    diagnosticCount++;
                }
                else
                {
                    validCount++;
                }
            }

            if (failures.Count != 0)
            {
                throw new InvalidDataException(
                    $"{failures.Count} member verification mismatch(es):{Environment.NewLine}"
                    + string.Join(Environment.NewLine, failures));
            }

            Console.WriteLine(
                $"PASS Parser.Members real production path: {validCount} Go-oracle AST/state comparisons "
                + $"(UTF-8 byte offsets, flags, parent identity, lists, templates, factory counters) and "
                + $"{diagnosticCount} parse-diagnostic comparisons with recovered AST/state and ordered UTF-8 ranges.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }

        void Check(string caseName, string label, Action check)
        {
            try
            {
                check();
            }
            catch (Exception exception)
            {
                failures.Add($"{caseName} [{label}]: {exception.Message}");
            }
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
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("parser", "parser.go"),
            "go.mod",
        })
        {
            string expectedPath = relativePath == "go.mod"
                ? Path.Combine(Directory.GetParent(internalDirectory)!.FullName, relativePath)
                : Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(expectedPath))
            {
                throw new FileNotFoundException($"Upstream file not found: {expectedPath}");
            }
        }

        return internalDirectory;
    }

    private static async Task<List<GoCaseResult>> RunGoOracleAsync(string internalDirectory, TestCase[] cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)!.FullName;
        string templatePath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "members",
            "member_oracle_test.go");
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException($"Oracle template not found: {templatePath}");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-members-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string oracleTestPath = Path.Combine(temporaryDirectory, "member_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");

            File.Copy(templatePath, oracleTestPath);
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var input = cases.Select(testCase => new OracleInput(
                testCase.Name,
                testCase.Source,
                testCase.ScriptKind,
                testCase.ContextFlags)).ToArray();
            await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(input, JsonOptions), new UTF8Encoding(false));

            string parserDirectory = Path.Combine(tscRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_member_oracle_test.go")] = oracleTestPath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(overlayPath, JsonSerializer.Serialize(overlay), new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("TSCS_GO1274") ?? "go",
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSMemberOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_MEMBER_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_MEMBER_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}"
                    + $"{TrimOutput(stderr)}{Environment.NewLine}{TrimOutput(stdout)}");
            }

            string output = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<GoCaseResult>>(output, JsonOptions)
                ?? throw new InvalidDataException("Go oracle returned null output.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static CSharpResult RunCSharpCase(TestCase testCase)
    {
        try
        {
            var parser = new Parser();
            ScriptKind scriptKind = testCase.ScriptKind == "js" ? ScriptKind.JS : ScriptKind.TS;
            parser.InitializeState(testCase.Source, scriptKind);
            parser.ContextFlags |= (NodeFlags)testCase.ContextFlags;
            parser.NextToken();
            Node node = parser.ParseLeftHandSideExpressionOrHigher();
            int treeCount = ValidateTree(node, null, new HashSet<Node>(ReferenceEqualityComparer.Instance));
            return new CSharpResult
            {
                Node = SnapshotNode(node),
                State = new StateSnapshot
                {
                    Token = (int)(short)parser.Token,
                    ScannerTokenStart = parser.Scanner.TokenStart(),
                    ScannerTokenEnd = parser.Scanner.TokenEnd(),
                    ScannerTokenFullStart = parser.Scanner.TokenFullStart(),
                    TokenFlags = (long)parser.Scanner.TokenFlags(),
                    SourceFlags = (long)parser.SourceFlags,
                    ContextFlags = (long)parser.ContextFlags,
                    HasParseError = parser.HasParseError,
                    StatementHasAwaitIdentifier = parser.StatementHasAwaitIdentifier,
                    IdentifierCount = parser.IdentifierCount,
                    NodeCount = parser.Factory.NodeCount(),
                    TextCount = parser.Factory.TextCount(),
                    TreeCount = treeCount,
                    ParentsValid = true,
                },
                Diagnostics = SnapshotDiagnostics(parser.ParseDiagnostics),
            };
        }
        catch (Exception exception)
        {
            return new CSharpResult { Error = exception.ToString() };
        }
    }

    private static void VerifyJsDiagnostics(TestCase testCase, List<OracleDiagnostic> expected)
    {
        // Observe the JavaScript diagnostic channel through the production source-file entry.
        SourceFile sourceFile = Parser.ParseSourceFile(default, testCase.Source + ";", ScriptKind.JS);
        CompareDiagnostics(expected, SnapshotDiagnostics(sourceFile.JSDiagnostics()), $"{testCase.Name} JS diagnostics");
        CompareDiagnostics([], SnapshotDiagnostics(sourceFile.Diagnostics()), $"{testCase.Name} source parse diagnostics");
    }

    private static List<DiagnosticSnapshot> SnapshotDiagnostics(IEnumerable<Diagnostic>? diagnostics)
    {
        return diagnostics is null
            ? []
            : diagnostics
                .Select(diagnostic => new DiagnosticSnapshot
                {
                    Code = diagnostic.Code(),
                    Pos = diagnostic.Pos(),
                    End = diagnostic.End(),
                })
                .ToList();
    }

    private static void CompareDiagnostics(
        List<OracleDiagnostic> expected,
        List<DiagnosticSnapshot> actual,
        string caseName)
    {
        string expectedText = string.Join(
            ", ",
            expected.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
        string actualText = string.Join(
            ", ",
            actual.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
        Require(
            expected.Count == actual.Count,
            $"{caseName}: diagnostic count mismatch, Go=[{expectedText}], C#=[{actualText}].");
        for (int index = 0; index < expected.Count; index++)
        {
            OracleDiagnostic oracle = expected[index];
            DiagnosticSnapshot diagnostic = actual[index];
            Require(
                diagnostic.Code == oracle.Code
                    && diagnostic.Pos == oracle.Pos
                    && diagnostic.End == oracle.End,
                $"{caseName}: diagnostic mismatch at index {index}, "
                + $"Go=TS{oracle.Code}@{oracle.Pos}..{oracle.End}, "
                + $"C#=TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}; "
                + $"Go=[{expectedText}], C#=[{actualText}].");
        }
    }

    private static int ValidateTree(Node node, Node? expectedParent, HashSet<Node> seen)
    {
        if (!ReferenceEquals(node.Parent, expectedParent))
        {
            throw new InvalidDataException($"Parent identity mismatch at {node.Kind} {node.Pos()}..{node.End()}.");
        }

        if (!seen.Add(node))
        {
            throw new InvalidDataException($"Node identity reused or cyclic at {node.Kind} {node.Pos()}..{node.End()}.");
        }

        int count = 1;
        node.ForEachChild(child =>
        {
            count += ValidateTree(child, node, seen);
            return false;
        });
        return count;
    }

    private static NodeSnapshot SnapshotNode(Node node)
    {
        var result = new NodeSnapshot
        {
            Kind = (int)(short)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (long)node.Flags,
        };

        switch (node.Kind)
        {
            case Kind.Identifier:
                result.Text = ((Identifier)node).Text;
                break;
            case Kind.PrivateIdentifier:
                result.Text = ((PrivateIdentifier)node).Text;
                break;
            case Kind.StringLiteral:
            {
                var data = (StringLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.NumericLiteral:
            {
                var data = (NumericLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.BigIntLiteral:
            {
                var data = (BigIntLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                break;
            }
            case Kind.NoSubstitutionTemplateLiteral:
            {
                var data = (NoSubstitutionTemplateLiteral)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateHead:
            {
                var data = (TemplateHead)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateMiddle:
            {
                var data = (TemplateMiddle)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.TemplateTail:
            {
                var data = (TemplateTail)node;
                result.Text = data.Text;
                result.TokenFlags = (long)data.TokenFlags;
                result.TemplateFlags = (long)data.TemplateFlags;
                result.RawText = data.RawText;
                break;
            }
            case Kind.PropertyAccessExpression:
            {
                var data = (PropertyAccessExpression)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.QuestionDotToken = SnapshotOptionalNode(data.QuestionDotToken);
                result.Name = SnapshotOptionalNode(data.Name);
                break;
            }
            case Kind.ElementAccessExpression:
            {
                var data = (ElementAccessExpression)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.QuestionDotToken = SnapshotOptionalNode(data.QuestionDotToken);
                result.ArgumentExpression = SnapshotOptionalNode(data.ArgumentExpression);
                break;
            }
            case Kind.CallExpression:
            {
                var data = (CallExpression)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.QuestionDotToken = SnapshotOptionalNode(data.QuestionDotToken);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                result.Arguments = SnapshotList(data.Arguments);
                break;
            }
            case Kind.ExpressionWithTypeArguments:
            {
                var data = (ExpressionWithTypeArguments)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                break;
            }
            case Kind.NonNullExpression:
                result.Expression = SnapshotOptionalNode(((NonNullExpression)node).Expression);
                break;
            case Kind.SpreadElement:
                result.Expression = SnapshotOptionalNode(((SpreadElement)node).Expression);
                break;
            case Kind.NewExpression:
            {
                var data = (NewExpression)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                result.Arguments = SnapshotList(data.Arguments);
                break;
            }
            case Kind.TaggedTemplateExpression:
            {
                var data = (TaggedTemplateExpression)node;
                result.Tag = SnapshotOptionalNode(data.Tag);
                result.QuestionDotToken = SnapshotOptionalNode(data.QuestionDotToken);
                result.TypeArguments = SnapshotList(data.TypeArguments);
                result.Template = SnapshotOptionalNode(data.Template);
                break;
            }
            case Kind.TemplateExpression:
            {
                var data = (TemplateExpression)node;
                result.Head = SnapshotOptionalNode(data.Head);
                result.TemplateSpans = SnapshotList(data.TemplateSpans);
                break;
            }
            case Kind.TemplateSpan:
            {
                var data = (TemplateSpan)node;
                result.Expression = SnapshotOptionalNode(data.Expression);
                result.Literal = SnapshotOptionalNode(data.Literal);
                break;
            }
            case Kind.BinaryExpression:
            {
                var data = (BinaryExpression)node;
                result.Left = SnapshotOptionalNode(data.Left);
                result.OperatorToken = SnapshotOptionalNode(data.OperatorToken);
                result.Right = SnapshotOptionalNode(data.Right);
                break;
            }
            case Kind.ConditionalExpression:
            {
                var data = (ConditionalExpression)node;
                result.Condition = SnapshotOptionalNode(data.Condition);
                result.QuestionToken = SnapshotOptionalNode(data.QuestionToken);
                result.WhenTrue = SnapshotOptionalNode(data.WhenTrue);
                result.ColonToken = SnapshotOptionalNode(data.ColonToken);
                result.WhenFalse = SnapshotOptionalNode(data.WhenFalse);
                break;
            }
            default:
            {
                List<NodeSnapshot>? children = null;
                node.ForEachChild(child =>
                {
                    children ??= [];
                    children.Add(SnapshotNode(child));
                    return false;
                });
                result.Children = children;
                break;
            }
        }

        return result;
    }

    private static NodeSnapshot? SnapshotOptionalNode(Node? node) => node is null ? null : SnapshotNode(node);

    private static ListSnapshot? SnapshotList(NodeList? list)
    {
        if (list is null)
        {
            return null;
        }

        List<NodeSnapshot>? nodes = list.Nodes is null
            ? null
            : list.Nodes.Select(SnapshotNode).ToList();
        return new ListSnapshot
        {
            Pos = list.Pos(),
            End = list.End(),
            Nodes = nodes,
        };
    }

    private static void RequireJsonEqual<T>(T expected, T? actual, string context)
    {
        JsonNode? expectedNode = JsonSerializer.SerializeToNode(expected, JsonOptions);
        JsonNode? actualNode = JsonSerializer.SerializeToNode(actual, JsonOptions);
        if (!JsonNode.DeepEquals(expectedNode, actualNode))
        {
            string expectedText = expectedNode?.ToJsonString() ?? "null";
            string actualText = actualNode?.ToJsonString() ?? "null";
            throw new InvalidDataException(
                $"{context} mismatch.{Environment.NewLine}"
                + $"Go: {TrimOutput(expectedText)}{Environment.NewLine}"
                + $"C#: {TrimOutput(actualText)}");
        }
    }

    private static string TrimOutput(string value)
    {
        const int maximumLength = 6000;
        return value.Length <= maximumLength ? value : value[..maximumLength] + "...";
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record OracleInput(
        string Name,
        string Source,
        string ScriptKind,
        uint ContextFlags);

    private sealed class GoCaseResult
    {
        public string Name { get; set; } = "";
        public NodeSnapshot? Node { get; set; }
        public StateSnapshot State { get; set; } = new();
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
        public List<OracleDiagnostic> JsDiagnostics { get; set; } = [];
    }

    private sealed class CSharpResult
    {
        public string? Error { get; set; }
        public NodeSnapshot? Node { get; set; }
        public StateSnapshot? State { get; set; }
        public List<DiagnosticSnapshot> Diagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
    }

    private sealed class StateSnapshot
    {
        public int Token { get; set; }
        public int ScannerTokenStart { get; set; }
        public int ScannerTokenEnd { get; set; }
        public int ScannerTokenFullStart { get; set; }
        public long TokenFlags { get; set; }
        public long SourceFlags { get; set; }
        public long ContextFlags { get; set; }
        public bool HasParseError { get; set; }
        public bool StatementHasAwaitIdentifier { get; set; }
        public int IdentifierCount { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int TreeCount { get; set; }
        public bool ParentsValid { get; set; }
    }

    private sealed class ListSnapshot
    {
        public int Pos { get; set; }
        public int End { get; set; }
        public List<NodeSnapshot>? Nodes { get; set; }
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public long Flags { get; set; }
        public string? Text { get; set; }
        public long? TokenFlags { get; set; }
        public long? TemplateFlags { get; set; }
        public string? RawText { get; set; }
        public NodeSnapshot? Expression { get; set; }
        public NodeSnapshot? QuestionDotToken { get; set; }
        public NodeSnapshot? QuestionToken { get; set; }
        public NodeSnapshot? Name { get; set; }
        public NodeSnapshot? ArgumentExpression { get; set; }
        public NodeSnapshot? Tag { get; set; }
        public NodeSnapshot? Template { get; set; }
        public NodeSnapshot? Head { get; set; }
        public ListSnapshot? TypeArguments { get; set; }
        public ListSnapshot? Arguments { get; set; }
        public ListSnapshot? TemplateSpans { get; set; }
        public NodeSnapshot? Left { get; set; }
        public NodeSnapshot? OperatorToken { get; set; }
        public NodeSnapshot? Right { get; set; }
        public NodeSnapshot? Condition { get; set; }
        public NodeSnapshot? WhenTrue { get; set; }
        public NodeSnapshot? ColonToken { get; set; }
        public NodeSnapshot? WhenFalse { get; set; }
        public NodeSnapshot? Literal { get; set; }
        public List<NodeSnapshot>? Children { get; set; }
    }
}
