// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/parseoptions.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/Symbols slice using real parsed and bound source files plus a
// temporary read-only-upstream Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckSymbolsVerifier;

internal static class Program
{
    private enum NodeSelector
    {
        Variable,
        Parameter,
        Property,
        PropertySignature,
        Catch,
        Interface,
        Function,
        Class,
    }

    private readonly record struct Fixture(string Key, string Source, NodeSelector Selector);

    private readonly record struct CheckerConfig(
        string Suffix,
        bool StrictNullChecks,
        bool ExactOptionalPropertyTypes,
        bool UseUnknownInCatchVariables);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitFailures = VerifyUnsupportedFailures();
            int linkChecks = VerifyNonMissingType();

            Console.WriteLine(
                $"PASS checker symbols: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover real parsed/bound variables, parameters, properties, " +
                "catch variables, explicit annotations, optionality, widening, and link caches; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported paths failed explicitly; " +
                $"{linkChecks.ToString(CultureInfo.InvariantCulture)} non-missing link checks passed.");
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
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("variable.string", "let x: string;", NodeSelector.Variable),
        new("variable.number", "let x: number;", NodeSelector.Variable),
        new("variable.boolean", "let x: boolean;", NodeSelector.Variable),
        new("variable.any", "let x: any;", NodeSelector.Variable),
        new("variable.unknown", "let x: unknown;", NodeSelector.Variable),
        new("variable.never", "let x: never;", NodeSelector.Variable),
        new("variable.void", "let x: void;", NodeSelector.Variable),
        new("variable.null", "let x: null;", NodeSelector.Variable),
        new("variable.undefined", "let x: undefined;", NodeSelector.Variable),
        new("variable.bigint", "let x: bigint;", NodeSelector.Variable),
        new("variable.symbol", "let x: symbol;", NodeSelector.Variable),
        new("variable.object", "let x: object;", NodeSelector.Variable),
        new("variable.literalString", "let x: \"hello\";", NodeSelector.Variable),
        new("variable.literalNumber", "let x: 42;", NodeSelector.Variable),
        new("variable.negativeNumber", "let x: -42;", NodeSelector.Variable),
        new("variable.literalBoolean", "let x: true;", NodeSelector.Variable),
        new("variable.union", "let x: string | number | false;", NodeSelector.Variable),
        new("variable.intersection", "let x: string & \"a\";", NodeSelector.Variable),
        new("variable.parenthesized", "let x: (string | number);", NodeSelector.Variable),
        new("variable.initializerAnnotated", "let x: number = \"ignored\";", NodeSelector.Variable),
        new("variable.constAnnotated", "const x: string = 42;", NodeSelector.Variable),
        new("parameter.string", "function f(x: string) {}", NodeSelector.Parameter),
        new("parameter.optionalNumber", "function f(x?: number) {}", NodeSelector.Parameter),
        new("parameter.unionOptional", "function f(x?: string | null) {}", NodeSelector.Parameter),
        new("parameter.symbol", "function f(x: symbol) {}", NodeSelector.Parameter),
        new("parameter.functionExpression", "const f = function (x: string): number { return 1; };", NodeSelector.Parameter),
        new("parameter.arrowExplicit", "const f = (x: string): number => 1;", NodeSelector.Parameter),
        new("parameter.objectMethod", "const o = { m(x: string): number { return 1; } };", NodeSelector.Parameter),
        new("property.signatureString", "interface I { x: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptional", "interface I { x?: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptionalLiteral", "interface I { x?: \"a\" | 1; }", NodeSelector.PropertySignature),
        new("property.classString", "class C { x: string; }", NodeSelector.Property),
        new("property.classOptional", "class C { x?: string; }", NodeSelector.Property),
        new("property.classReadonlyOptional", "class C { readonly x?: number; }", NodeSelector.Property),
        new("property.classSymbol", "class C { x: symbol; }", NodeSelector.Property),
        new("catch.any", "try {} catch (e: any) {}", NodeSelector.Catch),
        new("catch.unknown", "try {} catch (e: unknown) {}", NodeSelector.Catch),
        new("catch.disallowedString", "try {} catch (e: string) {}", NodeSelector.Catch),
        new("catch.unannotated", "try {} catch (e) {}", NodeSelector.Catch),
        new("symbol.interfaceOnly", "interface I {}", NodeSelector.Interface),
    ];

    private static List<CheckerConfig> Configs() =>
    [
        new("strict", StrictNullChecks: true, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
        new("strictExactUnknown", StrictNullChecks: true, ExactOptionalPropertyTypes: true, UseUnknownInCatchVariables: true),
        new("loose", StrictNullChecks: false, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();

        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".id", (uint)type.Id());
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
                case TypeKind.Union:
                case TypeKind.Intersection:
                {
                    Emit(prefix + ".aliasNull", type.Alias() is null);
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        Emit(prefix + $".{index}.id", (uint)constituents[index].Id());
                        Emit(prefix + $".{index}.flags", (uint)constituents[index].Flags());
                    }

                    break;
                }
            }
        }

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            Node declaration = SelectDeclaration(file, fixture.Selector);
            Symbol symbol = RequireSymbol(declaration, fixture.Key);
            Node? typeNode = NodeAccessors.Type(declaration);

            foreach (CheckerConfig config in Configs())
            {
                string prefix = fixture.Key + "." + config.Suffix;

                Checker cold = NewChecker(config);
                Emit(prefix + ".baseCount", cold.TypeCount);
                CheckerType first = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".count", cold.TypeCount);
                EmitType(prefix + ".type", first);
                CheckerType second = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", cold.TypeCount);

                ValueSymbolLinks? links = cold.ValueSymbolLinks.TryGet(symbol);
                Emit(prefix + ".link.identity", links is not null && ReferenceEquals(first, links.ResolvedType));
                bool typeNodeIdentity = false;
                if (typeNode is not null)
                {
                    TypeNodeLinks? typeLinks = cold.TypeNodeLinks.TryGet(typeNode);
                    typeNodeIdentity = typeLinks?.ResolvedType is not null &&
                        links?.ResolvedType is not null &&
                        ReferenceEquals(typeLinks.ResolvedType, links.ResolvedType);
                }

                Emit(prefix + ".typeNodeLink.identity", typeNodeIdentity);

                Checker warm = NewChecker(config);
                CheckerType? direct = typeNode is not null ? warm.GetTypeFromTypeNode(typeNode) : null;
                Emit(prefix + ".warm.directCount", warm.TypeCount);
                CheckerType warmResult = warm.GetTypeOfSymbol(symbol);
                Emit(prefix + ".warm.identity", direct is not null && ReferenceEquals(direct, warmResult));
                Emit(prefix + ".warm.count", warm.TypeCount);

                Checker preset = NewChecker(config);
                ValueSymbolLinks presetLinks = preset.ValueSymbolLinks.Get(symbol);
                presetLinks.ResolvedType = preset.UnknownType;
                uint presetCount = preset.TypeCount;
                CheckerType presetResult = preset.GetTypeOfSymbol(symbol);
                Emit(prefix + ".preset.identity", ReferenceEquals(presetResult, preset.UnknownType));
                Emit(prefix + ".preset.countDelta", preset.TypeCount - presetCount);
            }
        }

        return lines;
    }

    private static Checker NewChecker(CheckerConfig config)
    {
        var checker = new Checker
        {
            StrictNullChecks = config.StrictNullChecks,
            ExactOptionalPropertyTypes = config.ExactOptionalPropertyTypes,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = config.UseUnknownInCatchVariables,
        };
        checker.InitializePrimitiveTypes();
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        SourceFile file = ParseSource(source);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-symbols.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static Node SelectDeclaration(SourceFile file, NodeSelector selector)
    {
        Kind targetKind = selector switch
        {
            NodeSelector.Variable or NodeSelector.Catch => Kind.VariableDeclaration,
            NodeSelector.Parameter => Kind.Parameter,
            NodeSelector.Property => Kind.PropertyDeclaration,
            NodeSelector.PropertySignature => Kind.PropertySignature,
            NodeSelector.Interface => Kind.InterfaceDeclaration,
            NodeSelector.Function => Kind.FunctionDeclaration,
            NodeSelector.Class => Kind.ClassDeclaration,
            _ => throw new InvalidOperationException("Unknown node selector."),
        };

        Node? found = null;
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException(
            $"No {targetKind} node found for selector {selector}.");
    }

    private static Symbol RequireSymbol(Node declaration, string key)
    {
        return NodeAccessors.DeclarationData(declaration)?.Symbol
            ?? throw new InvalidOperationException($"Declaration '{key}' has no bound symbol.");
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, NodeSelector Selector, string ExpectedToken)[] cases =
        [
            ("let x: Missing;", NodeSelector.Variable, "TypeReference"),
            ("let x: string[];", NodeSelector.Variable, "ArrayType"),
            ("let x;", NodeSelector.Variable, "unannotated declaration type inference"),
            ("function f(x) {}", NodeSelector.Parameter, "contextual parameter type resolution"),
            ("const f = (x: string) => 1;", NodeSelector.Parameter, "isContextSensitive expression analysis"),
            ("function f() {}", NodeSelector.Function, "getTypeOfFuncClassEnumModule"),
            ("class C {}", NodeSelector.Class, "getTypeOfFuncClassEnumModule"),
        ];

        foreach ((string source, NodeSelector selector, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Node declaration = SelectDeclaration(file, selector);
            Symbol symbol = RequireSymbol(declaration, selector.ToString());
            Checker checker = NewChecker(Configs()[0]);
            ExpectUnsupported(() => checker.GetTypeOfSymbol(symbol), expectedToken);
            if (checker.ValueSymbolLinks.TryGet(symbol)?.ResolvedType is not null)
            {
                throw new InvalidDataException(
                    $"Unsupported symbol path cached a type for '{source}'.");
            }
        }

        Checker syntheticChecker = NewChecker(Configs()[0]);
        (SymbolFlags Flags, CheckFlags CheckFlags, string ExpectedToken)[] symbolCases =
        [
            (SymbolFlags.Property, CheckFlags.DeferredType, "getTypeOfSymbolWithDeferredType"),
            (SymbolFlags.Property, CheckFlags.Instantiated, "getTypeOfInstantiatedSymbol"),
            (SymbolFlags.Property, CheckFlags.Mapped, "getTypeOfMappedSymbol"),
            (SymbolFlags.Property, CheckFlags.ReverseMapped, "getTypeOfReverseMappedSymbol"),
            (SymbolFlags.Property | SymbolFlags.Accessor, CheckFlags.None, "getTypeOfAccessors"),
            (SymbolFlags.Function, CheckFlags.None, "getTypeOfFuncClassEnumModule"),
            (SymbolFlags.Alias, CheckFlags.None, "getTypeOfAlias"),
        ];

        foreach ((SymbolFlags flags, CheckFlags checkFlags, string expectedToken) in symbolCases)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetFlags(flags);
            symbol.SetCheckFlags(checkFlags);
            ExpectUnsupported(() => syntheticChecker.GetTypeOfSymbol(symbol), expectedToken);
        }

        Symbol typeOnly = Symbol.NewSymbol();
        typeOnly.SetFlags(SymbolFlags.Interface);
        uint beforeFallback = syntheticChecker.TypeCount;
        CheckerType fallback = syntheticChecker.GetTypeOfSymbol(typeOnly);
        if (!ReferenceEquals(fallback, syntheticChecker.ErrorType) ||
            syntheticChecker.TypeCount != beforeFallback)
        {
            throw new InvalidDataException("Unhandled symbol flags did not return the cached error type.");
        }

        return cases.Length + symbolCases.Length;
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

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}'.");
    }

    private static int VerifyNonMissingType()
    {
        SourceFile file = ParseAndBind("interface I { x?: string; }");
        Node declaration = SelectDeclaration(file, NodeSelector.PropertySignature);
        Symbol symbol = RequireSymbol(declaration, "nonMissing");

        Checker exact = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType optional = exact.GetTypeOfSymbol(symbol);
        CheckerType nonMissing = exact.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(optional, exact.UndefinedOrMissingType) &&
            (optional.Flags() & TypeFlags.Union) == 0)
        {
            throw new InvalidDataException("Exact optional symbol type is not a union.");
        }

        if (!ReferenceEquals(nonMissing, exact.StringType))
        {
            throw new InvalidDataException("GetNonMissingTypeOfSymbol did not remove the missing constituent.");
        }

        Checker looseOptional = CreateChecker(useUnknownInCatch: false, exactOptional: false);
        CheckerType looseSymbolType = looseOptional.GetTypeOfSymbol(symbol);
        CheckerType looseNonMissing = looseOptional.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(looseSymbolType, looseNonMissing))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol changed a non-exact optional type.");
        }

        SourceFile unionFile = ParseAndBind("interface I { x?: string | null; }");
        Node unionDeclaration = SelectDeclaration(unionFile, NodeSelector.PropertySignature);
        Symbol unionSymbol = RequireSymbol(unionDeclaration, "nonMissingUnion");
        Checker unionChecker = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType declaredUnion = unionChecker.GetTypeFromTypeNode(
            NodeAccessors.Type(unionDeclaration)
                ?? throw new InvalidOperationException("Optional property has no type node."));
        CheckerType unionOptional = unionChecker.GetTypeOfSymbol(unionSymbol);
        CheckerType unionNonMissing = unionChecker.GetNonMissingTypeOfSymbol(unionSymbol);
        if ((unionOptional.Types()?.Length ?? 0) != 3 ||
            !ReferenceEquals(unionNonMissing, declaredUnion))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol did not preserve the declared multi-member union identity.");
        }

        return 3;
    }

    private static Checker CreateChecker(bool useUnknownInCatch, bool exactOptional)
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = exactOptional,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = useUnknownInCatch,
        };
        checker.InitializePrimitiveTypes();
        return checker;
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
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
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
            "tscs-checksymbols-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksymbols_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checksymbolsoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSCheckSymbolsOracle() {\n" +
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 90 seconds.");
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
