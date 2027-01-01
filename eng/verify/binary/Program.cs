// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for Parser/Parser.Binary.cs.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace BinaryVerifier;

internal static class Program
{
    private const string ProbeName = "__binary_probe";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly BinaryExpressionParseDependencies Dependencies = new(
        ParseUnaryExpressionOrHigher,
        ParseType,
        CheckJSSyntax,
        CheckCommonJSModuleIndicator);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamRoot = ResolveUpstreamRoot(args);
            VerifyReScanning();

            List<OracleCase> cases = BuildOracleCases();
            List<OracleResponse> responses = await RunOracleAsync(upstreamRoot, cases);
            VerifyOracleCases(cases, responses);

            VerifyStoppingAndContextRules();
            VerifyDirectEntryIntegration();
            VerifyDependencyInjection();

            await Console.Out.WriteLineAsync(
                $"PASS ReScanGreaterThanToken, {cases.Count} upstream differential binary-expression cases ({cases.Count(item => item.UseDirectEntry)} direct-entry), {cases.Count(item => item.CompareDiagnostics)} Go-diagnostic comparisons, context/ASI rules, direct/dependency entry checks, and callback ordering");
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

        string? internalDirectory = null;
        if (IsInternalDirectory(candidate))
        {
            internalDirectory = candidate;
        }
        else
        {
            string nested = Path.Combine(candidate, "internal");
            if (IsInternalDirectory(nested))
            {
                internalDirectory = nested;
            }
        }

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

    private static void VerifyReScanning()
    {
        (string Text, Kind Expected, int End)[] cases =
        [
            (">", Kind.GreaterThanToken, 1),
            (">=", Kind.GreaterThanEqualsToken, 2),
            (">>", Kind.GreaterThanGreaterThanToken, 2),
            (">>=", Kind.GreaterThanGreaterThanEqualsToken, 3),
            (">>>", Kind.GreaterThanGreaterThanGreaterThanToken, 3),
            (">>>=", Kind.GreaterThanGreaterThanGreaterThanEqualsToken, 4),
        ];

        foreach ((string text, Kind expected, int expectedEnd) in cases)
        {
            Parser parser = CreateParser(text);
            Require(parser.Token == Kind.GreaterThanToken, $"Initial greater-than token mismatch for '{text}'.");
            Require(parser.Scanner.TokenEnd() == 1, $"Initial greater-than end mismatch for '{text}'.");

            Kind actual = parser.ReScanGreaterThanToken();
            Require(actual == expected && parser.Token == expected, $"Re-scan kind mismatch for '{text}': {parser.Token}.");
            Require(parser.Scanner.TokenEnd() == expectedEnd, $"Re-scan end mismatch for '{text}': {parser.Scanner.TokenEnd()}.");
        }

        Parser unchanged = CreateParser("identifier");
        Kind identifier = unchanged.ReScanGreaterThanToken();
        Require(identifier == Kind.Identifier && unchanged.Token == Kind.Identifier, "Re-scan changed a non-greater-than token.");
        Require(unchanged.Scanner.TokenEnd() == 10, "Re-scan changed a non-greater-than token end.");
    }

