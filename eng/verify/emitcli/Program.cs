// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/cmd/tsc/main.go,
// .reference/TypeScript/tsc/internal/execute/tsc.go, and
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
// Apache-2.0 modifications: process-level verifier for tscs --emit with a
// real Go ESNext CLI byte differential and fail-closed boundary checks.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace EmitCliVerifier;

internal static class Program
{
    private const string ExpectedVersion = "0.1.0-preview.1";
    private const string RequiredGoVersion = "go1.27.4";
    private const string Usage =
        "Usage: EmitCliVerifier [--cli <path>] [--repo <repository-root>] [--upstream <tsc/internal>]";

    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan GoBuildTimeout = TimeSpan.FromSeconds(60);
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (bool showHelp, string? cliPath, string? repositoryRoot, string? upstreamArgument) =
                ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repository = repositoryRoot is null
                ? FindRepositoryRoot()
                : ValidateDirectory(repositoryRoot, "repository root");
            string upstreamInternal = ResolveUpstreamDirectory(repository, upstreamArgument);
            CliProcess tscs = CreateRunner(repository, cliPath);

            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-emitcli-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                int existingChecks = await VerifyHelpVersionAndExistingCommandsAsync(
                    tscs,
                    Path.Combine(temporaryDirectory, "existing"));
                int errorChecks = await VerifyInvocationAndInputErrorsAsync(
                    tscs,
                    Path.Combine(temporaryDirectory, "errors"));

                string goTscPath = Path.Combine(
                    temporaryDirectory,
                    OperatingSystem.IsWindows() ? "upstream-tsc.exe" : "upstream-tsc");
                await BuildGoCliAsync(upstreamInternal, goTscPath);
                CliProcess goTsc = new(goTscPath, []);

                int differentialCases = 0;
                int differentialBytes = 0;
                (differentialCases, differentialBytes) = await VerifyGoDifferentialsAsync(
                    goTsc,
                    tscs,
                    Path.Combine(temporaryDirectory, "differential"));
                int refusalChecks = await VerifyParseErrorsAndRefusalsAsync(
                    tscs,
                    Path.Combine(temporaryDirectory, "boundaries"));

                Console.WriteLine(
                    $"PASS emitcli: {differentialCases} real Go ESNext byte differentials ({differentialBytes} bytes), " +
                    $"{errorChecks} input/invocation error checks, {refusalChecks} diagnostic/refusal checks, " +
                    $"{existingChecks} preserved-command/help checks, UTF-8/BOM, no-disk, AOT-safe");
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

