// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/parser/parser.go,
// .reference/TypeScript/tsc/internal/parser/reparser.go, and
// .reference/TypeScript/tsc/internal/ast/ast.go.
// Apache-2.0 modifications: verifies the per-parser parent visitor cache,
// parent-chain behavior, parser reuse, and the read-only Go parent oracle.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace ParentPerfVerifier;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            (string upstreamDirectory, string oracleSourcePath) = ParseArguments(args);
            int directChecks = VerifyDirectContract();
            Fixture[] fixtures = CreateFixtures();
            CSharpFixture[] csharpResults = fixtures.Select(ParseAndValidate).ToArray();
            string oracleOutput = await RunUpstreamOracleAsync(
                upstreamDirectory,
                oracleSourcePath,
                fixtures,
                CancellationToken.None);
            int comparedNodes = VerifyOracleOutput(oracleOutput, csharpResults);

            Console.Out.WriteLine(
                $"PASS parentperf: {directChecks} direct checks, {fixtures.Length} fixtures, "
                + $"{comparedNodes} Go-matched parent links");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static (string UpstreamDirectory, string OracleSourcePath) ParseArguments(string[] args)
    {
        string? upstreamDirectory = null;
        string? oracleSourcePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--upstream requires a path to tsc/internal.");
                    }

                    upstreamDirectory = args[++index];
                    break;
                case "--oracle":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--oracle requires the Go overlay test source path.");
                    }

                    oracleSourcePath = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <go test source>]");
            }
        }

        upstreamDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        oracleSourcePath ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "parentperf",
            "upstream-oracle",
            "parentperf_oracle_test.go");

        upstreamDirectory = Path.GetFullPath(upstreamDirectory);
        oracleSourcePath = Path.GetFullPath(oracleSourcePath);
        Require(Directory.Exists(upstreamDirectory), $"Upstream internal directory not found: {upstreamDirectory}");
        Require(
            File.Exists(Path.Combine(upstreamDirectory, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        Require(File.Exists(oracleSourcePath), $"Go overlay oracle source not found: {oracleSourcePath}");
        string? tscRoot = Directory.GetParent(upstreamDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return (upstreamDirectory, oracleSourcePath);
    }

    private static int VerifyDirectContract()
    {
        int checks = 0;

        void True(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false.");
            }
        }

        void False(bool condition, string name) => True(!condition, name);

        void Same(Node? expected, Node? actual, string name)
        {
            checks++;
            if (!ReferenceEquals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: node identity differs.");
            }
        }

        void SameReference(object? expected, object? actual, string name)
        {
            checks++;
            if (!ReferenceEquals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: reference identity differs.");
            }
        }

        var factory = new NodeFactory();
        Node Identifier(string text) => factory.NewIdentifier(text);
        Node Block(params Node[] statements) => factory.NewBlock(factory.NewNodeList(statements), false);

        var first = new Parser();
        var second = new Parser();
        Visitor firstVisitor = first.SetParentFromContextVisitor;
        Visitor secondVisitor = second.SetParentFromContextVisitor;
        True(firstVisitor is not null, "first parser has cached visitor");
        True(secondVisitor is not null, "second parser has cached visitor");
        SameReference(firstVisitor, first.SetParentFromContextVisitor, "first parser reuses cached visitor");
        SameReference(secondVisitor, second.SetParentFromContextVisitor, "second parser reuses cached visitor");
        False(ReferenceEquals(firstVisitor, secondVisitor), "parsers do not share a visitor delegate");
        SameReference(first, firstVisitor!.Target, "first visitor targets first parser");
        SameReference(second, secondVisitor!.Target, "second visitor targets second parser");
        True(firstVisitor.Method.Name == nameof(Parser.SetParentFromContext), "visitor targets SetParentFromContext");
        True(secondVisitor.Method.Name == nameof(Parser.SetParentFromContext), "second visitor targets SetParentFromContext");

        Node leaf = Identifier("leaf");
        Node statement = factory.NewExpressionStatement(leaf);
        Node parent = Block(statement);
        first.OverrideParentInImmediateChildren(parent);
        Same(parent, statement.Parent, "statement parent is immediate parent");
        Same(null, leaf.Parent, "grandchild is not linked by outer override");
        Same(null, first.CurrentParent, "current parent cleared after override");
        first.OverrideParentInImmediateChildren(statement);
        Same(statement, leaf.Parent, "inner override links immediate child");
        Same(null, first.CurrentParent, "current parent cleared after inner override");
        SameReference(firstVisitor, first.SetParentFromContextVisitor, "override reuses cached visitor");

        Node firstMarker = Identifier("firstMarker");
        Node secondMarker = Identifier("secondMarker");
        Node firstChild = Identifier("firstChild");
        Node secondChild = Identifier("secondChild");
        first.CurrentParent = firstMarker;
        second.CurrentParent = secondMarker;
        False(first.SetParentFromContextVisitor(firstChild), "first visitor continues traversal");
        False(second.SetParentFromContextVisitor(secondChild), "second visitor continues traversal");
        Same(firstMarker, firstChild.Parent, "first visitor uses first parent slot");
        Same(secondMarker, secondChild.Parent, "second visitor uses second parent slot");
        first.CurrentParent = null;
        second.CurrentParent = null;

        first.InitializeState("const first = 1;", ScriptKind.TS);
        SameReference(firstVisitor, first.SetParentFromContextVisitor, "parser state reset keeps cached visitor");
        first.InitializeState("const second = 2;", ScriptKind.JS);
        SameReference(firstVisitor, first.SetParentFromContextVisitor, "second parser state reset keeps cached visitor");
        False(ReferenceEquals(firstVisitor, second.SetParentFromContextVisitor), "reset does not share visitor across parsers");

        Node outerChild = Identifier("outerChild");
        Node sentinelParent = Identifier("sentinelParent");
        outerChild.Parent = sentinelParent;
        Node innerChild = Identifier("innerChild");
        Node innerParent = factory.NewExpressionStatement(innerChild);
        var reentrant = new ReentrantNode(first, innerParent, outerChild);
        first.OverrideParentInImmediateChildren(reentrant);
        Same(innerParent, innerChild.Parent, "nested override links its own immediate child");
        Same(null, outerChild.Parent, "nested override clears upstream single parent slot for outer visitor");
        Same(null, first.CurrentParent, "current parent cleared after reentrant override");

        Node errorLeaf = Identifier("errorLeaf");
        Node errorStatement = factory.NewExpressionStatement(errorLeaf);
        Node finished = Block(errorStatement);
        first.HasParseError = true;
        Node returned = first.FinishNodeWithEnd(finished, 4, 12);
        Same(finished, returned, "finish returns the completed node");
        True(finished.Loc == new TextRange(4, 12), "finish assigns UTF-8 range");
        True((finished.Flags & NodeFlags.ThisNodeHasError) != 0, "finish applies parse-error flag");
        False(first.HasParseError, "finish consumes parse-error flag");
        Same(finished, errorStatement.Parent, "finish links immediate child parent");
        Same(null, first.CurrentParent, "finish clears current parent");

        return checks;
    }

    private static Fixture[] CreateFixtures() =>
    [
        new Fixture(
            "declarations.ts",
            "interface Box<T> { readonly value: T; map<U>(transform: (value: T) => U): Box<U>; }\n"
            + "class Counter<T extends number> {\n"
            + "  #value: T;\n"
            + "  constructor(value: T) { this.#value = value; }\n"
            + "  get value(): T { return this.#value; }\n"
            + "  async map<U>(transform: (value: T) => U): Promise<U> { return transform(this.#value); }\n"
            + "}\n"
            + "const counter: Counter<number> = new Counter(1);\n"
            + "const result = counter?.map(value => value + 1);\n",
            ScriptKind.TS),
        new Fixture(
            "components.tsx",
            "const view = <T,>(props: { title: string; items: T[] }) => (\n"
            + "  <section data-title={props.title}>\n"
            + "    <Header title={props.title} />\n"
            + "    {props.items.map((item, index) => <span key={index}>{item}</span>)}\n"
            + "  </section>\n"
            + ");\n",
            ScriptKind.TSX),
        new Fixture(
            "fragment.jsx",
            "export function View({ items }) {\n"
            + "  return <><h1>Items</h1>{items.map(item => <li key={item.id}>{item.name}</li>)}</>;\n"
            + "}\n",
            ScriptKind.JSX),
        new Fixture(
            "script.js",
            "function label(entry) { return entry.name; }\n"
            + "const config = { label };\n",
            ScriptKind.JS),
        new Fixture(
            "data.json",
            "{\"name\":\"parentperf\",\"items\":[1,true,null,{\"nested\":[\"a\",\"b\"]}]}\n",
            ScriptKind.JSON),
        new Fixture(
            "recovery.tsx",
            "const pick = <T,>(value: T): T => value;\n"
            + "const node = <div><span />{pick(1)}</div>;\n"
            + "const recovered = <section><span></section>;\n",
            ScriptKind.TSX),
    ];

    private static CSharpFixture ParseAndValidate(Fixture fixture)
    {
        var fileName = new RootedFilePath(fixture.FileName);
        var options = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = new PathKey(fixture.FileName),
            ExternalModuleIndicatorOptions = default,
        };
        SourceFile source = Parser.ParseSourceFile(options, fixture.Text, fixture.ScriptKind);
        List<NodeRecord> nodes = TraverseAndValidate(source, fixture.Name);
        return new CSharpFixture(fixture.Name, nodes);
    }

    private static List<NodeRecord> TraverseAndValidate(SourceFile source, string fixtureName)
    {
        var nodes = new List<NodeRecord>();
        var indexes = new Dictionary<Node, int>();

        void Visit(Node node, Node? expectedParent)
        {
            int index = nodes.Count;
            Require(indexes.TryAdd(node, index), $"{fixtureName}: node visited more than once at {index}.");
            Require(
                ReferenceEquals(node.Parent, expectedParent),
                $"{fixtureName}: parent link mismatch at node {index} ({node.Kind}).");
            int parentIndex = -1;
            if (node.Parent is not null)
            {
                Require(
                    indexes.TryGetValue(node.Parent, out parentIndex),
                    $"{fixtureName}: parent was not indexed before node {index}.");
            }

            nodes.Add(new NodeRecord((int)node.Kind, node.Pos(), node.End(), parentIndex, true));
            node.ForEachChild(child =>
            {
                Visit(child, node);
                return false;
            });
        }

        Visit(source, null);
        Require(nodes.Count > 1, $"{fixtureName}: expected a non-empty syntax tree.");
        return nodes;
    }

    private static async Task<string> RunUpstreamOracleAsync(
        string upstreamDirectory,
        string oracleSourcePath,
        Fixture[] fixtures,
        CancellationToken cancellationToken)
    {
        string tscRoot = Directory.GetParent(upstreamDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parentperf-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string virtualTestPath = Path.Combine(
                upstreamDirectory,
                "parser",
                "zz_parentperf_oracle_test.go");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string oracleOutputPath = Path.Combine(temporaryDirectory, "oracle.json");
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string overlay = JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, string>>
            {
                ["Replace"] = new() { [virtualTestPath] = oracleSourcePath },
            });
            await File.WriteAllTextAsync(overlayPath, overlay, utf8, cancellationToken);
            string input = JsonSerializer.Serialize(
                fixtures.Select(fixture => new
                {
                    name = fixture.Name,
                    text = fixture.Text,
                    scriptKind = (int)fixture.ScriptKind,
                    fileName = fixture.FileName,
                    force = false,
                    jsx = false,
                }).ToArray());
            await File.WriteAllTextAsync(inputPath, input, utf8, cancellationToken);

            string goExecutable = ResolveGo1274Executable();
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
            startInfo.ArgumentList.Add("-mod=readonly");
            startInfo.ArgumentList.Add("-overlay=" + overlayPath);
            startInfo.ArgumentList.Add("-run=^TestParentPerfOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["TSCS_PARENTPERF_INPUT"] = inputPath;
            startInfo.Environment["TSCS_PARENTPERF_OUT"] = oracleOutputPath;
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go parent oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go parent oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go parent oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(oracleOutputPath), "Upstream Go parent oracle did not emit its output file.");
            return await File.ReadAllTextAsync(oracleOutputPath, cancellationToken);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static int VerifyOracleOutput(string oracleOutput, CSharpFixture[] csharpResults)
    {
        GoFixture[] goResults = JsonSerializer.Deserialize<GoFixture[]>(
            oracleOutput,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Go oracle returned no fixture data.");
        Require(goResults.Length == csharpResults.Length, "Go oracle fixture count differs.");
        int comparedNodes = 0;
        for (int fixtureIndex = 0; fixtureIndex < csharpResults.Length; fixtureIndex++)
        {
            GoFixture go = goResults[fixtureIndex];
            CSharpFixture csharp = csharpResults[fixtureIndex];
            Require(go.Name == csharp.Name, $"Go fixture order differs at {fixtureIndex}: {go.Name} != {csharp.Name}.");
            Require(go.Nodes.Length == csharp.Nodes.Count,
                $"{csharp.Name}: Go has {go.Nodes.Length} nodes, C# has {csharp.Nodes.Count}."
                + $"\nC#: {FormatNodeRecords(csharp.Nodes)}"
                + $"\nGo: {FormatGoNodes(go.Nodes)}");
            for (int nodeIndex = 0; nodeIndex < csharp.Nodes.Count; nodeIndex++)
            {
                GoNode goNode = go.Nodes[nodeIndex];
                NodeRecord csNode = csharp.Nodes[nodeIndex];
                Require(goNode.LinkCorrect,
                    $"{csharp.Name}: Go parent link was not the expected parent at node {nodeIndex}.");
                Require(
                    goNode.Kind == csNode.Kind &&
                    goNode.Pos == csNode.Pos &&
                    goNode.End == csNode.End &&
                    goNode.Parent == csNode.ParentIndex &&
                    goNode.LinkCorrect == csNode.LinkCorrect,
                    $"{csharp.Name}: Go/C# parent record differs at node {nodeIndex}.");
                comparedNodes++;
            }
        }

        return comparedNodes;
    }

    private static string FormatNodeRecords(List<NodeRecord> nodes) =>
        string.Join(", ", nodes.Select(node => $"{node.Kind}@{node.Pos}..{node.End}^p{node.ParentIndex}"));

    private static string FormatGoNodes(GoNode[] nodes) =>
        string.Join(", ", nodes.Select(node => $"{node.Kind}@{node.Pos}..{node.End}^p{node.Parent}"));

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        return "go";
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class ReentrantNode(Parser parser, Node innerParent, Node outerChild) : Node
    {
        public override bool ForEachChild(Visitor visitor)
        {
            parser.OverrideParentInImmediateChildren(innerParent);
            return visitor(outerChild);
        }
    }

    private sealed record Fixture(string Name, string Text, ScriptKind ScriptKind)
    {
        public string FileName { get; } = "/parentperf/" + Name;
    }

    private sealed record NodeRecord(int Kind, int Pos, int End, int ParentIndex, bool LinkCorrect);

    private sealed record CSharpFixture(string Name, List<NodeRecord> Nodes);

    private sealed record GoNode(int Kind, int Pos, int End, int Parent, bool LinkCorrect);

    private sealed record GoFixture(string Name, GoNode[] Nodes);
}
