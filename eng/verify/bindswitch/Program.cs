// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real source-file differential verifier for switch, case,
// default, fallthrough, nested-break, and binding-diagnostic behavior.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace BindSwitchVerifier;

internal static class Program
{
    private static readonly (string Label, string Text)[] Fixtures =
    [
        (
            "switch-basic-no-default",
            "function basicNoDefault(x) {\n" +
            "  switch (x) {\n" +
            "    case 1:\n" +
            "      x = 1;\n" +
            "      break;\n" +
            "    case 2:\n" +
            "      x = 2;\n" +
            "  }\n" +
            "  return x;\n" +
            "}"),
        (
            "switch-fallthrough-default",
            "function fallthroughDefault(x) {\n" +
            "  switch (x) {\n" +
            "    case 1:\n" +
            "      x = 1;\n" +
            "    case 2:\n" +
            "      x = 2;\n" +
            "    default:\n" +
            "      x = 3;\n" +
            "  }\n" +
            "  return x;\n" +
            "}"),
        (
            "switch-empty-clauses",
            "function emptyClauses(x) {\n" +
            "  switch (x) {\n" +
            "    case 1:\n" +
            "    case 2:\n" +
            "      x = 2;\n" +
            "      break;\n" +
            "    case 3:\n" +
            "    default:\n" +
            "    case 4:\n" +
            "      x = 4;\n" +
            "  }\n" +
            "}"),
        (
            "switch-non-narrowing",
            "function nonNarrowing(x) {\n" +
            "  switch (\"value\") {\n" +
            "    case \"a\":\n" +
            "      x = 1;\n" +
            "      break;\n" +
            "    case \"b\":\n" +
            "      x = 2;\n" +
            "  }\n" +
            "  return x;\n" +
            "}"),
        (
            "switch-default-first",
            "function defaultFirst(x) {\n" +
            "  switch (x) {\n" +
            "    default:\n" +
            "      x = 1;\n" +
            "    case 2:\n" +
            "      x = 2;\n" +
            "      break;\n" +
            "    case 3:\n" +
            "  }\n" +
            "  return x;\n" +
            "}"),
        (
            "switch-true-literal",
            "function trueSwitch(flag) {\n" +
            "  switch (true) {\n" +
            "    case true:\n" +
            "      flag = 1;\n" +
            "      break;\n" +
            "    default:\n" +
            "      flag = 2;\n" +
            "  }\n" +
            "}"),
        (
            "switch-empty",
            "function emptySwitch(x) {\n" +
            "  switch (x) {}\n" +
            "  return x;\n" +
            "}"),
        (
            "switch-case-expression",
            "function caseExpressionFlow(x, y) {\n" +
            "  switch (x) {\n" +
            "    case y = 1:\n" +
            "      x = y;\n" +
            "      break;\n" +
            "    default:\n" +
            "      y = 2;\n" +
            "  }\n" +
            "  return y;\n" +
            "}"),
        (
            "switch-nested-labeled",
            "function nestedFlow(a, b) {\n" +
            "  outer: while (a) {\n" +
            "    switch (a) {\n" +
            "      case 0:\n" +
            "        continue outer;\n" +
            "      case 1:\n" +
            "        break outer;\n" +
            "      default:\n" +
            "        switch (b) {\n" +
            "          case true:\n" +
            "            return b;\n" +
            "          default:\n" +
            "            break;\n" +
            "        }\n" +
            "        break;\n" +
            "    }\n" +
            "    a = b;\n" +
            "  }\n" +
            "  return a;\n" +
            "}"),
        (
            "switch-duplicate-declarations",
            "function duplicateCases(x) {\n" +
            "  switch (x) {\n" +
            "    case 1:\n" +
            "      let y = 1;\n" +
            "      y = 2;\n" +
            "      break;\n" +
            "    default:\n" +
            "      let y = 3;\n" +
            "      y = 4;\n" +
            "      break;\n" +
            "  }\n" +
            "}"),
    ];