    private static async Task<int> VerifyHelpVersionAndExistingCommandsAsync(
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        int checks = 0;

        CliResult version = await tscs.RunAsync(root, ["--version"], CliTimeout);
        Check(version.ExitCode == 0, $"--version exited with {version.ExitCode}: {version.StandardErrorText}");
        Check(version.StandardError.Length == 0, "--version wrote stderr");
        Check(
            version.StandardOutputText.TrimEnd('\r', '\n') == $"Version {ExpectedVersion}",
            $"--version wrote unexpected output: {Quote(version.StandardOutputText)}");
        checks++;

        CliResult help = await tscs.RunAsync(root, ["--help"], CliTimeout);
        Check(help.ExitCode == 0, $"--help exited with {help.ExitCode}: {help.StandardErrorText}");
        Check(help.StandardError.Length == 0, "--help wrote stderr");
        string[] helpFragments =
        [
            $"tscs {ExpectedVersion} (preview)",
            "  tscs --emit <file.ts>",
            "  tscs --emit <file.mts>",
            "  tscs --emit --verbatimModuleSyntax <file.ts|file.mts>",
            "  tscs --check <file.ts>",
            "  tscs --lsp",
            "JavaScript emit preview:",
            "The target and module kind are fixed to ESNext",
            "ESNext modules supported by SourceEmitter are emitted",
            "forced-module .mts output",
            "imports/exports require --verbatimModuleSyntax",
            "SourceEmitOptions.VerbatimModuleSyntax = true",
            "it may appear before or after",
            "enables guarded runtime emit for enums, namespaces, and parameter properties",
            "Default --emit keeps the checker-independent behavior and rejects those constructs.",
            "A leading UTF-8 BOM in the input is accepted and removed.",
            "No type checking, compiler options, or tsconfig discovery are performed,",
            "and no files are written. An exact lowercase .ts or .mts extension is required.",
            "Success writes only JavaScript bytes to stdout.",
            "to stderr, write no JavaScript to stdout, and never fall back.",
            "Strict semantic check preview:",
            "  3  syntax, parse, or emit diagnostics were reported (--emit writes no JavaScript)",
            "  6  --emit input is outside the guarded ESNext emit slice",
            "  7  --check reported semantic diagnostics",
            "  8  --check reached an unsupported source or checker slice",
            "  tscs --listFilesOnly -p <config-file>",
            "  tscs --listFilesOnly [--project <config-file>]",
            "Option names are case-insensitive.",
            "does not type-check or emit",
            "--listFilesOnly source-loading feature is not supported",
        ];
        foreach (string fragment in helpFragments)
        {
            Check(
                help.StandardOutputText.Contains(fragment, StringComparison.Ordinal),
                $"--help is missing {Quote(fragment)}");
        }

        checks++;

        string existingFile = Path.Combine(root, "existing.ts");
        File.WriteAllBytes(existingFile, StrictUtf8.GetBytes("const answer = 42;\n"));

        CliResult scan = await tscs.RunAsync(root, ["--scan", existingFile], CliTimeout);
        Check(scan.ExitCode == 0 && scan.StandardError.Length == 0, "--scan regressed");
        Check(
            scan.StandardOutputText.Contains("\"kind\":\"ConstKeyword\"", StringComparison.Ordinal) &&
            scan.StandardOutputText.Contains("\"kind\":\"EndOfFile\"", StringComparison.Ordinal),
            "--scan output no longer contains the expected token records");
        checks++;

        CliResult parse = await tscs.RunAsync(root, ["--parse", existingFile], CliTimeout);
        Check(parse.ExitCode == 0 && parse.StandardError.Length == 0, "--parse regressed");
        Check(
            parse.StandardOutputText.Contains("\"kind\":\"SourceFile\"", StringComparison.Ordinal) &&
            parse.StandardOutputText.Contains("\"kind\":\"EndOfFile\"", StringComparison.Ordinal),
            "--parse output no longer contains the expected syntax-tree records");
        checks++;

        string projectRoot = Path.Combine(root, "project");
        Directory.CreateDirectory(projectRoot);
        File.WriteAllBytes(
            Path.Combine(projectRoot, "tsconfig.json"),
            StrictUtf8.GetBytes("{ \"compilerOptions\": { \"noLib\": true }, \"files\": [\"listed.ts\"] }\n"));
        File.WriteAllBytes(
            Path.Combine(projectRoot, "listed.ts"),
            StrictUtf8.GetBytes("export const listed = 1;\n"));
        CliResult list = await tscs.RunAsync(
            projectRoot,
            ["--listFilesOnly", "-p", "tsconfig.json"],
            CliTimeout);
        Check(list.ExitCode == 0 && list.StandardError.Length == 0, "--listFilesOnly regressed");
        Check(
            list.StandardOutputText.TrimEnd('\n').EndsWith("/listed.ts", StringComparison.Ordinal),
            $"--listFilesOnly wrote unexpected output: {Quote(list.StandardOutputText)}");
        checks++;

        return checks;
    }

