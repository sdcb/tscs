// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Standalone Go differential verifier for ProgramGraph source loading,
// path identity, deduplication, cycles, dependency order, and bundled libs.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.ProgramGraphVerifier;

internal sealed record OracleRequest(
    string Id,
    string Config,
    string Root,
    string NormalizeRoot,
    bool UseSourceOfProjectReference = false);

internal sealed record OracleDiagnostic(
    string File,
    int Code,
    int Pos,
    int Len,
    string[]? Args);

internal sealed record OracleFile(
    string File,
    string Path,
    int ScriptKind,
    bool IsDeclaration,
    bool IsLib);

internal sealed record OracleResolution(
    string File,
    string Name,
    int Mode,
    string ResolvedFile,
    string ResolvedPath,
    string Extension,
    bool External,
    string PackageId);

internal sealed record OracleProjectReference(
    string Config,
    bool Present);

internal sealed record OracleProjectReferenceTraversal(
    string Path,
    string Config,
    bool Present,
    string Parent,
    int Index);

internal sealed record OracleSnapshot(
    string Id,
    string Error,
    OracleDiagnostic[] ConfigDiagnostics,
    OracleFile[] Files,
    OracleResolution[] Resolutions,
    OracleDiagnostic[] ProgramDiagnostics,
    OracleProjectReference[] ResolvedProjectReferences,
    OracleProjectReferenceTraversal[] ProjectReferenceTraversal);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    Dictionary<string, string> Files,
    bool UseSourceOfProjectReference = false);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static int _checks;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            (string upstreamInternal, string oracleSource) = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
            VerifyUpstreamFiles(upstreamInternal, upstreamRoot);

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-programgraph-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleSnapshot>(cases.Length);
                var goRequests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    var fixtureFiles = new Dictionary<string, string>(
                        item.Files,
                        StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                    };
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        fixtureFiles);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        fixtureContainer.Replace('\\', '/'),
                        item.UseSourceOfProjectReference);
                    csharpSnapshots.Add(RunCSharp(request));
                    goRequests.Add(request);
                }

                List<OracleSnapshot> goSnapshots = await RunGoOracleAsync(
                    upstreamRoot,
                    oracleSource,
                    temporaryDirectory,
                    goRequests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                RunDirectChecks(temporaryDirectory);

                Console.WriteLine(
                    $"PASS program graph: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases and " +
                    $"{_checks.ToString(CultureInfo.InvariantCulture)} direct semantic checks.");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
        catch (Exception exception)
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "programgraph")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static (string UpstreamInternal, string OracleSource) ParseArguments(
        string repositoryRoot,
        string[] args)
    {
        string? requestedUpstream = null;
        string? requestedOracle = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length && requestedUpstream is null:
                    requestedUpstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length && requestedOracle is null:
                    requestedOracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown or incomplete argument '{args[index]}'. Usage: ProgramGraphVerifier " +
                        "[--upstream <tsc/internal>] [--oracle <main.go>]");
            }
        }

        string upstream = requestedUpstream ?? Path.Combine(
            Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot,
            "upstream",
            "tsc",
            "internal");
        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "fileloader.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory was not found: {upstream}");
        }

        string oracleSource = requestedOracle ?? Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "programgraph",
            "oracle",
            "main.go");
        oracleSource = Path.GetFullPath(oracleSource);
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("Go oracle source was not found.", oracleSource);
        }

        return (upstream, oracleSource);
    }

    private static void VerifyUpstreamFiles(string upstreamInternal, string upstreamRoot)
    {
        string[] required =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamRoot, "go.sum"),
            Path.Combine(upstreamInternal, "compiler", "fileloader.go"),
            Path.Combine(upstreamInternal, "compiler", "filesparser.go"),
            Path.Combine(upstreamInternal, "compiler", "program.go"),
            Path.Combine(upstreamInternal, "compiler", "projectreferenceparser.go"),
            Path.Combine(upstreamInternal, "compiler", "projectreferencefilemapper.go"),
            Path.Combine(upstreamInternal, "compiler", "projectreferencedtsfakinghost.go"),
            Path.Combine(upstreamInternal, "bundled", "embed.go"),
            Path.Combine(upstreamInternal, "bundled", "libs", "lib.es5.d.ts"),
            Path.Combine(upstreamInternal, "tsoptions", "enummaps.go"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required upstream file was not found.", file);
            }
        }
    }

    private static DifferentialCase[] BuildCases()
    {
        return
        [
            new DifferentialCase(
                "diamond",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        """
                        import { a } from "./a";
                        import { b } from "./b";
                        import { a as again } from "./a";
                        export const total = a + b + again;
                        """,
                    ["src/a.ts"] =
                        "import { shared } from \"./shared\";\nexport const a = shared + 1;\n",
                    ["src/b.ts"] =
                        "import { shared } from \"./shared\";\nexport const b = shared + 2;\n",
                    ["src/shared.ts"] = "export const shared = 1;\n",
                }),
            new DifferentialCase(
                "cycle",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/a.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/a.ts"] =
                        "import { b } from \"./b\";\nexport const a = b + 1;\n",
                    ["src/b.ts"] =
                        "import { c } from \"./c\";\nexport const b = c + 1;\n",
                    ["src/c.ts"] =
                        "import { a } from \"./a\";\nimport { b } from \"./b\";\nexport const c = a + b;\n",
                }),
            new DifferentialCase(
                "no-resolve",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "noResolve": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "import { a } from \"./a\";\nexport const x = a;\n",
                    ["src/a.ts"] = "export const a = 1;\n",
                }),
            new DifferentialCase(
                "paths-dedup",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022",
                    "baseUrl": ".",
                    "paths": { "@lib/*": ["src/lib/*"] }
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { value as one } from \"@lib/value\";\n" +
                        "import { value as two } from \"./lib/value\";\n" +
                        "export const total = one + two;\n",
                    ["src/lib/value.ts"] = "export const value = 1;\n",
                }),
            new DifferentialCase(
                "package-dedup",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { value } from \"pkg\";\n" +
                        "import { consumer } from \"./vendor/consumer\";\n" +
                        "export const total = value + consumer;\n",
                    ["src/vendor/consumer.ts"] =
                        "import { value } from \"pkg\";\nexport const consumer = value;\n",
                    ["node_modules/pkg/package.json"] =
                        "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                    ["node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
                    ["src/vendor/node_modules/pkg/package.json"] =
                        "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                    ["src/vendor/node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
                }),
            new DifferentialCase(
                "package-dedup-disabled",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "deduplicatePackages": false,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { value } from \"pkg\";\n" +
                        "import { consumer } from \"./vendor/consumer\";\n" +
                        "export const total = value + consumer;\n",
                    ["src/vendor/consumer.ts"] =
                        "import { value } from \"pkg\";\nexport const consumer = value;\n",
                    ["node_modules/pkg/package.json"] =
                        "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                    ["node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
                    ["src/vendor/node_modules/pkg/package.json"] =
                        "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                    ["src/vendor/node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
                }),
            new DifferentialCase(
                "triple-slash-bundled",
                """
                {
                  "compilerOptions": {
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022",
                    "lib": ["es2023.collection"]
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "/// <reference path=\"./globals.d.ts\" />\n" +
                        "/// <reference types=\"demo-types\" />\n" +
                        "/// <reference lib=\"decorators\" />\n" +
                        "import { value } from \"./value\";\n" +
                        "export const total = value + GLOBAL_X;\n",
                    ["src/globals.d.ts"] = "declare const GLOBAL_X: number;\n",
                    ["src/value.ts"] = "export const value = 1;\n",
                    ["node_modules/@types/demo-types/package.json"] =
                        "{\"name\":\"@types/demo-types\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n",
                    ["node_modules/@types/demo-types/index.d.ts"] = "export {};\n",
                }),
            new DifferentialCase(
                "default-es2022-lib",
                """
                {
                  "compilerOptions": {
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                }),
            new DifferentialCase(
                "json-module",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "resolveJsonModule": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import data from \"./data.json\";\nexport const x = data.value;\n",
                    ["src/data.json"] = "{\"value\":1}\n",
                }),
            new DifferentialCase(
                "auto-types",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "types": ["*"],
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const x = 1;\n",
                    ["node_modules/@types/alpha/package.json"] =
                        "{\"name\":\"@types/alpha\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n",
                    ["node_modules/@types/alpha/index.d.ts"] = "declare const alpha: number;\n",
                }),
            new DifferentialCase(
                "js-require",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "allowJs": true,
                    "module": "commonjs",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.js"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.js"] =
                        "const a = require(\"./a\");\nmodule.exports = a;\n",
                    ["src/a.js"] = "module.exports = 1;\n",
                }),
            new DifferentialCase(
                "tsx-jsx-runtime",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "jsx": "react-jsx",
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.tsx"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.tsx"] = "export const view = <div />;\n",
                    ["node_modules/react/package.json"] =
                        "{\"name\":\"react\",\"version\":\"18.0.0\"}\n",
                    ["node_modules/react/jsx-runtime.d.ts"] = "export const jsx: unknown;\n",
                }),
            new DifferentialCase(
                "import-helpers",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "importHelpers": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                    ["node_modules/tslib/package.json"] =
                        "{\"name\":\"tslib\",\"version\":\"2.6.2\",\"types\":\"index.d.ts\"}\n",
                    ["node_modules/tslib/index.d.ts"] = "export {};\n",
                }),
            new DifferentialCase(
                "ambient-module",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "declare module \"ambient-only\" { export const value: number; }\n" +
                        "import { value } from \"ambient-only\";\n" +
                        "export const result = value;\n",
                }),
            new DifferentialCase(
                "type-space-and-ambient-relative",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { value } from \"./ambient\";\n" +
                        "export async function load() { return import(\"./first\"); }\n" +
                        "export type Value = typeof import(\"./value\").value;\n" +
                        "export const result = value;\n",
                    ["src/ambient.ts"] =
                        "declare module \"outer\" {\n" +
                        "  import { hidden } from \"./hidden\";\n" +
                        "}\n",
                    ["src/first.ts"] = "export const first = 1;\n",
                    ["src/value.ts"] = "export const value = 1;\n",
                    ["src/hidden.ts"] = "export const hidden = 1;\n",
                }),
            new DifferentialCase(
                "project-references-multiple",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "composite": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022",
                    "baseUrl": ".",
                    "paths": {
                      "@lib": ["lib/dist/index.d.ts"],
                      "@util": ["util/dist/index.d.ts"]
                    }
                  },
                  "files": ["src/main.ts"],
                  "references": [
                    { "path": "./lib" },
                    { "path": "./util" },
                    { "path": "./lib" }
                  ]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { lib } from \"@lib\";\n" +
                        "import { util } from \"@util\";\n" +
                        "export const total = lib + util;\n",
                    ["lib/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                        "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"src/index.ts\"]}",
                    ["lib/src/index.ts"] = "export const lib = 1;\n",
                    ["lib/dist/index.d.ts"] = "export declare const lib: number;\n",
                    ["util/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                        "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"src/index.ts\"],\"references\":[{\"path\":\"../lib\"}]}",
                    ["util/src/index.ts"] = "export const util = 2;\n",
                    ["util/dist/index.d.ts"] = "export declare const util: number;\n",
                }),
            new DifferentialCase(
                "project-references-source",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "composite": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022",
                    "baseUrl": ".",
                    "paths": {
                      "@lib": ["lib/dist/index.d.ts"],
                      "@util": ["util/dist/index.d.ts"]
                    }
                  },
                  "files": ["src/main.ts"],
                  "references": [
                    { "path": "./lib" },
                    { "path": "./util" },
                    { "path": "./lib" }
                  ]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { lib } from \"@lib\";\n" +
                        "import { util } from \"@util\";\n" +
                        "export const total = lib + util;\n",
                    ["lib/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                        "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"src/index.ts\"]}",
                    ["lib/src/index.ts"] = "export const lib = 1;\n",
                    ["lib/dist/index.d.ts"] = "export declare const lib: number;\n",
                    ["util/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                        "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"src/index.ts\"],\"references\":[{\"path\":\"../lib\"}]}",
                    ["util/src/index.ts"] = "export const util = 2;\n",
                    ["util/dist/index.d.ts"] = "export declare const util: number;\n",
                },
                UseSourceOfProjectReference: true),
            new DifferentialCase(
                "project-reference-source-faking",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "composite": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022",
                    "baseUrl": ".",
                    "paths": { "@lib": ["lib/dist/index.d.ts"] }
                  },
                  "files": ["src/main.ts"],
                  "references": [{ "path": "./lib" }]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] =
                        "import { lib } from \"@lib\";\nexport const value = lib;\n",
                    ["lib/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                        "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"src/index.ts\"]}",
                    ["lib/src/index.ts"] = "export const lib = 1;\n",
                },
                UseSourceOfProjectReference: true),
            new DifferentialCase(
                "project-reference-missing",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"],
                  "references": [{ "path": "./missing" }]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                }),
            new DifferentialCase(
                "project-reference-invalid-child",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"],
                  "references": [{ "path": "./bad" }]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                    ["bad/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"noEmit\":true," +
                        "\"module\":\"esnext\",\"target\":\"es2022\"},\"files\":[\"index.ts\"]}",
                    ["bad/index.ts"] = "export const bad = 1;\n",
                }),
            new DifferentialCase(
                "project-reference-cycle",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "composite": true,
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"],
                  "references": [{ "path": "./a" }]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                    ["a/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"module\":\"esnext\",\"target\":\"es2022\"},\"files\":[\"index.ts\"]," +
                        "\"references\":[{\"path\":\"../b\"}]}",
                    ["a/index.ts"] = "export const a = 1;\n",
                    ["b/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"module\":\"esnext\",\"target\":\"es2022\"},\"files\":[\"index.ts\"]," +
                        "\"references\":[{\"path\":\"../a\"}]}",
                    ["b/index.ts"] = "export const b = 1;\n",
                }),
            new DifferentialCase(
                "project-reference-build-info-collision",
                """
                {
                  "compilerOptions": {
                    "noLib": true,
                    "composite": true,
                    "tsBuildInfoFile": "./lib/tsconfig.tsbuildinfo",
                    "module": "esnext",
                    "moduleResolution": "bundler",
                    "target": "es2022"
                  },
                  "files": ["src/main.ts"],
                  "references": [{ "path": "./lib" }]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const value = 1;\n",
                    ["lib/tsconfig.json"] =
                        "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                        "\"declaration\":true,\"outDir\":\".\",\"module\":\"esnext\"," +
                        "\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                        "\"files\":[\"index.ts\"]}",
                    ["lib/index.ts"] = "export const lib = 1;\n",
                }),
            new DifferentialCase(
                "config-diagnostic",
                """
                {
                  "compilerOptions": { "strict": "yes", "noLib": true },
                  "files": ["src/main.ts"]
                }
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["src/main.ts"] = "export const x = 1;\n",
                }),
        ];
    }

    private static OracleSnapshot RunCSharp(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadWithProjectReferencesFromConfigFile(
            configFileName,
            OsVfs.FS(),
            request.UseSourceOfProjectReference);

        var files = new OracleFile[graph.Files.Length];
        for (int index = 0; index < graph.Files.Length; index++)
        {
            ProgramGraphNode node = graph.Files[index];
            files[index] = new OracleFile(
                Normalize(node.FileName.AsString(), request.NormalizeRoot),
                Normalize(node.PathKey.AsString(), request.NormalizeRoot),
                (int)node.SourceFile.ScriptKind,
                node.SourceFile.IsDeclarationFile,
                node.IsLibFile);
        }

        var resolutions = new List<OracleResolution>();
        foreach (KeyValuePair<PathKey, ModeAwareCache<ResolvedModule>> fileResolution in
                 graph.ResolvedModules.OrderBy(static entry => entry.Key.Value, StringComparer.Ordinal))
        {
            foreach (KeyValuePair<ModeAwareCacheKey, ResolvedModule> entry in fileResolution.Value
                         .OrderBy(static item => item.Key.Name, StringComparer.Ordinal)
                         .ThenBy(static item => (int)item.Key.Mode))
            {
                ResolvedModule resolved = entry.Value;
                bool isResolved = resolved.IsResolved();
                resolutions.Add(new OracleResolution(
                    Normalize(fileResolution.Key.AsString(), request.NormalizeRoot),
                    entry.Key.Name,
                    (int)entry.Key.Mode,
                    isResolved ? Normalize(resolved.ResolvedFileName.AsString(), request.NormalizeRoot) : string.Empty,
                    isResolved ? Normalize(resolved.ResolvedPath.AsString(), request.NormalizeRoot) : string.Empty,
                    isResolved ? resolved.Extension : string.Empty,
                    isResolved && resolved.IsExternalLibraryImport,
                    resolved.PackageId.ToString()));
            }
        }

        var resolvedProjectReferences = new List<OracleProjectReference>();
        var projectReferenceTraversal = new List<OracleProjectReferenceTraversal>();
        if (graph.ProjectReferenceMapper is { } mapper)
        {
            foreach (ParsedProjectCommandLine? reference in mapper.GetResolvedProjectReferences())
            {
                resolvedProjectReferences.Add(new OracleProjectReference(
                    reference is null
                        ? string.Empty
                        : Normalize(reference.ConfigName().AsString(), request.NormalizeRoot),
                    reference is not null));
            }

            mapper.RangeResolvedProjectReference((path, config, parent, index) =>
            {
                projectReferenceTraversal.Add(new OracleProjectReferenceTraversal(
                    Normalize(path.AsString(), request.NormalizeRoot),
                    config is null
                        ? string.Empty
                        : Normalize(config.ConfigName().AsString(), request.NormalizeRoot),
                    config is not null,
                    Normalize(parent.ConfigName().AsString(), request.NormalizeRoot),
                    index));
                return true;
            });
        }

        return new OracleSnapshot(
            request.Id,
            string.Empty,
            ToDiagnostics(graph.ConfigFileParsingDiagnostics, request.NormalizeRoot),
            files,
            resolutions.ToArray(),
            ToDiagnostics(graph.ProjectReferenceDiagnostics, request.NormalizeRoot),
            resolvedProjectReferences.ToArray(),
            projectReferenceTraversal.ToArray());
    }

    private static OracleDiagnostic[] ToDiagnostics(
        Diagnostic[] diagnostics,
        string normalizeRoot)
    {
        var result = new OracleDiagnostic[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            string file = diagnostic.File() is null
                ? string.Empty
                : Normalize(diagnostic.File()!.FileName.AsString(), normalizeRoot);
            string[]? args = diagnostic.MessageArgs()?
                .Select(argument => Normalize(argument, normalizeRoot))
                .ToArray();
            result[index] = new OracleDiagnostic(
                file,
                diagnostic.Code(),
                diagnostic.Pos(),
                diagnostic.Len(),
                args);
        }

        return result;
    }

    private static string Normalize(string value, string normalizeRoot)
    {
        value = value.Replace('\\', '/');
        string root = normalizeRoot.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        int index;
        while ((index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }

        return value;
    }

    private static string CreateFixture(
        string root,
        Dictionary<string, string> files)
    {
        Directory.CreateDirectory(root);
        foreach (KeyValuePair<string, string> file in files)
        {
            string path = Path.Combine(
                root,
                file.Key.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, file.Value, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return root;
    }

    private static async Task<List<OracleSnapshot>> RunGoOracleAsync(
        string upstreamRoot,
        string oracleSource,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string moduleDirectory = Path.Combine(temporaryDirectory, "oracle");
        Directory.CreateDirectory(moduleDirectory);
        File.Copy(oracleSource, Path.Combine(moduleDirectory, "main.go"));
        string upstreamPath = upstreamRoot.Replace('\\', '/');
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/programgraphverifier\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            "replace github.com/microsoft/TypeScript/tsc => " +
            JsonSerializer.Serialize(upstreamPath) + "\n";
        await File.WriteAllTextAsync(
            Path.Combine(moduleDirectory, "go.mod"),
            goMod,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string goSum = Path.Combine(upstreamRoot, "go.sum");
        if (File.Exists(goSum))
        {
            File.Copy(goSum, Path.Combine(moduleDirectory, "go.sum"));
        }

        string goExecutable = ResolveGo1274Executable();
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = moduleDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go program-graph oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(requests, JsonOptions));
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go program-graph oracle failed with exit code " +
                $"{process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return JsonSerializer.Deserialize<List<OracleSnapshot>>(stdout, JsonOptions)
            ?? throw new InvalidOperationException("Go program-graph oracle returned no snapshots.");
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

    private static void CompareSnapshots(
        IReadOnlyList<OracleSnapshot> csharpSnapshots,
        IReadOnlyList<OracleSnapshot> goSnapshots)
    {
        if (csharpSnapshots.Count != goSnapshots.Count)
        {
            throw new InvalidOperationException(
                $"Snapshot count mismatch: C# {csharpSnapshots.Count}, Go {goSnapshots.Count}.");
        }

        for (int index = 0; index < csharpSnapshots.Count; index++)
        {
            string csharp = JsonSerializer.Serialize(csharpSnapshots[index], JsonOptions);
            string go = JsonSerializer.Serialize(goSnapshots[index], JsonOptions);
            if (!string.Equals(csharp, go, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Differential mismatch for '{csharpSnapshots[index].Id}'.\nC#: {csharp}\nGo: {go}");
            }
        }

        _checks += goSnapshots.Count;
    }

    private static void RunDirectChecks(string temporaryDirectory)
    {
        CheckBundledFileSystem();
        CheckCycleGraph(temporaryDirectory);
        CheckDiamondPathDedup(temporaryDirectory);
        CheckPackageDedup(temporaryDirectory);
        CheckBundledLibraries(temporaryDirectory);
        CheckNoResolveAndConfigDiagnostics(temporaryDirectory);
        CheckProjectReferenceGraphRedirection(temporaryDirectory);
        CheckUnsupportedStages(temporaryDirectory);
    }

    private static void CheckBundledFileSystem()
    {
        FS wrapped = GraphFileSystem.Wrap(OsVfs.FS());
        RootedFilePath path = TsPathUtil.RootedFilePathFromNormalized("bundled:///libs/lib.es5.d.ts");
        Check(wrapped.FileExists(path), "bundled wrapper must expose lib.es5.d.ts");
        Check(wrapped.ReadFile(path, out string text) && text.Contains("interface Array", StringComparison.Ordinal),
            "bundled wrapper must read embedded text");
        Check(wrapped.GetAccessibleEntries(
            TsPathUtil.RootedDirectoryPathFromNormalized("bundled:///libs")).Files is { Length: 116 },
            "bundled wrapper must expose all 116 library files");
        ExpectNotSupported(
            () => wrapped.WriteFile(
                TsPathUtil.RootedFilePathFromNormalized("bundled:///libs/new.d.ts"),
                "export {};"),
            "bundled wrapper must reject writes");
    }

    private static void CheckCycleGraph(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-cycle"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"module\":\"esnext\",\"target\":\"es2022\"}," +
                    "\"files\":[\"src/a.ts\"]}",
                ["src/a.ts"] = "import { b } from \"./b\";\nexport const a = b;\n",
                ["src/b.ts"] = "import { c } from \"./c\";\nexport const b = c;\n",
                ["src/c.ts"] = "import { a } from \"./a\";\nimport { b } from \"./b\";\nexport const c = a + b;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        Equal("<ROOT>/src/c.ts|<ROOT>/src/b.ts|<ROOT>/src/a.ts",
            NodeNames(graph.Files, root), "cycle traversal must use upstream postorder");
        Equal(NodeNames(graph.Files, root),
            NodeNames(graph.DependencyOrder, root), "cycle dependency order must preserve component file order");
        Check(graph.HasCycles, "cycle graph must report a cycle");
        Equal(1, graph.Cycles.Length, "one strongly connected cycle component");
        Equal(3, graph.Cycles[0].Nodes.Length, "cycle must contain three nodes");
        Equal(4, graph.Cycles[0].Edges.Length, "all four intra-component edges belong to the cycle");
        ProgramGraphNode c = graph.Files[0];
        ProgramGraphNode b = graph.Files[1];
        ProgramGraphNode a = graph.Files[2];
        Equal(4, c.Edges.Length + b.Edges.Length + a.Edges.Length, "cycle edges must be retained in order");
        Check(c.Edges.All(static edge => edge.IsCycle), "c references stay inside the cycle");
        Check(ReferenceEquals(c.Edges[0].Target, a) && ReferenceEquals(c.Edges[1].Target, b),
            "duplicate cycle references must target canonical nodes");
        Check(ReferenceEquals(graph.GetSourceFile(b.FileName), b.SourceFile),
            "path lookup must preserve source file identity");
    }

    private static void CheckDiamondPathDedup(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-diamond"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"module\":\"esnext\",\"target\":\"es2022\"}," +
                    "\"files\":[\"src/main.ts\"]}",
                ["src/main.ts"] =
                    "import { shared as one } from \"./lib/../shared\";\n" +
                    "import { shared as two } from \"./shared\";\n" +
                    "import { other } from \"./other\";\n" +
                    "export const total = one + two + other;\n",
                ["src/other.ts"] =
                    "import { shared } from \"./shared\";\nexport const other = shared;\n",
                ["src/shared.ts"] = "export const shared = 1;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        Equal("<ROOT>/src/shared.ts|<ROOT>/src/other.ts|<ROOT>/src/main.ts",
            NodeNames(graph.Files, root), "diamond dependencies must precede importers");
        Equal(NodeNames(graph.Files, root),
            NodeNames(graph.DependencyOrder, root), "acyclic dependency order must match upstream postorder");
        Check(!graph.HasCycles, "diamond graph must be acyclic");
        ProgramGraphNode main = graph.Files[2];
        Equal(3, main.Edges.Length, "all main imports remain edges");
        Check(ReferenceEquals(main.Edges[0].Target, main.Edges[1].Target),
            "normalized and direct paths must resolve to one node");
        Equal("<ROOT>/src/shared.ts",
            Normalize(main.Edges[0].Target!.FileName.AsString(), root),
            "resolved edge target must keep the canonical normalized path");
        Equal(3, graph.FilesByPath.Count, "duplicate paths must not create extra path entries");
    }

    private static void CheckPackageDedup(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-package"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"module\":\"esnext\",\"target\":\"es2022\"}," +
                    "\"files\":[\"src/main.ts\"]}",
                ["src/main.ts"] =
                    "import { value } from \"pkg\";\n" +
                    "import { consumer } from \"./vendor/consumer\";\n" +
                    "export const total = value + consumer;\n",
                ["src/vendor/consumer.ts"] =
                    "import { value } from \"pkg\";\nexport const consumer = value;\n",
                ["node_modules/pkg/package.json"] =
                    "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                ["node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
                ["src/vendor/node_modules/pkg/package.json"] =
                    "{\"name\":\"pkg\",\"version\":\"1.2.3\",\"types\":\"index.d.ts\"}\n",
                ["src/vendor/node_modules/pkg/index.d.ts"] = "export declare const value: number;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        Equal(3, graph.Files.Length, "same package name and version must collapse to one node");
        Equal("<ROOT>/node_modules/pkg/index.d.ts|<ROOT>/src/vendor/consumer.ts|<ROOT>/src/main.ts",
            NodeNames(graph.Files, root), "first package location must win");
        RootedFilePath vendorPackage = TsPathUtil.RootedDirectoryPathFromAbsolute(root)
            .ResolveFile("src/vendor/node_modules/pkg/index.d.ts");
        ProgramGraphNode canonical = graph.Files[0];
        ProgramGraphNode? alias = graph.GetNode(vendorPackage);
        Check(ReferenceEquals(alias, canonical), "redirect alias must point to canonical package node");
        Check(graph.RedirectTargets.TryGetValue(canonical.PathKey, out RootedFilePath[]? targets) &&
            targets.Length == 1 &&
            targets[0] == vendorPackage,
            "redirect targets must preserve the discarded package spelling");
    }

    private static void CheckBundledLibraries(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-bundled"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"target\":\"es2022\",\"lib\":[\"es2023.collection\"]}," +
                    "\"files\":[\"main.ts\"]}",
                ["main.ts"] = "export const value = 1;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        Equal("bundled:///libs", graph.DefaultLibraryPath.AsString(), "default library path must be bundled");
        Equal(2, graph.Files.Length, "explicit bundled library plus root file");
        ProgramGraphNode lib = graph.Files[0];
        Equal("bundled:///libs/lib.es2023.collection.d.ts", lib.FileName.AsString(), "bundled lib path");
        Check(lib.IsLibFile && !lib.IsDefaultLib, "explicit lib classification");
        Equal(0, lib.LibIndex, "explicit lib index");
        Check(lib.SourceFile.Text.Contains("WeakKeyTypes", StringComparison.Ordinal),
            "bundled source must come from the embedded resource");
        Check(ReferenceEquals(graph.LibraryRootEdges[0].Target, lib),
            "library root edge must link to the parsed bundled node");
    }

    private static void CheckNoResolveAndConfigDiagnostics(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-no-resolve"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"noResolve\":true,\"strict\":\"yes\"," +
                    "\"module\":\"esnext\",\"target\":\"es2022\"},\"files\":[\"main.ts\"]}",
                ["main.ts"] = "import { a } from \"./a\";\nexport const x = a;\n",
                ["a.ts"] = "export const a = 1;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        Equal("<ROOT>/main.ts", NodeNames(graph.Files, root), "noResolve must retain only the root file");
        Check(graph.ConfigFileParsingDiagnostics.Any(static diagnostic => diagnostic.Code() == 5024),
            "graph must preserve config option diagnostics");
        PathKey mainPath = graph.Files[0].PathKey;
        Check(graph.ResolvedModules.TryGetValue(mainPath, out ModeAwareCache<ResolvedModule>? resolutions) &&
            resolutions.TryGetValue(
                new ModeAwareCacheKey("./a", ModuleKind.ESNext),
                out ResolvedModule? resolved) &&
            resolved.IsResolved(),
            "noResolve must still record the module resolution result");
        Check(graph.Files[0].Edges[0].Target is null && graph.Files[0].Edges[0].ExcludedByOptions,
            "noResolve edge must resolve but stay outside the graph");
    }

    private static void CheckUnsupportedStages(string temporaryDirectory)
    {
        string projectReferencesRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-project-ref"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true},\"files\":[\"main.ts\"]," +
                    "\"references\":[{\"path\":\"./ref\"}]}",
                ["main.ts"] = "export const x = 1;\n",
            });
        ExpectNotSupportedMessage(
            () => LoadGraph(projectReferencesRoot),
            "Project reference loading is not implemented in ProgramGraph.",
            "default graph entry must preserve the project-reference error text");

        string libReplacementRoot = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-lib-replacement"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"libReplacement\":true}," +
                    "\"files\":[\"main.ts\"]}",
                ["main.ts"] = "export const x = 1;\n",
            });
        ExpectNotSupported(
            () => LoadGraph(libReplacementRoot),
            "libReplacement must fail explicitly in the graph stage");

        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-checker"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true},\"files\":[\"main.ts\"]}",
                ["main.ts"] = "export const x = 1;\n",
            });
        ProgramGraph graph = LoadGraph(root);
        ExpectNotSupported(
            graph.RequireTypeChecker,
            "checker requests must fail explicitly after source loading");
    }

    private static void CheckProjectReferenceGraphRedirection(string temporaryDirectory)
    {
        string root = CreateFixture(
            Path.Combine(temporaryDirectory, "direct-project-ref-source"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                    "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"," +
                    "\"baseUrl\":\".\",\"paths\":{\"@lib\":[\"lib/dist/index.d.ts\"]}}," +
                    "\"files\":[\"src/main.ts\"],\"references\":[{\"path\":\"./lib\"}]}",
                ["src/main.ts"] =
                    "import { lib } from \"@lib\";\nexport const value = lib;\n",
                ["lib/tsconfig.json"] =
                    "{\"compilerOptions\":{\"noLib\":true,\"composite\":true," +
                    "\"declaration\":true,\"outDir\":\"dist\",\"rootDir\":\"src\"," +
                    "\"module\":\"esnext\",\"moduleResolution\":\"bundler\",\"target\":\"es2022\"}," +
                    "\"files\":[\"src/index.ts\"]}",
                ["lib/src/index.ts"] = "export const lib = 1;\n",
            });
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadWithProjectReferencesFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS(),
            useSourceOfProjectReference: true);
        Equal("<ROOT>/lib/src/index.ts|<ROOT>/src/main.ts",
            NodeNames(graph.Files, root),
            "source-of-project-reference redirection must include the referenced source");
        Check(graph.ProjectReferenceMapper is not null &&
            graph.ProjectReferenceMapper.GetResolvedProjectReferences() is
                [ParsedProjectCommandLine reference] &&
            reference.ConfigName() == rootDirectory.ResolveFile("lib/tsconfig.json"),
            "explicit entry must expose the resolved referenced project config");
        Equal(0, graph.ProjectReferenceDiagnostics.Length,
            "valid referenced project must not emit validation diagnostics");
        ProgramGraphNode libNode = graph.Files[0];
        ProgramGraphNode mainNode = graph.Files[1];
        Check(ReferenceEquals(mainNode.Edges[0].Target, libNode),
            "redirected import edge must link to the referenced source node");
        Check(ReferenceEquals(graph.RootEdges[0].Target, mainNode),
            "root edge must link to the root source node");
    }

    private static ProgramGraph LoadGraph(string root)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(root);
        return ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
    }

    private static string NodeNames(IEnumerable<ProgramGraphNode> nodes, string root)
    {
        return string.Join(
            '|',
            nodes.Select(node => Normalize(node.FileName.AsString(), root)));
    }

    private static void ExpectNotSupported(Action action, string message)
    {
        try
        {
            action();
        }
        catch (NotSupportedException)
        {
            _checks++;
            return;
        }

        throw new InvalidOperationException("Direct check failed: " + message);
    }

    private static void ExpectNotSupportedMessage(
        Action action,
        string expectedMessage,
        string message)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            Equal(expectedMessage, exception.Message, message);
            return;
        }

        throw new InvalidOperationException("Direct check failed: " + message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Direct check failed: " + message);
        }

        _checks++;
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                $"Direct check failed: {message}. Expected '{expected}', got '{actual}'.");
        }

        _checks++;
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
