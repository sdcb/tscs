// Apache-2.0 modifications: independent verifier for the import/export declaration slices and their Go oracle.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ImportsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly Fixture[] Fixtures =
    [
        new("side-effect", "import \"./side-effect\";"),
        new("default", "import value from \"./module\";"),
        new("named-single", "import { alpha } from \"./module\";"),
        new("named-keyword-property", "import { default as fallback } from \"./module\";"),
        new("named-multiple", "import { alpha, beta as gamma, delta } from \"./module\";"),
        new("named-trailing-comma", "import { alpha, bravo, } from \"./module\";"),
        new("named-empty", "import {} from \"./empty\";"),
        new("namespace", "import * as namespaceValue from \"./module\";"),
        new("default-and-named", "import primary, { alpha as beta } from \"./module\";"),
        new("default-and-namespace", "import primary, * as ns from \"./module\";"),
        new("type-default", "import type DefaultType from \"./types\";"),
        new("type-named", "import type { Alpha, Beta as B } from \"./types\";"),
        new("type-namespace", "import type * as Types from \"./types\";"),
        new("type-as-default-binding", "import type from \"./module\";"),
        new("type-specifier-plain", "import { type } from \"./module\";"),
        new("type-specifier-modifier", "import { type Alpha } from \"./module\";"),
        new("type-specifier-mixed", "import { type Alpha, Beta, type Gamma as G } from \"./module\";"),
        new("type-specifier-as-only", "import { type as } from \"./module\";"),
        new("type-specifier-as-as", "import { type as as } from \"./module\";"),
        new("type-specifier-as-as-as", "import { type as as as } from \"./module\";"),
        new("type-specifier-alias", "import { type as Alpha } from \"./module\";"),
        new("string-export-name", "import { \"not an identifier\" as localName } from \"./module\";"),
        new("type-string-export-name", "import { type \"not an identifier\" as localName } from \"./module\";"),
        new("utf8-bindings", "import café, { 你好 as 世界, β } from \"./模块.js\";"),
        new("leading-utf8-comment", "/* 前置 */\nimport { α as β } from \"./模块\";"),
        new("jsdoc-deprecated", "/** @deprecated */\nimport Legacy from \"./legacy\";"),
        new("await-binding-state", "import await from \"./await\";"),
        new("phase-source-binding", "import source a from \"./a.wasm\";"),
        new("phase-source-from-binding", "import source from from \"./module.js\";"),
        new("phase-source-ordinary", "import source from \"./module.js\";"),
        new("phase-source-default-named", "import source, { value } from \"./module.js\";"),
        new("phase-defer-namespace", "import defer * as ns from \"./module\";"),
        new("phase-defer-from-binding", "import defer from from \"./module\";"),
        new("escaped-source-binding", "import s\\u006furce from \"./module.js\";"),
        new("escaped-defer-binding", "import d\\u0065fer from \"./module.js\";"),
        new("asi-eof", "import { alpha } from \"./module\"\n"),
        new("single-quotes-escapes", "import { \"a\\\"b\" as local } from './mod\\'ule';"),
        new("comments-trivia", "import /*a*/ { alpha /*b*/, beta } /*c*/ from /*d*/ \"./module\" /*e*/; // tail\n"),
        new("export-modifier", "export import value from \"./module\";"),
        new("ambient-modifier", "declare import value from \"./module\";"),
        Export("export-named-local", "export { alpha };"),
        Export("export-named-alias", "export { alpha as beta, gamma };"),
        Export("export-named-empty", "export {};"),
        Export("export-named-trailing-comma", "export { alpha, bravo, };"),
        Export("export-named-from", "export { alpha, beta as gamma } from \"./module\";"),
        Export("export-named-keyword-alias", "export { default as fallback } from \"./module\";"),
        Export("export-named-keyword-local", "export { default };"),
        Export("export-named-from-identifier", "export { from } from \"./module\";"),
        Export("export-string-alias", "export { alpha as \"not an identifier\" } from \"./module\";"),
        Export("export-string-property", "export { \"not an identifier\" as local } from \"./module\";"),
        Export("export-string-both", "export { \"left name\" as \"right name\" } from \"./module\";"),
        Export("export-type-named-local", "export type { Alpha, Beta as B };"),
        Export("export-type-named-from", "export type { Alpha } from \"./types\";"),
        Export("export-star", "export * from \"./module\";"),
        Export("export-star-as", "export * as namespaceValue from \"./module\";"),
        Export("export-star-as-string", "export * as \"string name\" from \"./module\";"),
        Export("export-type-star", "export type * from \"./types\";"),
        Export("export-type-star-as", "export type * as Types from \"./types\";"),
        Export("export-type-specifier-mixed", "export { type Alpha, Beta, type Gamma as G };"),
        Export("export-type-specifier-disambiguation", "export { type as as as } from \"./module\";"),
        Export("export-type-specifier-string", "export { type \"not an identifier\" as local } from \"./module\";"),
        Export("export-utf8", "/* 导出 */\nexport { café as 世界 } from \"./模块\";"),
        Export("export-jsdoc-declaration", "/** @deprecated */\nexport { value };"),
        Export("export-jsdoc-specifier", "export { /** @deprecated */ value };"),
        Export("export-comments", "export /*a*/ { alpha /*b*/, beta as gamma } /*c*/ from /*d*/ \"./module\" /*e*/; // tail\n"),
        Export("export-asi-eof", "export { alpha } from \"./module\"\n"),
        Export("export-under-ambient", "declare export { value };"),
        Export("export-namespace-declaration", "export as namespace Foo;"),
        Export("export-namespace-declaration-jsdoc", "/** @deprecated */\nexport as namespace Legacy;"),
        new("js-default", "import value from \"./module.js\";", ScriptKind.JS),
        new("js-export", "export { value };", ScriptKind.JS, ParsedStatementKind.Export),
    ];

    private static Fixture Export(string name, string source)
    {
        return new Fixture(name, source, ScriptKind.TS, ParsedStatementKind.Export);
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<CSharpResult> csharpResults = VerifyCSharpFixtures();
            List<OracleResponse> oracleResults = await RunGoOracleAsync(options, Fixtures);
            VerifyOracleResults(csharpResults, oracleResults);
            VerifyStartAwaitStateIsRestored();
            VerifyUnsupportedPaths();

            await Console.Out.WriteLineAsync(
                $"PASS imports/exports: {Fixtures.Length} ASTs matched the locked Go parser; UTF-8 offsets, flags, parent links, await-state restoration, and explicit unsupported paths verified.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static List<CSharpResult> VerifyCSharpFixtures()
    {
        List<CSharpResult> results = new(Fixtures.Length);
        foreach (Fixture fixture in Fixtures)
        {
            var parser = new Parser();
            parser.InitializeState(fixture.Source, fixture.ScriptKind);
            parser.NextToken();
            WireVerificationDelegates(parser);

            Node statement = fixture.StatementKind == ParsedStatementKind.Export
                ? parser.ParseExportDeclaration()
                : parser.ParseImportDeclaration();
            bool expectedRootKind = fixture.StatementKind == ParsedStatementKind.Export
                ? statement.Kind is Kind.ExportDeclaration or Kind.NamespaceExportDeclaration
                : statement.Kind == Kind.ImportDeclaration;
            Require(expectedRootKind, $"{fixture.Name}: root kind");
            Require(statement.Parent is null, $"{fixture.Name}: standalone root parent");
            Require(parser.Token == Kind.EndOfFile, $"{fixture.Name}: parser must end at EOF");
            int utf8Length = Encoding.UTF8.GetByteCount(fixture.Source);
            Require(parser.Scanner.TokenStart() == utf8Length, $"{fixture.Name}: EOF UTF-8 position");
            Require(!parser.StatementHasAwaitIdentifier, $"{fixture.Name}: await-identifier state restoration");
            results.Add(new CSharpResult(fixture, Capture(statement, fixture.Name)));
        }

        return results;
    }

    private static void WireVerificationDelegates(Parser parser)
    {
        parser.CheckJSSyntaxDelegate = CheckJSSyntaxForVerification;
    }

    private static Node CheckJSSyntaxForVerification(Parser parser, Node node)
    {
        switch (node.Kind)
        {
            case Kind.ImportDeclaration:
                if (node is ImportDeclaration
                {
                    Modifiers: null,
                    Attributes: null,
                    ImportClause: ImportClause
                    {
                        PhaseModifier: Kind.Unknown,
                        Name: Identifier,
                        NamedBindings: null,
                    },
                })
                {
                    return node;
                }

                throw new InvalidOperationException(
                    "The JavaScript verification hook only certifies the fixture's plain default import; any other shape requires the real CheckJSSyntax slice.");
            case Kind.ImportSpecifier:
                throw new InvalidOperationException(
                    "The JavaScript verification hook does not certify named import specifiers; use the real CheckJSSyntax slice.");
            case Kind.ExportDeclaration:
                if (node is ExportDeclaration
                {
                    Modifiers: null,
                    IsTypeOnly: false,
                    ExportClause: NamedExports,
                    ModuleSpecifier: null,
                    Attributes: null,
                })
                {
                    return node;
                }

                throw new InvalidOperationException(
                    "The JavaScript verification hook only certifies the fixture's plain local named export; any other shape requires the real CheckJSSyntax slice.");
            case Kind.ExportSpecifier:
                if (node is ExportSpecifier
                {
                    IsTypeOnly: false,
                    PropertyName: null,
                    Name: Identifier,
                })
                {
                    return node;
                }

                throw new InvalidOperationException(
                    "The JavaScript verification hook only certifies a plain local export specifier; any other shape requires the real CheckJSSyntax slice.");
        }

        throw new InvalidOperationException($"Unexpected node kind for JavaScript import verification: {node.Kind}.");
    }

    private static Snapshot Capture(Node node, string fixtureName)
    {
        string? text = node switch
        {
            Identifier identifier => identifier.Text,
            StringLiteral stringLiteral => stringLiteral.Text,
            _ => null,
        };
        int tokenFlags = node is StringLiteral literal ? (int)literal.TokenFlags : 0;
        int phaseModifier = node is ImportClause clause ? (short)clause.PhaseModifier : 0;
        bool isTypeOnly = NodeAccessors.IsTypeOnly(node);

        ListSnapshot? listLoc = null;
        if (node is NamedImports or NamedExports)
        {
            NodeList? elements = node switch
            {
                NamedImports namedImports => namedImports.Elements,
                NamedExports namedExports => namedExports.Elements,
                _ => null,
            };
            if (elements is null)
            {
                throw new InvalidOperationException($"{fixtureName}: named list Elements is missing");
            }

            listLoc = new ListSnapshot(
                elements.Pos(),
                elements.End(),
                elements.Nodes?.Length ?? 0,
                elements.Nodes is null);
        }

        List<Snapshot> children = [];
        node.ForEachChild(child =>
        {
            Require(
                ReferenceEquals(child.Parent, node),
                $"{fixtureName}: child {child.Kind} does not point to its parent {node.Kind}");
            children.Add(Capture(child, fixtureName));
            return false;
        });

        return new Snapshot
        {
            Kind = (int)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = unchecked((int)(uint)node.Flags),
            Text = text,
            TokenFlags = tokenFlags,
            PhaseModifier = phaseModifier,
            IsTypeOnly = isTypeOnly,
            ListLoc = listLoc,
            Children = children,
        };
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(Options options, Fixture[] fixtures)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-imports-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = options.TscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/importsverify\n\n",
                "go 1.27\n\n",
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n",
                "replace github.com/microsoft/TypeScript/tsc => ",
                JsonSerializer.Serialize(replacedPath),
                "\n");
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(
                Path.Combine(options.TscRoot, "go.sum"),
                Path.Combine(temporaryDirectory, "go.sum"),
                overwrite: true);
            File.Copy(
                options.OracleSourcePath,
                Path.Combine(temporaryDirectory, "main.go"),
                overwrite: true);

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "imports-oracle.exe" : "imports-oracle");
            ProcessResult build = await RunProcessAsync(
                goExecutable,
                ["build", "-mod=mod", "-trimpath", "-o", oracleBinary, "."],
                temporaryDirectory,
                environment,
                standardInput: null,
                timeoutMilliseconds: 120_000);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle build failed (exit {build.ExitCode}).\n{build.StandardOutput}\n{build.StandardError}");
            }

            object[] requests = fixtures.Select(fixture => new
            {
                name = fixture.Name,
                source = fixture.Source,
                scriptKind = fixture.ScriptKind == ScriptKind.JS ? "JS" : "TS",
            }).ToArray<object>();
            string input = JsonSerializer.Serialize(requests, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                input,
                timeoutMilliseconds: 60_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle run failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned no JSON response.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput);
        }

        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"Process '{fileName}' exceeded {timeoutMilliseconds} ms.");
        }

        return new ProcessResult(
            process.ExitCode,
            await outputTask,
            await errorTask);
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        List<string> moduleCaches = [];
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void VerifyOracleResults(List<CSharpResult> csharpResults, List<OracleResponse> oracleResults)
    {
        Require(oracleResults.Count == csharpResults.Count, "oracle result count");
        for (int index = 0; index < csharpResults.Count; index++)
        {
            CSharpResult csharp = csharpResults[index];
            OracleResponse oracle = oracleResults[index];
            if (oracle.StatementCount != 1)
            {
                throw new InvalidOperationException(
                    $"{csharp.Fixture.Name}: expected one upstream statement, got {oracle.StatementCount}.");
            }

            if (oracle.DiagnosticCodes.Length != 0)
            {
                throw new InvalidOperationException(
                    $"{csharp.Fixture.Name}: upstream reported parser diagnostics: {string.Join(',', oracle.DiagnosticCodes)}.");
            }

            Snapshot oracleSnapshot = oracle.Statement
                ?? throw new InvalidOperationException($"{csharp.Fixture.Name}: upstream statement is null.");
            string csharpJson = JsonSerializer.Serialize(csharp.Snapshot, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleSnapshot, JsonOptions);
            JsonNode? csharpNode = JsonNode.Parse(csharpJson);
            JsonNode? oracleNode = JsonNode.Parse(oracleJson);
            if (!JsonNode.DeepEquals(csharpNode, oracleNode))
            {
                throw new InvalidOperationException(
                    $"{csharp.Fixture.Name}: AST mismatch.\nC#: {csharpJson}\nGo: {oracleJson}");
            }
        }
    }

    private static void VerifyStartAwaitStateIsRestored()
    {
        var parser = new Parser();
        parser.InitializeState("import value from \"./module\";", ScriptKind.TS);
        parser.StatementHasAwaitIdentifier = true;
        parser.NextToken();
        WireVerificationDelegates(parser);
        Node statement = parser.ParseImportDeclaration();
        Require(statement.Kind == Kind.ImportDeclaration, "await-state fixture node");
        Require(parser.StatementHasAwaitIdentifier, "pre-existing await-identifier state must be restored");
        Require(parser.Token == Kind.EndOfFile, "await-state fixture EOF");

        var exportParser = new Parser();
        exportParser.InitializeState("export { value };", ScriptKind.TS);
        exportParser.StatementHasAwaitIdentifier = true;
        exportParser.NextToken();
        WireVerificationDelegates(exportParser);
        Node exportStatement = exportParser.ParseExportDeclaration();
        Require(exportStatement.Kind == Kind.ExportDeclaration, "export await-state fixture node");
        Require(exportParser.StatementHasAwaitIdentifier, "export pre-existing await-identifier state must be restored");
        Require(exportParser.Token == Kind.EndOfFile, "export await-state fixture EOF");
    }

    private static void VerifyUnsupportedPaths()
    {
        ExpectUnsupported(
            "named import missing comma through real list",
            "import { alpha beta } from \"./module\";",
            _ => { },
            "Parser diagnostics are not integrated yet");
        ExpectUnsupported(
            "missing semicolon through real terminator",
            "import value from \"./module\" trailing",
            _ => { },
            "Parser diagnostics are not integrated yet");
        ExpectUnsupported(
            "import equals",
            "import value = require(\"./module\");",
            _ => { },
            "Import-equals");
        ExpectUnsupported(
            "import attributes",
            "import value from \"./module\" with { type: \"json\" };",
            _ => { },
            "Import attributes");
        ExpectUnsupported(
            "import assertions",
            "import value from \"./module\" assert { type: \"json\" };",
            _ => { },
            "Import assertion");
        ExpectUnsupported(
            "expression module specifier",
            "import value from getModule();",
            _ => { },
            "ParseExpressionDelegate");
        ExpectUnsupported(
            "eager JavaScript/JSDoc handling",
            "/** @see other */\nimport value from \"./module\";",
            _ => { },
            "WithJSDocDelegate");
        ExpectUnsupported(
            "export declaration missing comma through real list",
            "export { alpha beta };",
            _ => { },
            "Parser diagnostics are not integrated yet",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export declaration missing semicolon through real terminator",
            "export { alpha } trailing",
            _ => { },
            "Parser diagnostics are not integrated yet",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export default assignment",
            "export default value;",
            _ => { },
            "Export assignments",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export equals assignment",
            "export = value;",
            _ => { },
            "Export assignments",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export type alias outside declarations slice",
            "export type Alias = string;",
            _ => { },
            "Only export declarations",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export attributes",
            "export { value } from \"./module\" with { type: \"json\" };",
            _ => { },
            "Import attributes",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export assertions",
            "export * from \"./module\" assert { type: \"json\" };",
            _ => { },
            "Import assertion",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export expression module specifier",
            "export { value } from getModule();",
            _ => { },
            "ParseExpressionDelegate",
            ParsedStatementKind.Export);
        ExpectUnsupported(
            "export eager JSDoc handling",
            "/** @see other */\nexport { value };",
            _ => { },
            "WithJSDocDelegate",
            ParsedStatementKind.Export);

        var jsParser = new Parser();
        jsParser.InitializeState("import type { Alpha } from \"./module\";", ScriptKind.JS);
        jsParser.NextToken();
        ExpectNotSupported(() => jsParser.ParseImportDeclaration(), "CheckJSSyntaxDelegate");

        var jsExportParser = new Parser();
        jsExportParser.InitializeState("export type { Alpha };", ScriptKind.JS);
        jsExportParser.NextToken();
        ExpectNotSupported(() => jsExportParser.ParseExportDeclaration(), "CheckJSSyntaxDelegate");
    }

    private static void ExpectUnsupported(
        string name,
        string source,
        Action<Parser> configure,
        string expectedMessageFragment,
        ParsedStatementKind statementKind = ParsedStatementKind.Import)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        configure(parser);
        try
        {
            if (statementKind == ParsedStatementKind.Export)
            {
                parser.ParseExportDeclaration();
            }
            else
            {
                parser.ParseImportDeclaration();
            }
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessageFragment, StringComparison.Ordinal))
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"{name}: expected NotSupportedException containing '{expectedMessageFragment}', got {exception.GetType().Name}: {exception.Message}");
        }

        throw new InvalidOperationException(
            $"{name}: expected explicit NotSupportedException containing '{expectedMessageFragment}'.");
    }

    private static void ExpectNotSupported(Action action, string expectedMessageFragment)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessageFragment, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Expected explicit NotSupportedException containing '{expectedMessageFragment}'.");
    }

    private static Options ParseOptions(string[] args)
    {
        string upstream = Path.Combine(".reference", "TypeScript", "tsc", "internal");
        string oracle = Path.Combine("eng", "verify", "imports", "oracle", "main.go");
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length:
                    oracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <main.go>]");
            }
        }

        string internalDirectory = Path.GetFullPath(upstream);
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")),
            $"Upstream parser source not found under '{internalDirectory}'.");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve tsc module root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream go.mod was not found.");
        Require(File.Exists(Path.Combine(tscRoot, "go.sum")), "Upstream go.sum was not found.");
        string oracleSourcePath = Path.GetFullPath(oracle);
        Require(File.Exists(oracleSourcePath), $"Go oracle source not found at '{oracleSourcePath}'.");
        return new Options(tscRoot, oracleSourcePath);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private enum ParsedStatementKind
    {
        Import,
        Export,
    }

    private sealed record Fixture(
        string Name,
        string Source,
        ScriptKind ScriptKind = ScriptKind.TS,
        ParsedStatementKind StatementKind = ParsedStatementKind.Import);

    private sealed record CSharpResult(Fixture Fixture, Snapshot Snapshot);

    private sealed record Options(string TscRoot, string OracleSourcePath);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class Snapshot
    {
        public int Kind { get; init; }

        public int Pos { get; init; }

        public int End { get; init; }

        public int Flags { get; init; }

        public string? Text { get; init; }

        public int TokenFlags { get; init; }

        public int PhaseModifier { get; init; }

        public bool IsTypeOnly { get; init; }

        public ListSnapshot? ListLoc { get; init; }

        public List<Snapshot> Children { get; init; } = [];
    }

    private sealed record ListSnapshot(int Pos, int End, int Count, bool NodesNull);

    private sealed class OracleResponse
    {
        public Snapshot? Statement { get; init; }

        public int StatementCount { get; init; }

        public int[] DiagnosticCodes { get; init; } = [];
    }
}
