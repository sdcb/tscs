// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go, internal/parser, internal/binder,
// internal/ast, and internal/core.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the shared indexed-access helper.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckPropsCheckArrayVerifier;

internal static class Program
{
    private readonly record struct Config(bool StrictNullChecks, bool NoImplicitAny);

    private enum Op
    {
        Element,
        IndexedQuery,
    }

    private readonly record struct Fixture(string Key, string Source, Op Op, Config Config);

    private static readonly Config DefaultConfig = new(StrictNullChecks: true, NoImplicitAny: true);

    private static Fixture F(string key, string source, Op op, Config? config = null) =>
        new(key, source, op, config ?? DefaultConfig);

    private static Fixture[] Fixtures() =>
    [
        F("tuple.literal0", "declare let value: [number, string]; value[0];", Op.Element),
        F("tuple.literal1", "declare let value: [number, string]; value[1];", Op.Element),
        F("tuple.string0", "declare let value: [number, string]; value[\"0\"];", Op.Element),
        F("tuple.length", "declare let value: [number, string]; value[\"length\"];", Op.Element),
        F("tuple.outOfRange", "declare let value: [number, string]; value[2];", Op.Element),
        F("tuple.negative", "declare let value: [number, string]; value[-1];", Op.Element),
        F("tuple.unionIndex", "declare let value: [number, string]; declare let key: 0 | 1; value[key];", Op.Element),
        F("tuple.optionalChain", "declare let value: [number, string] | null; value?.[0];", Op.Element),
        F("tuple.invalidBoolean", "declare let value: [number, string]; value[true];", Op.Element),
        F("tuple.readonlyWrite", "declare let value: readonly [number, string]; value[0] = 1;", Op.Element),
        F("query.tuple0", "declare let value: [number, string]; value[0];", Op.IndexedQuery),
        F("query.tupleUnion", "declare let value: [number, string]; declare let key: 0 | 1; value[key];", Op.IndexedQuery),
        F("query.tupleOutOfRange", "declare let value: [number, string]; value[2];", Op.IndexedQuery),
        F("query.tupleLength", "declare let value: [number, string]; value[\"length\"];", Op.IndexedQuery),
        F("query.tupleString1", "declare let value: [number, string]; value[\"1\"];", Op.IndexedQuery),
        F("query.interfaceIndex", "interface Dict { [key: string]: boolean; } declare let value: Dict; value[\"flag\"];", Op.IndexedQuery),
        F("query.primitiveUnionNumber", "declare let value: 1 | \"s\"; declare let index: number; value[index];", Op.IndexedQuery),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            Console.WriteLine(
                $"PASS check props array: {expected.Count.ToString(CultureInfo.InvariantCulture)} Go differential observations " +
                $"across {Fixtures().Length.ToString(CultureInfo.InvariantCulture)} unified indexed-access fixtures.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        foreach (Fixture fixture in Fixtures())
        {
            RunFixture(lines, fixture);
        }

        return lines;
    }

    private static void RunFixture(List<string> lines, Fixture fixture)
    {
        SourceFile file = ParseAndBind(fixture.Source);
        Checker checker = NewChecker(fixture.Config, file);
        Node access = FindNode(file, Kind.ElementAccessExpression);
        CheckerType? result;
        bool? arrayLike = null;
        if (fixture.Op == Op.Element)
        {
            // Exercise the normal CheckExpressionWorker element-access dispatch.
            result = checker.CheckExpression(access);
        }
        else
        {
            ElementAccessExpression element = NodeCasts.AsElementAccessExpression(access);
            Node indexNode = element.ArgumentExpression
                ?? throw new InvalidOperationException("Element access has no argument.");
            Node variable = FindVariable(file, "value");
            Symbol symbol = NodeAccessors.DeclarationData(variable)?.Symbol
                ?? throw new InvalidOperationException("Variable declaration has no symbol.");
            CheckerType objectType = checker.GetTypeOfSymbol(symbol);
            if (Checker.IsTupleType(objectType))
            {
                arrayLike = checker.IsArrayLikeType(objectType);
            }
            CheckerType indexType = checker.CheckExpression(indexNode);
            result = checker.GetIndexedAccessTypeOrUndefined(
                objectType,
                indexType,
                AccessFlags.None,
                accessNode: null,
                alias: null);
        }

        checker.ProduceDeferredDiagnostics();
        string prefix = fixture.Key;
        Emit(lines, prefix + ".result.nil", result is null);
        if (arrayLike is not null)
        {
            Emit(lines, prefix + ".result.arrayLike", arrayLike.Value);
        }
        if (result is not null)
        {
            Emit(lines, prefix + ".result.flags", (uint)result.Flags());
            Emit(lines, prefix + ".result.objectFlags", (uint)result.ObjectFlags());
            Emit(lines, prefix + ".result.kind", (byte)result.Kind());
            Emit(lines, prefix + ".result.text", checker.TypeToString(result));
        }

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
        Emit(lines, prefix + ".diag.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            EmitDiagnostic(lines, prefix + ".diag." + index.ToString(CultureInfo.InvariantCulture), diagnostics[index]);
        }
    }

    private static Checker NewChecker(Config config, SourceFile file)
    {
        var options = new CompilerOptions
        {
            Target = ScriptTarget.LatestStandard,
            StrictNullChecks = config.StrictNullChecks ? Tristate.TSTrue : Tristate.TSFalse,
            NoImplicitAny = config.NoImplicitAny ? Tristate.TSTrue : Tristate.TSFalse,
            ExactOptionalPropertyTypes = Tristate.TSFalse,
            NoUncheckedIndexedAccess = Tristate.TSFalse,
            NoPropertyAccessFromIndexSignature = Tristate.TSFalse,
            VerbatimModuleSyntax = Tristate.TSUnknown,
        };
        var checker = new Checker
        {
            StrictNullChecks = config.StrictNullChecks,
            NoImplicitAny = config.NoImplicitAny,
            CanCollectSymbolAliasAccessibilityData = true,
            CompilerOptions = options,
            Files = [file],
        };
        checker.FileIndexMap = new Dictionary<SourceFile, int>(ReferenceEqualityComparer.Instance)
        {
            [file] = 0,
        };
        checker.UndefinedSymbol = checker.NewSymbol(SymbolFlags.Property, "undefined");
        checker.ArgumentsSymbol = checker.NewSymbol(SymbolFlags.Property, "arguments");
        checker.RequireSymbol = checker.NewSymbol(SymbolFlags.Property, "require");
        checker.UnknownSymbol = checker.NewSymbol(SymbolFlags.Property, "unknown");
        checker.GlobalThisSymbol = checker.NewSymbolEx(SymbolFlags.Module, "globalThis", CheckFlags.Readonly);
        checker.GlobalThisSymbol.SetExports(checker.Globals, checker.SymbolExtraArena);
        checker.Globals.Set(checker.GlobalThisSymbol.Name(), checker.GlobalThisSymbol);
        checker.InitializePrimitiveTypes();
        checker.InitializeGlobals();
        CheckerType globalObjectType = checker.NewObjectType(ObjectFlags.Anonymous, symbol: null);
        checker.SetStructuredTypeMembers(globalObjectType, null, null, null, null);
        checker.GlobalObjectType = globalObjectType;
        checker.GlobalStringType = globalObjectType;
        checker.GlobalNumberType = globalObjectType;
        checker.GlobalBigIntType = globalObjectType;
        checker.GlobalBooleanType = globalObjectType;
        checker.GlobalESSymbolType = globalObjectType;
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-props-checkarray.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindNode(SourceFile file, Kind kind)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == kind)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException($"No {kind} node found.");
    }

