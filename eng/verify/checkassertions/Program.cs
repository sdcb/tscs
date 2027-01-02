// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for assertion and
// satisfies checking through the real Program and pinned Go checker.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckAssertionsVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, int Occurrence);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    string Source,
    int ExpressionCount,
    int[] ExpectedCodes);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private const string StrictConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string StrictMtsConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "nodenext",
            "moduleResolution": "nodenext"
          },
          "files": ["src/main.mts"]
        }
        """;

    private const string ErasableConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "erasableSyntaxOnly": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkassertions-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
            var csharpSnapshots = new List<OracleResponse>();
            var requests = new List<OracleRequest>();

            foreach (DifferentialCase item in cases)
            {
                bool isMts = item.Config == StrictMtsConfig;
                string mainPath = isMts ? "src/main.mts" : "src/main.ts";
                string projectRoot = CreateFixture(
                    Path.Combine(fixtureContainer, item.Id),
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                        [mainPath] = item.Source,
                    });
                for (int occurrence = 0; occurrence < item.ExpressionCount; occurrence++)
                {
                    string requestId = item.Id + "." + occurrence.ToString(CultureInfo.InvariantCulture);
                    var request = new OracleRequest(
                        requestId,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        occurrence);
                    string[] lines;
                    try
                    {
                        lines = RunCSharp(request);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        throw new InvalidDataException(
                            $"C# assertion case '{requestId}' failed: {exception.Message}",
                            exception);
                    }

                    VerifyExpectations(item, requestId, lines);
                    csharpSnapshots.Add(new OracleResponse(requestId, string.Empty, lines));
                    requests.Add(request);
                }
            }

            List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                repositoryRoot,
                upstreamInternal,
                upstreamRoot,
                temporaryDirectory,
                requests);
            CompareSnapshots(csharpSnapshots, goSnapshots);

            int deferredChecks = VerifyDeferredAssertionEntry(fixtureContainer);
            int observations = csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length);
            Console.WriteLine(
                $"PASS checkassertions: {requests.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"real-program Go differential expressions across " +
                $"{cases.Length.ToString(CultureInfo.InvariantCulture)} cases " +
                $"({observations.ToString(CultureInfo.InvariantCulture)} observations), " +
                $"{deferredChecks.ToString(CultureInfo.InvariantCulture)} deferred-entry check.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new("as.valid.primitive", StrictConfig, "\"ok\" as string;\n", 1, []),
        new("as.invalid.stringNumber", StrictConfig, "\"x\" as number;\n", 1, [2352]),
        new("as.invalid.numberLiteral", StrictConfig, "1 as \"x\";\n", 1, [2352]),
        new("as.valid.anyUnknown", StrictConfig, "1 as any;\n\"x\" as unknown;\n", 2, []),
        new("as.valid.literal", StrictConfig, "1 as 2;\n", 1, []),
        new("as.valid.conditional", StrictConfig, "(true ? 1 : \"x\") as number;\n", 1, []),
        new("as.valid.unionTarget", StrictConfig, "(true ? \"a\" : 1) as string | number;\n", 1, []),
        new("as.valid.never", StrictConfig, "1 as never;\n", 1, []),
        new("as.invalid.undefined", StrictConfig, "1 as undefined;\n", 1, [2352]),
        new("as.invalid.null", StrictConfig, "null as string;\n", 1, [2352]),
        new("as.invalid.boolean", StrictConfig, "true as string;\n", 1, [2352]),
        new("as.invalid.bigint", StrictConfig, "1n as string;\n", 1, [2352]),
        new("as.invalid.unicode", StrictConfig, "\"中文\" as number;\n", 1, [2352]),
        new("as.nested", StrictConfig, "(1 as unknown) as string;\n", 2, []),
        new("as.targetMissing", StrictConfig, "\"x\" as Missing;\n", 1, [2304]),
        new("as.alias", StrictConfig, "type N = number;\n\"x\" as N;\n", 1, [2352]),
        new("as.typeArgumentConstraint", StrictConfig, "type Constrained<T extends string> = T;\n\"x\" as Constrained<number>;\n", 1, [2344, 2352]),
        new("as.interfaceTypeArgumentConstraint", StrictConfig, "interface Box<T extends string> {}\n(0 as any) as Box<number>;\n", 2, [2344]),
        new("as.inVariable", StrictConfig, "const x = \"x\" as number;\n", 1, [2352]),
        new("as.enum", StrictConfig, "enum E { A = 1 }\n1 as E;\nE.A as number;\n", 2, []),
        new("angle.valid", StrictConfig, "<string>\"ok\";\n", 1, []),
        new("angle.invalid", StrictConfig, "<number>\"bad\";\n", 1, [2352]),
        new("satisfies.valid.string", StrictConfig, "\"ok\" satisfies string;\n", 1, []),
        new("satisfies.invalid.stringNumber", StrictConfig, "\"bad\" satisfies number;\n", 1, [1360]),
        new("satisfies.valid.union", StrictConfig, "\"ok\" satisfies \"ok\" | \"no\";\n", 1, []),
        new("satisfies.invalid.boolean", StrictConfig, "true satisfies string;\n", 1, [1360]),
        new("satisfies.invalid.never", StrictConfig, "1 satisfies never;\n", 1, [1360]),
        new("satisfies.invalid.null", StrictConfig, "null satisfies string;\n", 1, [1360]),
        new("satisfies.valid.bigint", StrictConfig, "1n satisfies bigint;\n", 1, []),
        new("satisfies.valid.literal", StrictConfig, "1 satisfies 1;\n", 1, []),
        new("satisfies.valid.unknown", StrictConfig, "\"x\" satisfies unknown;\n", 1, []),
        new("satisfies.targetMissing", StrictConfig, "\"x\" satisfies Missing;\n", 1, [2304]),
        new("satisfies.alias", StrictConfig, "type S = string;\n\"x\" satisfies S;\n", 1, []),
        new("satisfies.inVariable", StrictConfig, "const x = \"ok\" satisfies string;\n", 1, []),
        new("const.valid", StrictConfig, "\"ok\" as const;\n", 1, []),
        new("const.invalid", StrictConfig, "(1 + 2) as const;\n", 1, [1355]),
        new("mts.reserved", StrictMtsConfig, "<number>1;\n", 1, [7059]),
        new("erasable.syntax", ErasableConfig, "<number>1;\n", 1, [1294]),
        new("utf8.range", StrictConfig, "// 中文\n<number>\"x\";\n", 1, [2352]),
        new("deferred.multiple", StrictConfig, "\"a\" as number;\n1 as string;\n", 2, [2352, 2352]),
        new("deferred.interleaved", StrictConfig, "\"a\" as number;\n\"b\" satisfies number;\n\"c\" as boolean;\n", 3, [1360, 2352, 2352]),
        new("satisfies.ordered", StrictConfig, "1 satisfies number;\n\"x\" satisfies boolean;\n", 2, [1360]),
    ];

    private static string[] RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node[] expressions = CollectAssertions(file.AsNode());
        if (request.Occurrence < 0 || request.Occurrence >= expressions.Length)
        {
            throw new InvalidDataException(
                $"Assertion occurrence {request.Occurrence.ToString(CultureInfo.InvariantCulture)} is out of range for case '{request.Id}'.");
        }

        Node target = expressions[request.Occurrence];
        checker.CheckSourceFile(file, checkUnused: false);
        CheckerType firstType = checker.CheckExpression(target);
        CheckerType secondType = checker.CheckExpression(target);
        string linkShape = "nil";
        if (target.Kind is Kind.AsExpression or Kind.TypeAssertionExpression)
        {
            CheckerType? linkType = checker.AssertionLinks.TryGet(target)?.ExprType;
            if (linkType is not null)
            {
                linkShape = DescribeType(linkType);
            }
        }

        EmitInt(lines, "kind", (int)target.Kind);
        EmitInt(lines, "pos", target.Pos());
        EmitInt(lines, "end", target.End());
        Emit(lines, "type", DescribeType(firstType));
        EmitBool(lines, "sameOnRepeat", ReferenceEquals(firstType, secondType));
        Emit(lines, "link.exprType", linkShape);
        EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        return [.. lines];
    }

    private static Node[] CollectAssertions(Node root)
    {
        var expressions = new List<Node>();
        _ = root.ForEachChild(child =>
        {
            CollectAssertionsInto(child, expressions);
            return false;
        });
        return [.. expressions];
    }

    private static void CollectAssertionsInto(Node node, List<Node> expressions)
    {
        if (node.Kind is Kind.AsExpression or Kind.TypeAssertionExpression or Kind.SatisfiesExpression)
        {
            expressions.Add(node);
        }

        _ = node.ForEachChild(child =>
        {
            CollectAssertionsInto(child, expressions);
            return false;
        });
    }

    private static void VerifyExpectations(DifferentialCase item, string requestId, string[] lines)
    {
        int[] actualCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(static parts => parts.Length == 2 &&
                                   parts[0].StartsWith("diagnostics.", StringComparison.Ordinal) &&
                                   parts[0].EndsWith(".code", StringComparison.Ordinal) &&
                                   parts[0].Split('.').Length == 3)
            .Select(static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .OrderBy(static code => code)
            .ToArray();
        int[] expectedCodes = [.. item.ExpectedCodes.OrderBy(static code => code)];
        if (!actualCodes.SequenceEqual(expectedCodes))
        {
            throw new InvalidDataException(
                $"Case '{requestId}' produced diagnostic codes [{string.Join(',', actualCodes)}], " +
                $"expected [{string.Join(',', expectedCodes)}].");
        }
    }

    private static int VerifyDeferredAssertionEntry(string fixtureContainer)
    {
        string projectRoot = CreateFixture(
            Path.Combine(fixtureContainer, "deferred-assertion-entry"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = StrictConfig,
                ["src/main.ts"] = "\"x\" as number;\n",
            });
        var request = new OracleRequest(
            "deferred-assertion-entry",
            "tsconfig.json",
            projectRoot.Replace('\\', '/'),
            0);
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node[] expressions = CollectAssertions(file.AsNode());
        if (expressions.Length != 1)
        {
            throw new InvalidDataException(
                $"Deferred-entry fixture expected one assertion, got {expressions.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        CheckerType firstType = checker.CheckExpression(expressions[0]);
        CheckerType secondType = checker.CheckExpression(expressions[0]);
        if (!ReferenceEquals(firstType, secondType))
        {
            throw new InvalidDataException("Repeated assertion checks returned different target types.");
        }

        int beforeSourceCheck = checker.Diagnostics.GetDiagnosticsForFile(file)?.Length ?? 0;
        if (beforeSourceCheck != 0)
        {
            throw new InvalidDataException(
                $"Deferred assertion entry produced {beforeSourceCheck.ToString(CultureInfo.InvariantCulture)} diagnostics before source checking.");
        }

        checker.CheckSourceFile(file, checkUnused: false);
        Diagnostic[]? diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file);
        int afterSourceCheck = diagnostics?.Length ?? 0;
        if (afterSourceCheck != 1 || diagnostics![0].Code() != 2352)
        {
            throw new InvalidDataException(
                $"Deferred assertion source check produced {afterSourceCheck.ToString(CultureInfo.InvariantCulture)} diagnostics; expected one TS2352.");
        }

        checker.ProduceDeferredDiagnostics();
        int afterRepeatProduction = checker.Diagnostics.GetDiagnosticsForFile(file)?.Length ?? 0;
        if (afterRepeatProduction != 1)
        {
            throw new InvalidDataException(
                $"Repeated deferred production changed diagnostic count to {afterRepeatProduction.ToString(CultureInfo.InvariantCulture)}.");
        }

        return 1;
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static string DescribeType(CheckerType type)
    {
        string shape = type.Kind() switch
        {
            TypeKind.Intrinsic => "intrinsic:" + type.AsIntrinsicType().IntrinsicName(),
            TypeKind.Literal => DescribeLiteral(type),
            TypeKind.Union => DescribeUnion(type),
            TypeKind.Intersection => "intersection",
            _ => "other",
        };
        Symbol? symbol = type.Symbol();
        string symbolText = symbol is null
            ? "none"
            : Convert.ToHexString(Encoding.UTF8.GetBytes(symbol.Name())).ToLowerInvariant() +
              ":" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture);
        return FormattableString.Invariant(
            $"flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};symbol={symbolText};shape={shape}");
    }

    private static string DescribeLiteral(CheckerType type)
    {
        string fresh = CheckerApi.IsFreshLiteralType(type) ? "true" : "false";
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = CheckerApi.GetStringLiteralValue(type);
            return "string:" + Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant() + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = CheckerApi.GetNumberLiteralValue(type);
            return "number:" + BitConverter.DoubleToUInt64Bits(value.Value).ToString("X16", CultureInfo.InvariantCulture) +
                ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = CheckerApi.GetBigIntLiteralValue(type);
            return "bigint:" + (value.Negative ? "true" : "false") + ":" + value.Base10Value + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool boolean = CheckerApi.GetBooleanLiteralValue(type);
            return "boolean:" + (boolean ? "true" : "false") + ":fresh=" + fresh;
        }

        return "literal:unknown";
    }

    private static string DescribeUnion(CheckerType type)
    {
        CheckerType[] constituents = type.Types() ?? [];
        var parts = new string[constituents.Length];
        for (int index = 0; index < constituents.Length; index++)
        {
            parts[index] = DescribeType(constituents[index]);
        }

        return "union:[" + string.Join(',', parts) + "]";
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkassertions", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkassertions", "oracle_assertions_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkassertions", "oracle_compiler_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) ||
            !File.Exists(oracleHook) ||
            !File.Exists(oracleCompilerHook) ||
            !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_assertions_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkassertionsoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkassertions_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkassertions_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
                [virtualCompilerHook] = backingCompilerHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "-overlay", "overlay.json", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
            },
            requestJson);

        OracleResponse[]? responses = JsonSerializer.Deserialize<OracleResponse[]>(output, JsonOptions);
        if (responses is null)
        {
            throw new InvalidDataException("The Go oracle returned an empty response.");
        }

        return [.. responses];
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static void CompareSnapshots(
        IReadOnlyList<OracleResponse> expectedSnapshots,
        IReadOnlyList<OracleResponse> actualSnapshots)
    {
        if (expectedSnapshots.Count != actualSnapshots.Count)
        {
            throw new InvalidDataException("The C# and Go snapshot counts differ.");
        }

        for (int snapshotIndex = 0; snapshotIndex < expectedSnapshots.Count; snapshotIndex++)
        {
            OracleResponse expected = expectedSnapshots[snapshotIndex];
            OracleResponse actual = actualSnapshots[snapshotIndex];
            if (!string.Equals(expected.Id, actual.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Snapshot ID mismatch: C# '{expected.Id}', Go '{actual.Id}'.");
            }

            if (actual.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Max(expected.Lines.Length, actual.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{expected.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitBool(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitStrings(List<string> lines, string prefix, string[]? values)
    {
        EmitBool(lines, prefix + ".nil", values is null);
        if (values is null)
        {
            return;
        }

        EmitInt(lines, prefix + ".length", values.Length);
        for (int index = 0; index < values.Length; index++)
        {
            Emit(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), values[index]);
        }
    }

    private static void EmitDiagnostics(
        List<string> lines,
        string prefix,
        Diagnostic[]? diagnostics,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostics is null);
        EmitInt(lines, prefix + ".count", diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return;
        }

        for (int index = 0; index < diagnostics.Length; index++)
        {
            EmitDiagnostic(
                lines,
                prefix + "." + index.ToString(CultureInfo.InvariantCulture),
                diagnostics[index],
                normalizeRoot);
        }
    }

    private static void EmitDiagnostic(
        List<string> lines,
        string prefix,
        Diagnostic? diagnostic,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostic is null);
        if (diagnostic is null)
        {
            return;
        }

        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), normalizeRoot)
            : "-";
        EmitInt(lines, prefix + ".code", diagnostic.Code());
        EmitInt(lines, prefix + ".category", (int)diagnostic.Category());
        EmitInt(lines, prefix + ".pos", diagnostic.Pos());
        EmitInt(lines, prefix + ".end", diagnostic.End());
        EmitInt(lines, prefix + ".len", diagnostic.Len());
        Emit(lines, prefix + ".key", diagnostic.MessageKey().Value);
        Emit(lines, prefix + ".text", diagnostic.ToString());
        Emit(lines, prefix + ".file", fileName);
        EmitBool(lines, prefix + ".skipped", diagnostic.SkippedOnNoEmit());
        EmitBool(lines, prefix + ".unnecessary", diagnostic.ReportsUnnecessary());
        EmitBool(lines, prefix + ".deprecated", diagnostic.ReportsDeprecated());
        EmitStrings(lines, prefix + ".args", diagnostic.MessageArgs());

        Diagnostic[]? chain = diagnostic.MessageChain();
        EmitBool(lines, prefix + ".chain.nil", chain is null);
        if (chain is not null)
        {
            EmitInt(lines, prefix + ".chain.length", chain.Length);
            for (int index = 0; index < chain.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".chain." + index.ToString(CultureInfo.InvariantCulture),
                    chain[index],
                    normalizeRoot);
            }
        }

        Diagnostic[]? related = diagnostic.RelatedInformation();
        EmitBool(lines, prefix + ".related.nil", related is null);
        if (related is not null)
        {
            EmitInt(lines, prefix + ".related.length", related.Length);
            for (int index = 0; index < related.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".related." + index.ToString(CultureInfo.InvariantCulture),
                    related[index],
                    normalizeRoot);
            }
        }
    }

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Normalize(string value, string normalizeRoot)
    {
        value = value.Replace('\\', '/');
        string root = normalizeRoot.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }
    }

    private static string CreateFixture(string projectRoot, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(projectRoot);
        foreach ((string relativePath, string contents) in files)
        {
            string fullPath = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return projectRoot;
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkassertions")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ParseArguments(string repositoryRoot, string[] args)
    {
        string? requestedUpstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                requestedUpstream = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckAssertionsVerifier [--upstream <tsc/internal>]");
            }
        }

        string upstream = requestedUpstream ?? Path.Combine(
            Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot,
            "upstream",
            "tsc",
            "internal");
        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "program.go")) ||
            !File.Exists(Path.Combine(upstream, "checker", "checker.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory was not found: {upstream}");
        }

        return upstream;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
