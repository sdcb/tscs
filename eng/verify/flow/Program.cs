// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/flow.go, internal/ast/ast.go, internal/ast/kind_generated.go.
// Apache-2.0 modifications: runs the upstream Go flow definitions as an offline oracle and compares the C# port.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TypeScriptCS.Ast;

namespace FlowVerifier;

internal static class Program
{
    private static readonly int[] ClauseBoundaryValues =
    [
        int.MinValue,
        int.MinValue + 1,
        -1,
        0,
        1,
        2,
        41,
        int.MaxValue - 1,
        int.MaxValue,
    ];

    private static readonly (string GoName, FlowFlags Value)[] FlowFlagConstants =
    [
        ("Unreachable", FlowFlags.Unreachable),
        ("Start", FlowFlags.Start),
        ("BranchLabel", FlowFlags.BranchLabel),
        ("LoopLabel", FlowFlags.LoopLabel),
        ("Assignment", FlowFlags.Assignment),
        ("TrueCondition", FlowFlags.TrueCondition),
        ("FalseCondition", FlowFlags.FalseCondition),
        ("SwitchClause", FlowFlags.SwitchClause),
        ("ArrayMutation", FlowFlags.ArrayMutation),
        ("Call", FlowFlags.Call),
        ("ReduceLabel", FlowFlags.ReduceLabel),
        ("Referenced", FlowFlags.Referenced),
        ("Shared", FlowFlags.Shared),
        ("Label", FlowFlags.Label),
        ("Condition", FlowFlags.Condition),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            VerifyInventory(upstreamDirectory);
            string oracleMain = BuildOracleMain(
                File.ReadAllText(Path.Combine(upstreamDirectory, "ast.go")));
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-flow-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string kindSource = ReplacePackageDeclaration(
                    File.ReadAllText(Path.Combine(upstreamDirectory, "kind_generated.go")),
                    "package main");
                string flowSource = ReplacePackageDeclaration(
                    File.ReadAllText(Path.Combine(upstreamDirectory, "flow.go")),
                    "package main");
                string kindPath = Path.Combine(temporaryDirectory, "kind.go");
                string flowPath = Path.Combine(temporaryDirectory, "flow.go");
                string mainPath = Path.Combine(temporaryDirectory, "main.go");
                var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                await File.WriteAllTextAsync(kindPath, kindSource, utf8);
                await File.WriteAllTextAsync(flowPath, flowSource, utf8);
                await File.WriteAllTextAsync(mainPath, oracleMain, utf8);

                string output = await RunGoOracleAsync(temporaryDirectory, kindPath, flowPath, mainPath);
                int comparisons = VerifyOracleOutput(output);
                await Console.Out.WriteLineAsync(
                    $"PASS {comparisons} Go oracle comparisons, including {(ClauseBoundaryValues.Length * ClauseBoundaryValues.Length).ToString(CultureInfo.InvariantCulture)} clause-range pairs and reference-identity checks");
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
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
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal/ast>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "ast"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal", "ast"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "flow.go")) &&
                File.Exists(Path.Combine(fullPath, "ast.go")) &&
                File.Exists(Path.Combine(fullPath, "kind_generated.go")))
            {
                return fullPath;
            }
        }

        throw new FileNotFoundException("Upstream AST files flow.go, ast.go, and kind_generated.go were not found.");
    }

    private static void VerifyInventory(string upstreamDirectory)
    {
        string flowSource = File.ReadAllText(Path.Combine(upstreamDirectory, "flow.go"));
        foreach (string pattern in new[]
        {
            @"(?m)^type\s+FlowNode\s+struct\s*\{",
            @"(?m)^type\s+FlowList\s+struct\s*\{",
            @"(?m)^type\s+FlowLabel\s*=\s*FlowNode\b",
            @"(?m)^type\s+FlowSwitchClauseData\s+struct\s*\{",
            @"(?m)^type\s+FlowReduceLabelData\s+struct\s*\{",
            @"(?m)^func\s+NewFlowSwitchClauseData\(",
            @"(?m)^func\s+NewFlowReduceLabelData\(",
            @"(?m)^func\s+\(node \*FlowSwitchClauseData\)\s+IsEmpty\(\)",
        })
        {
            if (!Regex.IsMatch(flowSource, pattern, RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException("The upstream flow.go inventory is missing an expected declaration.");
            }
        }

        string astSource = File.ReadAllText(Path.Combine(upstreamDirectory, "ast.go"));
        ExtractMethod(astSource, "AsFlowSwitchClauseData");
        ExtractMethod(astSource, "AsFlowReduceLabelData");
    }

    private static string BuildOracleMain(string astSource)
    {
        var builder = new StringBuilder();
        builder.Append("""
package main

import (
	"fmt"
	"unsafe"
)

// Minimal standalone dependencies for compiling the unmodified upstream flow.go oracle.
type TextRange struct {
	pos int32
	end int32
}

type NodeFlags uint32

type Node struct {
	Kind   Kind
	Flags  NodeFlags
	Loc    TextRange
	id     uint64
	Parent *Node
}

func (n *Node) AsNode() *Node { return n }

type NodeBase struct {
	Node
}

type NodeFactoryHooks struct {
	OnCreate func(node *Node)
}

func newNode(kind Kind, n *Node, hooks NodeFactoryHooks) *Node {
	n.Loc = TextRange{pos: -1, end: -1}
	n.Kind = kind
	if hooks.OnCreate != nil {
		hooks.OnCreate(n)
	}
	return n
}

""");
        builder.AppendLine(ExtractMethod(astSource, "AsFlowSwitchClauseData"));
        builder.AppendLine();
        builder.AppendLine(ExtractMethod(astSource, "AsFlowReduceLabelData"));
        builder.AppendLine();
        builder.Append("""
func b(value bool) int {
	if value {
		return 1
	}
	return 0
}

func panicMessage(fn func()) (message string) {
	defer func() {
		if recovered := recover(); recovered != nil {
			message = fmt.Sprint(recovered)
		}
	}()
	fn()
	return message
}

func main() {
	fmt.Printf("constants\t%d\t%d\t%d\n", int(KindCount), int(kindFlowSwitchClauseData), int(kindFlowReduceLabelData))

""");
        foreach ((string goName, _) in FlowFlagConstants)
        {
            builder.AppendLine($"\tfmt.Printf(\"flag\\t{goName}\\t%08x\\n\", uint32(FlowFlags{goName}))");
        }

        builder.Append("""

	astNode := &Node{Kind: KindIdentifier}
	start := &FlowNode{Flags: FlowFlagsStart}
	end := &FlowNode{Flags: FlowFlagsAssignment, Node: astNode, Antecedent: start}
	label := &FlowNode{Flags: FlowFlagsLabel}
	sharedTail := &FlowList{Flow: end}
	head := &FlowList{Flow: start, Next: sharedTail}
	label.Antecedents = head
	cycleNode := &FlowNode{Flags: FlowFlagsLoopLabel}
	cycleNode.Antecedent = cycleNode
	cycleList := &FlowList{Flow: cycleNode}
	cycleList.Next = cycleList
	fmt.Printf("graph\t%08x\t%d\t%d\t%d\t%d\t%d\t%d\t%d\t%d\n",
		uint32(end.Flags),
		b(end.Node == astNode),
		b(end.Antecedent == start),
		b(label.Antecedents == head),
		b(head.Next == sharedTail),
		b(sharedTail.Flow == end),
		b(cycleNode.Antecedent == cycleNode),
		b(cycleList.Next == cycleList),
		b(cycleList.Flow == cycleNode))

	var zeroFlow FlowNode
	var zeroList FlowList
	fmt.Printf("defaults\t%08x\t%d\t%d\t%d\t%d\t%d\n",
		uint32(zeroFlow.Flags),
		b(zeroFlow.Node == nil),
		b(zeroFlow.Antecedent == nil),
		b(zeroFlow.Antecedents == nil),
		b(zeroList.Flow == nil),
		b(zeroList.Next == nil))

	clauseValues := []int{
""");
        foreach (int value in ClauseBoundaryValues)
        {
            builder.AppendLine($"\t\t{value.ToString(CultureInfo.InvariantCulture)},");
        }
        builder.Append("""
	}
	for i, startClause := range clauseValues {
		for j, endClause := range clauseValues {
			index := i*len(clauseValues) + j
			var switchStatement *Node
			if index%3 != 0 {
				switchStatement = &Node{Kind: KindIdentifier}
			}
			node := NewFlowSwitchClauseData(switchStatement, startClause, endClause)
			data := node.AsFlowSwitchClauseData()
			fmt.Printf("switch\t%d\t%d\t%d\t%d\t%d\t%d\t%08x\t%d\t%d\t%d\t%d\t%d\t%d\n",
				index,
				int(node.Kind),
				int(data.Loc.pos),
				int(data.Loc.end),
				b(data.AsNode() == node),
				b(node.Parent == nil),
				uint32(node.Flags),
				b(data.SwitchStatement == switchStatement),
				b(data.SwitchStatement == nil),
				int64(data.ClauseStart),
				int64(data.ClauseEnd),
				b(data.IsEmpty()),
				b(data.SwitchStatement != nil && data.SwitchStatement.Kind == KindIdentifier))
		}
	}

	for scenario := 0; scenario < 5; scenario++ {
		var target *FlowLabel
		var antecedents *FlowList
		switch scenario {
		case 1:
			target = &FlowLabel{Flags: FlowFlagsBranchLabel}
		case 2:
			target = &FlowLabel{Flags: FlowFlagsBranchLabel}
			tail := &FlowList{Flow: &FlowNode{Flags: FlowFlagsAssignment}}
			antecedents = &FlowList{Flow: &FlowNode{Flags: FlowFlagsStart}, Next: tail}
		case 3:
			target = &FlowLabel{Flags: FlowFlagsLoopLabel}
			antecedents = &FlowList{Flow: target}
			antecedents.Next = antecedents
		case 4:
			antecedents = &FlowList{Flow: &FlowNode{Flags: FlowFlagsStart}}
		}

		node := NewFlowReduceLabelData(target, antecedents)
		data := node.AsFlowReduceLabelData()
		if target != nil {
			target.Flags |= FlowFlagsReferenced
		}
		mutatedTarget := 0
		if data.Target != nil && data.Target.Flags&FlowFlagsReferenced != 0 {
			mutatedTarget = 1
		}
		mutatedAntecedents := 0
		if data.Antecedents != nil {
			data.Antecedents.Flow = &FlowNode{Flags: FlowFlagsCall}
			if data.Antecedents == antecedents {
				mutatedAntecedents = 1
			}
		}
		fmt.Printf("reduce\t%d\t%d\t%d\t%d\t%d\t%08x\t%d\t%d\t%d\t%d\t%d\t%d\n",
			scenario,
			int(node.Kind),
			int(data.Loc.pos),
			int(data.Loc.end),
			b(data.AsNode() == node),
			uint32(node.Flags),
			b(data.Target == target),
			b(data.Antecedents == antecedents),
			b(data.Target == nil),
			b(data.Antecedents == nil),
			mutatedTarget,
			mutatedAntecedents)
	}

	normal := &Node{Kind: KindIdentifier}
	switchNode := NewFlowSwitchClauseData(nil, 1, 2)
	reduceNode := NewFlowReduceLabelData(nil, nil)
	fmt.Printf("panic\t%s\n", panicMessage(func() { normal.AsFlowSwitchClauseData() }))
	fmt.Printf("panic\t%s\n", panicMessage(func() { normal.AsFlowReduceLabelData() }))
	fmt.Printf("panic\t%s\n", panicMessage(func() { switchNode.AsFlowReduceLabelData() }))
	fmt.Printf("panic\t%s\n", panicMessage(func() { reduceNode.AsFlowSwitchClauseData() }))
}
""");
        return builder.ToString();
    }

    private static string ReplacePackageDeclaration(string source, string replacement)
    {
        const string packageDeclaration = "package ast";
        int packageIndex = source.IndexOf(packageDeclaration, StringComparison.Ordinal);
        if (packageIndex < 0)
        {
            throw new InvalidDataException("Upstream file does not contain the ast package declaration.");
        }

        return source[..packageIndex] + replacement + source[(packageIndex + packageDeclaration.Length)..];
    }

    private static string ExtractMethod(string source, string methodName)
    {
        string marker = "func (n *Node) " + methodName + "(";
        int start = source.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0 || start > 0 && source[start - 1] != '\n')
        {
            throw new InvalidDataException($"Upstream method '{methodName}' was not found.");
        }

        int openBrace = source.IndexOf('{', start + marker.Length);
        if (openBrace < 0)
        {
            throw new InvalidDataException($"Upstream method '{methodName}' has no body.");
        }

        int end = FindClosingBrace(source, openBrace);
        return source[start..(end + 1)];
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while extracting a method.");
                }

                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go method body.");
    }

    private static async Task<string> RunGoOracleAsync(
        string temporaryDirectory,
        string kindPath,
        string flowPath,
        string mainPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(kindPath);
        startInfo.ArgumentList.Add(flowPath);
        startInfo.ArgumentList.Add(mainPath);
        startInfo.Environment["GO111MODULE"] = "off";
        startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
        startInfo.Environment["GOMODCACHE"] = Path.Combine(temporaryDirectory, "gomodcache");
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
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
            throw new TimeoutException("The Go oracle did not finish within 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
        }

        return stdout;
    }

    private static int VerifyOracleOutput(string goOutput)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int cursor = 0;
        int comparisons = 0;

        CompareExpected(
            lines,
            ref cursor,
            string.Join(
                '\t',
                "constants",
                ((short)Kind.Count).ToString(CultureInfo.InvariantCulture),
                ((short)Kind.FlowSwitchClauseData).ToString(CultureInfo.InvariantCulture),
                ((short)Kind.FlowReduceLabelData).ToString(CultureInfo.InvariantCulture)),
            ref comparisons);

        foreach ((string goName, FlowFlags flag) in FlowFlagConstants)
        {
            CompareExpected(
                lines,
                ref cursor,
                string.Join('\t', "flag", goName, FormatHex(flag)),
                ref comparisons);
        }

        VerifyFlowNodeGraph(lines, ref cursor, ref comparisons);
        VerifyClauseRanges(lines, ref cursor, ref comparisons);
        VerifyReduceLabels(lines, ref cursor, ref comparisons);
        VerifyInvalidCasts(lines, ref cursor, ref comparisons);

        if (cursor != lines.Length)
        {
            throw new InvalidDataException($"Go oracle returned {lines.Length - cursor} unexpected trailing lines.");
        }

        return comparisons;
    }

    private static void VerifyFlowNodeGraph(string[] lines, ref int cursor, ref int comparisons)
    {
        var factory = new NodeFactory();
        Node astNode = factory.NewNode(Kind.Identifier, new TestNode());
        var start = new FlowNode { Flags = FlowFlags.Start };
        var end = new FlowNode
        {
            Flags = FlowFlags.Assignment,
            Node = astNode,
            Antecedent = start,
        };
        var label = new FlowNode { Flags = FlowFlags.Label };
        var sharedTail = new FlowList { Flow = end };
        var head = new FlowList { Flow = start, Next = sharedTail };
        label.Antecedents = head;

        var cycleNode = new FlowNode { Flags = FlowFlags.LoopLabel };
        cycleNode.Antecedent = cycleNode;
        var cycleList = new FlowList { Flow = cycleNode };
        cycleList.Next = cycleList;

        Require(ReferenceEquals(end.Node, astNode), "FlowNode.Node did not preserve the AST node reference.");
        Require(ReferenceEquals(end.Antecedent, start), "FlowNode.Antecedent did not preserve the predecessor reference.");
        Require(ReferenceEquals(label.Antecedents, head), "FlowNode.Antecedents did not preserve the list head reference.");
        Require(ReferenceEquals(head.Next, sharedTail), "FlowList.Next did not preserve the tail reference.");
        Require(ReferenceEquals(sharedTail.Flow, end), "FlowList.Flow did not preserve the flow node reference.");
        Require(ReferenceEquals(cycleNode.Antecedent, cycleNode), "FlowNode.Antecedent did not preserve a cyclic self-reference.");
        Require(ReferenceEquals(cycleList.Next, cycleList), "FlowList.Next did not preserve a cyclic self-reference.");
        Require(ReferenceEquals(cycleList.Flow, cycleNode), "FlowList.Flow did not preserve the cyclic node reference.");

        CompareExpected(
            lines,
            ref cursor,
            string.Join(
                '\t',
                "graph",
                FormatHex(end.Flags),
                B(ReferenceEquals(end.Node, astNode)),
                B(ReferenceEquals(end.Antecedent, start)),
                B(ReferenceEquals(label.Antecedents, head)),
                B(ReferenceEquals(head.Next, sharedTail)),
                B(ReferenceEquals(sharedTail.Flow, end)),
                B(ReferenceEquals(cycleNode.Antecedent, cycleNode)),
                B(ReferenceEquals(cycleList.Next, cycleList)),
                B(ReferenceEquals(cycleList.Flow, cycleNode))),
            ref comparisons);

        var secondHead = new FlowList { Flow = label, Next = sharedTail };
        Require(ReferenceEquals(secondHead.Next, head.Next), "Shared FlowList tails lost reference identity.");
        var replacement = new FlowNode { Flags = FlowFlags.Call };
        sharedTail.Flow = replacement;
        Require(ReferenceEquals(head.Next!.Flow, replacement), "Mutating a shared FlowList cell was not visible through the first chain.");
        Require(ReferenceEquals(secondHead.Next!.Flow, replacement), "Mutating a shared FlowList cell was not visible through the second chain.");
        Require(ReferenceEquals(cycleList.Flow, cycleNode), "Mutating a shared tail changed an unrelated cyclic list.");

        var zeroFlow = new FlowNode();
        var zeroList = new FlowList();
        Require((uint)zeroFlow.Flags == 0, "A default FlowNode must have zero flags.");
        Require(zeroFlow.Node is null && zeroFlow.Antecedent is null && zeroFlow.Antecedents is null, "A default FlowNode must have null references.");
        Require(zeroList.Flow is null && zeroList.Next is null, "A default FlowList must have null references.");
        CompareExpected(
            lines,
            ref cursor,
            string.Join(
                '\t',
                "defaults",
                FormatHex(zeroFlow.Flags),
                B(zeroFlow.Node is null),
                B(zeroFlow.Antecedent is null),
                B(zeroFlow.Antecedents is null),
                B(zeroList.Flow is null),
                B(zeroList.Next is null)),
            ref comparisons);

        var wideFlags = (FlowFlags)uint.MaxValue;
        Require((uint)wideFlags == uint.MaxValue, "FlowFlags must preserve all 32 bits.");
        var wideNode = new FlowNode { Flags = wideFlags };
        Require((uint)wideNode.Flags == uint.MaxValue, "FlowNode.Flags must preserve all 32 bits.");
    }

    private static void VerifyClauseRanges(string[] lines, ref int cursor, ref int comparisons)
    {
        var factory = new NodeFactory();
        for (int i = 0; i < ClauseBoundaryValues.Length; i++)
        {
            for (int j = 0; j < ClauseBoundaryValues.Length; j++)
            {
                int index = i * ClauseBoundaryValues.Length + j;
                int clauseStart = ClauseBoundaryValues[i];
                int clauseEnd = ClauseBoundaryValues[j];
                Node? switchStatement = index % 3 == 0
                    ? null
                    : factory.NewNode(Kind.Identifier, new TestNode());
                Node node = Ast.NewFlowSwitchClauseData(switchStatement, clauseStart, clauseEnd);
                FlowSwitchClauseData data = node.AsFlowSwitchClauseData();

                Require(ReferenceEquals(data, node), "AsFlowSwitchClauseData did not preserve node identity.");
                Require(ReferenceEquals(data.SwitchStatement, switchStatement), "FlowSwitchClauseData.SwitchStatement did not preserve its reference.");
                Require(node.Parent is null, "A synthetic FlowSwitchClauseData node must not have a parent.");
                Require(data.ClauseStart == clauseStart && data.ClauseEnd == clauseEnd, "FlowSwitchClauseData did not preserve its 32-bit clause bounds.");
                Require(data.IsEmpty() == (clauseStart == clauseEnd), "FlowSwitchClauseData.IsEmpty did not match equality of its bounds.");

                CompareExpected(
                    lines,
                    ref cursor,
                    string.Join(
                        '\t',
                        "switch",
                        index.ToString(CultureInfo.InvariantCulture),
                        ((short)node.Kind).ToString(CultureInfo.InvariantCulture),
                        data.Loc.Pos.ToString(CultureInfo.InvariantCulture),
                        data.Loc.End.ToString(CultureInfo.InvariantCulture),
                        B(ReferenceEquals(data, node)),
                        B(node.Parent is null),
                        FormatHex(node.Flags),
                        B(ReferenceEquals(data.SwitchStatement, switchStatement)),
                        B(data.SwitchStatement is null),
                        data.ClauseStart.ToString(CultureInfo.InvariantCulture),
                        data.ClauseEnd.ToString(CultureInfo.InvariantCulture),
                        B(data.IsEmpty()),
                        B(data.SwitchStatement is not null && data.SwitchStatement.Kind == Kind.Identifier)),
                    ref comparisons);
            }
        }
    }

    private static void VerifyReduceLabels(string[] lines, ref int cursor, ref int comparisons)
    {
        for (int scenario = 0; scenario < 5; scenario++)
        {
            FlowNode? target = null;
            FlowList? antecedents = null;
            switch (scenario)
            {
                case 1:
                    target = new FlowNode { Flags = FlowFlags.BranchLabel };
                    break;
                case 2:
                    target = new FlowNode { Flags = FlowFlags.BranchLabel };
                    var tail = new FlowList { Flow = new FlowNode { Flags = FlowFlags.Assignment } };
                    antecedents = new FlowList
                    {
                        Flow = new FlowNode { Flags = FlowFlags.Start },
                        Next = tail,
                    };
                    break;
                case 3:
                    target = new FlowNode { Flags = FlowFlags.LoopLabel };
                    antecedents = new FlowList { Flow = target };
                    antecedents.Next = antecedents;
                    break;
                case 4:
                    antecedents = new FlowList { Flow = new FlowNode { Flags = FlowFlags.Start } };
                    break;
            }

            Node node = Ast.NewFlowReduceLabelData(target, antecedents);
            FlowReduceLabelData data = node.AsFlowReduceLabelData();
            Require(ReferenceEquals(data, node), "AsFlowReduceLabelData did not preserve node identity.");
            Require(ReferenceEquals(data.Target, target), "FlowReduceLabelData.Target did not preserve its reference.");
            Require(ReferenceEquals(data.Antecedents, antecedents), "FlowReduceLabelData.Antecedents did not preserve its reference.");
            Require(node.Parent is null, "A synthetic FlowReduceLabelData node must not have a parent.");
            Require((uint)node.Flags == 0, "A synthetic FlowReduceLabelData node must start with zero flags.");

            if (target is not null)
            {
                target.Flags |= FlowFlags.Referenced;
            }

            int mutatedTarget = data.Target is not null && (data.Target.Flags & FlowFlags.Referenced) != 0 ? 1 : 0;
            int mutatedAntecedents = 0;
            if (data.Antecedents is not null)
            {
                data.Antecedents.Flow = new FlowNode { Flags = FlowFlags.Call };
                mutatedAntecedents = ReferenceEquals(data.Antecedents, antecedents) ? 1 : 0;
            }

            CompareExpected(
                lines,
                ref cursor,
                string.Join(
                    '\t',
                    "reduce",
                    scenario.ToString(CultureInfo.InvariantCulture),
                    ((short)node.Kind).ToString(CultureInfo.InvariantCulture),
                    data.Loc.Pos.ToString(CultureInfo.InvariantCulture),
                    data.Loc.End.ToString(CultureInfo.InvariantCulture),
                    B(ReferenceEquals(data, node)),
                    FormatHex(node.Flags),
                    B(ReferenceEquals(data.Target, target)),
                    B(ReferenceEquals(data.Antecedents, antecedents)),
                    B(data.Target is null),
                    B(data.Antecedents is null),
                    mutatedTarget.ToString(CultureInfo.InvariantCulture),
                    mutatedAntecedents.ToString(CultureInfo.InvariantCulture)),
                ref comparisons);
        }
    }

    private static void VerifyInvalidCasts(string[] lines, ref int cursor, ref int comparisons)
    {
        var factory = new NodeFactory();
        Node normal = factory.NewNode(Kind.Identifier, new TestNode());
        Node switchNode = Ast.NewFlowSwitchClauseData(null, 1, 2);
        Node reduceNode = Ast.NewFlowReduceLabelData(null, null);

        Require(ReferenceEquals(switchNode.AsFlowSwitchClauseData(), switchNode), "Valid switch flow cast lost identity.");
        Require(ReferenceEquals(reduceNode.AsFlowReduceLabelData(), reduceNode), "Valid reduce label cast lost identity.");

        CompareExpected(lines, ref cursor, "panic\t" + CaptureErrorMessage(() => normal.AsFlowSwitchClauseData()), ref comparisons);
        CompareExpected(lines, ref cursor, "panic\t" + CaptureErrorMessage(() => normal.AsFlowReduceLabelData()), ref comparisons);
        CompareExpected(lines, ref cursor, "panic\t" + CaptureErrorMessage(() => switchNode.AsFlowReduceLabelData()), ref comparisons);
        CompareExpected(lines, ref cursor, "panic\t" + CaptureErrorMessage(() => reduceNode.AsFlowSwitchClauseData()), ref comparisons);
    }

    private static string CaptureErrorMessage(Action action)
    {
        try
        {
            action();
            return "<no exception>";
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
        catch (Exception exception)
        {
            return exception.GetType().Name + ": " + exception.Message;
        }
    }

    private static void CompareExpected(string[] lines, ref int cursor, string expected, ref int comparisons)
    {
        if (cursor >= lines.Length)
        {
            throw new InvalidDataException($"Go oracle output ended before comparison {comparisons + 1}.");
        }

        string actual = lines[cursor++];
        comparisons++;
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Go oracle mismatch at line {cursor}: oracle '{actual}', C# '{expected}'.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string FormatHex(FlowFlags flags)
    {
        return ((uint)flags).ToString("x8", CultureInfo.InvariantCulture);
    }

    private static string FormatHex(NodeFlags flags)
    {
        return ((uint)flags).ToString("x8", CultureInfo.InvariantCulture);
    }

    private static string B(bool value)
    {
        return value ? "1" : "0";
    }

    private sealed class TestNode : Node
    {
    }
}
