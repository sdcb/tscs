// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: differential verification of Parser.Lists.cs against the read-only Go parser.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ParserListsVerifier;

internal static class Program
{
    private const int ContextCount = (int)ParsingContext.Count;
    private const int KindCount = 65536;
    private const int KindOffset = 32768;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (string upstreamDirectory, string oracleSourcePath) = ParseArguments(args);
            string oracleOutput = await RunUpstreamOracleAsync(upstreamDirectory, oracleSourcePath);
            (int elementMaskCount, int terminatorMaskCount, int stateCount, int diagnosticCount, int recoveryCount, int listCount) =
                VerifyOracleOutput(oracleOutput);
            VerifySyntheticInvariants();

            Console.Out.WriteLine(
                $"PASS parser lists: {elementMaskCount} element masks x 65536 Kinds, "
                + $"{terminatorMaskCount} terminator masks x 65536 Kinds, {stateCount} lookahead states, "
                + $"{diagnosticCount} diagnostic contexts, {recoveryCount} recovery diagnostics, "
                + $"{listCount} upstream list facts, "
                + "12 engine/recovery-boundary invariants");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static (string UpstreamDirectory, string OracleSourcePath) ParseArguments(string[] args)
    {
        string? upstreamDirectory = null;
        string? oracleSourcePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--upstream requires a path to tsc/internal.");
                    }

