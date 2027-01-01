// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for Parser/Parser.Jsx.cs.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ParseJsxVerifier;

internal static class Program
{
    private const string ProbeName = "__jsx_probe";
    private const string Prefix = "const " + ProbeName + " =";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamRoot = ResolveUpstreamRoot(args);
            List<OracleCase> cases = BuildCases();
            List<OracleResponse> responses = await RunOracleAsync(upstreamRoot, cases);
            VerifyOracleCases(cases, responses);
            VerifyDependencyDelegation();
            VerifyParserStatePropagation();
            VerifyUnsupportedNeighboringSlices();

            await Console.Out.WriteLineAsync(
                $"PASS {cases.Count(item => !item.ExpectDiagnostics)} Go-oracle JSX/TSX AST comparisons, "
                + $"{cases.Count(item => item.ExpectDiagnostics)} diagnostic code/range/order and recovery comparisons, "
                + "UTF-8 ranges, parent/identity checks, and internal delegate routing");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamRoot(string[] args)
    {
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && requested is null)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        requested ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string candidate = Path.GetFullPath(requested);
        string? internalDirectory = IsInternalDirectory(candidate)
            ? candidate
            : IsInternalDirectory(Path.Combine(candidate, "internal"))
                ? Path.Combine(candidate, "internal")
                : null;
        if (internalDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The --upstream argument must identify a tsc/internal directory containing parser/parser.go.");
        }

