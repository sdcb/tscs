// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/links.go, clearablemap.go, types.go, and types_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone C# verification and Go differential oracle for checker links.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerLinksVerifier;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string candidate = new TranscriptBuilder().Build();
            string oracle = RunGoOracle(upstreamInternal);
            int transcriptLines = CompareTranscripts(oracle, candidate);

            var checks = new Checks();
            VerifyNodeAndSymbolLinkStores(checks);
            VerifyLinkRecords(checks);
            VerifyCacheKeyAndClearableMap(checks);

            Console.WriteLine(
                $"PASS checker links: {transcriptLines} Go oracle transcript lines and {checks.Count} C# semantic checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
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
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "links.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "clearablemap.go")))
            {
                return fullPath;
            }

            string? parent = Directory.GetParent(fullPath)?.FullName;
            if (parent is not null &&
                File.Exists(Path.Combine(parent, "checker", "links.go")) &&
                File.Exists(Path.Combine(parent, "checker", "clearablemap.go")))
            {
                return parent;
            }
        }

        throw new FileNotFoundException(
            "Upstream checker/links.go and checker/clearablemap.go were not found.");
    }

    private static string RunGoOracle(string upstreamInternal)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("The upstream tsc root was not found.");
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
            throw new FileNotFoundException("Copied checker-links oracle sources were not found in the verifier output.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkerlinks-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);

        try
        {
            string overlayDirectory = Path.Combine(temporaryDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string stagedHarness = Path.Combine(overlayDirectory, "zz_tscs_checkerlinks_oracle.go");
            File.Copy(harnessSource, stagedHarness);
            File.Copy(mainSource, Path.Combine(temporaryDirectory, "main.go"));
            File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));

            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/checkerlinksoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));

            string virtualHarness = Path.Combine(
                upstreamInternal,
                "checker",
                "zz_tscs_checkerlinks_oracle.go").Replace('\\', '/');
            string overlayJson = JsonSerializer.Serialize(new
            {
                Replace = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [virtualHarness] = stagedHarness.Replace('\\', '/'),
                },
            });
            File.WriteAllText(Path.Combine(temporaryDirectory, "overlay.json"), overlayJson, new UTF8Encoding(false));

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configuredGo
                ? configuredGo
                : "go";
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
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
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add("overlay.json");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";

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
                if (detail.Length > 4000)
                {
                    detail = detail[..4000];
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

    private static void VerifyNodeAndSymbolLinkStores(Checks checks)
    {
        var factory = new NodeFactory();
        var nodeStore = default(NodeLinkStore<NodeLinks>);
        Node node = factory.NewIdentifier("node");
        checks.Equal(0UL, node.GetCachedId(), "new node has zero cached ID");
        checks.Null(nodeStore.TryGet(node), "TryGet absent node is null");
        checks.True(node.GetCachedId() != 0, "TryGet allocates a node ID");
        checks.True(!nodeStore.Has(node), "Has remains false without a link object");

        NodeLinks first = nodeStore.Get(node);
        checks.Equal(NodeCheckFlags.None, first.Flags, "lazy NodeLinks zero flags");
        checks.Equal(Tristate.TSUnknown, first.DeclarationRequiresScopeChange, "lazy NodeLinks zero scope-change state");
        checks.True(!first.HasReportedStatementInAmbientContext, "lazy NodeLinks zero ambient report flag");
        checks.Same(first, nodeStore.Get(node), "node Get returns the same strong link object");
        checks.Same(first, nodeStore.TryGet(node), "node TryGet returns the same strong link object");
        checks.True(nodeStore.Has(node), "node link Has after Get");

        first.Flags = NodeCheckFlags.TypeChecked | NodeCheckFlags.InitializerIsUndefinedComputed;
        first.DeclarationRequiresScopeChange = Tristate.TSTrue;
        first.HasReportedStatementInAmbientContext = true;
        checks.Equal(
            NodeCheckFlags.TypeChecked | NodeCheckFlags.InitializerIsUndefinedComputed,
            nodeStore.Get(node).Flags,
            "NodeLinks mutations persist through the store");
        checks.Equal(
            Tristate.TSTrue,
            nodeStore.Get(node).DeclarationRequiresScopeChange,
            "NodeLinks tristate persists");
        checks.True(
            nodeStore.Get(node).HasReportedStatementInAmbientContext,
            "NodeLinks ambient report flag persists");

        Node other = factory.NewIdentifier("node");
        NodeLinks otherLinks = nodeStore.Get(other);
        checks.True(!ReferenceEquals(first, otherLinks), "distinct nodes have distinct link objects");
        otherLinks.Flags = NodeCheckFlags.ContextChecked;
        checks.Equal(
            NodeCheckFlags.TypeChecked | NodeCheckFlags.InitializerIsUndefinedComputed,
            first.Flags,
            "distinct node link objects stay isolated");

        Node clone = node.Clone(factory)!;
        checks.True(!nodeStore.Has(clone), "cloned node starts without links");
        checks.Null(nodeStore.TryGet(clone), "cloned node TryGet is null");
        NodeLinks cloneLinks = nodeStore.Get(clone);
        checks.True(!ReferenceEquals(first, cloneLinks), "cloned node has a distinct link object");

        var computedStore = default(NodeLinkStore<ComputedNameNodeLinks>);
        ComputedNameNodeLinks computed = computedStore.Get(node);
        checks.Equal(Tristate.TSUnknown, computed.HasName, "ComputedNameNodeLinks zero tristate");
        checks.Equal(string.Empty, computed.Name, "ComputedNameNodeLinks initializer provides empty string");
        computed.HasName = Tristate.TSFalse;
        computed.Name = "computed";
        checks.Same(computed, computedStore.Get(node), "ComputedNameNodeLinks object identity");
        checks.Equal(Tristate.TSFalse, computedStore.Get(node).HasName, "ComputedNameNodeLinks state persists");
        checks.Equal("computed", computedStore.Get(node).Name, "ComputedNameNodeLinks name persists");

        var membersStore = default(NodeLinkStore<MembersAndExportsLinks>);
        MembersAndExportsLinks membersLinks = membersStore.Get(node);
        checks.Equal(2, membersLinks.Values.Length, "MembersAndExportsLinks initializer creates two slots");
        checks.Null(membersLinks.Values[0], "MembersAndExportsLinks slot zero starts null");
        checks.Null(membersLinks.Values[1], "MembersAndExportsLinks slot one starts null");

        var boundaryStore = default(NodeLinkStore<NodeLinks>);
        Node belowRange = NodeWithId(factory, AstTools.BlockIdOffset - 1);
        Node firstPage = NodeWithId(factory, AstTools.BlockIdOffset);
        Node lastPage = NodeWithId(
            factory,
            AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount - 1);
        Node sparse = NodeWithId(
            factory,
            AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount);
        checks.Null(boundaryStore.TryGet(belowRange), "below-page-range TryGet is absent");
        checks.Null(boundaryStore.TryGet(firstPage), "first-page TryGet is absent");
        boundaryStore.Get(belowRange).Flags = NodeCheckFlags.TypeChecked;
        boundaryStore.Get(firstPage).Flags = NodeCheckFlags.ContextChecked;
        boundaryStore.Get(lastPage).Flags = NodeCheckFlags.EnumValuesComputed;
        boundaryStore.Get(sparse).Flags = NodeCheckFlags.AssignmentsMarked;
        checks.Equal(NodeCheckFlags.TypeChecked, boundaryStore.Get(belowRange).Flags, "below-page-range link persists");
        checks.Equal(NodeCheckFlags.ContextChecked, boundaryStore.Get(firstPage).Flags, "first-page link persists");
        checks.Equal(NodeCheckFlags.EnumValuesComputed, boundaryStore.Get(lastPage).Flags, "last-page link persists");
        checks.Equal(NodeCheckFlags.AssignmentsMarked, boundaryStore.Get(sparse).Flags, "sparse fallback link persists");
        checks.Equal(AstTools.BlockIdOffset, firstPage.GetCachedId(), "node link store preserves cached ID");

        var symbolStore = default(SymbolLinkStore<AliasSymbolLinks>);
        Symbol symbol = Symbol.NewSymbol();
        checks.Equal(0UL, symbol.GetCachedId(), "new symbol has zero cached ID");
        checks.Null(symbolStore.TryGet(symbol), "TryGet absent symbol is null");
        checks.True(symbol.GetCachedId() != 0, "TryGet allocates a symbol ID");
        checks.True(!symbolStore.Has(symbol), "symbol Has remains false without a link object");

        AliasSymbolLinks firstSymbolLinks = symbolStore.Get(symbol);
        checks.Same(firstSymbolLinks, symbolStore.Get(symbol), "symbol Get returns the same strong link object");
        checks.Same(firstSymbolLinks, symbolStore.TryGet(symbol), "symbol TryGet returns the same strong link object");
        checks.True(symbolStore.Has(symbol), "symbol link Has after Get");
        checks.Null(firstSymbolLinks.ImmediateTarget, "AliasSymbolLinks zero immediate target");
        checks.Null(firstSymbolLinks.AliasTarget, "AliasSymbolLinks zero alias target");
        checks.True(!firstSymbolLinks.Referenced, "AliasSymbolLinks zero referenced flag");
        checks.Null(firstSymbolLinks.TypeOnlyDeclaration, "AliasSymbolLinks zero type-only declaration");
        firstSymbolLinks.AliasTarget = symbol;
        firstSymbolLinks.Referenced = true;

        Symbol aliasSymbol = Symbol.NewSymbol();
        aliasSymbol.SetSymbolData(symbol);
        AliasSymbolLinks aliasLinks = symbolStore.Get(aliasSymbol);
        checks.True(!ReferenceEquals(firstSymbolLinks, aliasLinks), "symbols sharing data have distinct link objects");
        aliasLinks.AliasTarget = aliasSymbol;
        checks.Same(symbol, firstSymbolLinks.AliasTarget, "symbol link values stay isolated");

        Symbol freshSymbol = Symbol.NewSymbol();
        checks.True(!symbolStore.Has(freshSymbol), "fresh symbol starts without links");
        AliasSymbolLinks freshLinks = symbolStore.Get(freshSymbol);
        checks.True(!ReferenceEquals(firstSymbolLinks, freshLinks), "fresh symbol has a distinct link object");

        var symbolBoundaryStore = default(SymbolLinkStore<AliasSymbolLinks>);
        Symbol symbolFirstPage = SymbolWithId(AstTools.BlockIdOffset);
        Symbol symbolLastPage = SymbolWithId(
            AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount - 1);
        Symbol symbolSparse = SymbolWithId(
            AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount);
        symbolBoundaryStore.Get(symbolFirstPage).Referenced = true;
        symbolBoundaryStore.Get(symbolLastPage).Referenced = true;
        symbolBoundaryStore.Get(symbolSparse).Referenced = true;
        checks.True(symbolBoundaryStore.Get(symbolFirstPage).Referenced, "symbol first-page link persists");
        checks.True(symbolBoundaryStore.Get(symbolLastPage).Referenced, "symbol last-page link persists");
        checks.True(symbolBoundaryStore.Get(symbolSparse).Referenced, "symbol sparse link persists");
        checks.Equal(
            AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount,
            symbolSparse.GetCachedId(),
            "symbol link store preserves cached ID");
    }

    private static void VerifyLinkRecords(Checks checks)
    {
        var checker = new Checker();
        var factory = new NodeFactory();
        Node node = factory.NewIdentifier("left");
        Node otherNode = factory.NewIdentifier("right");
        Symbol symbol = Symbol.NewSymbol();
        Symbol otherSymbol = Symbol.NewSymbol();
        Type typeA = checker.NewIntrinsicType(TypeFlags.String, "string");
        Type typeB = checker.NewIntrinsicType(TypeFlags.Number, "number");
        Type typeC = checker.NewIntrinsicType(TypeFlags.Boolean, "boolean");

        var valueLinksStore = default(SymbolLinkStore<ValueSymbolLinks>);
        ValueSymbolLinks valueLinks = valueLinksStore.Get(symbol);
        checks.Null(valueLinks.ResolvedType, "ValueSymbolLinks zero resolved type");
        checks.Null(valueLinks.Target, "ValueSymbolLinks zero target");
        checks.Null(valueLinks.Extra, "ValueSymbolLinks zero extra");
        valueLinks.SetWriteType(checker, null);
        checks.Null(valueLinks.Extra, "ValueSymbolLinks null write does not allocate extra");
        valueLinks.SetWriteType(checker, typeA);
        checks.Same(typeA, valueLinks.GetWriteType(), "ValueSymbolLinks write type identity");
        ValueSymbolExtra extra = valueLinks.Extra!;
        valueLinks.SetNameType(checker, typeB);
        valueLinks.SetContainingType(checker, typeC);
        checks.Same(extra, valueLinks.Extra, "ValueSymbolLinks reuses lazy extra");
        checks.Same(typeB, valueLinks.GetNameType(), "ValueSymbolLinks name type identity");
        checks.Same(typeC, valueLinks.GetContainingType(), "ValueSymbolLinks containing type identity");
        valueLinks.SetWriteType(checker, null);
        checks.Same(extra, valueLinks.Extra, "ValueSymbolLinks retains extra after clearing write type");
        checks.Null(valueLinks.GetWriteType(), "ValueSymbolLinks write type can be cleared");
        checks.Same(typeB, valueLinks.GetNameType(), "ValueSymbolLinks name type survives write clear");
        valueLinks.ResolvedType = typeA;
        valueLinks.Target = otherSymbol;
        checks.Same(typeA, valueLinksStore.Get(symbol).ResolvedType, "ValueSymbolLinks persists through store");
        checks.Same(otherSymbol, valueLinksStore.Get(symbol).Target, "ValueSymbolLinks target identity");

        var typeNodeStore = default(NodeLinkStore<TypeNodeLinks>);
        TypeNodeLinks typeLinks = typeNodeStore.Get(node);
        checks.Null(typeLinks.ResolvedType, "TypeNodeLinks zero resolved type");
        checks.Null(typeLinks.GetOuterTypeParameters(), "TypeNodeLinks zero outer parameters");
        typeLinks.ResolvedType = typeA;
        typeLinks.SetOuterTypeParameters(checker, Array.Empty<Type>());
        checks.True(typeLinks.GetOuterTypeParameters() is not null, "TypeNodeLinks preserves empty outer list");
        checks.Equal(0, typeLinks.GetOuterTypeParameters()!.Length, "TypeNodeLinks empty outer length");
        Type[] outerTypes = [typeB, typeC];
        typeLinks.SetOuterTypeParameters(checker, outerTypes);
        checks.Same(outerTypes, typeLinks.GetOuterTypeParameters(), "TypeNodeLinks retains outer slice identity");
        checks.Same(typeB, typeLinks.OuterTypeParameters![0], "TypeNodeLinks outer element identity");
        typeLinks.SetOuterTypeParameters(checker, null);
        checks.Null(typeLinks.GetOuterTypeParameters(), "TypeNodeLinks clears outer parameters to null");
        checks.Same(typeA, typeNodeStore.Get(node).ResolvedType, "TypeNodeLinks resolved type persists");

        var referenceStore = default(SymbolLinkStore<SymbolReferenceLinks>);
        SymbolReferenceLinks referenceLinks = referenceStore.Get(symbol);
        checks.Equal(SymbolFlags.None, referenceLinks.ReferenceKinds, "SymbolReferenceLinks zero flags");
        referenceLinks.ReferenceKinds = SymbolFlags.Alias | SymbolFlags.Property;
        checks.Same(referenceLinks, referenceStore.Get(symbol), "SymbolReferenceLinks object identity");
        checks.Equal(
            SymbolFlags.Alias | SymbolFlags.Property,
            referenceStore.Get(symbol).ReferenceKinds,
            "SymbolReferenceLinks stores flags");

        var arrayLiteralStore = default(NodeLinkStore<ArrayLiteralLinks>);
        ArrayLiteralLinks arrayLinks = arrayLiteralStore.Get(node);
        checks.True(!arrayLinks.IndicesComputed, "ArrayLiteralLinks zero computed flag");
        checks.Equal(0, arrayLinks.FirstSpreadIndex, "ArrayLiteralLinks zero first index");
        checks.Equal(0, arrayLinks.LastSpreadIndex, "ArrayLiteralLinks zero last index");
        arrayLinks.IndicesComputed = true;
        arrayLinks.FirstSpreadIndex = -1;
        arrayLinks.LastSpreadIndex = int.MaxValue;
        checks.Equal(-1, arrayLiteralStore.Get(node).FirstSpreadIndex, "ArrayLiteralLinks preserves minus one");
        checks.Equal(int.MaxValue, arrayLiteralStore.Get(node).LastSpreadIndex, "ArrayLiteralLinks preserves max int");

        var symbolNodeStore = default(NodeLinkStore<SymbolNodeLinks>);
        SymbolNodeLinks symbolNodeLinks = symbolNodeStore.Get(node);
        checks.Null(symbolNodeLinks.ResolvedSymbol, "SymbolNodeLinks zero symbol");
        symbolNodeLinks.ResolvedSymbol = symbol;
        checks.Same(symbol, symbolNodeStore.Get(node).ResolvedSymbol, "SymbolNodeLinks identity");

        var aliasLinks = new AliasSymbolLinks();
        checks.Null(aliasLinks.ImmediateTarget, "AliasSymbolLinks zero immediate target");
        checks.Null(aliasLinks.AliasTarget, "AliasSymbolLinks zero alias target");
        checks.True(!aliasLinks.Referenced, "AliasSymbolLinks zero referenced flag");
        checks.Null(aliasLinks.TypeOnlyDeclaration, "AliasSymbolLinks zero type-only declaration");
        aliasLinks.ImmediateTarget = otherSymbol;
        aliasLinks.AliasTarget = symbol;
        aliasLinks.Referenced = true;
        aliasLinks.TypeOnlyDeclaration = node;
        checks.Same(otherSymbol, aliasLinks.ImmediateTarget, "AliasSymbolLinks immediate target identity");
        checks.Same(symbol, aliasLinks.AliasTarget, "AliasSymbolLinks alias target identity");
        checks.True(aliasLinks.Referenced, "AliasSymbolLinks referenced mutation");
        checks.Same(node, aliasLinks.TypeOnlyDeclaration, "AliasSymbolLinks declaration identity");

        var moduleLinks = new ModuleSymbolLinks();
        checks.Null(moduleLinks.ResolvedExports, "ModuleSymbolLinks zero exports table");
        checks.Null(moduleLinks.TypeOnlyExportStarMap, "ModuleSymbolLinks zero export-star map");
        checks.True(!moduleLinks.ExportsChecked, "ModuleSymbolLinks zero checked flag");
        SymbolTable exports = SymbolTable.NewSymbolTable();
        exports.Set("value", symbol);
        moduleLinks.ResolvedExports = exports;
        moduleLinks.TypeOnlyExportStarMap = new Dictionary<string, Node?>(StringComparer.Ordinal)
        {
            ["present"] = node,
            ["null-node"] = null,
        };
        moduleLinks.ExportsChecked = true;
        checks.Same(symbol, moduleLinks.ResolvedExports.Get("value"), "ModuleSymbolLinks exports identity");
        checks.Same(node, moduleLinks.TypeOnlyExportStarMap["present"], "ModuleSymbolLinks map identity");
        checks.True(moduleLinks.TypeOnlyExportStarMap.ContainsKey("null-node"), "ModuleSymbolLinks preserves null map values");
        checks.Null(moduleLinks.TypeOnlyExportStarMap["null-node"], "ModuleSymbolLinks null map value");
        checks.True(moduleLinks.ExportsChecked, "ModuleSymbolLinks checked mutation");

        var lateBoundLinks = new LateBoundLinks();
        checks.Null(lateBoundLinks.LateSymbol, "LateBoundLinks zero symbol");
        lateBoundLinks.LateSymbol = symbol;
        checks.Same(symbol, lateBoundLinks.LateSymbol, "LateBoundLinks identity");

        var exportTypeLinks = new ExportTypeLinks();
        checks.Null(exportTypeLinks.Target, "ExportTypeLinks zero target");
        checks.Null(exportTypeLinks.OriginatingImport, "ExportTypeLinks zero import");
        exportTypeLinks.Target = otherSymbol;
        exportTypeLinks.OriginatingImport = otherNode;
        checks.Same(otherSymbol, exportTypeLinks.Target, "ExportTypeLinks target identity");
        checks.Same(otherNode, exportTypeLinks.OriginatingImport, "ExportTypeLinks import identity");

        var membersAndExports = new MembersAndExportsLinks();
        checks.Equal(2, membersAndExports.Values.Length, "MembersAndExportsLinks has two slots");
        checks.Null(membersAndExports.Values[0], "MembersAndExportsLinks zero exports");
        checks.Null(membersAndExports.Values[1], "MembersAndExportsLinks zero members");
        SymbolTable members = SymbolTable.NewSymbolTable();
        members.Set("member", otherSymbol);
        membersAndExports[MembersOrExportsResolutionKind.ResolvedExports] = exports;
        membersAndExports[MembersOrExportsResolutionKind.ResolvedMembers] = members;
        checks.Same(exports, membersAndExports.Values[0], "MembersAndExportsLinks exports slot");
        checks.Same(members, membersAndExports.Values[1], "MembersAndExportsLinks members slot");
        checks.Same(
            exports,
            membersAndExports[MembersOrExportsResolutionKind.ResolvedExports],
            "MembersAndExportsLinks export indexer");
        checks.Same(
            members,
            membersAndExports[MembersOrExportsResolutionKind.ResolvedMembers],
            "MembersAndExportsLinks member indexer");
        checks.Throws<IndexOutOfRangeException>(
            () => _ = membersAndExports[(MembersOrExportsResolutionKind)2],
            "MembersAndExportsLinks rejects index two");
        checks.Throws<IndexOutOfRangeException>(
            () => membersAndExports[(MembersOrExportsResolutionKind)(-1)] = exports,
            "MembersAndExportsLinks rejects negative index");

        var spreadLinks = new SpreadLinks();
        checks.Null(spreadLinks.LeftSpread, "SpreadLinks zero left");
        checks.Null(spreadLinks.RightSpread, "SpreadLinks zero right");
        spreadLinks.LeftSpread = symbol;
        spreadLinks.RightSpread = otherSymbol;
        checks.Same(symbol, spreadLinks.LeftSpread, "SpreadLinks left identity");
        checks.Same(otherSymbol, spreadLinks.RightSpread, "SpreadLinks right identity");

        var varianceLinks = new VarianceLinks();
        checks.Null(varianceLinks.Variances, "VarianceLinks zero is null");
        varianceLinks.Variances = [];
        checks.True(varianceLinks.Variances is not null, "VarianceLinks preserves empty non-null array");
        checks.Equal(0, varianceLinks.Variances!.Length, "VarianceLinks empty length");
        varianceLinks.Variances = [VarianceFlags.Covariant, VarianceFlags.Unmeasurable];
        checks.Equal(2, varianceLinks.Variances.Length, "VarianceLinks stored length");
        checks.Equal(VarianceFlags.Covariant, varianceLinks.Variances[0], "VarianceLinks variance value");

        var markedAssignment = new MarkedAssignmentSymbolLinks();
        checks.Equal(0, markedAssignment.LastAssignmentPos, "MarkedAssignmentSymbolLinks zero position");
        checks.True(!markedAssignment.HasDefiniteAssignment, "MarkedAssignmentSymbolLinks zero definite flag");
        markedAssignment.LastAssignmentPos = int.MinValue;
        markedAssignment.HasDefiniteAssignment = true;
        checks.Equal(int.MinValue, markedAssignment.LastAssignmentPos, "MarkedAssignmentSymbolLinks stores int minimum");
        markedAssignment.LastAssignmentPos = int.MaxValue;
        checks.Equal(int.MaxValue, markedAssignment.LastAssignmentPos, "MarkedAssignmentSymbolLinks stores int maximum");
        checks.True(markedAssignment.HasDefiniteAssignment, "MarkedAssignmentSymbolLinks definite mutation");

        var containingLinks = new ContainingSymbolLinks();
        checks.Null(containingLinks.ExtendedContainersByFile, "ContainingSymbolLinks zero per-file map");
        checks.Null(containingLinks.ExtendedContainers, "ContainingSymbolLinks zero slice cell");
        checks.Null(containingLinks.AccessibleChainCache, "ContainingSymbolLinks zero chain cache");
        NodeId fileId = AstTools.GetNodeId(node);
        NodeId otherFileId = AstTools.GetNodeId(otherNode);
        NodeId emptyFileId = AstTools.GetNodeId(factory.NewIdentifier("file"));
        containingLinks.ExtendedContainersByFile = new Dictionary<NodeId, Symbol[]?>
        {
            [fileId] = [symbol],
            [otherFileId] = null,
            [emptyFileId] = [],
        };
        checks.Same(symbol, containingLinks.ExtendedContainersByFile[fileId]![0], "ContainingSymbolLinks file list identity");
        checks.True(
            containingLinks.ExtendedContainersByFile.ContainsKey(otherFileId),
            "ContainingSymbolLinks preserves null per-file slice");
        checks.Null(containingLinks.ExtendedContainersByFile[otherFileId], "ContainingSymbolLinks null per-file slice value");
        checks.True(
            containingLinks.ExtendedContainersByFile[emptyFileId] is not null,
            "ContainingSymbolLinks preserves empty per-file slice");
        checks.Equal(0, containingLinks.ExtendedContainersByFile[emptyFileId]!.Length, "ContainingSymbolLinks empty per-file slice length");

        var nullSliceCell = new SymbolSliceCell();
        var emptySliceCell = new SymbolSliceCell { Value = [] };
        containingLinks.ExtendedContainers = nullSliceCell;
        checks.Same(nullSliceCell, containingLinks.ExtendedContainers, "ContainingSymbolLinks cell identity");
        checks.Null(containingLinks.ExtendedContainers.Value, "SymbolSliceCell preserves pointer to null slice");
        containingLinks.ExtendedContainers = emptySliceCell;
        checks.True(containingLinks.ExtendedContainers.Value is not null, "SymbolSliceCell preserves pointer to empty slice");
        checks.Equal(0, containingLinks.ExtendedContainers.Value!.Length, "SymbolSliceCell empty slice length");

        var key1 = new AccessibleChainCacheKey(false, node, SymbolFlags.Alias | SymbolFlags.Property);
        var key2 = new AccessibleChainCacheKey(false, node, SymbolFlags.Alias | SymbolFlags.Property);
        var keyOtherNode = new AccessibleChainCacheKey(false, otherNode, SymbolFlags.Alias | SymbolFlags.Property);
        var keyOtherFlag = new AccessibleChainCacheKey(false, node, SymbolFlags.Alias);
        var keyOtherAliasing = new AccessibleChainCacheKey(true, node, SymbolFlags.Alias | SymbolFlags.Property);
        checks.True(key1.Equals(key2), "AccessibleChainCacheKey equality");
        checks.Equal(key1.GetHashCode(), key2.GetHashCode(), "AccessibleChainCacheKey hash equality");
        checks.True(!key1.Equals(keyOtherNode), "AccessibleChainCacheKey uses node identity");
        checks.True(!key1.Equals(keyOtherFlag), "AccessibleChainCacheKey uses symbol meaning");
        checks.True(!key1.Equals(keyOtherAliasing), "AccessibleChainCacheKey uses external-aliasing mode");
        containingLinks.AccessibleChainCache = new Dictionary<AccessibleChainCacheKey, Symbol[]?>
        {
            [key1] = [otherSymbol],
            [keyOtherNode] = null,
        };
        checks.True(containingLinks.AccessibleChainCache.TryGetValue(key2, out Symbol[]? chain), "AccessibleChainCache lookup");
        checks.Same(otherSymbol, chain![0], "AccessibleChainCache value identity");
        checks.True(containingLinks.AccessibleChainCache.ContainsKey(keyOtherNode), "AccessibleChainCache preserves null value");
        checks.Null(containingLinks.AccessibleChainCache[keyOtherNode], "AccessibleChainCache null value");
    }

    private static void VerifyCacheKeyAndClearableMap(Checks checks)
    {
        var zeroKey = new CacheHashKey(0, 0);
        var lowKey = new CacheHashKey(1, 0);
        var highKey = new CacheHashKey(0, 1);
        checks.True(zeroKey.IsZero(), "zero CacheHashKey IsZero");
        checks.True(!lowKey.IsZero(), "nonzero low CacheHashKey IsZero");
        checks.True(!highKey.IsZero(), "nonzero high CacheHashKey IsZero");
        checks.True(zeroKey == new CacheHashKey(0, 0), "CacheHashKey equality");
        checks.True(lowKey != highKey, "CacheHashKey low/high distinction");

        var map = default(ClearableMap<int>);
        checks.Equal(0, map.Count, "ClearableMap zero count");
        checks.Equal(0, map.Capacity, "ClearableMap zero capacity");
        checks.Equal(0u, map.Generation, "ClearableMap zero generation");
        checks.Equal((byte)0, map.Shift, "ClearableMap zero shift");
        checks.True(!map.Get(zeroKey, out int missing), "ClearableMap empty lookup");
        checks.Equal(0, missing, "ClearableMap absent value is default");

        map.Set(zeroKey, 0);
        checks.True(map.Get(zeroKey, out int zeroValue), "ClearableMap stores zero value as found");
        checks.Equal(0, zeroValue, "ClearableMap zero value preserved");
        checks.Equal(1, map.Count, "ClearableMap first insertion count");
        map.Set(zeroKey, 9);
        checks.Equal(1, map.Count, "ClearableMap overwrite keeps count");
        checks.True(map.Get(zeroKey, out int overwritten), "ClearableMap overwritten key found");
        checks.Equal(9, overwritten, "ClearableMap overwritten value");

        var nullableMap = default(ClearableMap<string?>);
        var nullableKey = new CacheHashKey(0x0123456789abcdefUL, 0xfedcba9876543210UL);
        nullableMap.Set(nullableKey, null);
        checks.True(nullableMap.Get(nullableKey, out string? nullValue), "ClearableMap stores null reference as found");
        checks.Null(nullValue, "ClearableMap null reference value");
        nullableMap.Set(nullableKey, "text");
        checks.True(nullableMap.Get(nullableKey, out string? textValue), "ClearableMap overwrites null reference");
        checks.Equal("text", textValue, "ClearableMap text value");
        nullableMap.Set(nullableKey, null);
        checks.True(nullableMap.Get(nullableKey, out nullValue), "ClearableMap overwrites back to null");
        checks.Null(nullValue, "ClearableMap overwritten null reference");

        var growing = default(ClearableMap<int>);
        for (int i = 1; i <= 200; i++)
        {
            growing.Set(new CacheHashKey((ulong)i, (ulong)i * 3), i);
            if (i == 1)
            {
                checks.Equal(8, growing.Capacity, "ClearableMap initial capacity");
                checks.Equal((byte)61, growing.Shift, "ClearableMap initial shift");
            }
            else if (i == 7)
            {
                checks.Equal(16, growing.Capacity, "ClearableMap grows to 16");
                checks.Equal((byte)60, growing.Shift, "ClearableMap shift at 16");
            }
            else if (i == 13)
            {
                checks.Equal(32, growing.Capacity, "ClearableMap grows to 32");
                checks.Equal((byte)59, growing.Shift, "ClearableMap shift at 32");
            }
            else if (i == 25)
            {
                checks.Equal(64, growing.Capacity, "ClearableMap grows to 64");
                checks.Equal((byte)58, growing.Shift, "ClearableMap shift at 64");
            }
            else if (i == 49)
            {
                checks.Equal(128, growing.Capacity, "ClearableMap grows to 128");
                checks.Equal((byte)57, growing.Shift, "ClearableMap shift at 128");
            }
            else if (i == 97)
            {
                checks.Equal(256, growing.Capacity, "ClearableMap grows to 256");
                checks.Equal((byte)56, growing.Shift, "ClearableMap shift at 256");
            }
            else if (i == 193)
            {
                checks.Equal(512, growing.Capacity, "ClearableMap grows to 512");
                checks.Equal((byte)55, growing.Shift, "ClearableMap shift at 512");
            }
        }

        checks.Equal(200, growing.Count, "ClearableMap count after rehashes");
        for (int i = 1; i <= 200; i++)
        {
            checks.True(
                growing.Get(new CacheHashKey((ulong)i, (ulong)i * 3), out int value),
                "ClearableMap rehashed key found");
            checks.Equal(i, value, "ClearableMap rehashed value");
        }

        int capacityBeforeClear = growing.Capacity;
        uint generationBeforeClear = growing.Generation;
        byte shiftBeforeClear = growing.Shift;
        growing.Clear();
        checks.Equal(0, growing.Count, "ClearableMap count after clear");
        checks.Equal(capacityBeforeClear, growing.Capacity, "ClearableMap retains capacity after clear");
        checks.Equal(shiftBeforeClear, growing.Shift, "ClearableMap retains shift after clear");
        checks.Equal(unchecked(generationBeforeClear + 1), growing.Generation, "ClearableMap advances generation");
        uint generationAfterClear = growing.Generation;
        growing.Clear();
        checks.Equal(generationAfterClear, growing.Generation, "ClearableMap clear on empty map is a no-op");
        checks.True(!growing.Get(new CacheHashKey(1, 3), out _), "ClearableMap old key absent after clear");

        growing.Set(new CacheHashKey(1, 3), 301);
        checks.Equal(1, growing.Count, "ClearableMap reinsert count");
        checks.Equal(capacityBeforeClear, growing.Capacity, "ClearableMap reinsert reuses capacity");
        checks.True(growing.Get(new CacheHashKey(1, 3), out int reinsertedValue), "ClearableMap reinserted key found");
        checks.Equal(301, reinsertedValue, "ClearableMap reinserted value");
        checks.True(!growing.Get(new CacheHashKey(2, 6), out _), "ClearableMap uninserted old key remains absent");
    }

    private static Node NodeWithId(NodeFactory factory, ulong id)
    {
        Node node = factory.NewIdentifier(id.ToString(CultureInfo.InvariantCulture));
        if (!node.TrySetCachedId(id))
        {
            throw new InvalidOperationException("Unable to seed a node ID.");
        }
        return node;
    }

    private static Symbol SymbolWithId(ulong id)
    {
        Symbol symbol = Symbol.NewSymbol();
        if (!symbol.TrySetCachedId(id))
        {
            throw new InvalidOperationException("Unable to seed a symbol ID.");
        }
        return symbol;
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidDataException($"{name}: condition was false");
            }
        }

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidDataException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void Same(object? expected, object? actual, string name)
        {
            Count++;
            if (!ReferenceEquals(expected, actual))
            {
                throw new InvalidDataException($"{name}: object identity differed");
            }
        }

        internal void Null(object? value, string name)
        {
            Count++;
            if (value is not null)
            {
                throw new InvalidDataException($"{name}: expected null, got {value}");
            }
        }

        internal void Throws<TException>(Action action, string name)
            where TException : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            throw new InvalidDataException($"{name}: expected {typeof(TException).Name}");
        }
    }

    private sealed class TranscriptBuilder
    {
        private readonly NodeFactory _factory = new();
        private readonly StringBuilder _output = new();

        internal string Build()
        {
            WriteNodeLinkStores();
            WriteSymbolLinkStores();
            WriteClearableMap();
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

        private void WriteNodeLinkStores()
        {
            var first = new Checker();
            var second = new Checker();
            var nodes = new Node[4096];
            for (int i = 0; i < nodes.Length; i++)
            {
                Node node = _factory.NewIdentifier(i.ToString(CultureInfo.InvariantCulture));
                if ((i & 1) == 0)
                {
                    AstTools.GetNodeId(node);
                }
                nodes[i] = node;
                Line("node-has-before", i, first.TypeNodeLinks.Has(node), second.TypeNodeLinks.Has(node));
                first.TypeNodeLinks.Get(node).ResolvedType = new Type
                {
                    IdValue = new TypeId((uint)(i + 1)),
                };
                second.TypeNodeLinks.Get(node).ResolvedType = new Type
                {
                    IdValue = new TypeId((uint)(i + 2)),
                };
                Line("node-has-after", i, first.TypeNodeLinks.Has(node), second.TypeNodeLinks.Has(node));
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            for (int i = 0; i < nodes.Length; i++)
            {
                TypeNodeLinks firstLinks = first.TypeNodeLinks.Get(nodes[i]);
                TypeNodeLinks secondLinks = second.TypeNodeLinks.Get(nodes[i]);
                Line(
                    "node-values",
                    i,
                    firstLinks.ResolvedType!.IdValue.Value,
                    secondLinks.ResolvedType!.IdValue.Value);
            }

            Node clone = nodes[0].Clone(_factory)!;
            Line(
                "node-clone",
                first.TypeNodeLinks.Has(clone),
                second.TypeNodeLinks.Has(clone),
                first.TypeNodeLinks.TryGet(clone) is not null,
                second.TypeNodeLinks.TryGet(clone) is not null);
            first.TypeNodeLinks.Get(clone).ResolvedType = new Type
            {
                IdValue = new TypeId(5001),
            };
            second.TypeNodeLinks.Get(clone).ResolvedType = new Type
            {
                IdValue = new TypeId(5002),
            };
            Line(
                "node-clone-separate",
                first.TypeNodeLinks.Get(nodes[0]).ResolvedType!.IdValue.Value,
                first.TypeNodeLinks.Get(clone).ResolvedType!.IdValue.Value);
        }

        private void WriteSymbolLinkStores()
        {
            var first = new Checker();
            var second = new Checker();
            var symbols = new Symbol[4096];
            var firstTargets = new Symbol[4096];
            var secondTargets = new Symbol[4096];
            for (int i = 0; i < symbols.Length; i++)
            {
                Symbol symbol = Symbol.NewSymbol();
                firstTargets[i] = Symbol.NewSymbol();
                secondTargets[i] = Symbol.NewSymbol();
                if ((i & 1) == 0)
                {
                    AstTools.GetSymbolId(symbol);
                }
                symbols[i] = symbol;
                Line("symbol-has-before", i, first.ValueSymbolLinks.Has(symbol), second.ValueSymbolLinks.Has(symbol));
                ValueSymbolLinks firstLinks = first.ValueSymbolLinks.Get(symbol);
                firstLinks.ResolvedType = new Type
                {
                    IdValue = new TypeId((uint)(i + 3)),
                };
                firstLinks.Target = firstTargets[i];
                ValueSymbolLinks secondLinks = second.ValueSymbolLinks.Get(symbol);
                secondLinks.ResolvedType = new Type
                {
                    IdValue = new TypeId((uint)(i + 4)),
                };
                secondLinks.Target = secondTargets[i];
                Line("symbol-has-after", i, first.ValueSymbolLinks.Has(symbol), second.ValueSymbolLinks.Has(symbol));
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            for (int i = 0; i < symbols.Length; i++)
            {
                ValueSymbolLinks firstLinks = first.ValueSymbolLinks.Get(symbols[i]);
                ValueSymbolLinks secondLinks = second.ValueSymbolLinks.Get(symbols[i]);
                Line(
                    "symbol-values",
                    i,
                    firstLinks.ResolvedType!.IdValue.Value,
                    ReferenceEquals(firstLinks.Target, firstTargets[i]),
                    firstLinks.Extra is null,
                    secondLinks.ResolvedType!.IdValue.Value,
                    ReferenceEquals(secondLinks.Target, secondTargets[i]),
                    secondLinks.Extra is null);
            }

            Symbol fresh = Symbol.NewSymbol();
            Line(
                "symbol-clone",
                first.ValueSymbolLinks.Has(fresh),
                second.ValueSymbolLinks.Has(fresh),
                first.ValueSymbolLinks.TryGet(fresh) is not null,
                second.ValueSymbolLinks.TryGet(fresh) is not null);
            ValueSymbolLinks freshLinks = first.ValueSymbolLinks.Get(fresh);
            freshLinks.ResolvedType = new Type
            {
                IdValue = new TypeId(6001),
            };
            freshLinks.Target = symbols[0];
            ValueSymbolLinks originalLinks = first.ValueSymbolLinks.Get(symbols[0]);
            Line(
                "symbol-clone-separate",
                freshLinks.ResolvedType!.IdValue.Value,
                ReferenceEquals(freshLinks.Target, symbols[0]),
                originalLinks.ResolvedType!.IdValue.Value,
                ReferenceEquals(originalLinks.Target, firstTargets[0]));
        }

        private void WriteClearableMap()
        {
            void EmitState(string label, ref ClearableMap<int> map)
            {
                Line("clear-state", label, map.Count, map.Capacity, map.Generation, map.Shift);
            }

            void EmitGet(string label, ref ClearableMap<int> map, CacheHashKey key)
            {
                bool ok = map.Get(key, out int value);
                Line("clear-get", label, ok, value);
            }

            var map = default(ClearableMap<int>);
            EmitState("initial", ref map);
            var zeroKey = new CacheHashKey(0, 0);
            EmitGet("initial-zero", ref map, zeroKey);
            map.Set(zeroKey, -1);
            EmitState("zero-insert", ref map);
            EmitGet("zero-insert", ref map, zeroKey);
            map.Set(zeroKey, 42);
            EmitState("zero-overwrite", ref map);
            EmitGet("zero-overwrite", ref map, zeroKey);
            var k1 = new CacheHashKey(1, 0);
            var k2 = new CacheHashKey(0, 1);
            map.Set(k1, 11);
            map.Set(k2, 22);
            EmitState("initial-collision", ref map);
            EmitGet("initial-collision-k1", ref map, k1);
            EmitGet("initial-collision-k2", ref map, k2);

            var batch = new CacheHashKey[200];
            for (int i = 0; i < batch.Length; i++)
            {
                ulong lo = unchecked((ulong)i * 0x9e3779b97f4a7c15UL);
                ulong hi = unchecked((ulong)(i + 17) * 0xd6e8feb86659fd93UL);
                var key = new CacheHashKey(lo, hi);
                batch[i] = key;
                map.Set(key, i);
                EmitState($"insert-{i.ToString(CultureInfo.InvariantCulture)}", ref map);
            }
            for (int i = 0; i < batch.Length; i++)
            {
                EmitGet($"batch-{i.ToString(CultureInfo.InvariantCulture)}", ref map, batch[i]);
            }
            map.Set(batch[17], -17);
            EmitState("batch-overwrite", ref map);
            EmitGet("batch-overwrite", ref map, batch[17]);
            map.Clear();
            EmitState("cleared", ref map);
            map.Clear();
            EmitState("cleared-empty-again", ref map);
            foreach (int index in new[] { 0, 17, 199 })
            {
                EmitGet($"cleared-old-{index.ToString(CultureInfo.InvariantCulture)}", ref map, batch[index]);
            }

            var reinserted = new CacheHashKey[20];
            for (int i = 0; i < reinserted.Length; i++)
            {
                ulong lo = unchecked((ulong)(i + 1000) * 0xa24baed4963ee407UL);
                ulong hi = unchecked((ulong)(i + 2000) * 0x9fb21c651e98df25UL);
                var key = new CacheHashKey(lo, hi);
                reinserted[i] = key;
                map.Set(key, i + 500);
                EmitState($"reinsert-{i.ToString(CultureInfo.InvariantCulture)}", ref map);
            }
            for (int i = 0; i < reinserted.Length; i++)
            {
                EmitGet($"reinsert-get-{i.ToString(CultureInfo.InvariantCulture)}", ref map, reinserted[i]);
            }
            foreach (int index in new[] { 0, 17, 199 })
            {
                EmitGet($"reinsert-old-{index.ToString(CultureInfo.InvariantCulture)}", ref map, batch[index]);
            }

            var collisions = default(ClearableMap<int>);
            const ulong CollisionXor = 0x0123456789abcdefUL;
            var collisionKeys = new CacheHashKey[80];
            for (int i = 0; i < collisionKeys.Length; i++)
            {
                ulong lo = unchecked((ulong)(i + 1) * 0x1111111111111111UL);
                var key = new CacheHashKey(lo, lo ^ CollisionXor);
                collisionKeys[i] = key;
                collisions.Set(key, 1000 + i);
                if (i == 0 || i == 7 || i == 8 || i == 20 || i == 79)
                {
                    EmitState($"collision-insert-{i.ToString(CultureInfo.InvariantCulture)}", ref collisions);
                }
            }
            for (int i = 0; i < collisionKeys.Length; i++)
            {
                EmitGet($"collision-{i.ToString(CultureInfo.InvariantCulture)}", ref collisions, collisionKeys[i]);
            }
            collisions.Set(collisionKeys[0], -123);
            EmitState("collision-overwrite", ref collisions);
            EmitGet("collision-overwrite", ref collisions, collisionKeys[0]);
            collisions.Clear();
            EmitState("collision-cleared", ref collisions);
            for (int i = 0; i < collisionKeys.Length; i++)
            {
                EmitGet($"collision-cleared-{i.ToString(CultureInfo.InvariantCulture)}", ref collisions, collisionKeys[i]);
            }
            for (int i = 0; i < 10; i++)
            {
                collisions.Set(collisionKeys[i], 2000 + i);
            }
            EmitState("collision-reinserted", ref collisions);
            for (int i = 0; i < 10; i++)
            {
                EmitGet($"collision-reinserted-{i.ToString(CultureInfo.InvariantCulture)}", ref collisions, collisionKeys[i]);
            }
        }
    }
}
