// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer,transformers/jsxtransforms}.
// Apache-2.0 modifications: offline byte and node-trace differential verifier
// for the JSX transformer slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Scanner;
using TypeScriptCS.Transformer.Jsx;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using ParserClass = TypeScriptCS.Parser.Parser;
using PrinterImpl = TypeScriptCS.Printer.Emit.Printer;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace JsxTransformVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            (string? requestedUpstream, string? requestedOracle) = ParseArguments(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            string oracleSource = requestedOracle ?? Path.Combine(
                repositoryRoot, "eng", "verify", "jsxtransform", "oracle", "main.go");
            oracleSource = Path.GetFullPath(oracleSource);
            if (!File.Exists(oracleSource))
            {
                throw new FileNotFoundException($"Go oracle source not found: {oracleSource}");
            }

            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot, oracleSource);
            IReadOnlyList<JsxCase> cases = BuildCases();
            var requests = new List<OracleRequest>(cases.Count);
            var actualResponses = new List<OracleResponse>(cases.Count);
            foreach (JsxCase jsxCase in cases)
            {
                actualResponses.Add(RunCSharp(jsxCase));
                requests.Add(new OracleRequest
                {
                    Name = jsxCase.Name,
                    Source = jsxCase.Source,
                    ScriptKind = (int)jsxCase.ScriptKind,
                    Target = (int)jsxCase.Target,
                    Jsx = (int)jsxCase.Jsx,
                    ReactNamespace = jsxCase.ReactNamespace,
                    JsxFactory = jsxCase.JsxFactory,
                    JsxFragmentFactory = jsxCase.JsxFragmentFactory,
                    JsxImportSource = jsxCase.JsxImportSource,
                    FileName = jsxCase.FileName,
                    CustomPrologueCount = jsxCase.CustomPrologueCount,
                });
            }

            OracleResponse[] oracleResponses = RunOracle(temporaryDirectory, requests);
            if (oracleResponses.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleResponses.Length} responses for {cases.Count} requests.");
            }

            int totalEmittedBytes = 0;
            int totalNodes = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                OracleResponse actual = actualResponses[index];
                OracleResponse expected = oracleResponses[index];
                if (!string.Equals(expected.Name, cases[index].Name, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Go oracle response name mismatch: expected '{cases[index].Name}', got '{expected.Name}'.");
                }

                CompareResponse(cases[index], actual, expected);
                totalEmittedBytes += actual.Hex.Length / 2;
                totalNodes += actual.Trace.Length == 0 ? 0 : actual.Trace.Split(';').Length;
            }

            VerifyContractBoundaries();
            Console.WriteLine(
                $"PASS jsxtransform ({cases.Count} real Go JSX byte differentials, " +
                $"{totalEmittedBytes} emitted UTF-8 bytes, {totalNodes} transformed AST nodes compared).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                try
                {
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory, recursive: true);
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
    }

    private static OracleResponse RunCSharp(JsxCase jsxCase)
    {
        try
        {
            var compilerOptions = new CompilerOptions
            {
                Target = jsxCase.Target,
                Jsx = jsxCase.Jsx,
                ReactNamespace = jsxCase.ReactNamespace,
                JsxFactory = jsxCase.JsxFactory,
                JsxFragmentFactory = jsxCase.JsxFragmentFactory,
                JsxImportSource = jsxCase.JsxImportSource,
            };
            SourceFile sourceFile = ParseSource(jsxCase, compilerOptions);
            var originals = new HashSet<Node>(ReferenceEqualityComparer.Instance);
            CollectOriginal(sourceFile.AsNode(), originals);

            EmitContext emitContext = EmitContext.NewEmitContext();
            if (jsxCase.CustomPrologueCount > 0 &&
                sourceFile.Statements?.Nodes is { Length: > 0 } statements)
            {
                int limit = Math.Min(jsxCase.CustomPrologueCount, statements.Length);
                for (int index = 0; index < limit; index++)
                {
                    emitContext.AddEmitFlags(statements[index], EmitFlags.CustomPrologue);
                }
            }

            var resolver = new VerificationResolver(compilerOptions, emitContext.Factory);
            JSXTransformer transformer = JSXTransformer.NewJSXTransformer(
                new JsxTransformOptions
                {
                    CompilerOptions = compilerOptions,
                    Context = emitContext,
                    EmitResolver = resolver,
                });
            SourceFile transformed = transformer.TransformSourceFile(sourceFile);

            var records = new List<string>();
            AppendTrace(transformed.AsNode(), emitContext, originals, records);
            var printer = new PrinterImpl(
                new PrinterOptions
                {
                    NewLine = NewLineKind.LF,
                    RemoveComments = true,
                },
                new PrintHandlers(),
                emitContext);
            string emitted = printer.Emit(transformed.AsNode(), transformed);
            return new OracleResponse
            {
                Name = jsxCase.Name,
                Hex = Convert.ToHexString(Encoding.UTF8.GetBytes(emitted)).ToLowerInvariant(),
                Trace = string.Join(';', records),
            };
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"C# JSX transformer failed for {jsxCase.Name}: {jsxCase.Source}\n" +
                exception.GetType().Name + ": " + exception.Message,
                exception);
        }
    }

    private static SourceFile ParseSource(JsxCase jsxCase, CompilerOptions compilerOptions)
    {
        string fileName = jsxCase.FileName;
        if (fileName.Length == 0)
        {
            fileName = jsxCase.ScriptKind switch
            {
                ScriptKind.JS => "/main.js",
                ScriptKind.JSX => "/main.jsx",
                ScriptKind.TSX => "/main.tsx",
                _ => "/main.ts",
            };
        }

        var rootedFileName = new RootedFilePath(fileName);
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = rootedFileName,
                PathKey = new PathKey(fileName),
                ExternalModuleIndicatorOptions = AstTools.GetExternalModuleIndicatorOptions(
                    rootedFileName,
                    compilerOptions,
                    default),
            },
            jsxCase.Source,
            jsxCase.ScriptKind);
    }

    private static void CollectOriginal(Node node, HashSet<Node> originals)
    {
        originals.Add(node);
        node.ForEachChild(child =>
        {
            CollectOriginal(child, originals);
            return false;
        });
    }

    private static void AppendTrace(
        Node node,
        EmitContext emitContext,
        HashSet<Node> originals,
        List<string> records)
    {
        int originalKind = emitContext.Original(node) is { } original ? (int)original.Kind : -1;
        records.Add(string.Join(
            ',',
            ((int)node.Kind).ToString(CultureInfo.InvariantCulture),
            node.Pos().ToString(CultureInfo.InvariantCulture),
            node.End().ToString(CultureInfo.InvariantCulture),
            ((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
            originals.Contains(node) ? "1" : "0",
            originalKind.ToString(CultureInfo.InvariantCulture),
            ((uint)emitContext.EmitFlags(node)).ToString(CultureInfo.InvariantCulture)));
        node.ForEachChild(child =>
        {
            AppendTrace(child, emitContext, originals, records);
            return false;
        });
    }

    private static void CompareResponse(
        JsxCase jsxCase,
        OracleResponse actual,
        OracleResponse expected)
    {
        if (!string.Equals(expected.Trace, actual.Trace, StringComparison.Ordinal))
        {
            string[] actualRecords = actual.Trace.Split(';');
            string[] expectedRecords = expected.Trace.Split(';');
            int index = 0;
            while (index < actualRecords.Length &&
                   index < expectedRecords.Length &&
                   string.Equals(expectedRecords[index], actualRecords[index], StringComparison.Ordinal))
            {
                index++;
            }

            string actualRecord = index < actualRecords.Length ? actualRecords[index] : "<missing>";
            string expectedRecord = index < expectedRecords.Length ? expectedRecords[index] : "<missing>";
            throw new InvalidOperationException(
                $"Go transformed-node trace mismatch for {jsxCase.Name} at node {index}:\n" +
                $"  source:   {JsonSerializer.Serialize(jsxCase.Source)}\n" +
                $"  C# count: {actualRecords.Length}, Go count: {expectedRecords.Length}\n" +
                $"  C# node:  {actualRecord}\n" +
                $"  Go node:  {expectedRecord}");
        }

        if (!string.Equals(expected.Hex, actual.Hex, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go JSX byte mismatch for {jsxCase.Name}:\n" +
                $"  source:   {JsonSerializer.Serialize(jsxCase.Source)}\n" +
                $"  C# bytes: {actual.Hex}\n" +
                $"  Go bytes: {expected.Hex}\n" +
                $"  C# text:  {JsonSerializer.Serialize(DecodeHex(actual.Hex))}\n" +
                $"  Go text:  {JsonSerializer.Serialize(DecodeHex(expected.Hex))}");
        }
    }

    private static void VerifyContractBoundaries()
    {
        string? assemblyName = typeof(Program).Assembly.GetName().Name;
        if (!string.Equals(assemblyName, "JsxTransformVerifier", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Unexpected verifier assembly name '{assemblyName}'.");
        }

        var options = new CompilerOptions
        {
            Target = ScriptTarget.ES2022,
            Jsx = JsxEmit.ReactJSX,
            JsxImportSource = "react",
        };
        SourceFile sourceFile = ParseSource(
            new JsxCase(
                "automatic-without-jsx",
                "const view: number = 1;",
                ScriptKind.TS,
                ScriptTarget.ES2022,
                JsxEmit.ReactJSX)
            with
            {
                FileName = "/automatic.ts",
            },
            options);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var transformer = JSXTransformer.NewJSXTransformer(
            new JsxTransformOptions
            {
                CompilerOptions = options,
                Context = emitContext,
                EmitResolver = new VerificationResolver(options, emitContext.Factory),
            });
        SourceFile transformed = transformer.TransformSourceFile(sourceFile);
        if (!ReferenceEquals(sourceFile, transformed))
        {
            throw new InvalidOperationException(
                "A source file without JSX should preserve identity under automatic options.");
        }
    }

    private static IReadOnlyList<JsxCase> BuildCases()
    {
        const ScriptTarget latest = ScriptTarget.ES2022;
        return
        [
            new("intrinsic-self-closing", "const element = <div />;", Target: latest),
            new("attributes", "const element = <div id=\"root\" hidden count={42} title={'hello'} />;", Target: latest),
            new("component-and-member-tags", "const a = <Widget />; const b = <UI.Button />;", Target: latest),
            new("namespaced-tag-and-attributes", "const a = <svg:path xlink:href=\"#x\" data-id=\"7\" />;", Target: latest),
            new("attributes-and-spread-es2018", "const x = <div\n  id=\"x\"\n  {...props}\n  aria-label=\"close\"\n/>;", Target: ScriptTarget.ES2018),
            new("spread-downlevel-es2017", "const x = <div a={1} {...props} b={2} />;", Target: ScriptTarget.ES2017),
            new("spread-leading-es5", "const x = <div {...props} b={2} />;", Target: ScriptTarget.ES5),
            new("spread-inline-object-es2017", "const x = <div {...{ a: 1, ...middle, b: 2 }} c={3} />;", Target: ScriptTarget.ES2017),
            new("spread-proto-guard-es2017", "const x = <div a={1} {...{ __proto__: proto, b: 2 }} />;", Target: ScriptTarget.ES2017),
            new("spread-proto-leading-es2017", "const x = <div {...{ __proto__: proto, b: 2 }} />;", Target: ScriptTarget.ES2017),
            new("spread-string-proto-es2017", "const x = <div a={1} {...{ \"__proto__\": proto, b: 2 }} />;", Target: ScriptTarget.ES2017),
            new("spread-only-es2018", "const x = <div {...props} />;", Target: ScriptTarget.ES2018),
            new("children-multiline-whitespace", "const x = (\n  <div>\n    Hello\n    world\n    <span>  spaced  </span>\n    {value}\n  </div>\n);", Target: latest),
            new("children-whitespace-only-lines", "const x = <div>\n   \n  \n  <b>a</b>\n</div>;", Target: latest),
            new("children-inline-whitespace", "const x = <p>  leading   and trailing  </p>;", Target: latest),
            new("children-only-spaces", "const x = <div>   </div>;", Target: latest),
            new("children-crlf-and-unicode-whitespace", "const x = <div>\r\n\tfirst\u00a0line\r\n\u2028second   line\r\n</div>;", Target: latest),
            new("children-expressions-empty-and-spread", "const x = <div>{foo}{/* empty */}{...rest}<span /></div>;", Target: latest),
            new("entities-named-and-numeric", "const x = <div title=\"&amp;&lt;&gt;&quot;&apos;&nbsp;&copy; &#65; &#0066; &#x43; &#x1F600; &#128512;\">&hellip; &NotAnEntity; &amp;lt; &&amp; &bogus&amp; &amp&&lt;</div>;", Target: latest),
            new("entities-edge-values", "const x = <div>&#0; &#x; &#; &#X41; &#xD800; &#x110000; &#2147483647; &#2147483648;</div>;", Target: latest),
            new("entities-overflow", "const x = <div>&#999999999999999999999999999999999999999999;&#x7fffffff;&#x80000000;</div>;", Target: latest),
            new("entities-all-named", BuildAllNamedEntitySource(), Target: latest),
            new("nested-fragments", "const x = <><section><Item value={1} /></section><><span>nested</span></> tail</>;", Target: latest),
            new("nested-jsx-in-attributes-and-children", "const x = <Panel header={<Title>Hello &amp; welcome</Title>} footer={<Footer />}>{items.map(item => <Row key={item.id} {...item} />)}</Panel>;", Target: latest),
            new("direct-jsx-attribute-initializer", "const x = <Panel icon=<Icon /> enabled={} />;", Target: latest),
            new("custom-factory-and-fragment", "const x = <><Box id=\"x\" /><svg:path /></>;", Target: latest, ReactNamespace: "Preact", JsxFactory: "h", JsxFragmentFactory: "Fragment"),
            new("qualified-custom-factory", "const x = <><Box /><Item /></>;", Target: latest, JsxFactory: "Preact.h", JsxFragmentFactory: "Preact.Fragment"),
            new("react-namespace-fallback", "const x = <><div /><span /></>;", Target: latest, ReactNamespace: "h"),
            new("jsx-pragmas", "/** @jsx h */\n/** @jsxfrag Frag */\nconst x = <><div /></>;", Target: latest),
            new("qualified-jsx-pragma", "/** @jsx UI.createElement */\nconst x = <div />;", Target: latest),
            new("no-jsx-automatic-option", "const x: number = 1;", ScriptKind: ScriptKind.TS, Target: latest, Jsx: JsxEmit.ReactJSX),
            new("classic-runtime-pragma", "/** @jsxRuntime classic */\nconst x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("utf8-locations-and-text", "/* 前置 */\nconst café = \"😀\";\n/* 注 */\nconst element = <div title=\"λ\">你好</div>;", Target: latest),
            new("typescript-function-jsx", "function render<T>(value: T) {\n    return <Box value={value}>{value ? <span /> : null}</Box>;\n}", Target: latest),
            new("jsx-text-escapes", "const x = <div>quote \" backslash \\ tab\ttext</div>;", Target: latest),
            new("attribute-quote-styles", "const x = <div title='a \"quoted\" \\ path &amp;' single=\"it's\" />;", Target: latest),
            new("empty-fragment", "const x = <></>;", Target: latest),
            new("fragment-inline-text", "const x = <> text </>;", Target: latest),
            new("exported-jsx", "export const view = <div />;", Target: latest),
            new("boolean-shorthand-and-string-children", "const x = <input disabled>text &amp; more</input>;", ScriptKind: ScriptKind.JSX, Target: latest),
            new("automatic-self-closing", "const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-props-and-key", "const x = <div id=\"a\" key=\"k\" count={1} />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-single-child", "const x = <div>Hello</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-multiple-children", "const x = <div><span />text{value}</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-single-spread-child", "const x = <div>{...items}</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-spread-props-es2018", "const x = <div {...props} a={1} key={k} />;", Target: ScriptTarget.ES2018, Jsx: JsxEmit.ReactJSX),
            new("automatic-spread-downlevel-es2017", "const x = <div a={1} {...props} b={2} key=\"k\" />;", Target: ScriptTarget.ES2017, Jsx: JsxEmit.ReactJSX),
            new("automatic-children-prop-es2017", "const x = <div a={1} {...props}>{child}</div>;", Target: ScriptTarget.ES2017, Jsx: JsxEmit.ReactJSX),
            new("automatic-spread-proto-es2017", "const x = <div {...{ __proto__: proto, a: 1 }} />;", Target: ScriptTarget.ES2017, Jsx: JsxEmit.ReactJSX),
            new("automatic-key-after-spread", "const x = <div {...props} key=\"k\" />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-key-after-inline-object", "const x = <div {...{ a: 1 }} key=\"k\" />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-key-after-inline-spread", "const x = <div {...{ ...props }} key=\"k\" />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-mixed-imports", "const x = <><div {...props} key=\"k\" /><span /></>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-fragment-empty", "const x = <></>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-fragment-children", "const x = <><span />tail{value}</>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-member-tag-attributes", "const x = <UI.Button xlink:href=\"#x\" />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-whitespace-only-child", "const x = <div>   </div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-whitespace-and-nested", "const x = <div>\n    line\n    <span>  spaced  </span>\n    {value}\n</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-entities", "const x = <div title=\"a &amp; b\">&#x1F600; &copy;</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-key-expression", "const x = <Comp key={id} />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-key-shorthand", "const x = <Comp key />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-nested-jsx-attribute", "const x = <Panel header={<Title>Hi</Title>} />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-custom-import-source", "const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX, JsxImportSource: "preact"),
            new("automatic-import-source-pragma", "/** @jsxImportSource @emotion/react */\nconst x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-pragma-from-classic-with-export", "/** @jsxRuntime automatic */\nexport const x = <div />;", Target: latest, Jsx: JsxEmit.React),
            new("automatic-commonjs-runtime-import", "module.exports = <div />;", ScriptKind: ScriptKind.JSX, Target: latest, Jsx: JsxEmit.React, JsxImportSource: "preact"),
            new("automatic-script-no-import", "const x = <div />;", ScriptKind: ScriptKind.JSX, Target: latest, Jsx: JsxEmit.React, JsxImportSource: "preact"),
            new("automatic-collision-identifier", "const _jsx = 1, _jsx_1 = 2;\nconst x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-collision-string", "const s = \"_jsx\";\nconst x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-multiple-specifier-sort", "export const x = <><div {...props} key=\"k\" /><span /><b /></>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-dev-basic", "const café = \"😀\"; const x = <div id=\"x\">Hello</div>;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-multiline", "const a = 1;\r\nconst x = (\r\n  <><span /></>\r\n);", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-multi-children-key", "const x = <div key=\"k\"><span />tail{value}</div>;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-prologue", "\"use strict\";\nconst x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-fragment", "const x = <><span /></>;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-custom-runtime", "const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSXDev, JsxImportSource: "preact"),
            new("automatic-dev-collisions", "const _jsxDEV = 0, _jsxDEV_1 = 1, _jsxDEV_2 = 2, _Fragment = 3, _Fragment_1 = 4, _jsxFileName = 5, _jsxFileName_1 = 6;\nconst x = <><span /></>;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-dev-nested-attribute", "const x = <Panel header={<Title>Hi</Title>} />;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("automatic-commonjs-mixed-imports", "module.exports = <><div {...props} key=\"k\" /><span /><b /></>;", ScriptKind: ScriptKind.JSX, Target: latest, Jsx: JsxEmit.React, JsxImportSource: "preact"),
            new("automatic-spread-es5", "const x = <div a={1} {...props}>{child}</div>;", Target: ScriptTarget.ES5, Jsx: JsxEmit.ReactJSX),
            new("automatic-empty-expression-child", "const x = <div>{/* comment */}</div>;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-direct-jsx-attribute", "const x = <Panel icon=<Icon /> />;", Target: latest, Jsx: JsxEmit.ReactJSX),
            new("automatic-custom-prologue-insertion", "const prologue = 1;\nconst second = 2;\nexport const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSXDev, CustomPrologueCount: 2),
            new("automatic-dev-unicode-line-and-column", "const a = 1;\u2028const s = \"😀café\"; const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSXDev),
            new("classic-runtime-pragma-overrides-import-source", "/** @jsxRuntime classic */\nexport const x = <div />;", Target: latest, Jsx: JsxEmit.ReactJSX, JsxImportSource: "preact"),
        ];
    }

    private static string DecodeHex(string hex)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromHexString(hex));
        }
        catch (Exception)
        {
            return "<invalid utf8>";
        }
    }

    private static string BuildAllNamedEntitySource()
    {
        var builder = new StringBuilder("const x = <div>");
        foreach (string name in JsxEntities.Table.Keys)
        {
            builder.Append('&').Append(name).Append(';');
        }

        builder.Append("</div>;");
        return builder.ToString();
    }

    private static (string? Upstream, string? Oracle) ParseArguments(string[] args)
    {
        string? upstream = null;
        string? oracle = null;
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
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> --oracle <main.go>");
            }
        }

        return (upstream, oracle);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "jsxtransform")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string candidate = requestedUpstream ??
            Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string fullPath = Path.GetFullPath(candidate);
        foreach (string internalDirectory in new[]
                 {
                     fullPath,
                     Path.Combine(fullPath, "internal"),
                     Path.Combine(fullPath, "tsc", "internal"),
                 })
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
            if (File.Exists(Path.Combine(tscRoot, "go.mod")) &&
                File.Exists(Path.Combine(tscRoot, "go.sum")) &&
                File.Exists(Path.Combine(internalDirectory, "printer", "printer.go")) &&
                File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")) &&
                File.Exists(Path.Combine(internalDirectory, "transformers", "jsxtransforms", "jsx.go")))
            {
                return Path.GetFullPath(internalDirectory);
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static string PrepareOracleModule(
        string repositoryRoot,
        string internalRoot,
        string oracleSource)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "jsxtransform-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/jsxtransformoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));
            File.Copy(oracleSource, Path.Combine(temporaryDirectory, "main.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
    }

    private static OracleResponse[] RunOracle(string temporaryDirectory, object requests)
    {
        string goExecutable = ResolveGoExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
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
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment.Remove("GOSUMDB");

        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            process.StandardInput.Write(JsonSerializer.Serialize(requests, JsonOptions));
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go JSX oracle exceeded 180 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {stderr.Trim()}");
        }

        return JsonSerializer.Deserialize<OracleResponse[]>(stdout, JsonOptions) ?? [];
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            moduleCache = QueryGoModuleCache();
        }

        if (!string.IsNullOrWhiteSpace(moduleCache))
        {
            string cachedToolchain = Path.Combine(
                moduleCache,
                "golang.org",
                $"toolchain@v0.0.1-{RequiredGoVersion}.{GetGoPlatform()}",
                "bin",
                OperatingSystem.IsWindows() ? "go.exe" : "go");
            if (File.Exists(cachedToolchain))
            {
                return cachedToolchain;
            }
        }

        return "go";
    }

    private static string? QueryGoModuleCache()
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("env");
            startInfo.ArgumentList.Add("GOMODCACHE");
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            string output = process.StandardOutput.ReadToEnd().Trim();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 && output.Length != 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string GetGoPlatform()
    {
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };
        return $"{os}-{architecture}";
    }
}

