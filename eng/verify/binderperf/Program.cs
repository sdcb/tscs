// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone contract, reentrancy, retention, allocation,
// and real-fixture verifier for the per-binder traversal visitor cache.

using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace BinderPerfVerifier;

internal static class Program
{
    private const string Usage = "Usage: BinderPerfVerifier [--upstream <tsc/internal>]";
    private const int AllocationIterations = 20_000;
    private const long AllocationToleranceBytes = 4_096;

    private static int Main(string[] args)
    {
        try
        {
            if (!TryParseArguments(args, out string? upstream, out bool showHelp))
            {
                Console.WriteLine(Usage);
                return 0;
            }

            var checks = new Checker();
            string upstreamInternal = ResolveUpstream(upstream);
            checks.True(File.Exists(Path.Combine(upstreamInternal, "binder", "binder.go")), "upstream binder.go is missing");
            checks.True(File.Exists(Path.Combine(upstreamInternal, "..", "go.mod")), "upstream go.mod is missing");
            checks.True(File.Exists(Path.Combine(upstreamInternal, "..", "go.sum")), "upstream go.sum is missing");

            VerifyDelegateContract(checks);
            VerifyReentrantPoolBinding(checks);
            VerifyNoSourceFileRetention(checks);
            long traversalAllocated = VerifyZeroTraversalAllocation(checks);
            VerifyRealFixtures(checks);
            VerifyParameterIndexing(checks);

            Console.WriteLine(
                $"PASS binderperf: {checks.Count} checks, {AllocationIterations} node binds allocated " +
                $"{traversalAllocated} bytes with one cached visitor");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("BinderPerfVerifier: " + exception.Message);
            return 1;
        }
    }

    private static bool TryParseArguments(string[] args, out string? upstream, out bool showHelp)
    {
        upstream = null;
        showHelp = false;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument is "--help" or "-h")
            {
                showHelp = true;
                continue;
            }

            if (argument != "--upstream" || upstream is not null || index + 1 >= args.Length)
            {
                throw new ArgumentException($"Unknown or malformed argument '{argument}'. {Usage}");
            }

