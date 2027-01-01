// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for Parser/Parser.Jsx.cs.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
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
                + $"{cases.Count(item => item.ExpectDiagnostics)} diagnostic code/range comparisons, "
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
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parsejsx-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "oracle.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod = "module github.com/microsoft/TypeScript/tsc/parsejsxverifier\n\n"
                + "go 1.27\n\n"
                + "require (\n"
                + "\tgithub.com/microsoft/TypeScript/tsc v0.0.0\n"
                + "\tgithub.com/klauspost/cpuid/v2 v2.2.10 // indirect\n"
                + "\tgithub.com/zeebo/xxh3 v1.1.0 // indirect\n"
                + "\tgolang.org/x/sync v0.25.0 // indirect\n"
                + "\tgolang.org/x/text v0.44.0 // indirect\n"
                + ")\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(upstreamPath)
                + "\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string upstreamGoSum = Path.Combine(upstreamRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            List<OracleRequest> requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Source = item.Source,
                ScriptKind = item.ScriptKind,
            }).ToList();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go JSX oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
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
                throw new TimeoutException("The Go JSX oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go JSX oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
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
                VerifyDiagnosticCase(item, response);
                continue;
            }

            Require(
                response.Diagnostics.Count == 0,
                $"Unexpected upstream diagnostics for {item.Id}: "
                    + string.Join(", ", response.Diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));

            Parser parser = CreateParser(item.Source, item.ScriptKind);
            Node actualNode = parser.ParseJsxElementOrSelfClosingElementOrFragment(
                inExpressionContext: true,
                topInvalidNodePosition: -1,
                openingTag: null,
                mustBeUnary: false);
            Require(parser.Token == Kind.EndOfFile, $"Unexpected next token for {item.Id}: {parser.Token}.");
            Require(actualNode.Pos() == 0, $"Root start mismatch for {item.Id}: {actualNode.Pos()}.");
            Require(
                actualNode.End() == Encoding.UTF8.GetByteCount(item.Source),
                $"Root end mismatch for {item.Id}: expected {Encoding.UTF8.GetByteCount(item.Source)}, received {actualNode.End()}.");

            ValidateTree(actualNode, item.Id);
            CanonicalNode expected = FromOracle(response.Initializer!);
            CanonicalNode actual = FromActual(actualNode);
            CompareCanonical(expected, actual, item.Id, "root");
        }
    }

    private static void VerifyDiagnosticCase(OracleCase item, OracleResponse response)
    {
        Require(response.Diagnostics.Count != 0, $"Oracle did not report a diagnostic for {item.Id}.");
        Parser parser = CreateParser(item.Source, item.ScriptKind);
        try
        {
            _ = parser.ParseJsxElementOrSelfClosingElementOrFragment(true, -1, null, false);
        }
        catch (NotSupportedException exception)
        {
            ParseDiagnosticBoundary(exception.Message, out int code, out int pos, out int end);
            OracleDiagnostic expected = response.Diagnostics[0];
            Require(
                code == expected.Code,
                $"Diagnostic code mismatch for {item.Id}: oracle=TS{expected.Code}, actual=TS{code}.");
            Require(
                pos == expected.Pos && end == expected.End,
                $"Diagnostic range mismatch for {item.Id}: oracle={expected.Pos}..{expected.End}, actual={pos}..{end}.");
            return;
        }

        throw new InvalidDataException($"Malformed JSX '{item.Source}' unexpectedly parsed without a diagnostic.");
    }

    private static void ParseDiagnosticBoundary(string message, out int code, out int pos, out int end)
    {
        const string codeMarker = "(TS";
        const string rangeMarker = " at UTF-8 bytes ";
        int codeStart = message.IndexOf(codeMarker, StringComparison.Ordinal);
        if (codeStart < 0)
        {
            throw new InvalidDataException($"Unexpected diagnostic exception format: {message}");
        }

        codeStart += codeMarker.Length;
        int codeEnd = message.IndexOf(rangeMarker, codeStart, StringComparison.Ordinal);
        int dots = codeEnd < 0 ? -1 : message.IndexOf("..", codeEnd + rangeMarker.Length, StringComparison.Ordinal);
        int closeParen = dots < 0 ? -1 : message.IndexOf(')', dots + 2);
        if (codeEnd < 0 || dots < 0 || closeParen < 0)
        {
            throw new InvalidDataException($"Unexpected diagnostic exception format: {message}");
        }

        code = int.Parse(message.AsSpan(codeStart, codeEnd - codeStart), CultureInfo.InvariantCulture);
        int rangeStart = codeEnd + rangeMarker.Length;
        pos = int.Parse(message.AsSpan(rangeStart, dots - rangeStart), CultureInfo.InvariantCulture);
        end = int.Parse(message.AsSpan(dots + 2, closeParen - dots - 2), CultureInfo.InvariantCulture);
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

    private static void ValidateTree(Node root, string caseId)
    {
        Require(root.Parent is null, $"Root parent is not null for {caseId}.");
        var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        _ = ValidateNode(root, expectedParent: null, seen, caseId);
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
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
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
