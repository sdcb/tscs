// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Standalone differential verifier for the Checker/Program initialization slice.
// English documentation is part of the TypeScriptCS port.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using CheckerTypeKind = TypeScriptCS.Checker.TypeKind;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.CheckProgramVerifier;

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
                "tscs-checkprogram-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        files);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'));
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

                Console.WriteLine(
                    $"PASS check program: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations).");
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkprogram")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckProgramVerifier [--upstream <tsc/internal>]");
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

    private static DifferentialCase[] BuildCases()
    {
        return
        [
            new DifferentialCase(
                "globals-and-isolation",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "allowJs": true,
                    "target": "es2022",
                    "module": "esnext",
                    "moduleResolution": "bundler"
                  },
                  "files": [
                    "src/a.ts",
                    "src/b.ts",
                    "src/ambient2.d.ts",
                    "src/module.ts",
                    "src/global-aug.ts",
                    "src/global-consumer.ts",
                    "src/umd-one.d.ts",
                    "src/umd-two.d.ts",
                    "src/cjs.js"
                  ]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/a.ts"] =
                        "// 中文注释用于验证 UTF-8 字节偏移。\n" +
                        "var shared = 1;\n" +
                        "let blockScoped = 1;\n" +
                        "interface Merged { a: string; }\n" +
                        "namespace Space { export const a = 1; }\n" +
                        "function overloaded(x: string): string;\n" +
                        "function overloaded(x: number): number;\n" +
                        "function overloaded(x: any) { return x; }\n" +
                        "var globalThis: string;\n" +
                        "var undefined: string;\n",
                    ["src/b.ts"] =
                        "var shared = \"second\";\n" +
                        "let blockScoped = 2;\n" +
                        "interface Merged { b: number; }\n" +
                        "namespace Space { export const b = 2; }\n" +
                        "function overloaded(x: boolean): boolean;\n" +
                        "declare module \"ambient-only\" { export const value: number; }\n",
                    ["src/ambient2.d.ts"] =
                        "declare module \"ambient-only\" { export interface Extra { x: string; } }\n" +
                        "declare module \"*.wild\" { export const wild: number; }\n",
                    ["src/module.ts"] =
                        "export const shared = 3;\n" +
                        "export interface Merged { moduleOnlyMember: true; }\n" +
                        "const moduleOnly = 4;\n",
                    ["src/global-aug.ts"] =
                        "export {};\n" +
                        "declare global {\n" +
                        "  var fromGlobalAugmentation: number;\n" +
                        "  interface GlobalMerged { a: string; }\n" +
                        "}\n",
                    ["src/global-consumer.ts"] =
                        "interface GlobalMerged { b: number; }\n" +
                        "var fromGlobalAugmentation = 0;\n",
                    ["src/umd-one.d.ts"] =
                        "export as namespace Umd;\n" +
                        "export interface UmdFirst { a: string; }\n",
                    ["src/umd-two.d.ts"] =
                        "export as namespace Umd;\n" +
                        "export interface UmdSecond { b: number; }\n",
                    ["src/cjs.js"] =
                        "exports.requireOnly = 1;\n" +
                        "var shared = 5;\n" +
                        "var cjsOnly = 6;\n",
                }),
            new DifferentialCase(
                "commonjs-isolation",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "allowJs": true,
                    "checkJs": false,
                    "target": "es2022",
                    "module": "commonjs"
                  },
                  "files": ["src/script.ts", "src/cjs.js"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/script.ts"] =
                        "var cjsOnly = 1;\n" +
                        "var sharedCjs = \"script\";\n",
                    ["src/cjs.js"] =
                        "exports.sharedCjs = 1;\n" +
                        "var cjsOnly = 2;\n" +
                        "var fileOnly = 3;\n",
                }),
            new DifferentialCase(
                "options-and-bind-diagnostics",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "target": "es2020",
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "strict": true,
                    "strictNullChecks": false,
                    "noImplicitAny": false,
                    "exactOptionalPropertyTypes": true,
                    "experimentalDecorators": true,
                    "verbatimModuleSyntax": true
                  },
                  "files": ["src/bind.ts", "src/second.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/bind.ts"] =
                        "let duplicate = 1;\n" +
                        "let duplicate = 2;\n" +
                        "var merged = 1;\n" +
                        "type maybe = string;\n",
                    ["src/second.ts"] =
                        "var merged = 2;\n" +
                        "interface Model { value: string; }\n",
                }),
            new DifferentialCase(
                "merge-conflicts-and-type-only-undefined",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "target": "es2022",
                    "module": "esnext",
                    "moduleResolution": "bundler"
                  },
                  "files": ["src/a.ts", "src/b.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/a.ts"] =
                        "enum E { A }\n" +
                        "interface I { x: string; }\n" +
                        "class C { x = 1; }\n" +
                        "type undefined = string;\n",
                    ["src/b.ts"] =
                        "enum E { B }\n" +
                        "interface I { y: number; }\n" +
                        "var C = 1;\n",
                }),
            new DifferentialCase(
                "name-type-resolution-chain",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "target": "es2022",
                    "module": "esnext",
                    "moduleResolution": "bundler"
                  },
                  "files": ["src/chain.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/chain.ts"] =
                        "type TextAlias = string;\n" +
                        "interface Model {}\n" +
                        "let source: number;\n" +
                        "let declared: TextAlias;\n" +
                        "let modeled: Model;\n" +
                        "let fromTypeof: typeof source;\n",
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
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);

        SourceFile[] files = program.SourceFiles();
        Emit("program.fileCount", files.Length);
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            Emit(
                $"program.file.{index.ToString(CultureInfo.InvariantCulture)}",
                Normalize(file.FileName.AsString(), request.Root) + "|" +
                ((int)file.ScriptKind).ToString(CultureInfo.InvariantCulture) + "|" +
                BooleanText(file.IsDeclarationFile) + "|" +
                BooleanText(AstApi.IsExternalOrCommonJSModule(file)) + "|" +
                BooleanText(file.IsBound()));
        }

        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            Emit(
                $"program.lookupPath.{index.ToString(CultureInfo.InvariantCulture)}",
                ReferenceEquals(program.GetSourceFileByPath(file.PathKey), file));
            Emit(
                $"program.lookupName.{index.ToString(CultureInfo.InvariantCulture)}",
                ReferenceEquals(program.GetSourceFile(file.FileName), file));
        }

        CheckerApi checker = program.GetTypeChecker();
        CheckerApi checkerAgain = program.GetTypeChecker();
        Emit("checker.programCache.same", ReferenceEquals(checker, checkerAgain));
        Emit("checker.id", checker.Id);
        Emit("checker.program.same", ReferenceEquals(checker.Program, program));
        Emit("checker.options.same", ReferenceEquals(checker.CompilerOptions, program.Options()));
        Emit("checker.fileCount", checker.Files.Length);
        for (int index = 0; index < checker.Files.Length; index++)
        {
            SourceFile file = checker.Files[index];
            bool sameFile = false;
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                if (ReferenceEquals(files[fileIndex], file))
                {
                    sameFile = true;
                    break;
                }
            }

            bool hasIndex = checker.FileIndexMap.TryGetValue(file, out int mapIndex);
            Emit(
                $"checker.file.{index.ToString(CultureInfo.InvariantCulture)}",
                BooleanText(sameFile) + "|" +
                BooleanText(file.IsBound()) + "|" +
                mapIndex.ToString(CultureInfo.InvariantCulture) + "|" +
                BooleanText(hasIndex));
        }

        Emit("options.languageVersion", (int)checker.LanguageVersion);
        Emit("options.moduleKind", (int)checker.ModuleKind);
        Emit("options.moduleResolutionKind", (int)checker.ModuleResolutionKind);
        Emit("options.legacyDecorators", checker.LegacyDecorators);
        Emit("options.emitStandardClassFields", checker.EmitStandardClassFields);
        Emit("options.strictNullChecks", checker.StrictNullChecks);
        Emit("options.strictFunctionTypes", checker.StrictFunctionTypes);
        Emit("options.strictBindCallApply", checker.StrictBindCallApply);
        Emit("options.strictPropertyInitialization", checker.StrictPropertyInitialization);
        Emit("options.strictBuiltinIteratorReturn", checker.StrictBuiltinIteratorReturn);
        Emit("options.noImplicitAny", checker.NoImplicitAny);
        Emit("options.noImplicitThis", checker.NoImplicitThis);
        Emit("options.useUnknownInCatchVariables", checker.UseUnknownInCatchVariables);
        Emit("options.exactOptionalPropertyTypes", checker.ExactOptionalPropertyTypes);
        Emit("options.canCollectSymbolAliasAccessibilityData", checker.CanCollectSymbolAliasAccessibilityData);
        Emit("options.arrayVariances", checker.ArrayVariances.Length);
        if (checker.ArrayVariances.Length != 0)
        {
            Emit("options.arrayVariance0", (uint)checker.ArrayVariances[0]);
        }

        Emit(
            "globals.globalThisExportsSelf",
            ReferenceEquals(checker.GlobalThisSymbol!.Exports()!.Get("globalThis"), checker.GlobalThisSymbol));
        Emit(
            "globals.undefinedResolvedWidening",
            ReferenceEquals(checker.ValueSymbolLinks.Get(checker.UndefinedSymbol!).ResolvedType, checker.UndefinedWideningType));
        Emit(
            "globals.unknownResolvedError",
            ReferenceEquals(checker.ValueSymbolLinks.Get(checker.UnknownSymbol!).ResolvedType, checker.ErrorType));
        CheckerType? globalThisResolved = checker.ValueSymbolLinks.Get(checker.GlobalThisSymbol).ResolvedType;
        Emit("globals.globalThisResolvedNotNull", globalThisResolved is not null);
        Emit(
            "globals.globalThisResolvedSymbol",
            globalThisResolved is not null && ReferenceEquals(globalThisResolved.Symbol(), checker.GlobalThisSymbol));

        Emit("primitive.any", TypeSummary(checker.AnyType!));
        Emit("primitive.auto", TypeSummary(checker.AutoType!));
        Emit("primitive.wildcard", TypeSummary(checker.WildcardType!));
        Emit("primitive.blockedString", TypeSummary(checker.BlockedStringType!));
        Emit("primitive.error", TypeSummary(checker.ErrorType!));
        Emit("primitive.unresolved", TypeSummary(checker.UnresolvedType!));
        Emit("primitive.nonInferrableAny", TypeSummary(checker.NonInferrableAnyType!));
        Emit("primitive.intrinsicMarker", TypeSummary(checker.IntrinsicMarkerType!));
        Emit("primitive.unknown", TypeSummary(checker.UnknownType!));
        Emit("primitive.undefined", TypeSummary(checker.UndefinedType!));
        Emit("primitive.undefinedWidening", TypeSummary(checker.UndefinedWideningType!));
        Emit("primitive.missing", TypeSummary(checker.MissingType!));
        Emit("primitive.undefinedOrMissing", TypeSummary(checker.UndefinedOrMissingType!));
        Emit("primitive.optional", TypeSummary(checker.OptionalType!));
        Emit("primitive.null", TypeSummary(checker.NullType!));
        Emit("primitive.nullWidening", TypeSummary(checker.NullWideningType!));
        Emit("primitive.string", TypeSummary(checker.StringType!));
        Emit("primitive.number", TypeSummary(checker.NumberType!));
        Emit("primitive.bigint", TypeSummary(checker.BigIntType!));
        Emit("primitive.regularFalse", TypeSummary(checker.RegularFalseType!));
        Emit("primitive.false", TypeSummary(checker.FalseType!));
        Emit("primitive.regularTrue", TypeSummary(checker.RegularTrueType!));
        Emit("primitive.true", TypeSummary(checker.TrueType!));
        Emit("primitive.boolean", TypeSummary(checker.BooleanType!));
        Emit("primitive.esSymbol", TypeSummary(checker.ESSymbolType!));
        Emit("primitive.void", TypeSummary(checker.VoidType!));
        Emit("primitive.never", TypeSummary(checker.NeverType!));
        Emit("primitive.silentNever", TypeSummary(checker.SilentNeverType!));
        Emit("primitive.implicitNever", TypeSummary(checker.ImplicitNeverType!));
        Emit("primitive.unreachableNever", TypeSummary(checker.UnreachableNeverType!));
        Emit("primitive.nonPrimitive", TypeSummary(checker.NonPrimitiveType!));
        // The existing primitive-prefix slice creates these four singletons
        // before the upstream composite string/number/template initializers.
        Emit("primitive.uniqueLiteral", TypeShape(checker.UniqueLiteralType!));
        Emit("primitive.emptyString", TypeShape(checker.EmptyStringType!));
        Emit("primitive.zero", TypeShape(checker.ZeroType!));
        Emit("primitive.zeroBigInt", TypeShape(checker.ZeroBigIntType!));

        Emit("globals.count", checker.Globals.Len());
        int globalIndex = 0;
        foreach ((string name, Symbol? symbol) in checker.Globals.All())
        {
            string prefix = "global." + globalIndex.ToString(CultureInfo.InvariantCulture);
            Emit(prefix + ".name", AstApi.EscapeAllInternalSymbolNames(name));
            Emit(prefix + ".symbol", SymbolSummary(symbol, request.Root));
            globalIndex++;
        }

        for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
        {
            SourceFile file = files[fileIndex];
            if (file.Locals is null)
            {
                continue;
            }

            int localIndex = 0;
            foreach ((string name, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is null)
                {
                    continue;
                }

                string escapedName = AstApi.EscapeAllInternalSymbolNames(name);
                if (AstApi.IsExternalOrCommonJSModule(file))
                {
                    Symbol? global = checker.Globals.Get(name);
                    Emit(
                        $"external.{fileIndex.ToString(CultureInfo.InvariantCulture)}.{localIndex.ToString(CultureInfo.InvariantCulture)}.{escapedName}",
                        "globalIsLocal=" + BooleanText(ReferenceEquals(global, symbol)) +
                        ";globalExists=" + BooleanText(global is not null) +
                        ";local=" + SymbolSummary(symbol, request.Root));
                }
                else
                {
                    Symbol merged = checker.GetMergedSymbol(symbol)!;
                    Symbol? global = checker.Globals.Get(name);
                    Emit(
                        $"merge.{fileIndex.ToString(CultureInfo.InvariantCulture)}.{localIndex.ToString(CultureInfo.InvariantCulture)}.{escapedName}",
                        "mergedIsGlobal=" + BooleanText(ReferenceEquals(merged, global)) +
                        ";mergedIsSelf=" + BooleanText(ReferenceEquals(merged, symbol)) +
                        ";mergedFlags=" + ((uint)merged.Flags()).ToString(CultureInfo.InvariantCulture) +
                        ";mergedDecls=" + (merged.Declarations()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                }

                localIndex++;
            }
        }

        SourceFile? chainFile = FindChainSourceFile(files);
        Emit("chain.present", chainFile is not null);
        if (chainFile is not null)
        {
            Node aliasVar = RequireVariableDeclaration(chainFile, "declared");
            Symbol aliasVarSymbol = NodeAccessors.DeclarationData(aliasVar)?.Symbol
                ?? throw new InvalidOperationException("Alias variable has no bound symbol.");
            CheckerType aliasType = checker.GetTypeOfSymbol(aliasVarSymbol);
            Emit("chain.alias.type", ResolutionTypeSummary(aliasType));
            Node aliasTypeNode = NodeAccessors.Type(aliasVar)!;
            Symbol? aliasResolved = checker.SymbolNodeLinks.Get(aliasTypeNode).ResolvedSymbol;
            Emit("chain.alias.resolved", ResolutionSymbolSummary(aliasResolved));
            Symbol? aliasDirect = checker.ResolveName(
                NodeCasts.AsTypeReferenceNode(aliasTypeNode).TypeName!,
                "TextAlias",
                SymbolFlags.Type,
                null,
                true,
                false);
            Emit("chain.alias.resolveIdentity", ReferenceEquals(aliasResolved, aliasDirect));
            Emit(
                "chain.alias.valueLink",
                ReferenceEquals(checker.ValueSymbolLinks.Get(aliasVarSymbol).ResolvedType, aliasType));

            Node interfaceVar = RequireVariableDeclaration(chainFile, "modeled");
            Symbol interfaceVarSymbol = NodeAccessors.DeclarationData(interfaceVar)?.Symbol
                ?? throw new InvalidOperationException("Interface variable has no bound symbol.");
            CheckerType interfaceType = checker.GetTypeOfSymbol(interfaceVarSymbol);
            Emit("chain.interface.type", ResolutionTypeSummary(interfaceType));
            Node interfaceTypeNode = NodeAccessors.Type(interfaceVar)!;
            Symbol? interfaceResolved = checker.SymbolNodeLinks.Get(interfaceTypeNode).ResolvedSymbol;
            Emit("chain.interface.resolved", ResolutionSymbolSummary(interfaceResolved));
            Symbol? interfaceDirect = checker.ResolveName(
                NodeCasts.AsTypeReferenceNode(interfaceTypeNode).TypeName!,
                "Model",
                SymbolFlags.Type,
                null,
                true,
                false);
            Emit("chain.interface.resolveIdentity", ReferenceEquals(interfaceResolved, interfaceDirect));
            Emit(
                "chain.interface.valueLink",
                ReferenceEquals(checker.ValueSymbolLinks.Get(interfaceVarSymbol).ResolvedType, interfaceType));

            Node sourceVar = RequireVariableDeclaration(chainFile, "source");
            Symbol sourceSymbol = NodeAccessors.DeclarationData(sourceVar)?.Symbol
                ?? throw new InvalidOperationException("Source variable has no bound symbol.");
            CheckerType sourceType = checker.GetTypeOfSymbol(sourceSymbol);
            Emit("chain.source.type", ResolutionTypeSummary(sourceType));
            Node typeOfVar = RequireVariableDeclaration(chainFile, "fromTypeof");
            Symbol typeOfSymbol = NodeAccessors.DeclarationData(typeOfVar)?.Symbol
                ?? throw new InvalidOperationException("Typeof variable has no bound symbol.");
            CheckerType typeOfType = checker.GetTypeOfSymbol(typeOfSymbol);
            Emit("chain.typeof.type", ResolutionTypeSummary(typeOfType));
            Node typeQuery = NodeAccessors.Type(typeOfVar)!;
            Node queryName = NodeCasts.AsTypeQueryNode(typeQuery).ExprName!;
            Symbol? queryResolved = checker.SymbolNodeLinks.Get(queryName).ResolvedSymbol;
            Emit("chain.typeof.resolved", ResolutionSymbolSummary(queryResolved));
            Symbol? queryDirect = checker.ResolveName(
                queryName,
                "source",
                SymbolFlags.Value | SymbolFlags.ExportValue,
                null,
                true,
                false);
            Emit("chain.typeof.resolveIdentity", ReferenceEquals(queryResolved, queryDirect));
            Emit(
                "chain.typeof.valueLink",
                ReferenceEquals(checker.ValueSymbolLinks.Get(typeOfSymbol).ResolvedType, typeOfType));

            Diagnostic[] chainDiagnostics = checker.Diagnostics.GetDiagnosticsForFile(chainFile) ?? [];
            Emit("chain.diag.count", chainDiagnostics.Length);
            for (int index = 0; index < chainDiagnostics.Length; index++)
            {
                Emit($"chain.diag.{index}.code", chainDiagnostics[index].Code());
            }
        }

        int diagnosticIndex = 0;
        foreach (Diagnostic diagnostic in checker.Diagnostics.GetDiagnostics())
        {
            if (diagnostic.File() is null)
            {
                continue;
            }

            Emit($"checkerDiag.{diagnosticIndex.ToString(CultureInfo.InvariantCulture)}", DiagnosticSummary(diagnostic, request.Root));
            diagnosticIndex++;
        }

        int bindDiagnosticIndex = 0;
        foreach (Diagnostic diagnostic in program.GetBindDiagnostics())
        {
            Emit($"bindDiag.{bindDiagnosticIndex.ToString(CultureInfo.InvariantCulture)}", DiagnosticSummary(diagnostic, request.Root));
            bindDiagnosticIndex++;
        }

        CheckerApi secondary = CheckerApi.NewChecker(program);
        Emit("secondary.id", secondary.Id);
        Emit("secondary.distinct", !ReferenceEquals(checker, secondary));
        Emit("secondary.program.same", ReferenceEquals(secondary.Program, program));
        Emit("secondary.files.same", SameFiles(checker.Files, secondary.Files));
        Emit("secondary.fileIndexMap.same", SameFileIndexMaps(checker.FileIndexMap, secondary.FileIndexMap, files.Length));
        Emit("secondary.globalsDistinct", !ReferenceEquals(checker.Globals, secondary.Globals));
        Emit("secondary.globalThisDistinct", !ReferenceEquals(checker.GlobalThisSymbol, secondary.GlobalThisSymbol));
        Emit("secondary.anyTypeDistinct", !ReferenceEquals(checker.AnyType, secondary.AnyType));
        Emit("secondary.anyTypeId", (uint)secondary.AnyType!.Id().Value);
        foreach ((string name, Symbol? symbol) in checker.Globals.All())
        {
            Emit(
                "secondary.globalIdentity." + AstApi.EscapeAllInternalSymbolNames(name),
                !ReferenceEquals(symbol, secondary.Globals.Get(name)));
        }

        return lines;
    }

    private static string TypeSummary(CheckerType type)
    {
        return ((uint)type.Id().Value).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture);
    }

    private static SourceFile? FindChainSourceFile(SourceFile[] files)
    {
        for (int index = 0; index < files.Length; index++)
        {
            string fileName = files[index].FileName.AsString().Replace('\\', '/');
            if (fileName.EndsWith("/src/chain.ts", StringComparison.OrdinalIgnoreCase))
            {
                return files[index];
            }
        }

        return null;
    }

    private static Node RequireVariableDeclaration(SourceFile file, string name)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } identifier &&
                NodeAccessors.Text(identifier) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException(
            $"Chain fixture variable '{name}' was not found.");
    }

    private static string ResolutionTypeSummary(CheckerType type)
    {
        string typeArguments = "none";
        if (type.Kind() == CheckerTypeKind.TypeReference)
        {
            CheckerType[] arguments = type.AsTypeReference()!.ResolvedTypeArguments ?? [];
            typeArguments = arguments.Length == 0
                ? "empty"
                : string.Join(
                    ",",
                    arguments.Select(static argument =>
                        ((uint)argument.Flags()).ToString(CultureInfo.InvariantCulture)));
        }

        return ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + "|" +
            (type.Symbol()?.Name() ?? "null") + "|" + typeArguments;
    }

    private static string ResolutionSymbolSummary(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "null";
        }

        return symbol.Name() + "|" +
            ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)symbol.CheckFlags()).ToString(CultureInfo.InvariantCulture);
    }

    private static string TypeShape(CheckerType type)
    {
        return ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture);
    }

    private static string SymbolSummary(Symbol? symbol, string normalizeRoot)
    {
        if (symbol is null)
        {
            return "nil";
        }

        Node[]? declarations = symbol.Declarations();
        var declarationLocations = new List<string>(declarations?.Length ?? 0);
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                declarationLocations.Add(NodeLocation(declarations[index], normalizeRoot));
            }
        }

        string valueDeclaration = symbol.ValueDeclaration() is { } value
            ? NodeLocation(value, normalizeRoot)
            : "-";
        string parent = symbol.Parent() is { } parentSymbol
            ? AstApi.EscapeAllInternalSymbolNames(parentSymbol.Name())
            : "-";
        return ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            ((uint)symbol.CheckFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
            declarationLocations.Count.ToString(CultureInfo.InvariantCulture) + "|" +
            string.Join(",", declarationLocations) + "|" +
            valueDeclaration + "|" +
            parent + "|" +
            TableSummary(symbol.Members()) + "|" +
            TableSummary(symbol.Exports());
    }

    private static string TableSummary(SymbolTable? table)
    {
        if (table is null)
        {
            return "nil";
        }

        var parts = new List<string>();
        foreach ((string name, Symbol? symbol) in table.All())
        {
            string escapedName = AstApi.EscapeAllInternalSymbolNames(name);
            if (symbol is null)
            {
                parts.Add(escapedName + ":nil");
            }
            else
            {
                parts.Add(
                    escapedName + ":" +
                    ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + ":" +
                    (symbol.Declarations()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
            }
        }

        return parts.Count.ToString(CultureInfo.InvariantCulture) + "[" + string.Join(",", parts) + "]";
    }

    private static string NodeLocation(Node node, string normalizeRoot)
    {
        SourceFile? file = AstApi.GetSourceFileOfNode(node);
        string fileName = file is null ? "-" : Normalize(file.FileName.AsString(), normalizeRoot);
        return fileName + ":" +
            ((int)(short)node.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
            node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
            node.End().ToString(CultureInfo.InvariantCulture);
    }

    private static string DiagnosticSummary(Diagnostic diagnostic, string normalizeRoot)
    {
        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), normalizeRoot)
            : "-";
        string args = diagnostic.MessageArgs() is { Length: > 0 } values
            ? string.Join(",", values.Select(value => Normalize(value, normalizeRoot)))
            : "-";
        string related = diagnostic.RelatedInformation() is { Length: > 0 } relatedValues
            ? string.Join(
                ";",
                relatedValues.Select(value =>
                    (value.File() is { } relatedFile
                        ? Normalize(relatedFile.FileName.AsString(), normalizeRoot)
                        : "-") + "|" +
                    value.Pos().ToString(CultureInfo.InvariantCulture) + "|" +
                    value.Len().ToString(CultureInfo.InvariantCulture) + "|" +
                    value.Code().ToString(CultureInfo.InvariantCulture)))
            : "-";
        return fileName + "|" +
            diagnostic.Pos().ToString(CultureInfo.InvariantCulture) + "|" +
            diagnostic.Len().ToString(CultureInfo.InvariantCulture) + "|" +
            diagnostic.Code().ToString(CultureInfo.InvariantCulture) + "|" +
            ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture) + "|" +
            args + "|" +
            related;
    }

    private static bool SameFiles(SourceFile[] left, SourceFile[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int index = 0; index < left.Length; index++)
        {
            if (!ReferenceEquals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameFileIndexMaps(
        Dictionary<SourceFile, int> left,
        Dictionary<SourceFile, int> right,
        int count)
    {
        if (left.Count != count || right.Count != count)
        {
            return false;
        }

        foreach ((SourceFile file, int index) in left)
        {
            if (!right.TryGetValue(file, out int rightIndex) || rightIndex != index)
            {
                return false;
            }
        }

        return true;
    }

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
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkprogram", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkprogram", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkprogram", "oracle_compiler_hook.go");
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
            "module github.com/microsoft/TypeScript/tsc/checkprogramoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkprogram_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkprogram_oracle.go")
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
