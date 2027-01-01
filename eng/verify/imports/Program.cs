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
using TypeScriptCS.TsPath;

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
        new("import-attributes-default", "import data from \"./data.json\" with { type: \"json\" };"),
        new("import-attributes-named-multiline", "import { a, b as c } from \"./module\" with {\n  type: \"json\",\n  \"resolution-mode\": \"import\"\n};"),
        new("import-attributes-empty", "import value from \"./module\" with {};"),
        new("import-attributes-trailing-comma", "import value from \"./module\" with { type: \"json\", };"),
        new("import-attributes-side-effect", "import \"./module\" with { type: \"json\" };"),
        new("import-attributes-type-only", "import type { Shape } from \"./types\" with { \"resolution-mode\": \"import\" };"),
        new("import-attributes-linebreak", "import value from \"./module\"\nwith { type: \"json\" };"),
        new("import-attributes-expression-value", "import value from \"./module\" with { type: mode, count: 1 };"),
        new("import-attributes-utf8", "import data from \"./数据.json\" with { 类型: \"json\", \"完整性\": \"sha384\" };"),
        new("eager-jsdoc-import", "/** @see other */\nimport value from \"./module\";", EagerJSDoc: true),
        new("ts-eager-jsdoc-import-attributes", "/**\n * @see other\n * @import { Foo } from \"./types.js\" with { type: \"json\" }\n */\nimport value from \"./module\";", EagerJSDoc: true),
        new("ts-eager-jsdoc-import-attributes-namespace", "/**\n * @see other\n * @import * as Types from \"./types.js\" with { \"resolution-mode\": \"import\", type: \"json\" }\n */\nimport value from \"./module\";", EagerJSDoc: true),
        new("ts-eager-jsdoc-import-attributes-default", "/**\n * @see other\n * @import Default from \"./types.js\" with { type: \"json\" }\n */\nimport value from \"./module\";", EagerJSDoc: true),
        new("ts-eager-jsdoc-import-assert-comment", "/** @import { Foo } from \"./types.js\" assert { type: \"json\" }\n * @see other\n */\nimport value from \"./module\";", EagerJSDoc: true),
        new("export-modifier", "export import value from \"./module\";"),
        new("ambient-modifier", "declare import value from \"./module\";"),
        new("import-equals-require", "import value = require(\"./module\");"),
        new("import-equals-type-require", "import type Value = require(\"./module\");"),
        new("import-equals-type-name", "import type = require(\"./module\");"),
        new("import-equals-entity", "import alias = Namespace.Member;"),
        new("import-equals-simple-entity", "import alias = Namespace;"),
        new("import-equals-await", "import await = require(\"./module\");"),
        new("import-equals-jsdoc", "/** @deprecated */\nimport value = require(\"./module\");"),
        new("import-equals-asi", "import value = require(\"./module\")\n"),
        new("import-equals-require-expression", "import value = require(getModule());"),
        new("import-expression-specifier", "import value from getModule();"),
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
        Export("eager-jsdoc-export", "/** @see other */\nexport { value };", eagerJSDoc: true),
        Export("export-comments", "export /*a*/ { alpha /*b*/, beta as gamma } /*c*/ from /*d*/ \"./module\" /*e*/; // tail\n"),
        Export("export-asi-eof", "export { alpha } from \"./module\"\n"),
        Export("export-under-ambient", "declare export { value };"),
        Export("export-namespace-declaration", "export as namespace Foo;"),
        Export("export-namespace-declaration-jsdoc", "/** @deprecated */\nexport as namespace Legacy;"),
        Export("export-default-identifier", "export default value;"),
        Export("export-default-literal", "export default 1;"),
        Export("export-default-binary", "export default left + right;"),
        Export("export-default-parenthesized", "export default (left + right);"),
        Export("export-default-await", "export default await value;"),
        Export("export-default-jsdoc", "/** @deprecated */\nexport default value;"),
        Export("export-default-comments", "export /*a*/ default /*b*/ value /*c*/; // tail\n"),
        Export("export-default-asi-eof", "export default value\n"),
        Export("export-default-ambient", "declare export default value;"),
        Export("export-equals-identifier", "export = value;"),
        Export("export-equals-member", "export = Namespace.Member;"),
        Export("export-equals-binary", "export = left + right;"),
        Export("export-equals-await", "export = await value;"),
        Export("export-equals-jsdoc", "/** @deprecated */\nexport = value;"),
        Export("export-equals-asi-eof", "export = value\n"),
        Export("export-expression-specifier", "export { value } from getModule();"),
        Export("export-attributes-named", "export { default } from \"./module\" with { type: \"json\" };"),
        Export("export-attributes-star", "export * as ns from \"./module\" with { type: \"json\" };"),
        Export("export-attributes-type", "export type { Shape } from \"./types\" with { \"resolution-mode\": \"import\" };"),
        Export("export-attributes-multiline", "export * from \"./module\" with {\n  type: \"json\",\n  \"resolution-mode\": \"import\",\n};"),
        Export("export-attributes-empty", "export {} from \"./module\" with {};"),
        Export("export-attributes-utf8", "export { café } from \"./模块\" with { 类型: \"json\" };"),
        new("js-default", "import value from \"./module.js\";", ScriptKind.JS),
        new("js-export", "export { value };", ScriptKind.JS, ParsedStatementKind.Export),
        new("js-export-default", "export default value;", ScriptKind.JS, ParsedStatementKind.Export),
        new("js-import-type", "import type { Alpha } from \"./module\";", ScriptKind.JS, ParsedStatementKind.Import),
        new("js-export-type", "export type { Alpha };", ScriptKind.JS, ParsedStatementKind.Export),
        new("js-export-equals", "export = value;", ScriptKind.JS, ParsedStatementKind.Export),
        new("js-import-equals", "import value = require(\"./module\");", ScriptKind.JS, ParsedStatementKind.Import),
        new("js-eager-jsdoc-import", "/** docs */\nimport value from \"./module.js\";", ScriptKind.JS, EagerJSDoc: true),
        new("js-eager-jsdoc-export", "/** docs */\nexport { value };", ScriptKind.JS, ParsedStatementKind.Export, EagerJSDoc: true),
        new(
            "js-eager-jsdoc-diagnostic",
            "/** @type {string}\n * @type {number}\n */\nimport value from \"./module.js\";",
            ScriptKind.JS,
            EagerJSDoc: true),
        new("js-import-attributes", "import data from \"./data.json\" with { type: \"json\" };", ScriptKind.JS),
        new("js-export-attributes", "export { value } from \"./module\" with { type: \"json\" };", ScriptKind.JS, ParsedStatementKind.Export),
        new(
            "js-jsdoc-import-attributes-side-effect",
            "/** @import \"./types.js\" with { type: \"json\" } */\nvalue;",
            ScriptKind.JS,
            ParsedStatementKind.Expression,
            EagerJSDoc: true),
        new(
            "js-jsdoc-import-attributes-side-effect-multiline",
            "/**\n * @import \"./types.js\" with { \"resolution-mode\": \"import\", type: \"json\" }\n */\nvalue;",
            ScriptKind.JS,
            ParsedStatementKind.Expression,
            EagerJSDoc: true),
    ];

    private static readonly Fixture[] RecoveryFixtures =
    [
        new("recovery-import-missing-comma", "import { alpha beta } from \"./module\";"),
        new("recovery-import-double-comma", "import { alpha, , beta } from \"./module\";"),
        new("recovery-import-missing-semicolon", "import value from \"./module\" trailing"),
        new("recovery-import-string-binding", "import { \"local name\" } from \"./module\";"),
        new("recovery-import-reserved-binding", "import { default } from \"./module\";"),
        new("recovery-export-missing-comma", "export { alpha beta };"),
        new("recovery-export-double-comma", "export { alpha, , beta };"),
        new("recovery-export-missing-semicolon", "export { alpha } trailing"),
        new("recovery-export-missing-from-string", "export { alpha } \"./module\";"),
        new("recovery-export-star-missing-from", "export * \"./module\";"),
        new("recovery-import-three-without-commas", "import { alpha beta gamma } from \"./module\";"),
        new("recovery-export-three-without-commas", "export { alpha beta gamma };"),
        new("recovery-multiple-statements-utf8", "/* 前置 */\nimport { alpha beta } from \"./one\";\nexport { gamma delta };\n"),
        new("recovery-import-assertion", "import value from \"./module\" assert { type: \"json\" };"),
        new("recovery-export-assertion", "export { value } from \"./module\" assert { type: \"json\" };"),
        new("recovery-import-attribute-missing-colon", "import value from \"./module\" with { type \"json\" };"),
        new("recovery-export-attribute-missing-brace", "export { value } from \"./module\" with { type: \"json\";"),
    ];

    private static Fixture Export(string name, string source, bool eagerJSDoc = false)
    {
        return new Fixture(name, source, ScriptKind.TS, ParsedStatementKind.Export, eagerJSDoc);
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<CSharpResult> csharpResults = VerifyCSharpFixtures();
            Fixture[] oracleFixtures = [.. Fixtures, .. RecoveryFixtures];
            List<OracleResponse> oracleResults = await RunGoOracleAsync(options, oracleFixtures);
            List<OracleResponse> fixtureResults = oracleResults.Take(Fixtures.Length).ToList();
            List<OracleResponse> recoveryResults = oracleResults.Skip(Fixtures.Length).ToList();
            VerifyOracleResults(csharpResults, fixtureResults);
            VerifyRealEntryDiagnostics(Fixtures, fixtureResults);
            VerifyRecoveryFixtures(RecoveryFixtures, recoveryResults);
            VerifyStartAwaitStateIsRestored();
            VerifyUnsupportedPaths();

            await Console.Out.WriteLineAsync(
                $"PASS imports/exports: {Fixtures.Length} ASTs, {RecoveryFixtures.Length} diagnostic recovery cases, JavaScript diagnostics, eager JSDoc nodes/diagnostics, import/export attributes, and JSDoc import attributes matched the locked Go parser; UTF-8 offsets, flags, parent links, await-state restoration, and explicit unsupported paths verified.");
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

            Node statement = fixture.StatementKind switch
            {
                ParsedStatementKind.Export => parser.ParseExportDeclaration(),
                ParsedStatementKind.Expression => parser.ParseExpressionOrLabeledStatement(),
                _ => parser.ParseImportDeclaration(),
            };
            bool expectedRootKind = fixture.StatementKind switch
            {
                ParsedStatementKind.Export =>
                    statement.Kind is Kind.ExportDeclaration or Kind.NamespaceExportDeclaration or Kind.ExportAssignment,
                ParsedStatementKind.Expression => statement.Kind == Kind.ExpressionStatement,
                _ => statement.Kind is Kind.ImportDeclaration or Kind.ImportEqualsDeclaration,
            };
            Require(expectedRootKind, $"{fixture.Name}: root kind");
            Require(statement.Parent is null, $"{fixture.Name}: standalone root parent");
            Require(parser.Token == Kind.EndOfFile, $"{fixture.Name}: parser must end at EOF");
            int utf8Length = Encoding.UTF8.GetByteCount(fixture.Source);
            Require(parser.Scanner.TokenStart() == utf8Length, $"{fixture.Name}: EOF UTF-8 position");
            Require(!parser.StatementHasAwaitIdentifier, $"{fixture.Name}: await-identifier state restoration");
            Require(parser.ParseDiagnostics.Count == 0, $"{fixture.Name}: valid fixture recorded parse diagnostics");
            int expectedJSDocInfoCount = fixture.EagerJSDoc ? 1 : 0;
            Require(
                parser.JSDocInfoCount == expectedJSDocInfoCount,
                $"{fixture.Name}: expected {expectedJSDocInfoCount} JSDoc attachment entries, got {parser.JSDocInfoCount}");
            DiagnosticSnapshot[]? jsDocDiagnostics = SnapshotJSDocDiagnostics(parser.JSDocDiagnostics);
            if (fixture.Name == "js-eager-jsdoc-diagnostic")
            {
                Require(
                    jsDocDiagnostics is { Length: > 0 },
                    $"{fixture.Name}: expected an eager JSDoc diagnostic");
            }

            Snapshot[]? jsDocs = null;
            if (fixture.EagerJSDoc)
            {
                SourceFile file = Parser.ParseSourceFile(
                    CreateParseOptions(fixture.ScriptKind),
                    fixture.Source,
                    fixture.ScriptKind);
                Node[] sourceStatements = file.Statements?.Nodes ?? [];
                Require(sourceStatements.Length == 1, $"{fixture.Name}: eager JSDoc source-file statement count");
                Node parsed = sourceStatements[0];
                Require(parsed.Kind == statement.Kind, $"{fixture.Name}: eager JSDoc source-file root kind");
                Require((parsed.Flags & NodeFlags.HasJSDoc) != 0, $"{fixture.Name}: eager JSDoc flag");
                Node[]? docs = file.ResolveJSDoc(parsed);
                Require(docs is not null && docs.Length > 0, $"{fixture.Name}: eager JSDoc nodes");
                Node[] resolvedDocs = docs!;
                Require(ReferenceEquals(resolvedDocs, file.ResolveJSDoc(parsed)), $"{fixture.Name}: eager JSDoc cache identity");
                jsDocs = resolvedDocs.Select(doc =>
                {
                    Require(ReferenceEquals(doc.Parent, parsed), $"{fixture.Name}: eager JSDoc parent");
                    return Capture(doc, fixture.Name);
                }).ToArray();
                DiagnosticSnapshot[]? fileJSDocDiagnostics = SnapshotJSDocDiagnostics(file.JSDocDiagnostics());
                string directDiagnosticsJson = JsonSerializer.Serialize(jsDocDiagnostics, JsonOptions);
                string fileDiagnosticsJson = JsonSerializer.Serialize(fileJSDocDiagnostics, JsonOptions);
                Require(
                    JsonNode.DeepEquals(JsonNode.Parse(directDiagnosticsJson), JsonNode.Parse(fileDiagnosticsJson)),
                    $"{fixture.Name}: direct and source-file JSDoc diagnostics differ");
            }

            results.Add(new CSharpResult(
                fixture,
                Capture(statement, fixture.Name),
                jsDocs,
                jsDocDiagnostics));
        }

        return results;
    }

    private static Snapshot Capture(Node node, string fixtureName)
    {
        (string? text, int tokenFlags) = node switch
        {
            Identifier identifier => (identifier.Text, 0),
            StringLiteral literal => (literal.Text, (int)literal.TokenFlags),
            NumericLiteral literal => (literal.Text, (int)literal.TokenFlags),
            BigIntLiteral literal => (literal.Text, (int)literal.TokenFlags),
            RegularExpressionLiteral literal => (literal.Text, (int)literal.TokenFlags),
            NoSubstitutionTemplateLiteral literal => (literal.Text, (int)literal.TokenFlags),
            JSDocText jsdocText => (NodeAccessors.Text(jsdocText), 0),
            JSDocLink jsdocLink => (NodeAccessors.Text(jsdocLink), 0),
            JSDocLinkCode jsdocLinkCode => (NodeAccessors.Text(jsdocLinkCode), 0),
            JSDocLinkPlain jsdocLinkPlain => (NodeAccessors.Text(jsdocLinkPlain), 0),
            _ => (null, 0),
        };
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

            string csharpDocsJson = JsonSerializer.Serialize(csharp.JsDocs, JsonOptions);
            string oracleDocsJson = JsonSerializer.Serialize(oracle.JsDocs, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(csharpDocsJson), JsonNode.Parse(oracleDocsJson)))
            {
                throw new InvalidOperationException(
                    $"{csharp.Fixture.Name}: eager JSDoc tree mismatch.\nC#: {csharpDocsJson}\nGo: {oracleDocsJson}");
            }

            string csharpJSDocDiagnosticsJson = JsonSerializer.Serialize(csharp.JSDocDiagnostics, JsonOptions);
            string oracleJSDocDiagnosticsJson = JsonSerializer.Serialize(oracle.JSDocDiagnostics, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(csharpJSDocDiagnosticsJson), JsonNode.Parse(oracleJSDocDiagnosticsJson)))
            {
                throw new InvalidOperationException(
                    $"{csharp.Fixture.Name}: JSDoc diagnostic mismatch.\nC#: {csharpJSDocDiagnosticsJson}\nGo: {oracleJSDocDiagnosticsJson}");
            }
        }
    }

    private static void VerifyStartAwaitStateIsRestored()
    {
        var parser = new Parser();
        parser.InitializeState("import value from \"./module\";", ScriptKind.TS);
        parser.StatementHasAwaitIdentifier = true;
        parser.NextToken();
        Node statement = parser.ParseImportDeclaration();
        Require(statement.Kind == Kind.ImportDeclaration, "await-state fixture node");
        Require(parser.StatementHasAwaitIdentifier, "pre-existing await-identifier state must be restored");
        Require(parser.Token == Kind.EndOfFile, "await-state fixture EOF");

        var exportParser = new Parser();
        exportParser.InitializeState("export { value };", ScriptKind.TS);
        exportParser.StatementHasAwaitIdentifier = true;
        exportParser.NextToken();
        Node exportStatement = exportParser.ParseExportDeclaration();
        Require(exportStatement.Kind == Kind.ExportDeclaration, "export await-state fixture node");
        Require(exportParser.StatementHasAwaitIdentifier, "export pre-existing await-identifier state must be restored");
        Require(exportParser.Token == Kind.EndOfFile, "export await-state fixture EOF");

        var importEqualsParser = new Parser();
        importEqualsParser.InitializeState("import value = require(\"./module\");", ScriptKind.TS);
        importEqualsParser.StatementHasAwaitIdentifier = true;
        importEqualsParser.NextToken();
        Node importEqualsStatement = importEqualsParser.ParseImportDeclaration();
        Require(importEqualsStatement.Kind == Kind.ImportEqualsDeclaration, "import-equals await-state fixture node");
        Require(importEqualsParser.StatementHasAwaitIdentifier, "import-equals pre-existing await-identifier state must be restored");
        Require(importEqualsParser.Token == Kind.EndOfFile, "import-equals await-state fixture EOF");

        var exportAssignmentParser = new Parser();
        exportAssignmentParser.InitializeState("export default value;", ScriptKind.TS);
        exportAssignmentParser.StatementHasAwaitIdentifier = true;
        exportAssignmentParser.NextToken();
        Node exportAssignmentStatement = exportAssignmentParser.ParseExportDeclaration();
        Require(exportAssignmentStatement.Kind == Kind.ExportAssignment, "export-assignment await-state fixture node");
        Require(exportAssignmentParser.StatementHasAwaitIdentifier, "export-assignment pre-existing await-identifier state must be restored");
        Require(exportAssignmentParser.Token == Kind.EndOfFile, "export-assignment await-state fixture EOF");
    }

    private static void VerifyRealEntryDiagnostics(Fixture[] fixtures, List<OracleResponse> oracleResults)
    {
        for (int index = 0; index < fixtures.Length; index++)
        {
            Fixture fixture = fixtures[index];
            if (fixture.ScriptKind != ScriptKind.JS)
            {
                continue;
            }

            SourceFile file = Parser.ParseSourceFile(CreateParseOptions(ScriptKind.JS), fixture.Source, ScriptKind.JS);
            Require(file.Diagnostics() is null, $"{fixture.Name}: JavaScript source parse diagnostics must remain null");
            DiagnosticSnapshot[]? actual = SnapshotDiagnostics(file.JSDiagnostics());
            bool expectsDiagnostics = fixture.Name is
                "js-import-type" or "js-export-type" or "js-export-equals" or "js-import-equals";
            Require(
                (actual is not null) == expectsDiagnostics,
                $"{fixture.Name}: unexpected JavaScript diagnostic presence");
            string actualJson = JsonSerializer.Serialize(actual, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleResults[index].JSDiagnostics, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(actualJson), JsonNode.Parse(oracleJson)))
            {
                throw new InvalidOperationException(
                    $"{fixture.Name}: JavaScript diagnostics mismatch.\nC#: {actualJson}\nGo: {oracleJson}");
            }

            string actualJSDocJson = JsonSerializer.Serialize(SnapshotJSDocDiagnostics(file.JSDocDiagnostics()), JsonOptions);
            string oracleJSDocJson = JsonSerializer.Serialize(oracleResults[index].JSDocDiagnostics, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(actualJSDocJson), JsonNode.Parse(oracleJSDocJson)))
            {
                throw new InvalidOperationException(
                    $"{fixture.Name}: JavaScript JSDoc diagnostics mismatch.\nC#: {actualJSDocJson}\nGo: {oracleJSDocJson}");
            }
        }
    }

    private static void VerifyRecoveryFixtures(Fixture[] fixtures, IReadOnlyList<OracleResponse> oracleResults)
    {
        Require(oracleResults.Count == fixtures.Length, "recovery oracle result count");
        for (int index = 0; index < fixtures.Length; index++)
        {
            Fixture fixture = fixtures[index];
            SourceFile file = Parser.ParseSourceFile(
                CreateParseOptions(fixture.ScriptKind),
                fixture.Source,
                fixture.ScriptKind);
            Diagnostic[]? diagnostics = file.Diagnostics();
            if (diagnostics is not null)
            {
                foreach (Diagnostic diagnostic in diagnostics)
                {
                    Require(
                        ReferenceEquals(diagnostic.File(), file),
                        $"{fixture.Name}: recovery diagnostic is not attached to its source file");
                }
            }

            Node[] statements = file.Statements?.Nodes ?? [];
            int expectedStatementCount = fixture.Name is
                "recovery-import-missing-semicolon"
                or "recovery-export-missing-semicolon"
                or "recovery-multiple-statements-utf8"
                    ? 2
                    : 1;
            Require(
                statements.Length == expectedStatementCount,
                $"{fixture.Name}: expected {expectedStatementCount} recovered statements, got {statements.Length}");
            Snapshot[] statementSnapshots = statements.Select(statement =>
            {
                Require(
                    ReferenceEquals(statement.Parent, file),
                    $"{fixture.Name}: recovered statement does not point to its source file");
                return Capture(statement, fixture.Name);
            }).ToArray();
            DiagnosticSnapshot[]? diagnosticSnapshots = SnapshotDiagnostics(diagnostics);
            int expectedDiagnosticCount = fixture.Name is
                "recovery-import-three-without-commas"
                or "recovery-export-three-without-commas"
                or "recovery-multiple-statements-utf8"
                or "recovery-export-attribute-missing-brace"
                    ? 2
                    : 1;
            Require(
                diagnosticSnapshots?.Length == expectedDiagnosticCount,
                $"{fixture.Name}: expected {expectedDiagnosticCount} recovered parse diagnostics, got {diagnosticSnapshots?.Length ?? 0}");

            OracleResponse oracle = oracleResults[index];
            Require(
                oracle.StatementCount == statementSnapshots.Length,
                $"{fixture.Name}: recovered statement count mismatch (C# {statementSnapshots.Length}, Go {oracle.StatementCount})");
            string actualStatementsJson = JsonSerializer.Serialize(statementSnapshots, JsonOptions);
            string oracleStatementsJson = JsonSerializer.Serialize(oracle.Statements, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(actualStatementsJson), JsonNode.Parse(oracleStatementsJson)))
            {
                throw new InvalidOperationException(
                    $"{fixture.Name}: recovered statement AST mismatch.\nC#: {actualStatementsJson}\nGo: {oracleStatementsJson}");
            }

            string actualDiagnosticsJson = JsonSerializer.Serialize(diagnosticSnapshots, JsonOptions);
            string oracleDiagnosticsJson = JsonSerializer.Serialize(oracle.ParseDiagnostics, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(actualDiagnosticsJson), JsonNode.Parse(oracleDiagnosticsJson)))
            {
                throw new InvalidOperationException(
                    $"{fixture.Name}: recovered parse diagnostics mismatch.\nC#: {actualDiagnosticsJson}\nGo: {oracleDiagnosticsJson}");
            }
        }
    }

    private static SourceFileParseOptions CreateParseOptions(ScriptKind scriptKind)
    {
        string fileName = scriptKind == ScriptKind.JS ? "/oracle/input.js" : "/oracle/input.ts";
        return new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
    }

    private static DiagnosticSnapshot[]? SnapshotDiagnostics(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return null;
        }

        return diagnostics
            .Select(static diagnostic => new DiagnosticSnapshot(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
    }

    private static DiagnosticSnapshot[]? SnapshotJSDocDiagnostics(IReadOnlyList<Diagnostic>? diagnostics)
    {
        if (diagnostics is null || diagnostics.Count == 0)
        {
            return null;
        }

        return diagnostics
            .Select(static diagnostic => new DiagnosticSnapshot(diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
            .ToArray();
    }

    private static void VerifyUnsupportedPaths()
    {
        ExpectUnsupported(
            "export type alias outside declarations slice",
            "export type Alias = string;",
            _ => { },
            "Only export declarations",
            ParsedStatementKind.Export);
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
        Expression,
    }

    private sealed record Fixture(
        string Name,
        string Source,
        ScriptKind ScriptKind = ScriptKind.TS,
        ParsedStatementKind StatementKind = ParsedStatementKind.Import,
        bool EagerJSDoc = false);

    private sealed record CSharpResult(
        Fixture Fixture,
        Snapshot Snapshot,
        Snapshot[]? JsDocs,
        DiagnosticSnapshot[]? JSDocDiagnostics);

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

    private sealed record DiagnosticSnapshot(int Code, int Pos, int End);

    private sealed class OracleResponse
    {
        public Snapshot? Statement { get; init; }

        public int StatementCount { get; init; }

        public int[] DiagnosticCodes { get; init; } = [];

        public Snapshot[] Statements { get; init; } = [];

        public DiagnosticSnapshot[]? ParseDiagnostics { get; init; }

        public DiagnosticSnapshot[]? JSDiagnostics { get; init; }

        public Snapshot[]? JsDocs { get; init; }

        public DiagnosticSnapshot[]? JSDocDiagnostics { get; init; }
    }
}
