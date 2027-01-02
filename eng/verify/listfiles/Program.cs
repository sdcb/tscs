// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/cmd/tsc/main.go,
// .reference/TypeScript/tsc/internal/execute/tsc.go, and
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
// Apache-2.0 modifications: process-level differential verification of the
// fresh Go tsc binary against the real tscs CLI and public project facade.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Public.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;

namespace TypeScriptCS.ListFiles.Verify;

internal sealed record CliResult(int ExitCode, string StandardOutput, string StandardError);

internal static class Program
{
    private const string Usage =
        "Usage: ListFilesVerifier [--cli <path>] [--repo <repository-root>] [--upstream <tsc/internal>]";
    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GoBuildTimeout = TimeSpan.FromSeconds(60);
    private static int _differentialCases;
    private static int _directChecks;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliPath, string? repositoryRoot, string? upstreamInternal) =
                ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repository = repositoryRoot is null
                ? FindRepositoryRoot()
                : ValidateDirectory(repositoryRoot, "repository root");
            string upstream = upstreamInternal is null
                ? FindDefaultUpstream(repository)
                : ValidateDirectory(upstreamInternal, "upstream internal directory");
            ValidateUpstream(upstream);

            CliProcess tscs = CreateTscsRunner(repository, cliPath);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-listfiles-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string goTscPath = Path.Combine(
                    temporaryDirectory,
                    OperatingSystem.IsWindows() ? "upstream-tsc.exe" : "upstream-tsc");
                await BuildGoCliAsync(upstream, goTscPath);
                CliProcess goTsc = new(goTscPath, []);

                await VerifyHelpAndFailClosedAsync(tscs, temporaryDirectory);
                await VerifyDifferentialCasesAsync(goTsc, tscs, temporaryDirectory);
                VerifyPublicFacade(temporaryDirectory);

                Console.WriteLine(FormattableString.Invariant(
                    $"PASS listfiles: {_differentialCases} Go CLI differential cases, {_directChecks} direct facade checks, fail-closed boundaries, AOT-safe"));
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

    private static async Task VerifyHelpAndFailClosedAsync(
        CliProcess tscs,
        string temporaryDirectory)
    {
        CliResult help = await tscs.RunAsync(temporaryDirectory, ["--help"], CliTimeout);
        Check(help.ExitCode == 0, $"--help exited with {help.ExitCode}: {help.StandardError}");
        Check(help.StandardError.Length == 0, "--help wrote stderr");
        Check(help.StandardOutput.Contains("tscs --listFilesOnly -p <config-file>", StringComparison.Ordinal),
            "--help is missing the listFilesOnly usage line");
        Check(help.StandardOutput.Contains("tscs --listFilesOnly [--project <config-file>]", StringComparison.Ordinal),
            "--help is missing the optional project/cwd-search usage line");
        Check(help.StandardOutput.Contains("  tscs --lsp", StringComparison.Ordinal),
            "--help is missing the stdio LSP usage line");
        Check(help.StandardOutput.Contains("Project file listing:", StringComparison.Ordinal),
            "--help is missing the project file listing section");
        Check(help.StandardOutput.Contains("Without -p/--project, search the current directory and its ancestors", StringComparison.Ordinal),
            "--help is missing the current-directory ancestor search contract");
        Check(help.StandardOutput.Contains("Option names are case-insensitive.", StringComparison.Ordinal),
            "--help is missing the case-insensitive option contract");
        Check(help.StandardOutput.Contains("does not type-check or emit", StringComparison.Ordinal),
            "--help must describe the source-loading-only boundary");
        Check(help.StandardOutput.Contains("  5  --listFilesOnly source-loading feature is not supported", StringComparison.Ordinal),
            "--help is missing the unsupported source-stage exit code");

        string[][] invalidInvocations =
        [
            ["--listFilesOnly", "-p"],
            ["--listFilesOnly", "--project"],
            ["--listFilesOnly", "-p", "tsconfig.json", "--watch"],
        ];
        foreach (string[] invocation in invalidInvocations)
        {
            CliResult result = await tscs.RunAsync(temporaryDirectory, invocation, CliTimeout);
            Check(result.ExitCode == 2,
                $"invalid invocation '{string.Join(' ', invocation)}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0,
                $"invalid invocation '{string.Join(' ', invocation)}' wrote stdout");
            Check(result.StandardError.Contains("--listFilesOnly requires exactly one project configuration", StringComparison.Ordinal),
                $"invalid invocation '{string.Join(' ', invocation)}' missed its usage diagnostic");
        }

        string projectRefRoot = WriteFixture(
            Path.Combine(temporaryDirectory, "unsupported", "project-reference"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "files": ["a.ts"],
                      "references": [{ "path": "./child" }]
                    }
                    """,
                ["a.ts"] = "export const a = 1;\n",
                ["child/tsconfig.json"] = "{ \"compilerOptions\": { \"composite\": true }, \"files\": [\"index.ts\"] }",
                ["child/index.ts"] = "export const child = 1;\n",
            });
        CliResult projectReference = await tscs.RunAsync(
            projectRefRoot,
            ["--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(projectReference.ExitCode == 5,
            $"project-reference config exited with {projectReference.ExitCode}");
        Check(projectReference.StandardOutput.Length == 0,
            "project-reference failure wrote a partial file list");
        Check(projectReference.StandardError.Contains("Project reference loading is not implemented in ProgramGraph", StringComparison.Ordinal),
            "project-reference failure missed the graph-stage reason");
        Check(projectReference.StandardError.Contains("fail closed", StringComparison.Ordinal),
            "project-reference failure did not state the fail-closed boundary");

        string libReplacementRoot = WriteFixture(
            Path.Combine(temporaryDirectory, "unsupported", "lib-replacement"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "noLib": true, "libReplacement": true },
                      "files": ["a.ts"]
                    }
                    """,
                ["a.ts"] = "export const a = 1;\n",
            });
        CliResult libReplacement = await tscs.RunAsync(
            libReplacementRoot,
            ["--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(libReplacement.ExitCode == 5,
            $"libReplacement config exited with {libReplacement.ExitCode}");
        Check(libReplacement.StandardOutput.Length == 0,
            "libReplacement failure wrote a partial file list");
        Check(libReplacement.StandardError.Contains("libReplacement resolution is not implemented in ProgramGraph", StringComparison.Ordinal),
            "libReplacement failure missed the graph-stage reason");

        string reversedRoot = WriteFixture(
            Path.Combine(temporaryDirectory, "reversed-order"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            });
        CliResult reversed = await tscs.RunAsync(
            reversedRoot,
            ["-p", "tsconfig.json", "--listFilesOnly"],
            CliTimeout);
        Check(reversed.ExitCode == 0 && reversed.StandardError.Length == 0,
            "reversed -p/--listFilesOnly order did not succeed");
        Check(reversed.StandardOutput.TrimEnd('\n') == Path.Combine(reversedRoot, "a.ts").Replace('\\', '/'),
            "reversed option order wrote an unexpected file list");
    }

    private static async Task VerifyDifferentialCasesAsync(
        CliProcess goTsc,
        CliProcess tscs,
        string temporaryDirectory)
    {
        string caseContainer = Path.Combine(temporaryDirectory, "cases");
        await RunDifferentialCaseAsync(
            "default-libs-and-dependencies",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "target": "es2022", "module": "nodenext" },
                      "files": ["src/main.ts"]
                    }
                    """,
                ["src/main.ts"] = "import { dep } from \"./dep.js\";\nexport const main = dep;\n",
                ["src/dep.ts"] = "import { shared } from \"./shared.js\";\nexport const dep = shared + 1;\n",
                ["src/shared.ts"] = "export const shared = 1;\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                string[] lines = OutputLines(output);
                int shared = Array.FindIndex(lines, line => line.EndsWith("/src/shared.ts", StringComparison.Ordinal));
                int dep = Array.FindIndex(lines, line => line.EndsWith("/src/dep.ts", StringComparison.Ordinal));
                int main = Array.FindIndex(lines, line => line.EndsWith("/src/main.ts", StringComparison.Ordinal));
                Check(lines.Length > 3 && lines[0] == "bundled:///libs/lib.es5.d.ts",
                    "default ES2022 list did not start with the bundled ES5 library");
                Check(lines.Contains("bundled:///libs/lib.es2022.full.d.ts", StringComparer.Ordinal),
                    "default ES2022 list is missing lib.es2022.full.d.ts");
                Check(shared >= 0 && dep > shared && main > dep,
                    "dependencies did not precede their importers in graph order");
            });

        await RunDifferentialCaseAsync(
            "explicit-library",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "target": "es2022", "lib": ["es2023.collection"] },
                      "files": ["main.ts"]
                    }
                    """,
                ["main.ts"] = "import { value } from \"./dep\";\nexport const result = value;\n",
                ["dep.ts"] = "export const value = 1;\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                string[] lines = OutputLines(output);
                Check(lines.Length == 3 && lines[0] == "bundled:///libs/lib.es2023.collection.d.ts",
                    "explicit library list did not contain only the requested bundled library");
                Check(lines[1].EndsWith("/dep.ts", StringComparison.Ordinal) &&
                      lines[2].EndsWith("/main.ts", StringComparison.Ordinal),
                    "explicit-library source order did not place the dependency first");
            });

        await RunDifferentialCaseAsync(
            "config-directory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            },
            ".",
            caseContainer,
            goTsc,
            tscs);

        await RunDifferentialCaseAsync(
            "malformed-config",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "target": "es2022" },
                      "files": ["a.ts"]

                    """,
                ["a.ts"] = "export const a = 1;\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("TS1005", StringComparison.Ordinal),
                    "malformed config did not preserve the TS1005 diagnostic");
                Check(output.Contains(".ts", StringComparison.Ordinal) &&
                      output.Contains("lib.es2022.full.d.ts", StringComparison.Ordinal),
                    "malformed config did not continue to list files after diagnostics");
            });

        await RunDifferentialCaseAsync(
            "invalid-options",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": {
                        "target": "not-a-target",
                        "noSuchOption": true
                      },
                      "files": ["a.ts"]
                    }
                    """,
                ["a.ts"] = "export const a = 1;\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("TS6046", StringComparison.Ordinal) &&
                      output.Contains("TS5023", StringComparison.Ordinal),
                    "invalid option diagnostics were not both reported");
            });

        await RunDifferentialCaseAsync(
            "source-syntax-unicode-column",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "const 名字 = \"🦀\"; export const a: = 1;\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("a.ts(1,34): error TS1110", StringComparison.Ordinal),
                    $"source diagnostic did not use the UTF-16 column: {Quote(output)}");
            });

        await RunDifferentialCaseAsync(
            "missing-root-source",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"missing.ts\"] }",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("error TS6053", StringComparison.Ordinal) &&
                      output.Contains("The file is in the program because:", StringComparison.Ordinal) &&
                      output.Contains("Part of 'files' list in tsconfig.json", StringComparison.Ordinal),
                    "missing root diagnostic lost its explanation chain");
            });

        await RunDifferentialCaseAsync(
            "no-inputs",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "target": "es2022" },
                      "include": ["none/**/*.ts"]
                    }
                    """,
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("error TS18003", StringComparison.Ordinal),
                    "no-inputs error did not report TS18003");
                Check(!output.Contains("bundled:///", StringComparison.Ordinal),
                    "no-inputs error unexpectedly listed libraries");
            });

        await RunDifferentialCaseAsync(
            "missing-config-file",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["keep.txt"] = "probe\n",
            },
            "missing-config.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("error TS5058", StringComparison.Ordinal) &&
                      output.Contains("The specified path does not exist", StringComparison.Ordinal),
                    "missing config did not report TS5058");
            });

        await RunDifferentialCaseAsync(
            "missing-tsconfig-in-directory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["empty/keep.txt"] = "probe\n",
            },
            "empty",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("error TS5081", StringComparison.Ordinal) &&
                      output.Contains("Cannot find a tsconfig.json file at the current directory", StringComparison.Ordinal),
                    "missing tsconfig in directory did not report TS5081");
            });

        await RunDifferentialCaseAsync(
            "unresolved-import-is-not-semantic-error",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = """
                    {
                      "compilerOptions": { "noLib": true, "module": "nodenext", "target": "es2022" },
                      "files": ["a.ts"]
                    }
                    """,
                ["a.ts"] = "import { nope } from \"./does-not-exist.js\";\nexport { nope };\n",
            },
            "tsconfig.json",
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(!output.Contains("error TS", StringComparison.Ordinal),
                    "listFilesOnly performed semantic checking on an unresolved import");
            });

        await RunDifferentialArgumentsCaseAsync(
            "current-directory-search-parent",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"src/nested/main file.ts\"] }",
                ["src/nested/main file.ts"] = "export const main = 1;\n",
                ["src/nested/keep.txt"] = "probe\n",
            },
            "src/nested",
            ["--listFilesOnly"],
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.EndsWith("/src/nested/main file.ts\n", StringComparison.Ordinal),
                    "bare --listFilesOnly did not find tsconfig.json in an ancestor directory");
            });

        await RunDifferentialArgumentsCaseAsync(
            "current-directory-search-nearest",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"root.ts\"] }",
                ["root.ts"] = "export const root = 1;\n",
                ["nested/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"nested.ts\"] }",
                ["nested/nested.ts"] = "export const nested = 1;\n",
                ["nested/deep/keep.txt"] = "probe\n",
            },
            "nested/deep",
            ["--listFilesOnly"],
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.EndsWith("/nested/nested.ts\n", StringComparison.Ordinal) &&
                      !output.Contains("/root.ts", StringComparison.Ordinal),
                    "bare --listFilesOnly did not select the nearest ancestor tsconfig.json");
            });

        await RunDifferentialArgumentsCaseAsync(
            "long-project-file",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            },
            string.Empty,
            ["--listFilesOnly", "--project", "tsconfig.json"],
            caseContainer,
            goTsc,
            tscs);

        await RunDifferentialArgumentsCaseAsync(
            "long-project-directory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["project dir/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"main file.ts\"] }",
                ["project dir/main file.ts"] = "export const main = 1;\n",
            },
            string.Empty,
            ["--listFilesOnly", "--project", "project dir"],
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.EndsWith("/project dir/main file.ts\n", StringComparison.Ordinal),
                    "--project directory did not resolve tsconfig.json");
            });

        await RunDifferentialArgumentsCaseAsync(
            "long-project-before-switch",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["project dir/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"main file.ts\"] }",
                ["project dir/main file.ts"] = "export const main = 1;\n",
            },
            string.Empty,
            ["--project", "project dir", "--listFilesOnly"],
            caseContainer,
            goTsc,
            tscs);

        await RunDifferentialArgumentsCaseAsync(
            "case-insensitive-options",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            },
            string.Empty,
            ["--LISTFILESONLY", "--PROJECT", "tsconfig.json"],
            caseContainer,
            goTsc,
            tscs);

        await RunDifferentialArgumentsCaseAsync(
            "single-dash-and-short-alias",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            },
            string.Empty,
            ["-listFilesOnly", "-P", "."],
            caseContainer,
            goTsc,
            tscs);

        foreach ((string name, string projectValue) in new[]
                 {
                     ("empty-project-searches-cwd", string.Empty),
                     ("null-project-searches-cwd", "null"),
                 })
        {
            await RunDifferentialArgumentsCaseAsync(
                name,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                    ["a.ts"] = "export const a = 1;\n",
                },
                string.Empty,
                ["--listFilesOnly", "--project", projectValue],
                caseContainer,
                goTsc,
                tscs);
        }

        await RunDifferentialArgumentsCaseAsync(
            "duplicate-options-last-project-wins",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["first/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"first.ts\"] }",
                ["first/first.ts"] = "export const first = 1;\n",
                ["second/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"second.ts\"] }",
                ["second/second.ts"] = "export const second = 1;\n",
            },
            string.Empty,
            ["--listFilesOnly", "-p", "first", "--project", "second", "--listFilesOnly"],
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.EndsWith("/second/second.ts\n", StringComparison.Ordinal) &&
                      !output.Contains("/first/first.ts", StringComparison.Ordinal),
                    "duplicate project options did not retain the last project");
            });

        await RunDifferentialArgumentsCaseAsync(
            "wrong-case-config-file",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                ["a.ts"] = "export const a = 1;\n",
            },
            string.Empty,
            ["--listFilesOnly", "--project", "TSCONFIG.JSON"],
            caseContainer,
            goTsc,
            tscs);

        await RunDifferentialArgumentsCaseAsync(
            "wrong-case-project-directory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["project dir/tsconfig.json"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"main file.ts\"] }",
                ["project dir/main file.ts"] = "export const main = 1;\n",
            },
            string.Empty,
            ["--listFilesOnly", "--project", "PROJECT DIR"],
            caseContainer,
            goTsc,
            tscs);

        if (!OsVfs.FS().CaseSensitivity().IsCaseSensitive())
        {
            await RunDifferentialArgumentsCaseAsync(
                "uppercase-tsconfig-ancestor-search",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["TSCONFIG.JSON"] = "{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"a.ts\"] }",
                    ["a.ts"] = "export const a = 1;\n",
                },
                string.Empty,
                ["--listFilesOnly"],
                caseContainer,
                goTsc,
                tscs);
        }

        await RunDifferentialArgumentsCaseAsync(
            "missing-directory-path",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["keep.txt"] = "probe\n",
            },
            string.Empty,
            ["--listFilesOnly", "--project", "missing directory"],
            caseContainer,
            goTsc,
            tscs,
            static output =>
            {
                Check(output.Contains("error TS5058", StringComparison.Ordinal),
                    "missing --project directory did not report TS5058");
            });

        await VerifyNoConfigFallbackAsync(goTsc, tscs, caseContainer);
    }

    private static async Task RunDifferentialCaseAsync(
        string name,
        Dictionary<string, string> files,
        string projectArgument,
        string caseContainer,
        CliProcess goTsc,
        CliProcess tscs,
        Action<string>? inspectOutput = null)
    {
        await RunDifferentialArgumentsCaseAsync(
            name,
            files,
            string.Empty,
            ["--listFilesOnly", "-p", projectArgument],
            caseContainer,
            goTsc,
            tscs,
            inspectOutput);
    }

    private static async Task RunDifferentialArgumentsCaseAsync(
        string name,
        Dictionary<string, string> files,
        string workingDirectoryRelative,
        string[] arguments,
        string caseContainer,
        CliProcess goTsc,
        CliProcess tscs,
        Action<string>? inspectOutput = null)
    {
        string root = WriteFixture(Path.Combine(caseContainer, name), files);
        string workingDirectory = workingDirectoryRelative.Length == 0
            ? root
            : Path.Combine(
                root,
                workingDirectoryRelative.Replace('/', Path.DirectorySeparatorChar));
        Check(Directory.Exists(workingDirectory),
            $"{name}: working directory was not created: {workingDirectory}");
        Task<CliResult> goTask = goTsc.RunAsync(workingDirectory, arguments, CliTimeout);
        Task<CliResult> csharpTask = tscs.RunAsync(workingDirectory, arguments, CliTimeout);
        await Task.WhenAll(goTask, csharpTask);
        CliResult expected = await goTask;
        CliResult actual = await csharpTask;

        Check(actual.ExitCode == expected.ExitCode,
            $"{name}: exit code mismatch: Go={expected.ExitCode}, C#={actual.ExitCode}");
        CheckEqualText(name, "stdout", expected.StandardOutput, actual.StandardOutput);
        CheckEqualText(name, "stderr", expected.StandardError, actual.StandardError);
        if (inspectOutput is not null && expected.StandardOutput.Length != 0)
        {
            inspectOutput(expected.StandardOutput);
        }

        _differentialCases++;
        _directChecks++;
    }

    private static async Task VerifyNoConfigFallbackAsync(
        CliProcess goTsc,
        CliProcess tscs,
        string caseContainer)
    {
        string root = WriteFixture(
            Path.Combine(caseContainer, "no-config-search"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["keep.txt"] = "probe\n",
            });
        Task<CliResult> goTask = goTsc.RunAsync(root, ["--listFilesOnly"], CliTimeout);
        Task<CliResult> csharpTask = tscs.RunAsync(root, ["--listFilesOnly"], CliTimeout);
        await Task.WhenAll(goTask, csharpTask);
        CliResult expected = await goTask;
        CliResult actual = await csharpTask;

        Check(expected.ExitCode == 1 && actual.ExitCode == 1,
            $"no-config fallback exit mismatch: Go={expected.ExitCode}, C#={actual.ExitCode}");
        Check(expected.StandardError.Length == 0 && actual.StandardError.Length == 0,
            "no-config fallback wrote stderr");
        Check(expected.StandardOutput.StartsWith("Version ", StringComparison.Ordinal) &&
              expected.StandardOutput.Contains("COMMON COMMANDS", StringComparison.Ordinal),
            "Go no-config fallback did not emit version/help");
        Check(actual.StandardOutput.StartsWith("Version ", StringComparison.Ordinal) &&
              actual.StandardOutput.Contains("tscs --listFilesOnly -p <config-file>", StringComparison.Ordinal) &&
              actual.StandardOutput.Contains("Project file listing:", StringComparison.Ordinal),
            "C# no-config fallback did not emit version/help");

        _differentialCases++;
        _directChecks++;
    }

    private static void VerifyPublicFacade(string temporaryDirectory)
    {
        string caseContainer = Path.Combine(temporaryDirectory, "cases");
        string defaultRoot = Path.Combine(caseContainer, "default-libs-and-dependencies");
        string defaultConfig = Path.Combine(defaultRoot, "tsconfig.json");
        ProjectFilesResult result = ProjectFileLister.ListFiles(defaultConfig, defaultRoot);
        Check(result.Status == ProjectFilesStatus.Loaded,
            "public facade did not load the valid project");
        Check(result.Diagnostics.Count == 0,
            "public facade reported diagnostics for the valid project");
        Check(result.FileNames.Count > 3,
            "public facade returned too few files for the default library project");

        RootedFilePath rootedConfig = new(defaultConfig.Replace('\\', '/'));
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(rootedConfig, OsVfs.FS());
        Check(graph.Files.Length == result.FileNames.Count,
            "public facade file count differs from the production ProgramGraph");
        for (int index = 0; index < graph.Files.Length; index++)
        {
            Check(string.Equals(graph.Files[index].FileName.AsString(), result.FileNames[index], StringComparison.Ordinal),
                $"public facade file {index} differs from the production ProgramGraph");
        }

        string missingRoot = Path.Combine(caseContainer, "missing-root-source");
        ProjectFilesResult missingRootResult = ProjectFileLister.ListFiles(
            Path.Combine(missingRoot, "tsconfig.json"),
            missingRoot);
        Check(missingRootResult.Status == ProjectFilesStatus.Loaded,
            "missing root file should still produce a loaded graph result");
        Check(missingRootResult.FileNames.Count == 0,
            "missing root file unexpectedly produced source files");
        Check(missingRootResult.Diagnostics.Count == 1 &&
              missingRootResult.Diagnostics[0].Code == 6053 &&
              missingRootResult.Diagnostics[0].MessageChain.Count == 1 &&
              missingRootResult.Diagnostics[0].MessageChain[0].Children.Count == 1 &&
              missingRootResult.Diagnostics[0].MessageChain[0].Children[0].Text ==
                  "Part of 'files' list in tsconfig.json",
            "missing root diagnostic snapshot lost its structured explanation chain");

        string syntaxRoot = Path.Combine(caseContainer, "source-syntax-unicode-column");
        ProjectFilesResult syntaxResult = ProjectFileLister.ListFiles(
            Path.Combine(syntaxRoot, "tsconfig.json"),
            syntaxRoot);
        Check(syntaxResult.Diagnostics.Count == 1,
            "syntax fixture did not produce exactly one diagnostic");
        ProjectDiagnostic syntaxDiagnostic = syntaxResult.Diagnostics[0];
        Check(syntaxDiagnostic.Code == 1110 &&
              syntaxDiagnostic.Line == 0 &&
              syntaxDiagnostic.Character == 33 &&
              syntaxDiagnostic.Pos == 39,
            "syntax diagnostic did not retain UTF-8 offsets and the UTF-16 line column");

        string missingConfigRoot = Path.Combine(caseContainer, "missing-config-file");
        ProjectFilesResult missingConfig = ProjectFileLister.ListFiles(
            "missing-config.json",
            missingConfigRoot);
        Check(missingConfig.Status == ProjectFilesStatus.ConfigurationNotFound &&
              missingConfig.FileNames.Count == 0 &&
              missingConfig.Diagnostics.Count == 1 &&
              missingConfig.Diagnostics[0].Code == 5058,
            "missing configuration status or diagnostic snapshot was incorrect");

        string searchRoot = Path.Combine(caseContainer, "current-directory-search-nearest");
        ProjectFilesResult searched = ProjectFileLister.ListFilesFromCurrentDirectory(
            Path.Combine(searchRoot, "nested", "deep"));
        Check(searched.Status == ProjectFilesStatus.Loaded &&
              searched.Diagnostics.Count == 0 &&
              searched.FileNames.Count == 1 &&
              searched.FileNames[0].EndsWith("/nested/nested.ts", StringComparison.Ordinal),
            "public facade ancestor search did not select the nearest tsconfig.json");

        string noConfigRoot = Path.Combine(caseContainer, "no-config-search");
        ProjectFilesResult searchFailed = ProjectFileLister.ListFilesFromCurrentDirectory(noConfigRoot);
        Check(searchFailed.Status == ProjectFilesStatus.ConfigurationSearchFailed &&
              searchFailed.FileNames.Count == 0 &&
              searchFailed.Diagnostics.Count == 0,
            "public facade search failure status was incorrect");

        _directChecks += 7;
    }

    private static async Task BuildGoCliAsync(
        string upstreamInternal,
        string outputPath)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = upstreamRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("build");
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(outputPath);
        startInfo.ArgumentList.Add("./cmd/tsc");
        startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";

        CliResult result = await RunProcessAsync("go build", startInfo, upstreamRoot, null, GoBuildTimeout);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to build the upstream Go tsc CLI (exit {result.ExitCode}): " +
                $"{result.StandardOutput}{result.StandardError}");
        }

        Check(File.Exists(outputPath), "go build did not produce the upstream tsc executable");
        _directChecks++;
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot, string? UpstreamInternal) ParseArguments(
        string[] args)
    {
        string? cliPath = null;
        string? repositoryRoot = null;
        string? upstreamInternal = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--help":
                case "-h":
                    return (true, null, null, null);
                case "--cli":
                    cliPath = ResolveOptionPath(args, ref index, "--cli");
                    break;
                case "--repo":
                    repositoryRoot = ResolveOptionPath(args, ref index, "--repo");
                    break;
                case "--upstream":
                    upstreamInternal = ResolveOptionPath(args, ref index, "--upstream");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, cliPath, repositoryRoot, upstreamInternal);
    }

    private static string ResolveOptionPath(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for {option}. {Usage}");
        }

        index++;
        return Path.GetFullPath(args[index]);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? current = new(Path.GetFullPath(start));
            while (current is not null)
            {
                string marker = Path.Combine(
                    current.FullName,
                    "src",
                    "TypeScriptCS.Cli",
                    "TypeScriptCS.Cli.csproj");
                if (File.Exists(marker))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Repository root not found. Run from the repository or pass --repo <repository-root>.");
    }

    private static string FindDefaultUpstream(string repositoryRoot)
    {
        string parent = Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot;
        return Path.Combine(parent, "upstream", "tsc", "internal");
    }

    private static string ValidateDirectory(string path, string label)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"The {label} was not found: {fullPath}");
        }

        return fullPath;
    }

    private static void ValidateUpstream(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string[] requiredFiles =
        [
            Path.Combine(upstreamRoot, "go.mod"),
            Path.Combine(upstreamRoot, "go.sum"),
            Path.Combine(upstreamRoot, "cmd", "tsc", "main.go"),
            Path.Combine(upstreamRoot, "cmd", "tsc", "sys.go"),
            Path.Combine(upstreamInternal, "compiler", "program.go"),
            Path.Combine(upstreamInternal, "execute", "tsc.go"),
            Path.Combine(upstreamInternal, "execute", "tsc", "emit.go"),
            Path.Combine(upstreamInternal, "tsoptions", "commandlineparser.go"),
            Path.Combine(upstreamInternal, "tsoptions", "options_generated.go"),
            Path.Combine(upstreamInternal, "tspath", "rooted_path.go"),
            Path.Combine(upstreamInternal, "diagnosticwriter", "diagnosticwriter.go"),
            Path.Combine(upstreamInternal, "bundled", "libs", "lib.es2022.full.d.ts"),
        ];
        foreach (string file in requiredFiles)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Required read-only upstream input was not found: {file}");
            }
        }
    }

    private static CliProcess CreateTscsRunner(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            bool viaDotnet = cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            return viaDotnet
                ? new CliProcess("dotnet", [cliArgument])
                : new CliProcess(cliArgument, []);
        }

        string preferredConfiguration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Debug"
            : "Release";
        string otherConfiguration = preferredConfiguration == "Release" ? "Debug" : "Release";
        foreach (string configuration in new[] { preferredConfiguration, otherConfiguration })
        {
            string candidate = Path.Combine(
                repositoryRoot,
                "src",
                "TypeScriptCS.Cli",
                "bin",
                configuration,
                "net11.0",
                "tscs.dll");
            if (File.Exists(candidate))
            {
                return new CliProcess("dotnet", [candidate]);
            }
        }

        throw new FileNotFoundException(
            "Built CLI assembly tscs.dll was not found. Pass --cli <path> to select a CLI executable or assembly.");
    }

    private static string WriteFixture(string root, Dictionary<string, string> files)
    {
        Directory.CreateDirectory(root);
        foreach (KeyValuePair<string, string> file in files)
        {
            string path = Path.Combine(root, file.Key.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, file.Value, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return root;
    }

    private static string[] OutputLines(string output)
    {
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static void CheckEqualText(string caseName, string streamName, string expected, string actual)
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return;
        }

        string[] expectedLines = expected.Split('\n');
        string[] actualLines = actual.Split('\n');
        int count = Math.Max(expectedLines.Length, actualLines.Length);
        for (int index = 0; index < count; index++)
        {
            string expectedLine = index < expectedLines.Length ? expectedLines[index] : "<missing>";
            string actualLine = index < actualLines.Length ? actualLines[index] : "<missing>";
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant(
                        $"{caseName}: {streamName} differs at line {index + 1}: Go={Quote(expectedLine)}, C#={Quote(actualLine)}"));
            }
        }

        throw new InvalidDataException($"{caseName}: {streamName} differs");
    }

    private static async Task<CliResult> RunProcessAsync(
        string label,
        ProcessStartInfo startInfo,
        string workingDirectory,
        IReadOnlyList<string>? arguments,
        TimeSpan timeout)
    {
        startInfo.WorkingDirectory = workingDirectory;
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        startInfo.CreateNoWindow = true;
        if (arguments is not null)
        {
            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{startInfo.FileName}' for {label}.");
        process.StandardInput.Close();
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException exception)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync();
            throw new TimeoutException(
                $"{label} timed out after {timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds.",
                exception);
        }

        return new CliResult(process.ExitCode, await standardOutput, await standardError);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("List-files verification failed: " + message);
        }
    }

    private sealed class CliProcess
    {
        private readonly string _fileName;
        private readonly string[] _prefixArguments;

        internal CliProcess(string fileName, string[] prefixArguments)
        {
            _fileName = fileName;
            _prefixArguments = prefixArguments;
        }

        internal Task<CliResult> RunAsync(
            string workingDirectory,
            IReadOnlyList<string> arguments,
            TimeSpan timeout)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _fileName,
            };
            return RunProcessAsync(
                _fileName,
                startInfo,
                workingDirectory,
                _prefixArguments.Concat(arguments).ToArray(),
                timeout);
        }
    }
}