    private static async Task<int> VerifyInvocationAndInputErrorsAsync(
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        int checks = 0;
        string samplePath = Path.Combine(root, "sample.ts");
        File.WriteAllBytes(samplePath, StrictUtf8.GetBytes("const sample = 1;\n"));

        string[][] unsupportedInvocations =
        [
            [],
            ["sample.ts"],
            ["--version", "--help"],
            ["--help", "--emit", samplePath],
        ];
        foreach (string[] arguments in unsupportedInvocations)
        {
            CliResult result = await tscs.RunAsync(root, arguments, CliTimeout);
            string label = arguments.Length == 0 ? "<no arguments>" : string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"unsupported invocation '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"unsupported invocation '{label}' wrote stdout");
            Check(result.StandardErrorText.Contains("does not implement compiling TypeScript", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed its compile diagnostic");
            Check(result.StandardErrorText.Contains("fail closed", StringComparison.Ordinal),
                $"unsupported invocation '{label}' missed its fail-closed diagnostic");
            checks++;
        }

        string[][] malformedEmitInvocations =
        [
            ["--emit"],
            ["--emit", samplePath, "extra.ts"],
            ["--emit", "--target", "esnext", samplePath],
            ["--emit", samplePath, "--outDir", "out"],
            ["--emit", "--verbatimModuleSyntax"],
            ["--emit", samplePath, "extra.ts", "--verbatimModuleSyntax"],
            ["--emit", "--verbatimModuleSyntax", "--verbatimModuleSyntax", samplePath],
            ["--emit", "--unknown", samplePath],
            ["--verbatimModuleSyntax", "--emit"],
        ];
        foreach (string[] arguments in malformedEmitInvocations)
        {
            CliResult result = await tscs.RunAsync(root, arguments, CliTimeout);
            string label = string.Join(' ', arguments);
            Check(result.ExitCode == 2, $"malformed '{label}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"malformed '{label}' wrote stdout");
            Check(result.StandardErrorText.Contains("--emit expects exactly one input file", StringComparison.Ordinal),
                $"malformed '{label}' missed its usage diagnostic");
            Check(result.StandardErrorText.Contains(
                    "Usage: tscs --emit [--verbatimModuleSyntax] <file.ts|file.mts>",
                    StringComparison.Ordinal),
                $"malformed '{label}' missed its usage line");
            checks++;
        }

        (string Name, string Content)[] unsupportedFiles =
        [
            ("view.tsx", "const view = <div />;\n"),
            ("common.cts", "const value = 1;\n"),
            ("plain.js", "const value = 1;\n"),
            ("data.json", "{ \"value\": 1 }\n"),
            ("ambient.d.ts", "declare const value: number;\n"),
            ("ambient.d.mts", "declare const value: number;\n"),
            ("upper.TS", "const value: number = 1;\n"),
            ("upper.MTS", "const value: number = 1;\n"),
            ("no-extension", "const value = 1;\n"),
        ];
        foreach ((string name, string content) in unsupportedFiles)
        {
            string caseDirectory = Path.Combine(root, "unsupported", name.Replace('.', '_'));
            Directory.CreateDirectory(caseDirectory);
            string path = Path.Combine(caseDirectory, name);
            File.WriteAllBytes(path, StrictUtf8.GetBytes(content));
            string[] before = SnapshotFiles(caseDirectory);
            CliResult result = await tscs.RunAsync(caseDirectory, ["--emit", name], CliTimeout);
            Check(result.ExitCode == 2, $"unsupported file '{name}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"unsupported file '{name}' wrote stdout");
            Check(result.StandardErrorText.Contains("unsupported input for --emit", StringComparison.Ordinal),
                $"unsupported file '{name}' missed its input diagnostic");
            Check(result.StandardErrorText.Contains("non-declaration .ts", StringComparison.Ordinal),
                $"unsupported file '{name}' missed the supported-file contract");
            CheckNoWrites(caseDirectory, before, $"unsupported file '{name}'");
            checks++;
        }

        string missingDirectory = Path.Combine(root, "missing");
        Directory.CreateDirectory(missingDirectory);
        CliResult missing = await tscs.RunAsync(missingDirectory, ["--emit", "missing.ts"], CliTimeout);
        Check(missing.ExitCode == 1, $"missing input exited with {missing.ExitCode}");
        Check(missing.StandardOutput.Length == 0, "missing input wrote stdout");
        Check(
            missing.StandardErrorText.Contains("failed to read", StringComparison.Ordinal) &&
            missing.StandardErrorText.Contains("missing.ts", StringComparison.Ordinal),
            $"missing input wrote unexpected stderr: {Quote(missing.StandardErrorText)}");
        CheckNoWrites(missingDirectory, [], "missing input");
        checks++;

        string directoryInputRoot = Path.Combine(root, "directory-input");
        string directoryNamedTs = Path.Combine(directoryInputRoot, "folder.ts");
        Directory.CreateDirectory(directoryNamedTs);
        CliResult directory = await tscs.RunAsync(directoryInputRoot, ["--emit", "folder.ts"], CliTimeout);
        Check(directory.ExitCode == 1, $"directory input exited with {directory.ExitCode}");
        Check(directory.StandardOutput.Length == 0, "directory input wrote stdout");
        Check(directory.StandardErrorText.Contains("failed to read", StringComparison.Ordinal),
            "directory input missed its read diagnostic");
        checks++;

        string invalidUtf8Root = Path.Combine(root, "invalid-utf8");
        Directory.CreateDirectory(invalidUtf8Root);
        string invalidUtf8Path = Path.Combine(invalidUtf8Root, "invalid.ts");
        byte[] invalidUtf8Bytes = [.. StrictUtf8.GetBytes("const 值 = \""), 0xFF, .. StrictUtf8.GetBytes("\";\n")];
        File.WriteAllBytes(invalidUtf8Path, invalidUtf8Bytes);
        string[] invalidBefore = SnapshotFiles(invalidUtf8Root);
        CliResult invalidUtf8 = await tscs.RunAsync(invalidUtf8Root, ["--emit", "invalid.ts"], CliTimeout);
        Check(invalidUtf8.ExitCode == 1, $"invalid UTF-8 exited with {invalidUtf8.ExitCode}");
        Check(invalidUtf8.StandardOutput.Length == 0, "invalid UTF-8 wrote stdout");
        Check(invalidUtf8.StandardErrorText.Contains("not valid UTF-8", StringComparison.Ordinal),
            $"invalid UTF-8 wrote unexpected stderr: {Quote(invalidUtf8.StandardErrorText)}");
        CheckNoWrites(invalidUtf8Root, invalidBefore, "invalid UTF-8");
        checks++;

        CliResult emptyPath = await tscs.RunAsync(root, ["--emit", string.Empty], CliTimeout);
        Check(emptyPath.ExitCode == 2, $"empty input path exited with {emptyPath.ExitCode}");
        Check(emptyPath.StandardOutput.Length == 0, "empty input path wrote stdout");
        Check(emptyPath.StandardErrorText.Contains("unsupported input for --emit", StringComparison.Ordinal),
            "empty input path missed its input diagnostic");
        checks++;

        return checks;
    }

    private static async Task<(int Cases, int Bytes)> VerifyGoDifferentialsAsync(
        CliProcess goTsc,
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        var cases = new List<(string Name, string FileName, byte[] Source)>();

        const string erasedTypesAndUnicode = """
            type Maybe<T> = T | null;
            interface User {
              readonly id: number;
              name?: string;
            }
            function greet(user: User, suffix: string = "!"): string {
              return `Hello ${user.name ?? "guest"}${suffix}`;
            }
            const 答案: number = (42 as number) satisfies number;
            console.log(greet({ id: 1, name: "你好🌍" }), 答案);
            """;
        cases.Add(("erased-types-unicode", "main.ts", StrictUtf8.GetBytes(erasedTypesAndUnicode)));

        const string modernRuntime = """
            interface Boxed<T> { value: T; }
            async function load<T extends Boxed<number>>(input: T, scale: number = 2): Promise<number> {
              const { value }: Boxed<number> = input;
              const items = [value, value * scale] as const;
              return await Promise.resolve(items?.[1] ?? 0);
            }
            console.log(load({ value: 3 }));
            """;
        cases.Add(("modern-esnext-runtime", "main.ts", StrictUtf8.GetBytes(modernRuntime)));

        const string comments = """
            /* retained block 注释 */
            interface Hidden {
              // Erased with the interface.
              value: number;
            }
            // retained line 你好
            const 文本: string = "你好🌍"; // trailing 注释
            console.log(文本);
            """;
        cases.Add(("comments-retained", "main.ts", StrictUtf8.GetBytes(comments)));

        cases.Add((
            "semantic-error-not-checked",
            "main.ts",
            StrictUtf8.GetBytes("const answer: string = 42;\nconsole.log(answer);\n")));
        cases.Add((
            "type-only-source",
            "main.ts",
            StrictUtf8.GetBytes("type Only = { value: string };\ninterface Shape { value: string }\n")));
        cases.Add(("empty-source", "main.ts", []));
        cases.Add((
            "simple-export-and-type-export",
            "main.ts",
            StrictUtf8.GetBytes(
                "export type Only = { value: string };\nexport const answer: number = 42;\n")));
        cases.Add(("import-meta", "main.ts", StrictUtf8.GetBytes("const meta = import.meta;\n")));

        const string sideEffectTypeAndStar = """
            import "./side-effect";
            import type { Foo } from "./types";
            export type { Foo } from "./types";
            export * from "./all";
            export * as grouped from "./grouped";
            export const value: number = 1;
            """;
        cases.Add(("module-side-effect-type-star", "main.ts", StrictUtf8.GetBytes(sideEffectTypeAndStar)));

        const string typeOnlyModule = """
            import type { Model } from "./model";
            import { type Other } from "./other";
            export type { Model } from "./model";
            export { type Other } from "./other";
            export type * from "./star";
            export type * as Bundle from "./bundle";
            export interface Shape { readonly label: string; }
            """;
        cases.Add(("module-type-only-synthetic-export", "main.ts", StrictUtf8.GetBytes(typeOnlyModule)));

        const string importMetaDynamic = """
            export const url: string = import.meta.url;
            export async function load(): Promise<string> {
              const module = await import("./dynamic");
              return module.default ?? url;
            }
            """;
        cases.Add(("module-import-meta-dynamic", "main.ts", StrictUtf8.GetBytes(importMetaDynamic)));
        cases.Add(("module-mts-forced", "main.mts", StrictUtf8.GetBytes("const native: number = 1;\n")));
        cases.Add((
            "module-empty-export-order",
            "main.ts",
            StrictUtf8.GetBytes("export {};\nconst ordered: number = 1;\n")));

        string bomSource = "const 值: number = 1;\nconsole.log(\"你好🌍\", 值);\n";
        cases.Add(("utf8-bom-input", "main.ts", [.. Utf8Bom, .. StrictUtf8.GetBytes(bomSource)]));
        cases.Add((
            "crlf-source",
            "main.ts",
            StrictUtf8.GetBytes("const value: number = 1;\r\nconsole.log(value);\r\n")));

        int totalBytes = 0;
        for (int index = 0; index < cases.Count; index++)
        {
            (string name, string fileName, byte[] source) = cases[index];
            totalBytes += await RunDifferentialCaseAsync(
                goTsc,
                tscs,
                root,
                index,
                name,
                fileName,
                source,
                verbatimModuleSyntax: false,
                checkOrderVariants: false);
        }

        const string runtimeEnumVerbatim = """
            export enum Direction {
              Up,
              Down = 10,
              Left = Down + 2,
            }
            export const enum Edge { A = 3, B = A + 1 }
            export const value: number = Direction.Left + Edge.B;
            """;
        const string runtimeNamespaceVerbatim = """
            namespace Runtime.Nested {
              export const value: number = 1;
              export function read(): number { return value; }
              export enum State { Ready, Done }
            }
            console.log(Runtime.Nested.read(), Runtime.Nested.State.Done);
            """;
        const string runtimeParameterPropertyVerbatim = """
            class Base { constructor(public base: number) {} }
            class Child extends Base {
              constructor(public value: number, private readonly scale = 2) {
                super(value * scale);
              }
            }
            new Child(3);
            """;
        (string Name, string FileName, byte[] Source, bool CheckOrderVariants)[] verbatimCases =
        [
            ("verbatim-enum-runtime", "main.ts", StrictUtf8.GetBytes(runtimeEnumVerbatim), true),
            ("verbatim-namespace-runtime", "main.ts", StrictUtf8.GetBytes(runtimeNamespaceVerbatim), false),
            ("verbatim-parameter-property-runtime", "main.ts", StrictUtf8.GetBytes(runtimeParameterPropertyVerbatim), false),
            (
                "verbatim-value-import",
                "main.ts",
                StrictUtf8.GetBytes("import { value } from \"./other\";\nconst result: number = value;\n"),
                true),
            (
                "verbatim-mts-enum",
                "main.mts",
                StrictUtf8.GetBytes("export enum Mode { A, B }\nexport const mode: Mode = Mode.B;\n"),
                false),
        ];
        for (int index = 0; index < verbatimCases.Length; index++)
        {
            (string name, string fileName, byte[] source, bool checkOrderVariants) = verbatimCases[index];
            totalBytes += await RunDifferentialCaseAsync(
                goTsc,
                tscs,
                root,
                cases.Count + index,
                name,
                fileName,
                source,
                verbatimModuleSyntax: true,
                checkOrderVariants);
        }

        return (cases.Count + verbatimCases.Length, totalBytes);
    }

    private static async Task<int> RunDifferentialCaseAsync(
        CliProcess goTsc,
        CliProcess tscs,
        string root,
        int index,
        string name,
        string fileName,
        byte[] source,
        bool verbatimModuleSyntax,
        bool checkOrderVariants)
    {
        string caseRoot = Path.Combine(root, $"{index:D2} {name} 路径");
        string goDirectory = Path.Combine(caseRoot, "go");
        string localDirectory = Path.Combine(caseRoot, "local");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(localDirectory);

        const string invalidConfig =
            "{ \"compilerOptions\": { \"target\": \"not-a-target\" }, \"files\": [\"main.ts\"] }\n";
        File.WriteAllBytes(Path.Combine(goDirectory, "tsconfig.json"), StrictUtf8.GetBytes(invalidConfig));
        File.WriteAllBytes(Path.Combine(localDirectory, "tsconfig.json"), StrictUtf8.GetBytes(invalidConfig));
        File.WriteAllBytes(Path.Combine(goDirectory, fileName), source);
        string localSourcePath = Path.Combine(localDirectory, fileName);
        File.WriteAllBytes(localSourcePath, source);

        var goArguments = new List<string>
        {
            "--ignoreConfig",
            "--noCheck",
        };
        if (verbatimModuleSyntax)
        {
            goArguments.Add("--verbatimModuleSyntax");
        }

        goArguments.AddRange(
        [
            "--target", "esnext",
            "--module", "esnext",
            "--noEmitOnError",
            "--outDir", "out",
            fileName,
        ]);
        CliResult goResult = await goTsc.RunAsync(goDirectory, goArguments, CliTimeout);
        Check(
            goResult.ExitCode == 0,
            $"Go ESNext case '{name}' exited with {goResult.ExitCode}: {goResult.StandardErrorText}");
        Check(goResult.StandardOutput.Length == 0, $"Go ESNext case '{name}' wrote stdout");
        Check(goResult.StandardError.Length == 0, $"Go ESNext case '{name}' wrote stderr");

        string goOutputName = fileName.EndsWith(".mts", StringComparison.Ordinal) ? "main.mjs" : "main.js";
        string goOutputPath = Path.Combine(goDirectory, "out", goOutputName);
        Check(File.Exists(goOutputPath), $"Go ESNext case '{name}' did not emit out/{goOutputName}");
        byte[] expected = File.ReadAllBytes(goOutputPath);

        string[] before = SnapshotFiles(localDirectory);
        string localArgument = name == "utf8-bom-input" ? localSourcePath : fileName;
        List<string[]> localInvocations = verbatimModuleSyntax
            ? [["--emit", "--verbatimModuleSyntax", localArgument]]
            : [["--emit", localArgument]];
        if (checkOrderVariants)
        {
            localInvocations.Add(["--emit", localArgument, "--verbatimModuleSyntax"]);
            localInvocations.Add(["--verbatimModuleSyntax", "--emit", localArgument]);
            localInvocations.Add(["--verbatimModuleSyntax", localArgument, "--emit"]);
            localInvocations.Add([localArgument, "--emit", "--verbatimModuleSyntax"]);
            localInvocations.Add([localArgument, "--verbatimModuleSyntax", "--emit"]);
        }

        foreach (string[] invocation in localInvocations)
        {
            CliResult local = await tscs.RunAsync(localDirectory, invocation, CliTimeout);
            string label = string.Join(' ', invocation);
            Check(local.ExitCode == 0,
                $"tscs {label} for case '{name}' exited with {local.ExitCode}: {local.StandardErrorText}");
            Check(local.StandardError.Length == 0,
                $"tscs {label} for case '{name}' wrote stderr: {Quote(local.StandardErrorText)}");
            CheckNoWrites(localDirectory, before, $"successful emit case '{name}' via {label}");
            if (!local.StandardOutput.AsSpan().SequenceEqual(expected))
            {
                throw new InvalidDataException(BuildByteMismatch(name + " [" + label + "]", local.StandardOutput, expected));
            }

            if (name == "utf8-bom-input")
            {
                Check(!local.StandardOutput.AsSpan().StartsWith(Utf8Bom),
                    "UTF-8 BOM input unexpectedly produced a BOM-prefixed JavaScript output");
            }

            if (name == "module-mts-forced")
            {
                Check(local.StandardOutputText.Contains("export {};", StringComparison.Ordinal),
                    ".mts forced-module output did not contain the synthetic export marker");
            }
        }

        return expected.Length;
    }

    private static async Task<int> VerifyParseErrorsAndRefusalsAsync(
        CliProcess tscs,
        string root)
    {
        Directory.CreateDirectory(root);
        int checks = 0;

        string diagnosticRoot = Path.Combine(root, "parse-diagnostic");
        Directory.CreateDirectory(diagnosticRoot);
        const string parseErrorText =
            "const 名称: string = \"值\";\nconst broken: number = ;\nconsole.log(broken);\n";
        File.WriteAllBytes(Path.Combine(diagnosticRoot, "main.ts"), StrictUtf8.GetBytes(parseErrorText));
        string[] diagnosticBefore = SnapshotFiles(diagnosticRoot);
        CliResult diagnostic = await tscs.RunAsync(diagnosticRoot, ["--emit", "main.ts"], CliTimeout);
        Check(diagnostic.ExitCode == 3, $"parse-diagnostic emit exited with {diagnostic.ExitCode}");
        Check(diagnostic.StandardOutput.Length == 0, "parse-diagnostic emit wrote stdout");
        Check(diagnostic.StandardErrorText.Contains("--emit failed", StringComparison.Ordinal) &&
              diagnostic.StandardErrorText.Contains("no JavaScript was written", StringComparison.Ordinal),
            $"parse-diagnostic emit missed its failure summary: {Quote(diagnostic.StandardErrorText)}");
        Check(diagnostic.StandardErrorText.Contains("TS1109 Error [53..54): Expression expected.", StringComparison.Ordinal),
            $"parse-diagnostic emit missed its UTF-8 diagnostic: {Quote(diagnostic.StandardErrorText)}");
        CheckNoWrites(diagnosticRoot, diagnosticBefore, "parse-diagnostic emit");
        checks++;

        (string Name, string Source, string ExpectedReason)[] refusals =
        [
            (
                "enum",
                "enum Color { Red, Blue }\nconst color: Color = Color.Red;\n",
                "enum runtime transform"),
            (
                "namespace",
                "namespace Runtime { export const value: number = 1; }\n",
                "namespace runtime transform"),
            (
                "parameter-property",
                "class C { constructor(public value: number) {} }\n",
                "Parameter properties"),
            (
                "decorator",
                "@sealed\nclass C {}\n",
                "decorator"),
            (
                "value-import",
                "import { value } from \"./other\";\nconst result: number = value;\n",
                "ImportElision"),
            (
                "using",
                "using resource: Disposable = make();\n",
                "using declarations"),
            (
                "auto-accessor",
                "class C { accessor value: number = 1; }\n",
                "Auto-accessor"),
        ];

        foreach ((string name, string source, string expectedReason) in refusals)
        {
            string directory = Path.Combine(root, "refusal", name);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "main.ts"), StrictUtf8.GetBytes(source));
            string[] before = SnapshotFiles(directory);
            CliResult result = await tscs.RunAsync(directory, ["--emit", "main.ts"], CliTimeout);
            Check(result.ExitCode == 6, $"refusal '{name}' exited with {result.ExitCode}");
            Check(result.StandardOutput.Length == 0, $"refusal '{name}' wrote stdout");
            Check(result.StandardErrorText.Contains(expectedReason, StringComparison.OrdinalIgnoreCase),
                $"refusal '{name}' missed reason {Quote(expectedReason)}: {Quote(result.StandardErrorText)}");
            Check(result.StandardErrorText.Contains("fail closed", StringComparison.Ordinal),
                $"refusal '{name}' did not state its fail-closed boundary");
            Check(result.StandardErrorText.Contains("no JavaScript was written", StringComparison.Ordinal) &&
                  result.StandardErrorText.Contains("no fallback was attempted", StringComparison.Ordinal),
                $"refusal '{name}' missed its no-output/no-fallback contract");
            CheckNoWrites(directory, before, $"refusal '{name}'");
            checks++;
        }

        return checks;
    }

    private static async Task BuildGoCliAsync(string upstreamInternal, string outputPath)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");
        string? configuredGo = Environment.GetEnvironmentVariable("TSCS_GO1274");
        bool hasConfiguredGo = !string.IsNullOrWhiteSpace(configuredGo);
        string goExecutable = hasConfiguredGo ? configuredGo! : "go";
        string[] arguments = ["build", "-mod=readonly", "-o", outputPath, "./cmd/tsc"];
        CliResult result = await RunProcessAsync(
            goExecutable,
            upstreamRoot,
            arguments,
            GoBuildTimeout,
            startInfo =>
            {
                startInfo.Environment["GOTOOLCHAIN"] = hasConfiguredGo ? "local" : RequiredGoVersion;
                startInfo.Environment["GOWORK"] = "off";
                startInfo.Environment["GOPROXY"] = "off";
                startInfo.Environment["GOFLAGS"] = "-mod=readonly";
                startInfo.Environment.Remove("GOSUMDB");
            });
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to build the upstream Go tsc CLI (exit {result.ExitCode}): " +
                $"{result.StandardOutputText}{result.StandardErrorText}");
        }

