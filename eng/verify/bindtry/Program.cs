// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (bindTryStatement).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: independent differential verifier for TypeScriptCS
// BindTryStatement using the pinned upstream Go binder implementation.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace BindTryVerifier;

internal static class Program
{
    private static readonly Scenario[] Scenarios =
    [
        new("try-catch-mutations", "try { x = 1; } catch (e) { y = 2; }", "top"),
        new("try-finally-mutations", "try { x = 1; } finally { y = 2; }", "return"),
        new(
            "try-catch-finally-mutations",
            "try { x = 1; } catch (e) { y = 2; } finally { z = 3; }",
            "outer-return"),
        new(
            "returns-all-exits",
            "try { if (flag) return 1; x = 2; } catch (e) { return 3; } finally { z = 4; }",
            "outer-return"),
        new("throw-finally", "try { throw e; } finally { x = 1; }", "outer-return"),
        new("finally-return", "try { x = 1; } finally { return 2; }", "outer-return"),
        new("finally-throw", "try { x = 1; } finally { throw e; }", "outer-return"),
        new("break-finally", "try { break outer; } finally { x = 1; }", "loop-label"),
        new(
            "break-continue-finally",
            "try { if (flag) { break outer; } while (flag) { continue outer; } } finally { y = 2; }",
            "loop-label"),
        new(
            "unreachable-after-return",
            "try { x = 1; return x; } finally { y = 2; }",
            "outer-return"),
        new(
            "catch-return-no-finally",
            "try { return 1; } catch (e) { return 2; }",
            "return"),
        new(
            "throw-catch-finally",
            "try { throw e; } catch { y = 2; } finally { z = 3; }",
            "outer-return"),
        new("empty-all", "try {} catch {} finally {}", "top"),
        new("finally-break", "try { x = 1; } finally { break outer; }", "loop-label"),
        new(
            "catch-continue-finally",
            "try { continue outer; } catch { x = 1; } finally { y = 2; }",
            "loop-label"),
        new(
            "catch-break-no-finally",
            "try { x = 1; } catch (e) { break outer; }",
            "loop-label"),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            var captures = new List<ScenarioCapture>(Scenarios.Length);
            var candidate = new StringBuilder();
            foreach (Scenario scenario in Scenarios)
            {
                ScenarioCapture capture = VerifyCandidate(scenario);
                captures.Add(capture);
                candidate.Append(capture.Transcript);
            }

            string oracle = RunGoOracle(upstreamDirectory, Scenarios);
            int lines = CompareTranscripts(oracle, candidate.ToString());
            int reduceLabels = captures.Sum(static capture => capture.ReduceCount);
            Console.WriteLine(
                $"PASS bindtry: {Scenarios.Length} Go-oracle graph comparisons, {lines} transcript lines, "
                + $"{reduceLabels} ReduceLabel nodes, and context restoration/break/return invariants verified");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] != "--upstream" || index + 1 >= args.Length)
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal/binder>");
            }

            explicitPath = args[++index];
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "binder"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal", "binder"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "binder.go")) &&
                File.Exists(Path.Combine(fullPath, "nameresolver.go")) &&
                File.Exists(Path.Combine(fullPath, "referenceresolver.go")))
            {
                return fullPath;
            }
        }

        throw new FileNotFoundException(
            "Upstream binder files binder.go, nameresolver.go, and referenceresolver.go were not found.");
    }

    private static ScenarioCapture VerifyCandidate(Scenario scenario)
    {
        RootedFilePath fileName = TsPath.RootedFilePathFromNormalized("/fixture.ts");
        var parseOptions = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(fileName.AsPath()),
        };
        SourceFile sourceFile = Parser.ParseSourceFile(parseOptions, scenario.Source, ScriptKind.TS);
        Diagnostic[]? parseDiagnostics = sourceFile.Diagnostics();
        Require(
            parseDiagnostics is null || parseDiagnostics.Length == 0,
            $"{scenario.Name}: fixture must parse without diagnostics");
        Node[]? statements = sourceFile.Statements?.Nodes;
        Require(
            statements is { Length: 1 } && statements[0].Kind == Kind.TryStatement,
            $"{scenario.Name}: expected one parsed TryStatement");
        Node statement = statements![0];

        var binder = new Binder
        {
            File = sourceFile,
        };
        binder.UnreachableFlow = binder.NewFlowNode(FlowFlags.Unreachable);
        FlowNode startFlow = binder.NewFlowNode(FlowFlags.Start);
        binder.CurrentFlow = startFlow;
        binder.Container = sourceFile.AsNode();
        binder.BlockScopeContainer = sourceFile.AsNode();

        ActiveLabel? activeLabel = null;
        FlowNode? outerBreak = null;
        FlowNode? outerContinue = null;
        switch (scenario.Context)
        {
            case "top":
                break;
            case "return":
                binder.CurrentReturnTarget = binder.CreateBranchLabel();
                break;
            case "outer":
                binder.CurrentExceptionTarget = binder.CreateBranchLabel();
                break;
            case "outer-return":
                binder.CurrentReturnTarget = binder.CreateBranchLabel();
                binder.CurrentExceptionTarget = binder.CreateBranchLabel();
                break;
            case "loop-label":
                binder.CurrentBreakTarget = binder.CreateBranchLabel();
                binder.CurrentContinueTarget = binder.CreateLoopLabel();
                outerBreak = binder.CreateBranchLabel();
                outerContinue = binder.CreateLoopLabel();
                activeLabel = new ActiveLabel
                {
                    Name = "outer",
                    BreakTargetLabel = outerBreak,
                    ContinueTargetLabel = outerContinue,
                    Referenced = false,
                };
                binder.ActiveLabelList = activeLabel;
                break;
            default:
                throw new InvalidOperationException($"Unknown scenario context '{scenario.Context}'.");
        }

        FlowNode? expectedReturn = binder.CurrentReturnTarget;
        FlowNode? expectedException = binder.CurrentExceptionTarget;
        FlowNode? expectedBreak = binder.CurrentBreakTarget;
        FlowNode? expectedContinue = binder.CurrentContinueTarget;
        NodeAccessors.FlowNodeData(statement)!.FlowNode = binder.CurrentFlow;
        binder.BindTryStatement(statement);

        Require(ReferenceEquals(binder.CurrentReturnTarget, expectedReturn), $"{scenario.Name}: return target was not restored");
        Require(ReferenceEquals(binder.CurrentExceptionTarget, expectedException), $"{scenario.Name}: exception target was not restored");
        Require(ReferenceEquals(binder.CurrentBreakTarget, expectedBreak), $"{scenario.Name}: break target was not restored");
        Require(ReferenceEquals(binder.CurrentContinueTarget, expectedContinue), $"{scenario.Name}: continue target was not restored");
        Require(ReferenceEquals(binder.ActiveLabelList, activeLabel), $"{scenario.Name}: active label list was not restored");

        ScenarioCapture capture = CaptureTranscript(scenario.Name, binder, startFlow, statement);
        VerifyInvariants(scenario.Name, binder, activeLabel, outerBreak, outerContinue, capture);
        return capture;
    }

    private static ScenarioCapture CaptureTranscript(
        string name,
        Binder binder,
        FlowNode startFlow,
        Node statement)
    {
        var nodes = new List<Node>();
        CollectNodes(statement, nodes);
        var roots = new List<FlowNode?>
        {
            binder.UnreachableFlow,
            startFlow,
            binder.CurrentFlow,
            binder.CurrentReturnTarget,
            binder.CurrentExceptionTarget,
            binder.CurrentBreakTarget,
            binder.CurrentContinueTarget,
        };
        for (ActiveLabel? label = binder.ActiveLabelList; label is not null; label = label.Next)
        {
            roots.Add(label.BreakTargetLabel);
            roots.Add(label.ContinueTargetLabel);
        }

        foreach (Node node in nodes)
        {
            roots.Add(NodeAccessors.FlowNodeData(node)?.FlowNode);
        }

        var ids = new Dictionary<FlowNode, int>();
        var flows = new List<FlowNode>();
        void VisitList(FlowList? list)
        {
            for (; list is not null; list = list.Next)
            {
                Visit(list.Flow);
            }
        }

        void Visit(FlowNode? flow)
        {
            if (flow is null || ids.ContainsKey(flow))
            {
                return;
            }

            ids.Add(flow, flows.Count);
            flows.Add(flow);
            Visit(flow.Antecedent);
            VisitList(flow.Antecedents);
            if ((flow.Flags & FlowFlags.ReduceLabel) != 0 && flow.Node is not null)
            {
                FlowReduceLabelData data = flow.Node.AsFlowReduceLabelData();
                Visit(data.Target);
                VisitList(data.Antecedents);
            }
        }

        foreach (FlowNode? root in roots)
        {
            Visit(root);
        }

        string FlowRef(FlowNode? flow)
        {
            if (flow is null)
            {
                return "-";
            }

            if (!ids.TryGetValue(flow, out int id))
            {
                throw new InvalidOperationException("Flow node missing from closure.");
            }

            return "#" + id.ToString(CultureInfo.InvariantCulture);
        }

        string FlowListText(FlowList? list)
        {
            var refs = new List<string>();
            for (; list is not null; list = list.Next)
            {
                refs.Add(FlowRef(list.Flow));
            }

            return refs.Count == 0 ? "-" : string.Join(',', refs);
        }

        var output = new StringBuilder();
        void WriteLine(params string[] parts)
        {
            output.Append(string.Join('\t', parts)).Append('\n');
        }

        WriteLine("scenario", name);
        WriteLine(
            "state",
            "symbols=" + binder.SymbolCount.ToString(CultureInfo.InvariantCulture),
            "hasFlowEffects=" + BoolText(binder.HasFlowEffects),
            "hasExplicitReturn=" + BoolText(binder.HasExplicitReturn));
        WriteLine(
            "roots",
            FlowRef(binder.UnreachableFlow),
            FlowRef(startFlow),
            FlowRef(binder.CurrentFlow),
            FlowRef(binder.CurrentReturnTarget),
            FlowRef(binder.CurrentExceptionTarget),
            FlowRef(binder.CurrentBreakTarget),
            FlowRef(binder.CurrentContinueTarget));
        int activeIndex = 0;
        for (ActiveLabel? label = binder.ActiveLabelList; label is not null; label = label.Next)
        {
            WriteLine(
                "active",
                activeIndex.ToString(CultureInfo.InvariantCulture),
                "name=" + label.Name,
                "referenced=" + BoolText(label.Referenced),
                "break=" + FlowRef(label.BreakTargetLabel),
                "continue=" + FlowRef(label.ContinueTargetLabel));
            activeIndex++;
        }

        for (int index = 0; index < nodes.Count; index++)
        {
            Node node = nodes[index];
            FlowNode? flow = NodeAccessors.FlowNodeData(node)?.FlowNode;
            WriteLine(
                "node",
                index.ToString(CultureInfo.InvariantCulture),
                "kind=" + ((int)node.Kind).ToString(CultureInfo.InvariantCulture),
                "flags=" + unchecked((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
                "pos=" + node.Pos().ToString(CultureInfo.InvariantCulture),
                "end=" + node.End().ToString(CultureInfo.InvariantCulture),
                "flow=" + FlowRef(flow));
        }

        int reduceCount = 0;
        for (int index = 0; index < flows.Count; index++)
        {
            FlowNode flow = flows[index];
            WriteLine(
                "flow",
                index.ToString(CultureInfo.InvariantCulture),
                "flags=" + ((uint)flow.Flags).ToString(CultureInfo.InvariantCulture),
                "nodeKind=" + (flow.Node is null ? -1 : (int)flow.Node.Kind).ToString(CultureInfo.InvariantCulture),
                "antecedent=" + FlowRef(flow.Antecedent),
                "antecedents=" + FlowListText(flow.Antecedents));
            if ((flow.Flags & FlowFlags.ReduceLabel) != 0 && flow.Node is not null)
            {
                reduceCount++;
                FlowReduceLabelData data = flow.Node.AsFlowReduceLabelData();
                WriteLine(
                    "reduce",
                    index.ToString(CultureInfo.InvariantCulture),
                    "flags=" + ((uint)data.Flags).ToString(CultureInfo.InvariantCulture),
                    "pos=" + data.Pos().ToString(CultureInfo.InvariantCulture),
                    "end=" + data.End().ToString(CultureInfo.InvariantCulture),
                    "target=" + FlowRef(data.Target),
                    "antecedents=" + FlowListText(data.Antecedents));
            }
        }

        return new ScenarioCapture(output.ToString(), reduceCount);
    }

    private static void CollectNodes(Node node, List<Node> nodes)
    {
        nodes.Add(node);
        node.ForEachChild(child =>
        {
            CollectNodes(child, nodes);
            return false;
        });
    }

    private static void VerifyInvariants(
        string name,
        Binder binder,
        ActiveLabel? activeLabel,
        FlowNode? outerBreak,
        FlowNode? outerContinue,
        ScenarioCapture capture)
    {
        switch (name)
        {
            case "returns-all-exits":
                Require(capture.ReduceCount == 3, "returns-all-exits: expected normal, return, and exception reductions");
                Require(binder.HasExplicitReturn, "returns-all-exits: explicit return state must be preserved");
                Require(!ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "returns-all-exits: normal finally path must remain reachable");
                break;
            case "unreachable-after-return":
                Require(capture.ReduceCount == 2, "unreachable-after-return: expected return and exception reductions");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "unreachable-after-return: try must end unreachable");
                Require(binder.CurrentReturnTarget?.Antecedents is not null, "unreachable-after-return: return reduce label missing");
                Require(binder.CurrentExceptionTarget?.Antecedents is not null, "unreachable-after-return: exception reduce label missing");
                break;
            case "finally-return":
                Require(capture.ReduceCount == 0, "finally-return: unreachable finally must not add reductions");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "finally-return: return in finally must end unreachable");
                Require(binder.CurrentReturnTarget?.Antecedents is not null, "finally-return: outer return target was not reached");
                break;
            case "throw-finally":
                Require(capture.ReduceCount == 1, "throw-finally: expected outer exception reduction");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "throw-finally: no normal exit must remain");
                Require(binder.CurrentExceptionTarget?.Antecedents is not null, "throw-finally: outer exception target missing reduction");
                break;
            case "catch-return-no-finally":
                Require(capture.ReduceCount == 0, "catch-return-no-finally: unexpected reduce label");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "catch-return-no-finally: current flow must be unreachable");
                Require(binder.CurrentReturnTarget?.Antecedents is not null, "catch-return-no-finally: return target missing antecedent");
                break;
            case "break-finally":
            case "finally-break":
                Require(activeLabel is { Referenced: true }, $"{name}: labeled break was not recorded");
                Require(outerBreak?.Antecedents is not null, $"{name}: break target missing antecedent");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), $"{name}: try must end unreachable");
                break;
            case "break-continue-finally":
                Require(activeLabel is { Referenced: true }, "break-continue-finally: labels were not referenced");
                Require(outerBreak?.Antecedents is not null, "break-continue-finally: break target missing antecedent");
                Require(outerContinue?.Antecedents is not null, "break-continue-finally: continue target missing antecedent");
                Require(capture.ReduceCount == 1, "break-continue-finally: expected normal reduction");
                Require(!ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "break-continue-finally: normal exit must remain reachable");
                break;
            case "catch-continue-finally":
                Require(activeLabel is { Referenced: true }, "catch-continue-finally: continue label was not referenced");
                Require(outerContinue?.Antecedents is not null, "catch-continue-finally: continue target missing antecedent");
                Require(capture.ReduceCount == 1, "catch-continue-finally: expected normal reduction");
                break;
            case "catch-break-no-finally":
                Require(activeLabel is { Referenced: true }, "catch-break-no-finally: break label was not referenced");
                Require(outerBreak?.Antecedents is not null, "catch-break-no-finally: break target missing antecedent");
                Require(capture.ReduceCount == 0, "catch-break-no-finally: unexpected reduce label");
                Require(!ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "catch-break-no-finally: normal try path must remain reachable");
                break;
            case "try-finally-mutations":
                Require(capture.ReduceCount == 1, "try-finally-mutations: expected normal reduction");
                break;
            case "try-catch-finally-mutations":
                Require(capture.ReduceCount == 2, "try-catch-finally-mutations: expected exception and normal reductions");
                break;
            case "throw-catch-finally":
                Require(capture.ReduceCount == 2, "throw-catch-finally: expected catch-exception and normal reductions");
                break;
            case "empty-all":
                Require(capture.ReduceCount == 1, "empty-all: expected normal reduction");
                break;
            case "finally-throw":
                Require(capture.ReduceCount == 0, "finally-throw: unreachable finally must not add reductions");
                Require(ReferenceEquals(binder.CurrentFlow, binder.UnreachableFlow), "finally-throw: try must end unreachable");
                break;
        }
    }

    private static string RunGoOracle(string upstreamDirectory, Scenario[] scenarios)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(upstreamDirectory, "..", ".."));
        string goSum = Path.Combine(tscRoot, "go.sum");
        Require(File.Exists(goSum), "The upstream module go.sum was not found.");

        string oracleSourceDirectory = Path.Combine(AppContext.BaseDirectory, "oracle");
        string harnessSource = Path.Combine(oracleSourceDirectory, "harness.go");
        string mainSource = Path.Combine(oracleSourceDirectory, "main.go");
        Require(File.Exists(harnessSource) && File.Exists(mainSource), "Copied bindtry oracle sources were not found.");

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-bindtry-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string binderDirectory = Path.Combine(temporaryDirectory, "binder");
        Directory.CreateDirectory(binderDirectory);
        try
        {
            foreach (string source in Directory.GetFiles(upstreamDirectory, "*.go"))
            {
                if (!source.EndsWith("_test.go", StringComparison.Ordinal))
                {
                    File.Copy(source, Path.Combine(binderDirectory, Path.GetFileName(source)));
                }
            }

            File.Copy(harnessSource, Path.Combine(binderDirectory, "harness.go"));
            File.Copy(mainSource, Path.Combine(temporaryDirectory, "main.go"));
            File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));

            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/bindtryoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Unable to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string requestJson = JsonSerializer.Serialize(new OracleRequest(scenarios), JsonOptions);
            using (var writer = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)))
            {
                writer.Write(requestJson);
            }

            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle process exceeded 60 seconds.");
            }

            process.WaitForExit();
            string output = stdoutTask.GetAwaiter().GetResult();
            string error = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                string detail = error.Trim();
                if (detail.Length > 2000)
                {
                    detail = detail[..2000];
                }

                throw new InvalidOperationException($"The Go oracle failed with exit code {process.ExitCode}: {detail}");
            }

            return output;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static int CompareTranscripts(string expectedText, string actualText)
    {
        string[] expected = NormalizeLines(expectedText);
        string[] actual = NormalizeLines(actualText);
        int shared = Math.Min(expected.Length, actual.Length);
        for (int index = 0; index < shared; index++)
        {
            if (!string.Equals(expected[index], actual[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Oracle mismatch at line {index + 1}: expected {expected[index]} but found {actual[index]}.");
            }
        }

        if (expected.Length != actual.Length)
        {
            throw new InvalidDataException(
                $"Oracle transcript length mismatch: expected {expected.Length} lines but found {actual.Length}.");
        }

        return expected.Length;
    }

    private static string[] NormalizeLines(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .TrimEnd('\n')
            .Split('\n', StringSplitOptions.None);
    }

    private static string BoolText(bool value) => value ? "true" : "false";

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record Scenario(string Name, string Source, string Context);

    private sealed record OracleRequest(Scenario[] Scenarios);

    private sealed record ScenarioCapture(string Transcript, int ReduceCount);
}
