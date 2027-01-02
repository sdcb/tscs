// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real multi-file Go differential verifier for
// Checker/ModuleChecking, including explicit unsupported-boundary checks.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerProgram = TypeScriptCS.Checker.Program;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckImportsVerifier;

internal sealed record CaseRequest(string Id, string Root);

internal sealed record FixtureCase(
    string Id,
    string Config,
    Dictionary<string, string> Files);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private const string EsNextConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": [
            "target.ts",
            "default-hint.ts",
            "default-only.ts",
            "no-export.ts",
            "with-default.ts",
            "export-star-default.ts",
            "type-bridge.ts",
            "augment.ts",
            "main.ts"
          ]
        }
        """;

    private const string ValidConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "bridge.ts", "augment.ts", "augment-two.ts", "main.ts"]
        }
        """;

    private const string DeferredConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "es2022",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string VerbatimConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "verbatimModuleSyntax": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "type-bridge.ts", "main.ts"]
        }
        """;

    private const string SideEffectConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true,
            "noUncheckedSideEffectImports": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string SideEffectFalseConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true,
            "noUncheckedSideEffectImports": false
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string NoCheckConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true,
            "noCheck": true,
            "noUncheckedSideEffectImports": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string CommonJsConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "commonjs",
            "moduleResolution": "node",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string VerbatimCommonJsCtsConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "commonjs",
            "moduleResolution": "node",
            "strict": true,
            "verbatimModuleSyntax": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.cts"]
        }
        """;

    private const string PreserveCtsConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "preserve",
            "moduleResolution": "bundler",
            "strict": true,
            "isolatedModules": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.cts"]
        }
        """;

    private const string StringLiteralEs2015Config = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "es2015",
            "moduleResolution": "node",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string StringLiteralEsNextConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private const string JavaScriptConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "allowJs": true,
            "checkJs": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.js"]
        }
        """;

    private const string UnicodeModuleConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["模块.ts", "main.ts"]
        }
        """;

    private const string Node16ModuleConfig = """
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "node16",
            "moduleResolution": "node16",
            "strict": true,
            "noLib": true,
            "noEmit": true
          },
          "files": ["target.ts", "main.ts"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkimports-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);
            try
            {
                FixtureCase[] cases = BuildCases();
                List<CaseRequest> requests = WriteFixture(fixtureRoot, cases);
                List<string> actual = RunCSharp(fixtureRoot, cases);
                List<string> expected = await RunGoOracleAsync(upstreamInternal, fixtureRoot);
                Compare(expected, actual);
                int integrationChecks = VerifyIntegration(fixtureRoot);
                int boundaryChecks = VerifyExplicitBoundaries(fixtureRoot);
                Console.WriteLine(
                    "ALL PASSED: Checker/ModuleChecking " +
                    cases.Length.ToString(CultureInfo.InvariantCulture) + " Go differential cases, " +
                    actual.Count.ToString(CultureInfo.InvariantCulture) + " observations, " +
                    integrationChecks.ToString(CultureInfo.InvariantCulture) + " integration checks, " +
                    boundaryChecks.ToString(CultureInfo.InvariantCulture) + " explicit boundaries");
                return 0;
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static FixtureCase[] BuildCases() =>
    [
        new FixtureCase(
            "valid-imports",
            ValidConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export const alpha = 1;\n" +
                    "export interface Beta { value: string; }\n" +
                    "export class RootDefault {}\n" +
                    "export default RootDefault;\n" +
                    "export type OnlyType = string;\n",
                ["bridge.ts"] =
                    "export { alpha as forwarded } from \"./target\";\n" +
                    "export type { OnlyType as ForwardedType } from \"./target\";\n",
                ["augment.ts"] =
                    "export {};\n" +
                    "declare module \"./target\" {\n" +
                    "  interface AddedByAugmentation { flag: boolean; }\n" +
                    "}\n",
                ["augment-two.ts"] =
                    "export {};\n" +
                    "declare module \"./target\" {\n" +
                    "  interface AddedSecond { count: number; }\n" +
                    "}\n",
                ["main.ts"] =
                    "/* 偏移😀 */\n" +
                    "import Root from \"./target\";\n" +
                    "import { alpha, Beta, RootDefault as RenamedDefault, default as NamedDefault } from \"./target\";\n" +
                    "import * as ns from \"./target\";\n" +
                    "import type { OnlyType } from \"./target\";\n" +
                    "import type RootType from \"./target\";\n" +
                    "import type * as types from \"./target\";\n" +
                    "import { type Beta as InlineType } from \"./target\";\n" +
                    "import { forwarded } from \"./bridge\";\n" +
                    "import { AddedByAugmentation } from \"./target\";\n" +
                    "import { AddedSecond } from \"./target\";\n" +
                    "import \"./target\";\n" +
                    "let value = alpha + RenamedDefault.length;\n" +
                    "type Local = Beta | OnlyType | RootType | types.Beta | ForwardedType | AddedByAugmentation | AddedSecond | InlineType;\n" +
                    "void value; void ns; void Local;\n",
            }),

        new FixtureCase(
            "missing-modules-and-exports",
            EsNextConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["default-hint.ts"] = "export const alpha = 1;\n",
                ["default-only.ts"] = "export default 1;\nexport const alpha = 2;\n",
                ["no-export.ts"] =
                    "export const alpha = 1;\n" +
                    "const hidden = 2;\n" +
                    "const aliasSource = 3;\n" +
                    "export { aliasSource as renamed };\n",
                ["with-default.ts"] = "export default 1;\n",
                ["export-star-default.ts"] = "export * from \"./with-default\";\n",
                ["type-bridge.ts"] = "export type { alpha } from \"./target\";\n",
                ["augment.ts"] = "export {};\n",
                ["main.ts"] =
                    "/* 缺失😀 */\n" +
                    "import alpha from \"./default-hint\";\n" +
                    "import MissingDefault from \"./no-export\";\n" +
                    "import StarDefault from \"./export-star-default\";\n" +
                    "import { absent } from \"./no-export\";\n" +
                    "import { hidden } from \"./no-export\";\n" +
                    "import { aliasSource } from \"./no-export\";\n" +
                    "import { alpa } from \"./no-export\";\n" +
                    "import { default as namedDefault } from \"./no-export\";\n" +
                    "import { default as preferredNamed } from \"./default-only\";\n" +
                    "import { missingNamed } from \"./default-only\";\n" +
                    "import { absent as missingFromModule } from \"./missing-module\";\n" +
                    "import MissingDefaultModule from \"./missing-default-module\";\n" +
                    "import * as missingNamespace from \"./missing-namespace-module\";\n" +
                    "import \"./missing-side-effect\";\n",
            }),

        new FixtureCase(
            "grammar-clauses",
            DeferredConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\nexport interface Shape { ok: boolean; }\n",
                ["main.ts"] =
                    "import type Alpha, { alpha } from \"./target\";\n" +
                    "import type { type alpha } from \"./target\";\n" +
                    "import defer DefaultDeferred from \"./target\";\n" +
                    "import defer { alpha } from \"./target\";\n" +
                    "import defer * as deferredNs from \"./target\";\n" +
                    "import source phaseSource from \"./target\";\n" +
                    "import source phaseSourceNamed, { alpha as sourceAlpha } from \"./target\";\n",
            }),

        new FixtureCase(
            "modifiers-and-context",
            ValidConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\nexport default 1;\n",
                ["bridge.ts"] = "export {};\n",
                ["augment.ts"] = "export {};\n",
                ["main.ts"] =
                    "export import { alpha } from \"./target\";\n" +
                    "declare import { alpha as declaredAlpha } from \"./target\";\n" +
                    "@dec import { alpha as decoratorAlpha } from \"./target\";\n" +
                    "namespace N { import { alpha as namespaceAlpha } from \"./target\"; }\n",
            }),

        new FixtureCase(
            "verbatim-and-collisions",
            VerbatimConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export const alpha = 1;\n" +
                    "export interface Shape { value: string; }\n" +
                    "export class ValueClass {}\n" +
                    "export type OnlyType = number;\n",
                ["type-bridge.ts"] = "export type { ValueClass } from \"./target\";\n",
                ["main.ts"] =
                    "import { alpha } from \"./target\";\n" +
                    "const alpha = 1;\n" +
                    "import { OnlyType } from \"./target\";\n" +
                    "import { Shape } from \"./target\";\n" +
                    "import { ValueClass } from \"./type-bridge\";\n" +
                    "import type { alpha as typeAlpha } from \"./target\";\n" +
                    "import type { ValueClass as TypeValueClass } from \"./target\";\n",
            }),

        new FixtureCase(
            "side-effect-missing",
            SideEffectConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.ts"] =
                    "/* 副作用😀 */\n" +
                    "import \"./target\";\n" +
                    "import \"./missing-side-effect\";\n",
            }),

        new FixtureCase(
            "side-effect-disabled",
            SideEffectFalseConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.ts"] =
                    "import \"./target\";\n" +
                    "import \"./missing-side-effect\";\n",
            }),

        new FixtureCase(
            "no-check-missing",
            NoCheckConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.ts"] =
                    "import { alpha } from \"./missing-named\";\n" +
                    "import DefaultMissing from \"./missing-default\";\n" +
                    "import \"./missing-side-effect\";\n",
            }),

        new FixtureCase(
            "commonjs-reserved-collisions",
            CommonJsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export const requireName = 1;\n" +
                    "export const exportsName = 2;\n" +
                    "export const ObjectName = 3;\n" +
                    "export const PromiseName = 4;\n",
                ["main.ts"] =
                    "/* 保留名😀 */\n" +
                    "import { requireName as require, exportsName as exports, ObjectName as Object, PromiseName as Promise } from \"./target\";\n" +
                    "async function run() { return require + exports + Object + Promise; }\n" +
                    "void run;\n",
            }),

        new FixtureCase(
            "commonjs-valid-imports",
            CommonJsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export const alpha = 1;\n" +
                    "export default class TargetDefault {}\n",
                ["main.ts"] =
                    "import TargetDefault from \"./target\";\n" +
                    "import { alpha } from \"./target\";\n" +
                    "import * as targetNamespace from \"./target\";\n" +
                    "void TargetDefault; void alpha; void targetNamespace;\n",
            }),

        new FixtureCase(
            "verbatim-commonjs-cts",
            VerbatimCommonJsCtsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.cts"] = "import { alpha } from \"./target\";\nvoid alpha;\n",
            }),

        new FixtureCase(
            "preserve-cts",
            PreserveCtsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.cts"] = "import { alpha } from \"./target\";\nvoid alpha;\n",
            }),

        new FixtureCase(
            "string-literal-names-es2015",
            StringLiteralEs2015Config,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "const alphaValue = 1;\nexport { alphaValue as alpha };\n",
                ["main.ts"] = "import { \"alpha\" as alpha } from \"./target\";\nvoid alpha;\n",
            }),

        new FixtureCase(
            "string-literal-names-esnext",
            StringLiteralEsNextConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "const alphaValue = 1;\nexport { alphaValue as alpha };\n",
                ["main.ts"] = "import { \"alpha\" as alpha } from \"./target\";\nvoid alpha;\n",
            }),

        new FixtureCase(
            "javascript-type-only-imports",
            JavaScriptConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export interface Shape { value: string; }\n" +
                    "export default interface DefaultShape { flag: boolean; }\n",
                ["main.js"] =
                    "import { Shape } from \"./target\";\n" +
                    "import DefaultShape from \"./target\";\n" +
                    "export { Shape, DefaultShape };\n",
            }),

        new FixtureCase(
            "missing-node-core",
            StringLiteralEsNextConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] = "export const alpha = 1;\n",
                ["main.ts"] =
                    "import { readFile } from \"fs\";\n" +
                    "import { database } from \"node:sqlite\";\n" +
                    "void readFile; void database;\n",
            }),

        new FixtureCase(
            "unicode-module-names",
            UnicodeModuleConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["模块.ts"] = "export const alpha = 1;\n",
                ["main.ts"] =
                    "/* 缺失😀 */\n" +
                    "import MissingDefault from \"./模块\";\n" +
                    "import { absent } from \"./模块\";\n",
            }),

        new FixtureCase(
            "node16-module-format",
            Node16ModuleConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["target.ts"] =
                    "export const alpha = 1;\n" +
                    "export default class TargetDefault {}\n",
                ["main.ts"] =
                    "import TargetDefault from \"./target\";\n" +
                    "import { alpha } from \"./target\";\n" +
                    "import * as targetNamespace from \"./target\";\n" +
                    "void TargetDefault; void alpha; void targetNamespace;\n",
            }),
    ];

    private static List<CaseRequest> WriteFixture(string fixtureRoot, FixtureCase[] cases)
    {
        var requests = new List<CaseRequest>(cases.Length);
        foreach (FixtureCase item in cases)
        {
            string relativeRoot = "cases/" + item.Id;
            string caseRoot = Path.Combine(fixtureRoot, "cases", item.Id);
            Directory.CreateDirectory(caseRoot);
            foreach ((string path, string source) in item.Files)
            {
                string fullPath = Path.Combine(caseRoot, path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(
                    fullPath,
                    source.Replace("\r\n", "\n", StringComparison.Ordinal),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            File.WriteAllText(
                Path.Combine(caseRoot, "tsconfig.json"),
                item.Config.Replace("\r\n", "\n", StringComparison.Ordinal),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            requests.Add(new CaseRequest(item.Id, relativeRoot));
        }

        File.WriteAllText(
            Path.Combine(fixtureRoot, "cases.json"),
            JsonSerializer.Serialize(requests, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return requests;
    }

    private static List<string> RunCSharp(string fixtureRoot, FixtureCase[] cases)
    {
        var lines = new List<string>();
        foreach (FixtureCase item in cases)
        {
            string root = Path.Combine(fixtureRoot, "cases", item.Id);
            var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
            ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
                rootDirectory.ResolveFile("tsconfig.json"),
                OsVfs.FS());
            var program = new CheckerProgram(graph);
            Checker checker = program.GetTypeChecker();
            int baseline = checker.Diagnostics.GetDiagnostics().Length;
            foreach (SourceFile file in checker.Files)
            {
                _ = checker.CheckImportDeclarations(file);
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            if (baseline > 0)
            {
                diagnostics = diagnostics[baseline..];
            }
            Emit(lines, item.Id, "diagnostic.count", diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Emit(
                    lines,
                    item.Id,
                    "diagnostic." + index.ToString(CultureInfo.InvariantCulture),
                    DescribeDiagnostic(diagnostics[index], root));
            }
        }

        return lines;
    }

    private static int VerifyIntegration(string fixtureRoot)
    {
        string root = Path.Combine(fixtureRoot, "cases", "valid-imports");
        var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        Checker checker = program.GetTypeChecker();
        foreach (SourceFile file in checker.Files)
        {
            _ = checker.CheckImportDeclarations(file);
        }

        SourceFile main = program.GetSourceFile(rootDirectory.ResolveFile("main.ts"))
            ?? throw new InvalidDataException("Integration fixture main.ts was not loaded.");
        SourceFile target = program.GetSourceFile(rootDirectory.ResolveFile("target.ts"))
            ?? throw new InvalidDataException("Integration fixture target.ts was not loaded.");

        int checks = 0;
        foreach ((string importedName, string augmentFile) in new[]
        {
            ("AddedByAugmentation", "augment.ts"),
            ("AddedSecond", "augment-two.ts"),
        })
        {
            Node specifier = FindNamedImportSpecifier(main, importedName)
                ?? throw new InvalidDataException(
                    "Integration import specifier was not found: " + importedName);
            Symbol alias = NodeAccessors.DeclarationData(specifier)?.Symbol
                ?? throw new InvalidDataException(
                    "Integration import specifier has no symbol: " + importedName);

            Symbol? resolvedByName = checker.ResolveName(
                importedName,
                specifier,
                SymbolFlags.Type,
                excludeGlobals: false);
            if (!ReferenceEquals(
                    checker.GetMergedSymbol(resolvedByName),
                    checker.GetMergedSymbol(alias)))
            {
                throw new InvalidDataException(
                    "NameResolution did not return the merged import alias: " + importedName);
            }
            checks++;

            (Symbol? resolvedAlias, bool ok) = checker.ResolveAlias(alias);
            if (!ok || resolvedAlias is null || resolvedAlias.Name() != importedName)
            {
                throw new InvalidDataException(
                    "AliasResolution did not resolve the augmented export: " + importedName);
            }
            Node[]? declarations = resolvedAlias.Declarations();
            bool declaredInAugmentation = false;
            if (declarations is not null)
            {
                foreach (Node declaration in declarations)
                {
                    string? fileName = AstApi.GetSourceFileOfNode(declaration)?.FileName.BaseName();
                    if (fileName == augmentFile)
                    {
                        declaredInAugmentation = true;
                        break;
                    }
                }
            }
            if (!declaredInAugmentation)
            {
                throw new InvalidDataException(
                    "AliasResolution target is not the real augmented declaration: " + importedName);
            }
            checks++;

            Symbol mergedModule = checker.GetMergedSymbol(target.Symbol)
                ?? throw new InvalidDataException("Target module symbol was not merged.");
            Symbol? exported = checker.GetExportsOfModule(mergedModule).Get(importedName);
            if (exported is null ||
                !ReferenceEquals(
                    checker.GetMergedSymbol(exported),
                    checker.GetMergedSymbol(resolvedAlias)))
            {
                throw new InvalidDataException(
                    "Merged module export identity did not match the alias target: " + importedName);
            }
            checks++;
        }

        return checks;
    }

    private static Node? FindNamedImportSpecifier(SourceFile file, string name)
    {
        Node[]? statements = file.Statements?.Nodes;
        if (statements is null)
        {
            return null;
        }

        foreach (Node statement in statements)
        {
            if (statement is not ImportDeclaration { ImportClause: ImportClause clause } ||
                clause.NamedBindings is not { Kind: Kind.NamedImports })
            {
                continue;
            }

            Node[]? elements = NodeAccessors.Elements(clause.NamedBindings);
            if (elements is null)
            {
                continue;
            }
            foreach (Node element in elements)
            {
                Node? localName = NodeAccessors.Name(element);
                if (localName is not null && NodeAccessors.Text(localName) == name)
                {
                    return element;
                }
            }
        }

        return null;
    }

    private static int VerifyExplicitBoundaries(string fixtureRoot)
    {
        string root = Path.Combine(fixtureRoot, "cases", "boundaries");
        Directory.CreateDirectory(root);
        File.WriteAllText(
            Path.Combine(root, "target.ts"),
            "export const alpha = 1;\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(root, "main.ts"),
            "import DefaultValue from \"./target\";\nvoid DefaultValue;\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        int checks = 0;
        checks += AssertBoundary(
            root,
            "importHelpers",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "commonjs",
                "moduleResolution": "bundler",
                "importHelpers": true,
                "noLib": true,
                "noEmit": true
              },
              "files": ["target.ts", "main.ts"]
            }
            """,
            "imported emit-helper validation");
        checks += AssertBoundary(
            root,
            "source-phase-esnext",
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "noLib": true,
                "noEmit": true
              },
              "files": ["target.ts", "main.ts"]
            }
            """,
            "source-phase import alias targets",
            "import source phase from \"./target\";\nvoid phase;\n");
        checks += AssertNestedIllegalImportBoundary(root);
        return checks;
    }

    private static int AssertNestedIllegalImportBoundary(string root)
    {
        string nestedRoot = Path.Combine(root, "nested");
        Directory.CreateDirectory(nestedRoot);
        File.WriteAllText(
            Path.Combine(nestedRoot, "target.ts"),
            "export const alpha = 1;\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(nestedRoot, "main.ts"),
            "if (true) { import { alpha } from \"./target\"; }\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(nestedRoot, "tsconfig.json"),
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "noLib": true,
                "noEmit": true
              },
              "files": ["target.ts", "main.ts"]
            }
            """,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var nestedDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(nestedRoot);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            nestedDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        Checker checker = program.GetTypeChecker();
        SourceFile main = program.GetSourceFile(nestedDirectory.ResolveFile("main.ts"))
            ?? throw new InvalidDataException("Nested import fixture main.ts was not loaded.");
        int baseline = checker.Diagnostics.GetDiagnostics().Length;
        try
        {
            _ = checker.CheckImportDeclarations(main);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains("on-demand module resolution", StringComparison.Ordinal))
        {
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            if (baseline > diagnostics.Length)
            {
                baseline = diagnostics.Length;
            }

            Diagnostic[] added = diagnostics[baseline..];
            if (added.Length == 1 &&
                added[0].Code() == 1232 &&
                ReferenceEquals(added[0].File(), main))
            {
                return 1;
            }

            throw new InvalidDataException(
                "Nested illegal import boundary did not preserve grammar diagnostic 1232.");
        }

        throw new InvalidDataException(
            "Expected explicit on-demand resolution boundary for nested illegal import.");
    }

    private static int AssertBoundary(
        string root,
        string name,
        string config,
        string expectedMessageFragment,
        string? mainSource = null)
    {
        string configPath = Path.Combine(root, name + ".tsconfig.json");
        if (mainSource is not null)
        {
            File.WriteAllText(
                Path.Combine(root, "main.ts"),
                mainSource.Replace("\r\n", "\n", StringComparison.Ordinal),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        File.WriteAllText(
            configPath,
            config.Replace("\r\n", "\n", StringComparison.Ordinal),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile(name + ".tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        Checker checker = program.GetTypeChecker();
        try
        {
            SourceFile main = program.GetSourceFile(rootDirectory.ResolveFile("main.ts"))
                ?? throw new InvalidDataException("Boundary fixture main.ts was not loaded.");
            _ = checker.CheckImportDeclarations(main);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessageFragment, StringComparison.Ordinal))
        {
            return 1;
        }

        throw new InvalidDataException(
            "Expected explicit NotSupportedException for boundary '" + name + "'.");
    }

    private static string DescribeDiagnostic(Diagnostic diagnostic, string root)
    {
        string file = diagnostic.File() is null
            ? "-"
            : Normalize(diagnostic.File()!.FileName.AsString(), root);
        string args = diagnostic.MessageArgs() is { Length: > 0 } values
            ? string.Join(",", values.Select(value => Escape(Normalize(value, root))))
            : "-";
        string related = diagnostic.RelatedInformation() is { Length: > 0 } relatedValues
            ? string.Join(";", relatedValues.Select(value =>
            {
                string relatedFile = value.File() is null
                    ? "-"
                    : Normalize(value.File()!.FileName.AsString(), root);
                return relatedFile + "|" + value.Pos().ToString(CultureInfo.InvariantCulture) +
                    "|" + value.Len().ToString(CultureInfo.InvariantCulture) +
                    "|" + value.Code().ToString(CultureInfo.InvariantCulture);
            }))
            : "-";
        return file + "|" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture) +
            "|" + diagnostic.Len().ToString(CultureInfo.InvariantCulture) +
            "|" + diagnostic.Code().ToString(CultureInfo.InvariantCulture) +
            "|" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture) +
            "|" + Escape(diagnostic.MessageKey().Value) +
            "|" + args + "|" + related;
    }

    private static void Emit(List<string> lines, string caseId, string key, string value) =>
        lines.Add(caseId + "\t" + key + "\t" + value);

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
        }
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
                throw new ArgumentException("Usage: CheckImportsVerifier --upstream <tsc/internal>");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        string fixtureRoot)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle_main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainPath))
        {
            throw new FileNotFoundException("Go oracle inputs were not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkimports-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainPath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkimports_oracle.go")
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
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", "--fixture-root", fixtureRoot],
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
        "module github.com/microsoft/TypeScript/tsc/checkimportsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go import oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go import oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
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
                Console.Error.WriteLine("--- Go observations ---");
                foreach (string line in expected)
                {
                    Console.Error.WriteLine(line);
                }
                Console.Error.WriteLine("--- C# observations ---");
                foreach (string line in actual)
                {
                    Console.Error.WriteLine(line);
                }
                throw new InvalidDataException(
                    "Go import oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
