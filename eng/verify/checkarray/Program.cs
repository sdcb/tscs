// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Standalone Go differential verifier for Checker/ArrayLiterals.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: loads real bundled library declarations through the
// production ProgramGraph/Checker.Program, checks array literals through the new
// ArrayLiterals entry, and compares semantic type shapes with the pinned Go checker.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckArrayVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, int Mode);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    string Source,
    CheckMode Mode = CheckMode.Normal);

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
            "strict": true,
            "noImplicitAny": false,
            "target": "es5",
            "lib": ["es5"]
          },
          "files": ["main.ts"]
        }
        """;

    private const string LooseNullConfig = """
        {
          "compilerOptions": {
            "strict": true,
            "strictNullChecks": false,
            "noImplicitAny": false,
            "target": "es5",
            "lib": ["es5"]
          },
          "files": ["main.ts"]
        }
        """;

    private const string ExactConfig = """
        {
          "compilerOptions": {
            "strict": true,
            "exactOptionalPropertyTypes": true,
            "noImplicitAny": false,
            "target": "es5",
            "lib": ["es5"]
          },
          "files": ["main.ts"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(args);
            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkarray-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var requests = new List<OracleRequest>(cases.Length);
                var expected = new List<OracleResponse>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    string projectRoot = CreateFixture(Path.Combine(temporaryDirectory, item.Id), item);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        (int)item.Mode);
                    requests.Add(request);
                    try
                    {
                        expected.Add(new OracleResponse(item.Id, string.Empty, RunCSharp(request).ToArray()));
                    }
                    catch (Exception exception) when (
                        exception is InvalidOperationException or NotSupportedException)
                    {
                        throw new InvalidDataException(
                            $"C# oracle error in case '{item.Id}': {exception}",
                            exception);
                    }
                }

                List<OracleResponse> actual = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(expected, actual);
                int boundaries = VerifyExplicitBoundaries(temporaryDirectory);
                int integrations = VerifyUnifiedObjectLiteralIntegration(temporaryDirectory);
                Console.WriteLine(
                    $"PASS check array: {cases.Length.ToString(CultureInfo.InvariantCulture)} real Go differential cases " +
                    $"({expected.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations) and " +
                    $"{boundaries.ToString(CultureInfo.InvariantCulture)} explicit dependency boundaries, and " +
                    $"{integrations.ToString(CultureInfo.InvariantCulture)} unified object-literal integration checks.");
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
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new("basic-number-array", StrictConfig, "const value = [1, 2, 3];"),
        new("mixed-array", StrictConfig, "const value = [1, \"s\", true];"),
        new("empty-strict", StrictConfig, "const value = [];"),
        new("empty-loose-null", LooseNullConfig, "const value = [];"),
        new("force-tuple", StrictConfig, "const value = [1, \"s\", true];", CheckMode.ForceTuple),
        new("const-assertion-as", StrictConfig, "const value = [1, \"s\", true] as const;"),
        new("const-assertion-angle", StrictConfig, "const value = <const>[1, \"s\", true];"),
        new("nonconst-assertion-element", StrictConfig, "const value = [[1] as number[]];"),
        new("nested-const-assertion", StrictConfig, "const value = [[1, 2], [\"a\", \"b\"]] as const;"),
        new("spread-array-element", StrictConfig, "const value = [...[1, 2], \"x\"];"),
        new("spread-const-tuple", StrictConfig, "const value = [...([1, \"s\"] as const), true];"),
        new("spread-inside-const", StrictConfig, "const value = [...[1, \"s\"]] as const;"),
        new("force-tuple-spread", StrictConfig, "const value = [...([1, 2] as const), 3];", CheckMode.ForceTuple),
        new("contextual-tuple", StrictConfig, "const value: [number, string] = [1, \"s\"];"),
        new("contextual-array", StrictConfig, "const value: number[] = [1, 2, 3];"),
        new("contextual-string-array", StrictConfig, "const value: string[] = [\"a\", \"b\"];"),
        new("contextual-readonly-const", StrictConfig, "const value: readonly [number, string] = [1, \"s\"] as const;"),
        new("contextual-literal-tuple", StrictConfig, "const value: [1, \"s\"] = [1, \"s\"];"),
        new("contextual-nested-arrays", StrictConfig, "const value: [[number], [string]] = [[1], [\"s\"]];"),
        new("spread-identifier-array", StrictConfig, "declare const xs: number[]; const value = [...xs, \"x\"];"),
        new("spread-identifier-tuple", StrictConfig, "declare const xs: [1, \"s\"]; const value = [...xs, true];"),
        new("omitted-loose", StrictConfig, "const value = [1, , 3];"),
        new("omitted-exact", ExactConfig, "const value = [1, , 3];"),
        new("const-numeric-negative", StrictConfig, "const value = [-1, +2] as const;"),
        new("contextual-array-in-object", StrictConfig, "const value: { items: string[] } = { items: [\"a\", \"b\"] };"),
        new("conditional-array-context", StrictConfig, "const value: string[] = 0 ? [\"a\"] : [\"b\"];"),
    ];

    private static List<string> RunCSharp(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        SourceFile file = program.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression literal = FindFirstArrayLiteral(file);
        Node checkedExpression = GetCheckedExpression(literal);
        CheckMode mode = (CheckMode)request.Mode;
        CheckerType first = checker.CheckExpressionEx(checkedExpression, mode);
        CheckerType second = checker.CheckExpressionEx(checkedExpression, mode);
        var lines = new List<string>();
        Emit(lines, "case", request.Id);
        EmitType(lines, "type", checker, first, depth: 0);
        EmitBool(lines, "repeat.identity", ReferenceEquals(first, second));
        return lines;
    }

    private static Node GetCheckedExpression(ArrayLiteralExpression literal)
    {
        Node expression = literal;
        while (expression.Parent is { Kind: Kind.AsExpression or Kind.TypeAssertionExpression } assertion &&
               CheckerApi.IsConstAssertion(assertion))
        {
            expression = assertion;
        }

        return expression;
    }

    private static ArrayLiteralExpression FindFirstArrayLiteral(SourceFile file)
    {
        ArrayLiteralExpression? found = null;
        bool Visit(Node node)
        {
            if (node is ArrayLiteralExpression literal)
            {
                found = literal;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        bool _ = file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidDataException("Fixture contains no array literal expression.");
    }

    private static void EmitType(
        List<string> lines,
        string prefix,
        CheckerApi checker,
        CheckerType type,
        int depth)
    {
        Emit(lines, prefix + ".flags", (uint)type.Flags());
        Emit(lines, prefix + ".objectFlags", (uint)type.ObjectFlags());
        Emit(lines, prefix + ".kind", (byte)type.Kind());

        bool isUnion = (type.Flags() & TypeFlags.Union) != 0;
        EmitBool(lines, prefix + ".isUnion", isUnion);
        if (isUnion)
        {
            CheckerType[] types = type.Types() ?? [];
            Emit(lines, prefix + ".union.count", types.Length);
            if (depth < 3)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    EmitType(lines, prefix + ".union." + index.ToString(CultureInfo.InvariantCulture), checker, types[index], depth + 1);
                }
            }
        }

        bool isReference = (type.ObjectFlags() & ObjectFlags.Reference) != 0;
        EmitBool(lines, prefix + ".isReference", isReference);
        EmitBool(lines, prefix + ".arrayLiteral", (type.ObjectFlags() & ObjectFlags.ArrayLiteral) != 0);
        if (!isReference)
        {
            if ((type.Flags() & TypeFlags.Literal) != 0)
            {
                Emit(lines, prefix + ".literal", type.AsLiteralType().ToString());
            }

            Emit(lines, prefix + ".text", checker.TypeToString(type));
            return;
        }

        bool isTuple = CheckerApi.IsTupleType(type);
        bool isArray = checker.IsArrayType(type);
        bool isReadonlyArray = checker.IsReadonlyArrayType(type);
        EmitBool(lines, prefix + ".isTuple", isTuple);
        EmitBool(lines, prefix + ".isArray", isArray);
        EmitBool(lines, prefix + ".isReadonlyArray", isReadonlyArray);
        Emit(lines, prefix + ".targetSymbol", type.Target()?.Symbol()?.Name() ?? string.Empty);
        Emit(lines, prefix + ".arity", CheckerApi.GetTypeReferenceArity(type));

        if (isTuple)
        {
            TupleType tuple = type.TargetTupleType()!;
            EmitBool(lines, prefix + ".tuple.readonly", tuple.Readonly);
            Emit(lines, prefix + ".tuple.minLength", tuple.MinLength);
            Emit(lines, prefix + ".tuple.fixedLength", tuple.FixedLengthData);
            Emit(lines, prefix + ".tuple.combinedFlags", (uint)tuple.CombinedFlags);
            TupleElementInfo[] infos = tuple.ElementInfosData ?? [];
            Emit(lines, prefix + ".tuple.infoCount", infos.Length);
            for (int index = 0; index < infos.Length; index++)
            {
                Emit(
                    lines,
                    prefix + ".tuple.info." + index.ToString(CultureInfo.InvariantCulture),
                    (uint)infos[index].FlagsData);
            }
        }

        CheckerType[]? typeArguments = checker.GetTypeArguments(type);
        int argumentCount = typeArguments?.Length ?? 0;
        Emit(lines, prefix + ".args.count", argumentCount);
        if (depth < 3 && typeArguments is not null)
        {
            for (int index = 0; index < typeArguments.Length; index++)
            {
                EmitType(lines, prefix + ".args." + index.ToString(CultureInfo.InvariantCulture), checker, typeArguments[index], depth + 1);
            }
        }

        Emit(lines, prefix + ".text", checker.TypeToString(type));
    }

    private static int VerifyExplicitBoundaries(string temporaryDirectory)
    {
        CheckerApi bare = new();
        bare.InitializePrimitiveTypes();
        ExpectBoundary(() => bare.EnsureArrayLiteralGlobalTypes(), "global Array");

        string structuredRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "boundary-structured-elements"),
            new DifferentialCase("boundary-structured-elements", StrictConfig, "const value = [[1], [\"s\"]];"));
        var structuredRequest = new OracleRequest(
            "boundary-structured-elements",
            "tsconfig.json",
            structuredRoot.Replace('\\', '/'),
            (int)CheckMode.Normal);
        RootedDirectoryPath structuredRootDirectory =
            TsPathUtil.RootedDirectoryPathFromAbsolute(structuredRequest.Root);
        ProgramGraph structuredGraph = ProgramGraphLoader.LoadFromConfigFile(
            structuredRootDirectory.ResolveFile(structuredRequest.Config),
            OsVfs.FS());
        var structuredProgram = new CheckerProgram(structuredGraph);
        CheckerApi structuredChecker = CheckerApi.NewChecker(structuredProgram);
        SourceFile structuredFile = structuredProgram.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression structuredLiteral = FindFirstArrayLiteral(structuredFile);
        ExpectBoundary(
            () => structuredChecker.CheckExpressionEx(structuredLiteral, CheckMode.Normal),
            "structured subtype-relation");

        string mappedRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "boundary-mapped-property"),
            new DifferentialCase(
                "boundary-mapped-property",
                StrictConfig,
                "const value: { [K in \"0\" | \"1\"]: K } = [\"0\", \"1\"];"));
        var mappedRequest = new OracleRequest(
            "boundary-mapped-property",
            "tsconfig.json",
            mappedRoot.Replace('\\', '/'),
            (int)CheckMode.Normal);
        RootedDirectoryPath mappedRootDirectory =
            TsPathUtil.RootedDirectoryPathFromAbsolute(mappedRequest.Root);
        ProgramGraph mappedGraph = ProgramGraphLoader.LoadFromConfigFile(
            mappedRootDirectory.ResolveFile(mappedRequest.Config),
            OsVfs.FS());
        var mappedProgram = new CheckerProgram(mappedGraph);
        CheckerApi mappedChecker = CheckerApi.NewChecker(mappedProgram);
        SourceFile mappedFile = mappedProgram.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression mappedLiteral = FindFirstArrayLiteral(mappedFile);
        ExpectBoundary(
            () => mappedChecker.CheckExpressionEx(mappedLiteral, CheckMode.Normal),
            "Circular mapped-property detection");

        string genericMappedRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "boundary-generic-mapped-property"),
            new DifferentialCase(
                "boundary-generic-mapped-property",
                StrictConfig,
                "type Flags<T> = { [K in keyof T]: boolean }; function f<T extends unknown[]>(value: Flags<T>[]) { const result: Flags<T>[] = [{ x: true }]; }"));
        var genericMappedRequest = new OracleRequest(
            "boundary-generic-mapped-property",
            "tsconfig.json",
            genericMappedRoot.Replace('\\', '/'),
            (int)CheckMode.Normal);
        RootedDirectoryPath genericMappedRootDirectory =
            TsPathUtil.RootedDirectoryPathFromAbsolute(genericMappedRequest.Root);
        ProgramGraph genericMappedGraph = ProgramGraphLoader.LoadFromConfigFile(
            genericMappedRootDirectory.ResolveFile(genericMappedRequest.Config),
            OsVfs.FS());
        var genericMappedProgram = new CheckerProgram(genericMappedGraph);
        CheckerApi genericMappedChecker = CheckerApi.NewChecker(genericMappedProgram);
        SourceFile genericMappedFile = genericMappedProgram.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression genericMappedLiteral = FindFirstArrayLiteral(genericMappedFile);
        ExpectBoundary(
            () => genericMappedChecker.CheckExpressionEx(genericMappedLiteral, CheckMode.Normal),
            "Generic mapped contextual properties");
        return 4;
    }

    private static int VerifyUnifiedObjectLiteralIntegration(string temporaryDirectory)
    {
        string projectRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "integration-object-element"),
            new DifferentialCase("integration-object-element", StrictConfig, "const value = [{ a: 1 }];"));
        var request = new OracleRequest(
            "integration-object-element",
            "tsconfig.json",
            projectRoot.Replace('\\', '/'),
            (int)CheckMode.Normal);
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile(request.Config), OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        SourceFile file = program.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression literal = FindFirstArrayLiteral(file);
        CheckerType type = checker.CheckExpression(literal);
        CheckerType repeated = checker.CheckExpression(literal);
        CheckerType[]? arguments = checker.GetTypeArguments(type);
        CheckerType element = arguments is { Length: 1 }
            ? arguments[0]
            : throw new InvalidDataException("Object-element array did not have one element type argument.");
        Symbol? property = checker.GetPropertyOfType(element, "a");
        if (!checker.IsArrayType(type) ||
            (type.ObjectFlags() & ObjectFlags.ArrayLiteral) == 0 ||
            !checker.IsArrayType(repeated) ||
            (element.ObjectFlags() & ObjectFlags.ObjectLiteral) == 0 ||
            property is null ||
            !ReferenceEquals(checker.GetTypeOfSymbol(property), checker.NumberType))
        {
            CheckerType? propertyType = property is null ? null : checker.GetTypeOfSymbol(property);
            throw new InvalidDataException(
                "Array literal did not preserve the unified object-literal element type or repeated array flags " +
                $"(array={checker.IsArrayType(type)}, arrayFlags=0x{((uint)type.ObjectFlags()).ToString("X", CultureInfo.InvariantCulture)}, " +
                $"repeatedArray={checker.IsArrayType(repeated)}, elementFlags=0x{((uint)element.ObjectFlags()).ToString("X", CultureInfo.InvariantCulture)}, " +
                $"propertyNull={property is null}, propertySameNumber={ReferenceEquals(propertyType, checker.NumberType)}).");
        }

        string assertedRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "integration-object-element-const"),
            new DifferentialCase(
                "integration-object-element-const",
                StrictConfig,
                "const value = [{ a: \"keep\", nested: { b: 1 } }] as const;"));
        RootedDirectoryPath assertedRootDirectory =
            TsPathUtil.RootedDirectoryPathFromAbsolute(assertedRoot.Replace('\\', '/'));
        ProgramGraph assertedGraph = ProgramGraphLoader.LoadFromConfigFile(
            assertedRootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var assertedProgram = new CheckerProgram(assertedGraph);
        CheckerApi assertedChecker = CheckerApi.NewChecker(assertedProgram);
        SourceFile assertedFile = assertedProgram.SourceFiles().Single(static source =>
            source.FileName.AsString().EndsWith("/main.ts", StringComparison.Ordinal));
        ArrayLiteralExpression assertedLiteral = FindFirstArrayLiteral(assertedFile);
        Node assertedExpression = GetCheckedExpression(assertedLiteral);
        CheckerType assertedType = assertedChecker.CheckExpressionEx(assertedExpression, CheckMode.Normal);
        CheckerType[]? assertedArguments = assertedChecker.GetTypeArguments(assertedType);
        CheckerType assertedElement = assertedArguments is { Length: 1 }
            ? assertedArguments[0]
            : throw new InvalidDataException("Const-asserted object-element array did not have one type argument.");
        Symbol? assertedA = assertedChecker.GetPropertyOfType(assertedElement, "a");
        CheckerType? assertedAType = assertedA is null ? null : assertedChecker.GetTypeOfSymbol(assertedA);
        Symbol? assertedNested = assertedChecker.GetPropertyOfType(assertedElement, "nested");
        CheckerType? assertedNestedType = assertedNested is null ? null : assertedChecker.GetTypeOfSymbol(assertedNested);
        Symbol? assertedB = assertedNestedType is null ? null : assertedChecker.GetPropertyOfType(assertedNestedType, "b");
        CheckerType? assertedBType = assertedB is null ? null : assertedChecker.GetTypeOfSymbol(assertedB);
        if (!CheckerApi.IsTupleType(assertedType) ||
            assertedType.TargetTupleType()?.Readonly != true ||
            (assertedType.ObjectFlags() & ObjectFlags.ArrayLiteral) == 0 ||
            (assertedElement.ObjectFlags() & ObjectFlags.ObjectLiteral) == 0 ||
            assertedA is null ||
            (assertedA.CheckFlags() & CheckFlags.Readonly) == 0 ||
            assertedAType is null ||
            (assertedAType.Flags() & TypeFlags.StringLiteral) == 0 ||
            CheckerApi.IsFreshLiteralType(assertedAType) ||
            CheckerApi.GetStringLiteralValue(assertedAType) != "keep" ||
            assertedBType is null ||
            (assertedBType.Flags() & TypeFlags.NumberLiteral) == 0 ||
            CheckerApi.IsFreshLiteralType(assertedBType))
        {
            throw new InvalidDataException(
                "Const-asserted array did not propagate readonly literal typing through nested object dispatch " +
                $"(tuple={CheckerApi.IsTupleType(assertedType)}, " +
                $"readonly={assertedType.TargetTupleType()?.Readonly}, arrayFlags=0x{(uint)assertedType.ObjectFlags():X}, " +
                $"elementFlags=0x{(uint)assertedElement.ObjectFlags():X}, aNull={assertedA is null}, " +
                $"aCheck=0x{(assertedA is null ? 0u : (uint)assertedA.CheckFlags()):X}, " +
                $"aFlags={(assertedAType is null ? 0u : (uint)assertedAType.Flags())}, " +
                $"aFresh={(assertedAType is not null && CheckerApi.IsFreshLiteralType(assertedAType))}, " +
                $"bFlags={(assertedBType is null ? 0u : (uint)assertedBType.Flags())}, " +
                $"bFresh={(assertedBType is not null && CheckerApi.IsFreshLiteralType(assertedBType))}).");
        }

        return 2;
    }

    private static void ExpectBoundary(Action action, string messageToken)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(messageToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{messageToken}'.");
    }

    private static string CreateFixture(string projectRoot, DifferentialCase item)
    {
        Directory.CreateDirectory(projectRoot);
        File.WriteAllText(
            Path.Combine(projectRoot, "tsconfig.json"),
            item.Config,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(projectRoot, "main.ts"),
            item.Source,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return projectRoot;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkarray", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkarray", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        File.Copy(oracleHook, backingHook);
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkarrayoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkarray_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string input = JsonSerializer.Serialize(requests, JsonOptions);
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
            input);
        return JsonSerializer.Deserialize<List<OracleResponse>>(output, JsonOptions)
            ?? throw new InvalidDataException("Go oracle returned an empty response.");
    }

    private static void CompareSnapshots(List<OracleResponse> expected, List<OracleResponse> actual)
    {
        if (expected.Count != actual.Count)
        {
            throw new InvalidDataException(
                $"Snapshot count mismatch: C#={expected.Count.ToString(CultureInfo.InvariantCulture)}, Go={actual.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        for (int caseIndex = 0; caseIndex < expected.Count; caseIndex++)
        {
            OracleResponse csharp = expected[caseIndex];
            OracleResponse go = actual[caseIndex];
            if (!string.Equals(csharp.Id, go.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Case order mismatch at {caseIndex.ToString(CultureInfo.InvariantCulture)}.");
            }

            if (go.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{go.Id}': {go.Error}");
            }

            int count = Math.Max(csharp.Lines.Length, go.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < csharp.Lines.Length ? csharp.Lines[index] : null;
                string? actualLine = index < go.Lines.Length ? go.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{go.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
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
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(fileName + " exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static void Emit(List<string> lines, string key, object? value)
    {
        string text = value switch
        {
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? string.Empty,
        };
        lines.Add(key + "\t" + text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal));
    }

    private static void EmitBool(List<string> lines, string key, bool value) =>
        Emit(lines, key, value);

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
                throw new ArgumentException("Usage: CheckArrayVerifier [--upstream <tsc/internal>]");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "..", "go.mod")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static string ParseArguments(string[] args)
    {
        if (args.Length != 0)
        {
            return ResolveUpstreamInternal(args);
        }

        return ResolveUpstreamInternal([]);
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "TypeScriptCS.Core", "TypeScriptCS.Core.csproj")))
            {
                return directory.FullName;
            }
        }

        return Directory.GetCurrentDirectory();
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