        string? root = Directory.GetParent(internalDirectory)?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "go.mod")))
        {
            throw new FileNotFoundException("The upstream tsc root does not contain go.mod.");
        }

        return root;
    }

    private static bool IsInternalDirectory(string path)
    {
        return File.Exists(Path.Combine(path, "parser", "parser.go"));
    }

    private static List<OracleCase> BuildCases()
    {
        return
        [
            new("self-closing-empty", "<Widget/>", "tsx"),
            new("self-closing-space", "<Widget />", "tsx"),
            new("self-closing-attributes", "<Panel title=\"hello\" count={count} enabled />", "tsx"),
            new("attribute-expressions", "<Panel ratio={1 + 2 * 3} label='raw' ok={true && false} />", "tsx"),
            new("attribute-namespaces", "<svg:path xlink:href=\"x\" data-id='y' />", "tsx"),
            new("attribute-jsx-element", "<Panel icon=<Glyph mode=\"solid\" /> />", "tsx"),
            new("attribute-keyword-names", "<label class=\"x\" for=\"field\">text</label>", "tsx"),
            new("spread-attribute", "<Panel enabled {...props} value={value} />", "tsx"),
            new("member-tag", "<UI.Box.Panel />", "tsx"),
            new("this-tag", "<this.View />", "tsx"),
            new("this-element", "<this.View><span>ok</span></this.View>", "tsx"),
            new("hyphen-tag", "<my-element data-id=\"x\" />", "tsx"),
            new("child-expression", "<Panel>{value}</Panel>", "tsx"),
            new("child-spread", "<Panel>{...items}</Panel>", "tsx"),
            new("nested-elements", "<Panel><span>hello</span><br/></Panel>", "tsx"),
            new("multiline-text", "<div>\r\n  leading 😀\r\n  <span>{a + 1}</span>\r\n  trailing\r\n</div>", "tsx"),
            new("empty-expression", "<div>{}</div>", "tsx"),
            new("fragment-empty", "<></>", "tsx"),
            new("fragment-children", "<>\n  text\n  <Tag />\n</>", "tsx"),
            new("nested-fragments", "<><A/><><B /></></>", "tsx"),
            new("unicode-names-and-text", "<组件 名称=\"值\" 表情=\"😀\">你好😀{值}</组件>", "tsx"),
            new("jsx-script-kind", "<Widget title=\"x\"><span>{value}</span></Widget>", "jsx"),
            new("jsx-spread-script-kind", "<Panel {...props}>{value}</Panel>", "jsx"),
            new("diagnostic-unclosed-element", "<div>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-mismatched-closing", "<div></span>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-nested-mismatch", "<div><span></div>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-sibling-elements", "<A/><B/>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-missing-attribute-value", "<A x=/>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-unclosed-fragment", "<><A/>", "tsx", ExpectDiagnostics: true),
            new("diagnostic-malformed-closing-fragment", "<></x>", "tsx", ExpectDiagnostics: true),
        ];
    }

    private static async Task<List<OracleResponse>> RunOracleAsync(
        string upstreamRoot,
        List<OracleCase> cases)
    {
        string templatePath = Path.Combine(AppContext.BaseDirectory, "jsx_oracle_test.go");
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException("The copied Go oracle test source was not found beside the verifier assembly.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsejsx-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string oracleTestPath = Path.Combine(temporaryDirectory, "jsx_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");

            File.Copy(templatePath, oracleTestPath);
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            List<OracleRequest> requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Source = item.Source,
                ScriptKind = item.ScriptKind,
            }).ToList();
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(requests, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string parserDirectory = Path.Combine(upstreamRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_jsx_oracle_test.go")] = oracleTestPath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(overlay),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var startInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("TSCS_GO1274") ?? "go",
                WorkingDirectory = upstreamRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSJsxOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_JSX_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_JSX_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go JSX oracle.");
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
                throw new TimeoutException("The Go JSX oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go JSX oracle failed with exit code {process.ExitCode}:{Environment.NewLine}"
                    + $"{TrimOutput(stderr)}{Environment.NewLine}{TrimOutput(stdout)}");
            }

            string output = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(output, JsonOptions);
            if (responses is null || responses.Count != cases.Count)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {responses?.Count ?? 0} responses for {cases.Count} requests.");
            }

            return responses;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static void VerifyOracleCases(List<OracleCase> cases, List<OracleResponse> responses)
    {
        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase item = cases[index];
            OracleResponse response = responses[index];
            Require(response.Id == item.Id, $"Oracle response order mismatch: expected {item.Id}, received {response.Id}.");
            Require(response.Initializer is not null, $"Oracle did not return an initializer for {item.Id}.");
            if (item.ExpectDiagnostics)
            {
                Require(response.Diagnostics.Count != 0, $"Oracle did not report a diagnostic for {item.Id}.");
            }
            else
            {
                Require(
                    response.Diagnostics.Count == 0,
                    $"Unexpected upstream diagnostics for {item.Id}: "
                        + string.Join(", ", response.Diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));
            }

            Parser parser = CreateParser(item.Source, item.ScriptKind);
            Node actualNode = parser.ParseJsxElementOrSelfClosingElementOrFragment(
                inExpressionContext: true,
                topInvalidNodePosition: -1,
                openingTag: null,
                mustBeUnary: false);
            int treeCount = ValidateTree(actualNode, item.Id);
            Require(actualNode.Pos() == 0, $"Root start mismatch for {item.Id}: {actualNode.Pos()}.");
            if (!item.ExpectDiagnostics)
            {
                Require(parser.Token == Kind.EndOfFile, $"Unexpected next token for {item.Id}: {parser.Token}.");
                Require(
                    actualNode.End() == Encoding.UTF8.GetByteCount(item.Source),
                    $"Root end mismatch for {item.Id}: expected {Encoding.UTF8.GetByteCount(item.Source)}, received {actualNode.End()}.");
            }

            CanonicalNode expected = FromOracle(response.Initializer!);
            CanonicalNode actual = FromActual(actualNode);
            CompareCanonical(expected, actual, item.Id, "root");
            CompareDiagnostics(response.Diagnostics, parser.ParseDiagnostics, item.Id);
            StateSnapshot actualState = SnapshotState(parser, treeCount);
            CompareJson(response.State, actualState, $"{item.Id} parser state");
        }
    }

    private static void CompareDiagnostics(
        List<OracleDiagnostic> expected,
        IReadOnlyList<Diagnostic> actual,
        string caseId)
    {
        string expectedText = string.Join(", ", expected.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
        string actualText = string.Join(", ", actual.Select(diagnostic => $"TS{diagnostic.Code()}@{diagnostic.Pos()}..{diagnostic.End()}"));
        Require(
            expected.Count == actual.Count,
            $"Diagnostic count mismatch for {caseId}: oracle=[{expectedText}], actual=[{actualText}].");
        for (int index = 0; index < expected.Count; index++)
        {
            OracleDiagnostic oracle = expected[index];
            Diagnostic diagnostic = actual[index];
            Require(
                diagnostic.Code() == oracle.Code
                    && diagnostic.Pos() == oracle.Pos
                    && diagnostic.End() == oracle.End,
                $"Diagnostic mismatch for {caseId} at index {index}: "
                    + $"oracle=TS{oracle.Code}@{oracle.Pos}..{oracle.End}, "
                    + $"actual=TS{diagnostic.Code()}@{diagnostic.Pos()}..{diagnostic.End()}; "
                    + $"oracle=[{expectedText}], actual=[{actualText}].");
        }
    }

    private static StateSnapshot SnapshotState(Parser parser, int treeCount)
    {
        return new StateSnapshot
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
        };
    }

    private static Parser CreateParser(string source, string scriptKind)
    {
        var parser = new Parser();
        ScriptKind kind = scriptKind switch
        {
            "tsx" => ScriptKind.TSX,
            "jsx" => ScriptKind.JSX,
            _ => throw new ArgumentOutOfRangeException(nameof(scriptKind)),
        };
        parser.InitializeState(source, kind);
        Require(parser.NextToken() == Kind.LessThanToken, $"Initial JSX token mismatch for '{source}'.");
        return parser;
    }

    private static int ValidateTree(Node root, string caseId)
    {
        Require(root.Parent is null, $"Root parent is not null for {caseId}.");
        var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        return ValidateNode(root, expectedParent: null, seen, caseId);
    }

    private static int ValidateNode(Node node, Node? expectedParent, HashSet<Node> seen, string caseId)
    {
        Require(ReferenceEquals(node.Parent, expectedParent), $"Parent pointer mismatch for {node.Kind} in {caseId}.");
        Require(seen.Add(node), $"Duplicate node identity for {node.Kind} in {caseId}.");
        int count = 1;
        node.ForEachChild(child =>
        {
            count += ValidateNode(child, node, seen, caseId);
            return false;
        });
        return count;
    }

    private static CanonicalNode FromOracle(OracleNode node)
    {
        return new CanonicalNode
        {
            Kind = node.Kind,
            KindName = node.KindName,
            Pos = node.Pos,
            End = node.End,
            Flags = node.Flags,
            TokenFlags = node.TokenFlags,
            Text = node.Text,
            ContainsOnlyTriviaWhiteSpaces = node.ContainsOnlyTriviaWhiteSpaces,
            Children = node.Children.Select(FromOracle).ToList(),
        };
    }

    private static CanonicalNode FromActual(Node node)
    {
        var result = new CanonicalNode
        {
            Kind = (int)node.Kind,
            KindName = node.KindString(),
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            Children = [],
        };

        if (node is ILiteralLikeNodeBase literal)
        {
            result.TokenFlags = (int)literal.TokenFlags;
            result.Text = literal.Text;
        }
        else if (node.Kind is Kind.Identifier or Kind.PrivateIdentifier or Kind.MetaProperty or Kind.JsxNamespacedName)
        {
            result.Text = NodeAccessors.Text(node);
        }

        if (node is JsxText jsxText)
        {
            result.ContainsOnlyTriviaWhiteSpaces = jsxText.ContainsOnlyTriviaWhiteSpaces;
        }

        node.ForEachChild(child =>
        {
            result.Children.Add(FromActual(child));
            return false;
        });
        return result;
    }

    private static void CompareCanonical(CanonicalNode expected, CanonicalNode actual, string caseId, string path)
    {
        CompareValue(expected.Kind, actual.Kind, caseId, path, "kind");
        CompareValue(expected.Pos, actual.Pos, caseId, path, "pos");
        CompareValue(expected.End, actual.End, caseId, path, "end");
        CompareValue(expected.Flags, actual.Flags, caseId, path, "flags");
        CompareValue(expected.TokenFlags, actual.TokenFlags, caseId, path, "tokenFlags");
        if (!string.Equals(expected.Text, actual.Text, StringComparison.Ordinal))
        {
            throw Mismatch(caseId, path, "text", expected.Text ?? "<null>", actual.Text ?? "<null>");
        }

        if (expected.ContainsOnlyTriviaWhiteSpaces != actual.ContainsOnlyTriviaWhiteSpaces)
        {
            throw Mismatch(
                caseId,
                path,
                "containsOnlyTriviaWhiteSpaces",
                expected.ContainsOnlyTriviaWhiteSpaces?.ToString() ?? "<null>",
                actual.ContainsOnlyTriviaWhiteSpaces?.ToString() ?? "<null>");
        }

        if (expected.Children.Count != actual.Children.Count)
        {
            throw Mismatch(
                caseId,
                path,
                "childCount",
                expected.Children.Count.ToString(CultureInfo.InvariantCulture),
                actual.Children.Count.ToString(CultureInfo.InvariantCulture));
        }

        for (int index = 0; index < expected.Children.Count; index++)
        {
            CompareCanonical(expected.Children[index], actual.Children[index], caseId, $"{path}.children[{index}]");
        }
    }

    private static void VerifyDependencyDelegation()
    {
        const string source = "<UI.Box title={a + 1} {...props}>{value}</UI.Box>";
        Parser parser = CreateParser(source, "tsx");
        var calls = new List<string>();
        parser.JsxDependencies = new JsxParseDependencies(
            current =>
            {
                calls.Add("expression");
                return current.ParseBinaryExpressionOrHigher(OperatorPrecedence.Comma);
            },
            current =>
            {
                calls.Add("typeArguments");
                return null;
            },
            (current, _, _, _) =>
            {
                calls.Add("dot");
                return current.ParseIdentifierNameErrorOnUnicodeEscapeSequence();
            });

        _ = parser.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        string[] expectedCalls =
        [
            "dot",
            "typeArguments",
            "expression",
            "expression",
            "expression",
            "dot",
        ];
        Require(calls.SequenceEqual(expectedCalls, StringComparer.Ordinal), "JSX dependency call order mismatch.");
        Require(parser.Token == Kind.EndOfFile, "Delegated JSX parse did not finish at EOF.");

        Parser dotParser = CreateParser("<UI.Box />", "tsx");
        dotParser.JsxDependencies = new JsxParseDependencies(
            current => current.ParseBinaryExpressionOrHigher(OperatorPrecedence.Comma),
            _ => null,
            (_, _, _, _) => throw new InvalidOperationException("dot delegate invoked"));
        Require(
            ThrowsWithMessage(dotParser, "dot delegate invoked"),
            "Dot-side delegate was not invoked for a member tag.");

        Parser expressionParser = CreateParser("<A value={x} />", "tsx");
        expressionParser.JsxDependencies = new JsxParseDependencies(
            _ => throw new InvalidOperationException("expression delegate invoked"),
            _ => null,
            (current, _, _, _) => current.ParseIdentifierNameErrorOnUnicodeEscapeSequence());
        Require(
            ThrowsWithMessage(expressionParser, "expression delegate invoked"),
            "Expression delegate was not invoked for an attribute expression.");

        Parser typeParser = CreateParser("<Generic<T> />", "tsx");
        typeParser.JsxDependencies = new JsxParseDependencies(
            current => current.ParseBinaryExpressionOrHigher(OperatorPrecedence.Comma),
            _ => throw new InvalidOperationException("type argument delegate invoked"),
            (current, _, _, _) => current.ParseIdentifierNameErrorOnUnicodeEscapeSequence());
        Require(
            ThrowsWithMessage(typeParser, "type argument delegate invoked"),
            "Type-argument delegate was not invoked for a generic tag.");
    }

    private static bool ThrowsWithMessage(Parser parser, string expectedMessagePart)
    {
        try
        {
            _ = parser.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        }
        catch (InvalidOperationException exception)
        {
            Require(
                exception.Message.Contains(expectedMessagePart, StringComparison.Ordinal),
                $"Unexpected delegate exception: {exception.Message}");
            return true;
        }

        return false;
    }

    private static void VerifyParserStatePropagation()
    {
        Parser counted = CreateParser("<Panel title=\"x\">{value}</Panel>", "tsx");
        _ = counted.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        Require(counted.IdentifierCount == 4, $"JSX identifier count mismatch: {counted.IdentifierCount}.");

        Parser thisCounted = CreateParser("<this.View />", "tsx");
        _ = thisCounted.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        Require(thisCounted.IdentifierCount == 2, $"JSX 'this' tag identifier count mismatch: {thisCounted.IdentifierCount}.");

        Parser awaitParser = CreateParser("<Panel>{await}</Panel>", "tsx");
        _ = awaitParser.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        Require(awaitParser.StatementHasAwaitIdentifier, "JSX interpolation did not preserve await-identifier state.");

        NodeFlags context = NodeFlags.AwaitContext | NodeFlags.DisallowInContext;
        Parser contextual = CreateParser("<Panel>{value}</Panel>", "tsx");
        contextual.ContextFlags = context;
        Node root = contextual.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        _ = Visit(root, node =>
        {
            Require(
                (node.Flags & context) == context,
                $"JSX node {node.Kind} did not inherit parser context flags.");
            return false;
        });
    }

    private static int Visit(Node node, Func<Node, bool> visitor)
    {
        if (visitor(node))
        {
            return 1;
        }

        int count = 1;
        node.ForEachChild(child =>
        {
            count += Visit(child, visitor);
            return false;
        });
        return count;
    }

    private static void VerifyUnsupportedNeighboringSlices()
    {
        Parser genericParser = CreateParser("<Generic<T> value={x} />", "tsx");
        try
        {
            _ = genericParser.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        }
        catch (NotSupportedException exception)
        {
            Require(
                exception.Message.Contains("ParseTypeArguments is not integrated yet", StringComparison.Ordinal),
                $"Unexpected generic-tag failure: {exception.Message}");
            return;
        }

        throw new InvalidDataException("A TSX generic tag unexpectedly bypassed the type-argument seam.");
    }

    private static InvalidDataException Mismatch(
        string caseId,
        string path,
        string field,
        string expected,
        string actual)
    {
        return new InvalidDataException(
            $"JSX AST mismatch for {caseId} at {path}.{field}: oracle={expected}, actual={actual}.");
    }

    private static void CompareValue<T>(T expected, T actual, string caseId, string path, string field)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw Mismatch(
                caseId,
                path,
                field,
                Convert.ToString(expected, CultureInfo.InvariantCulture) ?? "<null>",
                Convert.ToString(actual, CultureInfo.InvariantCulture) ?? "<null>");
        }
    }

    private static void CompareJson<T>(T expected, T actual, string context)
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

    private sealed record OracleCase(string Id, string Source, string ScriptKind, bool ExpectDiagnostics = false);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string ScriptKind { get; set; } = string.Empty;
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
    }

    private sealed class OracleNode
    {
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int TokenFlags { get; set; }
        public string? Text { get; set; }
        public bool? ContainsOnlyTriviaWhiteSpaces { get; set; }
        public List<OracleNode> Children { get; set; } = [];
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;
        public OracleNode? Initializer { get; set; }
        public StateSnapshot State { get; set; } = new();
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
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

    private sealed class CanonicalNode
    {
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public int TokenFlags { get; set; }
        public string? Text { get; set; }
        public bool? ContainsOnlyTriviaWhiteSpaces { get; set; }
        public List<CanonicalNode> Children { get; set; } = [];
    }
}
