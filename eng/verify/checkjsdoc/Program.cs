// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Standalone differential verifier for the Checker/JSDocChecking slice.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compares real Program-bound JSDoc checking and
// inline-link resolution with the pinned Go checker, and verifies explicit
// unsupported-boundary failures.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using SymbolType = TypeScriptCS.Ast.Symbol;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckJSDocVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    bool IsBoundary,
    string Config,
    string Source,
    string FileName = "src/main.ts",
    string ExpectedBoundaryToken = "");

internal sealed record LinkObservation(int Host, string Key, Node? Name);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private const string TsConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string JsConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "allowJs": true,
            "checkJs": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.js"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkjsdoc-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["tsconfig.json"] = item.Config,
                            [item.FileName] = item.Source,
                        });
                    requests.Add(new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/')));
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                if (goSnapshots.Count != requests.Count)
                {
                    throw new InvalidDataException(
                        "The Go oracle response count did not match the request count.");
                }

                int differentialCases = 0;
                int observations = 0;
                int boundaryCases = 0;
                for (int index = 0; index < cases.Length; index++)
                {
                    DifferentialCase item = cases[index];
                    OracleRequest request = requests[index];
                    OracleResponse goSnapshot = goSnapshots[index];
                    if (!string.Equals(goSnapshot.Id, item.Id, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException(
                            $"Go oracle response id '{goSnapshot.Id}' did not match '{item.Id}'.");
                    }

                    if (!string.IsNullOrEmpty(goSnapshot.Error))
                    {
                        throw new InvalidDataException(
                            $"Go oracle error in case '{item.Id}': {goSnapshot.Error}");
                    }

                    if (item.IsBoundary)
                    {
                        VerifyGoBoundaryPrecondition(goSnapshot, item);
                        VerifyUnsupportedBoundary(request, item);
                        boundaryCases++;
                        continue;
                    }

                    List<string> csharpSnapshot;
                    try
                    {
                        csharpSnapshot = RunCSharp(request);
                    }
                    catch (Exception exception) when (
                        exception is InvalidOperationException or NotSupportedException)
                    {
                        throw new InvalidDataException(
                            $"C# error in case '{item.Id}': {exception.Message}",
                            exception);
                    }
                    CompareSnapshots(item.Id, csharpSnapshot, goSnapshot.Lines);
                    differentialCases++;
                    observations += csharpSnapshot.Count;
                }

                Console.WriteLine(
                    $"PASS check jsdoc: {differentialCases.ToString(CultureInfo.InvariantCulture)} " +
                    $"Go differential cases ({observations.ToString(CultureInfo.InvariantCulture)} observations) " +
                    $"and {boundaryCases.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundary check.");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or NotSupportedException
            or UnauthorizedAccessException
            or TimeoutException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new DifferentialCase(
            "ts-plain-and-non-jsdoc-comments",
            false,
            TsConfig,
            """
            // {@link ignoredLine}
            /* {@link ignoredBlock} */
            /** ordinary documentation with @param value and @returns value */
            const value = 1;
            const other = value;
            """),
        new DifferentialCase(
            "ts-lazy-param-tag",
            false,
            TsConfig,
            """
            /** @param {number} input ordinary parameter */
            function identity(input: number): number { return input; }
            """),
        new DifferentialCase(
            "ts-inline-link-eager",
            false,
            TsConfig,
            """
            const target = 1;
            /** See {@link target} for details. */
            const consumer = target;
            """),
        new DifferentialCase(
            "ts-see-tag-comment-link",
            false,
            TsConfig,
            """
            const target = 1;
            const helper = 2;
            /**
             * @see target
             * @see {@link helper}
             */
            const consumer = target + helper;
            """),
        new DifferentialCase(
            "js-plain-and-link-variants",
            false,
            JsConfig,
            """
            // {@link ignoredLine}
            /** Ordinary documentation. */
            const plain = 1;
            /** Links: {@link first}, {@linkcode second | label}, {@linkplain third}. */
            const first = 1, second = 2, third = 3;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-tag-comments",
            false,
            JsConfig,
            """
            const A = 1, B = 2, C = 3, D = 4;
            /**
             * @param {number} value - see {@link A}
             * @returns {number} - see {@link B}
             * @throws {Error} - see {@link C}
             * @deprecated - see {@link D}
             * @readonly
             * @public
             * @private
             * @protected
             * @override
             */
            const host = 0;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-template-and-typedef-tags",
            false,
            JsConfig,
            """
            const A = 1, B = 2;
            /**
             * @template T - see {@link A}
             * @typedef {T} Alias - see {@link B}
             */
            function genericHost() {}
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-remaining-tag-kinds",
            false,
            JsConfig,
            """
            const A = 1, B = 2, C = 3, D = 4, E = 5, F = 6, G = 7, H = 8;
            /**
             * @unknownTag - {@link A}
             * @augments Base - {@link B}
             * @implements Contract - {@link C}
             * @callback Callback - {@link D}
             * @overload
             * @param {number} x - {@link E}
             * @returns {number} - {@link F}
             * @this {object}
             * @type {object} - {@link G}
             * @property {number} field - {@link H}
             * @satisfies {object} - {@link A}
             */
            const host = 0;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "ts-import-and-custom-tags",
            false,
            TsConfig,
            """
            const target = 1;
            /**
             * @import { Thing } from "./thing" - {@link target}
             * @customTag - {@link target}
             */
            const consumer = 0;
            """),
        new DifferentialCase(
            "ts-qualified-namespace-link",
            false,
            TsConfig,
            """
            namespace Outer {
              export const inner = 1;
            }
            const outside = 2;
            /** {@link Outer.inner} {@link Missing.deep} */
            const consumer = 0;
            """),
        new DifferentialCase(
            "ts-qualified-declared-interface-fallback",
            false,
            TsConfig,
            """
            interface Holder { prop: number; }
            declare const holder: Holder;
            /** {@link holder.prop} */
            const consumer = 0;
            """),
        new DifferentialCase(
            "ts-qualified-prototype-fallback",
            false,
            TsConfig,
            """
            interface CtorInstance { method: number; }
            interface Ctor { prototype: CtorInstance; }
            declare const Ctor: Ctor;
            /** {@link Ctor.method} */
            const consumer = 0;
            """),
        new DifferentialCase(
            "js-link-to-host-parameter",
            false,
            JsConfig,
            """
            /**
             * @param {number} value - see {@link value}
             */
            function identity(value) {
              return value;
            }
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-missing-and-existing-links",
            false,
            JsConfig,
            """
            const existing = 1;
            /** {@link missing} {@link Missing.member} {@link existing} */
            const other = existing;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-unicode-byte-offsets",
            false,
            JsConfig,
            """
            const 前缀 = 1;
            /** 文档 😀 {@link 前缀} 结束 */
            const 使用 = 前缀;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "js-link-order-and-duplicates",
            false,
            JsConfig,
            """
            const a = 1, b = 2;
            /** {@link b} {@link a} {@link a} {@linkcode b} */
            const c = 0;
            """,
            FileName: "src/main.js"),
        new DifferentialCase(
            "ts-qualified-class-prototype-link",
            false,
            TsConfig,
            """
            class C { prototype = 1; }
            /** {@link C.prototype} */
            const consumer = 0;
            """),
        new DifferentialCase(
            "ts-qualified-inherited-class-member",
            false,
            TsConfig,
            """
            class Base { field: number = 1; }
            class Derived extends Base { own: string = "value"; }
            /** {@link Derived.field} {@link Derived.own} */
            const consumer = 0;
            """),
        new DifferentialCase(
            "boundary-interface-heritage-member",
            true,
            TsConfig,
            """
            interface Base { field: number; }
            interface Derived extends Base { own: string; }
            /** {@link Derived.field} */
            const consumer = 0;
            """,
            ExpectedBoundaryToken: "Interface extends-clause resolution"),
    ];

    private static List<string> RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile[] files = program.SourceFiles();
        EmitInt(lines, "fileCount", files.Length);
        for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
        {
            SourceFile file = files[fileIndex];
            string prefix = "file." + fileIndex.ToString(CultureInfo.InvariantCulture);
            var symbols = new List<(Node Node, SymbolType Symbol)>();
            var hosts = new List<Node>();
            void Visit(Node node)
            {
                if ((node.Flags & NodeFlags.HasJSDoc) != 0)
                {
                    hosts.Add(node);
                }

                if (NodeAccessors.DeclarationData(node)?.Symbol is { } symbol)
                {
                    symbols.Add((node, symbol));
                }

                node.ForEachChild(child =>
                {
                    Visit(child);
                    return false;
                });
            }

            Visit(file);
            EmitInt(lines, prefix + ".symbolCount", symbols.Count);
            for (int index = 0; index < symbols.Count; index++)
            {
                (Node node, SymbolType symbol) = symbols[index];
                string baseKey = prefix + ".symbol." + index.ToString(CultureInfo.InvariantCulture);
                Emit(lines, baseKey + ".node", DescribeNode(node));
                Emit(lines, baseKey + ".symbol", DescribeSymbol(symbol));
                Emit(lines, baseKey + ".before", ((uint)checker.GetSymbolReferenceKinds(symbol)).ToString(CultureInfo.InvariantCulture));
            }

            EmitInt(lines, prefix + ".hostCount", hosts.Count);
            var links = new List<LinkObservation>();
            for (int hostIndex = 0; hostIndex < hosts.Count; hostIndex++)
            {
                Node host = hosts[hostIndex];
                string hostPrefix = prefix + ".host." + hostIndex.ToString(CultureInfo.InvariantCulture);
                Node[]? jsdocs = file.EagerJSDoc(host);
                Emit(lines, hostPrefix + ".node", DescribeNode(host));
                EmitInt(lines, hostPrefix + ".eagerBefore", jsdocs?.Length ?? 0);
                if (jsdocs is null)
                {
                    continue;
                }

                for (int jsdocIndex = 0; jsdocIndex < jsdocs.Length; jsdocIndex++)
                {
                    Node jsdoc = jsdocs[jsdocIndex];
                    string jsdocPrefix = hostPrefix + ".jsdoc." + jsdocIndex.ToString(CultureInfo.InvariantCulture);
                    Emit(lines, jsdocPrefix + ".node", DescribeNode(jsdoc));
                    EmitCommentNodes(lines, jsdocPrefix + ".comments", jsdoc, hostIndex, links);
                    Node[]? tags = NodeCasts.AsJSDoc(jsdoc).Tags?.Nodes;
                    EmitInt(lines, jsdocPrefix + ".tagCount", tags?.Length ?? 0);
                    if (tags is null)
                    {
                        continue;
                    }

                    for (int tagIndex = 0; tagIndex < tags.Length; tagIndex++)
                    {
                        Node tag = tags[tagIndex];
                        string tagPrefix = jsdocPrefix + ".tag." + tagIndex.ToString(CultureInfo.InvariantCulture);
                        Emit(lines, tagPrefix + ".node", DescribeNode(tag));
                        EmitCommentNodes(lines, tagPrefix + ".comments", tag, hostIndex, links);
                    }
                }
            }

            for (int hostIndex = 0; hostIndex < hosts.Count; hostIndex++)
            {
                Node host = hosts[hostIndex];
                checker.CheckSourceElementJSDoc(host);
                string hostPrefix = prefix + ".host." + hostIndex.ToString(CultureInfo.InvariantCulture);
                EmitInt(lines, hostPrefix + ".eagerAfter", file.EagerJSDoc(host)?.Length ?? 0);
            }

            for (int index = 0; index < symbols.Count; index++)
            {
                (_, SymbolType symbol) = symbols[index];
                string baseKey = prefix + ".symbol." + index.ToString(CultureInfo.InvariantCulture);
                Emit(lines, baseKey + ".after", ((uint)checker.GetSymbolReferenceKinds(symbol)).ToString(CultureInfo.InvariantCulture));
            }

            EmitInt(lines, prefix + ".linkCount", links.Count);
            for (int index = 0; index < links.Count; index++)
            {
                LinkObservation link = links[index];
                string linkPrefix = prefix + ".link." + index.ToString(CultureInfo.InvariantCulture);
                EmitInt(lines, linkPrefix + ".host", link.Host);
                Emit(lines, linkPrefix + ".key", link.Key);
                Emit(lines, linkPrefix + ".node", DescribeNode(link.Name));
                Emit(lines, linkPrefix + ".name", DescribeEntityName(link.Name));
                Emit(lines, linkPrefix + ".resolved", DescribeSymbol(checker.ResolveJSDocMemberName(link.Name)));
            }
        }

        return lines;
    }

    private static void EmitCommentNodes(
        List<string> lines,
        string prefix,
        Node commentNode,
        int hostIndex,
        List<LinkObservation> links)
    {
        Node[]? comments = NodeAccessors.Comments(commentNode);
        EmitInt(lines, prefix + ".commentCount", comments?.Length ?? 0);
        if (comments is null)
        {
            return;
        }

        for (int index = 0; index < comments.Length; index++)
        {
            Node comment = comments[index];
            string key = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, key + ".node", DescribeNode(comment));
            if (comment.Kind is Kind.JSDocLink or Kind.JSDocLinkCode or Kind.JSDocLinkPlain)
            {
                Node? name = NodeAccessors.Name(comment);
                Emit(lines, key + ".nameNode", DescribeNode(name));
                Emit(lines, key + ".name", DescribeEntityName(name));
                links.Add(new LinkObservation(hostIndex, key, name));
            }
        }
    }

    private static void VerifyGoBoundaryPrecondition(OracleResponse goSnapshot, DifferentialCase item)
    {
        string? resolved = goSnapshot.Lines.FirstOrDefault(line =>
            line.StartsWith("file.0.link.0.resolved\t", StringComparison.Ordinal));
        if (resolved is null || resolved.EndsWith("\tnull", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Go oracle did not resolve the boundary fixture link for '{item.Id}'.");
        }
    }

    private static void VerifyUnsupportedBoundary(OracleRequest request, DifferentialCase item)
    {
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node? host = null;
        void Visit(Node node)
        {
            if (host is null && (node.Flags & NodeFlags.HasJSDoc) != 0)
            {
                host = node;
                return;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return host is not null;
            });
        }

        Visit(file);
        if (host is null)
        {
            throw new InvalidDataException($"Boundary fixture '{item.Id}' has no JSDoc host.");
        }

        VerifyBoundaryFailure(checker, host, item.ExpectedBoundaryToken);
        VerifyBoundaryFailure(checker, host, item.ExpectedBoundaryToken);
    }

    private static void VerifyBoundaryFailure(CheckerApi checker, Node host, string expectedToken)
    {
        try
        {
            checker.CheckSourceElementJSDoc(host);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected NotSupportedException containing '{expectedToken}' for JSDoc boundary.");
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static string DescribeNode(Node? node)
    {
        if (node is null)
        {
            return "null";
        }

        return ((short)node.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
            node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
            node.End().ToString(CultureInfo.InvariantCulture);
    }

    private static string DescribeEntityName(Node? node)
    {
        if (node is null)
        {
            return "null";
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                return ((short)node.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
                    node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                    node.End().ToString(CultureInfo.InvariantCulture) + ":" +
                    EncodeName(NodeAccessors.Text(node));

            case Kind.QualifiedName:
            {
                var qualified = (QualifiedName)node;
                return ((short)node.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
                    node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                    node.End().ToString(CultureInfo.InvariantCulture) + "[" +
                    DescribeEntityName(qualified.Left) + ", " +
                    DescribeEntityName(qualified.Right) + "]";
            }

            default:
                return DescribeNode(node);
        }
    }

    private static string DescribeSymbol(SymbolType? symbol)
    {
        if (symbol is null)
        {
            return "null";
        }

        Node[]? declarations = symbol.Declarations();
        string firstDeclaration = declarations is { Length: > 0 }
            ? DescribeNode(declarations[0])
            : "none";
        return EncodeName(symbol.Name()) + "|" +
            ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
            (declarations is null ? "true" : "false") + "|" +
            (declarations?.Length ?? 0).ToString(CultureInfo.InvariantCulture) + "|" +
            firstDeclaration + "|" +
            DescribeNode(symbol.ValueDeclaration());
    }

    private static string EncodeName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (Rune rune in name.EnumerateRunes())
        {
            if (rune.Value == 0xFE)
            {
                builder.Append("~FE~");
                continue;
            }

            foreach (byte value in Encoding.UTF8.GetBytes(rune.ToString()))
            {
                if (value is >= 0x20 and <= 0x7E && value != '~')
                {
                    builder.Append((char)value);
                }
                else
                {
                    builder.Append('~').Append(value.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
        }

        return builder.ToString();
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + value);

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void CompareSnapshots(string caseId, IReadOnlyList<string> csharp, IReadOnlyList<string> go)
    {
        int count = Math.Max(csharp.Count, go.Count);
        for (int index = 0; index < count; index++)
        {
            string? expected = index < csharp.Count ? csharp[index] : null;
            string? actual = index < go.Count ? go[index] : null;
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"JSDoc snapshot mismatch in case '{caseId}' at observation {index.ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expected ?? "<missing>"}\nGo: {actual ?? "<missing>"}");
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string[] args)
    {
        string? requestedUpstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                requestedUpstream = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckJSDocVerifier [--upstream <tsc/internal>]");
            }
        }

        string upstream = requestedUpstream ?? Path.Combine(
            Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot,
            "upstream",
            "tsc",
            "internal");
        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "program.go")) ||
            !File.Exists(Path.Combine(upstream, "checker", "checker.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory was not found: {upstream}");
        }

        return upstream;
    }

    private static string CreateFixture(string projectRoot, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(projectRoot);
        foreach ((string relativePath, string contents) in files)
        {
            string fullPath = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return projectRoot;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkjsdoc", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkjsdoc", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        File.Copy(oracleHook, backingHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkjsdocoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkjsdoc_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "-overlay", "overlay.json", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
            },
            requestJson);

        OracleResponse[]? responses = JsonSerializer.Deserialize<OracleResponse[]>(output, JsonOptions);
        if (responses is null)
        {
            throw new InvalidDataException("The Go oracle returned an empty response.");
        }

        return [.. responses];
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
