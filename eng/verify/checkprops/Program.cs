// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go, internal/parser, internal/binder,
// internal/ast, and internal/core.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for TypeScriptCS Checker/PropertyAccess.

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

namespace CheckPropsVerifier;

internal static class Program
{
    private readonly record struct Config(
        bool StrictNullChecks,
        bool NoImplicitAny,
        bool ExactOptional,
        bool NoUncheckedIndexed,
        bool NoPropertyAccessFromIndexSignature);

    private enum Op
    {
        Property,
        PropertyOptional,
        PropertyWrapper,
        PropertyReference,
        PropertyCall,
        Element,
        ElementOptional,
        ElementWrapper,
    }

    private readonly record struct Fixture(string Key, string Source, Config Config, Op Op);

    private static Config Cfg(
        bool strictNullChecks = true,
        bool noImplicitAny = true,
        bool exactOptional = false,
        bool noUncheckedIndexed = false,
        bool noPropertyAccessFromIndexSignature = false) =>
        new(strictNullChecks, noImplicitAny, exactOptional, noUncheckedIndexed, noPropertyAccessFromIndexSignature);

    private static Fixture F(string key, string source, Op op, Config? config = null) =>
        new(key, source, config ?? Cfg(), op);

    private static Fixture[] Fixtures() =>
    [
        F("property.exists", "interface Point { x: number; } declare let value: Point; value.x;", Op.Property),
        F("property.optional", "interface Options { name?: string; } declare let value: Options; value.name;", Op.Property),
        F("property.missing2339", "interface Point { x: number; } declare let value: Point; value.absent;", Op.Property),
        F("property.utf8Missing2339", "// 中文😀\ninterface 点 { 值: number; } declare let value: 点; value.缺失;", Op.Property),
        F("property.suggestion", "interface Point { xValue: number; } declare let value: Point; value.xValu;", Op.Property),
        F("property.suggestionTie", "interface Point { abce: number; abcd: number; } declare let value: Point; value.abcf;", Op.Property),
        F("property.readonlyWrite", "interface Point { readonly x: number; } declare let value: Point; value.x = 1;", Op.Property),
        F("property.nullStrict", "interface Point { x: number; } declare let value: Point | null; value.x;", Op.Property),
        F("property.nullUndefinedStrict", "interface Point { x: number; } declare let value: Point | null | undefined; value.x;", Op.Property),
        F("property.optionalChain", "interface Point { x: number; } declare let value: Point | null; value?.x;", Op.PropertyOptional),
        F("property.any", "declare let value: any; value.x;", Op.Property),
        F("property.indexSignature", "interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;", Op.Property),
        F("property.noPropertyAccessFromIndexSignature", "interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;", Op.Property, Cfg(noPropertyAccessFromIndexSignature: true)),
        F("property.noUncheckedIndexedAccess", "interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;", Op.Property, Cfg(noUncheckedIndexed: true)),
        F("property.wrapperNull", "null.x;", Op.PropertyWrapper),
        F("property.wrapperOptionalNull", "null?.x;", Op.PropertyWrapper),
        F("class.thisInstanceConstruction", "class Point { x: number; constructor(x: number) { this.x = x; } }", Op.Property),
        F("class.privateSelfAccess", "class Vault { private token: number = 1; read(): number { return this.token; } }", Op.PropertyReference),
        F("class.privateSelfMethodReference", "class Vault { private read(): number { return this.read(); } }", Op.PropertyCall),
        F("class.privateOutsideAccess", "class Secret { private token: number = 1; } declare let secret: Secret; secret.token;", Op.PropertyReference),
        F("class.privateSuggestionFiltered", "class Secret { private secretName: number = 1; } declare let secret: Secret; secret.secretNam;", Op.Property),
        F("property.intersection", "interface A { a: number; } interface B { b: string; } declare let both: A & B; both.a;", Op.Property),
        F("property.intersectionNullUnion", "interface A { a: number; } interface B { b: string; } declare let both: (A & B) | null; both.a;", Op.Property),
        F("property.intersectionOptional", "interface A { a: number; } interface B { b: string; } declare let both: (A & B) | null; both?.a;", Op.PropertyOptional),
        F("property.instantiableThis", "class Box { value: number = 1; read(): number { return this.value; } }", Op.Property),
        F("property.instantiableOptionalThis", "class Box { value: number = 1; read(): number { return this?.value; } }", Op.PropertyOptional),
        F("property.unknownOptionalChain", "declare let value: unknown; value?.x;", Op.PropertyOptional),
        F("element.named", "interface Bag { x: number; } declare let value: Bag; value[\"x\"];", Op.Element),
        F("element.missing", "interface Bag { x: number; } declare let value: Bag; value[\"missing\"];", Op.Element),
        F("element.stringIndex", "interface Dict { [key: string]: boolean; } declare let value: Dict; value[\"flag\"];", Op.Element),
        F("element.numberIndex", "interface Dict { [key: string]: boolean; } declare let value: Dict; value[0];", Op.Element),
        F("element.readonlyWrite", "interface Dict { readonly [key: string]: boolean; } declare let value: Dict; value[\"flag\"] = true;", Op.Element),
        F("element.namedReadonlyWrite", "interface Bag { readonly x: number; } declare let value: Bag; value[\"x\"] = 1;", Op.Element),
        F("element.suggestion", "interface Bag { xValue: number; } declare let value: Bag; value[\"xValu\"];", Op.Element),
        F("element.noUncheckedIndexedAccess", "interface Dict { [key: string]: boolean; } declare let value: Dict; value[\"flag\"];", Op.Element, Cfg(noUncheckedIndexed: true)),
        F("element.any", "declare let value: any; value[\"x\"];", Op.Element),
        F("element.nullStrict", "interface Bag { x: number; } declare let value: Bag | null; value[\"x\"];", Op.Element),
        F("element.optionalChain", "interface Bag { x: number; } declare let value: Bag | null; value?.[\"x\"];", Op.ElementOptional),
        F("element.badIndex", "interface Point { x: number; } declare let value: Point; value[true];", Op.Element),
        F("element.wrapperNull", "null[\"x\"];", Op.ElementWrapper),
        F("element.wrapperOptionalNull", "null?.[\"x\"];", Op.ElementWrapper),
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
            int boundaryChecks = VerifyExplicitBoundaries();
            Console.WriteLine(
                $"PASS check props: {expected.Count.ToString(CultureInfo.InvariantCulture)} Go differential observations " +
                $"across {Fixtures().Length.ToString(CultureInfo.InvariantCulture)} fixtures and " +
                $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit boundary checks.");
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
        CheckerType result;
        Node? checkedAccess = null;

        switch (fixture.Op)
        {
            case Op.Property:
            case Op.PropertyOptional:
            case Op.PropertyWrapper:
            case Op.PropertyReference:
            {
                Node access = FindNode(file, Kind.PropertyAccessExpression);
                checkedAccess = access;
                // Exercise the normal CheckExpressionWorker dispatch used by the checker.
                result = checker.CheckExpression(access);
                break;
            }
            case Op.PropertyCall:
            {
                Node call = FindNode(file, Kind.CallExpression);
                Node access = NodeAccessors.Expression(call)
                    ?? throw new InvalidOperationException("Method call has no expression.");
                if (access.Kind != Kind.PropertyAccessExpression)
                {
                    throw new InvalidOperationException("Method call expression is not a property access.");
                }

                checkedAccess = access;
                result = checker.CheckExpression(call);
                break;
            }
            case Op.Element:
            case Op.ElementOptional:
            case Op.ElementWrapper:
            {
                Node access = FindNode(file, Kind.ElementAccessExpression);
                // Exercise the normal CheckExpressionWorker dispatch used by the checker.
                result = checker.CheckExpression(access);
                break;
            }
            default:
                throw new InvalidOperationException("Unknown fixture operation.");
        }

        checker.ProduceDeferredDiagnostics();
        string prefix = fixture.Key;
        Emit(lines, prefix + ".result.flags", (uint)result.Flags());
        Emit(lines, prefix + ".result.objectFlags", (uint)result.ObjectFlags());
        Emit(lines, prefix + ".result.kind", (byte)result.Kind());
        Emit(lines, prefix + ".result.text", checker.TypeToString(result));
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
        Emit(lines, prefix + ".diag.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            EmitDiagnostic(lines, prefix + ".diag." + index.ToString(CultureInfo.InvariantCulture), diagnostics[index]);
        }

        if (fixture.Op is Op.PropertyReference or Op.PropertyCall)
        {
            Symbol? resolvedSymbol = checkedAccess is null
                ? null
                : checker.SymbolNodeLinks.TryGet(checkedAccess)?.ResolvedSymbol;
            Emit(lines, prefix + ".reference.symbol", resolvedSymbol?.Name() ?? "<none>");
            Emit(
                lines,
                prefix + ".reference.kinds",
                resolvedSymbol is null ? 0u : (uint)checker.GetSymbolReferenceKinds(resolvedSymbol));
        }
    }

    private static Checker NewChecker(Config config, SourceFile file)
    {
        var options = new CompilerOptions
        {
            Target = ScriptTarget.LatestStandard,
            StrictNullChecks = config.StrictNullChecks ? Tristate.TSTrue : Tristate.TSFalse,
            NoImplicitAny = config.NoImplicitAny ? Tristate.TSTrue : Tristate.TSFalse,
            ExactOptionalPropertyTypes = config.ExactOptional ? Tristate.TSTrue : Tristate.TSFalse,
            NoUncheckedIndexedAccess = config.NoUncheckedIndexed ? Tristate.TSTrue : Tristate.TSFalse,
            NoPropertyAccessFromIndexSignature = config.NoPropertyAccessFromIndexSignature ? Tristate.TSTrue : Tristate.TSFalse,
            VerbatimModuleSyntax = Tristate.TSUnknown,
        };
        var checker = new Checker
        {
            StrictNullChecks = config.StrictNullChecks,
            ExactOptionalPropertyTypes = config.ExactOptional,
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
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-props.ts");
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

    private static int VerifyExplicitBoundaries()
    {
        SourceFile file = ParseAndBind("interface P { readonly x: number; } declare let value: P; value.x;");
        Checker checker = NewChecker(Cfg(), file);
        Node access = FindNode(file, Kind.PropertyAccessExpression);
        Node left = NodeAccessors.Expression(access) ?? throw new InvalidOperationException("Missing receiver.");
        CheckerType leftType = checker.CheckExpression(left);
        CheckerType result = checker.CheckPropertyAccessExpression(access, CheckMode.Normal, writeOnly: false);
        if (!ReferenceEquals(result, checker.NumberType))
        {
            throw new InvalidDataException("Readonly property read did not resolve to number.");
        }

        CheckerType optional = checker.PropagateOptionalTypeMarker(checker.NumberType!, access, wasOptional: true);
        if (!ReferenceEquals(optional, checker.PropagateOptionalTypeMarker(checker.NumberType!, access, wasOptional: true)))
        {
            throw new InvalidDataException("Optional-chain marker union identity was not reused.");
        }

        CheckerType typeParameter = checker.NewTypeParameter(symbol: null);
        CheckerType deferredIndex = checker.GetIndexedAccessType(leftType, typeParameter);
        if ((deferredIndex.Flags() & TypeFlags.IndexedAccess) == 0 ||
            !ReferenceEquals(deferredIndex.AsIndexedAccessType().ObjectType(), leftType) ||
            !ReferenceEquals(deferredIndex.AsIndexedAccessType().IndexType(), typeParameter) ||
            !ReferenceEquals(deferredIndex, checker.GetIndexedAccessType(leftType, typeParameter)))
        {
            throw new InvalidDataException("Generic indexed access did not produce the cached deferred type.");
        }

        SourceFile privateFile = ParseAndBind("class C { #x = 1; m() { return this.#x; } }");
        Checker privateChecker = NewChecker(Cfg(), privateFile);
        Node privateAccess = FindNode(privateFile, Kind.PropertyAccessExpression);
        Node privateLeft = NodeAccessors.Expression(privateAccess)
            ?? throw new InvalidOperationException("Private access has no receiver.");
        ExpectUnsupported(
            () => privateChecker.CheckPropertyAccessExpressionOrQualifiedName(
                privateAccess,
                privateLeft,
                privateChecker.AnyType!,
                NodeAccessors.Name(privateAccess)!,
                CheckMode.Normal,
                writeOnly: false),
            "private identifier property access");

        SourceFile duplicateFile = ParseAndBind("interface P { x: number; } declare let value: P; value.missing;");
        Checker duplicateChecker = NewChecker(Cfg(), duplicateFile);
        Node duplicateAccess = FindNode(duplicateFile, Kind.PropertyAccessExpression);
        _ = duplicateChecker.CheckPropertyAccessExpression(duplicateAccess, CheckMode.Normal, writeOnly: false);
        _ = duplicateChecker.CheckPropertyAccessExpression(duplicateAccess, CheckMode.Normal, writeOnly: false);
        duplicateChecker.ProduceDeferredDiagnostics();
        duplicateChecker.ProduceDeferredDiagnostics();
        Diagnostic[] duplicateDiagnostics = duplicateChecker.Diagnostics.GetDiagnosticsForFile(duplicateFile) ?? [];
        if (duplicateDiagnostics.Length != 1 || duplicateDiagnostics[0].Code() != 2339)
        {
            throw new InvalidDataException("Deferred nonexistent-property diagnostics were not deduplicated.");
        }

        return 5;
    }

    private static void ExpectUnsupported(Action action, string expectedToken)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException($"Expected explicit unsupported boundary '{expectedToken}'.");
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
            "tscs-checkprops-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkprops_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkpropsoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSCheckPropsOracle() {\n" +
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
