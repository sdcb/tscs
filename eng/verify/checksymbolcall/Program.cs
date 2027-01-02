// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// checker/types.go, checker/utilities.go, binder/binder.go, and parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone real-program differential verifier for
// global Symbol call resolution, unique-symbol freshness, declaration identity,
// computed properties, and diagnostics against the pinned Go checker.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckSymbolCallVerifier;

internal sealed record OracleRequest(
    string Id,
    string Root,
    string MainFile,
    int Occurrence,
    bool AllCalls,
    bool IncludeDiagnostics,
    bool InspectProperties);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Source,
    int Occurrence,
    bool ExpectedUnique,
    bool AllCalls = false,
    bool IncludeSymbolLib = true,
    bool IncludeDiagnostics = true,
    bool InspectProperties = false,
    int[]? ExpectedCodes = null);

internal sealed class CorpusReport
{
    internal string Label = string.Empty;
    internal string Root = string.Empty;
    internal int Files;
    internal int ParseFailures;
    internal int Candidates;
    internal int Compared;
    internal int Skipped;
    internal readonly SortedDictionary<string, int> SkipReasons = new(StringComparer.Ordinal);
    internal readonly List<string> ComparedSamples = new();
}

internal static class Program
{
    private const string SymbolLib = """
        interface SymbolConstructor {
          (description?: any): symbol;
          for(key: any): symbol;
        }
        declare var Symbol: SymbolConstructor;
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            (string upstreamInternal, string? vueRoot, string? honoRoot) = ParseArguments(args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checksymbolcall-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>();
                var requests = new List<OracleRequest>();
                foreach (DifferentialCase item in cases)
                {
                    const string mainFile = "src/main.ts";
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, "curated-" + item.Id.Replace('.', '-')),
                        BuildFixtureFiles(item.Source, mainFile, item.IncludeSymbolLib));
                    var request = new OracleRequest(
                        item.Id,
                        projectRoot.Replace('\\', '/'),
                        mainFile,
                        item.Occurrence,
                        item.AllCalls,
                        item.IncludeDiagnostics,
                        item.InspectProperties);
                    string[] lines;
                    try
                    {
                        lines = RunCSharp(request);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        throw new InvalidDataException(
                            $"C# curated case '{item.Id}' failed: {exception.Message}",
                            exception);
                    }

                    VerifyExpectations(item, lines);
                    csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, lines));
                    requests.Add(request);
                }

                var corpusReports = new List<CorpusReport>();
                if (vueRoot is not null)
                {
                    AddCorpusRequests(
                        repositoryRoot,
                        "vue",
                        vueRoot,
                        fixtureContainer,
                        csharpSnapshots,
                        requests,
                        corpusReports);
                }

                if (honoRoot is not null)
                {
                    AddCorpusRequests(
                        repositoryRoot,
                        "hono",
                        honoRoot,
                        fixtureContainer,
                        csharpSnapshots,
                        requests,
                        corpusReports);
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);

                Console.WriteLine(
                    $"PASS check symbol call: {cases.Length.ToString(CultureInfo.InvariantCulture)} " +
                    $"curated real-program Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations).");
                foreach (CorpusReport report in corpusReports)
                {
                    Console.WriteLine(
                        $"  {report.Label}: files={report.Files.ToString(CultureInfo.InvariantCulture)} " +
                        $"parseFailures={report.ParseFailures.ToString(CultureInfo.InvariantCulture)} " +
                        $"candidates={report.Candidates.ToString(CultureInfo.InvariantCulture)} " +
                        $"compared={report.Compared.ToString(CultureInfo.InvariantCulture)} " +
                        $"skipped={report.Skipped.ToString(CultureInfo.InvariantCulture)}");
                    foreach ((string reason, int count) in report.SkipReasons)
                    {
                        Console.WriteLine($"    skipped {count.ToString(CultureInfo.InvariantCulture)}: {reason}");
                    }

                    foreach (string sample in report.ComparedSamples)
                    {
                        Console.WriteLine("    compared " + sample);
                    }
                }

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
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new("global.constCall", "const id = Symbol();\n", 0, ExpectedUnique: true),
        new("global.forCall", "const id = Symbol.for(\"key\");\n", 0, ExpectedUnique: true),
        new("global.parenthesizedCall", "const id = ((Symbol()));\n", 0, ExpectedUnique: true),
        new("global.explicitAnnotation", "const id: unique symbol = Symbol();\n", 0, ExpectedUnique: true),
        new("global.forExplicitAnnotation", "const id: unique symbol = Symbol.for(\"key\");\n", 0, ExpectedUnique: true),
        new("global.letCall", "let id = Symbol();\n", 0, ExpectedUnique: false),
        new("global.varCall", "var id = Symbol();\n", 0, ExpectedUnique: false),
        new("global.assignmentCall", "let id: symbol;\nid = Symbol();\n", 0, ExpectedUnique: false),
        new("global.returnCall", "function make(): symbol { return Symbol(); }\n", 0, ExpectedUnique: false),
        new("global.directStatement", "Symbol();\n", 0, ExpectedUnique: false),
        new("global.argument", "declare function take(value: symbol): void;\ntake(Symbol());\n", 0, ExpectedUnique: false),
        new("global.nestedDeclaration", "declare function take(value: symbol): void;\nconst id = take(Symbol());\n", 0, ExpectedUnique: false),
        new("global.staticReadonly", "class C { static readonly key = Symbol(); }\n", 0, ExpectedUnique: true),
        new("global.readonlyInstance", "class C { readonly key = Symbol(); }\n", 0, ExpectedUnique: false),
        new("global.staticMutable", "class C { static key = Symbol(); }\n", 0, ExpectedUnique: false),
        new("shadow.parameter", "function f(Symbol: () => symbol) { const id = Symbol(); }\n", 0, ExpectedUnique: false),
        new("shadow.alias", "const alias = Symbol;\nconst id = alias();\n", 0, ExpectedUnique: false, AllCalls: true),
        new("member.method", "interface Holder { Symbol(): symbol; }\ndeclare const holder: Holder;\nconst id = holder.Symbol();\n", 0, ExpectedUnique: false, AllCalls: true),
        new("callee.parenthesized", "const id = (Symbol)();\n", 0, ExpectedUnique: false, AllCalls: true),
        new("callee.parenthesizedFor", "const id = (Symbol.for)(\"key\");\n", 0, ExpectedUnique: false, AllCalls: true),
        new("noGlobal.missing", "const id = Symbol();\n", 0, ExpectedUnique: false, IncludeSymbolLib: false, ExpectedCodes: [2583]),
        new("noGlobal.custom", "declare function makeSymbol(): symbol;\nconst id = makeSymbol();\n", 0, ExpectedUnique: false, AllCalls: true, IncludeSymbolLib: false),
        new("identity.first", "const first = Symbol();\nconst second = Symbol();\n", 0, ExpectedUnique: true),
        new("identity.second", "const first = Symbol();\nconst second = Symbol();\n", 1, ExpectedUnique: true),
        new(
            "property.interfaceObject",
            "const key = Symbol();\ninterface I { [key]: number; }\ntype T = { [key]: string; };\nconst obj = { [key]: true };\n",
            0,
            ExpectedUnique: true,
            InspectProperties: true),
        new(
            "property.direct",
            "const direct = Symbol();\nconst shared = Symbol.for(\"shared\");\ninterface Keys { [direct]: number; [shared]: string; }\n",
            0,
            ExpectedUnique: true,
            InspectProperties: true),
        new(
            "property.forKey",
            "const direct = Symbol();\nconst shared = Symbol.for(\"shared\");\ninterface Keys { [direct]: number; [shared]: string; }\n",
            1,
            ExpectedUnique: true,
            InspectProperties: true),
    ];

    private static Dictionary<string, string> BuildFixtureFiles(
        string source,
        string mainFile,
        bool includeSymbolLib)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tsconfig.json"] = BuildConfig(mainFile, includeSymbolLib),
            [mainFile] = source,
        };
        if (includeSymbolLib)
        {
            files["lib.d.ts"] = SymbolLib;
        }

        return files;
    }

    private static string BuildConfig(string mainFile, bool includeSymbolLib)
    {
        string files = includeSymbolLib
            ? $"[\"lib.d.ts\", \"{mainFile}\"]"
            : $"[\"{mainFile}\"]";
        return "{\n" +
            "  \"compilerOptions\": {\n" +
            "    \"noLib\": true,\n" +
            "    \"strict\": true,\n" +
            "    \"target\": \"es2022\",\n" +
            "    \"module\": \"esnext\",\n" +
            "    \"moduleResolution\": \"bundler\",\n" +
            "    \"noResolve\": true\n" +
            "  },\n" +
            $"  \"files\": {files}\n" +
            "}\n";
    }

    private static string[] RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = FindMainFile(program.SourceFiles(), request.MainFile);
        Node[] calls = CollectCalls(file);
        if (!request.AllCalls)
        {
            calls = [.. calls.Where(IsSymbolCandidate)];
        }

        if (request.Occurrence < 0 || request.Occurrence >= calls.Length)
        {
            throw new InvalidDataException(
                $"Call occurrence {request.Occurrence.ToString(CultureInfo.InvariantCulture)} " +
                $"is out of range for case '{request.Id}' with {calls.Length.ToString(CultureInfo.InvariantCulture)} calls.");
        }

        Node target = calls[request.Occurrence];
        CheckerType first = checker.CheckExpression(target);
        CheckerType second = checker.CheckExpression(target);
        Signature resolved = checker.GetResolvedSignature(target, null, CheckMode.Normal);
        CheckerType returnType = checker.GetReturnTypeOfSignature(resolved);

        Node? parent = WalkUpParenthesizedExpressions(target.Parent);
        bool hasDeclaration = parent is not null &&
            parent.Kind is Kind.VariableDeclaration or Kind.PropertyDeclaration;
        Node? declarationName = hasDeclaration ? NodeAccessors.Name(parent!) : null;
        Symbol? declarationSymbol = hasDeclaration ? NodeAccessors.DeclarationData(parent!)?.Symbol : null;
        CheckerType? declarationType = declarationSymbol is null ? null : checker.GetTypeOfSymbol(declarationSymbol);

        EmitInt(lines, "call.kind", (int)target.Kind);
        byte[] sourceBytes = Encoding.UTF8.GetBytes(file.Text);
        EmitInt(lines, "call.sourceLength", sourceBytes.Length);
        EmitInt(lines, "call.end", target.End());
        EmitInt(lines, "call.pos", target.Pos());
        Emit(lines, "call.text", Convert.ToHexString(sourceBytes[target.Pos()..target.End()]).ToLowerInvariant());
        EmitInt(lines, "call.parent.kind", (int)target.Parent!.Kind);
        EmitInt(lines, "call.parent.pos", target.Parent.Pos());
        DescribeType(lines, "type", first);
        EmitBool(lines, "sameOnRepeat", ReferenceEquals(first, second));
        EmitBool(lines, "sameAsSignatureReturn", ReferenceEquals(first, returnType));
        EmitUInt(lines, "signature.flags", (uint)resolved.FlagsValue);
        DescribeType(lines, "signature.returnType", returnType);

        EmitBool(lines, "declaration.present", hasDeclaration);
        if (hasDeclaration)
        {
            EmitInt(lines, "declaration.kind", (int)parent!.Kind);
            Emit(
                lines,
                "declaration.name",
                declarationName is null ? "-" : Hex(NormalizeName(NodeAccessors.Text(declarationName))));
            EmitBool(lines, "declaration.symbol.nil", declarationSymbol is null);
            if (declarationSymbol is not null)
            {
                Emit(lines, "declaration.symbol.name", Hex(NormalizeName(declarationSymbol.Name())));
                EmitUInt(lines, "declaration.symbol.flags", (uint)declarationSymbol.Flags());
                EmitBool(
                    lines,
                    "declaration.symbol.attachedToType",
                    ReferenceEquals(first.Symbol(), declarationSymbol));
                DescribeType(lines, "declaration.type", declarationType);
                EmitBool(lines, "declaration.type.sameAsCall", ReferenceEquals(declarationType, first));
            }
        }

        if (request.InspectProperties)
        {
            EmitProperties(file, checker, lines);
        }

        if (request.IncludeDiagnostics)
        {
            EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        }

        return [.. lines];
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile("tsconfig.json");
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static SourceFile FindMainFile(SourceFile[] files, string mainFile)
    {
        string suffix = "/" + mainFile.Replace('\\', '/').TrimStart('/');
        foreach (SourceFile file in files)
        {
            string name = file.FileName.AsString().Replace('\\', '/');
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        throw new InvalidDataException($"Main file '{mainFile}' was not found in the Program.");
    }

    private static Node[] CollectCalls(SourceFile file)
    {
        var calls = new List<Node>();
        void Visit(Node node)
        {
            if (node.Kind == Kind.CallExpression)
            {
                calls.Add(node);
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        file.ForEachChild(node =>
        {
            Visit(node);
            return false;
        });
        return [.. calls];
    }

    private static bool IsSymbolCandidate(Node node)
    {
        if (node is not CallExpression call || call.Expression is null)
        {
            return false;
        }

        Node? left = call.Expression;
        if (left.Kind == Kind.PropertyAccessExpression &&
            NodeAccessors.Name(left) is { } name &&
            NodeAccessors.Text(name) == "for")
        {
            left = NodeAccessors.Expression(left);
        }

        return left is { Kind: Kind.Identifier } && NodeAccessors.Text(left) == "Symbol";
    }

    private static Node? WalkUpParenthesizedExpressions(Node? node)
    {
        while (node is not null && node.Kind == Kind.ParenthesizedExpression)
        {
            node = node.Parent;
        }

        return node;
    }

    private static void DescribeType(List<string> lines, string prefix, CheckerType? type)
    {
        if (type is null)
        {
            EmitBool(lines, prefix + ".nil", true);
            return;
        }

        EmitBool(lines, prefix + ".nil", false);
        EmitInt(lines, prefix + ".kind", (byte)type.Kind());
        EmitUInt(lines, prefix + ".flags", (uint)type.Flags());
        EmitUInt(lines, prefix + ".objectFlags", (uint)type.ObjectFlags());
        Emit(
            lines,
            prefix + ".intrinsic",
            (type.Flags() & TypeFlags.Intrinsic) != 0
                ? type.AsIntrinsicType().IntrinsicName()
                : "-");

        Symbol? symbol = type.Symbol();
        EmitBool(lines, prefix + ".symbol.nil", symbol is null);
        Emit(lines, prefix + ".symbol.name", symbol is null ? "-" : Hex(NormalizeName(symbol.Name())));
        EmitUInt(lines, prefix + ".symbol.flags", symbol is null ? 0u : (uint)symbol.Flags());

        bool isUnique = (type.Flags() & TypeFlags.UniqueESSymbol) != 0;
        EmitBool(lines, prefix + ".unique", isUnique);
        if (!isUnique)
        {
            Emit(lines, prefix + ".unique.name", "-");
            EmitBool(lines, prefix + ".unique.nameShape", false);
            EmitBool(lines, prefix + ".unique.nameMatchesSymbol", false);
            return;
        }

        string rawName = type.AsUniqueESSymbolType().Name();
        string symbolName = symbol?.Name() ?? string.Empty;
        Emit(lines, prefix + ".unique.name", Hex(NormalizeName(rawName)));
        bool canonical = symbol is not null && IsCanonicalUniqueName(rawName, symbolName);
        EmitBool(lines, prefix + ".unique.nameShape", canonical);
        EmitBool(lines, prefix + ".unique.nameMatchesSymbol", canonical);
    }

    private static void EmitProperties(SourceFile file, CheckerApi checker, List<string> lines)
    {
        var containers = new List<Node>();
        void Visit(Node node)
        {
            Node[]? members = node.Kind switch
            {
                Kind.InterfaceDeclaration or Kind.TypeLiteral => NodeAccessors.Members(node),
                Kind.ObjectLiteralExpression => NodeAccessors.Properties(node),
                _ => null,
            };
            if (members is not null &&
                members.Any(member => NodeAccessors.Name(member) is { Kind: Kind.ComputedPropertyName }))
            {
                containers.Add(node);
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        file.ForEachChild(node =>
        {
            Visit(node);
            return false;
        });

        EmitInt(lines, "properties.containers", containers.Count);
        for (int containerIndex = 0; containerIndex < containers.Count; containerIndex++)
        {
            Node container = containers[containerIndex];
            string prefix = "properties." + containerIndex.ToString(CultureInfo.InvariantCulture);
            EmitInt(lines, prefix + ".kind", (int)container.Kind);
            if (container.Kind == Kind.ObjectLiteralExpression)
            {
                CheckerType result = checker.CheckExpression(container);
                DescribeType(lines, prefix + ".type", result);
                Symbol[] properties = checker.GetPropertiesOfType(result) ?? [];
                EmitInt(lines, prefix + ".count", properties.Length);
                for (int index = 0; index < properties.Length; index++)
                {
                    Symbol property = properties[index];
                    string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(lines, item + ".key", "-");
                    Emit(lines, item + ".symbol.name", Hex(NormalizeName(property.Name())));
                    EmitUInt(lines, item + ".symbol.flags", (uint)property.Flags());
                    EmitUInt(lines, item + ".symbol.checkFlags", (uint)property.CheckFlags());
                    DescribeType(lines, item + ".nameType", checker.ValueSymbolLinks.Get(property).GetNameType());
                    DescribeType(lines, item + ".type", checker.GetTypeOfSymbol(property));
                }

                continue;
            }

            Symbol? containerSymbol = NodeAccessors.DeclarationData(container)?.Symbol;
            if (containerSymbol is null)
            {
                throw new InvalidOperationException("Computed-property container has no bound symbol.");
            }

            SymbolTable? members = checker.GetMembersOfSymbol(containerSymbol);
            EmitBool(lines, prefix + ".members.nil", members is null);
            if (members is null)
            {
                continue;
            }

            EmitInt(lines, prefix + ".members.count", members.Len());
            int memberIndex = 0;
            foreach ((string key, Symbol? member) in members.All())
            {
                EmitMember(
                    checker,
                    lines,
                    prefix + "." + memberIndex.ToString(CultureInfo.InvariantCulture),
                    key,
                    member);
                memberIndex++;
            }
        }
    }

    private static void EmitMember(
        CheckerApi checker,
        List<string> lines,
        string prefix,
        string key,
        Symbol? symbol)
    {
        Emit(lines, prefix + ".key", Hex(NormalizeName(key)));
        EmitBool(lines, prefix + ".symbol.nil", symbol is null);
        if (symbol is null)
        {
            return;
        }

        Emit(lines, prefix + ".symbol.name", Hex(NormalizeName(symbol.Name())));
        EmitUInt(lines, prefix + ".symbol.flags", (uint)symbol.Flags());
        EmitUInt(lines, prefix + ".symbol.checkFlags", (uint)symbol.CheckFlags());
        DescribeType(lines, prefix + ".nameType", checker.ValueSymbolLinks.Get(symbol).GetNameType());
        DescribeType(lines, prefix + ".type", checker.GetTypeOfSymbol(symbol));
    }

    private static void EmitDiagnostics(
        List<string> lines,
        string prefix,
        Diagnostic[]? diagnostics,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostics is null);
        EmitInt(lines, prefix + ".count", diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return;
        }

        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            EmitBool(lines, item + ".nil", false);
            string fileName = diagnostic.File() is { } file
                ? Normalize(file.FileName.AsString(), normalizeRoot)
                : "-";
            Emit(lines, item + ".file", fileName);
            EmitInt(lines, item + ".code", diagnostic.Code());
            EmitInt(lines, item + ".category", (int)diagnostic.Category());
            EmitInt(lines, item + ".pos", diagnostic.Pos());
            EmitInt(lines, item + ".end", diagnostic.End());
            EmitInt(lines, item + ".len", diagnostic.Len());
            Emit(lines, item + ".key", diagnostic.MessageKey().Value);
            Emit(lines, item + ".text", diagnostic.ToString());
            EmitStrings(lines, item + ".args", diagnostic.MessageArgs());
        }
    }

    private static void AddCorpusRequests(
        string repositoryRoot,
        string label,
        string root,
        string fixtureContainer,
        List<OracleResponse> csharpSnapshots,
        List<OracleRequest> requests,
        List<CorpusReport> reports)
    {
        string fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Corpus root for '{label}' was not found.");
        }

        string manifestPath = Path.Combine(
            repositoryRoot,
            "eng",
            "oracle",
            "parse-corpus",
            "locked-corpus",
            label + ".sha256");
        var files = File.Exists(manifestPath)
            ? LoadLockedCorpusFiles(fullRoot, manifestPath)
            : CollectSourceFiles(fullRoot);
        files.Sort(StringComparer.Ordinal);
        var report = new CorpusReport
        {
            Label = label,
            Root = fullRoot,
            Files = files.Count,
        };
        int fixtureOrdinal = 0;
        foreach (string path in files)
        {
            string source = File.ReadAllText(path);
            RootedFilePath filePath = TsPathUtil.RootedFilePathFromNormalized(path.Replace('\\', '/'));
            SourceFile file = InternalParser.ParseSourceFile(
                new SourceFileParseOptions
                {
                    FileName = filePath,
                    PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
                },
                source,
                path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ? ScriptKind.TSX : ScriptKind.TS);
            if (file.Diagnostics() is { Length: > 0 })
            {
                report.ParseFailures++;
                continue;
            }

            Node[] candidates = [.. CollectCalls(file).Where(IsSymbolCandidate)];
            report.Candidates += candidates.Length;
            if (candidates.Length == 0)
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(fullRoot, path).Replace('\\', '/');
            string mainFile = path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)
                ? "src/main.tsx"
                : path.EndsWith(".mts", StringComparison.OrdinalIgnoreCase)
                    ? "src/main.mts"
                    : path.EndsWith(".cts", StringComparison.OrdinalIgnoreCase)
                        ? "src/main.cts"
                        : "src/main.ts";
            for (int index = 0; index < candidates.Length; index++)
            {
                fixtureOrdinal++;
                string id = label + "/" + relativePath + "#" +
                    index.ToString(CultureInfo.InvariantCulture);
                string projectRoot = CreateFixture(
                    Path.Combine(
                        fixtureContainer,
                        $"corpus-{label}-{fixtureOrdinal.ToString(CultureInfo.InvariantCulture)}"),
                    BuildFixtureFiles(source, mainFile, includeSymbolLib: true));
                var request = new OracleRequest(
                    id,
                    projectRoot.Replace('\\', '/'),
                    mainFile,
                    index,
                    AllCalls: false,
                    IncludeDiagnostics: false,
                    InspectProperties: false);
                try
                {
                    string[] lines = RunCSharp(request);
                    csharpSnapshots.Add(new OracleResponse(id, string.Empty, lines));
                    requests.Add(request);
                    report.Compared++;
                    if (report.ComparedSamples.Count < 12)
                    {
                        report.ComparedSamples.Add(relativePath + "#" + index.ToString(CultureInfo.InvariantCulture));
                    }
                }
                catch (Exception exception) when (
                    exception is NotSupportedException or InvalidOperationException or InvalidCastException)
                {
                    report.Skipped++;
                    string message = exception.Message;
                    int newline = message.IndexOf('\n');
                    if (newline >= 0)
                    {
                        message = message[..newline];
                    }

                    report.SkipReasons[message] = report.SkipReasons.TryGetValue(message, out int count) ? count + 1 : 1;
                }
            }
        }

        reports.Add(report);
    }

    private static List<string> LoadLockedCorpusFiles(string root, string manifestPath)
    {
        string fullRoot = Path.GetFullPath(root);
        string rootPrefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        var files = new List<string>();
        foreach (string line in File.ReadLines(manifestPath))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            int separator = line.IndexOf("  ", StringComparison.Ordinal);
            if (separator <= 0 || separator + 2 >= line.Length)
            {
                throw new InvalidDataException($"Malformed locked corpus manifest line '{line}'.");
            }

            string expectedHash = line[..separator];
            string relativePath = line[(separator + 2)..].Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
            if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Locked corpus source was not found under its root: {relativePath}");
            }

            using FileStream stream = File.OpenRead(fullPath);
            string actualHash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Locked corpus hash mismatch for '{relativePath}'.");
            }

            files.Add(fullPath);
        }

        return files;
    }

    private static List<string> CollectSourceFiles(string directory)
    {
        var files = new List<string>();
        CollectSourceFiles(directory, files);
        return files;
    }

    private static void CollectSourceFiles(string directory, List<string> files)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (file.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".mts", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".cts", StringComparison.OrdinalIgnoreCase))
            {
                files.Add(file);
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            string name = Path.GetFileName(child);
            if (name is "node_modules" or ".git")
            {
                continue;
            }

            CollectSourceFiles(child, files);
        }
    }

    private static void VerifyExpectations(DifferentialCase item, string[] lines)
    {
        string? unique = GetValue(lines, "type.unique");
        string expectedUnique = item.ExpectedUnique ? "true" : "false";
        if (!string.Equals(unique, expectedUnique, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Case '{item.Id}' produced type.unique={unique ?? "<missing>"}, expected {expectedUnique}.");
        }

        if (!string.Equals(GetValue(lines, "sameOnRepeat"), "true", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Case '{item.Id}' did not preserve type identity on repeat check.");
        }

        if (item.ExpectedUnique)
        {
            if (!string.Equals(GetValue(lines, "type.unique.nameShape"), "true", StringComparison.Ordinal) ||
                !string.Equals(GetValue(lines, "type.unique.nameMatchesSymbol"), "true", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Case '{item.Id}' produced a noncanonical unique-symbol name.");
            }

            if (!string.Equals(GetValue(lines, "signature.returnType.unique"), "false", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Case '{item.Id}' did not override the plain signature return type.");
            }
        }

        if (item.InspectProperties)
        {
            int containers = int.Parse(
                GetValue(lines, "properties.containers") ?? "0",
                CultureInfo.InvariantCulture);
            if (containers <= 0)
            {
                throw new InvalidDataException($"Case '{item.Id}' did not inspect any computed property container.");
            }
        }

        int[] expectedCodes = item.ExpectedCodes ?? [];
        int[] actualCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(static parts => parts.Length == 2 &&
                parts[0].StartsWith("diagnostics.", StringComparison.Ordinal) &&
                parts[0].EndsWith(".code", StringComparison.Ordinal))
            .Select(static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .ToArray();
        if (!actualCodes.SequenceEqual(expectedCodes))
        {
            throw new InvalidDataException(
                $"Case '{item.Id}' produced diagnostic codes [{string.Join(',', actualCodes)}], " +
                $"expected [{string.Join(',', expectedCodes)}].");
        }
    }

    private static string? GetValue(IEnumerable<string> lines, string key)
    {
        string prefix = key + "\t";
        foreach (string line in lines)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                return line[prefix.Length..];
            }
        }

        return null;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checksymbolcall", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checksymbolcall", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "checksymbolcall",
            "oracle_compiler_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) ||
            !File.Exists(oracleHook) ||
            !File.Exists(oracleCompilerHook) ||
            !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("A required Go oracle source or upstream go.sum file was not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "go-oracle");
        Directory.CreateDirectory(goDirectory);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checksymbolcalloracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            utf8);
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(overlayDirectory);
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksymbolcall_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(
            upstreamInternal,
            "compiler",
            "zz_tscs_checksymbolcall_oracle.go").Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
                [virtualCompilerHook] = backingCompilerHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(Path.Combine(goDirectory, "overlay.json"), overlayJson, utf8);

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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 180 seconds.");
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

    private static void CompareSnapshots(
        IReadOnlyList<OracleResponse> expectedSnapshots,
        IReadOnlyList<OracleResponse> actualSnapshots)
    {
        if (expectedSnapshots.Count != actualSnapshots.Count)
        {
            throw new InvalidDataException(
                $"C# and Go snapshot counts differ: {expectedSnapshots.Count.ToString(CultureInfo.InvariantCulture)} vs {actualSnapshots.Count.ToString(CultureInfo.InvariantCulture)}.");
        }

        for (int snapshotIndex = 0; snapshotIndex < expectedSnapshots.Count; snapshotIndex++)
        {
            OracleResponse expected = expectedSnapshots[snapshotIndex];
            OracleResponse actual = actualSnapshots[snapshotIndex];
            if (!string.Equals(expected.Id, actual.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Snapshot ID mismatch: C# '{expected.Id}', Go '{actual.Id}'.");
            }

            if (actual.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Max(expected.Lines.Length, actual.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{expected.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitBool(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitUInt(List<string> lines, string key, uint value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitStrings(List<string> lines, string prefix, string[]? values)
    {
        EmitBool(lines, prefix + ".nil", values is null);
        if (values is null)
        {
            return;
        }

        EmitInt(lines, prefix + ".length", values.Length);
        for (int index = 0; index < values.Length; index++)
        {
            Emit(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), values[index]);
        }
    }

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Normalize(string value, string normalizeRoot)
    {
        value = value.Replace('\\', '/');
        string root = normalizeRoot.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }
    }

    private static string NormalizeName(string name)
    {
        const char prefix = '\u00FE';
        if (name.Length >= 2 && name[0] == prefix && name[1] == '@')
        {
            string payload = name[2..];
            int separator = payload.LastIndexOf('@');
            if (separator > 0 && separator + 1 < payload.Length)
            {
                bool numeric = true;
                for (int index = separator + 1; index < payload.Length; index++)
                {
                    if (!char.IsAsciiDigit(payload[index]))
                    {
                        numeric = false;
                        break;
                    }
                }

                if (numeric)
                {
                    payload = payload[..separator];
                }
            }

            return "<unique:" + payload + ">";
        }

        return name;
    }

    private static bool IsCanonicalUniqueName(string rawName, string symbolName)
    {
        const char prefix = '\u00FE';
        if (rawName.Length < 4 || rawName[0] != prefix || rawName[1] != '@')
        {
            return false;
        }

        int separator = rawName.LastIndexOf('@');
        if (separator < 2 ||
            separator + 1 >= rawName.Length ||
            !string.Equals(rawName[2..separator], symbolName, StringComparison.Ordinal))
        {
            return false;
        }

        bool nonZero = false;
        for (int index = separator + 1; index < rawName.Length; index++)
        {
            if (!char.IsAsciiDigit(rawName[index]))
            {
                return false;
            }

            if (rawName[index] != '0')
            {
                nonZero = true;
            }
        }

        return nonZero;
    }

    private static string Hex(string value)
    {
        const char internalMarker = '\u00FE';
        if (!value.Contains(internalMarker))
        {
            return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
        }

        var bytes = new List<byte>(value.Length);
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] != internalMarker)
            {
                continue;
            }

            if (index > start)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[start..index]));
            }

            bytes.Add(0xFE);
            start = index + 1;
        }

        if (start < value.Length)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(value[start..]));
        }

        return Convert.ToHexString(bytes.ToArray()).ToLowerInvariant();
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

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checksymbolcall")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static (string UpstreamInternal, string? VueRoot, string? HonoRoot) ParseArguments(string[] args)
    {
        string? requestedUpstream = null;
        string? vueRoot = NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_SYMBOLCALL_VUE_ROOT"));
        string? honoRoot = NullIfEmpty(Environment.GetEnvironmentVariable("TSCS_SYMBOLCALL_HONO_ROOT"));
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    requestedUpstream = args[++index];
                    break;
                case "--vue-root" when index + 1 < args.Length:
                    vueRoot = args[++index];
                    break;
                case "--hono-root" when index + 1 < args.Length:
                    honoRoot = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown or incomplete argument '{args[index]}'. " +
                        "Usage: CheckSymbolCallVerifier [--upstream <tsc/internal>] " +
                        "[--vue-root <dir>] [--hono-root <dir>]");
            }
        }

        string upstream = requestedUpstream is not null
            ? requestedUpstream
            : Path.Combine(
                Environment.CurrentDirectory,
                "..",
                "upstream",
                "tsc",
                "internal");
        if (requestedUpstream is null &&
            !Directory.Exists(upstream) &&
            Directory.Exists(Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal")))
        {
            upstream = Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal");
        }

        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "program.go")) ||
            !File.Exists(Path.Combine(upstream, "checker", "checker.go")))
        {
            throw new DirectoryNotFoundException($"Upstream internal directory was not found: {upstream}");
        }

        return (upstream, vueRoot, honoRoot);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
