// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/symbols.go, tsc/internal/ls/lsconv/converters.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of snapshot-based
// document-symbol navigation against the real Go implementation.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPNavigation;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string ScenarioPath = "/src/navigation.ts";
    private const string ScenarioUri = "file:///src/navigation.ts";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private const string RichSource =
        "namespace Outer.Inner {\n" +
        "    export interface Contract {\n" +
        "        readonly value: number;\n" +
        "        compute(input: string): void;\n" +
        "        (call: number): string;\n" +
        "        new (input: string): Contract;\n" +
        "        [key: string]: unknown;\n" +
        "    }\n" +
        "    export class Widget<T> {\n" +
        "        constructor(public label: string, count: number) {\n" +
        "            function local() { const inside = count; }\n" +
        "        }\n" +
        "        method(arg: T) {\n" +
        "            const arrow = () => arg;\n" +
        "        }\n" +
        "        get current(): T { return this.value; }\n" +
        "        set current(next: T) { this.value = next; }\n" +
        "        value!: T;\n" +
        "        \"quoted-name\" = 1;\n" +
        "        [Symbol.iterator]() {}\n" +
        "    }\n" +
        "    export enum Mode { Read, Write = 2 }\n" +
        "    export type Alias = string | number;\n" +
        "    export const first = 1, second = 2;\n" +
        "    export const { a, b: renamed } = source;\n" +
        "}\n" +
        "function outer() {\n" +
        "    function nested() {}\n" +
        "    return nested;\n" +
        "}\n" +
        "setup(\"tag\", `line\ntwo`, () => { const callbackLocal = 1; });\n" +
        "export default class {}\n";

    private const string UnicodeSource =
        "const emoji = \"😀\"; const after = 1;\r\n" +
        "namespace 名 { export const café = after; }\r\n" +
        "const last = 2;\rconst cr = 4;\n";

    private const string MergeSource =
        "namespace Merge { export const a = 1; }\r\n" +
        "namespace Merge { export const b = 2; }\r\n";

    private const string ExportSource =
        "export { Alpha as Exported } from \"types\";\r\n" +
        "export = ns;\r\n" +
        "const local = 1;\r\n";

    private const string LiteralMembersSource =
        "const obj = {\n" +
        "  plain: 1,\n" +
        "  \"quoted \\\"name\\\"\": 2,\n" +
        "  'single\\\\name': 3,\n" +
        "  `template-name`: 4,\n" +
        "  123: 5,\n" +
        "  [42]: 6,\n" +
        "  [\"computed\"]: 7,\n" +
        "  shorthand,\n" +
        "  ...spread,\n" +
        "  method(x: number) { const local = x; return local; }\n" +
        "};\n";

    private const string AssignmentExpandoSource =
        "function Created() {\n" +
        "  return 1;\n" +
        "}\n" +
        "Created.version = 2;\n" +
        "Created.prototype.run = function runInner() {\n" +
        "  return 1;\n" +
        "};\n" +
        "Created[\"quoted\"] = () => 3;\n" +
        "Derived.prototype.edge = 1;\n" +
        "class Widget {}\n" +
        "Widget.kind = \"widget\";\n";

    private const string JavaScriptExpandoSource =
        "function Defined() {}\n" +
        "Object.defineProperty(Defined, \"value\", {\n" +
        "  value: 42,\n" +
        "  get: () => 1\n" +
        "});\n";

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            var checks = new Checks();
            VerifyHierarchy(checks);
            VerifyEncodingAndLineEndings(checks);
            VerifySnapshotLifecycle(checks);
            VerifyNamespaceMergeAndFlatOutput(checks);
            VerifyAssignmentExpando(checks);
            VerifyEmptyResponses(checks);
            int differential = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);
            Console.WriteLine(
                $"Verified {checks.Count} LSP navigation checks, including {differential} exact Go differential JSON fields, with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: LSPNavigationVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspnavigation")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string? requested)
    {
        string configured = requested
            ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT")
            ?? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "ls", "symbols.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "ls", "symbols.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "ls", "symbols.go"),
            Path.Combine(candidate, "ls", "lsconv", "converters.go"),
            Path.Combine(candidate, "parser", "parser.go"),
            Path.Combine(candidate, "lsp", "lsproto", "lsp_generated.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain ls, parser, lsconv, and lsproto sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyHierarchy(Checks checks)
    {
        var store = new DocumentSnapshotStore(new MemoryFS([], caseSensitive: false), PositionEncodingKind.UTF16);
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges([Open(ScenarioPath, 1, RichSource)]);
        var service = new DocumentSymbolService(store);
        DocumentSymbolResponse response = service.ProvideDocumentSymbols(snapshot, FileUri(ScenarioPath));
        DocumentSymbol[] symbols = response.DocumentSymbols
            ?? throw new InvalidOperationException("Rich navigation fixture returned no hierarchical symbols.");

        checks.Equal(4, symbols.Length, "rich fixture top-level symbol count");
        checks.Equal("Outer.Inner", symbols[0].Name, "dotted namespace name");
        checks.Equal(SymbolKind.Namespace, symbols[0].Kind, "dotted namespace kind");
        DocumentSymbol[] namespaceChildren = RequireChildren(symbols[0], "Outer.Inner");
        string[] namespaceNames = namespaceChildren.Select(static symbol => symbol.Name).ToArray();
        checks.SequenceEqual(
            ["Contract", "Widget", "Mode", "Alias", "first", "second", "a", "renamed"],
            namespaceNames,
            "namespace declaration order");

        DocumentSymbol contract = FindSymbol(namespaceChildren, "Contract");
        checks.Equal(SymbolKind.Interface, contract.Kind, "interface kind");
        checks.SequenceEqual(
            ["value", "compute", "()", "new()", "[]"],
            RequireChildren(contract, "Contract").Select(static symbol => symbol.Name),
            "interface member names");
        checks.SequenceEqual(
            [SymbolKind.Property, SymbolKind.Method, SymbolKind.Method, SymbolKind.Constructor, SymbolKind.Property],
            RequireChildren(contract, "Contract").Select(static symbol => symbol.Kind),
            "interface member kinds");

        DocumentSymbol widget = FindSymbol(namespaceChildren, "Widget");
        checks.Equal(SymbolKind.Class, widget.Kind, "class kind");
        checks.True(widget.Range.End.Line > widget.Range.Start.Line, "class symbol range spans lines");
        checks.Equal(widget.Range.Start.Line, widget.SelectionRange.Start.Line, "class selection starts on declaration line");
        checks.SequenceEqual(
            ["constructor", "label", "method", "current", "current", "value", "\"quoted-name\"", "[Symbol.iterator]"],
            RequireChildren(widget, "Widget").Select(static symbol => symbol.Name),
            "class member order");
        DocumentSymbol[] accessors = RequireChildren(widget, "Widget")
            .Where(static symbol => symbol.Name == "current")
            .ToArray();
        checks.Equal(2, accessors.Length, "getter and setter retain separate symbols");
        checks.True(accessors.All(static symbol => symbol.Kind == SymbolKind.Property), "accessor kinds");

        DocumentSymbol constructor = FindSymbol(RequireChildren(widget, "Widget"), "constructor");
        checks.Equal(SymbolKind.Constructor, constructor.Kind, "constructor kind");
        DocumentSymbol[] constructorChildren = RequireChildren(constructor, "constructor");
        checks.SequenceEqual(["local"], constructorChildren.Select(static symbol => symbol.Name), "constructor body symbol");
        checks.Equal(SymbolKind.Function, constructorChildren[0].Kind, "nested function kind");
        checks.Equal("inside", RequireChildren(constructorChildren[0], "local")[0].Name, "nested function variable");
        DocumentSymbol parameterProperty = FindSymbol(RequireChildren(widget, "Widget"), "label");
        checks.Equal(SymbolKind.Property, parameterProperty.Kind, "parameter property kind");
        checks.True(
            parameterProperty.SelectionRange.Start.Line == constructor.Range.Start.Line &&
            parameterProperty.SelectionRange.Start.Character > constructor.SelectionRange.Start.Character,
            "parameter property selection follows constructor name");

        DocumentSymbol method = FindSymbol(RequireChildren(widget, "Widget"), "method");
        checks.Equal("arrow", RequireChildren(method, "method")[0].Name, "method local variable");
        checks.Equal(SymbolKind.Variable, RequireChildren(method, "method")[0].Kind, "method local variable kind");

        DocumentSymbol mode = FindSymbol(namespaceChildren, "Mode");
        checks.Equal(SymbolKind.Enum, mode.Kind, "enum kind");
        checks.SequenceEqual(
            ["Read", "Write"],
            RequireChildren(mode, "Mode").Select(static symbol => symbol.Name),
            "enum member names");
        checks.Equal(SymbolKind.Class, FindSymbol(namespaceChildren, "Alias").Kind, "type alias kind");

        DocumentSymbol outer = FindSymbol(symbols, "outer");
        checks.Equal(SymbolKind.Function, outer.Kind, "outer function kind");
        checks.Equal("nested", RequireChildren(outer, "outer")[0].Name, "nested function symbol");

        DocumentSymbol callback = symbols[2];
        checks.True(callback.Name.EndsWith(" callback", StringComparison.Ordinal), "callback label suffix");
        checks.Equal("callbackLocal", RequireChildren(callback, callback.Name)[0].Name, "callback body variable");
        checks.Equal("default", symbols[3].Name, "default export class label");
        checks.Equal(SymbolKind.Class, symbols[3].Kind, "default export class kind");
    }

    private static void VerifyEncodingAndLineEndings(Checks checks)
    {
        DocumentSnapshotStore utf16Store = OpenStore(UnicodeSource, PositionEncodingKind.UTF16);
        DocumentSnapshotStore utf8Store = OpenStore(UnicodeSource, PositionEncodingKind.UTF8);
        var service = new DocumentSymbolService(utf16Store);
        DocumentSymbol[] utf16 = service.ProvideDocumentSymbols(utf16Store.Current, FileUri(ScenarioPath)).DocumentSymbols ?? [];
        DocumentSymbol[] utf8 = service.ProvideDocumentSymbols(utf8Store.Current, FileUri(ScenarioPath)).DocumentSymbols ?? [];

        string firstLine = UnicodeSource.Split("\r\n", 2)[0];
        int utf16Column = firstLine.IndexOf("after", StringComparison.Ordinal);
        uint utf8Column = (uint)Encoding.UTF8.GetByteCount(firstLine[..utf16Column]);
        DocumentSymbol after16 = FindSymbol(utf16, "after");
        DocumentSymbol after8 = FindSymbol(utf8, "after");
        checks.Equal((uint)utf16Column, after16.SelectionRange.Start.Character, "UTF-16 column after emoji");
        checks.Equal(utf16Column + 5u, after16.SelectionRange.End.Character, "UTF-16 selection end");
        checks.Equal(utf8Column, after8.SelectionRange.Start.Character, "UTF-8 column after emoji");
        checks.Equal(utf8Column + 5u, after8.SelectionRange.End.Character, "UTF-8 selection end");
        checks.Equal(0u, after16.SelectionRange.Start.Line, "UTF-16 line index");
        checks.Equal(0u, after8.SelectionRange.Start.Line, "UTF-8 line index");

        DocumentSymbol name16 = FindSymbol(utf16, "名");
        DocumentSymbol name8 = FindSymbol(utf8, "名");
        checks.Equal(10u, name16.SelectionRange.Start.Character, "Unicode namespace UTF-16 start");
        checks.Equal(11u, name16.SelectionRange.End.Character, "Unicode namespace UTF-16 end");
        checks.Equal(10u, name8.SelectionRange.Start.Character, "Unicode namespace UTF-8 start");
        checks.Equal(13u, name8.SelectionRange.End.Character, "Unicode namespace UTF-8 end");
        checks.Equal(1u, name16.SelectionRange.Start.Line, "CRLF advances one line");

        DocumentSymbol last = FindSymbol(utf16, "last");
        DocumentSymbol carriageReturn = FindSymbol(utf16, "cr");
        checks.Equal(2u, last.SelectionRange.Start.Line, "second CRLF line");
        checks.Equal(3u, carriageReturn.SelectionRange.Start.Line, "solo CR advances one line");
        checks.Equal(6u, carriageReturn.SelectionRange.Start.Character, "line after CR starts at column zero");

        DocumentSymbol café = RequireChildren(name16, "名")[0];
        checks.Equal("café", café.Name, "accented namespace variable");
        string secondLine = UnicodeSource.Split("\r\n")[1];
        int utf16CaféStart = secondLine.IndexOf("café", StringComparison.Ordinal);
        uint utf8CaféStart = (uint)Encoding.UTF8.GetByteCount(secondLine[..utf16CaféStart]);
        checks.Equal((uint)utf16CaféStart, café.SelectionRange.Start.Character, "UTF-16 accented variable start");
        checks.Equal((uint)(utf16CaféStart + "café".Length), café.SelectionRange.End.Character, "UTF-16 accented variable end");
        DocumentSymbol café8 = RequireChildren(name8, "名")[0];
        checks.Equal(utf8CaféStart, café8.SelectionRange.Start.Character, "UTF-8 accented variable start");
        checks.Equal(utf8CaféStart + (uint)Encoding.UTF8.GetByteCount("café"), café8.SelectionRange.End.Character, "UTF-8 accented variable end");
        checks.True(
            café.SelectionRange.Start.Line == café.Range.Start.Line &&
            café.SelectionRange.Start.Character >= café.Range.Start.Character,
            "selection range lies within symbol range");
    }

    private static void VerifySnapshotLifecycle(Checks checks)
    {
        const string path = "/src/live.ts";
        const string initial = "namespace Live {\r\n  export const first = 1;\r\n}\r\n";
        const string disk = "namespace Disk { export const saved = 9; }\r\n";
        DocumentUri uri = FileUri(path);
        var fileSystem = new MemoryFS(new Dictionary<string, string> { [path] = disk }, caseSensitive: false);
        var store = new DocumentSnapshotStore(fileSystem, PositionEncodingKind.UTF16);
        var service = new DocumentSymbolService(store);

        (_, DocumentSnapshot snapshot1, _) = store.ApplyChanges([Open(path, 1, initial)]);
        DocumentSymbolResponse response1 = service.ProvideDocumentSymbols(snapshot1, uri);
        checks.Equal("Live", TopSymbols(response1)[0].Name, "opened version namespace");
        checks.Equal("first", RequireChildren(TopSymbols(response1)[0], "Live")[0].Name, "opened version symbol");

        (_, DocumentSnapshot snapshot2, _) = store.ApplyChanges(
            [Change(path, 2, Partial(new Position(1, 15), new Position(1, 20), "second"))]);
        DocumentSymbolResponse response2 = service.ProvideDocumentSymbols(snapshot2, uri);
        checks.Equal("second", RequireChildren(TopSymbols(response2)[0], "Live")[0].Name, "changed version symbol");
        checks.Equal("first", RequireChildren(TopSymbols(response1)[0], "Live")[0].Name, "old snapshot symbols stay immutable");
        checks.Equal("second", RequireChildren(TopSymbols(service.ProvideDocumentSymbols(uri))[0], "Live")[0].Name, "current snapshot lookup");

        fileSystem.WriteFile(new RootedFilePath(path), disk);
        (_, DocumentSnapshot snapshot3, _) = store.ApplyChanges([Save(path)]);
        checks.Equal("second", RequireChildren(TopSymbols(service.ProvideDocumentSymbols(snapshot3, uri))[0], "Live")[0].Name, "save keeps overlay symbols");

        (_, DocumentSnapshot snapshot4, _) = store.ApplyChanges([Close(path)]);
        checks.True(!snapshot4.IsOpenFile(new RootedFilePath(path)), "closed snapshot is not open");
        DocumentSymbolResponse afterClose = service.ProvideDocumentSymbols(snapshot4, uri);
        checks.Equal("Disk", TopSymbols(afterClose)[0].Name, "close restores disk symbols");
        checks.Equal("saved", RequireChildren(TopSymbols(afterClose)[0], "Disk")[0].Name, "close restores disk child symbol");
        checks.Equal("second", RequireChildren(TopSymbols(service.ProvideDocumentSymbols(snapshot2, uri))[0], "Live")[0].Name, "pre-close snapshot remains usable");
        checks.Equal("second", RequireChildren(TopSymbols(service.ProvideDocumentSymbols(snapshot3, uri))[0], "Live")[0].Name, "save snapshot remains immutable");

        (_, DocumentSnapshot snapshot5, _) = store.ApplyChanges(
            [Open(path, 5, "class Reopened { method() {} }\r\n")]);
        DocumentSymbolResponse reopened = service.ProvideDocumentSymbols(snapshot5, uri);
        checks.Equal("Reopened", TopSymbols(reopened)[0].Name, "reopened version class");
        checks.Equal("method", RequireChildren(TopSymbols(reopened)[0], "Reopened")[0].Name, "reopened class method");
    }

    private static void VerifyNamespaceMergeAndFlatOutput(Checks checks)
    {
        const string path = "/src/merge.ts";
        DocumentUri uri = FileUri(path);
        DocumentSnapshotStore store = OpenStore(MergeSource, PositionEncodingKind.UTF16, path);
        var service = new DocumentSymbolService(store);
        DocumentSymbolResponse hierarchical = service.ProvideDocumentSymbols(store.Current, uri, hierarchicalDocumentSymbolSupport: true);
        DocumentSymbol[] symbols = hierarchical.DocumentSymbols ?? [];
        checks.Equal(1, symbols.Length, "same-name namespaces merge");
        checks.Equal("Merge", symbols[0].Name, "merged namespace name");
        DocumentSymbol[] children = RequireChildren(symbols[0], "Merge");
        checks.SequenceEqual(["a", "b"], children.Select(static symbol => symbol.Name), "merged namespace child order");

        DocumentSymbolResponse flat = service.ProvideDocumentSymbols(store.Current, uri, hierarchicalDocumentSymbolSupport: false);
        SymbolInformation[] infos = flat.SymbolInformations ?? [];
        checks.True(flat.DocumentSymbols is null, "flat response omits hierarchical variant");
        checks.Equal(3, infos.Length, "flat namespace symbol count");
        checks.Equal("Merge", infos[0].Name, "flat namespace name");
        checks.True(infos[0].ContainerName is null, "flat root has no container");
        checks.Equal("a", infos[1].Name, "flat first child");
        checks.Equal("Merge", infos[1].ContainerName, "flat first child container");
        checks.Equal("b", infos[2].Name, "flat second child");
        checks.Equal("Merge", infos[2].ContainerName, "flat second child container");
        checks.Equal(uri.Value, infos[0].Location.Uri.Value, "flat location URI");
        checks.Equal(symbols[0].Range, infos[0].Location.Range, "flat namespace range");
        checks.Equal(children[0].Range, infos[1].Location.Range, "flat first child range");
        checks.Equal(children[1].Range, infos[2].Location.Range, "flat second child range");
    }

    private static void VerifyEmptyResponses(Checks checks)
    {
        DocumentSnapshotStore store = OpenStore("// no declarations\r\n", PositionEncodingKind.UTF16);
        var service = new DocumentSymbolService(store);
        DocumentUri uri = FileUri(ScenarioPath);
        DocumentSymbolResponse hierarchical = service.ProvideDocumentSymbols(store.Current, uri, hierarchicalDocumentSymbolSupport: true);
        checks.True(hierarchical.DocumentSymbols is null, "empty hierarchical response is null");
        DocumentSymbolResponse flat = service.ProvideDocumentSymbols(store.Current, uri, hierarchicalDocumentSymbolSupport: false);
        checks.Equal(0, flat.SymbolInformations?.Length ?? -1, "empty flat response is an array");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        DocumentSnapshotStore richStore = OpenStore(RichSource, PositionEncodingKind.UTF16);
        DocumentSymbolResponse cancelled = new DocumentSymbolService(richStore).ProvideDocumentSymbols(
            richStore.Current,
            uri,
            hierarchicalDocumentSymbolSupport: true,
            cancellationToken: cancellation.Token);
        checks.True(cancelled.DocumentSymbols is null, "pre-cancelled traversal returns no symbols");
    }

    private static void VerifyAssignmentExpando(Checks checks)
    {
        DocumentSnapshotStore store = OpenStore(AssignmentExpandoSource, PositionEncodingKind.UTF16);
        var service = new DocumentSymbolService(store);
        DocumentSymbol[] symbols = service.ProvideDocumentSymbols(store.Current, FileUri(ScenarioPath)).DocumentSymbols
            ?? throw new InvalidOperationException("Assignment-expando fixture returned no symbols.");

        checks.SequenceEqual(["Created", "Derived", "Widget"], symbols.Select(static symbol => symbol.Name),
            "assignment-expando top-level symbol order");
        DocumentSymbol created = symbols[0];
        checks.Equal(SymbolKind.Function, created.Kind, "expando target function kind");
        DocumentSymbol[] createdChildren = RequireChildren(created, "Created");
        checks.SequenceEqual(["version", "run", "\"quoted\""], createdChildren.Select(static symbol => symbol.Name),
            "binary and prototype expando children sorted by range");
        checks.True(createdChildren.All(static symbol => symbol.Kind == SymbolKind.Variable),
            "binary expando target property-access symbols use variable kind");
        DocumentSymbol run = createdChildren[1];
        checks.SequenceEqual(["runInner"], RequireChildren(run, "run").Select(static symbol => symbol.Name),
            "prototype expando definition symbol");
        checks.Equal(SymbolKind.Function, RequireChildren(run, "run")[0].Kind, "prototype definition function kind");
        DocumentSymbol quoted = createdChildren[2];
        checks.SequenceEqual(["\"quoted\""], RequireChildren(quoted, "quoted").Select(static symbol => symbol.Name),
            "element-access expando arrow definition symbol");

        DocumentSymbol derived = symbols[1];
        checks.Equal(SymbolKind.Property, derived.Kind,
            "undeclared prototype target produces a property-kind expando symbol");
        checks.SequenceEqual(["edge"], RequireChildren(derived, "Derived").Select(static symbol => symbol.Name),
            "undeclared prototype target child");

        DocumentSymbol widget = symbols[2];
        checks.Equal(SymbolKind.Class, widget.Kind, "class expando target kind");
        checks.SequenceEqual(["kind"], RequireChildren(widget, "Widget").Select(static symbol => symbol.Name),
            "class expando child");

        DocumentSnapshotStore jsStore = OpenStore(
            JavaScriptExpandoSource,
            PositionEncodingKind.UTF16,
            languageKind: "javascript");
        var jsService = new DocumentSymbolService(jsStore);
        DocumentSymbol[] jsSymbols = jsService.ProvideDocumentSymbols(jsStore.Current, FileUri(ScenarioPath)).DocumentSymbols
            ?? throw new InvalidOperationException("JavaScript defineProperty fixture returned no symbols.");
        checks.Equal("Defined", jsSymbols[0].Name, "defineProperty expando merges into target function");
        DocumentSymbol[] definedChildren = RequireChildren(jsSymbols[0], "Defined");
        checks.SequenceEqual(["\"value\""], definedChildren.Select(static symbol => symbol.Name),
            "defineProperty expando property name");
        checks.Equal(SymbolKind.Property, definedChildren[0].Kind, "defineProperty target literal kind");
        checks.SequenceEqual(["value", "get"], RequireChildren(definedChildren[0], "value").Select(static symbol => symbol.Name),
            "defineProperty descriptor symbol children");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        ScenarioInput[] scenarios = BuildScenarios();
        ScenarioOutput[] local = scenarios.Select(BuildScenario).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, scenarios);
        if (!string.Equals(oracle.GoVersion, RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go oracle ran with {oracle.GoVersion}, expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {oracle.Results.Length} results for {local.Length} scenarios.");
        }

        int fields = 0;
        for (int i = 0; i < scenarios.Length; i++)
        {
            ScenarioOutput localResult = local[i];
            ScenarioOutput oracleResult = oracle.Results[i];
            string localJson = JsonSerializer.Serialize(localResult, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleResult, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(localJson), JsonNode.Parse(oracleJson)))
            {
                throw new InvalidOperationException(
                    $"Go navigation mismatch for '{scenarios[i].Name}'.{Environment.NewLine}" +
                    $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
            }

            fields += 2;
            if (localResult.DocumentSymbols is { } documentSymbols)
            {
                fields += 1;
                foreach (DocumentSymbolOutput symbol in documentSymbols)
                {
                    fields += CountDocumentSymbolFields(symbol);
                }
            }

            if (localResult.SymbolInformations is { } infos)
            {
                fields += 1;
                foreach (SymbolInformationOutput info in infos)
                {
                    fields += 12 + (info.Tags?.Length ?? 0);
                }
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static int CountDocumentSymbolFields(DocumentSymbolOutput symbol)
    {
        int count = 11 + (symbol.Tags?.Length ?? 0);
        if (symbol.Children is { } children)
        {
            count += 1;
            foreach (DocumentSymbolOutput child in children)
            {
                count += CountDocumentSymbolFields(child);
            }
        }

        return count;
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var fileSystem = new MemoryFS([], caseSensitive: false);
        var store = new DocumentSnapshotStore(fileSystem, new PositionEncodingKind(scenario.PositionEncoding));
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges([Open(ScenarioPath, 1, scenario.Text, scenario.LanguageKind)]);
        var service = new DocumentSymbolService(store);
        DocumentSymbolResponse response = service.ProvideDocumentSymbols(snapshot, FileUri(ScenarioPath), scenario.Hierarchical);

        var output = new ScenarioOutput { Name = scenario.Name };
        if (response.DocumentSymbols is { Length: > 0 } symbols)
        {
            output.DocumentSymbols = symbols.Select(ToOutput).ToArray();
        }

        if (response.SymbolInformations is { } infos)
        {
            output.SymbolInformations = infos.Select(ToOutput).ToArray();
        }

        return output;
    }

    private static DocumentSymbolOutput ToOutput(DocumentSymbol symbol)
    {
        return new DocumentSymbolOutput
        {
            Name = symbol.Name,
            Detail = symbol.Detail,
            Kind = (uint)symbol.Kind,
            Tags = symbol.Tags?.Select(static tag => (uint)tag).ToArray(),
            Deprecated = symbol.Deprecated,
            Range = ToOutput(symbol.Range),
            SelectionRange = ToOutput(symbol.SelectionRange),
            Children = symbol.Children?.Select(ToOutput).ToArray(),
        };
    }

    private static SymbolInformationOutput ToOutput(SymbolInformation symbol)
    {
        return new SymbolInformationOutput
        {
            Name = symbol.Name,
            Kind = (uint)symbol.Kind,
            Tags = symbol.Tags?.Select(static tag => (uint)tag).ToArray(),
            ContainerName = symbol.ContainerName,
            Deprecated = symbol.Deprecated,
            Location = new LocationOutput
            {
                Uri = symbol.Location.Uri.Value,
                Range = ToOutput(symbol.Location.Range),
            },
        };
    }

    private static RangeInput ToOutput(Range range)
    {
        return new RangeInput
        {
            Start = ToOutput(range.Start),
            End = ToOutput(range.End),
        };
    }

    private static PositionInput ToOutput(Position position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        string longName = new('v', 160);
        string longUnicodeName = new('名', 155);
        string callbackSource =
            "register(`first\nsecond`, () => { const work = 1; });\n" +
            longName + "(() => 0);\n" +
            longUnicodeName + "(() => 0);\n" +
            "export default function () { function innerDefault() {} }\n";
        var scenarios = new List<ScenarioInput>();
        AddVariants(scenarios, "rich", RichSource, hierarchicalEncodings: ["utf-16", "utf-8"], includeFlat: true);
        AddVariants(scenarios, "unicode-lines", UnicodeSource, hierarchicalEncodings: ["utf-16", "utf-8"], includeFlat: true);
        AddVariants(scenarios, "namespace-merge", MergeSource, hierarchicalEncodings: ["utf-16"], includeFlat: true);
        AddVariants(scenarios, "callbacks", callbackSource, hierarchicalEncodings: ["utf-16"], includeFlat: true);
        AddVariants(scenarios, "literal-members", LiteralMembersSource, hierarchicalEncodings: ["utf-16", "utf-8"], includeFlat: true);
        AddVariants(scenarios, "assignment-expando", AssignmentExpandoSource, hierarchicalEncodings: ["utf-16", "utf-8"], includeFlat: true);
        AddVariants(scenarios, "assignment-expando-js", JavaScriptExpandoSource, hierarchicalEncodings: ["utf-16"], includeFlat: true, languageKind: "javascript");
        AddVariants(scenarios, "exports", ExportSource, hierarchicalEncodings: ["utf-16"], includeFlat: true);
        AddVariants(scenarios, "empty", "// no declarations\r\n", hierarchicalEncodings: ["utf-16"], includeFlat: true);
        return scenarios.ToArray();
    }

    private static void AddVariants(
        List<ScenarioInput> scenarios,
        string name,
        string text,
        string[] hierarchicalEncodings,
        bool includeFlat,
        string languageKind = "typescript")
    {
        foreach (string encoding in hierarchicalEncodings)
        {
            scenarios.Add(new ScenarioInput
            {
                Name = $"{name}-hierarchical-{encoding}",
                PositionEncoding = encoding,
                LanguageKind = languageKind,
                Text = text,
                Hierarchical = true,
            });
            if (includeFlat)
            {
                scenarios.Add(new ScenarioInput
                {
                    Name = $"{name}-flat-{encoding}",
                    PositionEncoding = encoding,
                    LanguageKind = languageKind,
                    Text = text,
                    Hierarchical = false,
                });
            }
        }
    }

    private static OracleEnvelope RunOracle(
        string repositoryRoot,
        string upstreamInternal,
        ScenarioInput[] scenarios)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string packageDirectory = Path.Combine(upstreamInternal, "ls");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lspnavigation-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string requestPath = Path.Combine(runDirectory, "requests.json");
        string responsePath = Path.Combine(runDirectory, "response.json");
        File.WriteAllText(
            requestPath,
            JsonSerializer.Serialize(new OracleRequest { Scenarios = scenarios }, JsonOptions),
            new UTF8Encoding(false));

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string existingTest in Directory.GetFiles(packageDirectory, "*_test.go"))
        {
            replacements[Path.GetFullPath(existingTest)] = string.Empty;
        }

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspnavigation", "oracle", "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(packageDirectory, "lspnavigation_oracle_test.go"))] = Path.GetFullPath(oracleSource);
        string overlayPath = Path.Combine(runDirectory, "overlay.json");
        File.WriteAllText(
            overlayPath,
            JsonSerializer.Serialize(new { Replace = replacements }),
            new UTF8Encoding(false));

        string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured
            ? configured
            : "go";
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = tscRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("test");
        startInfo.ArgumentList.Add("-overlay");
        startInfo.ArgumentList.Add(overlayPath);
        startInfo.ArgumentList.Add("-run");
        startInfo.ArgumentList.Add("^TestLSPNavigationOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/ls");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPNAVIGATION_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPNAVIGATION_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go navigation oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go navigation oracle did not finish within 180 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go navigation oracle failed with exit code {process.ExitCode}.{Environment.NewLine}" +
                $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go navigation oracle returned an empty JSON response.");
    }

    private static string Truncate(string value)
    {
        const int limit = 4000;
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private static DocumentSnapshotStore OpenStore(
        string text,
        PositionEncodingKind encoding,
        string path = ScenarioPath,
        string languageKind = "typescript")
    {
        var store = new DocumentSnapshotStore(new MemoryFS([], caseSensitive: false), encoding);
        store.ApplyChanges([Open(path, 1, text, languageKind)]);
        return store;
    }

    private static DocumentSymbol[] TopSymbols(DocumentSymbolResponse response)
    {
        return response.DocumentSymbols
            ?? throw new InvalidOperationException("Expected hierarchical document symbols.");
    }

    private static DocumentSymbol[] RequireChildren(DocumentSymbol symbol, string name)
    {
        return symbol.Children ?? throw new InvalidOperationException($"Symbol '{name}' has no children array.");
    }

    private static DocumentSymbol FindSymbol(IEnumerable<DocumentSymbol> symbols, string name)
    {
        foreach (DocumentSymbol symbol in symbols)
        {
            if (symbol.Name == name)
            {
                return symbol;
            }
        }

        throw new InvalidOperationException($"Symbol '{name}' was not found.");
    }

    private static DocumentUri FileUri(string path) => Converters.FileNameToDocumentURI(new RootedFilePath(path));

    private static FileChange Open(string path, int version, string content, string languageKind = "typescript")
    {
        return new FileChange
        {
            Kind = FileChangeKind.Open,
            URI = FileUri(path),
            Version = version,
            Content = content,
            LanguageKind = languageKind,
        };
    }

    private static FileChange Change(string path, int version, params TextDocumentContentChangePartialOrWholeDocument[] changes)
    {
        return new FileChange
        {
            Kind = FileChangeKind.Change,
            URI = FileUri(path),
            Version = version,
            Changes = changes,
        };
    }

    private static FileChange Save(string path) => new() { Kind = FileChangeKind.Save, URI = FileUri(path) };

    private static FileChange Close(string path) => new() { Kind = FileChangeKind.Close, URI = FileUri(path) };

    private static TextDocumentContentChangePartialOrWholeDocument Partial(Position start, Position end, string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            Partial = new TextDocumentContentChangePartial
            {
                Range = new Range(start, end),
                Text = text,
            },
        };
    }

    private sealed class MemoryFS : FS
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        private readonly CaseSensitivity _caseSensitivity;

        internal MemoryFS(Dictionary<string, string>? initial, bool caseSensitive)
        {
            _caseSensitivity = caseSensitive
                ? TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive
                : TypeScriptCS.TsPath.CaseSensitivity.CaseInsensitive;
            if (initial is not null)
            {
                foreach ((string path, string content) in initial)
                {
                    _files[Key(new RootedFilePath(path))] = content;
                }
            }
        }

        public CaseSensitivity CaseSensitivity() => _caseSensitivity;

        public bool FileExists(RootedFilePath path) => _files.ContainsKey(Key(path));

        public bool ReadFile(RootedFilePath path, out string contents)
        {
            if (_files.TryGetValue(Key(path), out string? value) && value is not null)
            {
                contents = value;
                return true;
            }

            contents = string.Empty;
            return false;
        }

        public Exception? WriteFile(RootedFilePath path, string data)
        {
            _files[Key(path)] = data;
            return null;
        }

        public Exception? AppendFile(RootedFilePath path, string data)
        {
            string key = Key(path);
            _files[key] = (_files.TryGetValue(key, out string? current) ? current : string.Empty) + data;
            return null;
        }

        public Exception? Remove(RootedPath path)
        {
            _files.Remove(Key(path));
            return null;
        }

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

        public bool DirectoryExists(RootedDirectoryPath path) => false;

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
        {
            return new Entries
            {
                Files = Array.Empty<string>(),
                Directories = Array.Empty<string>(),
                Symlinks = new HashSet<string>(),
            };
        }

        public VfsFileInfo? Stat(RootedPath path) => null;

        public RootedPath Realpath(RootedPath path) => path;

        private string Key(RootedPath path) => _caseSensitivity.Canonicalize(path.AsString());

        private string Key(RootedFilePath path) => Key(path.AsPath());
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Add(int count) => Count += count;

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        internal void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string name)
        {
            Count++;
            T[] expectedArray = expected.ToArray();
            T[] actualArray = actual.ToArray();
            if (!expectedArray.SequenceEqual(actualArray))
            {
                throw new InvalidOperationException(
                    $"{name}: expected [{string.Join(", ", expectedArray)}], got [{string.Join(", ", actualArray)}]");
            }
        }
    }
}