    private static int Main(string[] args)
    {
        try
        {
            string upstreamDirectory = UpstreamOracle.ResolveUpstreamDirectory(args);
            string expected = UpstreamOracle.Run(upstreamDirectory);
            string actual = BuildTranscript();
            int lines = CompareTranscripts(expected, actual);
            string coverage = ValidateCoverage(actual);
            Console.WriteLine(
                $"PASS {lines} Go oracle transcript lines across {Fixtures.Length} switch-flow fixtures " +
                $"({coverage})");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string BuildTranscript()
    {
        var output = new StringBuilder();
        foreach (var fixture in Fixtures)
        {
            WriteFixture(output, fixture.Label, fixture.Text);
        }

        return output.ToString();
    }

    private static SourceFile ParseSourceFile(string text)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/bindswitch/input.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, text, TypeScriptCS.Core.ScriptKind.TS);
    }

    private static void WriteFixture(StringBuilder output, string label, string text)
    {
        SourceFile file = ParseSourceFile(text);
        Binder.BindSourceFile(file);
        bool boundAfterFirst = file.IsBound();
        int symbolCountAfterFirst = file.SymbolCount;
        int bindDiagnosticCountAfterFirst = file.BindDiagnostics()?.Length ?? 0;
        Binder.BindSourceFile(file);
        bool repeatedStable = file.IsBound() &&
            boundAfterFirst &&
            file.SymbolCount == symbolCountAfterFirst &&
            (file.BindDiagnostics()?.Length ?? 0) == bindDiagnosticCountAfterFirst;

        Line(
            output,
            "bound-file",
            label,
            "bound=" + FormatValue(file.IsBound()),
            "repeated=" + FormatValue(repeatedStable),
            "symbols=" + file.SymbolCount.ToString(CultureInfo.InvariantCulture),
            "parseDiagnostics=" + (file.Diagnostics()?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
            "bindDiagnostics=" + (file.BindDiagnostics()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        WriteDiagnostics(output, "parse-diagnostic", label, file.Diagnostics());
        WriteDiagnostics(output, "bind-diagnostic", label, file.BindDiagnostics());

        var switches = new List<Node>();
        void CollectSwitches(Node? node)
        {
            if (node is null)
            {
                return;
            }

            if (node.Kind == Kind.SwitchStatement)
            {
                switches.Add(node);
            }

            node.ForEachChild(child =>
            {
                CollectSwitches(child);
                return false;
            });
        }

        CollectSwitches(file.AsNode());
        var switchIds = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < switches.Count; index++)
        {
            switchIds.Add(switches[index], index);
        }

        var flowIds = new Dictionary<FlowNode, int>(ReferenceEqualityComparer.Instance);
        var flows = new List<FlowNode>();
        void AddFlow(FlowNode? flow)
        {
            if (flow is null || flowIds.ContainsKey(flow))
            {
                return;
            }

            flowIds.Add(flow, flows.Count);
            flows.Add(flow);
        }

        void CollectRoots(Node? node)
        {
            if (node is null)
            {
                return;
            }

            AddFlow(NodeAccessors.FlowNodeData(node)?.FlowNode);
            AddFlow(NodeAccessors.BodyData(node)?.EndFlowNode);
            AddFlow(NodeAccessors.CaseOrDefaultClauseData(node)?.FallthroughFlowNode);
            switch (node.Kind)
            {
                case Kind.Constructor:
                    AddFlow(((ConstructorDeclaration)node).ReturnFlowNode);
                    break;

                case Kind.FunctionDeclaration:
                    AddFlow(((FunctionDeclaration)node).ReturnFlowNode);
                    break;

                case Kind.FunctionExpression:
                    AddFlow(((FunctionExpression)node).ReturnFlowNode);
                    break;

                case Kind.ClassStaticBlockDeclaration:
                    AddFlow(((ClassStaticBlockDeclaration)node).ReturnFlowNode);
                    break;
            }

            node.ForEachChild(child =>
            {
                CollectRoots(child);
                return false;
            });
        }

        CollectRoots(file.AsNode());
        for (var index = 0; index < flows.Count; index++)
        {
            var flow = flows[index];
            AddFlow(flow.Antecedent);
            for (var list = flow.Antecedents; list is not null; list = list.Next)
            {
                AddFlow(list.Flow);
            }
        }

        string FlowId(FlowNode? flow)
        {
            return flow is not null && flowIds.TryGetValue(flow, out var id)
                ? id.ToString(CultureInfo.InvariantCulture)
                : "-";
        }

        for (var switchIndex = 0; switchIndex < switches.Count; switchIndex++)
        {
            var statement = (SwitchStatement)switches[switchIndex];
            var caseBlock = (CaseBlock)statement.CaseBlock!;
            var clauses = caseBlock.Clauses?.Nodes;
            Line(
                output,
                "switch",
                label,
                switchIndex,
                "flow=" + FlowId(statement.FlowNode),
                "expressionKind=" + ((int)statement.Expression!.Kind).ToString(CultureInfo.InvariantCulture),
                "clauses=" + (clauses?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
            Line(
                output,
                "case-locals",
                label,
                switchIndex,
                "locals=" + LocalsText(caseBlock.Locals));

            if (clauses is null)
            {
                continue;
            }

            for (var clauseIndex = 0; clauseIndex < clauses.Length; clauseIndex++)
            {
                var clause = clauses[clauseIndex];
                var data = NodeAccessors.CaseOrDefaultClauseData(clause)!;
                var statements = data.Statements?.Nodes;
                var expressionFlow = "-";
                if (clause.Kind == Kind.CaseClause)
                {
                    var expression = ((CaseClause)clause).Expression;
                    if (expression is not null && NodeAccessors.FlowNodeData(expression) is { } flowData)
                    {
                        expressionFlow = FlowId(flowData.FlowNode);
                    }
                }

                Line(
                    output,
                    "clause",
                    label,
                    switchIndex,
                    clauseIndex,
                    "kind=" + ((int)clause.Kind).ToString(CultureInfo.InvariantCulture),
                    "statements=" + (statements?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
                    "exprFlow=" + expressionFlow,
                    "stmtFlows=" + StatementFlows(statements, FlowId),
                    "fallthrough=" + FlowId(data.FallthroughFlowNode));
            }
        }

        for (var flowIndex = 0; flowIndex < flows.Count; flowIndex++)
        {
            var flow = flows[flowIndex];
            var nodeKind = flow.Node is null
                ? -1
                : (int)flow.Node.Kind;
            var antecedent = flow.Antecedent is not null && flowIds.TryGetValue(flow.Antecedent, out var antecedentId)
                ? antecedentId.ToString(CultureInfo.InvariantCulture)
                : "-1";
            var listParts = new List<string>();
            for (var list = flow.Antecedents; list is not null; list = list.Next)
            {
                if (list.Flow is null)
                {
                    listParts.Add("nil");
                }
                else if (flowIds.TryGetValue(list.Flow, out var id))
                {
                    listParts.Add(id.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    listParts.Add("?");
                }
            }

            var switchData = "-";
            if (flow.Node is FlowSwitchClauseData clauseData)
            {
                var targetSwitch = clauseData.SwitchStatement is not null &&
                    switchIds.TryGetValue(clauseData.SwitchStatement, out var id)
                    ? id
                    : -1;
                switchData = string.Create(
                    CultureInfo.InvariantCulture,
                    $"switch={targetSwitch}:{clauseData.ClauseStart}:{clauseData.ClauseEnd}");
            }

            Line(
                output,
                "flow",
                label,
                flowIndex,
                "flags=" + ((uint)flow.Flags).ToString(CultureInfo.InvariantCulture),
                "node=" + nodeKind.ToString(CultureInfo.InvariantCulture),
                "ante=" + antecedent,
                "list=" + (listParts.Count == 0 ? "-" : string.Join(',', listParts)),
                "switchData=" + switchData);
        }
    }

    private static string StatementFlows(Node[]? statements, Func<FlowNode?, string> flowId)
    {
        if (statements is null || statements.Length == 0)
        {
            return "-";
        }

        var parts = new string[statements.Length];
        for (var index = 0; index < statements.Length; index++)
        {
            parts[index] = flowId(NodeAccessors.FlowNodeData(statements[index])?.FlowNode);
        }

        return string.Join(',', parts);
    }

    private static string LocalsText(SymbolTable? table)
    {
        if (table is null)
        {
            return "-";
        }

        var parts = new List<string>();
        foreach (var (key, symbol) in table.All())
        {
            if (symbol is null)
            {
                continue;
            }

            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{HexText(key)}:{((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture)}:{symbol.Declarations()?.Length ?? 0}"));
        }

        return parts.Count == 0 ? "-" : string.Join(';', parts);
    }

    private static string HexText(string value)
    {
        return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
    }

    private static void WriteDiagnostics(
        StringBuilder output,
        string kind,
        string label,
        Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return;
        }

        for (var index = 0; index < diagnostics.Length; index++)
        {
            var diagnostic = diagnostics[index];
            var args = diagnostic.MessageArgs();
            Line(
                output,
                kind,
                label,
                index,
                "code=" + diagnostic.Code().ToString(CultureInfo.InvariantCulture),
                "category=" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
                "pos=" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
                "end=" + diagnostic.End().ToString(CultureInfo.InvariantCulture),
                "args=" + (args is { Length: > 0 } ? string.Join(',', args) : "-"));
        }
    }

    private static void Line(StringBuilder output, params object?[] values)
    {
        output.Append(string.Join('\t', values.Select(FormatValue))).Append('\n');
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private static int CompareTranscripts(string expectedText, string actualText)
    {
        string[] expected = NormalizeLines(expectedText);
        string[] actual = NormalizeLines(actualText);
        int shared = Math.Min(expected.Length, actual.Length);
        for (var index = 0; index < shared; index++)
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

    private static string ValidateCoverage(string transcript)
    {
        string[] lines = NormalizeLines(transcript);
        int boundFiles = lines.Count(line => line.StartsWith("bound-file\t", StringComparison.Ordinal));
        int switches = lines.Count(line => line.StartsWith("switch\t", StringComparison.Ordinal));
        var clauses = lines.Where(line => line.StartsWith("clause\t", StringComparison.Ordinal)).ToArray();
        int switchClauseFlows = lines.Count(line => line.Contains("\tswitchData=switch=", StringComparison.Ordinal));
        int fallthroughLinks = clauses.Count(line => !line.EndsWith("\tfallthrough=-", StringComparison.Ordinal));
        int bindingDiagnostics = lines.Count(line => line.StartsWith("bind-diagnostic\t", StringComparison.Ordinal));
        bool hasEmptyRange = lines.Any(line => line.Contains("\tswitchData=switch=0:0:0", StringComparison.Ordinal));
        bool hasGroupedRange = lines.Any(line => line.Contains("\tswitchData=switch=0:0:2", StringComparison.Ordinal));
        bool hasWideRange = lines.Any(line => line.Contains("\tswitchData=switch=0:2:5", StringComparison.Ordinal));

        if (boundFiles != Fixtures.Length ||
            switches < Fixtures.Length + 1 ||
            clauses.Length < Fixtures.Length * 2 ||
            switchClauseFlows < clauses.Length - 3 ||
            fallthroughLinks < 3 ||
            bindingDiagnostics < 1 ||
            !hasEmptyRange ||
            !hasGroupedRange ||
            !hasWideRange)
        {
            throw new InvalidDataException(
                "Transcript coverage guard failed: " +
                $"files={boundFiles}, switches={switches}, clauses={clauses.Length}, " +
                $"switchClauseFlows={switchClauseFlows}, fallthroughLinks={fallthroughLinks}, " +
                $"bindDiagnostics={bindingDiagnostics}, emptyRange={FormatValue(hasEmptyRange)}, " +
                $"groupedRange={FormatValue(hasGroupedRange)}, wideRange={FormatValue(hasWideRange)}.");
        }

        return $"files={boundFiles}, switches={switches}, clauses={clauses.Length}, " +
            $"switchClauseFlows={switchClauseFlows}, fallthroughLinks={fallthroughLinks}, " +
            $"bindDiagnostics={bindingDiagnostics}";
    }
}
