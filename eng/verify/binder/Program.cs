// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and the small AST helpers used by its call sites.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compact C# transcript and upstream-Go comparison verifier for the Binder slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;

namespace BinderVerifier;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            string candidate = new TranscriptBuilder().Build();
            string oracle = RunOracle(upstreamDirectory);
            int lines = CompareTranscripts(oracle, candidate);
            Console.WriteLine(
                $"PASS {lines} Go oracle transcript lines, including 65536 exhaustive Kind container classifications");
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
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Unknown argument. Usage: --upstream <tsc/internal/binder>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "binder"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal", "binder"),
            ];

        foreach (var candidate in candidates)
        {
            var fullPath = Path.GetFullPath(candidate);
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

    private static string RunOracle(string upstreamDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(upstreamDirectory, "..", ".."));
        string goSum = Path.Combine(tscRoot, "go.sum");
        if (!File.Exists(goSum))
        {
            throw new FileNotFoundException("The upstream module go.sum was not found.");
        }

        string oracleSourceDirectory = Path.Combine(AppContext.BaseDirectory, "oracle");
        string harnessSource = Path.Combine(oracleSourceDirectory, "harness.go");
        string mainSource = Path.Combine(oracleSourceDirectory, "main.go");
        if (!File.Exists(harnessSource) || !File.Exists(mainSource))
        {
            throw new FileNotFoundException("Copied binder oracle sources were not found in the verifier output.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-binder-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string binderDirectory = Path.Combine(temporaryDirectory, "binder");
        Directory.CreateDirectory(binderDirectory);

        try
        {
            foreach (var source in Directory.GetFiles(upstreamDirectory, "*.go"))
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
                "module github.com/microsoft/TypeScript/tsc/binderoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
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

    private sealed partial class TranscriptBuilder
    {
        private readonly NodeFactory _factory = new();
        private readonly StringBuilder _output = new();
        private readonly Tree _tree;

        internal TranscriptBuilder()
        {
            _tree = new Tree(_factory);
        }

        internal string Build()
        {
            WritePrivateIdentifierName();
            WriteContainerFlags();
            WriteNarrowing();
            WriteFlowConstruction();
            WriteFlowLabelsAndLists();
            WriteSymbolAllocation();
            WriteValueDeclaration();
            WriteSymbolHelpers();
            WriteAdditionalHelpers();
            WriteDeclareSymbol();
            WriteScopeBinding();
            WriteBoundFiles();
            return _output.ToString();
        }

        private void Line(params object?[] values)
        {
            _output.Append(string.Join('\t', values.Select(FormatValue))).Append('\n');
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

        private void WritePrivateIdentifierName()
        {
            var symbol = Symbol.NewSymbol();
            string name = Binder.GetSymbolNameForPrivateIdentifier(symbol, "slot");
            string bytes = string.Concat(
                name.Select(character => character == '\u00FE'
                    ? "fe"
                    : ((int)character).ToString("x2", CultureInfo.InvariantCulture)));
            Line("private-name", bytes, name[1..]);
        }

        private Node RawNode(Kind kind)
        {
            return _factory.NewNode(kind, new Token());
        }

        private void WriteContainerFlags()
        {
            for (var value = (int)short.MinValue; value <= short.MaxValue; value++)
            {
                var kind = (Kind)value;
                Node node;
                switch (kind)
                {
                    case Kind.PropertyDeclaration:
                        node = _factory.NewPropertyDeclaration(null, null, null, null, null);
                        break;
                    case Kind.Block:
                        node = RawNode(kind);
                        node.Parent = RawNode(Kind.SourceFile);
                        break;
                    case Kind.GetAccessor:
                    case Kind.SetAccessor:
                    case Kind.MethodDeclaration:
                        node = RawNode(kind);
                        node.Parent = RawNode(Kind.SourceFile);
                        break;
                    default:
                        node = RawNode(kind);
                        break;
                }

                Line("container", value, (int)Binder.GetContainerFlags(node));
            }

            var propertyNoInitializer = _factory.NewPropertyDeclaration(null, null, null, null, null);
            var propertyWithInitializer = _factory.NewPropertyDeclaration(null, null, null, null, _tree.Num("1"));
            Line("container-case", "property-no-initializer", (int)Binder.GetContainerFlags(propertyNoInitializer));
            Line("container-case", "property-initializer", (int)Binder.GetContainerFlags(propertyWithInitializer));

            foreach (var item in new[]
            {
                ("method-object-literal", Kind.MethodDeclaration, Kind.ObjectLiteralExpression),
                ("method-class-expression", Kind.MethodDeclaration, Kind.ClassExpression),
                ("method-class-declaration", Kind.MethodDeclaration, Kind.ClassDeclaration),
                ("get-object-literal", Kind.GetAccessor, Kind.ObjectLiteralExpression),
                ("set-class-expression", Kind.SetAccessor, Kind.ClassExpression),
            })
            {
                var node = RawNode(item.Item2);
                node.Parent = RawNode(item.Item3);
                Line("container-case", item.Item1, (int)Binder.GetContainerFlags(node));
            }

            foreach (var item in new[]
            {
                ("block-function-declaration", Kind.FunctionDeclaration),
                ("block-arrow", Kind.ArrowFunction),
                ("block-static-block", Kind.ClassStaticBlockDeclaration),
                ("block-identifier", Kind.Identifier),
            })
            {
                var node = _factory.NewBlock(null, false);
                node.Parent = RawNode(item.Item2);
                Line("container-case", item.Item1, (int)Binder.GetContainerFlags(node));
            }
        }

        private void WriteNarrowing()
        {
            var cases = new (string Name, Node Expression)[]
            {
                ("identifier", _tree.Id("a")),
                ("this", _tree.Kw(Kind.ThisKeyword)),
                ("super", _tree.Kw(Kind.SuperKeyword)),
                ("meta", _tree.Meta()),
                ("string", _tree.Str("x")),
                ("numeric", _tree.Num("1")),
                ("boolean", _tree.Kw(Kind.TrueKeyword)),
                ("property", _tree.Prop(_tree.Id("a"), _tree.Id("b"), false)),
                ("property-of-call", _tree.Prop(_tree.Call(_tree.Id("f"), null, false), _tree.Id("b"), false)),
                ("element-string", _tree.Elem(_tree.Id("a"), _tree.Str("x"), false)),
                ("element-numeric", _tree.Elem(_tree.Id("a"), _tree.Num("0"), false)),
                ("element-identifier", _tree.Elem(_tree.Id("a"), _tree.Id("b"), false)),
                ("element-call", _tree.Elem(_tree.Id("a"), _tree.Call(_tree.Id("f"), null, false), false)),
                ("element-property-entity", _tree.Elem(_tree.Id("a"), _tree.Prop(_tree.Id("b"), _tree.Id("c"), false), false)),
                ("element-property-rooted-call", _tree.Elem(_tree.Id("a"), _tree.Prop(_tree.Call(_tree.Id("f"), null, false), _tree.Id("c"), false), false)),
                ("optional-property", _tree.Prop(_tree.Id("a"), _tree.Id("b"), true)),
                ("optional-property-from-optional-call", _tree.Prop(_tree.Call(_tree.Id("f"), null, true), _tree.Id("b"), true)),
                ("optional-property-from-plain-call", _tree.Prop(_tree.Call(_tree.Id("f"), null, false), _tree.Id("b"), true)),
                ("call-argument-identifier", _tree.Call(_tree.Id("f"), [_tree.Id("a")], false)),
                ("call-argument-property", _tree.Call(_tree.Id("f"), [_tree.Prop(_tree.Id("a"), _tree.Id("b"), false)], false)),
                ("call-argument-string", _tree.Call(_tree.Id("f"), [_tree.Str("x")], false)),
                ("call-property-receiver", _tree.Call(_tree.Prop(_tree.Id("a"), _tree.Id("b"), false), null, false)),
                ("call-property-receiver-call", _tree.Call(_tree.Prop(_tree.Call(_tree.Id("f"), null, false), _tree.Id("b"), false), null, false)),
                ("parenthesized-identifier", _tree.Paren(_tree.Id("a"))),
                ("nonnull-identifier", _tree.NonNull(_tree.Id("a"), false)),
                ("typeof-identifier", _tree.TypeOf(_tree.Id("a"))),
                ("typeof-call", _tree.TypeOf(_tree.Call(_tree.Id("f"), null, false))),
                ("prefix-not-identifier", _tree.Prefix(Kind.ExclamationToken, _tree.Id("a"))),
                ("prefix-minus-identifier", _tree.Prefix(Kind.MinusToken, _tree.Id("a"))),
                ("prefix-not-call", _tree.Prefix(Kind.ExclamationToken, _tree.Call(_tree.Id("f"), null, false))),
                ("assign-left-identifier", _tree.Binary(_tree.Id("a"), Kind.EqualsToken, _tree.Id("b"))),
                ("or-assign-left-identifier", _tree.Binary(_tree.Id("a"), Kind.BarBarEqualsToken, _tree.Id("b"))),
                ("and-assign-left-identifier", _tree.Binary(_tree.Id("a"), Kind.AmpersandAmpersandEqualsToken, _tree.Id("b"))),
                ("nullish-assign-left-identifier", _tree.Binary(_tree.Id("a"), Kind.QuestionQuestionEqualsToken, _tree.Id("b"))),
                ("assign-left-string", _tree.Binary(_tree.Str("x"), Kind.EqualsToken, _tree.Id("b"))),
                ("equals-identifiers", _tree.Binary(_tree.Id("a"), Kind.EqualsEqualsEqualsToken, _tree.Id("b"))),
                ("not-equals-right-identifier", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.ExclamationEqualsToken, _tree.Id("b"))),
                ("equals-call-identifier", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.EqualsEqualsEqualsToken, _tree.Id("b"))),
                ("equals-call-string", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.EqualsEqualsEqualsToken, _tree.Str("x"))),
                ("typeof-id-string", _tree.Binary(_tree.TypeOf(_tree.Id("a")), Kind.EqualsEqualsEqualsToken, _tree.Str("string"))),
                ("typeof-call-string", _tree.Binary(_tree.TypeOf(_tree.Call(_tree.Id("f"), null, false)), Kind.EqualsEqualsEqualsToken, _tree.Str("string"))),
                ("equals-id-boolean", _tree.Binary(_tree.Id("a"), Kind.EqualsEqualsToken, _tree.Kw(Kind.TrueKeyword))),
                ("equals-call-boolean", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.EqualsEqualsToken, _tree.Kw(Kind.TrueKeyword))),
                ("instanceof-left-id", _tree.Binary(_tree.Id("a"), Kind.InstanceOfKeyword, _tree.Id("C"))),
                ("instanceof-left-call", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.InstanceOfKeyword, _tree.Id("C"))),
                ("in-right-id", _tree.Binary(_tree.Str("x"), Kind.InKeyword, _tree.Id("a"))),
                ("in-right-call", _tree.Binary(_tree.Str("x"), Kind.InKeyword, _tree.Call(_tree.Id("f"), null, false))),
                ("comma-right-id", _tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.CommaToken, _tree.Id("a"))),
                ("comma-left-id-right-call", _tree.Binary(_tree.Id("a"), Kind.CommaToken, _tree.Call(_tree.Id("f"), null, false))),
                ("logical-and-identifiers", _tree.Binary(_tree.Id("a"), Kind.AmpersandAmpersandToken, _tree.Id("b"))),
                ("logical-or-identifiers", _tree.Binary(_tree.Id("a"), Kind.BarBarToken, _tree.Id("b"))),
                ("nullish-identifiers", _tree.Binary(_tree.Id("a"), Kind.QuestionQuestionToken, _tree.Id("b"))),
                ("parenthesized-equals-string", _tree.Binary(_tree.Paren(_tree.Id("a")), Kind.EqualsEqualsEqualsToken, _tree.Str("x"))),
                ("parenthesized-call-equals-string", _tree.Binary(_tree.Paren(_tree.Call(_tree.Id("f"), null, false)), Kind.EqualsEqualsEqualsToken, _tree.Str("x"))),
                ("comma-binary-as-left-of-assign", _tree.Binary(_tree.Binary(_tree.Call(_tree.Id("f"), null, false), Kind.CommaToken, _tree.Id("a")), Kind.EqualsToken, _tree.Id("b"))),
                ("conditional-condition-identifier", _factory.NewConditionalExpression(_tree.Id("a"), _factory.NewToken(Kind.QuestionToken), _tree.Id("b"), _factory.NewToken(Kind.ColonToken), _tree.Id("c"))),
                ("array", _factory.NewArrayLiteralExpression(null, false)),
            };

            foreach (var item in cases)
            {
                Line("narrowing", item.Name, Binder.IsNarrowingExpression(item.Expression));
            }
        }

        private static int FlowNodeKind(FlowNode? flow)
        {
            return flow?.Node is null ? -1 : (int)flow.Node.Kind;
        }

        private void WriteFlow(string name, Binder binder, FlowNode result, FlowNode antecedent)
        {
            Line(
                "flow",
                name,
                "flags=" + ((uint)result.Flags).ToString(CultureInfo.InvariantCulture),
                "node=" + FlowNodeKind(result).ToString(CultureInfo.InvariantCulture),
                "sameAnte=" + FormatValue(ReferenceEquals(result, antecedent)),
                "sameUnreachable=" + FormatValue(ReferenceEquals(result, binder.UnreachableFlow)),
                "anteFlags=" + ((uint)antecedent.Flags).ToString(CultureInfo.InvariantCulture),
                "effects=" + FormatValue(binder.HasFlowEffects));
        }

        private static Binder NewOracleBinder()
        {
            var binder = new Binder();
            binder.UnreachableFlow = binder.NewFlowNode(FlowFlags.Unreachable);
            return binder;
        }

        private void WriteFlowConstruction()
        {
            var binder = NewOracleBinder();
            var loop = binder.CreateLoopLabel();
            var branch = binder.CreateBranchLabel();
            var expression = _tree.Id("a");
            var ex = binder.NewFlowNodeEx(FlowFlags.Start, expression, branch);
            Line(
                "flow-basic",
                "loop=" + (uint)loop.Flags,
                "branch=" + (uint)branch.Flags,
                "ex=" + (uint)ex.Flags,
                "node=" + FlowNodeKind(ex),
                "sameAnte=" + FormatValue(ReferenceEquals(ex.Antecedent, branch)));

            void Condition(string name, FlowFlags flags, FlowFlags antecedentFlags, Node? expr)
            {
                var conditionBinder = NewOracleBinder();
                var antecedent = conditionBinder.NewFlowNode(antecedentFlags);
                if (expr is not null && expr.Parent is null)
                {
                    expr.Parent = _factory.NewExpressionStatement(expr);
                }

                var result = conditionBinder.CreateFlowCondition(flags, antecedent, expr);
                WriteFlow("condition-" + name, conditionBinder, result, antecedent);
            }

            Condition("nil-unreachable", FlowFlags.TrueCondition, FlowFlags.Unreachable | FlowFlags.Start, null);
            Condition("nil-true", FlowFlags.TrueCondition, FlowFlags.Start, null);
            Condition("nil-false", FlowFlags.FalseCondition, FlowFlags.Start, null);
            Condition("true-keyword-true", FlowFlags.TrueCondition, FlowFlags.Start, _tree.Kw(Kind.TrueKeyword));
            Condition("true-keyword-false", FlowFlags.FalseCondition, FlowFlags.Start, _tree.Kw(Kind.TrueKeyword));
            Condition("false-keyword-true", FlowFlags.TrueCondition, FlowFlags.Start, _tree.Kw(Kind.FalseKeyword));
            Condition("false-keyword-false", FlowFlags.FalseCondition, FlowFlags.Start, _tree.Kw(Kind.FalseKeyword));

            var optionalRootChild = _tree.Kw(Kind.TrueKeyword);
            var optionalRootParent = _tree.Prop(optionalRootChild, _tree.Id("b"), true);
            optionalRootChild.Parent = optionalRootParent;
            Condition("true-optional-root-false", FlowFlags.FalseCondition, FlowFlags.Start, optionalRootChild);
            var falseOptionalChild = _tree.Kw(Kind.FalseKeyword);
            var falseOptionalParent = _tree.Prop(falseOptionalChild, _tree.Id("b"), true);
            falseOptionalChild.Parent = falseOptionalParent;
            Condition("false-optional-root-true", FlowFlags.TrueCondition, FlowFlags.Start, falseOptionalChild);

            var nullishChild = _tree.Kw(Kind.TrueKeyword);
            var nullishParent = _tree.Binary(nullishChild, Kind.QuestionQuestionToken, _tree.Id("b"));
            nullishChild.Parent = nullishParent;
            Condition("true-nullish-parent-false", FlowFlags.FalseCondition, FlowFlags.Start, nullishChild);
            var falseNullishChild = _tree.Kw(Kind.FalseKeyword);
            var falseNullishParent = _tree.Binary(falseNullishChild, Kind.QuestionQuestionToken, _tree.Id("b"));
            falseNullishChild.Parent = falseNullishParent;
            Condition("false-nullish-parent-true", FlowFlags.TrueCondition, FlowFlags.Start, falseNullishChild);

            Condition("identifier-true", FlowFlags.TrueCondition, FlowFlags.Start, _tree.Id("a"));
            Condition("identifier-false-referenced", FlowFlags.FalseCondition, FlowFlags.Start | FlowFlags.Referenced, _tree.Id("a"));
            Condition("string-false", FlowFlags.FalseCondition, FlowFlags.Start, _tree.Str("x"));
            Condition("call-argument-true", FlowFlags.TrueCondition, FlowFlags.Start, _tree.Call(_tree.Id("f"), [_tree.Id("a")], false));

            var mutateNoException = NewOracleBinder();
            var antecedent = mutateNoException.NewFlowNode(FlowFlags.Start);
            var mutated = mutateNoException.CreateFlowMutation(FlowFlags.Assignment, antecedent, _tree.Id("a"));
            WriteFlow("mutation-no-exception", mutateNoException, mutated, antecedent);

            var mutateException = NewOracleBinder();
            mutateException.CurrentExceptionTarget = mutateException.CreateBranchLabel();
            antecedent = mutateException.NewFlowNode(FlowFlags.Start);
            mutated = mutateException.CreateFlowMutation(FlowFlags.ArrayMutation, antecedent, _tree.Id("a"));
            WriteFlow("mutation-exception", mutateException, mutated, antecedent);
            Line(
                "mutation-exception-target",
                "head=" + FormatValue(ReferenceEquals(mutateException.CurrentExceptionTarget.Antecedents?.Flow, mutated)),
                "count=" + FlowListCount(mutateException.CurrentExceptionTarget.Antecedents));

            var mutateShared = NewOracleBinder();
            antecedent = mutateShared.NewFlowNode(FlowFlags.Start | FlowFlags.Referenced);
            mutated = mutateShared.CreateFlowMutation(FlowFlags.Assignment, antecedent, _tree.Id("a"));
            WriteFlow("mutation-referenced-input", mutateShared, mutated, antecedent);

            var switchBinder = NewOracleBinder();
            antecedent = switchBinder.NewFlowNode(FlowFlags.Start);
            var switchStatement = _factory.NewSwitchStatement(null, null);
            var switchFlow = switchBinder.CreateFlowSwitchClause(antecedent, switchStatement, -7, int.MaxValue);
            WriteFlow("switch-clause", switchBinder, switchFlow, antecedent);
            var switchData = switchFlow.Node!.AsFlowSwitchClauseData();
            Line(
                "switch-data",
                "node=" + (int)switchFlow.Node.Kind,
                "start=" + switchData.ClauseStart,
                "end=" + switchData.ClauseEnd,
                "sameSwitch=" + FormatValue(ReferenceEquals(switchData.SwitchStatement, switchStatement)),
                "empty=" + FormatValue(switchData.IsEmpty()));

            var callBinder = NewOracleBinder();
            antecedent = callBinder.NewFlowNode(FlowFlags.Start);
            var callNode = _tree.Call(_tree.Id("f"), null, false);
            var callFlow = callBinder.CreateFlowCall(antecedent, callNode);
            WriteFlow("call", callBinder, callFlow, antecedent);

            var reduceBinder = NewOracleBinder();
            var target = reduceBinder.CreateLoopLabel();
            var listInput = reduceBinder.NewFlowNode(FlowFlags.Start);
            var list = reduceBinder.NewFlowList(listInput, null);
            antecedent = reduceBinder.NewFlowNode(FlowFlags.Start);
            var reduced = reduceBinder.CreateReduceLabel(target, list, antecedent);
            WriteFlow("reduce-label", reduceBinder, reduced, antecedent);
            var reduceData = reduced.Node!.AsFlowReduceLabelData();
            Line(
                "reduce-data",
                "node=" + (int)reduced.Node.Kind,
                "sameTarget=" + FormatValue(ReferenceEquals(reduceData.Target, target)),
                "sameList=" + FormatValue(ReferenceEquals(reduceData.Antecedents, list)));
        }

        private static int FlowListCount(FlowList? list)
        {
            var count = 0;
            for (; list is not null; list = list.Next)
            {
                count++;
            }

            return count;
        }

        private static string FlowRef(FlowNode? flow, FlowNode first, FlowNode second, FlowNode third)
        {
            if (flow is null)
            {
                return "-";
            }

            if (ReferenceEquals(flow, first))
            {
                return "1";
            }

            if (ReferenceEquals(flow, second))
            {
                return "2";
            }

            if (ReferenceEquals(flow, third))
            {
                return "3";
            }

            return "?";
        }

        private static string ChainString(FlowList? list, FlowNode first, FlowNode second, FlowNode third)
        {
            if (list is null)
            {
                return "-";
            }

            var result = new List<string>();
            for (; list is not null; list = list.Next)
            {
                result.Add(FlowRef(list.Flow, first, second, third));
            }

            return string.Join(',', result);
        }

        private void WriteFlowLabelsAndLists()
        {
            var binder = NewOracleBinder();
            var f1 = binder.NewFlowNode(FlowFlags.Start);
            var f2 = binder.NewFlowNode(FlowFlags.Start | FlowFlags.Referenced);
            var f3 = binder.NewFlowNode(FlowFlags.Start);
            var third = binder.NewFlowList(f3, null);
            var second = binder.NewFlowList(f2, third);
            var first = binder.NewFlowList(f1, second);

            var combined = binder.CombineFlowLists(first, null)!;
            var last = combined;
            while (last.Next is not null)
            {
                last = last.Next;
            }

            Line(
                "combine",
                "order=" + ChainString(combined, f1, f2, f3),
                "sameHead=" + FormatValue(ReferenceEquals(combined, first)),
                "sameTail=" + FormatValue(ReferenceEquals(last, third)),
                "original=" + ChainString(first, f1, f2, f3),
                "secondSame=" + FormatValue(ReferenceEquals(first.Next, second)));
            Line("combine-null-left", "sameTail=" + FormatValue(ReferenceEquals(binder.CombineFlowLists(null, third), third)));
            Line("combine-null-tail", "order=" + ChainString(binder.CombineFlowLists(first, null), f1, f2, f3));

            var singleHead = binder.NewFlowList(f1, null);
            Line(
                "flow-list",
                "head=" + FlowRef(singleHead.Flow, f1, f2, f3),
                "nextSame=" + FormatValue(ReferenceEquals(singleHead.Next, third)));
            var nilHead = binder.NewFlowList(null, third);
            Line(
                "flow-list-nil-head",
                "flowNil=" + FormatValue(nilHead.Flow is null),
                "nextSame=" + FormatValue(ReferenceEquals(nilHead.Next, third)));

            var label = binder.CreateBranchLabel();
            var unreachable = binder.NewFlowNode(FlowFlags.Unreachable);
            binder.AddAntecedent(label, unreachable);
            Line(
                "antecedent-unreachable",
                "chain=" + ChainString(label.Antecedents, f1, f2, f3),
                "unreachableFlags=" + (uint)unreachable.Flags);

            var added1 = binder.NewFlowNode(FlowFlags.Start);
            binder.AddAntecedent(label, added1);
            Line(
                "antecedent-first",
                "chain=" + ChainString(label.Antecedents, added1, f2, f3),
                "firstFlags=" + (uint)added1.Flags);
            binder.AddAntecedent(label, added1);
            Line(
                "antecedent-duplicate",
                "chain=" + ChainString(label.Antecedents, added1, f2, f3),
                "firstFlags=" + (uint)added1.Flags);
            binder.AddAntecedent(label, f2);
            Line(
                "antecedent-second",
                "chain=" + ChainString(label.Antecedents, added1, f2, f3),
                "secondFlags=" + (uint)f2.Flags);
            binder.AddAntecedent(label, f3);
            Line(
                "antecedent-third",
                "chain=" + ChainString(label.Antecedents, added1, f2, f3),
                "thirdFlags=" + (uint)f3.Flags);

            var empty = binder.CreateBranchLabel();
            Line("finish-empty", "sameUnreachable=" + FormatValue(ReferenceEquals(binder.FinishFlowLabel(empty), binder.UnreachableFlow)));
            var single = binder.CreateBranchLabel();
            binder.AddAntecedent(single, added1);
            Line("finish-single", "sameFlow=" + FormatValue(ReferenceEquals(binder.FinishFlowLabel(single), added1)));
            var multi = binder.CreateBranchLabel();
            binder.AddAntecedent(multi, added1);
            binder.AddAntecedent(multi, f2);
            Line("finish-multi", "sameLabel=" + FormatValue(ReferenceEquals(binder.FinishFlowLabel(multi), multi)));

            var referenced = binder.NewFlowNode(FlowFlags.Start);
            var before = referenced.Flags;
            Binder.SetFlowNodeReferenced(referenced);
            var firstRef = referenced.Flags;
            Binder.SetFlowNodeReferenced(referenced);
            var secondRef = referenced.Flags;
            Binder.SetFlowNodeReferenced(referenced);
            var thirdRef = referenced.Flags;
            Line("reference-flags", $"{(uint)before},{(uint)firstRef},{(uint)secondRef},{(uint)thirdRef}");

            var breakFlow = binder.CreateBranchLabel();
            var continueFlow = binder.CreateLoopLabel();
            var active = new ActiveLabel
            {
                BreakTargetLabel = breakFlow,
                ContinueTargetLabel = continueFlow,
                Name = "loop",
                Referenced = true,
            };
            Line(
                "active-label",
                "break=" + FormatValue(ReferenceEquals(active.BreakTarget(), breakFlow)),
                "continue=" + FormatValue(ReferenceEquals(active.ContinueTarget(), continueFlow)),
                "name=" + active.Name,
                "referenced=" + FormatValue(active.Referenced));
        }

        private void WriteSymbolAllocation()
        {
            var binder = new Binder();
            var first = binder.NewSymbol(SymbolFlags.Class, "C");
            var second = binder.NewSymbol(SymbolFlags.Function | SymbolFlags.Optional, "f");
            var declaration = _factory.NewIdentifier("C");
            var single = binder.NewSingleDeclaration(declaration);
            Line(
                "new-symbol",
                "count=" + binder.SymbolCount,
                "first=" + string.Join(
                    ',',
                    (uint)first.Flags(),
                    first.Name(),
                    "declNil=" + FormatValue(first.Declarations() is null),
                    "valueNil=" + FormatValue(first.ValueDeclaration() is null),
                    "membersNil=" + FormatValue(first.Members() is null),
                    "exportsNil=" + FormatValue(first.Exports() is null),
                    "parentNil=" + FormatValue(first.Parent() is null),
                    "exportNil=" + FormatValue(first.ExportSymbol() is null)),
                "second=" + string.Join(',', (uint)second.Flags(), second.Name()),
                "singleLen=" + single.Length,
                "singleSame=" + FormatValue(ReferenceEquals(single[0], declaration)));
        }

        private void WriteValueDeclaration()
        {
            var cases = new[]
            {
                ("initial-function", Kind.Unknown, Kind.FunctionDeclaration),
                ("same-function", Kind.FunctionDeclaration, Kind.FunctionDeclaration),
                ("assignment-to-function", Kind.BinaryExpression, Kind.FunctionDeclaration),
                ("function-to-assignment", Kind.FunctionDeclaration, Kind.BinaryExpression),
                ("module-to-identifier", Kind.ModuleDeclaration, Kind.Identifier),
                ("identifier-to-function", Kind.Identifier, Kind.FunctionDeclaration),
                ("same-module", Kind.ModuleDeclaration, Kind.ModuleDeclaration),
                ("same-identifier", Kind.Identifier, Kind.Identifier),
            };

            foreach (var item in cases)
            {
                var symbol = Symbol.NewSymbol();
                if (item.Item2 != Kind.Unknown)
                {
                    Binder.SetValueDeclaration(symbol, RawNode(item.Item2));
                }

                var next = RawNode(item.Item3);
                Binder.SetValueDeclaration(symbol, next);
                Line(
                    "value-declaration",
                    item.Item1,
                    "kind=" + (int)symbol.ValueDeclaration()!.Kind,
                    "same=" + FormatValue(ReferenceEquals(symbol.ValueDeclaration(), next)));
            }
        }

        private void WriteSymbolHelpers()
        {
            var question = _factory.NewToken(Kind.QuestionToken);
            Line(
                "optional-flags",
                string.Join(
                    ',',
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewMethodDeclaration(null, null, null, question, null, null, null, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewPropertyDeclaration(null, null, question, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewMethodSignatureDeclaration(null, null, question, null, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewPropertySignatureDeclaration(null, null, question, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewPropertyAssignment(null, null, question, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewShorthandPropertyAssignment(null, null, question, null, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewIdentifier("x"))));
            Line(
                "optional-flags-absent",
                string.Join(
                    ',',
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewMethodDeclaration(null, null, null, null, null, null, null, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewPropertyDeclaration(null, null, null, null, null)),
                    (uint)Binder.GetOptionalSymbolFlagForNode(_factory.NewPropertySignatureDeclaration(null, null, null, null, null))));

            var functionDecl = _factory.NewFunctionDeclaration(null, null, null, null, null, null, null, null);
            var varDeclarationNil = _factory.NewVariableDeclaration(null, null, null, null);
            var varFunction = _factory.NewVariableDeclaration(
                null,
                null,
                null,
                _factory.NewFunctionExpression(null, null, null, null, null, null, null, null));
            var varArrow = _factory.NewVariableDeclaration(
                null,
                null,
                null,
                _factory.NewArrowFunction(null, null, null, null, null, null, null));
            var varMethod = _factory.NewVariableDeclaration(
                null,
                null,
                null,
                _factory.NewMethodDeclaration(null, null, null, null, null, null, null, null, null));
            var varNumber = _factory.NewVariableDeclaration(null, null, null, _factory.NewNumericLiteral("1", 0));
            var moduleDecl = RawNode(Kind.ModuleDeclaration);
            foreach (var item in new (string Name, Node? Declaration)[]
            {
                ("nil", null),
                ("function-declaration", functionDecl),
                ("variable-no-initializer", varDeclarationNil),
                ("variable-function", varFunction),
                ("variable-arrow", varArrow),
                ("variable-method", varMethod),
                ("variable-number", varNumber),
                ("module", moduleDecl),
            })
            {
                var symbol = Symbol.NewSymbol();
                symbol.SetValueDeclaration(item.Declaration);
                Line("function-symbol", item.Name, Binder.IsFunctionSymbol(symbol));
            }

            foreach (var item in new (string Name, Node Expression)[]
            {
                ("plus-number", _factory.NewPrefixUnaryExpression(Kind.PlusToken, _factory.NewNumericLiteral("1", 0))),
                ("minus-number", _factory.NewPrefixUnaryExpression(Kind.MinusToken, _factory.NewNumericLiteral("1", 0))),
                ("plus-identifier", _factory.NewPrefixUnaryExpression(Kind.PlusToken, _factory.NewIdentifier("x"))),
                ("tilde-number", _factory.NewPrefixUnaryExpression(Kind.TildeToken, _factory.NewNumericLiteral("1", 0))),
                ("number", _factory.NewNumericLiteral("1", 0)),
            })
            {
                Line("signed-number", item.Name, Binder.IsSignedNumericLiteral(item.Expression));
            }

            Node Id() => _factory.NewIdentifier("x");
            void Condition(string name, Node parent, Node child)
            {
                child.Parent = parent;
                Line("statement-condition", name, Binder.IsStatementCondition(child));
            }

            var ifExpression = Id();
            var ifThen = Id();
            var ifStatement = _factory.NewIfStatement(ifExpression, ifThen, null);
            Condition("if-condition", ifStatement, ifExpression);
            Condition("if-then", ifStatement, ifThen);
            var whileExpression = Id();
            var whileBody = Id();
            var whileStatement = _factory.NewWhileStatement(whileExpression, whileBody);
            Condition("while-condition", whileStatement, whileExpression);
            Condition("while-body", whileStatement, whileBody);
            var doStatementBody = Id();
            var doExpression = Id();
            var doStatement = _factory.NewDoStatement(doStatementBody, doExpression);
            Condition("do-expression", doStatement, doExpression);
            var forInitializer = Id();
            var forCondition = Id();
            var forStatement = _factory.NewForStatement(forInitializer, forCondition, null, Id());
            Condition("for-condition", forStatement, forCondition);
            Condition("for-initializer", forStatement, forInitializer);
            var conditionalCondition = Id();
            var conditionalTrue = Id();
            var conditionalExpression = _factory.NewConditionalExpression(
                conditionalCondition,
                _factory.NewToken(Kind.QuestionToken),
                conditionalTrue,
                _factory.NewToken(Kind.ColonToken),
                Id());
            Condition("conditional-condition", conditionalExpression, conditionalCondition);
            Condition("conditional-true", conditionalExpression, conditionalTrue);

            Line(
                "top-level-logical",
                "plain=" + FormatValue(TestTopLevelPlain()),
                "if-condition=" + FormatValue(TestTopLevelIfCondition()),
                "paren=" + FormatValue(TestTopLevelParenthesized()),
                "prefix-not=" + FormatValue(TestTopLevelPrefixNot()),
                "logical-and=" + FormatValue(TestTopLevelLogicalAnd()),
                "optional-expression=" + FormatValue(TestTopLevelOptionalExpression()),
                "optional-name=" + FormatValue(TestTopLevelOptionalName()));
        }

        private bool TestTopLevelPlain()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewExpressionStatement(child);
            child.Parent = parent;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelIfCondition()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewIfStatement(child, null, null);
            child.Parent = parent;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelParenthesized()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewParenthesizedExpression(child);
            child.Parent = parent;
            var statement = _factory.NewExpressionStatement(parent);
            parent.Parent = statement;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelPrefixNot()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewPrefixUnaryExpression(Kind.ExclamationToken, child);
            child.Parent = parent;
            var statement = _factory.NewExpressionStatement(parent);
            parent.Parent = statement;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelLogicalAnd()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewBinaryExpression(
                null,
                child,
                null,
                _factory.NewToken(Kind.AmpersandAmpersandToken),
                _factory.NewIdentifier("y"));
            child.Parent = parent;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelOptionalExpression()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewPropertyAccessExpression(
                child,
                _factory.NewToken(Kind.QuestionDotToken),
                _factory.NewIdentifier("b"),
                NodeFlags.OptionalChain);
            child.Parent = parent;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private bool TestTopLevelOptionalName()
        {
            var child = _factory.NewIdentifier("x");
            var parent = _factory.NewPropertyAccessExpression(
                _factory.NewIdentifier("a"),
                _factory.NewToken(Kind.QuestionDotToken),
                child,
                NodeFlags.OptionalChain);
            child.Parent = parent;
            return Binder.IsTopLevelLogicalExpression(child);
        }

        private void WriteAdditionalHelpers()
        {
            var lateBinder = NewOracleBinder();
            var lateTarget = lateBinder.NewSymbol(SymbolFlags.Class, "target");
            var firstDeclaration = _factory.NewIdentifier("p");
            var secondDeclaration = _factory.NewIdentifier("q");
            lateBinder.AddLateBoundAssignmentDeclarationToSymbol(firstDeclaration, lateTarget);
            var assignment = lateTarget.Exports()!.Get(AstTools.InternalSymbolNameAssignmentDeclaration) ??
                throw new InvalidOperationException("Late-bound assignment symbol was not created.");
            var firstCount = lateBinder.SymbolCount;
            var firstDeclarations = assignment.Declarations()!;
            lateBinder.AddLateBoundAssignmentDeclarationToSymbol(secondDeclaration, lateTarget);
            var assignmentAfter = lateTarget.Exports()!.Get(AstTools.InternalSymbolNameAssignmentDeclaration) ??
                throw new InvalidOperationException("Late-bound assignment symbol disappeared.");
            var secondDeclarations = assignmentAfter.Declarations()!;
            Line(
                "late-bound",
                "count=" + lateBinder.SymbolCount,
                "firstCount=" + firstCount,
                "exists=" + FormatValue(true),
                "same=" + FormatValue(ReferenceEquals(assignment, assignmentAfter)),
                "name=" + FormatValue(assignment.Name() == AstTools.InternalSymbolNameAssignmentDeclaration),
                "flags=" + (uint)assignment.Flags(),
                "firstLen=" + firstDeclarations.Length,
                "secondLen=" + secondDeclarations.Length,
                "firstSame=" + FormatValue(firstDeclarations.Length == 1 && ReferenceEquals(firstDeclarations[0], firstDeclaration)),
                "secondSame=" + FormatValue(
                    secondDeclarations.Length == 2 &&
                    ReferenceEquals(secondDeclarations[0], firstDeclaration) &&
                    ReferenceEquals(secondDeclarations[1], secondDeclaration)));

            var commonJSBinder = NewOracleBinder();
            var moduleSymbol = commonJSBinder.NewSymbol(SymbolFlags.ValueModule, "mod");
            var moduleExports = AstTools.GetExports(moduleSymbol, commonJSBinder.SymbolExtraArena);
            var exportEquals = commonJSBinder.NewSymbol(SymbolFlags.Property, AstTools.InternalSymbolNameExportEquals);
            var typeOnly = commonJSBinder.NewSymbol(SymbolFlags.Interface, "TypeOnly");
            var classValue = commonJSBinder.NewSymbol(SymbolFlags.Class, "ClassValue");
            var namespaceOnly = commonJSBinder.NewSymbol(SymbolFlags.NamespaceModule, "NsOnly");
            var functionOnly = commonJSBinder.NewSymbol(SymbolFlags.Function, "FunctionOnly");
            moduleExports.Set(exportEquals.Name(), exportEquals);
            moduleExports.Set("TypeOnly", typeOnly);
            moduleExports.Set("ClassValue", classValue);
            moduleExports.Set("NsOnly", namespaceOnly);
            moduleExports.Set("FunctionOnly", functionOnly);
            var countBeforeCommonJS = commonJSBinder.SymbolCount;
            commonJSBinder.BindCommonJSTypeExports(moduleSymbol);
            var promoted = exportEquals.Exports()!;
            Line(
                "commonjs-type-exports",
                "keys=" + string.Join(',', promoted.Keys()),
                "flags=" + (uint)exportEquals.Flags(),
                "countSame=" + FormatValue(commonJSBinder.SymbolCount == countBeforeCommonJS),
                "type=" + FormatValue(ReferenceEquals(promoted.Get("TypeOnly"), typeOnly)),
                "class=" + FormatValue(ReferenceEquals(promoted.Get("ClassValue"), classValue)),
                "namespace=" + FormatValue(ReferenceEquals(promoted.Get("NsOnly"), namespaceOnly)),
                "functionAbsent=" + FormatValue(promoted.Get("FunctionOnly") is null),
                "len=" + promoted.Len());

            var noExportEqualsModule = commonJSBinder.NewSymbol(SymbolFlags.ValueModule, "plain");
            AstTools.GetExports(noExportEqualsModule, commonJSBinder.SymbolExtraArena).Set("Kept", functionOnly);
            commonJSBinder.BindCommonJSTypeExports(noExportEqualsModule);
            Line(
                "commonjs-no-export-equals",
                "kept=" + FormatValue(ReferenceEquals(noExportEqualsModule.Exports()!.Get("Kept"), functionOnly)));

            var expandoBinder = NewOracleBinder();
            var expandoContainer = _factory.NewIdentifier("container");
            var expandoBlock = _factory.NewBlock(null, false);
            var expandoFirst = _factory.NewIdentifier("p");
            var expandoSecond = _factory.NewIdentifier("q");
            expandoBinder.Container = expandoContainer;
            expandoBinder.BlockScopeContainer = expandoBlock;
            expandoBinder.BindExpandoPropertyAssignment(expandoFirst);
            expandoBinder.BindExpandoPropertyAssignment(expandoSecond);
            var assignments = expandoBinder.ExpandoAssignments!;
            Line(
                "expando-assignment",
                "len=" + assignments.Count,
                "first=" + FormatValue(ReferenceEquals(assignments[0].Node, expandoFirst)),
                "second=" + FormatValue(ReferenceEquals(assignments[1].Node, expandoSecond)),
                "containers=" + FormatValue(
                    ReferenceEquals(assignments[0].Container, expandoContainer) &&
                    ReferenceEquals(assignments[1].Container, expandoContainer)),
                "blocks=" + FormatValue(
                    ReferenceEquals(assignments[0].BlockScopeContainer, expandoBlock) &&
                    ReferenceEquals(assignments[1].BlockScopeContainer, expandoBlock)));

            var labelBinder = NewOracleBinder();
            var label1 = new ActiveLabel { Name = "a" };
            var label2 = new ActiveLabel { Name = "b" };
            var label3 = new ActiveLabel { Name = "c" };
            label1.Next = label2;
            label2.Next = label3;
            labelBinder.ActiveLabelList = label1;
            var found = labelBinder.FindActiveLabel("b");
            var missing = labelBinder.FindActiveLabel("missing");
            var sentinel = labelBinder.CreateBranchLabel();
            var target = labelBinder.CreateBranchLabel();
            label3.ContinueTargetLabel = sentinel;
            var innerNode = _factory.NewIdentifier("x");
            var labeled1 = _factory.NewLabeledStatement(_factory.NewIdentifier("a"), innerNode);
            innerNode.Parent = labeled1;
            var labeled2 = _factory.NewLabeledStatement(_factory.NewIdentifier("b"), labeled1);
            labeled1.Parent = labeled2;
            labeled2.Parent = RawNode(Kind.ExpressionStatement);
            var resultTarget = labelBinder.SetContinueTarget(innerNode, target);
            Line(
                "labels",
                "found=" + FormatValue(ReferenceEquals(found, label2)),
                "missingNil=" + FormatValue(missing is null),
                "result=" + FormatValue(ReferenceEquals(resultTarget, target)),
                "first=" + FormatValue(ReferenceEquals(label1.ContinueTargetLabel, target)),
                "second=" + FormatValue(ReferenceEquals(label2.ContinueTargetLabel, target)),
                "thirdPreserved=" + FormatValue(ReferenceEquals(label3.ContinueTargetLabel, sentinel)));

            var breakBinder = NewOracleBinder();
            var startFlow = breakBinder.NewFlowNode(FlowFlags.Start);
            breakBinder.CurrentFlow = startFlow;
            var breakLabel = breakBinder.CreateBranchLabel();
            breakBinder.BindBreakOrContinueFlow(breakLabel);
            Line(
                "break-flow",
                "head=" + FormatValue(ReferenceEquals(breakLabel.Antecedents?.Flow, startFlow)),
                "unreachable=" + FormatValue(ReferenceEquals(breakBinder.CurrentFlow, breakBinder.UnreachableFlow)),
                "effects=" + FormatValue(breakBinder.HasFlowEffects),
                "anteFlags=" + (uint)startFlow.Flags);

            var nullBreakBinder = NewOracleBinder();
            var unchangedFlow = nullBreakBinder.NewFlowNode(FlowFlags.Start);
            nullBreakBinder.CurrentFlow = unchangedFlow;
            nullBreakBinder.BindBreakOrContinueFlow(null);
            Line(
                "break-flow-nil",
                "unchanged=" + FormatValue(ReferenceEquals(nullBreakBinder.CurrentFlow, unchangedFlow)),
                "effects=" + FormatValue(nullBreakBinder.HasFlowEffects));

            var branchBinder = NewOracleBinder();
            var oldTrue = branchBinder.CreateBranchLabel();
            var oldFalse = branchBinder.CreateBranchLabel();
            var newTrue = branchBinder.CreateBranchLabel();
            var newFalse = branchBinder.CreateBranchLabel();
            var replacement = branchBinder.CreateBranchLabel();
            branchBinder.CurrentTrueTarget = oldTrue;
            branchBinder.CurrentFalseTarget = oldFalse;
            var seenTrue = false;
            var seenFalse = false;
            var seenValue = false;
            var valueNode = _factory.NewIdentifier("value");
            branchBinder.DoWithConditionalBranches(
                (binder, value) =>
                {
                    seenTrue = ReferenceEquals(binder.CurrentTrueTarget, newTrue);
                    seenFalse = ReferenceEquals(binder.CurrentFalseTarget, newFalse);
                    seenValue = ReferenceEquals(value, valueNode);
                    binder.CurrentTrueTarget = replacement;
                    return true;
                },
                valueNode,
                newTrue,
                newFalse);
            Line(
                "conditional-branches",
                "seenTrue=" + FormatValue(seenTrue),
                "seenFalse=" + FormatValue(seenFalse),
                "seenValue=" + FormatValue(seenValue),
                "restoredTrue=" + FormatValue(ReferenceEquals(branchBinder.CurrentTrueTarget, oldTrue)),
                "restoredFalse=" + FormatValue(ReferenceEquals(branchBinder.CurrentFalseTarget, oldFalse)));

            var logicalCases = new (string Name, Node Expression)[]
            {
                ("and-assign", _tree.Binary(_tree.Id("a"), Kind.AmpersandAmpersandEqualsToken, _tree.Id("b"))),
                ("or-assign-parenthesized", _tree.Paren(_tree.Binary(_tree.Id("a"), Kind.BarBarEqualsToken, _tree.Id("b")))),
                ("nullish-assign-nested", _tree.Paren(_tree.Paren(_tree.Binary(_tree.Id("a"), Kind.QuestionQuestionEqualsToken, _tree.Id("b"))))),
                ("assign", _tree.Binary(_tree.Id("a"), Kind.EqualsToken, _tree.Id("b"))),
                ("logical-and", _tree.Binary(_tree.Id("a"), Kind.AmpersandAmpersandToken, _tree.Id("b"))),
                ("parenthesized-identifier", _tree.Paren(_tree.Id("a"))),
            };
            foreach (var item in logicalCases)
            {
                Line("logical-assignment", item.Name, Binder.IsLogicalAssignmentExpression(item.Expression));
            }

            var baseNode = _tree.Id("a");
            var propertyLeft = _tree.Prop(baseNode, _tree.Id("c"), false);
            var binaryAssignment = _tree.Binary(propertyLeft, Kind.EqualsToken, _tree.Id("d"));
            var elementLeft = _tree.Elem(baseNode, _tree.Id("c"), false);
            var elementAssignment = _tree.Binary(elementLeft, Kind.EqualsToken, _tree.Id("d"));
            var firstArgument = _tree.Id("arg");
            var callHelper = _tree.Call(_tree.Id("helper"), [firstArgument, _tree.Id("other")], false);
            Line(
                "property-parent",
                "binaryProperty=" + FormatValue(ReferenceEquals(Binder.GetParentOfPropertyAssignment(binaryAssignment), baseNode)),
                "binaryElement=" + FormatValue(ReferenceEquals(Binder.GetParentOfPropertyAssignment(elementAssignment), baseNode)),
                "callArgument=" + FormatValue(ReferenceEquals(Binder.GetParentOfPropertyAssignment(callHelper), firstArgument)));

            Line(
                "generator-expression",
                "asterisk=" + FormatValue(Binder.IsGeneratorFunctionExpression(_factory.NewFunctionExpression(null, _factory.NewToken(Kind.AsteriskToken), null, null, null, null, null, null))),
                "plain=" + FormatValue(Binder.IsGeneratorFunctionExpression(_factory.NewFunctionExpression(null, null, null, null, null, null, null, null))),
                "declaration=" + FormatValue(Binder.IsGeneratorFunctionExpression(_factory.NewFunctionDeclaration(null, _factory.NewToken(Kind.AsteriskToken), null, null, null, null, null, null))),
                "arrow=" + FormatValue(Binder.IsGeneratorFunctionExpression(_factory.NewArrowFunction(null, null, null, null, null, null, null))));

            Line(
                "eval-arguments",
                "eval=" + FormatValue(Binder.IsEvalOrArgumentsIdentifier(_factory.NewIdentifier("eval"))),
                "arguments=" + FormatValue(Binder.IsEvalOrArgumentsIdentifier(_factory.NewIdentifier("arguments"))),
                "other=" + FormatValue(Binder.IsEvalOrArgumentsIdentifier(_factory.NewIdentifier("other"))),
                "string=" + FormatValue(Binder.IsEvalOrArgumentsIdentifier(_factory.NewStringLiteral("eval", TokenFlags.None))));

            const string jsDocRangeText = "   @satisfies value satisfies T";
            var jsDocRangeFile = _factory
                .NewSourceFile(default, jsDocRangeText, null, _factory.NewToken(Kind.EndOfFile))
                .AsSourceFile();
            var tagName = _factory.NewIdentifier("satisfies");
            tagName.Loc = new TextRange(4, 13);
            var targetType = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
            targetType.Flags |= NodeFlags.Reparsed;
            targetType.Loc = new TextRange(30, 31);
            var tagType = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
            tagType.Loc = new TextRange(30, 31);
            var jsDocType = _factory.NewJSDocTypeExpression(tagType);
            var satisfiesTag = _factory.NewJSDocSatisfiesTag(tagName, jsDocType, null);
            var jsDoc = _factory.NewJSDoc(null, _factory.NewNodeList([satisfiesTag]));
            var holder = _factory.NewVariableStatement(null, null);
            holder.Flags |= NodeFlags.HasJSDoc;
            var rangeExpression = _factory.NewIdentifier("value");
            var rangeSatisfies = _factory.NewSatisfiesExpression(rangeExpression, targetType);
            rangeExpression.Parent = rangeSatisfies;
            targetType.Parent = rangeSatisfies;
            rangeSatisfies.Parent = holder;
            jsDocRangeFile.SetJSDocCache(new Dictionary<Node, Node[]?> { [holder] = [jsDoc] });
            var jsDocRange = Binder.GetErrorRangeForNode(jsDocRangeFile, rangeSatisfies);

            var plainType = _factory.NewKeywordTypeNode(Kind.AnyKeyword);
            var plainExpression = _factory.NewIdentifier("value");
            var plainSatisfies = _factory.NewSatisfiesExpression(plainExpression, plainType);
            plainExpression.Loc = new TextRange(20, 25);
            plainExpression.Parent = plainSatisfies;
            plainType.Parent = plainSatisfies;
            var plainRange = Binder.GetErrorRangeForNode(jsDocRangeFile, plainSatisfies);
            Line(
                "jsdoc-satisfies-range",
                "pos=" + jsDocRange.Pos,
                "end=" + jsDocRange.End,
                "plainPos=" + plainRange.Pos,
                "plainEnd=" + plainRange.End);
        }

        private static string BinderHex(string text)
        {
            var builder = new StringBuilder();
            foreach (var character in text)
            {
                if (character == '\u00FE')
                {
                    builder.Append("fe");
                }
                else if (character < 0x80)
                {
                    builder.Append(((int)character).ToString("x2", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(Convert.ToHexString(Encoding.UTF8.GetBytes(character.ToString())).ToLowerInvariant());
                }
            }

            return builder.ToString();
        }

        private void WriteDeclareSymbol()
        {
            Node Id(string name) => _factory.NewIdentifier(name);

            static void Loc(Node node, int pos, int end)
            {
                node.Loc = new TextRange(pos, end);
            }

            ModifierList Mods(Kind kind) => _factory.NewModifierList([_factory.NewToken(kind)]);

            SourceFile NewFile(string text)
            {
                return _factory.NewSourceFile(default, text, null, _factory.NewToken(Kind.EndOfFile)).AsSourceFile();
            }

            void DeclarationName(string label, Node node)
            {
                var binder = NewOracleBinder();
                Line("declaration-name", label, BinderHex(binder.GetDeclarationName(node)));
            }

            Node FunctionWithName(string name) =>
                _factory.NewFunctionDeclaration(null, null, Id(name), null, null, null, null, null);

            DeclarationName("function", FunctionWithName("foo"));
            DeclarationName("export-equals", _factory.NewExportAssignment(null, true, null, Id("x")));
            DeclarationName("export-default", _factory.NewExportAssignment(null, false, null, Id("x")));
            DeclarationName("module-string", _factory.NewModuleDeclaration(null, Kind.ModuleKeyword, _tree.Str("pkg"), null, null));
            var patternModule = _factory.NewModuleDeclaration(
                null,
                Kind.ModuleKeyword,
                _tree.Str("pkg/*"),
                _factory.NewTypeLiteralNode(null),
                null);
            DeclarationName("module-pattern", patternModule);
            DeclarationName("module-global", _factory.NewModuleDeclaration(null, Kind.GlobalKeyword, Id("global"), null, null));

            var classNode = NodeCasts.AsClassDeclaration(
                _factory.NewClassDeclaration(null, Id("C"), null, null, null));
            classNode.Symbol = Symbol.NewSymbol();
            var privateProperty = _factory.NewPropertyDeclaration(
                null,
                _factory.NewPrivateIdentifier("slot"),
                null,
                null,
                null);
            privateProperty.Parent = classNode.AsNode();
            DeclarationName("private", privateProperty);
            DeclarationName(
                "computed-string",
                _factory.NewPropertyDeclaration(null, _factory.NewComputedPropertyName(_tree.Str("abc")), null, null, null));
            DeclarationName(
                "computed-signed",
                _factory.NewPropertyDeclaration(
                    null,
                    _factory.NewComputedPropertyName(
                        _factory.NewPrefixUnaryExpression(Kind.MinusToken, _tree.Num("1"))),
                    null,
                    null,
                    null));
            DeclarationName(
                "jsx-namespaced",
                _factory.NewPropertyDeclaration(
                    null,
                    _factory.NewJsxNamespacedName(Id("ns"), Id("tag")),
                    null,
                    null,
                    null));
            DeclarationName("constructor", _factory.NewConstructorDeclaration(null, null, null, null, null, null));
            DeclarationName("function-type", _factory.NewFunctionTypeNode(null, null, null));
            DeclarationName("constructor-type", _factory.NewConstructorTypeNode(null, null, null, null));
            DeclarationName("index-signature", _factory.NewIndexSignatureDeclaration(null, null, null));
            DeclarationName("export-declaration", _factory.NewExportDeclaration(null, false, null, null, null));
            DeclarationName("source-file", NewFile(string.Empty));
            DeclarationName(
                "binary",
                _factory.NewBinaryExpression(
                    null,
                    Id("a"),
                    null,
                    _factory.NewToken(Kind.EqualsToken),
                    Id("b")));

            {
                var binder = NewOracleBinder();
                var file = NewFile("function f() {}\nfunction f() {}");
                var table = SymbolTable.NewSymbolTable();
                var firstName = Id("f");
                var secondName = Id("f");
                var first = _factory.NewFunctionDeclaration(null, null, firstName, null, null, null, null, null);
                var second = _factory.NewFunctionDeclaration(null, null, secondName, null, null, null, null, null);
                first.Parent = file.AsNode();
                second.Parent = file.AsNode();
                firstName.Parent = first;
                secondName.Parent = second;
                Loc(firstName, 9, 10);
                Loc(first, 0, 17);
                Loc(secondName, 26, 27);
                Loc(second, 18, 35);
                var firstSymbol = binder.DeclareSymbol(
                    table,
                    null,
                    first,
                    SymbolFlags.Function,
                    SymbolFlags.FunctionExcludes);
                var secondSymbol = binder.DeclareSymbol(
                    table,
                    null,
                    second,
                    SymbolFlags.Function,
                    SymbolFlags.FunctionExcludes);
                Line(
                    "declare-merge",
                    "same=" + FormatValue(ReferenceEquals(firstSymbol, secondSymbol)),
                    "table=" + FormatValue(ReferenceEquals(table.Get("f"), firstSymbol)),
                    "flags=" + (uint)firstSymbol.Flags(),
                    "name=" + firstSymbol.Name(),
                    "count=" + binder.SymbolCount,
                    "decls=" + string.Join(',', firstSymbol.Declarations()!.Length, FormatValue(ReferenceEquals(firstSymbol.Declarations()![0], first)), FormatValue(ReferenceEquals(firstSymbol.Declarations()![1], second))),
                    "symbols=" + string.Join(',', FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(first)!.Symbol, firstSymbol)), FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(second)!.Symbol, firstSymbol))),
                    "valueFirst=" + FormatValue(ReferenceEquals(firstSymbol.ValueDeclaration(), first)),
                    "localNil=" + FormatValue(NodeAccessors.ExportableData(first)!.LocalSymbol is null),
                    "diags=" + (file.BindDiagnostics()?.Length ?? 0));
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("let x; class x {}");
                binder.File = file;
                var table = SymbolTable.NewSymbolTable();
                var firstName = Id("x");
                var secondName = Id("x");
                var first = _factory.NewVariableDeclaration(firstName, null, null, null);
                var second = _factory.NewClassDeclaration(null, secondName, null, null, null);
                first.Parent = file.AsNode();
                second.Parent = file.AsNode();
                firstName.Parent = first;
                secondName.Parent = second;
                Loc(firstName, 4, 5);
                Loc(first, 0, 6);
                Loc(secondName, 13, 14);
                Loc(second, 7, 16);
                var oldSymbol = binder.DeclareSymbol(
                    table,
                    null,
                    first,
                    SymbolFlags.BlockScopedVariable,
                    SymbolFlags.BlockScopedVariableExcludes);
                var newSymbol = binder.DeclareSymbol(
                    table,
                    null,
                    second,
                    SymbolFlags.Class,
                    SymbolFlags.ClassExcludes);
                var diagnostics = file.BindDiagnostics()!;
                Line(
                    "declare-conflict-block",
                    "same=" + FormatValue(ReferenceEquals(oldSymbol, newSymbol)),
                    "tableOld=" + FormatValue(ReferenceEquals(table.Get("x"), oldSymbol)),
                    "oldFlags=" + (uint)oldSymbol.Flags(),
                    "newFlags=" + (uint)newSymbol.Flags(),
                    "count=" + binder.SymbolCount,
                    "oldDecls=" + oldSymbol.Declarations()!.Length,
                    "newDecls=" + newSymbol.Declarations()!.Length,
                    "slots=" + string.Join(',', FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(first)!.Symbol, oldSymbol)), FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(second)!.Symbol, newSymbol))),
                    "diagCount=" + diagnostics.Length,
                    "codes=" + string.Join(',', diagnostics[0].Code(), diagnostics[1].Code()),
                    "ranges=" + string.Join(',', $"{diagnostics[0].Pos()}-{diagnostics[0].End()}", $"{diagnostics[1].Pos()}-{diagnostics[1].End()}"),
                    "args=" + string.Join(',', diagnostics[0].MessageArgs()![0], diagnostics[1].MessageArgs()![0]),
                    "related=" + string.Join(',', diagnostics[0].RelatedInformation()?.Length ?? 0, diagnostics[1].RelatedInformation()?.Length ?? 0));
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("var y; class y {}");
                binder.File = file;
                var table = SymbolTable.NewSymbolTable();
                var firstName = Id("y");
                var secondName = Id("y");
                var first = _factory.NewVariableDeclaration(firstName, null, null, null);
                var second = _factory.NewClassDeclaration(null, secondName, null, null, null);
                first.Parent = file.AsNode();
                second.Parent = file.AsNode();
                firstName.Parent = first;
                secondName.Parent = second;
                Loc(firstName, 4, 5);
                Loc(first, 0, 6);
                Loc(secondName, 13, 14);
                Loc(second, 7, 16);
                binder.DeclareSymbol(
                    table,
                    null,
                    first,
                    SymbolFlags.FunctionScopedVariable,
                    SymbolFlags.FunctionScopedVariableExcludes);
                binder.DeclareSymbol(
                    table,
                    null,
                    second,
                    SymbolFlags.Class,
                    SymbolFlags.ClassExcludes);
                var diagnostics = file.BindDiagnostics()!;
                Line(
                    "declare-conflict-duplicate",
                    "codes=" + string.Join(',', diagnostics[0].Code(), diagnostics[1].Code()),
                    "ranges=" + string.Join(',', $"{diagnostics[0].Pos()}-{diagnostics[0].End()}", $"{diagnostics[1].Pos()}-{diagnostics[1].End()}"),
                    "args=" + string.Join(',', diagnostics[0].MessageArgs()![0], diagnostics[1].MessageArgs()![0]));
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("m m m m m");
                binder.File = file;
                var table = SymbolTable.NewSymbolTable();
                var first = _factory.NewPropertyDeclaration(null, Id("m"), null, null, null);
                var second = _factory.NewMethodDeclaration(null, null, Id("m"), null, null, null, null, null, null);
                var oldSymbol = binder.DeclareSymbolEx(
                    table,
                    null,
                    first,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    true,
                    false);
                var newSymbol = binder.DeclareSymbolEx(
                    table,
                    null,
                    second,
                    SymbolFlags.Method,
                    SymbolFlags.MethodExcludes,
                    false,
                    false);

                var normalBinder = NewOracleBinder();
                var normalTable = SymbolTable.NewSymbolTable();
                var normalNode = _factory.NewPropertyDeclaration(null, Id("m"), null, null, null);
                var replaceableNode = _factory.NewPropertyDeclaration(null, Id("m"), null, null, null);
                var normalSymbol = normalBinder.DeclareSymbol(
                    normalTable,
                    null,
                    normalNode,
                    SymbolFlags.Property,
                    SymbolFlags.None);
                var earlyResult = normalBinder.DeclareSymbolEx(
                    normalTable,
                    null,
                    replaceableNode,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    true,
                    false);

                var replaceableBinder = NewOracleBinder();
                var replaceableTable = SymbolTable.NewSymbolTable();
                var replaceableFirst = _factory.NewPropertyDeclaration(null, Id("m"), null, null, null);
                var replaceableSecond = _factory.NewPropertyDeclaration(null, Id("m"), null, null, null);
                var replaceableSymbol1 = replaceableBinder.DeclareSymbolEx(
                    replaceableTable,
                    null,
                    replaceableFirst,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    true,
                    false);
                var replaceableSymbol2 = replaceableBinder.DeclareSymbolEx(
                    replaceableTable,
                    null,
                    replaceableSecond,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    true,
                    false);
                Line(
                    "declare-replaceable",
                    "discarded=" + FormatValue(!ReferenceEquals(oldSymbol, newSymbol)),
                    "tableNew=" + FormatValue(ReferenceEquals(table.Get("m"), newSymbol)),
                    "oldFlags=" + (uint)oldSymbol.Flags(),
                    "oldDecls=" + oldSymbol.Declarations()!.Length,
                    "newFlags=" + (uint)newSymbol.Flags(),
                    "slots=" + string.Join(',', FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(first)!.Symbol, oldSymbol)), FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(second)!.Symbol, newSymbol))),
                    "diags=" + (file.BindDiagnostics()?.Length ?? 0),
                    "earlySame=" + FormatValue(ReferenceEquals(earlyResult, normalSymbol)),
                    "earlyNodeNil=" + FormatValue(NodeAccessors.DeclarationData(replaceableNode)!.Symbol is null),
                    "earlyDecls=" + normalSymbol.Declarations()!.Length,
                    "earlyCount=" + normalBinder.SymbolCount,
                    "bothSame=" + FormatValue(ReferenceEquals(replaceableSymbol1, replaceableSymbol2)),
                    "bothFlags=" + (uint)replaceableSymbol1.Flags(),
                    "bothDecls=" + replaceableSymbol1.Declarations()!.Length);
            }

            {
                var binder = NewOracleBinder();
                var table = SymbolTable.NewSymbolTable();
                var existing = binder.NewSymbol(
                    SymbolFlags.FunctionScopedVariable | SymbolFlags.Assignment,
                    "a");
                table.Set("a", existing);
                var node = _factory.NewVariableDeclaration(Id("a"), null, null, null);
                var result = binder.DeclareSymbol(
                    table,
                    null,
                    node,
                    SymbolFlags.BlockScopedVariable,
                    SymbolFlags.BlockScopedVariableExcludes);
                Line(
                    "declare-assignment-merge",
                    "same=" + FormatValue(ReferenceEquals(result, existing)),
                    "flags=" + (uint)result.Flags(),
                    "decls=" + result.Declarations()!.Length,
                    "slot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(node)!.Symbol, existing)),
                    "count=" + binder.SymbolCount);
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("foo bar");
                binder.File = file;
                var table = SymbolTable.NewSymbolTable();
                var parent = binder.NewSymbol(SymbolFlags.ValueModule, "mod");
                var firstName = Id("foo");
                var secondName = Id("bar");
                var first = _factory.NewFunctionDeclaration(Mods(Kind.DefaultKeyword), null, firstName, null, null, null, null, null);
                var second = _factory.NewFunctionDeclaration(Mods(Kind.DefaultKeyword), null, secondName, null, null, null, null, null);
                first.Parent = file.AsNode();
                second.Parent = file.AsNode();
                firstName.Parent = first;
                secondName.Parent = second;
                Loc(firstName, 0, 3);
                Loc(first, 0, 3);
                Loc(secondName, 4, 7);
                Loc(second, 4, 7);
                var oldSymbol = binder.DeclareSymbol(table, parent, first, SymbolFlags.Function, SymbolFlags.All);
                var newSymbol = binder.DeclareSymbol(table, parent, second, SymbolFlags.Function, SymbolFlags.All);
                var diagnostics = file.BindDiagnostics()!;
                Line(
                    "declare-default-conflict",
                    "same=" + FormatValue(ReferenceEquals(oldSymbol, newSymbol)),
                    "tableOld=" + FormatValue(ReferenceEquals(table.Get(AstTools.InternalSymbolNameDefault), oldSymbol)),
                    "oldName=" + BinderHex(oldSymbol.Name()),
                    "newName=" + BinderHex(newSymbol.Name()),
                    "count=" + binder.SymbolCount,
                    "codes=" + string.Join(',', diagnostics[0].Code(), diagnostics[1].Code()),
                    "ranges=" + string.Join(',', $"{diagnostics[0].Pos()}-{diagnostics[0].End()}", $"{diagnostics[1].Pos()}-{diagnostics[1].End()}"),
                    "related=" + string.Join(
                        ',',
                        $"{diagnostics[0].RelatedInformation()![0].Code()}:{diagnostics[0].RelatedInformation()![0].Pos()}",
                        $"{diagnostics[1].RelatedInformation()![0].Code()}:{diagnostics[1].RelatedInformation()![0].Pos()}"));
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("E E");
                binder.File = file;
                var table = SymbolTable.NewSymbolTable();
                var firstName = Id("E");
                var secondName = Id("E");
                var first = _factory.NewEnumDeclaration(null, firstName, null);
                var second = _factory.NewClassDeclaration(null, secondName, null, null, null);
                first.Parent = file.AsNode();
                second.Parent = file.AsNode();
                firstName.Parent = first;
                secondName.Parent = second;
                Loc(firstName, 0, 1);
                Loc(first, 0, 1);
                Loc(secondName, 2, 3);
                Loc(second, 2, 3);
                binder.DeclareSymbol(table, null, first, SymbolFlags.RegularEnum, SymbolFlags.RegularEnumExcludes);
                binder.DeclareSymbol(table, null, second, SymbolFlags.Class, SymbolFlags.ClassExcludes);
                var diagnostics = file.BindDiagnostics()!;
                Line(
                    "declare-enum-conflict",
                    "codes=" + string.Join(',', diagnostics[0].Code(), diagnostics[1].Code()),
                    "ranges=" + string.Join(',', $"{diagnostics[0].Pos()}-{diagnostics[0].End()}", $"{diagnostics[1].Pos()}-{diagnostics[1].End()}"),
                    "argsNil=" + string.Join(',', FormatValue(diagnostics[0].MessageArgs() is null), FormatValue(diagnostics[1].MessageArgs() is null)));
            }

            {
                var binder = NewOracleBinder();
                var table = SymbolTable.NewSymbolTable();
                var computedNode = _factory.NewVariableDeclaration(Id("ignored"), null, null, null);
                var computedSymbol = binder.DeclareSymbolEx(
                    table,
                    null,
                    computedNode,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    false,
                    true);
                var missingNode = _factory.NewVariableDeclaration(null, null, null, null);
                var missingSymbol = binder.DeclareSymbol(
                    table,
                    null,
                    missingNode,
                    SymbolFlags.Property,
                    SymbolFlags.None);
                Line(
                    "declare-computed-missing",
                    "computedName=" + BinderHex(computedSymbol.Name()),
                    "computedTable=" + FormatValue(ReferenceEquals(table.Get(AstTools.InternalSymbolNameComputed), computedSymbol)),
                    "computedSlot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(computedNode)!.Symbol, computedSymbol)),
                    "missingName=" + BinderHex(missingSymbol.Name()),
                    "missingTable=" + FormatValue(table.Get(AstTools.InternalSymbolNameMissing) is null),
                    "missingSlot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(missingNode)!.Symbol, missingSymbol)),
                    "count=" + binder.SymbolCount,
                    "tableLen=" + table.Len());
            }
        }

        private void WriteScopeBinding()
        {
            Node Id(string name) => _factory.NewIdentifier(name);

            ModifierList Mods(Kind kind) => _factory.NewModifierList([_factory.NewToken(kind)]);

            SourceFile NewFile(string text)
            {
                return _factory.NewSourceFile(default, text, null, _factory.NewToken(Kind.EndOfFile)).AsSourceFile();
            }

            {
                var binder = NewOracleBinder();
                var block = _factory.NewBlock(null, false);
                var first = Binder.GetLocals(block);
                var second = Binder.GetLocals(block);
                Line(
                    "locals",
                    "same=" + FormatValue(ReferenceEquals(first, second)),
                    "len=" + first.Len(),
                    "nonNil=" + FormatValue(first is not null));
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("x");
                binder.File = file;
                var node = _factory.NewVariableDeclaration(Id("x"), null, null, null);
                node.Parent = file.AsNode();
                var symbol = binder.DeclareSourceFileMember(
                    node,
                    SymbolFlags.FunctionScopedVariable,
                    SymbolFlags.FunctionScopedVariableExcludes);
                Line(
                    "sourcefile-global",
                    "locals=" + FormatValue(ReferenceEquals(symbol, file.Locals!.Get("x"))),
                    "parentNil=" + FormatValue(symbol.Parent() is null),
                    "slot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(node)!.Symbol, symbol)),
                    "exportsNil=" + FormatValue(file.Symbol is null || file.Symbol.Exports() is null),
                    "count=" + binder.SymbolCount);
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("export function f() {}");
                binder.File = file;
                file.ExternalModuleIndicator = file.AsNode();
                file.Symbol = binder.NewSymbol(SymbolFlags.ValueModule, "\"mod\"");
                binder.Container = file.AsNode();
                var node = _factory.NewFunctionDeclaration(
                    Mods(Kind.ExportKeyword),
                    null,
                    Id("f"),
                    null,
                    null,
                    null,
                    null,
                    null);
                node.Parent = file.AsNode();
                var local = binder.DeclareSourceFileMember(node, SymbolFlags.Function, SymbolFlags.FunctionExcludes);
                var exported = local.ExportSymbol()!;
                Line(
                    "sourcefile-external",
                    "localFlags=" + (uint)local.Flags(),
                    "localParentNil=" + FormatValue(local.Parent() is null),
                    "exportFlags=" + (uint)exported.Flags(),
                    "exportParent=" + FormatValue(ReferenceEquals(exported.Parent(), file.Symbol)),
                    "nodeSymbolExport=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(node)!.Symbol, exported)),
                    "nodeLocal=" + FormatValue(ReferenceEquals(NodeAccessors.ExportableData(node)!.LocalSymbol, local)),
                    "locals=" + FormatValue(ReferenceEquals(file.Locals!.Get("f"), local)),
                    "exports=" + FormatValue(ReferenceEquals(file.Symbol.Exports()!.Get("f"), exported)),
                    "count=" + binder.SymbolCount);
            }

            {
                var binder = NewOracleBinder();
                var classNode = NodeCasts.AsClassDeclaration(
                    _factory.NewClassDeclaration(null, Id("C"), null, null, null));
                classNode.Symbol = binder.NewSymbol(SymbolFlags.Class, "C");
                binder.Container = classNode.AsNode();
                var staticMethod = _factory.NewMethodDeclaration(
                    Mods(Kind.StaticKeyword),
                    null,
                    Id("s"),
                    null,
                    null,
                    null,
                    null,
                    null,
                    null);
                var instanceProperty = _factory.NewPropertyDeclaration(null, Id("p"), null, null, null);
                var staticSymbol = binder.DeclareSymbolAndAddToSymbolTable(
                    staticMethod,
                    SymbolFlags.Method,
                    SymbolFlags.MethodExcludes);
                var instanceSymbol = binder.DeclareSymbolAndAddToSymbolTable(
                    instanceProperty,
                    SymbolFlags.Property,
                    SymbolFlags.PropertyExcludes);
                Line(
                    "class-members",
                    "exports=" + string.Join(',', classNode.Symbol.Exports()!.Keys()),
                    "members=" + string.Join(',', classNode.Symbol.Members()!.Keys()),
                    "staticParent=" + FormatValue(ReferenceEquals(staticSymbol.Parent(), classNode.Symbol)),
                    "instanceParent=" + FormatValue(ReferenceEquals(instanceSymbol.Parent(), classNode.Symbol)),
                    "staticSlot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(staticMethod)!.Symbol, staticSymbol)),
                    "instanceSlot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(instanceProperty)!.Symbol, instanceSymbol)),
                    "count=" + binder.SymbolCount);
            }

            {
                var binder = NewOracleBinder();
                var moduleNode = _factory.NewModuleDeclaration(null, Kind.ModuleKeyword, Id("M"), null, null);
                var moduleDeclaration = NodeCasts.AsModuleDeclaration(moduleNode);
                var moduleSymbol = binder.NewSymbol(SymbolFlags.ValueModule, "M");
                moduleDeclaration.Symbol = moduleSymbol;
                binder.Container = moduleNode;
                var exportSpecifier = _factory.NewExportSpecifier(false, null, Id("x"));
                var importEquals = _factory.NewImportEqualsDeclaration(null, false, Id("y"), null);
                exportSpecifier.Parent = moduleNode;
                importEquals.Parent = moduleNode;
                var exported = binder.DeclareModuleMember(
                    exportSpecifier,
                    SymbolFlags.Alias,
                    SymbolFlags.AliasExcludes);
                var local = binder.DeclareModuleMember(
                    importEquals,
                    SymbolFlags.Alias,
                    SymbolFlags.AliasExcludes);
                Line(
                    "module-aliases",
                    "exports=" + FormatValue(ReferenceEquals(moduleSymbol.Exports()!.Get("x"), exported)),
                    "locals=" + FormatValue(ReferenceEquals(moduleDeclaration.Locals!.Get("y"), local)),
                    "exportParent=" + FormatValue(ReferenceEquals(exported.Parent(), moduleSymbol)),
                    "localParentNil=" + FormatValue(local.Parent() is null),
                    "exportDeclLen=" + exported.Declarations()!.Length,
                    "localDeclLen=" + local.Declarations()!.Length);
            }

            {
                var binder = NewOracleBinder();
                var file = NewFile("class x {} class y {} class z {}");
                binder.File = file;
                file.ExternalModuleIndicator = file.AsNode();
                file.Flags |= NodeFlags.ExportContext;
                file.Symbol = binder.NewSymbol(SymbolFlags.ValueModule, "mod");
                binder.Container = file.AsNode();
                binder.BlockScopeContainer = file.AsNode();
                var externalNode = _factory.NewClassDeclaration(null, Id("x"), null, null, null);
                externalNode.Parent = file.AsNode();
                binder.BindBlockScopedDeclaration(
                    externalNode,
                    SymbolFlags.Class,
                    SymbolFlags.ClassExcludes);
                var externalExport = NodeAccessors.DeclarationData(externalNode)!.Symbol!;
                var externalLocal = NodeAccessors.ExportableData(externalNode)!.LocalSymbol!;

                binder.SeenCommonJSModuleIndicator = true;
                var commonJsNode = _factory.NewClassDeclaration(null, Id("y"), null, null, null);
                commonJsNode.Parent = file.AsNode();
                binder.BindBlockScopedDeclaration(
                    commonJsNode,
                    SymbolFlags.Class,
                    SymbolFlags.ClassExcludes);
                var commonJsExport = NodeAccessors.DeclarationData(commonJsNode)!.Symbol!;

                var blockBinder = NewOracleBinder();
                var block = _factory.NewBlock(null, false);
                blockBinder.BlockScopeContainer = block;
                var blockNode = _factory.NewClassDeclaration(null, Id("z"), null, null, null);
                blockBinder.BindBlockScopedDeclaration(
                    blockNode,
                    SymbolFlags.Class,
                    SymbolFlags.ClassExcludes);
                var blockSymbol = NodeAccessors.DeclarationData(blockNode)!.Symbol!;
                Line(
                    "block-scoped",
                    "externalLocal=" + FormatValue(ReferenceEquals(file.Locals!.Get("x"), externalLocal)),
                    "externalExport=" + FormatValue(ReferenceEquals(file.Symbol.Exports()!.Get("x"), externalExport)),
                    "commonJsExport=" + FormatValue(ReferenceEquals(file.Symbol.Exports()!.Get("y"), commonJsExport)),
                    "blockLocals=" + FormatValue(ReferenceEquals(Binder.GetLocals(block).Get("z"), blockSymbol)),
                    "distinctBinders=" + FormatValue(!ReferenceEquals(blockBinder, binder)));
            }

            {
                var binder = NewOracleBinder();
                var block = _factory.NewBlock(null, false);
                binder.BlockScopeContainer = block;
                var constEnum = _factory.NewEnumDeclaration(Mods(Kind.ConstKeyword), Id("C"), null);
                var regularEnum = _factory.NewEnumDeclaration(null, Id("E"), null);
                binder.BindEnumDeclaration(constEnum);
                binder.BindEnumDeclaration(regularEnum);
                var constSymbol = NodeAccessors.DeclarationData(constEnum)!.Symbol!;
                var regularSymbol = NodeAccessors.DeclarationData(regularEnum)!.Symbol!;
                var locals = Binder.GetLocals(block);
                Line(
                    "enum-binding",
                    "constFlags=" + (uint)constSymbol.Flags(),
                    "regularFlags=" + (uint)regularSymbol.Flags(),
                    "constTable=" + FormatValue(ReferenceEquals(locals.Get("C"), constSymbol)),
                    "regularTable=" + FormatValue(ReferenceEquals(locals.Get("E"), regularSymbol)),
                    "len=" + locals.Len());
            }

            {
                var binder = NewOracleBinder();
                var node = _factory.NewFunctionTypeNode(null, null, null);
                binder.BindFunctionOrConstructorType(node);
                var typeLiteral = NodeAccessors.DeclarationData(node)!.Symbol!;
                var signature = typeLiteral.Members()!.Get(AstTools.InternalSymbolNameCall) ??
                    throw new InvalidOperationException("Function type signature member was not created.");
                Line(
                    "function-type-symbol",
                    "count=" + binder.SymbolCount,
                    "typeFlags=" + (uint)typeLiteral.Flags(),
                    "member=" + FormatValue(signature.Name() == AstTools.InternalSymbolNameCall),
                    "signatureFlags=" + (uint)signature.Flags(),
                    "signatureName=" + BinderHex(signature.Name()));
            }

            {
                var callBinder = NewOracleBinder();
                var callContainer = _factory.NewCallSignatureDeclaration(null, null, null);
                callBinder.Container = callContainer;
                var ordinaryParam = _factory.NewTypeParameterDeclaration(null, Id("T"), null, null, null);
                ordinaryParam.Parent = callContainer;
                callBinder.BindTypeParameter(ordinaryParam);
                var ordinarySymbol = NodeAccessors.DeclarationData(ordinaryParam)!.Symbol!;

                var conditionalBinder = NewOracleBinder();
                var inferParam = _factory.NewTypeParameterDeclaration(null, Id("U"), null, null, null);
                var inferNode = _factory.NewInferTypeNode(inferParam);
                inferParam.Parent = inferNode;
                var conditional = _factory.NewConditionalTypeNode(null, inferNode, null, null);
                inferNode.Parent = conditional;
                NodeCasts.AsConditionalTypeNode(conditional).ExtendsType = inferNode;
                conditionalBinder.Container = conditional;
                conditionalBinder.BindTypeParameter(inferParam);
                var inferSymbol = NodeAccessors.DeclarationData(inferParam)!.Symbol!;

                var anonymousBinder = NewOracleBinder();
                var anonymousParam = _factory.NewTypeParameterDeclaration(null, Id("V"), null, null, null);
                var anonymousInfer = _factory.NewInferTypeNode(anonymousParam);
                anonymousParam.Parent = anonymousInfer;
                anonymousBinder.BindTypeParameter(anonymousParam);
                var anonymousSymbol = NodeAccessors.DeclarationData(anonymousParam)!.Symbol!;
                Line(
                    "type-parameter",
                    "ordinary=" + FormatValue(ReferenceEquals(Binder.GetLocals(callContainer).Get("T"), ordinarySymbol)),
                    "ordinaryParentNil=" + FormatValue(ordinarySymbol.Parent() is null),
                    "infer=" + FormatValue(ReferenceEquals(Binder.GetLocals(conditional).Get("U"), inferSymbol)),
                    "inferParentNil=" + FormatValue(inferSymbol.Parent() is null),
                    "anonymousFlags=" + (uint)anonymousSymbol.Flags(),
                    "anonymousSlot=" + FormatValue(ReferenceEquals(NodeAccessors.DeclarationData(anonymousParam)!.Symbol, anonymousSymbol)));
            }
        }
    }

    private sealed class Tree
    {
        private readonly NodeFactory _factory;

        internal Tree(NodeFactory factory)
        {
            _factory = factory;
        }

        internal Node Id(string text) => _factory.NewIdentifier(text);

        internal Node Str(string text) => _factory.NewStringLiteral(text, TokenFlags.None);

        internal Node Num(string text) => _factory.NewNumericLiteral(text, TokenFlags.None);

        internal Node Kw(Kind kind) => _factory.NewKeywordExpression(kind);

        internal Node Prop(Node expression, Node name, bool optional)
        {
            var question = optional ? _factory.NewToken(Kind.QuestionDotToken) : null;
            return _factory.NewPropertyAccessExpression(
                expression,
                question,
                name,
                optional ? NodeFlags.OptionalChain : NodeFlags.None);
        }

        internal Node Elem(Node expression, Node argument, bool optional)
        {
            var question = optional ? _factory.NewToken(Kind.QuestionDotToken) : null;
            return _factory.NewElementAccessExpression(
                expression,
                question,
                argument,
                optional ? NodeFlags.OptionalChain : NodeFlags.None);
        }

        internal Node Call(Node expression, Node[]? arguments, bool optional)
        {
            var question = optional ? _factory.NewToken(Kind.QuestionDotToken) : null;
            var list = _factory.NewNodeList(arguments);
            return _factory.NewCallExpression(
                expression,
                question,
                null,
                list,
                optional ? NodeFlags.OptionalChain : NodeFlags.None);
        }

        internal Node NonNull(Node expression, bool optional) =>
            _factory.NewNonNullExpression(expression, optional ? NodeFlags.OptionalChain : NodeFlags.None);

        internal Node Paren(Node expression) => _factory.NewParenthesizedExpression(expression);

        internal Node TypeOf(Node expression) => _factory.NewTypeOfExpression(expression);

        internal Node Binary(Node left, Kind operatorKind, Node right) =>
            _factory.NewBinaryExpression(null, left, null, _factory.NewToken(operatorKind), right);

        internal Node Prefix(Kind operatorKind, Node operand) =>
            _factory.NewPrefixUnaryExpression(operatorKind, operand);

        internal Node Meta() => _factory.NewMetaProperty(Kind.NewKeyword, Id("target"));
    }
}
