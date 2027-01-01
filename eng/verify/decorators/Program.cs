// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential Go-oracle verifier for Parser.Decorators.cs,
// the decorator branches in Parser.Modifiers.cs and Parser.Primary.cs, and parent identity.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace DecoratorsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private sealed record CaseSpec(
        string Name,
        ScriptKind Kind,
        string Source,
        string[] Tags,
        bool AllowParseDiagnostics = false,
        int MinimumParseDiagnostics = 0,
        int MinimumJSDiagnostics = 0);

    private sealed record OracleInput(string Name, string Source, string ScriptKind);

    private sealed class NodeRecord
    {
        public int Depth { get; set; }
        public int ChildIndex { get; set; }
        public int Kind { get; set; }
        public string KindName { get; set; } = string.Empty;
        public int Pos { get; set; }
        public int End { get; set; }
        public uint Flags { get; set; }
        public string? Text { get; set; }
        public uint? TokenFlags { get; set; }
        public uint? TemplateFlags { get; set; }
    }

    private sealed class DiagnosticRecord
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public int Category { get; set; }
        public string Source { get; set; } = string.Empty;
        public string MessageKey { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    private sealed class OracleCaseResult
    {
        public string Name { get; set; } = string.Empty;
        public bool Ok { get; set; }
        public string Error { get; set; } = string.Empty;
        public int ScriptKind { get; set; }
        public int LanguageVariant { get; set; }
        public uint SourceFlags { get; set; }
        public List<NodeRecord> Nodes { get; set; } = [];
        public List<DiagnosticRecord> Diagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsDiagnostics { get; set; } = [];
        public List<DiagnosticRecord> JsdocDiagnostics { get; set; } = [];
        public int IdentifierCount { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int TreeCount { get; set; }
        public bool ParentsValid { get; set; }
    }

    private sealed record ParseOutcome(OracleCaseResult? Result, string? Error);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (string internalDirectory, string oraclePath) = ParseArguments(args);
            CaseSpec[] cases = CreateCases();
            VerifyCaseCoverage(cases);
            List<OracleCaseResult> goResults = await RunGoOracleAsync(internalDirectory, oraclePath, cases);
            Dictionary<string, OracleCaseResult> goByName = new(StringComparer.Ordinal);
            foreach (OracleCaseResult goResult in goResults)
            {
                if (!goByName.TryAdd(goResult.Name, goResult))
                {
                    throw new InvalidDataException($"Duplicate Go oracle result '{goResult.Name}'.");
                }
            }

            List<string> failures = [];
            int passed = 0;
            foreach (CaseSpec testCase in cases)
            {
                if (!goByName.TryGetValue(testCase.Name, out OracleCaseResult? expected))
                {
                    failures.Add($"{testCase.Name}: missing Go oracle result");
                    continue;
                }

                if (!expected.Ok)
                {
                    failures.Add($"{testCase.Name}: Go oracle failed: {expected.Error}");
                    continue;
                }

                ParseOutcome outcome = ParseCase(testCase);
                if (outcome.Result is null)
                {
                    failures.Add($"{testCase.Name}: C# parse failed: {outcome.Error}");
                    continue;
                }

                var differences = new List<string>();
                CompareResults(expected, outcome.Result, differences);
                CheckCaseEvidence(testCase, outcome.Result, differences);
                if (differences.Count != 0)
                {
                    failures.Add(
                        $"{testCase.Name}: {differences.Count} difference(s): "
                        + string.Join(" | ", differences.Take(10)));
                    continue;
                }

                passed++;
            }

            if (failures.Count != 0)
            {
                foreach (string failure in failures.Take(30))
                {
                    await Console.Error.WriteLineAsync("FAIL " + failure);
                }

                if (failures.Count > 30)
                {
                    await Console.Error.WriteLineAsync($"FAIL ... and {failures.Count - 30} more");
                }

                return 1;
            }

            await Console.Out.WriteLineAsync(
                $"PASS decorators: {passed}/{cases.Length} strict Go-oracle full-tree, UTF-8 range, flag, "
                + "diagnostic, count, and parent-identity comparisons across TS, TSX, JS, class, parameter, "
                + "nested, and recovery cases.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static (string InternalDirectory, string OraclePath) ParseArguments(string[] args)
    {
        string? internalDirectory = null;
        string? oraclePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--upstream requires a path to tsc/internal.");
                    }

                    internalDirectory = args[++index];
                    break;
                case "--oracle":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--oracle requires a path to decorators_oracle_test.go.");
                    }

                    oraclePath = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <go test source>]");
            }
        }

        internalDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        oraclePath ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "decorators",
            "decorators_oracle_test.go");
        internalDirectory = Path.GetFullPath(internalDirectory);
        oraclePath = Path.GetFullPath(oraclePath);
        Require(Directory.Exists(internalDirectory), "Upstream internal directory was not found.");
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        Require(File.Exists(oraclePath), "Go oracle test source was not found under --oracle.");
        string? tscRoot = Directory.GetParent(internalDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return (internalDirectory, oraclePath);
    }

    private static CaseSpec[] CreateCases()
    {
        return
        [
            new(
                "ts-class-single",
                ScriptKind.TS,
                "@sealed\nclass C {}",
                ["TS", "class"]),
            new(
                "ts-class-and-parameter-decorators",
                ScriptKind.TS,
                """
                @sealed
                export class C {
                  @field()
                  value: number = 1;
                  @method("m")
                  method(@inject("x") input: string): void {}
                  constructor(@inject("y") private readonly dependency: string) {}
                }
                """,
                ["TS", "class", "parameter"]),
            new(
                "ts-multiple-leading-decorators",
                ScriptKind.TS,
                """
                @first
                @second.member
                @factory<string>(1, "x")
                export default class C {}
                """,
                ["TS", "class"]),
            new(
                "ts-export-before-and-after-decorators",
                ScriptKind.TS,
                """
                export @beforeDefault default class First {}
                export default @afterDefault class Second {}
                """,
                ["TS", "class"]),
            new(
                "ts-decorator-call-and-member-chain",
                ScriptKind.TS,
                "@service.factory<string>(1).configure().run\nclass C {}",
                ["TS", "class"]),
            new(
                "ts-computed-property-boundary",
                ScriptKind.TS,
                """
                @sealed
                class C {
                  @member
                  [computed](): number { return 1; }
                  @field
                  [key]: string;
                }
                """,
                ["TS", "class"]),
            new(
                "ts-decorated-class-expression",
                ScriptKind.TS,
                "const C = @decorator(1) class Named { @member field = 1; };",
                ["TS", "class", "nested"]),
            new(
                "ts-nested-decorated-class-expression",
                ScriptKind.TS,
                """
                const C = @factory(class {
                  @member
                  method(@arg value: string): void {}
                }) class Outer {};
                """,
                ["TS", "class", "parameter", "nested"]),
            new(
                "ts-nested-declarations",
                ScriptKind.TS,
                """
                function outer() {
                  @service
                  class Inner {
                    @method
                    run(@input value: string) {
                      return value;
                    }
                  }
                }
                """,
                ["TS", "class", "parameter", "nested"]),
            new(
                "ts-parameter-decorator-list",
                ScriptKind.TS,
                """
                class C {
                  constructor(
                    @inject("token") public readonly service: Service,
                    @optional @inject("other") protected other?: Other,
                  ) {}
                  method(@first @second(value) input: string, @rest ...items: number[]) {}
                }
                """,
                ["TS", "class", "parameter"]),
            new(
                "ts-arrow-parameter-decorator",
                ScriptKind.TS,
                "const fn = (@dec x: number): number => x;",
                ["TS", "parameter", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "ts-await-decorator-recovery",
                ScriptKind.TS,
                """
                async function outer() {
                  @await(1)
                  class C {}
                }
                """,
                ["TS", "class", "nested", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "ts-decorated-classes-in-array",
                ScriptKind.TS,
                """
                const classes = [
                  @first class A { @m method(@p x: number) {} },
                  @second() class B {}
                ];
                """,
                ["TS", "class", "parameter", "nested"]),
            new(
                "ts-utf8-offsets",
                ScriptKind.TS,
                """
                /* é漢 */ @外层("值")
                class 类型 {
                  @成员
                  méthode(@参数 valeur: string) {}
                }
                """,
                ["TS", "class", "parameter"]),
            new(
                "tsx-decorated-component",
                ScriptKind.TSX,
                """
                @component
                class View {
                  @state
                  count = 0;

                  @render
                  render(@context ctx: RenderContext) {
                    return <section data-count={this.count}>{ctx.label}</section>;
                  }
                }
                """,
                ["TSX", "class", "parameter"]),
            new(
                "tsx-decorated-class-expression-in-jsx",
                ScriptKind.TSX,
                """
                const element = (
                  <View
                    content={@factory(class {
                      @item
                      render(@arg value: string) {
                        return <span>{value}</span>;
                      }
                    }) class {}}
                  />
                );
                """,
                ["TSX", "class", "parameter", "nested"]),
            new(
                "tsx-generic-decorator",
                ScriptKind.TSX,
                """
                @factory<string>()
                class C {
                  @member
                  method(@arg value: string) {
                    return <div>{value}</div>;
                  }
                }
                """,
                ["TSX", "class", "parameter"]),
            new(
                "js-class-and-parameter-decorators",
                ScriptKind.JS,
                """
                @legacy
                class C {
                  @member
                  method(@param value) {
                    return value;
                  }
                }
                """,
                ["JS", "class", "parameter"],
                MinimumJSDiagnostics: 0),
            new(
                "js-decorator-in-object-literal",
                ScriptKind.JS,
                "const o = { @dec method() {} };",
                ["JS", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "js-illegal-function-decorator",
                ScriptKind.JS,
                "@dec\nfunction f() {}",
                ["JS", "recovery"],
                MinimumJSDiagnostics: 1),
            new(
                "recovery-missing-decorator-expression",
                ScriptKind.TS,
                "@\nclass C {}",
                ["TS", "class", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-invalid-decorated-target",
                ScriptKind.TS,
                "const value = @dec 42;",
                ["TS", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-trailing-property-decorator",
                ScriptKind.TS,
                "class C { value @late = 1; }",
                ["TS", "class", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-missing-parameter-name",
                ScriptKind.TS,
                "class C { method(@dec) {} }",
                ["TS", "class", "parameter", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-unterminated-decorator-call",
                ScriptKind.TS,
                "@dec(1,\nclass C {}",
                ["TS", "class", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-nested-parameter",
                ScriptKind.TS,
                "@outer(class { @inner m(@ x: number) {} })\nclass C {}",
                ["TS", "class", "parameter", "nested", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
            new(
                "recovery-field-missing-decorator",
                ScriptKind.TS,
                "class C { field = @; }",
                ["TS", "class", "recovery"],
                AllowParseDiagnostics: true,
                MinimumParseDiagnostics: 1),
        ];
    }

    private static void VerifyCaseCoverage(CaseSpec[] cases)
    {
        foreach (string required in new[] { "TS", "TSX", "JS", "class", "parameter", "nested", "recovery" })
        {
            Require(
                cases.Any(testCase => testCase.Tags.Contains(required, StringComparer.Ordinal)),
                $"Verification cases must cover '{required}'.");
        }
    }

    private static async Task<List<OracleCaseResult>> RunGoOracleAsync(
        string internalDirectory,
        string oraclePath,
        CaseSpec[] cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-decorators-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            OracleInput[] inputs = cases
                .Select(testCase => new OracleInput(
                    testCase.Name,
                    testCase.Source,
                    testCase.Kind.ToString()))
                .ToArray();
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(inputs, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string parserDirectory = Path.Combine(internalDirectory, "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_decorators_oracle_test.go")] = oraclePath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(overlay, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = ResolveGoExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSDecoratorsOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_DECORATORS_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_DECORATORS_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go decorator oracle process.");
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
                throw new TimeoutException("The Go decorator oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"The Go decorator oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(outputPath), "The Go decorator oracle did not emit its output file.");
            string json = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<OracleCaseResult>>(json, JsonOptions)
                ?? throw new InvalidDataException("The Go decorator oracle returned no results.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string ResolveGoExecutable()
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

    private static ParseOutcome ParseCase(CaseSpec testCase)
    {
        try
        {
            string virtualFileName = testCase.Kind switch
            {
                ScriptKind.JS => "/oracle/input.js",
                ScriptKind.JSX => "/oracle/input.jsx",
                ScriptKind.TSX => "/oracle/input.tsx",
                _ => "/oracle/input.ts",
            };
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(virtualFileName),
                PathKey = new PathKey(virtualFileName),
            };
            SourceFile source = Parser.ParseSourceFile(options, testCase.Source, testCase.Kind);
            var nodes = new List<NodeRecord>(64);
            var seen = new HashSet<Node>(ReferenceEqualityComparer.Instance);
            (int treeCount, bool parentsValid) = CollectNode(
                source,
                expectedParent: null,
                depth: 0,
                childIndex: 0,
                seen,
                nodes);
            var diagnostics = new List<string>();
            VerifyDecoratorIdentity(source, diagnostics);
            return new ParseOutcome(
                new OracleCaseResult
                {
                    Name = testCase.Name,
                    Ok = true,
                    ScriptKind = (int)source.ScriptKind,
                    LanguageVariant = (int)source.LanguageVariant,
                    SourceFlags = unchecked((uint)source.Flags),
                    Nodes = nodes,
                    Diagnostics = CollectDiagnostics(source.Diagnostics()),
                    JsDiagnostics = CollectDiagnostics(source.JSDiagnostics()),
                    JsdocDiagnostics = CollectDiagnostics(source.JSDocDiagnostics()),
                    IdentifierCount = source.IdentifierCount,
                    NodeCount = source.NodeCount,
                    TextCount = source.TextCount,
                    TreeCount = treeCount,
                    ParentsValid = parentsValid,
                },
                diagnostics.Count == 0 ? null : string.Join("; ", diagnostics));
        }
        catch (Exception exception)
        {
            return new ParseOutcome(null, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    private static (int Count, bool ParentsValid) CollectNode(
        Node node,
        Node? expectedParent,
        int depth,
        int childIndex,
        HashSet<Node> seen,
        List<NodeRecord> nodes)
    {
        bool parentsValid = seen.Add(node) && ReferenceEquals(node.Parent, expectedParent);

        var record = new NodeRecord
        {
            Depth = depth,
            ChildIndex = childIndex,
            Kind = node.KindValue(),
            KindName = node.KindString(),
            Pos = node.Pos(),
            End = node.End(),
            Flags = unchecked((uint)node.Flags),
        };
        switch (node)
        {
            case Identifier identifier:
                record.Text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                record.Text = privateIdentifier.Text;
                break;
            case StringLiteral stringLiteral:
                record.Text = stringLiteral.Text;
                record.TokenFlags = unchecked((uint)(int)stringLiteral.TokenFlags);
                break;
            case NumericLiteral numericLiteral:
                record.Text = numericLiteral.Text;
                record.TokenFlags = unchecked((uint)(int)numericLiteral.TokenFlags);
                break;
            case BigIntLiteral bigIntLiteral:
                record.Text = bigIntLiteral.Text;
                record.TokenFlags = unchecked((uint)(int)bigIntLiteral.TokenFlags);
                break;
            case RegularExpressionLiteral regexLiteral:
                record.Text = regexLiteral.Text;
                record.TokenFlags = unchecked((uint)(int)regexLiteral.TokenFlags);
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                record.Text = templateLiteral.Text;
                record.TokenFlags = unchecked((uint)(int)templateLiteral.TokenFlags);
                record.TemplateFlags = unchecked((uint)(int)templateLiteral.TemplateFlags);
                break;
        }

        nodes.Add(record);
        int count = 1;
        int ordinal = 0;
        node.ForEachChild(child =>
        {
            (int childCount, bool childParentsValid) = CollectNode(
                child,
                node,
                depth + 1,
                ordinal,
                seen,
                nodes);
            count += childCount;
            parentsValid = parentsValid && childParentsValid;
            ordinal++;
            return false;
        });
        return (count, parentsValid);
    }

    private static void VerifyDecoratorIdentity(Node root, List<string> diagnostics)
    {
        int decoratorCount = 0;
        int decoratedContextCount = 0;
        var stack = new System.Collections.Generic.Stack<Node>();
        stack.Push(root);
        while (stack.Count != 0)
        {
            Node node = stack.Pop();
            if ((node.Flags & NodeFlags.DecoratorContext) != 0)
            {
                decoratedContextCount++;
            }

            if (node is Decorator decorator)
            {
                decoratorCount++;
                if (decorator.Expression is null)
                {
                    diagnostics.Add("decorator has no expression");
                }
                else if (!ReferenceEquals(decorator.Expression.Parent, decorator))
                {
                    diagnostics.Add("decorator expression has an invalid parent");
                }

                Node? owner = decorator.Parent;
                ModifierList? modifiers = owner is null ? null : NodeAccessors.Modifiers(owner);
                if (modifiers?.Nodes is null
                    || !modifiers.Nodes.Any(candidate => ReferenceEquals(candidate, decorator)))
                {
                    diagnostics.Add("decorator is not present in its owner's modifier list");
                }
                else
                {
                    if ((modifiers.ModifierFlags & ModifierFlags.Decorator) == 0)
                    {
                        diagnostics.Add("owner modifier flags do not include Decorator");
                    }

                    if (AstHelpers.ModifiersToFlags(modifiers.Nodes) != modifiers.ModifierFlags)
                    {
                        diagnostics.Add("owner modifier flags do not match its modifier nodes");
                    }
                }
            }

            var children = new List<Node>();
            node.ForEachChild(child =>
            {
                children.Add(child);
                return false;
            });
            for (int index = children.Count - 1; index >= 0; index--)
            {
                stack.Push(children[index]);
            }
        }

        if (decoratorCount == 0)
        {
            diagnostics.Add("case produced no decorator node");
        }

        if (decoratedContextCount == 0)
        {
            diagnostics.Add("case produced no DecoratorContext flag");
        }
    }

    private static List<DiagnosticRecord> CollectDiagnostics(Diagnostic[]? diagnostics)
    {
        var records = new List<DiagnosticRecord>(diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return records;
        }

        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic is null)
            {
                continue;
            }

            records.Add(new DiagnosticRecord
            {
                Code = diagnostic.Code(),
                Pos = diagnostic.Pos(),
                End = diagnostic.End(),
                Category = (int)diagnostic.Category(),
                Source = diagnostic.Source() ?? string.Empty,
                MessageKey = diagnostic.MessageKey().Value,
                Message = diagnostic.Localize(null),
            });
        }

        return records;
    }

    private static void CompareResults(
        OracleCaseResult expected,
        OracleCaseResult actual,
        List<string> differences)
    {
        CompareScalar(differences, "ok", expected.Ok, actual.Ok);
        CompareScalar(differences, "error", expected.Error, actual.Error);
        CompareScalar(differences, "scriptKind", expected.ScriptKind, actual.ScriptKind);
        CompareScalar(differences, "languageVariant", expected.LanguageVariant, actual.LanguageVariant);
        CompareScalar(differences, "sourceFlags", expected.SourceFlags, actual.SourceFlags);
        CompareScalar(differences, "identifierCount", expected.IdentifierCount, actual.IdentifierCount);
        CompareScalar(differences, "nodeCount", expected.NodeCount, actual.NodeCount);
        CompareScalar(differences, "textCount", expected.TextCount, actual.TextCount);
        CompareScalar(differences, "treeCount", expected.TreeCount, actual.TreeCount);
        CompareScalar(differences, "parentsValid", expected.ParentsValid, actual.ParentsValid);

        if (expected.Nodes.Count != actual.Nodes.Count)
        {
            differences.Add($"node array length {expected.Nodes.Count} != {actual.Nodes.Count}");
        }

        int nodeCount = Math.Min(expected.Nodes.Count, actual.Nodes.Count);
        for (int index = 0; index < nodeCount; index++)
        {
            NodeRecord left = expected.Nodes[index];
            NodeRecord right = actual.Nodes[index];
            string prefix = $"node[{index}] {left.KindName}@{left.Pos}:{left.End}";
            CompareScalar(differences, prefix + ".depth", left.Depth, right.Depth);
            CompareScalar(differences, prefix + ".childIndex", left.ChildIndex, right.ChildIndex);
            CompareScalar(differences, prefix + ".kind", left.Kind, right.Kind);
            CompareScalar(differences, prefix + ".kindName", left.KindName, right.KindName);
            CompareScalar(differences, prefix + ".pos", left.Pos, right.Pos);
            CompareScalar(differences, prefix + ".end", left.End, right.End);
            CompareScalar(differences, prefix + ".flags", left.Flags, right.Flags);
            CompareScalar(differences, prefix + ".text", left.Text, right.Text);
            CompareScalar(differences, prefix + ".tokenFlags", left.TokenFlags, right.TokenFlags);
            CompareScalar(differences, prefix + ".templateFlags", left.TemplateFlags, right.TemplateFlags);
        }

        CompareDiagnostics(differences, "diagnostic", expected.Diagnostics, actual.Diagnostics);
        CompareDiagnostics(differences, "jsDiagnostic", expected.JsDiagnostics, actual.JsDiagnostics);
        CompareDiagnostics(differences, "jsdocDiagnostic", expected.JsdocDiagnostics, actual.JsdocDiagnostics);
    }

    private static void CompareDiagnostics(
        List<string> differences,
        string label,
        List<DiagnosticRecord> expected,
        List<DiagnosticRecord> actual)
    {
        if (expected.Count != actual.Count)
        {
            differences.Add($"{label} count {expected.Count} != {actual.Count}");
        }

        int count = Math.Min(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            DiagnosticRecord left = expected[index];
            DiagnosticRecord right = actual[index];
            string prefix = $"{label}[{index}]";
            CompareScalar(differences, prefix + ".code", left.Code, right.Code);
            CompareScalar(differences, prefix + ".pos", left.Pos, right.Pos);
            CompareScalar(differences, prefix + ".end", left.End, right.End);
            CompareScalar(differences, prefix + ".category", left.Category, right.Category);
            CompareScalar(differences, prefix + ".source", left.Source, right.Source);
            CompareScalar(differences, prefix + ".messageKey", left.MessageKey, right.MessageKey);
            CompareScalar(differences, prefix + ".message", left.Message, right.Message);
        }
    }

    private static void CompareScalar<T>(List<string> differences, string label, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            differences.Add($"{label} expected {Format(expected)} got {Format(actual)}");
        }
    }

    private static string Format<T>(T value)
    {
        return value switch
        {
            null => "<null>",
            string text => '"' + text + '"',
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "<null>",
        };
    }

    private static void CheckCaseEvidence(
        CaseSpec testCase,
        OracleCaseResult result,
        List<string> differences)
    {
        if (!result.ParentsValid)
        {
            differences.Add("C# parent identity validation failed");
        }

        if (result.TreeCount != result.Nodes.Count)
        {
            differences.Add($"C# tree count {result.TreeCount} != node array {result.Nodes.Count}");
        }

        if (!testCase.AllowParseDiagnostics && result.Diagnostics.Count != 0)
        {
            differences.Add($"unexpected parse diagnostics: {result.Diagnostics.Count}");
        }

        if (testCase.MinimumParseDiagnostics > 0 && result.Diagnostics.Count < testCase.MinimumParseDiagnostics)
        {
            differences.Add(
                $"expected at least {testCase.MinimumParseDiagnostics} parse diagnostic(s), got {result.Diagnostics.Count}");
        }

        if (testCase.MinimumJSDiagnostics > 0 && result.JsDiagnostics.Count < testCase.MinimumJSDiagnostics)
        {
            differences.Add(
                $"expected at least {testCase.MinimumJSDiagnostics} JS diagnostic(s), got {result.JsDiagnostics.Count}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