    private static Node FindVariable(SourceFile file, string name)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.VariableDeclaration &&
                AstApi.GetNameOfDeclaration(node) is { } declarationName &&
                NodeAccessors.Text(declarationName) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException($"No variable '{name}' found.");
    }

    private static void Emit(List<string> lines, string key, object? value)
    {
        string text = value switch
        {
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? string.Empty,
        };
        lines.Add(key + "\t" + text);
    }

    private static void EmitDiagnostic(List<string> lines, string prefix, Diagnostic diagnostic)
    {
        Emit(lines, prefix + ".code", diagnostic.Code());
        Emit(lines, prefix + ".category", (int)diagnostic.Category());
        Emit(lines, prefix + ".pos", diagnostic.Pos());
        Emit(lines, prefix + ".end", diagnostic.End());
        Emit(lines, prefix + ".text", diagnostic.ToString());
        Diagnostic[] chain = diagnostic.MessageChain() ?? [];
        Emit(lines, prefix + ".chain.count", chain.Length);
        for (int index = 0; index < chain.Length; index++)
        {
            EmitDiagnosticEntry(lines, prefix + ".chain." + index.ToString(CultureInfo.InvariantCulture), chain[index]);
        }

        Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
        Emit(lines, prefix + ".related.count", related.Length);
        for (int index = 0; index < related.Length; index++)
        {
            EmitDiagnosticEntry(lines, prefix + ".related." + index.ToString(CultureInfo.InvariantCulture), related[index]);
        }
    }

    private static void EmitDiagnosticEntry(List<string> lines, string prefix, Diagnostic diagnostic)
    {
        Emit(lines, prefix + ".code", diagnostic.Code());
        Emit(lines, prefix + ".pos", diagnostic.Pos());
        Emit(lines, prefix + ".end", diagnostic.End());
        Emit(lines, prefix + ".text", diagnostic.ToString());
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else if (args[index].StartsWith("--upstream=", StringComparison.Ordinal))
            {
                explicitPath = args[index]["--upstream=".Length..];
            }
        }

        explicitPath ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        string? candidate = explicitPath is not null
            ? Path.GetFullPath(explicitPath)
            : Path.Combine(FindRepositoryRoot(), ".reference", "TypeScript", "tsc", "internal");
        foreach (string path in CandidateUpstreamPaths(candidate))
        {
            string fullPath = Path.GetFullPath(path);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static IEnumerable<string> CandidateUpstreamPaths(string path)
    {
        yield return path;
        yield return Path.Combine(path, "internal");
        yield return Path.Combine(path, "tsc", "internal");
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root was not found.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkprops-checkarray-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkprops_checkarray_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkpropscheckarrayoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckPropsCheckArrayOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: " + stderr);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedText}\nGo: {actualText}");
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