internal sealed class VerificationResolver : IJsxEmitResolver
{
    private readonly CompilerOptions _compilerOptions;
    private readonly NodeFactory _factory;

    internal VerificationResolver(CompilerOptions compilerOptions, NodeFactory factory)
    {
        _compilerOptions = compilerOptions;
        _factory = factory;
    }

    public Node? GetJsxFactoryEntity(Node location)
    {
        if (location is SourceFile file)
        {
            Pragma? pragma = FindPragma(file, "jsx");
            if (pragma is { Args: { } args } && args.TryGetValue("factory", out PragmaArgument argument))
            {
                Node? entity = ParseEntity(argument.Value);
                if (entity is not null)
                {
                    return entity;
                }
            }
        }

        return ParseEntity(_compilerOptions.JsxFactory);
    }

    public Node? GetJsxFragmentFactoryEntity(Node location)
    {
        if (location is SourceFile file)
        {
            Pragma? pragma = FindPragma(file, "jsxfrag");
            if (pragma is not null)
            {
                return pragma.Value.Args is { } args && args.TryGetValue("factory", out PragmaArgument argument)
                    ? ParseEntity(argument.Value)
                    : null;
            }
        }

        return ParseEntity(_compilerOptions.JsxFragmentFactory);
    }

    public Node? GetReferencedExportContainer(Node node, bool prefixLocals)
    {
        return null;
    }