        Check(File.Exists(outputPath), "go build did not produce the upstream tsc executable");
    }

    private static (bool ShowHelp, string? CliPath, string? RepositoryRoot, string? UpstreamInternal)
        ParseArguments(string[] args)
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
                string marker = Path.Combine(current.FullName, "src", "TypeScriptCS.Cli", "TypeScriptCS.Cli.csproj");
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

    private static string ValidateDirectory(string path, string label)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"The {label} was not found: {fullPath}");
        }

        return fullPath;
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? argument)
    {
        string? selected = null;
        IEnumerable<string> candidates = argument is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [argument, Path.Combine(argument, "internal"), Path.Combine(argument, "tsc", "internal")];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            string? parent = Directory.GetParent(fullPath)?.FullName;
            if (Directory.Exists(fullPath) &&
                parent is not null &&
                File.Exists(Path.Combine(parent, "go.mod")) &&
                File.Exists(Path.Combine(parent, "cmd", "tsc", "main.go")))
            {
                selected = fullPath;
                break;
            }
        }

        if (selected is null)
        {
            throw new DirectoryNotFoundException(
                "Could not locate the read-only upstream tsc/internal directory. " +
                "Pass --upstream <tsc/internal> or run with .reference/TypeScript present.");
        }

        return selected;
    }

    private static CliProcess CreateRunner(string repositoryRoot, string? cliArgument)
    {
        if (cliArgument is not null)
        {
            Check(File.Exists(cliArgument), $"CLI path not found: {cliArgument}");
            return new CliProcess(
                cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? "dotnet" : cliArgument,
                cliArgument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? [cliArgument] : []);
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

    private static async Task<CliResult> RunProcessAsync(
        string fileName,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        Action<ProcessStartInfo>? configure = null)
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

        configure?.Invoke(startInfo);
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        process.StandardInput.Close();
        Task<byte[]> standardOutput = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        Task<byte[]> standardError = ReadAllBytesAsync(process.StandardError.BaseStream);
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
                $"Process '{fileName}' timed out after {timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds.",
                exception);
        }

        return new CliResult(process.ExitCode, await standardOutput, await standardError);
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static string[] SnapshotFiles(string directory)
    {
        return Directory
            .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    private static void CheckNoWrites(string directory, string[] before, string label)
    {
        string[] after = SnapshotFiles(directory);
        Check(
            before.SequenceEqual(after, StringComparer.Ordinal),
            $"{label} wrote or removed files: before=[{string.Join(", ", before)}], after=[{string.Join(", ", after)}]");
    }

    private static string BuildByteMismatch(string caseName, byte[] localBytes, byte[] goBytes)
    {
        int common = Math.Min(localBytes.Length, goBytes.Length);
        int offset = 0;
        while (offset < common && localBytes[offset] == goBytes[offset])
        {
            offset++;
        }

        return
            $"UTF-8 byte mismatch for {caseName} at byte {offset} " +
            $"(tscs length {localBytes.Length}, go length {goBytes.Length}).\n" +
            $"tscs: {Encoding.UTF8.GetString(localBytes)}\n" +
            $"go:   {Encoding.UTF8.GetString(goBytes)}";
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
            throw new InvalidDataException("Emit CLI verification failed: " + message);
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
            return RunProcessAsync(
                _fileName,
                workingDirectory,
                _prefixArguments.Concat(arguments).ToArray(),
                timeout);
        }
    }

    private sealed record CliResult(int ExitCode, byte[] StandardOutput, byte[] StandardError)
    {
        internal string StandardOutputText => Encoding.UTF8.GetString(StandardOutput);

        internal string StandardErrorText => Encoding.UTF8.GetString(StandardError);
    }
}
