// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline multi-file differential verifier for global
// symbol resolution, core global types, object members, fallback identities, and
// diagnostics over real lib.d.ts and no-lib projects.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Checking;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using CheckerTypeKind = TypeScriptCS.Checker.TypeKind;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.CheckGlobalsVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(string Id, string Config, Dictionary<string, string> Files);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static readonly string[] CoreGlobalNames =
    [
        "Object", "Array", "String", "Number", "Function", "IArguments", "RegExp",
        "Boolean", "CallableFunction", "NewableFunction", "ReadonlyArray", "ThisType",
        "Symbol", "BigInt", "Iterable", "NaN", "ArrayConstructor", "ProgramGlobal",
        "ExtraSecond", "HiddenGlobal",
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkglobals-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    var files = new Dictionary<string, string>(item.Files, StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                    };
                    string projectRoot = CreateFixture(Path.Combine(fixtureContainer, item.Id), files);
                    var request = new OracleRequest(item.Id, "tsconfig.json", projectRoot.Replace('\\', '/'));
                    requests.Add(request);
                    csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, RunCSharp(request).ToArray()));
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                VerifyPreviewDiagnosticIsolation();

                Console.WriteLine(
                    $"PASS check globals: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    "preview global diagnostics isolated.");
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
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkglobals")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckGlobalsVerifier [--upstream <tsc/internal>]");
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
            throw new DirectoryNotFoundException($"Upstream internal directory was not found: {upstream}");
        }

        return upstream;
    }

    private static DifferentialCase[] BuildCases()
    {
        return
        [
            new DifferentialCase(
                "lib-default-multifile",
                """
                {
                  "compilerOptions": { "target": "es5", "strict": false },
                  "files": ["src/left.ts", "src/right.ts", "src/module.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/left.ts"] =
                        "interface ProgramGlobal { left: string; }\n" +
                        "type LocalAlias<T> = T;\n" +
                        "type AliasOnly = string;\n" +
                        "interface WrongArity { value: string; }\n" +
                        "interface PairTypes<A, B> { first: A; second: B; }\n",
                    ["src/right.ts"] =
                        "interface ProgramGlobal { right: number; }\n" +
                        "interface ExtraSecond { active: boolean; }\n",
                    ["src/module.ts"] =
                        "export interface HiddenGlobal { hidden: boolean; }\n" +
                        "export const moduleOnly = 1;\n",
                }),
            new DifferentialCase(
                "lib-strict-multifile",
                """
                {
                  "compilerOptions": { "target": "es5", "strict": true },
                  "files": ["src/left.ts", "src/right.ts", "src/module.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/left.ts"] =
                        "interface ProgramGlobal { left: string; }\n" +
                        "type LocalAlias<T> = T;\n" +
                        "type AliasOnly = string;\n" +
                        "interface WrongArity { value: string; }\n" +
                        "interface PairTypes<A, B> { first: A; second: B; }\n",
                    ["src/right.ts"] =
                        "interface ProgramGlobal { right: number; }\n" +
                        "interface ExtraSecond { active: boolean; }\n",
                    ["src/module.ts"] =
                        "export interface HiddenGlobal { hidden: boolean; }\n" +
                        "export const moduleOnly = 1;\n",
                }),
            new DifferentialCase(
                "lib-custom-errors",
                """
                {
                  "compilerOptions": { "noLib": true, "strict": true },
                  "files": ["src/types.d.ts", "src/use.ts", "src/augment.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/types.d.ts"] =
                        "interface IArguments { length: number; }\n" +
                        "interface Object { toString(): string; }\n" +
                        "interface Function { apply(this: Function): any; }\n" +
                        "interface CallableFunction { call(): any; }\n" +
                        "interface NewableFunction { construct(): any; }\n" +
                        "interface String { length: number; }\n" +
                        "interface Number { toFixed(): string; }\n" +
                        "interface Boolean { valueOf(): boolean; }\n" +
                        "interface RegExp { source: string; }\n" +
                        "interface Array<T> { length: number; }\n" +
                        "interface ReadonlyArray<T> { readonly length: number; }\n" +
                        "interface ThisType<T> {}\n" +
                        "interface Symbol {}\n" +
                        "interface BigInt {}\n" +
                        "interface Iterable<T, TReturn, TNext> {}\n" +
                        "type LocalAlias<T> = T;\n" +
                        "type AliasOnly = string;\n" +
                        "interface WrongArity { value: string; }\n" +
                        "interface PairTypes<A, B> { first: A; second: B; }\n",
                    ["src/use.ts"] = "const used: string = \"custom\";\n",
                    ["src/augment.ts"] =
                        "export {};\n" +
                        "declare global {\n" +
                        "  interface Array<T> { orderCheck: boolean; }\n" +
                        "  interface ProgramGlobal { augmented: boolean; }\n" +
                        "}\n",
                }),
            new DifferentialCase(
                "lib-missing-diagnostics",
                """
                {
                  "compilerOptions": { "noLib": true },
                  "files": ["src/empty.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/empty.ts"] = "const value = 1;\n",
                }),
        ];
    }

    private static List<string> RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => BooleanText(boolean),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = program.GetTypeChecker();
        if (checker.GlobalArrayType is null ||
            checker.GlobalObjectType is null ||
            checker.GlobalFunctionType is null ||
            checker.EmptyObjectType is null ||
            checker.EmptyGenericType is null ||
            checker.ValueSymbolLinks.Get(checker.UndefinedSymbol!).ResolvedType is null ||
            checker.ValueSymbolLinks.Get(checker.ArgumentsSymbol!).ResolvedType is null ||
            checker.ValueSymbolLinks.Get(checker.UnknownSymbol!).ResolvedType is null ||
            checker.ValueSymbolLinks.Get(checker.GlobalThisSymbol!).ResolvedType is null)
        {
            throw new InvalidDataException("Program.GetTypeChecker did not run global type initialization.");
        }

        CheckerType? initializedArrayType = checker.GlobalArrayType;
        CheckerType? initializedGlobalThisType = checker.ValueSymbolLinks.Get(checker.GlobalThisSymbol!).ResolvedType;
        checker.InitializeGlobalTypes();
        if (!ReferenceEquals(initializedArrayType, checker.GlobalArrayType) ||
            !ReferenceEquals(initializedGlobalThisType, checker.ValueSymbolLinks.Get(checker.GlobalThisSymbol!).ResolvedType))
        {
            throw new InvalidDataException("InitializeGlobalTypes changed initialized type identity on a repeated call.");
        }

        SourceFile[] files = program.SourceFiles();
        bool hasLibDts = files.Any(static file =>
            file.FileName.AsString().Replace('\\', '/').EndsWith("/lib.d.ts", StringComparison.OrdinalIgnoreCase));
        bool hasLibEs5 = files.Any(static file =>
            file.FileName.AsString().Replace('\\', '/').EndsWith("/lib.es5.d.ts", StringComparison.OrdinalIgnoreCase));
        Emit("source.fileCount", files.Length);
        Emit("source.hasLibDts", hasLibDts);
        Emit("source.hasLibEs5", hasLibEs5);

        foreach (string name in CoreGlobalNames)
        {
            Emit("globalTable." + name, SymbolSummary(checker.Globals.Get(name)));
        }

        Emit("resolver.type.array", TypeSummary(checker.GlobalArrayType));
        Emit("resolver.params.array.count", TypeParameterCount(checker.GlobalArrayType));
        Emit("resolver.params.array.0", TypeParameterSummary(checker.GlobalArrayType, 0));
        Emit("resolver.params.object.count", TypeParameterCount(checker.GlobalObjectType));
        Emit("resolver.params.object.0", TypeParameterSummary(checker.GlobalObjectType, 0));
        Emit("resolver.type.object", TypeSummary(checker.GlobalObjectType));
        Emit("resolver.type.function", TypeSummary(checker.GlobalFunctionType));
        Emit("resolver.type.callableFunction", TypeSummary(checker.GlobalCallableFunctionType));
        Emit("resolver.type.newableFunction", TypeSummary(checker.GlobalNewableFunctionType));
        Emit("resolver.type.string", TypeSummary(checker.GlobalStringType));
        Emit("resolver.type.number", TypeSummary(checker.GlobalNumberType));
        Emit("resolver.type.boolean", TypeSummary(checker.GlobalBooleanType));
        Emit("resolver.type.regExp", TypeSummary(checker.GlobalRegExpType));
        Emit("resolver.type.readonlyArray", TypeSummary(checker.GlobalReadonlyArrayType));
        Emit("resolver.type.thisType", TypeSummary(checker.GlobalThisType));
        Emit("resolver.type.anyArray", TypeSummary(checker.AnyArrayType));
        Emit("resolver.type.autoArray", TypeSummary(checker.AutoArrayType));
        Emit("resolver.type.anyReadonlyArray", TypeSummary(checker.AnyReadonlyArrayType));
        Emit("resolver.type.emptyObject", TypeSummary(checker.EmptyObjectType));
        Emit("resolver.type.emptyGeneric", TypeSummary(checker.EmptyGenericType));
        Emit(
            "resolver.type.argumentsResolved",
            TypeSummary(checker.ValueSymbolLinks.Get(checker.ArgumentsSymbol!).ResolvedType));
        Emit("resolver.type.esSymbol", TypeSummary(checker.GlobalESSymbolType));
        Emit("resolver.type.bigInt", TypeSummary(checker.GlobalBigIntType));
        Emit("resolver.type.iterable", TypeSummary(checker.GlobalIterableType));

        Symbol? arraySymbol = checker.GlobalArrayType?.Symbol();
        Symbol? objectSymbol = checker.GlobalObjectType?.Symbol();
        Symbol? stringSymbol = checker.GlobalStringType?.Symbol();
        Symbol? numberSymbol = checker.GlobalNumberType?.Symbol();
        Symbol? functionSymbol = checker.GlobalFunctionType?.Symbol();
        Emit("identity.arraySymbol", arraySymbol is not null && ReferenceEquals(arraySymbol, checker.Globals.Get("Array")));
        Emit("identity.objectSymbol", objectSymbol is not null && ReferenceEquals(objectSymbol, checker.Globals.Get("Object")));
        Emit("identity.stringSymbol", stringSymbol is not null && ReferenceEquals(stringSymbol, checker.Globals.Get("String")));
        Emit("identity.numberSymbol", numberSymbol is not null && ReferenceEquals(numberSymbol, checker.Globals.Get("Number")));
        Emit("identity.functionSymbol", functionSymbol is not null && ReferenceEquals(functionSymbol, checker.Globals.Get("Function")));
        Emit("identity.callableFallback", ReferenceEquals(checker.GlobalCallableFunctionType, checker.GlobalFunctionType));
        Emit("identity.newableFallback", ReferenceEquals(checker.GlobalNewableFunctionType, checker.GlobalFunctionType));
        Emit("identity.readonlyFallback", ReferenceEquals(checker.GlobalReadonlyArrayType, checker.GlobalArrayType));
        Emit("identity.autoArrayDistinctEmpty", !ReferenceEquals(checker.AutoArrayType, checker.EmptyObjectType));
        Emit("identity.autoArrayTarget", ReferenceEquals(checker.AutoArrayType?.Target(), checker.GlobalArrayType));
        Emit("identity.autoArrayArgument", TargetArgumentEquals(checker.AutoArrayType, 0, checker.AutoType));
        Emit("identity.anyArrayTarget", ReferenceEquals(checker.AnyArrayType?.Target(), checker.GlobalArrayType));
        Emit("identity.anyArrayArgument", TargetArgumentEquals(checker.AnyArrayType, 0, checker.AnyType));
        Emit("identity.anyReadonlyTarget", ReferenceEquals(checker.AnyReadonlyArrayType?.Target(), checker.GlobalReadonlyArrayType));
        Emit("identity.anyReadonlyArgument", TargetArgumentEquals(checker.AnyReadonlyArrayType, 0, checker.AnyType));
        Emit(
            "identity.argumentsResolvedSame",
            ReferenceEquals(
                checker.ValueSymbolLinks.Get(checker.ArgumentsSymbol!).ResolvedType,
                checker.GetGlobalType("IArguments", 0, reportErrors: false)));
        Emit(
            "identity.getGlobalArraySame",
            ReferenceEquals(checker.GetGlobalSymbol("Array", SymbolFlags.Type, null), arraySymbol));
        Emit(
            "identity.getGlobalNaNSame",
            ReferenceEquals(checker.GetGlobalSymbol("NaN", SymbolFlags.Value, null), checker.Globals.Get("NaN")));

        Emit("properties.Object", PropertyNames(checker.GetPropertiesOfType(checker.GlobalObjectType!)));
        Emit("member.Object.toString", checker.GetPropertyOfType(checker.GlobalObjectType!, "toString") is not null);
        if (!hasLibDts)
        {
            Emit("properties.Function", PropertyNames(checker.GetPropertiesOfType(checker.GlobalFunctionType!)));
            Emit("properties.String", PropertyNames(checker.GetPropertiesOfType(checker.GlobalStringType!)));
            Emit("properties.Number", PropertyNames(checker.GetPropertiesOfType(checker.GlobalNumberType!)));
            Emit("properties.Array", PropertyNames(checker.GetPropertiesOfType(checker.GlobalArrayType!)));
            Emit("member.Function.apply", checker.GetPropertyOfType(checker.GlobalFunctionType!, "apply") is not null);
            Emit("member.String.length", checker.GetPropertyOfType(checker.GlobalStringType!, "length") is not null);
            Emit("member.Array.length", checker.GetPropertyOfType(checker.GlobalArrayType!, "length") is not null);
        }
        else
        {
            Emit("properties.Function", "skipped:computed-member-dependency");
            Emit("properties.String", "skipped:computed-member-dependency");
            Emit("properties.Number", "skipped:computed-member-dependency");
            Emit("properties.Array", "skipped:computed-member-dependency");
            Emit("member.Function.apply", "skipped:computed-member-dependency");
            Emit("member.String.length", "skipped:computed-member-dependency");
            Emit("member.Array.length", "skipped:computed-member-dependency");
        }

        CheckerType programGlobal = checker.GetGlobalType("ProgramGlobal", 0, reportErrors: false);
        Emit("properties.ProgramGlobal", PropertyNames(checker.GetPropertiesOfType(programGlobal)));
        Emit(
            "properties.ExtraSecond",
            PropertyNames(checker.GetPropertiesOfType(checker.GetGlobalType("ExtraSecond", 0, reportErrors: false))));

        Func<Symbol?> aliasResolver = checker.GetGlobalTypeAliasResolver("LocalAlias", 1, reportErrors: false);
        Symbol? aliasFirst = aliasResolver();
        Symbol? aliasSecond = aliasResolver();
        Emit("alias.resolver.same", aliasFirst is not null && ReferenceEquals(aliasFirst, aliasSecond));
        Emit("alias.resolver.symbol", SymbolSummary(aliasFirst));
        if (aliasFirst is not null)
        {
            CheckerType[]? parameters = checker.GetTypeAliasTypeParameters(aliasFirst);
            Emit("alias.params.count", parameters?.Length ?? 0);
            if (parameters is { Length: > 0 })
            {
                Emit("alias.params.0", TypeSummary(parameters[0]));
            }
            else
            {
                Emit("alias.params.0", "-");
            }
        }
        else
        {
            Emit("alias.params.count", -1);
            Emit("alias.params.0", "-");
        }

        Func<Symbol?> valueResolver = checker.GetGlobalValueSymbolResolver("NaN", reportErrors: false);
        Symbol? valueFirst = valueResolver();
        Symbol? valueSecond = valueResolver();
        Emit("resolver.value.same", valueFirst is not null && ReferenceEquals(valueFirst, valueSecond));
        Emit("resolver.value.symbol", SymbolSummary(valueFirst));
        Func<Symbol?> typeSymbolResolver = checker.GetGlobalTypeSymbolResolver("ArrayConstructor", reportErrors: false);
        Symbol? typeSymbolFirst = typeSymbolResolver();
        Symbol? typeSymbolSecond = typeSymbolResolver();
        Emit("resolver.typeSymbol.same", typeSymbolFirst is not null && ReferenceEquals(typeSymbolFirst, typeSymbolSecond));
        Emit("resolver.typeSymbol.symbol", SymbolSummary(typeSymbolFirst));
        Func<CheckerType[]> typesResolver = checker.GetGlobalTypesResolver(["Object", "String"], 0, reportErrors: false);
        CheckerType[] typesFirst = typesResolver();
        CheckerType[] typesSecond = typesResolver();
        Emit("resolver.types.count", typesFirst.Length);
        Emit("resolver.types.sameBacking", typesFirst.Length > 0 && ReferenceEquals(typesFirst, typesSecond));
        if (typesFirst.Length > 0)
        {
            Emit("resolver.types.0", TypeSummary(typesFirst[0]));
        }
        if (typesFirst.Length > 1)
        {
            Emit("resolver.types.1", TypeSummary(typesFirst[1]));
        }

        CheckerType wrongKind = checker.GetGlobalType("AliasOnly", 0, reportErrors: true);
        CheckerType wrongArity = checker.GetGlobalType("WrongArity", 1, reportErrors: true);
        CheckerType pairArity = checker.GetGlobalType("PairTypes", 0, reportErrors: true);
        CheckerType missingType = checker.GetGlobalType("MissingGlobalType", 0, reportErrors: true);
        CheckerType missingGeneric = checker.GetGlobalType("MissingGenericGlobal", 2, reportErrors: true);
        Symbol? badAlias = checker.GetGlobalTypeAliasSymbol("LocalAlias", 2, reportErrors: true);
        Func<Symbol?> missingValueResolver = checker.GetGlobalValueSymbolResolver("MissingGlobalValue", reportErrors: true);
        Symbol? missingValue = missingValueResolver();
        _ = missingValueResolver();
        Func<Symbol?> missingTypeResolver = checker.GetGlobalTypeSymbolResolver("MissingGlobalSymbol", reportErrors: true);
        Symbol? missingTypeSymbol = missingTypeResolver();
        _ = missingTypeResolver();
        Emit("fallback.wrongKind.emptyObject", ReferenceEquals(wrongKind, checker.EmptyObjectType));
        Emit("fallback.wrongArity.emptyGeneric", ReferenceEquals(wrongArity, checker.EmptyGenericType));
        Emit("fallback.pairArity.emptyObject", ReferenceEquals(pairArity, checker.EmptyObjectType));
        Emit("fallback.missingType.emptyObject", ReferenceEquals(missingType, checker.EmptyObjectType));
        Emit("fallback.missingGeneric.emptyGeneric", ReferenceEquals(missingGeneric, checker.EmptyGenericType));
        Emit("fallback.badAlias.nil", badAlias is null);
        Emit("fallback.missingValue.nil", missingValue is null);
        Emit("fallback.missingTypeSymbol.nil", missingTypeSymbol is null);

        SourceFile diagnosticIsolationFile = FindDiagnosticIsolationFile(files);
        Diagnostic[]? globalDiagnostics = checker.GetGlobalDiagnostics();
        Diagnostic[]? fileDiagnostics = checker.Diagnostics.GetDiagnosticsForFile(diagnosticIsolationFile);
        Emit("diagnostics.global.count", globalDiagnostics?.Length ?? 0);
        Emit("diagnostics.file.count", fileDiagnostics?.Length ?? 0);

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit("diagnostics.count", diagnostics.Length);
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Emit($"diagnostics.{index}", DiagnosticSummary(diagnostics[index], request.Root));
        }

        return lines;
    }

    private static string TypeSummary(CheckerType? type)
    {
        if (type is null)
        {
            return "null";
        }

        string symbolName = type.Symbol() is { } symbol
            ? AstApi.EscapeAllInternalSymbolNames(symbol.Name())
            : "null";
        return ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
               ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
               ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + "|" +
               symbolName;
    }

    private static SourceFile FindDiagnosticIsolationFile(SourceFile[] files)
    {
        for (int index = 0; index < files.Length; index++)
        {
            string name = files[index].FileName.AsString().Replace('\\', '/');
            if (name.EndsWith("/src/left.ts", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("/src/use.ts", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("/src/empty.ts", StringComparison.OrdinalIgnoreCase))
            {
                return files[index];
            }
        }

        throw new InvalidDataException("Fixture has no source file for diagnostic isolation observation.");
    }

    private static void VerifyPreviewDiagnosticIsolation()
    {
        SourceCheckResult preview = SourceChecker.CheckSourceFile(
            "let value = 1;\n",
            "/__checkglobals__/preview.ts",
            ScriptKind.TS);
        if (!preview.Succeeded || preview.Diagnostics.Count != 0)
        {
            throw new InvalidDataException(
                "Global diagnostics leaked into the source-only preview result.");
        }

        CheckerApi? previewChecker = preview.ProductionChecker;
        SourceFile? previewFile = preview.ProductionSourceFile;
        Diagnostic[]? globalDiagnostics = previewChecker?.GetGlobalDiagnostics();
        if (previewChecker is null ||
            previewFile is null ||
            globalDiagnostics is null ||
            !globalDiagnostics.Any(static diagnostic =>
                diagnostic.File() is null && diagnostic.Code() == 2318) ||
            previewChecker.Diagnostics.GetDiagnosticsForFile(previewFile) is { Length: > 0 })
        {
            throw new InvalidDataException(
                "The noLib preview checker did not keep missing-library diagnostics global-only.");
        }
    }

    private static string SymbolSummary(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "null";
        }

        return AstApi.EscapeAllInternalSymbolNames(symbol.Name()) + "|" +
               ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
               ((uint)symbol.CheckFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
               (symbol.Declarations()?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    private static bool TargetArgumentEquals(CheckerType? type, int index, CheckerType? expected)
    {
        if (type is null || type.AsTypeReference() is not { } reference)
        {
            return false;
        }

        CheckerType[]? arguments = reference.ResolvedTypeArguments;
        return arguments is not null &&
               index >= 0 &&
               index < arguments.Length &&
               ReferenceEquals(arguments[index], expected);
    }

    private static int TypeParameterCount(CheckerType? type)
    {
        return type is null ? -1 : type.AsInterfaceType()?.TypeParameters()?.Length ?? 0;
    }

    private static string TypeParameterSummary(CheckerType? type, int index)
    {
        CheckerType[]? parameters = type?.AsInterfaceType()?.TypeParameters();
        if (parameters is null || index < 0 || index >= parameters.Length)
        {
            return "-";
        }

        return TypeSummary(parameters[index]) + ";" + SymbolSummary(parameters[index].Symbol());
    }

    private static string PropertyNames(Symbol[]? properties)
    {
        if (properties is null)
        {
            return "null";
        }

        return string.Join(
            ",",
            properties.Select(static property =>
                property is null ? "null" : AstApi.EscapeAllInternalSymbolNames(property.Name())));
    }

    private static string DiagnosticSummary(Diagnostic diagnostic, string root)
    {
        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), root)
            : "-";
        return fileName + "|" +
               diagnostic.Pos().ToString(CultureInfo.InvariantCulture) + "|" +
               diagnostic.Len().ToString(CultureInfo.InvariantCulture) + "|" +
               diagnostic.Code().ToString(CultureInfo.InvariantCulture) + "|" +
               ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture) + "|" +
               diagnostic.MessageKey().Value;
    }

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        root = root.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        for (int index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase);
             index >= 0;
             index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase))
        {
            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }

        return value;
    }

    private static string BooleanText(bool value) => value ? "true" : "false";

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

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkglobals", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkglobals", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkglobals", "oracle_compiler_hook.go");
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
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkglobalsoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkglobals_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkglobals_oracle.go")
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
                ["GOSUMDB"] = "off",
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
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        string output = await standardOutput;
        string error = await standardError;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {error.Trim()}");
        }

        return output;
    }

    private static void CompareSnapshots(List<OracleResponse> csharp, List<OracleResponse> go)
    {
        if (csharp.Count != go.Count)
        {
            throw new InvalidDataException($"Case count mismatch: C# {csharp.Count}, Go {go.Count}.");
        }

        for (int caseIndex = 0; caseIndex < csharp.Count; caseIndex++)
        {
            OracleResponse expected = csharp[caseIndex];
            OracleResponse actual = go[caseIndex];
            if (!string.Equals(expected.Id, actual.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Case order mismatch at {caseIndex.ToString(CultureInfo.InvariantCulture)}: " +
                    $"C# '{expected.Id}', Go '{actual.Id}'.");
            }

            if (actual.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Min(expected.Lines.Length, actual.Lines.Length);
            for (int lineIndex = 0; lineIndex < count; lineIndex++)
            {
                if (!string.Equals(expected.Lines[lineIndex], actual.Lines[lineIndex], StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Mismatch in case '{expected.Id}' at observation {lineIndex.ToString(CultureInfo.InvariantCulture)}:\n" +
                        $"  C#: {expected.Lines[lineIndex]}\n" +
                        $"  Go: {actual.Lines[lineIndex]}");
                }
            }

            if (expected.Lines.Length != actual.Lines.Length)
            {
                throw new InvalidDataException(
                    $"Observation count mismatch in case '{expected.Id}': " +
                    $"C# {expected.Lines.Length}, Go {actual.Lines.Length}.");
            }
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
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