    private static List<OracleCase> BuildOracleCases()
    {
        return
        [
            new("precedence-add-mul", "a + b * c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-paren", "(a + b) * c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-mul-add", "a * b + c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("assoc-subtract", "a - b - c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("assoc-exponent", "a ** b ** c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("assoc-exponent-mixed", "a * b ** c ** d / e", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-chain", "a || b && c | d ^ e & f == g < h << i + j * k ** m", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-logical", "a && b || c && d", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-equality", "a == b === c != d !== e", WrapperKind.Variable, true, UseDirectEntry: true),
            new("precedence-relational", "a instanceof b in c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("rescan-shift", "a >>> b >> c << d", WrapperKind.Variable, true, UseDirectEntry: true),
            new("rescan-greater-equals", "a >= b > c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("rescan-mixed", "a >= b >> c >>> d", WrapperKind.Variable, true, UseDirectEntry: true),
            new("unary-operands", "a + +b * -c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("unary-parenthesized", "( -a ) ** b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("exponent-unary-rhs", "a ** -b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("exponent-prefix-update", "++a ** b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("postfix-update-exponent", "a++ ** b ** c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("exponent-postfix-update-rhs", "a ** b++", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-simple", "a as T", WrapperKind.Variable, true, UseDirectEntry: true),
            new("satisfies-simple", "a satisfies T", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-prefix-unary", "-a as T", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-chain", "a as T as U", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-satisfies-chain", "a as T satisfies U", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-then-add", "a as T + b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("add-then-as", "a + b as T", WrapperKind.Variable, true, UseDirectEntry: true),
            new("mul-as-add", "a * b as T + c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("as-before-higher-op", "a + b as T * c", WrapperKind.Variable, false, UseDirectEntry: true, ExpectedNextToken: Kind.AsteriskToken),
            new("as-before-equal-exponent", "a ** b as T ** c", WrapperKind.Variable, false, UseDirectEntry: true, ExpectedNextToken: Kind.AsteriskAsteriskToken),
            new("satisfies-before-higher-op", "a + b satisfies T * c", WrapperKind.Variable, false, UseDirectEntry: true, ExpectedNextToken: Kind.AsteriskToken),
            new("satisfies-before-equal-exponent", "a ** b satisfies T ** c", WrapperKind.Variable, false, UseDirectEntry: true, ExpectedNextToken: Kind.AsteriskAsteriskToken),
            new("prefix-update-as-exponent", "++a as T ** b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("literal-bigint", "a + 1_000n ** 2 ** 3", WrapperKind.Variable, true, UseDirectEntry: true),
            new("comment-ranges", "/* lead */ a + /* mid */ b * c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("jsdoc-range", "/** doc */ a + b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("utf8-offsets", "é + \"😀\" * 0x1_f", WrapperKind.Variable, true, UseDirectEntry: true),
            new("linebreak-binary", "a\n+ b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("comment-linebreak-binary", "a /* newline\n*/ >= b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("disallow-in-context", "a + b * c", WrapperKind.ForDisallowIn, true, UseDirectEntry: true),
            new("direct-numeric-literals", "1 + 2 * 3 ** 4", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-string-literals", "\"hello\" + \"😀\"", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-keyword-expressions", "true && false || null", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-this-instanceof", "this instanceof Object", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-contextual-identifiers", "async + await", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-template-literal", "`hello` + name", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-in-operator", "a in b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-mixed-literals", "a + \"x\" * 2n", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-member-non-null-unary", "a.b + c! * -d", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-parenthesized-simple", "(a) * c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-assertion-member", "a.b as T satisfies U", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-call-then-add", "a() + c", WrapperKind.Variable, true, UseDirectEntry: true),
            new("direct-type-assertion-add", "<T>a + b", WrapperKind.Variable, true, UseDirectEntry: true),
            new("diag-invalid-exponent-as", "-a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-as-comment", "/*x*/ -a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-unary", "-a ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-delete", "delete a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-typeof", "typeof a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-void", "void a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-await", "await a as T ** b", WrapperKind.AsyncFunctionVariable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-type-assertion", "<T>a as U ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-type-assertion-comment", "/*x*/ <T>a as U ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-utf8-comment", "/*😀*/ -a as T ** b", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-two-unary", "-a ** -b ** c", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("diag-invalid-exponent-mixed-order", "-a ** <T>b ** c", WrapperKind.Variable, false, UseDirectEntry: true, CompareDiagnostics: true),
            new("js-require-call-binary", "require(\"x\") + 1", WrapperKind.Variable, true, ScriptKind: "js", UseDirectEntry: true),
            new("js-require-precedence-binary", "require(`x`) ** 2 * 3", WrapperKind.Variable, true, ScriptKind: "js", UseDirectEntry: true),
        ];
    }

    private static async Task<List<OracleResponse>> RunOracleAsync(
        string upstreamRoot,
        List<OracleCase> cases)
    {
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("The copied Go oracle source was not found beside the verifier assembly.", oracleSource);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-binary-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "oracle.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod = "module github.com/microsoft/TypeScript/tsc/binaryverifier\n\n"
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

            var requests = cases.Select(item => new OracleRequest
            {
                Id = item.Id,
                Source = item.Source,
                Wrapper = GetWrapper(item.Wrapper).OracleName,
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

            using (var process = new Process { StartInfo = startInfo })
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException("Failed to start the Go binary-expression oracle.");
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
                    throw new TimeoutException("The Go binary-expression oracle did not finish within 60 seconds.");
                }

                string stdout = await stdoutTask;
                string stderr = await stderrTask;
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"Go binary-expression oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
                }

                List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
                if (responses is null || responses.Count != cases.Count)
                {
                    throw new InvalidDataException(
                        $"Go oracle returned {responses?.Count ?? 0} responses for {cases.Count} requests.");
                }

                return responses;
            }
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
            if (item.RequireNoDiagnostics)
            {
                Require(
                    response.Diagnostics.Count == 0,
                    $"Unexpected upstream diagnostics for {item.Id}: "
                        + string.Join(", ", response.Diagnostics.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}")));
            }

            (_, string prefix, _, NodeFlags initialFlags) = GetWrapper(item.Wrapper);

            Parser parser = CreateParser(item.Source, item.ScriptKind, initialFlags);
            Node actualNode = item.UseDirectEntry
                ? parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest)
                : parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
            Require(parser.Token == item.ExpectedNextToken,
                $"Unexpected next token for {item.Id}: expected {item.ExpectedNextToken}, received {parser.Token}.");

            int prefixBytes = Encoding.UTF8.GetByteCount(prefix);
            CanonicalNode expected = FromOracle(response.Initializer!);
            CanonicalNode actual = FromActual(actualNode, prefixBytes);
            CompareCanonical(expected, actual, item.Id, "root");

            if (item.CompareDiagnostics)
            {
                CompareDiagnostics(
                    item,
                    response.Diagnostics,
                    parser.ParseDiagnostics,
                    prefixBytes,
                    Encoding.UTF8.GetByteCount(item.Source));
            }
        }
    }

    private static (string OracleName, string Prefix, string Suffix, NodeFlags InitialFlags) GetWrapper(WrapperKind wrapper)
    {
        return wrapper switch
        {
            WrapperKind.Variable => ("variable", "const " + ProbeName + " =", ";", NodeFlags.None),
            WrapperKind.ForDisallowIn => ("for-disallow-in", "for (const " + ProbeName + " =", "; ; ) {}", NodeFlags.DisallowInContext),
            WrapperKind.AsyncFunctionVariable => (
                "async-function-variable",
                "async function __binary_wrap(){ const " + ProbeName + " =",
                "; }",
                NodeFlags.AwaitContext),
            _ => throw new InvalidOperationException($"Unsupported wrapper {wrapper}."),
        };
    }

    private static void CompareDiagnostics(
        OracleCase item,
        List<OracleDiagnostic> expectedDiagnostics,
        IReadOnlyList<Diagnostic> actualDiagnostics,
        int wrapperPrefixBytes,
        int sourceBytes)
    {
        Require(
            expectedDiagnostics.Count == actualDiagnostics.Count,
            $"Binary diagnostic count mismatch for {item.Id}: "
            + $"Go={FormatDiagnostics(expectedDiagnostics, wrapperPrefixBytes)}, "
            + $"C#={FormatDiagnostics(actualDiagnostics)}");

        for (int index = 0; index < expectedDiagnostics.Count; index++)
        {
            OracleDiagnostic expected = expectedDiagnostics[index];
            Diagnostic actual = actualDiagnostics[index];
            int expectedPos = expected.Pos - wrapperPrefixBytes;
            int expectedEnd = expected.End - wrapperPrefixBytes;
            Require(
                expectedPos >= 0 && expectedEnd >= expectedPos && expectedEnd <= sourceBytes,
                $"Go diagnostic for {item.Id} lies outside the expression source: TS{expected.Code}@{expected.Pos}..{expected.End}.");
            Require(
                actual.Code() == expected.Code && actual.Pos() == expectedPos && actual.End() == expectedEnd,
                $"Binary diagnostic mismatch for {item.Id} at index {index}: "
                + $"Go=TS{expected.Code}@{expectedPos}..{expectedEnd}, "
                + $"C#=TS{actual.Code()}@{actual.Pos()}..{actual.End()}.");
        }
    }

    private static string FormatDiagnostics(List<OracleDiagnostic> diagnostics, int wrapperPrefixBytes)
    {
        return "[" + string.Join(
            ", ",
            diagnostics.Select(diagnostic =>
                $"TS{diagnostic.Code}@{diagnostic.Pos - wrapperPrefixBytes}..{diagnostic.End - wrapperPrefixBytes}")) + "]";
    }

    private static string FormatDiagnostics(IReadOnlyList<Diagnostic> diagnostics)
    {
        return "[" + string.Join(
            ", ",
            diagnostics.Select(diagnostic => $"TS{diagnostic.Code()}@{diagnostic.Pos()}..{diagnostic.End()}")) + "]";
    }

    private static CanonicalNode FromOracle(OracleNode node)
    {
        return new CanonicalNode
        {
            Kind = node.Kind,
            Pos = node.Pos,
            End = node.End,
            Flags = node.Flags,
            TokenFlags = node.TokenFlags,
            Text = node.Text,
            OperatorKind = node.OperatorKind,
            Children = node.Children.Select(FromOracle).ToList(),
        };
    }

    private static CanonicalNode FromActual(Node node, int offset)
    {
        var result = new CanonicalNode
        {
            Kind = (int)node.Kind,
            Pos = offset + node.Pos(),
            End = offset + node.End(),
            Flags = (uint)node.Flags,
            Children = [],
        };

        if (node is ILiteralLikeNodeBase literal)
        {
            result.TokenFlags = (int)literal.TokenFlags;
            result.Text = literal.Text;
        }
        else if (node is Identifier identifier)
        {
            result.Text = identifier.Text;
        }

        switch (node)
        {
            case PrefixUnaryExpression prefix:
                result.OperatorKind = (int)prefix.Operator;
                break;
            case PostfixUnaryExpression postfix:
                result.OperatorKind = (int)postfix.Operator;
                break;
        }

        node.ForEachChild(child =>
        {
            result.Children.Add(FromActual(child, offset));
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

        if (expected.OperatorKind != actual.OperatorKind)
        {
            throw Mismatch(
                caseId,
                path,
                "operatorKind",
                expected.OperatorKind?.ToString(CultureInfo.InvariantCulture) ?? "<null>",
                actual.OperatorKind?.ToString(CultureInfo.InvariantCulture) ?? "<null>");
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
            CompareCanonical(
                expected.Children[index],
                actual.Children[index],
                caseId,
                $"{path}.children[{index}]");
        }
    }

    private static void CompareValue<T>(T expected, T actual, string caseId, string path, string field)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw Mismatch(caseId, path, field, expected?.ToString() ?? "<null>", actual?.ToString() ?? "<null>");
        }
    }

    private static InvalidDataException Mismatch(
        string caseId,
        string path,
        string field,
        string expected,
        string actual)
    {
        return new InvalidDataException(
            $"Binary AST mismatch for {caseId} at {path}.{field}: oracle={expected}, actual={actual}.");
    }

    private static void VerifyStoppingAndContextRules()
    {
        Parser disallowIn = CreateParser("a in b", "ts", NodeFlags.DisallowInContext);
        Node disallowResult = disallowIn.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
        Require(disallowResult.Kind == Kind.Identifier && disallowResult.Pos() == 0 && disallowResult.End() == 1,
            "Disallow-in context did not stop before the in operator.");
        Require(disallowIn.Token == Kind.InKeyword && disallowIn.Scanner.TokenEnd() == 4,
            "Disallow-in context did not leave the in token current.");

        Parser allowIn = CreateParser("a in b");
        Node allowResult = allowIn.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
        Require(allowResult.Kind == Kind.BinaryExpression
            && ((BinaryExpression)allowResult).OperatorToken?.Kind == Kind.InKeyword
            && allowResult.Pos() == 0
            && allowResult.End() == 6,
            "Allowed-in context did not parse the in expression.");
        Require(allowIn.Token == Kind.EndOfFile, "Allowed-in expression did not finish at EOF.");

        VerifyPrecedenceBoundary("a + b * c", OperatorPrecedence.Multiplicative, Kind.Identifier, Kind.PlusToken, 1);
        VerifyPrecedenceBoundary("a + b * c", OperatorPrecedence.Additive, Kind.Identifier, Kind.PlusToken, 1);
        VerifyPrecedenceBoundary("a + b * c", OperatorPrecedence.LogicalOR, Kind.BinaryExpression, Kind.EndOfFile, 9);
        VerifyPrecedenceBoundary("a ** b ** c", OperatorPrecedence.Exponentiation, Kind.BinaryExpression, Kind.EndOfFile, 11);
        VerifyPrecedenceBoundary("a + b", OperatorPrecedence.Highest, Kind.Identifier, Kind.PlusToken, 1);
        VerifyPrecedenceBoundary("a >>>= b", OperatorPrecedence.Lowest, Kind.Identifier, Kind.GreaterThanGreaterThanGreaterThanEqualsToken, 1);

        foreach (string keyword in new[] { "as", "satisfies" })
        {
            string source = "a\n" + keyword + " T";
            Parser parser = CreateParser(source);
            Node result = parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
            Kind expectedToken = keyword == "as" ? Kind.AsKeyword : Kind.SatisfiesKeyword;
            Require(result.Kind == Kind.Identifier && result.Pos() == 0 && result.End() == 1,
                $"Line break did not stop the '{keyword}' assertion expression.");
            Require(parser.Token == expectedToken && parser.HasPrecedingLineBreak(),
                $"Line break did not leave '{keyword}' as the next token.");
        }

        Parser escapedIn = CreateParser("a\n\\u0069n b");
        Node escapedResult = escapedIn.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
        Require(escapedResult.Kind == Kind.Identifier && escapedResult.Pos() == 0 && escapedResult.End() == 1,
            "Line break plus escaped in keyword did not stop binary parsing.");
        Require(escapedIn.Token == Kind.InKeyword
            && escapedIn.HasPrecedingLineBreak()
            && escapedIn.Scanner.HasUnicodeEscape()
            && escapedIn.Scanner.TokenEnd() == 9,
            "Escaped in keyword did not remain current with Unicode escape and line-break flags.");

        NodeFlags contextFlags = NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DisallowInContext;
        Parser contextual = CreateParser("a + b", "ts", contextFlags);
        Node contextualResult = contextual.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies);
        Require(typeof(Node).IsInstanceOfType(contextualResult), "Contextual parse did not produce an AST node.");
        int visited = 0;
        Visit(contextualResult, node =>
        {
            Require((node.Flags & contextFlags) == contextFlags,
                $"Context flags were not propagated to {node.Kind} [{node.Pos()},{node.End()}).");
            visited++;
        });
        Require(visited == 4, $"Contextual binary expression produced {visited} nodes instead of 4.");
    }

    private static void VerifyDirectEntryIntegration()
    {
        Parser identifierParser = CreateParser("a + b * c");
        Node identifierResult = identifierParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(identifierResult.Kind == Kind.BinaryExpression
            && identifierResult.Pos() == 0
            && identifierResult.End() == 9
            && identifierParser.Token == Kind.EndOfFile,
            "Direct binary entry did not parse the ordinary identifier expression.");
        Require(identifierParser.IdentifierCount == 3,
            $"Direct binary entry did not use real identifier parsing; count={identifierParser.IdentifierCount}.");

        Parser awaitParser = CreateParser("async + await");
        _ = awaitParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(awaitParser.StatementHasAwaitIdentifier,
            "Direct binary entry did not preserve NewIdentifier's await-identifier state.");

        Parser restParser = CreateParser("a + b * c");
        int restPos = restParser.NodePos();
        Node left = restParser.ParseIdentifier();
        Node restResult = restParser.ParseBinaryExpressionRest(
            OperatorPrecedence.Lowest,
            left,
            restPos);
        Require(restResult.Kind == Kind.BinaryExpression
            && restResult.Pos() == 0
            && restResult.End() == 9
            && restParser.Token == Kind.EndOfFile,
            "Direct ParseBinaryExpressionRest entry failed for an already parsed identifier.");

        Parser makeParser = CreateParser("a + b");
        Node makeLeft = makeParser.ParseIdentifier();
        Node makeOperator = makeParser.ParseTokenNode();
        Node makeRight = makeParser.ParseIdentifier();
        Node made = makeParser.MakeBinaryExpression(makeLeft, makeOperator, makeRight, 0);
        Require(made.Kind == Kind.BinaryExpression
            && made.Pos() == 0
            && made.End() == 5
            && ReferenceEquals(makeLeft.Parent, made)
            && ReferenceEquals(makeOperator.Parent, made)
            && ReferenceEquals(makeRight.Parent, made),
            "Direct MakeBinaryExpression entry did not finish and parent the binary node.");

        Parser assertionParser = CreateParser("a T");
        Node expression = assertionParser.ParseIdentifier();
        Node typeNode = assertionParser.ParseIdentifier();
        Node asExpression = assertionParser.MakeAsExpression(expression, typeNode);
        Require(asExpression.Kind == Kind.AsExpression
            && asExpression.Pos() == 0
            && asExpression.End() == 3
            && ReferenceEquals(expression.Parent, asExpression)
            && ReferenceEquals(typeNode.Parent, asExpression),
            "Direct MakeAsExpression entry did not finish and parent the assertion node.");

        Parser satisfiesParser = CreateParser("a T");
        Node satisfiesExpressionNode = satisfiesParser.ParseIdentifier();
        Node satisfiesTypeNode = satisfiesParser.ParseIdentifier();
        Node satisfies = satisfiesParser.MakeSatisfiesExpression(satisfiesExpressionNode, satisfiesTypeNode);
        Require(satisfies.Kind == Kind.SatisfiesExpression
            && satisfies.Pos() == 0
            && satisfies.End() == 3
            && ReferenceEquals(satisfiesExpressionNode.Parent, satisfies)
            && ReferenceEquals(satisfiesTypeNode.Parent, satisfies),
            "Direct MakeSatisfiesExpression entry did not finish and parent the assertion node.");

        Parser unaryParser = CreateParser("-a + b");
        Node unaryResult = unaryParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(unaryResult is BinaryExpression unaryBinary
            && unaryBinary.Left is PrefixUnaryExpression
            && unaryBinary.Right?.Kind == Kind.Identifier
            && unaryParser.Token == Kind.EndOfFile,
            "Direct binary entry did not use Primary unary parsing.");

        Parser memberParser = CreateParser("a.b + c");
        Node memberResult = memberParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(memberResult is BinaryExpression memberBinary
            && memberBinary.Left?.Kind == Kind.PropertyAccessExpression
            && memberBinary.Right?.Kind == Kind.Identifier
            && memberParser.Token == Kind.EndOfFile,
            "Direct binary entry did not use Primary member-expression parsing.");

        // Parenthesized operands, calls, update exponentiation, and type assertions are
        // compared through the direct-entry Go-oracle cases.

        Parser nonNullParser = CreateParser("a! + b");
        Node nonNullResult = nonNullParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(nonNullResult is BinaryExpression nonNullBinary
            && nonNullBinary.Left?.Kind == Kind.NonNullExpression
            && nonNullParser.Token == Kind.EndOfFile,
            "Direct binary entry did not use Primary non-null-expression parsing.");

        Parser directAsParser = CreateParser("a as T");
        Node directAs = directAsParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(directAs.Kind == Kind.AsExpression && directAsParser.Token == Kind.EndOfFile,
            "Direct binary entry did not use the integrated type parser for 'as'.");

        Parser directSatisfiesParser = CreateParser("a satisfies T");
        Node directSatisfies = directSatisfiesParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(directSatisfies.Kind == Kind.SatisfiesExpression && directSatisfiesParser.Token == Kind.EndOfFile,
            "Direct binary entry did not use the integrated type parser for 'satisfies'.");

        Parser jsParser = CreateParser("a + b", "js");
        Node jsResult = jsParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(jsResult.Kind == Kind.BinaryExpression
            && jsParser.Token == Kind.EndOfFile
            && jsParser.CommonJSModuleIndicator is null,
            "JavaScript direct entry did not preserve the indicator-free binary path.");

        Parser jsRequireParser = CreateParser("require(\"x\") + 1", "js");
        Node jsRequireResult = jsRequireParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(jsRequireResult is BinaryExpression { Left: CallExpression jsRequireCall }
            && jsRequireParser.Token == Kind.EndOfFile
            && ReferenceEquals(jsRequireParser.CommonJSModuleIndicator, jsRequireCall),
            "JavaScript direct entry did not record the nested require call as the CommonJS indicator.");

        Parser jsDirectMakeParser = CreateParser("module.exports value", "js");
        Node jsDirectLeft = jsDirectMakeParser.ParseLeftHandSideExpressionOrHigher();
        Node jsDirectOperator = jsDirectMakeParser.FinishNode(
            jsDirectMakeParser.Factory.NewToken(Kind.EqualsToken),
            jsDirectLeft.End());
        Node jsDirectRight = jsDirectMakeParser.ParseLeftHandSideExpressionOrHigher();
        Node jsDirectMade = jsDirectMakeParser.MakeBinaryExpression(
            jsDirectLeft,
            jsDirectOperator,
            jsDirectRight,
            0);
        Require(ReferenceEquals(jsDirectMakeParser.CommonJSModuleIndicator, jsDirectMade),
            "Direct MakeBinaryExpression did not record a module.exports assignment indicator.");

        Parser jsInjectedMakeParser = CreateParser("module.exports value", "js");
        Node jsInjectedLeft = jsInjectedMakeParser.ParseLeftHandSideExpressionOrHigher();
        Node jsInjectedOperator = jsInjectedMakeParser.FinishNode(
            jsInjectedMakeParser.Factory.NewToken(Kind.EqualsToken),
            jsInjectedLeft.End());
        Node jsInjectedRight = jsInjectedMakeParser.ParseLeftHandSideExpressionOrHigher();
        Node jsInjectedMade = jsInjectedMakeParser.MakeBinaryExpression(
            jsInjectedLeft,
            jsInjectedOperator,
            jsInjectedRight,
            0,
            CheckCommonJSModuleIndicator);
        Require(ReferenceEquals(jsInjectedMakeParser.CommonJSModuleIndicator, jsInjectedMade),
            "Injected MakeBinaryExpression callback did not record a module.exports assignment indicator.");

        Parser jsAssertionParser = CreateParser("a", "js");
        Node jsExpression = jsAssertionParser.ParseIdentifier();
        ExpectDirectNodeCheckNotSupported(jsAssertionParser, jsExpression, "CheckJSSyntax", checkAsExpression: true);

        Parser jsJSDocParser = CreateParser("a", "js", NodeFlags.JSDoc);
        Node jsJSDocExpression = jsJSDocParser.ParseIdentifier();
        Node jsJSDocAssertion = jsJSDocParser.MakeAsExpression(jsJSDocExpression, jsJSDocExpression);
        Require(jsJSDocAssertion.Kind == Kind.AsExpression,
            "Direct JavaScript syntax path did not preserve the JSDoc/Reparsed early return.");

        Parser jsKnownIndicatorParser = CreateParser("a + b", "js");
        jsKnownIndicatorParser.CommonJSModuleIndicator = jsKnownIndicatorParser.Factory.NewIdentifier("exports");
        Node jsKnownIndicatorResult = jsKnownIndicatorParser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        Require(jsKnownIndicatorResult.Kind == Kind.BinaryExpression
            && jsKnownIndicatorParser.Token == Kind.EndOfFile,
            "Direct JavaScript path did not preserve the existing CommonJS indicator early return.");
    }

    private static void ExpectDirectNodeCheckNotSupported(
        Parser parser,
        Node node,
        string expectedMessage,
        bool checkAsExpression)
    {
        try
        {
            _ = checkAsExpression
                ? parser.MakeAsExpression(node, node)
                : parser.MakeSatisfiesExpression(node, node);
        }
        catch (NotSupportedException exception)
        {
            Require(exception.Message.Contains(expectedMessage, StringComparison.Ordinal),
                $"Expected callback failure containing '{expectedMessage}', received: {exception.Message}");
            return;
        }

        throw new InvalidDataException("A direct JavaScript syntax check unexpectedly succeeded.");
    }

    private static void VerifyPrecedenceBoundary(
        string source,
        OperatorPrecedence precedence,
        Kind expectedKind,
        Kind expectedToken,
        int expectedEnd)
    {
        Parser parser = CreateParser(source);
        Node result = parser.ParseBinaryExpressionOrHigher(precedence, Dependencies);
        Require(result.Kind == expectedKind, $"Boundary kind mismatch for '{source}' at {precedence}: {result.Kind}.");
        Require(result.Pos() == 0 && result.End() == expectedEnd,
            $"Boundary range mismatch for '{source}' at {precedence}: [{result.Pos()},{result.End()}).");
        Require(parser.Token == expectedToken,
            $"Boundary token mismatch for '{source}' at {precedence}: {parser.Token}.");
    }

    private static void VerifyDependencyInjection()
    {
        var events = new List<string>();
        var dependencies = new BinaryExpressionParseDependencies(
            parser =>
            {
                events.Add($"unary:{parser.Token}@{parser.NodePos()}");
                return ParseUnaryExpressionOrHigher(parser);
            },
            parser =>
            {
                events.Add($"type:{parser.Token}@{parser.NodePos()}");
                return ParseType(parser);
            },
            (parser, node) =>
            {
                Require(node is AsExpression or SatisfiesExpression,
                    $"JavaScript syntax callback received {node.Kind} instead of an assertion expression.");
                Require(node.Loc.Pos >= 0 && node.Loc.End >= node.Loc.Pos && node.Parent is null,
                    "JavaScript syntax callback ran before the node was finished.");
                events.Add($"js:{node.Kind}@{node.Pos()}..{node.End()}");
                return CheckJSSyntax(parser, node);
            },
            (parser, node) =>
            {
                var binary = (BinaryExpression)node;
                Require(binary.Left is not null && ReferenceEquals(binary.Left.Parent, binary),
                    "CommonJS callback ran before the binary node finished parenting its children.");
                Require(binary.OperatorToken is not null && ReferenceEquals(binary.OperatorToken.Parent, binary),
                    "CommonJS callback ran before the operator token was parented.");
                Require(binary.Right is not null && ReferenceEquals(binary.Right.Parent, binary),
                    "CommonJS callback ran before the right operand was parented.");
                events.Add($"cjs:{node.Kind}@{node.Pos()}..{node.End()}");
                return CheckCommonJSModuleIndicator(parser, node);
            });

        Parser parser = CreateParser("a + b * c as T");
        Node result = parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, dependencies);
        Require(result.Kind == Kind.AsExpression && parser.Token == Kind.EndOfFile,
            "Injected dependency parse did not produce the expected as expression.");

        string[] expectedEvents =
        [
            "unary:Identifier@0",
            "unary:Identifier@3",
            "unary:Identifier@7",
            "cjs:BinaryExpression@3..9",
            "cjs:BinaryExpression@0..9",
            "type:Identifier@12",
            "js:AsExpression@0..14",
        ];
        Require(events.SequenceEqual(expectedEvents),
            $"Callback order mismatch: {string.Join(", ", events)}.");

        ExpectNullDependency(() => new BinaryExpressionParseDependencies(null!, ParseType, CheckJSSyntax, CheckCommonJSModuleIndicator));
        ExpectNullDependency(() => new BinaryExpressionParseDependencies(ParseUnaryExpressionOrHigher, null!, CheckJSSyntax, CheckCommonJSModuleIndicator));
        ExpectNullDependency(() => new BinaryExpressionParseDependencies(ParseUnaryExpressionOrHigher, ParseType, null!, CheckCommonJSModuleIndicator));
        ExpectNullDependency(() => new BinaryExpressionParseDependencies(ParseUnaryExpressionOrHigher, ParseType, CheckJSSyntax, null!));
        ExpectNullDependency(() => new Parser().ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, null!));
    }

    private static void ExpectNullDependency(Action action)
    {
        try
        {
            action();
        }
        catch (ArgumentNullException)
        {
            return;
        }

        throw new InvalidDataException("A required binary-expression dependency accepted null.");
    }

    private static Parser CreateParser(string source, string scriptKind = "ts", NodeFlags flags = NodeFlags.None)
    {
        ScriptKind kind = scriptKind switch
        {
            "ts" => ScriptKind.TS,
            "tsx" => ScriptKind.TSX,
            "js" => ScriptKind.JS,
            _ => throw new ArgumentOutOfRangeException(nameof(scriptKind)),
        };
        var parser = new Parser();
        parser.InitializeState(source, kind);
        parser.ContextFlags |= flags;
        parser.NextToken();
        return parser;
    }

    private static Node ParseUnaryExpressionOrHigher(Parser parser)
    {
        if (parser.IsUpdateExpression())
        {
            int pos = parser.NodePos();
            Node updateExpression = ParseUpdateExpression(parser);
            if (parser.Token == Kind.AsteriskAsteriskToken)
            {
                return parser.ParseBinaryExpressionRest(
                    Ast.GetBinaryOperatorPrecedence(parser.Token),
                    updateExpression,
                    pos,
                    Dependencies);
            }

            return updateExpression;
        }

        Kind unaryOperator = parser.Token;
        Node simpleUnaryExpression = ParseSimpleUnaryExpression(parser);
        if (parser.Token == Kind.AsteriskAsteriskToken)
        {
            parser.ReportInvalidExponentiationLeftOperand(simpleUnaryExpression, unaryOperator);
        }

        return simpleUnaryExpression;
    }

    private static Node ParseSimpleUnaryExpression(Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
            {
                int pos = parser.NodePos();
                Kind op = parser.Token;
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewPrefixUnaryExpression(op, ParseSimpleUnaryExpression(parser)),
                    pos);
            }
            case Kind.DeleteKeyword:
            {
                int pos = parser.NodePos();
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewDeleteExpression(ParseSimpleUnaryExpression(parser)),
                    pos);
            }
            case Kind.TypeOfKeyword:
            {
                int pos = parser.NodePos();
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewTypeOfExpression(ParseSimpleUnaryExpression(parser)),
                    pos);
            }
            case Kind.VoidKeyword:
            {
                int pos = parser.NodePos();
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewVoidExpression(ParseSimpleUnaryExpression(parser)),
                    pos);
            }
            case Kind.LessThanToken:
            {
                int pos = parser.NodePos();
                parser.ParseExpected(Kind.LessThanToken);
                Node typeNode = ParseType(parser);
                parser.ParseExpected(Kind.GreaterThanToken);
                Node expression = ParseSimpleUnaryExpression(parser);
                return parser.FinishNode(parser.Factory.NewTypeAssertion(typeNode, expression), pos);
            }
            case Kind.AwaitKeyword when parser.InAwaitContext():
            {
                int pos = parser.NodePos();
                parser.NextToken();
                return parser.FinishNode(
                    parser.Factory.NewAwaitExpression(ParseSimpleUnaryExpression(parser)),
                    pos);
            }
            default:
                return ParseUpdateExpression(parser);
        }
    }

    private static Node ParseUpdateExpression(Parser parser)
    {
        int pos = parser.NodePos();
        if (parser.Token == Kind.PlusPlusToken || parser.Token == Kind.MinusMinusToken)
        {
            Kind op = parser.Token;
            parser.NextToken();
            return parser.FinishNode(
                parser.Factory.NewPrefixUnaryExpression(op, ParseLeftHandSideExpression(parser)),
                pos);
        }

        Node expression = ParseLeftHandSideExpression(parser);
        if ((parser.Token == Kind.PlusPlusToken || parser.Token == Kind.MinusMinusToken)
            && !parser.HasPrecedingLineBreak())
        {
            Kind op = parser.Token;
            parser.NextToken();
            return parser.FinishNode(parser.Factory.NewPostfixUnaryExpression(expression, op), pos);
        }

        return expression;
    }

    private static Node ParseLeftHandSideExpression(Parser parser)
    {
        return ParsePrimaryExpression(parser);
    }

    private static Node ParsePrimaryExpression(Parser parser)
    {
        int pos = parser.NodePos();
        switch (parser.Token)
        {
            case Kind.NumericLiteral:
                return FinishLiteral(parser.Factory.NewNumericLiteral(parser.Scanner.TokenValue(), parser.Scanner.TokenFlags()), parser, pos);
            case Kind.BigIntLiteral:
                return FinishLiteral(parser.Factory.NewBigIntLiteral(parser.Scanner.TokenValue(), parser.Scanner.TokenFlags()), parser, pos);
            case Kind.StringLiteral:
                return FinishLiteral(parser.Factory.NewStringLiteral(parser.Scanner.TokenValue(), parser.Scanner.TokenFlags()), parser, pos);
            case Kind.NoSubstitutionTemplateLiteral:
                return FinishLiteral(parser.Factory.NewNoSubstitutionTemplateLiteral(parser.Scanner.TokenValue(), parser.Scanner.TokenFlags()), parser, pos);
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            {
                Node keyword = parser.Factory.NewKeywordExpression(parser.Token);
                parser.NextToken();
                return parser.FinishNode(keyword, pos);
            }
            case Kind.OpenParenToken:
            {
                parser.ParseExpected(Kind.OpenParenToken);
                Node expression = parser.DoInContext(
                    NodeFlags.DisallowInContext,
                    false,
                    static current => current.ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, Dependencies));
                parser.ParseExpected(Kind.CloseParenToken);
                return parser.FinishNode(parser.Factory.NewParenthesizedExpression(expression), pos);
            }
            default:
                if (parser.IsIdentifier())
                {
                    string text = parser.Scanner.TokenValue();
                    parser.NextTokenWithoutCheck();
                    return parser.FinishNode(parser.Factory.NewIdentifier(text), pos);
                }

                throw new NotSupportedException(
                    $"The binary verifier operand parser does not support token {parser.Token} at UTF-8 byte {pos}.");
        }
    }

    private static Node FinishLiteral(Node literal, Parser parser, int pos)
    {
        parser.NextToken();
        return parser.FinishNode(literal, pos);
    }

    private static Node ParseType(Parser parser)
    {
        int pos = parser.NodePos();
        switch (parser.Token)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.ObjectKeyword:
            case Kind.BooleanKeyword:
            case Kind.StringKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            {
                Kind keyword = parser.Token;
                parser.NextToken();
                return parser.FinishNode(parser.Factory.NewKeywordTypeNode(keyword), pos);
            }
            default:
                if (!ParserUtilities.TokenIsIdentifierOrKeyword(parser.Token))
                {
                    throw new NotSupportedException(
                        $"The binary verifier type parser does not support token {parser.Token} at UTF-8 byte {pos}.");
                }

                string text = parser.Scanner.TokenValue();
                parser.NextTokenWithoutCheck();
                Node identifier = parser.FinishNode(parser.Factory.NewIdentifier(text), pos);
                return parser.FinishNode(parser.Factory.NewTypeReferenceNode(identifier, null), pos);
        }
    }

