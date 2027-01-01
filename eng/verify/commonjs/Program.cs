// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go and parser/references.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for the CommonJS
// module-indicator and literal-import collection slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;

namespace CommonJSVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamRoot = ResolveUpstreamRoot(args);
            Fixture[] fixtures = BuildStrictFixtures();
            List<OracleResponse> oracleResponses = await RunOracleAsync(upstreamRoot, fixtures);
            Dictionary<string, OracleResponse> expectedById = oracleResponses.ToDictionary(
                static response => response.Id,
                StringComparer.Ordinal);
            Require(expectedById.Count == fixtures.Length,
                $"Go oracle returned {expectedById.Count} unique responses for {fixtures.Length} fixtures.");
            VerifyOracleCoverage(expectedById);

            foreach (Fixture fixture in fixtures)
            {
                OracleResponse expected = expectedById[fixture.Id];
                OracleResponse actual = ParseCSharp(fixture);
                CompareResponses(fixture.Id, expected, actual);
            }

            VerifyRemovedPlaceholderPaths();

            await Console.Out.WriteLineAsync(
                $"PASS commonjs: {fixtures.Length} strict Go-differential fixtures matched CommonJS indicators, "
                + $"external-module gating, literal and reparsed JSDoc import collection, diagnostics, flags, "
                + "node-core module style, and node identity.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static Fixture[] BuildStrictFixtures()
    {
        return
        [
            new("upstream-require-call", "/a.js", "js", "const x = require(\"x\");"),
            new("upstream-module-exports-assignment", "/a.js", "js", "module.exports = {};"),
            new("upstream-exports-property", "/a.js", "js", "exports.x = 1;"),
            new("upstream-module-exports-property", "/a.js", "js", "module.exports.x = 1;"),
            new("upstream-object-define-property", "/a.js", "js", "Object.defineProperty(exports, \"x\", { value: 1 });"),
            new("upstream-nested-function", "/a.js", "js", "function f() { exports.x = 1; }"),
            new("upstream-no-indicator", "/a.js", "js", "var x = 1; foo(x);"),
            new("upstream-jsdoc-param-require", "/a.js", "js", "/** @param {number} [x=require(\"x\")] */ function f(x) {}"),
            new("upstream-jsdoc-multiline-type-function", "/a.js", "js", "/**\n * @type {{ [require('x')]: () => void }}\n * @type {() => void}\n */\nfunction f() {}"),
            new("upstream-jsdoc-multiline-type-this", "/a.js", "js", "/**\n * @type {{ [require('x')]: number }}\n * @type {number}\n */\nthis.x = 1;"),
            new("upstream-jsdoc-template-typedef", "/a.js", "js", "/**\n * @template {{ [require('x')]: number }} T\n * @typedef\n */\nfunction f() {}"),
            new("upstream-esm-blocks-exports", "/a.js", "js", "exports.x = 1; export {};"),
            new("upstream-esm-export-require", "/a.js", "js", "export const y = require(\"x\");"),
            new("upstream-await-import-meta", "/a.js", "js", "await / import.meta / 1;\nawait / require('x') / 1;"),
            new("upstream-await-reparse-require", "/a.js", "js", "await / 1 ; export {}; / ; require('x');"),
            new("upstream-cjs-exports", "/a.cjs", "js", "exports.x = 1;", Force: true),
            new("upstream-cjs-await-reparse", "/a.cjs", "js", "await / 1 ; export {}; / ; require('x');", Force: true),
            new("upstream-mjs-await-regex", "/a.mjs", "js", "await /require(\"x\")/;", Force: true),
            new("upstream-ts-no-indicator", "/a.ts", "ts", "exports.x = 1; const y = require(\"x\");"),
            new("jsdoc-hosted-type-require", "/a.js", "js", "/** @type {{ [require(\"x\")]: number }} */ var x;"),
            new("jsdoc-satisfies-module-exports", "/a.js", "js", "/** @satisfies {any} */ module.exports = exports;"),
            new("first-require-before-exports", "/a.js", "js", "function f() { require(\"first\"); }\nexports.x = 1;"),
            new("first-exports-before-require", "/a.js", "js", "exports.x = 1;\nrequire(\"later\");"),
            new("require-zero-args", "/a.js", "js", "require();"),
            new("require-two-args", "/a.js", "js", "require(\"a\", \"b\");"),
            new("require-nonliteral-argument", "/a.js", "js", "const x = require(name);"),
            new("require-template-argument", "/a.js", "js", "const x = require(`a`);"),
            new("require-member-callee", "/a.js", "js", "obj.require(\"a\");"),
            new("require-optional-call", "/a.js", "js", "const x = require?.(\"a\");"),
            new("require-parenthesized-callee", "/a.js", "js", "const x = (require)(\"a\");"),
            new("new-require", "/a.js", "js", "new require(\"a\");"),
            new("binary-with-require", "/a.js", "js", "const x = require(\"a\") + 1;"),
            new("module-exports-rhs-require-first", "/a.js", "js", "module.exports = { value: require(\"inside\") };"),
            new("exports-property-rhs-require-first", "/a.js", "js", "exports.x = require(\"inside\");"),
            new("define-property-rhs-require-first", "/a.js", "js", "Object.defineProperty(exports, \"x\", { value: require(\"inside\") });"),
            new("jsx-require", "/a.jsx", "jsx", "const x = require(\"x\");"),
            new("import-meta-blocks-require", "/a.js", "js", "const m = import.meta;\nrequire(\"x\");"),
            new("export-default-blocks-require", "/a.js", "js", "export default require(\"x\");"),
            new("utf8-prefix-require", "/a.js", "js", "/* 😀 前置 */\nconst x = require(\"模块\");"),
            new("await-regex-without-force-keeps-indicator", "/a.js", "js", "await / require(\"x\") / 1;"),
            new("await-reparse-clears-stale-indicator", "/a.js", "js", "await / require(\"x\") / 1; export {};"),
            new("import-call-string", "/a.js", "js", "const p = import(\"pkg\");"),
            new("import-call-template", "/a.js", "js", "const p = import(`pkg`);"),
            new("import-call-nonliteral", "/a.js", "js", "const p = import(pkg);"),
            new("require-call-template", "/a.js", "js", "const r = require(`pkg`);"),
            new("require-call-nonliteral", "/a.js", "js", "const r = require(pkg);"),
            new("require-call-two-args-imports", "/a.js", "js", "const r = require(\"pkg\", \"extra\");"),
            new("import-source-phase", "/a.js", "js", "const p = import.source(\"pkg\");"),
            new("import-defer-phase", "/a.js", "js", "const p = import.defer(\"pkg\");"),
            new("js-literal-import-type-assertion", "/a.js", "js", "const x = value as import(\"types-pkg\").Foo;"),
            new("js-literal-import-type-typeof", "/a.js", "js", "type T = typeof import(\"type-pkg\");"),
            new("js-literal-import-type-not-literal", "/a.js", "js", "type T = import(\"a\" | \"b\");"),
            new("js-mixed-import-order", "/a.js", "js", "require(\"r1\");\nimport(\"i1\");\ntype T = import(\"t1\").Foo;\nrequire(\"r2\");\nimport(`i2`);"),
            new("js-keyword-substrings", "/a.js", "js", "const important = \"require('no')\";\nconst requirements = \"import(\\\"no\\\")\";\nconst r = require(\"yes\");"),
            new("js-utf8-offsets", "/a.js", "js", "/* 😀 */ require(\"模块\"); /* 前置 */ import(\"包\");"),
            new("js-jsdoc-require-param", "/a.js", "js", "/** @param {number} [x=require(\"doc-req\")] */ function f(x) {}"),
            new("js-jsdoc-import-type", "/a.js", "js", "/** @type {import(\"doc-imp\").Foo} */ var x;"),
            new("js-jsdoc-import-named", "/a.js", "js", "/** @import { Foo } from \"pkg-named\" */\nconst value = 1;"),
            new("js-jsdoc-import-namespace-relative", "/a.js", "js", "/** @import * as ns from \"./relative-pkg\" */\nconst value = 1;"),
            new("js-jsdoc-import-default-node-core", "/a.js", "js", "/** @import Default from \"node:fs\" */\nconst value = 1;"),
            new("js-jsdoc-import-unprefixed-core", "/a.js", "js", "/** @import * as fs from \"fs\" */\nconst value = 1;"),
            new("js-jsdoc-import-multiple-tags", "/a.js", "js", "/**\n * @import { A } from \"pkg-a\"\n * @import { B } from \"pkg-b\"\n */\nconst value = 1;"),
            new("js-jsdoc-import-empty-specifier", "/a.js", "js", "/** @import * as ns from \"\" */\nconst value = 1;"),
            new("js-jsdoc-import-with-require", "/a.js", "js", "/** @import { A } from \"pkg-import\" */\nconst x = require(\"pkg-require\");"),
            new("js-nested-imports", "/a.js", "js", "foo(import(\"a\"), require(\"b\"));"),
            new("jsx-import-call", "/a.jsx", "jsx", "const p = import(\"jsx-pkg\");"),
            new("cjs-require-force", "/a.cjs", "js", "const r = require(\"cjs-pkg\");", Force: true),
            new("ts-dynamic-import", "/a.ts", "ts", "const p = import(\"ts-pkg\");"),
            new("ts-require-not-collected", "/a.ts", "ts", "const r = require(\"ts-req\");"),
            new("js-require-and-import-type-order", "/a.js", "js", "type T = import(\"only-type\").Foo;\nconst r = require(\"also\");"),
            new("js-string-require-not-collected", "/a.js", "js", "const s = \"require('no')\";"),
            new("js-comment-require-not-collected", "/a.js", "js", "// require(\"no\")\n/* import(\"no\") */\nconst x = 1;"),
            new("ts-ambient-relative-import-excluded", "/a.ts", "ts", "declare module \"outer\" { import value from \"./inner\"; }"),
            new("ts-ambient-nonrelative-import-collected", "/a.ts", "ts", "declare module \"outer\" { import value from \"pkg\"; }"),
        ];
    }

    private static void VerifyOracleCoverage(Dictionary<string, OracleResponse> expectedById)
    {
        RequireIndicatorKind(expectedById, "upstream-require-call", "CallExpression");
        RequireIndicatorKind(expectedById, "upstream-module-exports-assignment", "BinaryExpression");
        RequireIndicatorKind(expectedById, "upstream-await-reparse-require", "CallExpression");
        RequireIndicatorKind(expectedById, "first-require-before-exports", "CallExpression");
        RequireIndicatorKind(expectedById, "module-exports-rhs-require-first", "CallExpression");
        RequireIndicatorKind(expectedById, "upstream-esm-blocks-exports", null);
        RequireIndicatorKind(expectedById, "upstream-await-import-meta", null);
        RequireIndicatorKind(expectedById, "jsdoc-hosted-type-require", "CallExpression");
        RequireIndicatorKind(expectedById, "jsdoc-satisfies-module-exports", "BinaryExpression");

        RequireImportTexts(expectedById, "upstream-require-call", ["x"]);
        RequireImportTexts(expectedById, "import-call-string", ["pkg"]);
        RequireImportTexts(expectedById, "import-call-template", ["pkg"]);
        RequireImportTexts(expectedById, "import-call-nonliteral", []);
        RequireImportTexts(expectedById, "import-source-phase", ["pkg"]);
        RequireImportTexts(expectedById, "import-defer-phase", ["pkg"]);
        RequireImportTexts(expectedById, "js-literal-import-type-assertion", ["types-pkg"]);
        RequireImportTexts(expectedById, "js-literal-import-type-typeof", ["type-pkg"]);
        RequireImportTexts(expectedById, "js-literal-import-type-not-literal", []);
        RequireImportTexts(expectedById, "js-mixed-import-order", ["r1", "i1", "t1", "r2", "i2"]);
        RequireImportTexts(expectedById, "js-keyword-substrings", ["yes"]);
        RequireImportTexts(expectedById, "js-utf8-offsets", ["模块", "包"]);
        RequireImportTexts(expectedById, "js-jsdoc-require-param", []);
        RequireImportTexts(expectedById, "js-jsdoc-import-type", ["doc-imp"]);
        RequireImportTexts(expectedById, "ts-dynamic-import", ["ts-pkg"]);
        RequireImportTexts(expectedById, "ts-require-not-collected", []);
        RequireImportTexts(expectedById, "upstream-jsdoc-multiline-type-function", ["x"]);
        RequireImportTexts(expectedById, "jsdoc-hosted-type-require", ["x"]);
        RequireImportTexts(expectedById, "jsdoc-satisfies-module-exports", []);
        RequireImportTexts(expectedById, "js-jsdoc-import-named", ["pkg-named"]);
        RequireImportTexts(expectedById, "js-jsdoc-import-namespace-relative", ["./relative-pkg"]);
        RequireImportTexts(expectedById, "js-jsdoc-import-default-node-core", ["node:fs"]);
        RequireImportTexts(expectedById, "js-jsdoc-import-unprefixed-core", ["fs"]);
        RequireImportTexts(expectedById, "js-jsdoc-import-multiple-tags", ["pkg-a", "pkg-b"]);
        RequireImportTexts(expectedById, "js-jsdoc-import-empty-specifier", []);
        RequireImportTexts(expectedById, "js-jsdoc-import-with-require", ["pkg-import", "pkg-require", "pkg-require"]);
        RequireImportTexts(expectedById, "ts-ambient-relative-import-excluded", []);
        RequireImportTexts(expectedById, "ts-ambient-nonrelative-import-collected", ["pkg"]);

        RequireUriStyle(expectedById, "js-jsdoc-import-default-node-core", 2);
        RequireUriStyle(expectedById, "js-jsdoc-import-unprefixed-core", 1);
        RequireUriStyle(expectedById, "js-jsdoc-import-named", 0);
    }

    private static void RequireIndicatorKind(
        Dictionary<string, OracleResponse> expectedById,
        string id,
        string? expectedKindName)
    {
        OracleResponse response = expectedById[id];
        if (expectedKindName is null)
        {
            Require(
                response.CommonJSModuleIndicator is null,
                $"Go oracle coverage check expected no CommonJS indicator for {id}.");
            return;
        }

        Require(
            response.CommonJSModuleIndicator is not null
                && response.CommonJSModuleIndicator.KindName == expectedKindName,
            $"Go oracle coverage check expected a {expectedKindName} CommonJS indicator for {id}.");
    }

    private static void RequireImportTexts(
        Dictionary<string, OracleResponse> expectedById,
        string id,
        string[] expectedTexts)
    {
        OracleResponse response = expectedById[id];
        string[] actualTexts = response.Imports is null
            ? []
            : response.Imports.Select(static node => node.Text ?? string.Empty).ToArray();
        Require(
            actualTexts.SequenceEqual(expectedTexts, StringComparer.Ordinal),
            $"Go oracle coverage check failed for {id}: expected imports [{string.Join(", ", expectedTexts)}], "
            + $"received [{string.Join(", ", actualTexts)}].");
    }

    private static void RequireUriStyle(
        Dictionary<string, OracleResponse> expectedById,
        string id,
        int expected)
    {
        OracleResponse response = expectedById[id];
        Require(
            response.UsesUriStyleNodeCoreModules == expected,
            $"Go oracle coverage check expected UsesUriStyleNodeCoreModules={expected} for {id}, "
            + $"received {response.UsesUriStyleNodeCoreModules}.");
    }

    private static OracleResponse ParseCSharp(Fixture fixture)
    {
        var fileName = new RootedFilePath(fixture.FileName);
        var options = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = new PathKey(fixture.FileName),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions { Force = fixture.Force },
        };
        ScriptKind scriptKind = fixture.ScriptKind switch
        {
            "js" => ScriptKind.JS,
            "jsx" => ScriptKind.JSX,
            "ts" => ScriptKind.TS,
            _ => throw new ArgumentOutOfRangeException(nameof(fixture), fixture.ScriptKind, "Unsupported script kind."),
        };

        SourceFile file = Parser.ParseSourceFile(options, fixture.Source, scriptKind);
        var mainTreeNodes = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        var jsdocNodes = new HashSet<Node>(ReferenceEqualityComparer.Instance);

        void WalkJSDoc(Node node)
        {
            jsdocNodes.Add(node);
            node.ForEachChild(child =>
            {
                WalkJSDoc(child);
                return false;
            });
        }

        void WalkMain(Node node)
        {
            mainTreeNodes.Add(node);
            if ((node.Flags & NodeFlags.HasJSDoc) != 0)
            {
                Node[]? jsdocs = file.ResolveJSDoc(node);
                if (jsdocs is not null)
                {
                    foreach (Node jsdoc in jsdocs)
                    {
                        WalkJSDoc(jsdoc);
                    }
                }
            }

            node.ForEachChild(child =>
            {
                WalkMain(child);
                return false;
            });
        }

        WalkMain(file);

        if (file.CommonJSModuleIndicator is not null)
        {
            Require(
                mainTreeNodes.Contains(file.CommonJSModuleIndicator),
                $"{fixture.Id}: CommonJSModuleIndicator is not an identity node in the final main tree.");
        }

        if (file.ExternalModuleIndicator is not null && !ReferenceEquals(file.ExternalModuleIndicator, file))
        {
            Require(
                mainTreeNodes.Contains(file.ExternalModuleIndicator),
                $"{fixture.Id}: ExternalModuleIndicator is not an identity node in the final main tree.");
            Require(
                file.CommonJSModuleIndicator is null,
                $"{fixture.Id}: CommonJSModuleIndicator must be cleared when another ES module indicator exists.");
        }

        NodeSnapshot[]? imports = null;
        if (file.Imports is not null)
        {
            imports = new NodeSnapshot[file.Imports.Length];
            for (int index = 0; index < file.Imports.Length; index++)
            {
                Node importNode = file.Imports[index];
                Require(
                    mainTreeNodes.Contains(importNode) || jsdocNodes.Contains(importNode),
                    $"{fixture.Id}: Imports[{index}] is not an identity node in the final tree or JSDoc cache.");
                imports[index] = NodeToSnapshot(importNode);
            }
        }

        return new OracleResponse
        {
            Id = fixture.Id,
            CommonJSModuleIndicator = file.CommonJSModuleIndicator is null
                ? null
                : NodeToSnapshot(file.CommonJSModuleIndicator),
            ExternalModuleIndicator = file.ExternalModuleIndicator is null
                ? null
                : NodeToSnapshot(file.ExternalModuleIndicator),
            Imports = imports,
            Flags = (uint)file.Flags,
            ScriptKind = (int)file.ScriptKind,
            UsesUriStyleNodeCoreModules = (int)file.UsesUriStyleNodeCoreModules,
            Diagnostics = DiagnosticsToSnapshots(file.Diagnostics()),
            JSDiagnostics = DiagnosticsToSnapshots(file.JSDiagnostics()),
        };
    }

    private static NodeSnapshot NodeToSnapshot(Node node)
    {
        string kindName = node.KindString();
        if (kindName.StartsWith("Kind", StringComparison.Ordinal))
        {
            kindName = kindName[4..];
        }

        return new NodeSnapshot
        {
            Kind = (int)node.Kind,
            KindName = kindName,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            Text = OptionalNodeText(node),
        };
    }

    private static string? OptionalNodeText(Node node)
    {
        return node.Kind switch
        {
            Kind.Identifier or Kind.PrivateIdentifier or Kind.StringLiteral or Kind.NumericLiteral
                or Kind.BigIntLiteral or Kind.MetaProperty or Kind.NoSubstitutionTemplateLiteral
                or Kind.TemplateHead or Kind.TemplateMiddle or Kind.TemplateTail or Kind.JsxNamespacedName
                or Kind.RegularExpressionLiteral => NodeAccessors.Text(node),
            _ => null,
        };
    }

    private static DiagnosticSnapshot[] DiagnosticsToSnapshots(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return [];
        }

        return diagnostics.Select(static diagnostic => new DiagnosticSnapshot
        {
            Code = diagnostic.Code(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
        }).ToArray();
    }

    private static void CompareResponses(string id, OracleResponse expected, OracleResponse actual)
    {
        string expectedJson = JsonSerializer.Serialize(expected, JsonOptions);
        string actualJson = JsonSerializer.Serialize(actual, JsonOptions);
        JsonNode? expectedNode = JsonNode.Parse(expectedJson);
        JsonNode? actualNode = JsonNode.Parse(actualJson);
        if (!JsonNode.DeepEquals(expectedNode, actualNode))
        {
            throw new InvalidDataException(
                $"CommonJS metadata mismatch for {id}.{Environment.NewLine}Go: {expectedJson}{Environment.NewLine}C#: {actualJson}");
        }
    }

    private static async Task<List<OracleResponse>> RunOracleAsync(
        string upstreamRoot,
        Fixture[] fixtures)
    {
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException(
                "The copied Go oracle source was not found beside the verifier assembly.",
                oracleSource);
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-commonjs-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "oracle.go"));
            string upstreamPath = upstreamRoot.Replace('\\', '/');
            string goMod = "module github.com/microsoft/TypeScript/tsc/commonjsverifier\n\n"
                + "go 1.27\n\n"
                + "require (\n"
                + "\tgithub.com/microsoft/TypeScript/tsc v0.0.0\n"
                + "\tgithub.com/klauspost/cpuid/v2 v2.2.10 // indirect\n"
                + "\tgithub.com/zeebo/xxh3 v1.1.0 // indirect\n"
                + "\tgolang.org/x/sync v0.25.0 // indirect\n"
                + "\tgolang.org/x/text v0.44.0 // indirect\n"
                + ")\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => "
                + JsonSerializer.Serialize(upstreamPath)
                + "\n";
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string upstreamGoSum = Path.Combine(upstreamRoot, "go.sum");
            if (File.Exists(upstreamGoSum))
            {
                File.Copy(upstreamGoSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

            var requests = fixtures.Select(static fixture => new OracleRequest
            {
                Id = fixture.Id,
                FileName = fixture.FileName,
                ScriptKind = fixture.ScriptKind,
                Source = fixture.Source,
                Force = fixture.Force,
            }).ToList();
            string requestJson = JsonSerializer.Serialize(requests, JsonOptions);

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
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
                throw new InvalidOperationException("Failed to start the Go CommonJS oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            IOException? inputException = null;
            try
            {
                await process.StandardInput.WriteAsync(requestJson);
            }
            catch (IOException exception)
            {
                inputException = exception;
            }
            finally
            {
                process.StandardInput.Close();
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go CommonJS oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go CommonJS oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}",
                    inputException);
            }

            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
            if (responses is null || responses.Count != fixtures.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {responses?.Count ?? 0} responses for {fixtures.Length} requests.");
            }

            return responses;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static void VerifyRemovedPlaceholderPaths()
    {
        // Guards that the real parser no longer emits either removed NotSupportedException path.
        string[] sources =
        [
            "require(\"x\");",
            "const p = import(\"pkg\");",
            "type T = import(\"types-pkg\").Foo;",
            "await / 1 ; export {}; / ; require('x');",
            "await / import.meta / 1;\nawait / require('x') / 1;",
        ];
        foreach (string source in sources)
        {
            foreach (bool force in new[] { false, true })
            {
                var fileName = new RootedFilePath("/guard.js");
                _ = Parser.ParseSourceFile(
                    new SourceFileParseOptions
                    {
                        FileName = fileName,
                        PathKey = new PathKey("/guard.js"),
                        ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions { Force = force },
                    },
                    source,
                    ScriptKind.JS);
            }
        }
    }

    private static string ResolveUpstreamRoot(string[] args)
    {
        string? requested = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && requested is null)
            {
                requested = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        requested ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string candidate = Path.GetFullPath(requested);
        string? internalDirectory = null;
        if (IsInternalDirectory(candidate))
        {
            internalDirectory = candidate;
        }
        else
        {
            string nested = Path.Combine(candidate, "internal");
            if (IsInternalDirectory(nested))
            {
                internalDirectory = nested;
            }
        }

        if (internalDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The --upstream argument must identify a tsc/internal directory containing parser/parser.go.");
        }

        string? root = Directory.GetParent(internalDirectory)?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "go.mod")))
        {
            throw new FileNotFoundException("The upstream tsc root does not contain go.mod.");
        }

        return root;
    }

    private static bool IsInternalDirectory(string path)
    {
        return File.Exists(Path.Combine(path, "parser", "parser.go"));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed record Fixture(
        string Id,
        string FileName,
        string ScriptKind,
        string Source,
        bool Force = false);

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = "js";

        public string Source { get; set; } = string.Empty;

        public bool Force { get; set; }
    }

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public NodeSnapshot? CommonJSModuleIndicator { get; set; }

        public NodeSnapshot? ExternalModuleIndicator { get; set; }

        public NodeSnapshot[]? Imports { get; set; }

        public uint Flags { get; set; }

        public int ScriptKind { get; set; }

        public int UsesUriStyleNodeCoreModules { get; set; }

        public DiagnosticSnapshot[] Diagnostics { get; set; } = [];

        public DiagnosticSnapshot[] JSDiagnostics { get; set; } = [];
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }

        public string KindName { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public string? Text { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }
    }
}
