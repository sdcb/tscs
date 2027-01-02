// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/checker/flow.go, and
// .reference/TypeScript/tsc/internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the TypeScriptCS checker assignment
// slice using the real Program, binder, diagnostics, Flow, Relations, and Go checker.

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

namespace CheckAssignmentVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, string Mode);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record AssignmentCase(string Id, string Mode, string Source);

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
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "types": []
          },
          "files": ["src/main.ts"]
        }
        """;

    private static AssignmentCase[] BuildCases() =>
    [
        new("simple.number", "binary", "let x: number = 1;\nx = 2;\n"),
        new("simple.literalUnion", "binary", "let x: \"a\" | \"b\" = \"a\";\nx = \"b\";\n"),
        new("simple.mismatchNumber", "binary", "let x: number = 1;\nx = \"bad\";\n"),
        new("simple.mismatchString", "binary", "let x: string = \"ok\";\nx = true;\n"),
        new("simple.literalMismatch", "binary", "let x: 1 | 2 = 1;\nx = 3;\n"),
        new("simple.utf8Mismatch", "binary", "// 中文😀\nlet 值: number = 1;\n值 = \"错\";\n"),
        new("const.basic", "binary", "const x = 1;\nx = 2;\n"),
        new("const.compound", "binary", "const x: number = 1;\nx += 2;\n"),
        new("nonvariable.function", "binary", "function f(): void {}\nf = 1;\n"),
        new("nonvariable.class", "binary", "class C {}\nC = 1;\n"),
        new("nonvariable.enum", "binary", "enum E { A }\nE = 1;\n"),
        new("nonvariable.namespace", "binary", "namespace N { export let value: number = 1; }\nN = 1;\n"),
        new("compound.numberPlus", "binary", "let x: number = 1;\nx += 2;\n"),
        new("compound.numberPlusBadRhs", "binary", "let x: number = 1;\nx += \"s\";\n"),
        new("compound.literalBase", "binary", "let x: \"a\" = \"a\";\nx += \"b\";\n"),
        new("compound.multiply", "binary", "let x: number = 1;\nx *= 2;\n"),
        new("compound.bigintMinus", "binary", "let x: bigint = 1n;\nx -= 2n;\n"),
        new("compound.stringMinus", "binary", "let x: string = \"a\";\nx -= 1;\n"),
        new("compound.numberMinusString", "binary", "let x: number = 1;\nx -= \"a\";\n"),
        new("compound.booleanAnd", "binary", "let x: boolean = true;\nx &= true;\n"),
        new("compound.logicalAndBad", "binary", "let x: number = 1;\nx &&= \"s\";\n"),
        new("compound.logicalOr", "binary", "let x: string = \"a\";\nx ||= \"b\";\n"),
        new("compound.nullish", "binary", "let x: number | undefined = 1;\nx ??= 2;\n"),
        new("compound.nullishBad", "binary", "let x: number = 1;\nx ??= \"s\";\n"),
        new("reference.invalidLiteral", "binary", "1 = 2;\n"),
        new("reference.invalidAdd", "binary", "let x: number = 1;\n(x + 1) = 2;\n"),
        new("reference.parenthesizedIdentifier", "binary", "let x: number = 1;\n(x) = 2;\n"),
        new("postfix.number", "update", "let x: number = 1;\nx++;\n"),
        new("postfix.bigint", "update", "let x: bigint = 1n;\nx++;\n"),
        new("postfix.const", "update", "const x = 1;\nx++;\n"),
        new("postfix.invalidLiteral", "update", "1++;\n"),
        new("postfix.string", "update", "let x: string = \"a\";\nx++;\n"),
        new("postfix.parenthesized", "update", "let x: number = 1;\n(x)++;\n"),
        new("prefix.number", "update", "let x: number = 1;\n++x;\n"),
        new("prefix.const", "update", "const x: number = 1;\n--x;\n"),
        new("prefix.invalidParenthesizedNumber", "update", "++(1);\n"),
        new("update.utf8", "update", "let 数: number = 1;\n数++;\n"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
            AssignmentCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkassignment-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (AssignmentCase item in cases)
                {
                    string projectRoot = CreateFixture(
                        Path.Combine(temporaryDirectory, "cases", item.Id),
                        item.Source);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        item.Mode);
                    csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, RunCSharp(request)));
                    requests.Add(request);
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                int boundaryChecks = VerifyExplicitBoundaries(temporaryDirectory);

                int observationCount = csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length);
                Console.WriteLine(
                    $"PASS checkassignment: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({observationCount.ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundaries.");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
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
    }

    private static string[] RunCSharp(OracleRequest request)
    {
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        var declarations = new List<Node>();
        var identifiers = new List<Node>();
        Node? target = CollectNodes(file.AsNode(), request.Mode, declarations, identifiers);
        if (target is null)
        {
            throw new InvalidDataException($"Case '{request.Id}' has no {request.Mode} target.");
        }

        PrepareIdentifierLinks(checker, identifiers);
        foreach (Node declaration in declarations)
        {
            checker.CheckVariableDeclaration(declaration);
        }

        CheckerType result = request.Mode switch
        {
            "binary" => checker.CheckAssignmentBinaryExpression(target, CheckMode.Normal),
            "update" => checker.CheckAssignmentUpdateExpression(target),
            _ => throw new InvalidDataException($"Unknown mode '{request.Mode}'."),
        };
        var lines = new List<string>();
        Emit(lines, "type", DescribeType(result));
        EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        return [.. lines];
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

    private static Node? CollectNodes(
        Node node,
        string mode,
        List<Node> declarations,
        List<Node> identifiers)
    {
        if (node.Kind == Kind.VariableDeclaration)
        {
            declarations.Add(node);
        }

        if (node.Kind == Kind.Identifier)
        {
            identifiers.Add(node);
        }

        Node? target = null;
        if (mode == "binary" &&
            node is BinaryExpression binary &&
            binary.OperatorToken is { } operatorToken &&
            Ast.IsAssignmentOperator(operatorToken.Kind))
        {
            target = node;
        }
        else if (mode == "update" && node.Kind is Kind.PrefixUnaryExpression or Kind.PostfixUnaryExpression)
        {
            Kind updateOperator = node is PrefixUnaryExpression prefix
                ? prefix.Operator
                : ((PostfixUnaryExpression)node).Operator;
            if (updateOperator is Kind.PlusPlusToken or Kind.MinusMinusToken)
            {
                target = node;
            }
        }

        _ = node.ForEachChild(child =>
        {
            Node? childTarget = CollectNodes(child, mode, declarations, identifiers);
            target ??= childTarget;
            return false;
        });
        return target;
    }

    private static void PrepareIdentifierLinks(CheckerApi checker, IReadOnlyList<Node> identifiers)
    {
        foreach (Node identifier in identifiers)
        {
            Node? parent = identifier.Parent;
            if (parent is not null &&
                parent.Kind == Kind.VariableDeclaration &&
                ReferenceEquals(NodeAccessors.Name(parent), identifier))
            {
                continue;
            }

            _ = checker.GetResolvedSymbol(identifier);
        }
    }

    private static int VerifyExplicitBoundaries(string temporaryDirectory)
    {
        (string Id, string Mode, string Source, string ExpectedToken)[] boundaries =
        [
            (
                "destructuring",
                "binary",
                "let a: number = 0;\n[a] = [1];\n",
                "Destructuring"),
            (
                "property-target",
                "binary",
                "let a: number = 0;\n({ value: a }).value = 1;\n",
                "Property and element"),
            (
                "mixed-bigint-compound",
                "binary",
                "let a: bigint = 1n;\nlet b: number = 1;\na -= b;\n",
                "Mixed number/bigint"),
            (
                "unsigned-bigint-compound",
                "binary",
                "let a: bigint = 1n;\na >>>= 1n;\n",
                "Unsigned-right-shift"),
        ];

        int verified = 0;
        foreach ((string id, string mode, string source, string expectedToken) in boundaries)
        {
            string projectRoot = CreateFixture(
                Path.Combine(temporaryDirectory, "boundary-" + id),
                source);
            var request = new OracleRequest(
                id,
                "tsconfig.json",
                projectRoot.Replace('\\', '/'),
                mode);
            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile file = program.SourceFiles().Single();
            var declarations = new List<Node>();
            var identifiers = new List<Node>();
            Node? target = CollectNodes(file.AsNode(), mode, declarations, identifiers);
            if (target is null)
            {
                throw new InvalidDataException($"Boundary '{id}' has no target.");
            }

            PrepareIdentifierLinks(checker, identifiers);
            foreach (Node declaration in declarations)
            {
                checker.CheckVariableDeclaration(declaration);
            }

            try
            {
                _ = checker.CheckAssignmentBinaryExpression(target, CheckMode.Normal);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                verified++;
                continue;
            }

            throw new InvalidDataException(
                $"Boundary '{id}' did not fail explicitly with '{expectedToken}'.");
        }

        return verified;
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
        return FormattableString.Invariant(
            $"flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};shape={shape}");
    }

    private static string DescribeLiteral(CheckerType type)
    {
        string fresh = type.AsLiteralType().FreshType() == type ? "true" : "false";
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = CheckerApi.GetStringLiteralValue(type);
            return "string:" + Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant() + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = CheckerApi.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return "number:" + bits.ToString("X16", CultureInfo.InvariantCulture) + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = CheckerApi.GetBigIntLiteralValue(type);
            return "bigint:" + (value.Negative ? "true" : "false") + ":" + value.Base10Value + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = CheckerApi.GetBooleanLiteralValue(type);
            return "boolean:" + (value ? "true" : "false") + ":fresh=" + fresh;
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
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        string checkerHook = Path.Combine(AppContext.BaseDirectory, "oracle_checker_hook.go");
        string compilerHook = Path.Combine(AppContext.BaseDirectory, "oracle_compiler_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(checkerHook) || !File.Exists(compilerHook) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingCheckerHook = Path.Combine(overlayDirectory, "oracle_checker_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(checkerHook, backingCheckerHook);
        File.Copy(compilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkassignmentoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualCheckerHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkassignment_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkassignment_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualCheckerHook] = backingCheckerHook.Replace('\\', '/'),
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

    private static string CreateFixture(string projectRoot, string source)
    {
        string sourceDirectory = Path.Combine(projectRoot, "src");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(
            Path.Combine(projectRoot, "tsconfig.json"),
            StrictConfig,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(sourceDirectory, "main.ts"),
            source,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return projectRoot;
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