            upstream = args[++index];
        }

        return !showHelp;
    }

    private static string ResolveUpstream(string? explicitPath)
    {
        string[] candidates = explicitPath is not null
            ? [Path.GetFullPath(explicitPath)]
            :
            [
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal")),
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal")),
            ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "binder", "binder.go")) &&
                File.Exists(Path.Combine(candidate, "..", "go.mod")) &&
                File.Exists(Path.Combine(candidate, "..", "go.sum")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Upstream binder/binder.go, ../go.mod, and ../go.sum were not found under the supplied tsc/internal path.");
    }

    private static void VerifyDelegateContract(Checker checks)
    {
        var first = new Binder();
        var second = new Binder();
        Visitor firstVisitor = first.BindVisitor;
        Visitor secondVisitor = second.BindVisitor;

        checks.True(firstVisitor is not null, "first binder has no cached visitor");
        checks.True(secondVisitor is not null, "second binder has no cached visitor");
        checks.Same(firstVisitor, first.BindVisitor, "first binder replaced its cached visitor");
        checks.Same(secondVisitor, second.BindVisitor, "second binder replaced its cached visitor");
        checks.False(ReferenceEquals(firstVisitor, secondVisitor), "binders share one cached visitor delegate");
        checks.Same(first, firstVisitor!.Target, "first visitor targets the wrong binder");
        checks.Same(second, secondVisitor!.Target, "second visitor targets the wrong binder");
        checks.True(firstVisitor.Method.Name == nameof(Binder.Bind), "first visitor does not invoke Bind");
        checks.True(secondVisitor.Method.Name == nameof(Binder.Bind), "second visitor does not invoke Bind");

        var inner = new ProbeParenthesizedExpression();
        var outer = new ProbeParenthesizedExpression { Expression = inner };
        first.InAssignmentPattern = true;
        bool continued = first.Bind(outer);
        checks.False(continued, "Bind traversal reported a stop request");
        checks.True(outer.Calls == 1, "outer node did not traverse its children once");
        checks.True(inner.Calls == 1, "nested node did not traverse its children once");
        checks.Same(firstVisitor, outer.ObservedVisitor, "outer node received a fresh traversal delegate");
        checks.Same(firstVisitor, inner.ObservedVisitor, "nested node received a fresh traversal delegate");
        checks.False(outer.VisitorChanged, "reentrant outer traversal changed delegates");
        checks.False(inner.VisitorChanged, "reentrant inner traversal changed delegates");
        checks.True(first.InAssignmentPattern, "nested traversal corrupted assignment-pattern state");

        var secondProbe = new ProbeParenthesizedExpression();
        second.Bind(secondProbe);
        checks.Same(secondVisitor, secondProbe.ObservedVisitor, "second binder passed another binder's visitor");
        checks.False(ReferenceEquals(firstVisitor, secondProbe.ObservedVisitor), "second binder saw first binder's visitor");

        first.Reset();
        checks.Same(firstVisitor, first.BindVisitor, "Reset replaced the cached visitor");
        checks.True(first.File is null, "Reset retained the bound source file");
        checks.True(first.CurrentFlow is null, "Reset retained flow state");
        checks.True(first.ExpandoAssignments is null, "Reset retained deferred expando state");
        checks.False(first.InAssignmentPattern, "Reset retained assignment-pattern state");
        checks.True(first.SymbolCount == 0, "Reset retained the symbol count");

        var afterReset = new ProbeParenthesizedExpression();
        first.Bind(afterReset);
        checks.Same(firstVisitor, afterReset.ObservedVisitor, "Bind after Reset did not reuse the cached visitor");
    }

    private static void VerifyReentrantPoolBinding(Checker checks)
    {
        var outerProbe = new ProbeParenthesizedExpression();
        var nestedProbe = new ProbeParenthesizedExpression();
        SourceFile outerFile = CreateProbeSourceFile("outer", outerProbe);
        SourceFile nestedFile = CreateProbeSourceFile("nested", nestedProbe);
        outerProbe.DuringTraversal = () => Binder.BindSourceFile(nestedFile);

        Binder.BindSourceFile(outerFile);
        checks.True(outerFile.IsBound(), "outer pooled BindSourceFile call did not bind its file");
        checks.True(nestedFile.IsBound(), "reentrant pooled BindSourceFile call did not bind its file");
        checks.True(outerProbe.ObservedVisitor is not null, "outer pooled traversal passed no visitor");
        checks.True(nestedProbe.ObservedVisitor is not null, "nested pooled traversal passed no visitor");
        checks.True(
            outerProbe.ObservedVisitor!.Method.Name == nameof(Binder.Bind),
            "outer pooled traversal did not pass Bind");
        checks.True(
            nestedProbe.ObservedVisitor!.Method.Name == nameof(Binder.Bind),
            "nested pooled traversal did not pass Bind");
        checks.False(outerProbe.VisitorChanged, "outer pooled traversal changed its visitor during reentry");
        checks.False(nestedProbe.VisitorChanged, "nested pooled traversal changed its visitor");
        checks.False(
            ReferenceEquals(outerProbe.ObservedVisitor.Target, nestedProbe.ObservedVisitor.Target),
            "reentrant BindSourceFile call shared the active outer binder");
    }

    private static void VerifyNoSourceFileRetention(Checker checks)
    {
        TemporaryBinding temporary = BindTemporaryFile();
        checks.True(temporary.WasBound, "temporary source file was not bound");
        checks.True(temporary.SymbolCount > 0, "temporary source file produced no symbols");

        for (int attempt = 0; attempt < 5 && temporary.File.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        checks.False(temporary.File.IsAlive, "pooled binder retained a bound source file after Reset");
    }

    private static long VerifyZeroTraversalAllocation(Checker checks)
    {
        var binder = new Binder();
        Visitor cached = binder.BindVisitor;
        var probe = new ProbeParenthesizedExpression();

        for (int index = 0; index < 32; index++)
        {
            binder.Bind(probe);
        }

        probe.ObservedVisitor = null;
        probe.Calls = 0;
        probe.VisitorChanged = false;
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool result = BindRepeatedly(binder, probe, AllocationIterations);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        checks.False(result, "repeated node binding requested traversal stop");
        checks.True(probe.Calls == AllocationIterations, "repeated binding skipped child traversal");
        checks.False(probe.VisitorChanged, "per-node traversal allocated a fresh delegate");
        checks.Same(cached, probe.ObservedVisitor, "repeated binding used an unexpected visitor");
        checks.True(
            allocated <= AllocationToleranceBytes,
            $"repeated cached traversal allocated {allocated} bytes for {AllocationIterations} nodes");
        return allocated;
    }

    private static void VerifyRealFixtures(Checker checks)
    {
        const string TypeScriptFixture =
            "type Pair<T> = [first: T, second: T];\n" +
            "export function merge({ first, second = 1 }: { first: number; second?: number }, ...rest: number[]): number {\n" +
            "  const nested = (value: number) => first + (second ?? 0) + value;\n" +
            "  class Box { value = nested(rest.length); method() { return this.value; } }\n" +
            "  return new Box().method();\n" +
            "}\n" +
            "export const result = merge({ first: 2 }, 3);\n";

        const string JavaScriptFixture =
            "const dep = require(\"dep\");\n" +
            "function add(a, b) { return a + b; }\n" +
            "module.exports = { add, dep };\n";

        SourceFile tsFirst = ParseSource(TypeScriptFixture, TypeScriptCS.Core.ScriptKind.TS);
        SourceFile tsSecond = ParseSource(TypeScriptFixture, TypeScriptCS.Core.ScriptKind.TS);
        Binder.BindSourceFile(tsFirst);
        Binder.BindSourceFile(tsSecond);
        checks.True(tsFirst.IsBound() && tsSecond.IsBound(), "TypeScript fixture was not bound");
        checks.True(tsFirst.SymbolCount > 0, "TypeScript fixture produced no symbols");
        checks.True(tsSecond.SymbolCount == tsFirst.SymbolCount, "TypeScript symbol count changed across runs");
        checks.True(Snapshot(tsFirst) == Snapshot(tsSecond), "TypeScript binding snapshot changed across runs");
        checks.True(
            SymbolTable.FindCore(tsFirst.Symbol?.Exports(), "merge") >= 0,
            "TypeScript fixture did not export merge");
        checks.True(
            SymbolTable.FindCore(tsFirst.Symbol?.Exports(), "result") >= 0,
            "TypeScript fixture did not export result");

        SourceFile jsFirst = ParseSource(JavaScriptFixture, TypeScriptCS.Core.ScriptKind.JS);
        SourceFile jsSecond = ParseSource(JavaScriptFixture, TypeScriptCS.Core.ScriptKind.JS);
        Binder.BindSourceFile(jsFirst);
        Binder.BindSourceFile(jsSecond);
        checks.True(jsFirst.IsBound() && jsSecond.IsBound(), "JavaScript fixture was not bound");
        checks.True(jsFirst.SymbolCount > 0, "JavaScript fixture produced no symbols");
        checks.True(jsSecond.SymbolCount == jsFirst.SymbolCount, "JavaScript symbol count changed across runs");
        checks.True(Snapshot(jsFirst) == Snapshot(jsSecond), "JavaScript binding snapshot changed across runs");
        checks.True(jsFirst.Symbol is not null, "JavaScript fixture did not publish its module symbol");
    }

    private static void VerifyParameterIndexing(Checker checks)
    {
        const string Fixture =
            "function outer({ a }: object, { b, c = 1 }: object, [d]: readonly number[], { e }: object, ...rest: number[]) {\n" +
            "  function nested(x: number, { y }: { y: number }) { return x + y; }\n" +
            "  return nested(a + b + c + d + e + rest.length, { y: 1 });\n" +
            "}\n";

        SourceFile file = ParseSource(Fixture, TypeScriptCS.Core.ScriptKind.TS);
        Binder.BindSourceFile(file);
        var outer = (FunctionDeclaration)file.Statements!.Nodes![0];
        SymbolTable outerLocals = Binder.GetLocals(outer);
        string[] expectedOuterKeys = ["a", "b", "c", "d", "e", "rest", "nested"];
        string[] actualOuterKeys = SymbolTable.EnumerateAll(outerLocals).Select(entry => entry.Key).ToArray();
        checks.True(
            actualOuterKeys.SequenceEqual(expectedOuterKeys),
            $"outer parameter symbols changed order or index names: {string.Join(",", actualOuterKeys)}");
        Node[] outerParameters = outer.Parameters!.Nodes!;
        checks.True(
            ((ParameterDeclaration)outerParameters[4]).Symbol?.Name() == "rest",
            "rest parameter did not retain its source symbol name");
        for (int parameterIndex = 0; parameterIndex <= 3; parameterIndex++)
        {
            Symbol? symbol = ((ParameterDeclaration)outerParameters[parameterIndex]).Symbol;
            string anonymousName = "__" + parameterIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            checks.True(
                symbol is not null &&
                    symbol.Name() == anonymousName &&
                    symbol.Flags() == SymbolFlags.FunctionScopedVariable,
                $"binding-pattern parameter symbol '{anonymousName}' changed name or flags");
        }

        var nested = (FunctionDeclaration)((Block)outer.Body!).Statements!.Nodes![0];
        SymbolTable nestedLocals = Binder.GetLocals(nested);
        string[] actualNestedKeys = SymbolTable.EnumerateAll(nestedLocals).Select(entry => entry.Key).ToArray();
        checks.True(actualNestedKeys.SequenceEqual(new[] { "x", "y" }), "nested parameter symbols changed order");
        Node[] nestedParameters = nested.Parameters!.Nodes!;
        checks.True(
            ((ParameterDeclaration)nestedParameters[0]).Symbol?.Name() == "x",
            "nested identifier parameter changed symbol name");
        checks.True(
            ((ParameterDeclaration)nestedParameters[1]).Symbol?.Name() == "__1",
            "nested binding-pattern parameter did not use its own zero-based index");

        var factory = new NodeFactory();
        Node sentinel = factory.NewIdentifier("sentinel");
        NodeList listedParameters = factory.NewNodeList([sentinel]);
        Node listedParent = factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("unlisted"),
            null,
            listedParameters,
            null,
            null,
            null);
        Node unlistedParameter = CreateSyntheticBindingParameter(factory);
        unlistedParameter.Parent = listedParent;
        BindStandaloneParameter(new Binder(), unlistedParameter);
        checks.True(
            ((ParameterDeclaration)unlistedParameter).Symbol?.Name() == "__-1",
            "unlisted binding-pattern parameter did not use Go slices.Index -1 result");

        Node nullListParent = factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("missing"),
            null,
            factory.NewNodeList(null),
            null,
            null,
            null);
        Node missingParameter = CreateSyntheticBindingParameter(factory);
        missingParameter.Parent = nullListParent;
        BindStandaloneParameter(new Binder(), missingParameter);
        checks.True(
            ((ParameterDeclaration)missingParameter).Symbol?.Name() == "__-1",
            "missing parameter list did not use Go slices.Index -1 result");

        Node duplicateParameter = CreateSyntheticBindingParameter(factory);
        NodeList duplicateParameters = factory.NewNodeList([sentinel, duplicateParameter, duplicateParameter]);
        Node duplicateParent = factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("duplicate"),
            null,
            duplicateParameters,
            null,
            null,
            null);
        duplicateParameter.Parent = duplicateParent;
        BindStandaloneParameter(new Binder(), duplicateParameter);
        checks.True(
            ((ParameterDeclaration)duplicateParameter).Symbol?.Name() == "__1",
            "duplicate parameter identity did not use the first matching index");
    }

    private static Node CreateSyntheticBindingParameter(NodeFactory factory)
    {
        Node bindingPattern = factory.NewBindingPattern(Kind.ObjectBindingPattern, null);
        Node parameter = factory.NewParameterDeclaration(null, null, bindingPattern, null, null, null);
        bindingPattern.Parent = parameter;
        parameter.Flags = NodeFlags.Ambient;
        return parameter;
    }

    private static void BindStandaloneParameter(Binder binder, Node parameter)
    {
        binder.File = ParseSource(string.Empty, TypeScriptCS.Core.ScriptKind.TS);
        binder.UnreachableFlow = binder.NewFlowNode(FlowFlags.Unreachable);
        binder.CurrentFlow = binder.NewFlowNode(FlowFlags.Start);
        binder.Bind(parameter);
    }

    private static SourceFile ParseSource(string text, TypeScriptCS.Core.ScriptKind scriptKind)
    {
        SourceFile file = Parser.ParseSourceFile(default, text, scriptKind);
        Diagnostic[]? parseDiagnostics = file.Diagnostics();
        if (parseDiagnostics is { Length: > 0 })
        {
            throw new InvalidOperationException(
                $"Real parser fixture produced {parseDiagnostics.Length} unexpected parse diagnostics.");
        }

        return file;
    }

    private static SourceFile CreateProbeSourceFile(string text, ProbeParenthesizedExpression probe)
    {
        var factory = new NodeFactory();
        Node endOfFile = factory.NewToken(Kind.EndOfFile);
        endOfFile.Loc = new TextRange(text.Length, text.Length);
        NodeList statements = factory.NewNodeList([probe]);
        statements.Loc = new TextRange(0, text.Length);
        SourceFile file = factory.NewSourceFile(default, text, statements, endOfFile).AsSourceFile();
        file.Loc = new TextRange(0, text.Length);
        probe.Loc = new TextRange(0, text.Length);
        probe.Parent = file.AsNode();
        endOfFile.Parent = file.AsNode();
        return file;
    }

    private static string Snapshot(SourceFile file)
    {
        var builder = new StringBuilder();
        builder.Append(file.SymbolCount).Append('|');
        foreach ((string name, Symbol? symbol) in SymbolTable.EnumerateAll(file.Symbol?.Exports()))
        {
            builder.Append(name)
                .Append(':')
                .Append((int)(symbol?.Flags() ?? SymbolFlags.None))
                .Append(':')
                .Append(symbol?.Declarations()?.Length ?? -1)
                .Append(';');
        }

        return builder.ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool BindRepeatedly(Binder binder, ProbeParenthesizedExpression probe, int iterations)
    {
        bool result = false;
        for (int index = 0; index < iterations; index++)
        {
            result = binder.Bind(probe);
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TemporaryBinding BindTemporaryFile()
    {
        SourceFile file = ParseSource("const retained = 1;", TypeScriptCS.Core.ScriptKind.TS);
        Binder.BindSourceFile(file);
        return new TemporaryBinding(new WeakReference(file), file.IsBound(), file.SymbolCount);
    }

    private sealed class ProbeParenthesizedExpression : ParenthesizedExpression
    {
        internal ProbeParenthesizedExpression()
        {
            InitializeForFactory(Kind.ParenthesizedExpression);
        }

        internal Visitor? ObservedVisitor;
        internal int Calls;
        internal bool VisitorChanged;
        internal Action? DuringTraversal;

        public override bool ForEachChild(Visitor visitor)
        {
            Calls++;
            if (ObservedVisitor is null)
            {
                ObservedVisitor = visitor;
            }
            else if (!ReferenceEquals(ObservedVisitor, visitor))
            {
                VisitorChanged = true;
            }

            Action? duringTraversal = DuringTraversal;
            if (duringTraversal is not null)
            {
                DuringTraversal = null;
                duringTraversal();
            }

            return base.ForEachChild(visitor);
        }
    }

    private sealed class TemporaryBinding
    {
        internal TemporaryBinding(WeakReference file, bool wasBound, int symbolCount)
        {
            File = file;
            WasBound = wasBound;
            SymbolCount = symbolCount;
        }

        internal WeakReference File { get; }

        internal bool WasBound { get; }

        internal int SymbolCount { get; }
    }

    private sealed class Checker
    {
        internal int Count { get; private set; }

        internal void True(bool condition, string message)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal void False(bool condition, string message)
        {
            True(!condition, message);
        }

        internal void Same(object? expected, object? actual, string message)
        {
            True(ReferenceEquals(expected, actual), message);
        }
    }
}