                    upstreamDirectory = args[++index];
                    break;
                case "--oracle":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--oracle requires a path to the Go overlay test source.");
                    }

                    oracleSourcePath = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <go test source>]");
            }
        }

        upstreamDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        oracleSourcePath ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "parserlists",
            "upstream-oracle",
            "parserlists_oracle_test.go");

        upstreamDirectory = Path.GetFullPath(upstreamDirectory);
        oracleSourcePath = Path.GetFullPath(oracleSourcePath);
        Require(Directory.Exists(upstreamDirectory), $"Upstream internal directory not found: {upstreamDirectory}");
        Require(
            File.Exists(Path.Combine(upstreamDirectory, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        Require(File.Exists(oracleSourcePath), $"Oracle overlay test source not found: {oracleSourcePath}");
        string? tscRoot = Directory.GetParent(upstreamDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return (upstreamDirectory, oracleSourcePath);
    }

    private static async Task<string> RunUpstreamOracleAsync(string upstreamDirectory, string oracleSourcePath)
    {
        string tscRoot = Directory.GetParent(upstreamDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parserlists-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string virtualTestPath = Path.Combine(
                upstreamDirectory,
                "parser",
                "zz_parserlists_oracle_test.go");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string oracleOutputPath = Path.Combine(temporaryDirectory, "oracle.tsv");
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string overlay = "{\"Replace\":{\""
                + JsonEscape(Path.GetFullPath(virtualTestPath))
                + "\":\""
                + JsonEscape(Path.GetFullPath(oracleSourcePath))
                + "\"}}";
            await File.WriteAllTextAsync(overlayPath, overlay, utf8);

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-mod=readonly");
            startInfo.ArgumentList.Add("-overlay=" + overlayPath);
            startInfo.ArgumentList.Add("-run=^TestParserListsOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["TSCS_PARSERLISTS_ORACLE_OUT"] = oracleOutputPath;
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go list oracle.");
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
                throw new TimeoutException("The upstream Go list oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go list oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(oracleOutputPath), "Upstream Go list oracle did not emit its output file.");
            return await File.ReadAllTextAsync(oracleOutputPath);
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

    private static (int ElementMasks, int TerminatorMasks, int States, int Diagnostics, int Recovery, int Lists) VerifyOracleOutput(
        string oracleOutput)
    {
        var elementMasks = new string?[ContextCount, 2];
        var terminatorMasks = new string?[ContextCount];
        var stateIndices = new HashSet<int>();
        var diagnosticIndices = new HashSet<int>();
        var listIndices = new HashSet<int>();
        bool sawMissingOpenRecovery = false;
        bool sawAbortRecovery = false;

        foreach (string line in oracleOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split('\t');
            switch (parts[0])
            {
                case "E":
                    Require(parts.Length == 4, $"Malformed element mask oracle line: {line}");
                    {
                        int context = ParseInt(parts[1], line);
                        int recovery = ParseInt(parts[2], line);
                        Require(context >= 0 && context < ContextCount, $"Invalid element mask context: {context}");
                        Require(recovery is 0 or 1, $"Invalid recovery flag: {recovery}");
                        Require(elementMasks[context, recovery] is null, $"Duplicate element mask for context {context}.");
                        elementMasks[context, recovery] = parts[3];
                    }

                    break;
                case "T":
                    Require(parts.Length == 3, $"Malformed terminator mask oracle line: {line}");
                    {
                        int context = ParseInt(parts[1], line);
                        Require(context >= 0 && context < ContextCount, $"Invalid terminator mask context: {context}");
                        Require(terminatorMasks[context] is null, $"Duplicate terminator mask for context {context}.");
                        terminatorMasks[context] = parts[2];
                    }

                    break;
                case "C":
                    Require(parts.Length == 9, $"Malformed state oracle line: {line}");
                    {
                        int index = ParseInt(parts[1], line);
                        Require(stateIndices.Add(index), $"Duplicate state oracle index {index}.");
                        VerifyStateCase(parts, line);
                    }

                    break;
                case "D":
                    Require(parts.Length == 8, $"Malformed diagnostic oracle line: {line}");
                    {
                        int index = ParseInt(parts[1], line);
                        Require(diagnosticIndices.Add(index), $"Duplicate diagnostic oracle index {index}.");
                        VerifyDiagnosticCase(parts, line);
                    }

                    break;
                case "M":
                    Require(parts.Length == 5, $"Malformed missing-open recovery oracle line: {line}");
                    Require(!sawMissingOpenRecovery, "Duplicate missing-open recovery oracle case.");
                    VerifyMissingOpenRecoveryCase(parts, line);
                    sawMissingOpenRecovery = true;
                    break;
                case "B":
                    Require(parts.Length == 6, $"Malformed abort recovery oracle line: {line}");
                    Require(!sawAbortRecovery, "Duplicate abort recovery oracle case.");
                    VerifyAbortRecoveryCase(parts, line);
                    sawAbortRecovery = true;
                    break;
                case "L":
                    Require(parts.Length == 6, $"Malformed list oracle line: {line}");
                    {
                        int index = ParseInt(parts[1], line);
                        Require(listIndices.Add(index), $"Duplicate list oracle index {index}.");
                        VerifyListCase(parts, line);
                    }

                    break;
                default:
                    throw new InvalidDataException($"Unknown oracle line tag: {line}");
            }
        }

        int elementMaskCount = 0;
        for (int context = 0; context < ContextCount; context++)
        {
            for (int recovery = 0; recovery < 2; recovery++)
            {
                string expected = elementMasks[context, recovery]
                    ?? throw new InvalidDataException($"Missing element mask for context {context}, recovery {recovery}.");
                VerifyElementMask((ParsingContext)context, recovery != 0, expected);
                elementMaskCount++;
            }
        }

        int terminatorMaskCount = 0;
        for (int context = 0; context < ContextCount; context++)
        {
            string expected = terminatorMasks[context]
                ?? throw new InvalidDataException($"Missing terminator mask for context {context}.");
            VerifyTerminatorMask((ParsingContext)context, expected);
            terminatorMaskCount++;
        }

        Require(stateIndices.Count > 0, "Go oracle emitted no state cases.");
        Require(diagnosticIndices.Count >= ContextCount, "Go oracle emitted too few diagnostic cases.");
        Require(sawMissingOpenRecovery, "Go oracle emitted no missing-open recovery case.");
        Require(sawAbortRecovery, "Go oracle emitted no abort recovery case.");
        Require(listIndices.Count > 0, "Go oracle emitted no list cases.");
        return (
            elementMaskCount,
            terminatorMaskCount,
            stateIndices.Count,
            diagnosticIndices.Count,
            sawMissingOpenRecovery && sawAbortRecovery ? 2 : 0,
            listIndices.Count);
    }

    private static void VerifyElementMask(ParsingContext context, bool inErrorRecovery, string expectedHex)
    {
        Parser parser = NewParserState(string.Empty, 0);
        byte[] actual = new byte[KindCount / 8];
        for (int offset = 0; offset < KindCount; offset++)
        {
            parser.Token = KindFromOffset(offset);
            if (parser.IsListElement(context, inErrorRecovery))
            {
                actual[offset >> 3] |= (byte)(1 << (offset & 7));
            }
        }

        string actualHex = Convert.ToHexString(actual);
        Require(
            string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase),
            $"IsListElement mask mismatch for {context}, inErrorRecovery={inErrorRecovery}.");
    }

    private static void VerifyTerminatorMask(ParsingContext context, string expectedHex)
    {
        Parser parser = NewParserState(string.Empty, 0);
        byte[] actual = new byte[KindCount / 8];
        for (int offset = 0; offset < KindCount; offset++)
        {
            parser.Token = KindFromOffset(offset);
            if (parser.IsListTerminator(context))
            {
                actual[offset >> 3] |= (byte)(1 << (offset & 7));
            }
        }

        string actualHex = Convert.ToHexString(actual);
        Require(
            string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase),
            $"IsListTerminator mask mismatch for {context}.");
    }

    private static void VerifyStateCase(string[] parts, string line)
    {
        string source = DecodeBase64(parts[2], line);
        int skip = ParseInt(parts[3], line);
        int expectedToken = ParseInt(parts[4], line);
        uint expectedFlags = ParseHexUInt32(parts[5], line);
        uint expectedElements = ParseHexUInt32(parts[6], line);
        uint expectedRecoveryElements = ParseHexUInt32(parts[7], line);
        uint expectedTerminators = ParseHexUInt32(parts[8], line);

        Parser parser = NewParserState(source, skip);
        Require((short)parser.Token == expectedToken, $"State token mismatch for source case {parts[1]}.");

        uint flags = 0;
        if (parser.IsStartOfStatement()) flags |= 1u << 0;
        if (parser.IsStartOfExpression()) flags |= 1u << 1;
        if (parser.IsStartOfDeclaration()) flags |= 1u << 2;
        if (parser.CanParseSemicolon()) flags |= 1u << 3;
        if (parser.IsStartOfLeftHandSideExpression()) flags |= 1u << 4;
        if (parser.IsStartOfType(false)) flags |= 1u << 5;
        if (parser.IsBinaryOperator()) flags |= 1u << 6;
        if (parser.IsUsingDeclaration()) flags |= 1u << 7;
        if (parser.IsAwaitUsingDeclaration()) flags |= 1u << 8;
        if (parser.LookAhead(current => current.ScanTypeMemberStart())) flags |= 1u << 9;
        if (parser.LookAhead(current => current.ScanClassMemberStart())) flags |= 1u << 10;

        uint hasElement = 0;
        uint recoveryElements = 0;
        uint terminators = 0;
        for (int context = 0; context < ContextCount; context++)
        {
            var parsingContext = (ParsingContext)context;
            if (parser.IsListElement(parsingContext, false))
            {
                hasElement = 1;
            }

            if (parser.IsListElement(parsingContext, true))
            {
                recoveryElements |= 1u << context;
            }

            if (parser.IsListTerminator(parsingContext))
            {
                terminators |= 1u << context;
            }
        }

        Require(flags == expectedFlags, $"Decision flags mismatch for state case {parts[1]}: {flags:x} != {expectedFlags:x}.");
        Require(hasElement == expectedElements, $"Element presence mismatch for state case {parts[1]}.");
        Require(
            recoveryElements == expectedRecoveryElements,
            $"Recovery element bitmap mismatch for state case {parts[1]}: {recoveryElements:x} != {expectedRecoveryElements:x}.");
        Require(
            terminators == expectedTerminators,
            $"Terminator bitmap mismatch for state case {parts[1]}: {terminators:x} != {expectedTerminators:x}.");
    }

    private static void VerifyDiagnosticCase(string[] parts, string line)
    {
        int context = ParseInt(parts[2], line);
        int tokenValue = ParseInt(parts[3], line);
        int expectedCode = ParseInt(parts[4], line);
        int expectedPos = ParseInt(parts[5], line);
        int expectedEnd = ParseInt(parts[6], line);
        string expectedMessage = DecodeBase64(parts[7], line);
        Parser parser = NewParserState("x", 0);
        parser.Token = unchecked((Kind)(short)tokenValue);
        Kind tokenBefore = parser.Token;

        parser.ParsingContextErrors((ParsingContext)context);
        Require(parser.Token == tokenBefore, $"Diagnostic context {context} unexpectedly advanced the token.");
        Require(parser.HasParseError, $"Diagnostic context {context} did not mark the parser as having a parse error.");
        Diagnostic diagnostic = RequireSingleDiagnostic(parser, $"diagnostic context {context}");
        Require(diagnostic.File() is null, $"Diagnostic context {context} unexpectedly attached a source file.");
        Require(diagnostic.Code() == expectedCode, $"Diagnostic code mismatch for context {context}: Go={expectedCode}, C#={diagnostic.Code()}.");
        Require(
            diagnostic.Pos() == expectedPos && diagnostic.End() == expectedEnd,
            $"Diagnostic range mismatch for context {context}: Go={expectedPos}..{expectedEnd}, C#={diagnostic.Pos()}..{diagnostic.End()}.");
        Require(
            string.Equals(diagnostic.ToString(), expectedMessage, StringComparison.Ordinal),
            $"Diagnostic message mismatch for context {context}: Go='{expectedMessage}', C#='{diagnostic}'.");
    }

    private static void VerifyMissingOpenRecoveryCase(string[] parts, string line)
    {
        Kind expectedToken = unchecked((Kind)(short)ParseInt(parts[1], line));
        bool expectedNodesNonNull = ParseInt(parts[2], line) != 0;
        int expectedCount = ParseInt(parts[3], line);
        string expectedDiagnostics = parts[4];

        Parser parser = NewParserState("a]", 0);
        NodeList? list = parser.ParseBracketedList(
            ParsingContext.ArgumentExpressions,
            current => current.ParseIdentifier(),
            Kind.OpenBracketToken,
            Kind.CloseBracketToken);
        Require(list is not null, "Missing opening token did not return a missing list.");
        Require(Parser.IsMissingNodeList(list), "Missing opening token did not return the missing-list sentinel.");
        Require(parser.Token == expectedToken, $"Missing opening token recovery token mismatch: Go={expectedToken}, C#={parser.Token}.");
        Require(
            (list!.Nodes is not null) == expectedNodesNonNull && (list.Nodes?.Length ?? 0) == expectedCount,
            $"Missing opening token list mismatch: Go nodesNonNull={expectedNodesNonNull}, count={expectedCount}; "
                + $"C# nodesNonNull={list.Nodes is not null}, count={list.Nodes?.Length ?? 0}.");
        Require(parser.ParsingContexts == ParsingContexts.None, "Missing opening token leaked parsing contexts.");
        Require(parser.HasParseError, "Missing opening token did not mark a parse error.");
        RequireDiagnosticFacts(expectedDiagnostics, parser.ParseDiagnostics, "missing opening token recovery");
    }

    private static void VerifyAbortRecoveryCase(string[] parts, string line)
    {
        Kind expectedToken = unchecked((Kind)(short)ParseInt(parts[1], line));
        bool expectedAborted = ParseInt(parts[2], line) != 0;
        int expectedContexts = ParseInt(parts[3], line);
        int expectedDiagnosticCount = ParseInt(parts[4], line);
        string expectedDiagnostics = parts[5];

        Parser parser = NewParserState(")", 0);
        parser.ParsingContexts = ParsingContexts.ArgumentExpressions;
        bool aborted = parser.AbortParsingListOrMoveToNextToken(ParsingContext.ArgumentExpressions);
        Require(aborted == expectedAborted, $"List abort result mismatch: Go={expectedAborted}, C#={aborted}.");
        Require(parser.Token == expectedToken, $"List abort recovery token mismatch: Go={expectedToken}, C#={parser.Token}.");
        Require(
            (int)parser.ParsingContexts == expectedContexts,
            $"List abort recovery contexts mismatch: Go={expectedContexts}, C#={(int)parser.ParsingContexts}.");
        Require(
            parser.ParseDiagnostics.Count == expectedDiagnosticCount,
            $"List abort diagnostic count mismatch: Go={expectedDiagnosticCount}, C#={parser.ParseDiagnostics.Count}.");
        Require(parser.HasParseError, "List abort did not mark a parse error.");
        RequireDiagnosticFacts(expectedDiagnostics, parser.ParseDiagnostics, "list abort recovery");
    }

    private static void VerifyListCase(string[] parts, string line)
    {
        string label = parts[2];
        string source = DecodeBase64(parts[3], line);
        string expectedFact = parts[4];
        string expectedDiagnostics = parts[5];
        NodeList? list;
        Parser parser;

        switch (label)
        {
            case "root":
                parser = NewParserState(source, 0);
                list = parser.ParseList(ParsingContext.SourceElements, ParseSimpleExpressionStatement);
                Require(parser.Token == Kind.EndOfFile, $"Root list did not consume all tokens for list case {parts[1]}.");
                break;
            case "var":
                parser = NewParserState(source, 0);
                if (source.Contains('=', StringComparison.Ordinal))
                {
                    parser.ParseAssignmentExpressionOrHigherHook = () => ParseSimpleExpression(parser);
                }

                var declarationList = (VariableDeclarationList)parser.ParseVariableDeclarationList(false);
                list = declarationList.Declarations;
                break;
            case "args":
                parser = NewParserState(source, 1);
                list = parser.ParseBracketedList(
                    ParsingContext.ArgumentExpressions,
                    ParseSimpleArgumentOrArrayElement,
                    Kind.OpenParenToken,
                    Kind.CloseParenToken);
                Require(parser.Token == Kind.EndOfFile, $"Argument list did not consume closing token for list case {parts[1]}.");
                break;
            case "array":
                parser = NewParserState(source, 0);
                list = parser.ParseBracketedList(
                    ParsingContext.ArrayLiteralMembers,
                    ParseSimpleArgumentOrArrayElement,
                    Kind.OpenBracketToken,
                    Kind.CloseBracketToken);
                Require(parser.Token == Kind.EndOfFile, $"Array list did not consume closing token for list case {parts[1]}.");
                break;
            default:
                throw new InvalidDataException($"Unknown list oracle label '{label}'.");
        }

        Require(list is not null, $"List parser returned null for list case {parts[1]}.");
        Require(parser.ParsingContexts == ParsingContexts.None, $"Parsing contexts leaked after list case {parts[1]}.");
        RequireDiagnosticFacts(expectedDiagnostics, parser.ParseDiagnostics, $"list case {parts[1]} ({label})");
        string actualFact = FormatListFact(list);
        Require(
            actualFact == expectedFact,
            $"List fact mismatch for {label} case {parts[1]} ({source.Replace("\n", "\\n", StringComparison.Ordinal)}): "
            + $"Go={expectedFact}, C#={actualFact}.");
    }

    private static Node ParseSimpleExpressionStatement(Parser parser)
    {
        int pos = parser.NodePos();
        Node expression = ParseSimpleExpression(parser);
        parser.ParseOptional(Kind.SemicolonToken);
        return parser.FinishNode(parser.Factory.NewExpressionStatement(expression), pos);
    }

    private static Node ParseSimpleVariableDeclaration(Parser parser)
    {
        int pos = parser.NodePos();
        Node name = parser.ParseBindingIdentifier();
        Node? initializer = null;
        if (parser.ParseOptional(Kind.EqualsToken))
        {
            initializer = ParseSimpleExpression(parser);
        }

        return parser.FinishNode(parser.Factory.NewVariableDeclaration(name, null, null, initializer), pos);
    }

    private static Node ParseSimpleArgumentOrArrayElement(Parser parser)
    {
        if (parser.Token == Kind.CommaToken)
        {
            return parser.FinishNode(parser.Factory.NewOmittedExpression(), parser.NodePos());
        }

        if (parser.Token == Kind.DotDotDotToken)
        {
            throw new NotSupportedException("The verifier's simple expression callback does not parse spread elements.");
        }

        return ParseSimpleExpression(parser);
    }

    private static Node ParseSimpleExpression(Parser parser)
    {
        switch (parser.Token)
        {
            case Kind.Identifier:
                return parser.ParseIdentifier();
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
                return parser.ParseKeywordExpression();
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.RegularExpressionLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return parser.ParseLiteralExpression();
            default:
                throw new NotSupportedException(
                    $"The verifier's simple expression callback does not support token {parser.Token}.");
        }
    }

    private static string FormatListFact(NodeList? list)
    {
        if (list is null)
        {
            return "nil";
        }

        var parts = new List<string>
        {
            Invariant(list.Pos()),
            Invariant(list.End()),
            list.HasTrailingComma() ? "1" : "0",
            list.Nodes is not null ? "1" : "0",
            Invariant(list.Nodes?.Length ?? 0),
        };
        if (list.Nodes is not null)
        {
            foreach (Node node in list.Nodes)
            {
                parts.Add(Invariant((short)node.Kind));
                parts.Add(Invariant(node.Pos()));
                parts.Add(Invariant(node.End()));
                parts.Add(Invariant(unchecked((int)(uint)node.Flags)));
            }
        }

        return string.Join(',', parts);
    }

    private static void VerifySyntheticInvariants()
    {
        VerifyMissingContextGuard();
        VerifyRecoveryBoundaryDecisions();
        VerifyDelimitedListNullCallbackRestoresContext();
        VerifyBracketedListNullCallbackStillParsesClosingToken();
        VerifyNestedContextsRestoreInOrder();
        VerifyReparseListPropagation();
        VerifyMissingListSentinel();
        VerifyParseDelimitedListHookPrecedence();
        VerifySharedDiagnosticBoundaryRecordsError();
        VerifyListResultStorage();
        VerifyListFailureCleanup();
        VerifyEmptyListAllocationBudgets();
    }

    private static void VerifyMissingContextGuard()
    {
        Parser parser = NewParserState("a", 0);
        try
        {
            parser.IsInSomeParsingContext();
            throw new InvalidDataException("IsInSomeParsingContext accepted an empty parsing-context set.");
        }
        catch (InvalidOperationException exception)
        {
            Require(
                exception.Message.Contains("Missing parsing context", StringComparison.Ordinal),
                "IsInSomeParsingContext did not report the missing parsing context.");
        }
    }

    private static void VerifyRecoveryBoundaryDecisions()
    {
        Parser semicolonParser = NewParserState(";", 0);
        semicolonParser.ParsingContexts = ParsingContexts.SourceElements;
        Require(!semicolonParser.IsInSomeParsingContext(), "Recovery must not treat ';' as an outer source element.");
        semicolonParser.ParsingContexts = ParsingContexts.BlockStatements;
        Require(!semicolonParser.IsInSomeParsingContext(), "Recovery must not treat ';' as an outer block element.");

        Parser braceParser = NewParserState("}", 0);
        braceParser.ParsingContexts = ParsingContexts.BlockStatements;
        Require(braceParser.IsInSomeParsingContext(), "A block close brace must report an enclosing list terminator.");

        Parser commaParser = NewParserState(",", 0);
        commaParser.ParsingContexts = ParsingContexts.ArrayLiteralMembers;
        Require(commaParser.IsInSomeParsingContext(), "An array comma must report an enclosing array element position.");

        Parser parenParser = NewParserState(")", 0);
        parenParser.ParsingContexts = ParsingContexts.ArgumentExpressions;
        Require(parenParser.IsInSomeParsingContext(), "An argument close paren must report an enclosing list terminator.");
    }

    private static void VerifyDelimitedListNullCallbackRestoresContext()
    {
        Parser parser = NewParserState("a", 0);
        parser.ParsingContexts = ParsingContexts.SourceElements;
        NodeList? result = parser.ParseDelimitedListCore(ParsingContext.ArgumentExpressions, _ => null);
        Require(result is null, "ParseDelimitedList must return null when its element callback returns null.");
        Require(parser.Token == Kind.Identifier, "ParseDelimitedList changed the token after a null element result.");
        Require(
            parser.ParsingContexts == ParsingContexts.SourceElements,
            "ParseDelimitedList did not restore the saved parsing contexts after a null element result.");
    }

    private static void VerifyBracketedListNullCallbackStillParsesClosingToken()
    {
        Parser parser = NewParserState("(a)", 0);
        NodeList? result = parser.ParseBracketedList(
            ParsingContext.ArgumentExpressions,
            current =>
            {
                current.NextToken();
                return null;
            },
            Kind.OpenParenToken,
            Kind.CloseParenToken);
        Require(result is null, "ParseBracketedList must propagate a null delimited-list result.");
        Require(parser.Token == Kind.EndOfFile, "ParseBracketedList did not parse the closing token after a null result.");
        Require(parser.ParsingContexts == ParsingContexts.None, "ParseBracketedList leaked parsing contexts.");
    }

    private static void VerifyNestedContextsRestoreInOrder()
    {
        Parser parser = NewParserState("a, [b, c]", 0);
        ParsingContexts argumentBit = (ParsingContexts)(1 << (int)ParsingContext.ArgumentExpressions);
        ParsingContexts arrayBit = (ParsingContexts)(1 << (int)ParsingContext.ArrayLiteralMembers);
        ParsingContexts observedInner = ParsingContexts.None;
        ParsingContexts observedAfterInner = ParsingContexts.None;

        NodeList? outer = parser.ParseDelimitedListCore(
            ParsingContext.ArgumentExpressions,
            current =>
            {
                if (current.Token == Kind.Identifier)
                {
                    return current.ParseIdentifier();
                }

                if (current.Token == Kind.OpenBracketToken)
                {
                    int pos = current.NodePos();
                    NodeList? inner = current.ParseBracketedList(
                        ParsingContext.ArrayLiteralMembers,
                        innerParser =>
                        {
                            observedInner = innerParser.ParsingContexts;
                            return innerParser.ParseIdentifier();
                        },
                        Kind.OpenBracketToken,
                        Kind.CloseBracketToken);
                    observedAfterInner = current.ParsingContexts;
                    return current.FinishNode(current.Factory.NewArrayLiteralExpression(inner, false), pos);
                }

                throw new InvalidDataException($"Unexpected token {current.Token} in nested list test.");
            });

        Require(outer is not null && outer.Nodes?.Length == 2, "Nested list test produced an unexpected outer list.");
        Require((observedInner & argumentBit) != 0, "Inner callback did not observe the outer argument context.");
        Require((observedInner & arrayBit) != 0, "Inner callback did not observe the inner array context.");
        Require(observedAfterInner == argumentBit, "Inner list did not restore only the enclosing argument context.");
        Require(parser.ParsingContexts == ParsingContexts.None, "Outer list did not restore the original parsing contexts.");
    }

    private static void VerifyReparseListPropagation()
    {
        Parser sourceParser = NewParserState("a b", 0);
        Node jsType = sourceParser.Factory.NewJSTypeAliasDeclaration(null, null, null, null);
        Node normal = sourceParser.Factory.NewIdentifier("reparsed");
        Node jsImport = sourceParser.Factory.NewJSImportDeclaration(null, null, null, null);
        var sourceIndices = new List<int>();
        Node[]? sourceNodes = sourceParser.ParseListIndex(
            ParsingContext.SourceElements,
            (current, index) =>
            {
                sourceIndices.Add(index);
                if (index == 0)
                {
                    current.ReparseList = [jsType, normal, jsImport];
                }

                return current.ParseIdentifier();
            });

        Require(sourceIndices.SequenceEqual([0, 4]), "ParseListIndex did not pass post-reparse list lengths as indices.");
        Require(sourceNodes is not null && sourceNodes.Length == 5, "Source reparse list produced the wrong node count.");
        Require(ReferenceEquals(sourceNodes![0], jsType), "Source reparse JS type identity mismatch.");
        Require(ReferenceEquals(sourceNodes[1], normal), "Source reparse ordinary node identity mismatch.");
        Require(ReferenceEquals(sourceNodes[2], jsImport), "Source reparse JS import identity mismatch.");
        Require(((Identifier)sourceNodes[3]).Text == "a", "First source element identity mismatch.");
        Require(((Identifier)sourceNodes[4]).Text == "b", "Second source element identity mismatch.");
        Require(sourceParser.ReparseList is null, "ParseListIndex did not restore the absent outer reparse list.");

        Parser arrayParser = NewParserState("a]", 0);
        Node existingOuter = arrayParser.Factory.NewIdentifier("outer");
        Node innerJsType = arrayParser.Factory.NewJSTypeAliasDeclaration(null, null, null, null);
        Node innerNormal = arrayParser.Factory.NewIdentifier("inner");
        Node innerJsImport = arrayParser.Factory.NewJSImportDeclaration(null, null, null, null);
        arrayParser.ReparseList = [existingOuter];
        var arrayIndices = new List<int>();
        Node[]? arrayNodes = arrayParser.ParseListIndex(
            ParsingContext.ArrayLiteralMembers,
            (current, index) =>
            {
                arrayIndices.Add(index);
                if (index == 0)
                {
                    current.ReparseList = [innerJsType, innerNormal, innerJsImport];
                }

                return current.ParseIdentifier();
            });

        Require(arrayIndices.SequenceEqual([0]), "Array reparse callback index mismatch.");
        Require(arrayNodes is not null && arrayNodes.Length == 2, "Array reparse list produced the wrong inner node count.");
        Require(ReferenceEquals(arrayNodes![0], innerNormal), "Array reparse ordinary node identity mismatch.");
        Require(((Identifier)arrayNodes[1]).Text == "a", "Array element identity mismatch.");
        Require(
            arrayParser.ReparseList is { Count: 3 } outer &&
            ReferenceEquals(outer[0], existingOuter) &&
            ReferenceEquals(outer[1], innerJsType) &&
            ReferenceEquals(outer[2], innerJsImport),
            "ParseListIndex did not propagate JS declarations to the outer reparse list in order.");
    }

    private static void VerifyMissingListSentinel()
    {
        Parser parser = NewParserState("a]", 0);
        NodeList empty = parser.ParseEmptyNodeList();
        Require(empty.Loc == new TextRange(0, 0), "ParseEmptyNodeList range mismatch.");
        Require(empty.Nodes is null, "ParseEmptyNodeList must preserve a nil node slice as null.");
        Require(!Parser.IsMissingNodeList(empty), "An ordinary empty node list was marked as missing.");

        NodeList missing = parser.CreateMissingList();
        NodeList missingAgain = parser.CreateMissingList();
        Require(missing.Loc == new TextRange(0, 0), "CreateMissingList range mismatch.");
        Require(missing.Nodes is not null && missing.Nodes.Length == 0, "Missing list must carry a non-null empty sentinel.");
        Require(Parser.IsMissingNodeList(missing), "CreateMissingList did not assign the missing sentinel.");
        Require(ReferenceEquals(missing.Nodes, missingAgain.Nodes), "Missing node lists must share one sentinel slice.");
        Require(!ReferenceEquals(missing, missingAgain), "CreateMissingList must return distinct NodeList objects.");

        Parser mismatched = NewParserState("a]", 0);
        NodeList? recovered = mismatched.ParseBracketedList(
            ParsingContext.ArgumentExpressions,
            current => current.ParseIdentifier(),
            Kind.OpenBracketToken,
            Kind.CloseBracketToken);
        Require(recovered is not null && Parser.IsMissingNodeList(recovered), "Missing opening token did not return a missing list.");
        Require(mismatched.Token == Kind.Identifier, "Missing opening token unexpectedly advanced the token.");
        Require(mismatched.ParsingContexts == ParsingContexts.None, "Missing opening token leaked parsing contexts.");
        Diagnostic missingOpenDiagnostic = RequireSingleDiagnostic(mismatched, "missing opening token");
        Require(missingOpenDiagnostic.Code() == 1005, "Missing opening token did not report TS1005.");
        Require(
            missingOpenDiagnostic.Pos() == 0 && missingOpenDiagnostic.End() == 1,
            $"Missing opening token diagnostic range mismatch: {missingOpenDiagnostic.Pos()}..{missingOpenDiagnostic.End()}.");
        Require(missingOpenDiagnostic.ToString() == "'[' expected.", $"Missing opening token diagnostic message mismatch: {missingOpenDiagnostic}.");
    }

    private static void VerifySharedDiagnosticBoundaryRecordsError()
    {
        Parser parser = NewParserState(")", 0);
        parser.ParsingContexts = ParsingContexts.ArgumentExpressions;
        bool aborted = parser.AbortParsingListOrMoveToNextToken(ParsingContext.ArgumentExpressions);
        Require(aborted, "List abort did not stop at the active list terminator.");
        Require(parser.Token == Kind.CloseParenToken, "Shared diagnostic boundary unexpectedly advanced the token.");
        Require(parser.ParsingContexts == ParsingContexts.ArgumentExpressions, "List abort changed the active parsing contexts.");
        Diagnostic abortDiagnostic = RequireSingleDiagnostic(parser, "list abort");
        Require(abortDiagnostic.Code() == 1135, "List abort did not report TS1135.");
        Require(abortDiagnostic.Pos() == 0 && abortDiagnostic.End() == 1, "List abort diagnostic range mismatch.");
        Require(abortDiagnostic.ToString() == "Argument expression expected.", $"List abort diagnostic message mismatch: {abortDiagnostic}.");
    }

    private static void VerifyListResultStorage()
    {
        int[] indexedLengths = [1, 4, 5, 16, 17, 33];
        foreach (int count in indexedLengths)
        {
            VerifyParseListIndexStorage(count);
            VerifyDelimitedListStorage(count);
        }

        VerifyDelimitedListStorage(0);
        VerifyParseListStorage();
    }

    private static void VerifyParseListIndexStorage(int count)
    {
        string source = RepeatIdentifiers(count, " ", string.Empty);
        Parser firstParser = NewParserState(source, 0);
        var firstIndices = new List<int>(count);
        var firstSeen = new List<Node>(count);
        Node[]? first = firstParser.ParseListIndex(
            ParsingContext.SourceElements,
            (current, index) =>
            {
                firstIndices.Add(index);
                Node node = current.ParseIdentifier();
                firstSeen.Add(node);
                return node;
            });

        Require(first is not null && first.Length == count, $"ParseListIndex storage length mismatch for count {count}.");
        Require(firstParser.Token == Kind.EndOfFile, $"ParseListIndex did not reach end of file for count {count}.");
        Require(firstIndices.SequenceEqual(Enumerable.Range(0, count)), $"ParseListIndex callback indices changed for count {count}.");

        Parser secondParser = NewParserState(source, 0);
        var secondSeen = new List<Node>(count);
        Node[]? second = secondParser.ParseListIndex(
            ParsingContext.SourceElements,
            (current, _) =>
            {
                Node node = current.ParseIdentifier();
                secondSeen.Add(node);
                return node;
            });

        Require(second is not null && second.Length == count, $"Second ParseListIndex storage length mismatch for count {count}.");
        Require(!ReferenceEquals(first, second), $"ParseListIndex returned one shared array for count {count}.");
        Node[] firstNodes = first!;
        Node[] secondNodes = second!;
        for (int index = 0; index < count; index++)
        {
            Require(ReferenceEquals(firstNodes[index], firstSeen[index]), $"ParseListIndex order or identity mismatch at {index} for count {count}.");
            Require(ReferenceEquals(secondNodes[index], secondSeen[index]), $"Second ParseListIndex order or identity mismatch at {index} for count {count}.");
            Require(!ReferenceEquals(firstNodes[index], secondNodes[index]), $"ParseListIndex reused an element array slot at {index} for count {count}.");
            Require(((Identifier)firstNodes[index]).Text == "a", $"ParseListIndex element text mismatch at {index} for count {count}.");
        }

        Node replacement = firstParser.Factory.NewIdentifier("replacement");
        firstNodes[0] = replacement;
        Require(ReferenceEquals(secondNodes[0], secondSeen[0]), $"Mutating one ParseListIndex result changed another for count {count}.");
    }

    private static void VerifyDelimitedListStorage(int count)
    {
        string source = count == 0 ? ")" : RepeatIdentifiers(count, ", ", ")");
        Parser firstParser = NewParserState(source, 0);
        var firstSeen = new List<Node>(count);
        NodeList? first = firstParser.ParseDelimitedListCore(
            ParsingContext.ArgumentExpressions,
            current =>
            {
                Node node = current.ParseIdentifier();
                firstSeen.Add(node);
                return node;
            });

        Require(first is not null, $"ParseDelimitedListCore returned null for a valid count {count} list.");
        Require(firstParser.Token == Kind.CloseParenToken, $"ParseDelimitedListCore consumed its terminator for count {count}.");
        if (count == 0)
        {
            Require(first!.Nodes is null, "ParseDelimitedListCore empty list must preserve a nil node slice as null.");
            return;
        }

        Require(first!.Nodes is not null && first.Nodes.Length == count, $"ParseDelimitedListCore storage length mismatch for count {count}.");
        Parser secondParser = NewParserState(source, 0);
        var secondSeen = new List<Node>(count);
        NodeList? second = secondParser.ParseDelimitedListCore(
            ParsingContext.ArgumentExpressions,
            current =>
            {
                Node node = current.ParseIdentifier();
                secondSeen.Add(node);
                return node;
            });

        Require(second is not null && second.Nodes is not null && second.Nodes.Length == count,
            $"Second ParseDelimitedListCore storage length mismatch for count {count}.");
        Require(!ReferenceEquals(first.Nodes, second!.Nodes), $"ParseDelimitedListCore shared a node array for count {count}.");
        Node[] firstNodes = first.Nodes!;
        Node[] secondNodes = second!.Nodes!;
        for (int index = 0; index < count; index++)
        {
            Require(ReferenceEquals(firstNodes[index], firstSeen[index]), $"ParseDelimitedListCore order or identity mismatch at {index} for count {count}.");
            Require(ReferenceEquals(secondNodes[index], secondSeen[index]), $"Second ParseDelimitedListCore order or identity mismatch at {index} for count {count}.");
            Require(!ReferenceEquals(firstNodes[index], secondNodes[index]), $"ParseDelimitedListCore reused an element array slot at {index} for count {count}.");
            Require(((Identifier)firstNodes[index]).Text == "a", $"ParseDelimitedListCore element text mismatch at {index} for count {count}.");
        }

        firstNodes[0] = firstParser.Factory.NewIdentifier("replacement");
        Require(ReferenceEquals(secondNodes[0], secondSeen[0]), $"Mutating one ParseDelimitedListCore result changed another for count {count}.");
    }

    private static void VerifyParseListStorage()
    {
        Parser parser = NewParserState("a b c", 0);
        var seen = new List<Node>(3);
        NodeList result = parser.ParseList(
            ParsingContext.SourceElements,
            current =>
            {
                Node node = current.ParseIdentifier();
                seen.Add(node);
                return node;
            });

        Require(result.Nodes is not null && result.Nodes.Length == 3, "ParseList storage length mismatch.");
        Node[] nodes = result.Nodes!;
        for (int index = 0; index < seen.Count; index++)
        {
            Require(ReferenceEquals(nodes[index], seen[index]), $"ParseList order or identity mismatch at {index}.");
            Require(((Identifier)nodes[index]).Text == ((char)('a' + index)).ToString(), $"ParseList element text mismatch at {index}.");
        }

        Parser emptyParser = NewParserState(string.Empty, 0);
        NodeList empty = emptyParser.ParseList(ParsingContext.SourceElements, UnexpectedListElement);
        Require(empty.Nodes is null, "ParseList empty list must preserve a nil node slice as null.");
        Require(!ReferenceEquals(result, empty), "ParseList returned the same NodeList instance for distinct parses.");
    }

    private static void VerifyListFailureCleanup()
    {
        Parser thrownParser = NewParserState("a a a a a a", 0);
        int calls = 0;
        bool threw = false;
        try
        {
            thrownParser.ParseListIndex(
                ParsingContext.SourceElements,
                (current, _) =>
                {
                    if (calls++ == 5)
                    {
                        throw new InvalidOperationException("expected list callback failure");
                    }

                    return current.ParseIdentifier();
                });
        }
        catch (InvalidOperationException exception) when (exception.Message == "expected list callback failure")
        {
            threw = true;
        }

        Require(threw, "ParseListIndex did not propagate its element callback exception.");
        Require(calls == 6, "ParseListIndex callback failure occurred at the wrong element.");

        Parser nullParser = NewParserState("a, a, a, a, a, a)", 0);
        int nullCalls = 0;
        NodeList? failed = nullParser.ParseDelimitedListCore(
            ParsingContext.ArgumentExpressions,
            current =>
            {
                if (nullCalls++ == 5)
                {
                    return null;
                }

                return current.ParseIdentifier();
            });

        Require(failed is null, "ParseDelimitedListCore did not return null after a late element failure.");
        Require(nullParser.ParsingContexts == ParsingContexts.None, "Late null delimited-list callback leaked parsing contexts.");
        Node? recoveredNode = null;
        NodeList? recovered = nullParser.ParseDelimitedListCore(
            ParsingContext.ArgumentExpressions,
            current => recoveredNode = current.ParseIdentifier());
        Require(recovered?.Nodes is { Length: 1 } && recoveredNode is not null,
            "Delimited-list recovery after a pooled scratch failure returned the wrong nodes.");
        Require(ReferenceEquals(recovered!.Nodes![0], recoveredNode), "Recovered list node identity is unstable.");
    }

    private static void VerifyEmptyListAllocationBudgets()
    {
        const int warmupIterations = 256;
        const int measuredIterations = 1024;
        Func<Parser, int, Node> unexpectedIndexed = UnexpectedIndexedElement;
        Func<Parser, Node> unexpectedList = UnexpectedListElement;
        Func<Parser, Node?> unexpectedNullable = UnexpectedNullableElement;

        Parser indexParser = NewParserState(string.Empty, 0);
        for (int iteration = 0; iteration < warmupIterations; iteration++)
        {
            if (indexParser.ParseListIndex(ParsingContext.SourceElements, unexpectedIndexed) is not null)
            {
                throw new InvalidDataException("Empty ParseListIndex returned a non-null array.");
            }
        }

        long indexBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int iteration = 0; iteration < measuredIterations; iteration++)
        {
            if (indexParser.ParseListIndex(ParsingContext.SourceElements, unexpectedIndexed) is not null)
            {
                throw new InvalidDataException("Empty ParseListIndex returned a non-null array.");
            }
        }

        long indexBytes = GC.GetTotalAllocatedBytes(precise: true) - indexBefore;
        Require(
            indexBytes <= measuredIterations * 16L,
            $"Empty ParseListIndex allocated {indexBytes} bytes; expected no reserved list storage or callback closure.");

        Parser listParser = NewParserState(string.Empty, 0);
        for (int iteration = 0; iteration < warmupIterations; iteration++)
        {
            NodeList list = listParser.ParseList(ParsingContext.SourceElements, unexpectedList);
            if (list.Nodes is not null)
            {
                throw new InvalidDataException("Empty ParseList returned non-null nodes.");
            }
        }

        long listBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int iteration = 0; iteration < measuredIterations; iteration++)
        {
            NodeList list = listParser.ParseList(ParsingContext.SourceElements, unexpectedList);
            if (list.Nodes is not null)
            {
                throw new InvalidDataException("Empty ParseList returned non-null nodes.");
            }
        }

        long listBytes = GC.GetTotalAllocatedBytes(precise: true) - listBefore;
        Require(
            listBytes <= measuredIterations * 64L,
            $"Empty ParseList allocated {listBytes} bytes; expected only its NodeList result and no callback closure or reserved array.");

        Parser delimitedParser = NewParserState(")", 0);
        for (int iteration = 0; iteration < warmupIterations; iteration++)
        {
            NodeList? list = delimitedParser.ParseDelimitedListCore(ParsingContext.ArgumentExpressions, unexpectedNullable);
            if (list is null || list.Nodes is not null)
            {
                throw new InvalidDataException("Empty ParseDelimitedListCore returned unexpected nodes.");
            }
        }

        long delimitedBefore = GC.GetTotalAllocatedBytes(precise: true);
        for (int iteration = 0; iteration < measuredIterations; iteration++)
        {
            NodeList? list = delimitedParser.ParseDelimitedListCore(ParsingContext.ArgumentExpressions, unexpectedNullable);
            if (list is null || list.Nodes is not null)
            {
                throw new InvalidDataException("Empty ParseDelimitedListCore returned unexpected nodes.");
            }
        }

        long delimitedBytes = GC.GetTotalAllocatedBytes(precise: true) - delimitedBefore;
        Require(
            delimitedBytes <= measuredIterations * 64L,
            $"Empty ParseDelimitedListCore allocated {delimitedBytes} bytes; expected only its NodeList result and no reserved array.");

        Console.Out.WriteLine(
            "Empty-list allocation (1024 calls each): "
            + $"ParseListIndex={indexBytes.ToString(CultureInfo.InvariantCulture)} B, "
            + $"ParseList={listBytes.ToString(CultureInfo.InvariantCulture)} B, "
            + $"ParseDelimitedListCore={delimitedBytes.ToString(CultureInfo.InvariantCulture)} B");
    }

    private static void VerifyParseDelimitedListHookPrecedence()
    {
        Parser parser = NewParserState("var a;", 0);
        NodeList sentinel = parser.NewNodeList(new TextRange(0, 0), null);
        bool invoked = false;
        parser.ParseDelimitedListHook = (kind, _) =>
        {
            invoked = true;
            Require(kind == ParsingContext.VariableDeclarations, "ParseDelimitedListHook received the wrong context.");
            return sentinel;
        };

        var declarationList = (VariableDeclarationList)parser.ParseVariableDeclarationList(false);
        Require(invoked, "ParseVariableDeclarationList did not invoke the injected ParseDelimitedListHook.");
        Require(
            ReferenceEquals(declarationList.Declarations, sentinel),
            "ParseDelimitedListHook result did not override the default list implementation.");
        Require(parser.Token == Kind.Identifier, "Injected ParseDelimitedListHook semantics changed token advancement.");
    }

    private static string RepeatIdentifiers(int count, string separator, string suffix)
    {
        if (count == 0)
        {
            return suffix;
        }

        var builder = new StringBuilder();
        for (int index = 0; index < count; index++)
        {
            if (index != 0)
            {
                builder.Append(separator);
            }

            builder.Append('a');
        }

        builder.Append(suffix);
        return builder.ToString();
    }

    private static Node UnexpectedIndexedElement(Parser parser, int index)
    {
        throw new InvalidDataException("Indexed list element callback ran at a terminator.");
    }

    private static Node UnexpectedListElement(Parser parser)
    {
        throw new InvalidDataException("List element callback ran at a terminator.");
    }

    private static Node? UnexpectedNullableElement(Parser parser)
    {
        throw new InvalidDataException("Delimited list element callback ran at a terminator.");
    }

    private static Parser NewParserState(string source, int skipTokens)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        for (int index = 0; index < skipTokens; index++)
        {
            parser.NextToken();
        }

        return parser;
    }

    private static Kind KindFromOffset(int offset)
    {
        return unchecked((Kind)(short)(offset - KindOffset));
    }

    private static string Invariant(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static int ParseInt(string text, string line)
    {
        Require(int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value), $"Invalid integer in oracle line: {line}");
        return value;
    }

    private static uint ParseHexUInt32(string text, string line)
    {
        Require(
            uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value),
            $"Invalid hexadecimal value in oracle line: {line}");
        return value;
    }

    private static string DecodeBase64(string text, string line)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(text));
        }
        catch (FormatException)
        {
            throw new InvalidDataException($"Invalid base64 value in oracle line: {line}");
        }
    }

    private static string JsonEscape(string text)
    {
        return text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    private static Diagnostic RequireSingleDiagnostic(Parser parser, string label)
    {
        Require(
            parser.ParseDiagnostics.Count == 1,
            $"{label}: expected one diagnostic, actual count is {parser.ParseDiagnostics.Count}.");
        return parser.ParseDiagnostics[0];
    }

    private static void RequireDiagnosticFacts(
        string expected,
        IReadOnlyList<Diagnostic> actual,
        string label)
    {
        if (expected == "-")
        {
            expected = string.Empty;
        }

        string actualFacts = FormatDiagnosticFacts(actual);
        Require(
            string.Equals(actualFacts, expected, StringComparison.Ordinal),
            $"{label}: diagnostic mismatch; Go={expected}, C#={actualFacts} "
                + $"[{string.Join(" | ", actual.Select(diagnostic => $"TS{diagnostic.Code()}@{diagnostic.Pos()}..{diagnostic.End()}: {diagnostic}"))}].");
    }

    private static string FormatDiagnosticFacts(IReadOnlyList<Diagnostic> diagnostics)
    {
        return string.Join(
            ",",
            diagnostics.Select(diagnostic =>
                Invariant(diagnostic.Code())
                + ":"
                + Invariant(diagnostic.Pos())
                + ":"
                + Invariant(diagnostic.End())
                + ":"
                + Convert.ToBase64String(Encoding.UTF8.GetBytes(diagnostic.ToString()))));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