    public void SetReferencedImportDeclaration(Node node, Node declaration)
    {
    }

    private static Pragma? FindPragma(SourceFile file, string name)
    {
        Pragma? result = null;
        if (file.Pragmas is not null)
        {
            foreach (Pragma pragma in file.Pragmas)
            {
                if (string.Equals(pragma.Name, name, StringComparison.Ordinal))
                {
                    result = pragma;
                }
            }
        }

        return result;
    }

    private Node? ParseEntity(string text)
    {
        if (text.Length == 0)
        {
            return null;
        }

        string[] parts = text.Split('.');
        if (parts.Length == 0)
        {
            return null;
        }

        foreach (string part in parts)
        {
            if (!ScannerClass.IsIdentifierText(part, LanguageVariant.Standard))
            {
                return null;
            }
        }

        Node result = _factory.NewIdentifier(parts[0]);
        for (int index = 1; index < parts.Length; index++)
        {
            result = _factory.NewQualifiedName(result, _factory.NewIdentifier(parts[index]));
        }

        MarkAsSynthetic(result);
        return result;
    }

    private static void MarkAsSynthetic(Node node)
    {
        node.Loc = new TextRange(-1, -1);
        node.ForEachChild(child =>
        {
            MarkAsSynthetic(child);
            return false;
        });
    }
}

internal sealed class OracleRequest
{
    public string Name { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public int ScriptKind { get; set; }

    public int Target { get; set; }

    public int Jsx { get; set; }

    public string ReactNamespace { get; set; } = string.Empty;

    public string JsxFactory { get; set; } = string.Empty;

    public string JsxFragmentFactory { get; set; } = string.Empty;

    public string JsxImportSource { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public int CustomPrologueCount { get; set; }
}

internal sealed class OracleResponse
{
    public string Name { get; set; } = string.Empty;

    public string Hex { get; set; } = string.Empty;

    public string Trace { get; set; } = string.Empty;
}

internal sealed record JsxCase(
    string Name,
    string Source,
    ScriptKind ScriptKind = ScriptKind.TSX,
    ScriptTarget Target = ScriptTarget.ES2022,
    JsxEmit Jsx = JsxEmit.React,
    string ReactNamespace = "",
    string JsxFactory = "",
    string JsxFragmentFactory = "",
    string JsxImportSource = "",
    string FileName = "",
    int CustomPrologueCount = 0);