    private static Node CheckJSSyntax(Parser parser, Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        throw new NotSupportedException(
            "The binary verifier does not reproduce JavaScript-only syntax diagnostics; inject CheckJSSyntax from that parser slice.");
    }

    private static Node CheckCommonJSModuleIndicator(Parser parser, Node node)
    {
        return parser.CheckCommonJSModuleIndicator(node);
    }

    private static void Visit(Node node, Action<Node> visitor)
    {
        visitor(node);
        node.ForEachChild(child =>
        {
            Visit(child, visitor);
            return false;
        });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private enum WrapperKind
    {
        Variable,
        ForDisallowIn,
        AsyncFunctionVariable,
    }

    private sealed record OracleCase(
        string Id,
        string Source,
        WrapperKind Wrapper,
        bool RequireNoDiagnostics,
        string ScriptKind = "ts",
        Kind ExpectedNextToken = Kind.EndOfFile,
        bool UseDirectEntry = false,
        bool CompareDiagnostics = false);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public string Wrapper { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = "ts";
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public OracleNode? Initializer { get; set; }

        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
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

        public int? OperatorKind { get; set; }

        public List<OracleNode> Children { get; set; } = [];
    }

    private sealed class CanonicalNode
    {
        public int Kind { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public int TokenFlags { get; set; }

        public string? Text { get; set; }

        public int? OperatorKind { get; set; }

        public List<CanonicalNode> Children { get; set; } = [];
    }
}
