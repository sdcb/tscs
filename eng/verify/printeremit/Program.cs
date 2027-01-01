// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer}.
// Apache-2.0 modifications: offline byte-for-byte Go printer differential verifier for TypeScriptCS.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace PrinterEmitVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<EmitCase> cases = BuildCases();
            List<string> commands = new(cases.Count);
            List<string> expectedHex = new(cases.Count);
            foreach (EmitCase emitCase in cases)
            {
                try
                {
                    string actual = EmitWithTypeScriptCS(emitCase);
                    expectedHex.Add(WireHex(actual));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"TypeScriptCS printer failed for case {commands.Count + 1}: {emitCase.Source}\n" +
                        exception.GetType().Name + ": " + exception.Message,
                        exception);
                }

                commands.Add(BuildCommand(emitCase));
            }

            string[] handlerSources =
            [
                "var a = 1, b = [2, ...xs]; f(a ? b : c);",
                "const f = (x) => x ?? 0;",
                "function f(a = 1) { return {a}; }",
                "for (let i = 0; i < n; i++) { if (i) continue; }",
                "({ a: 1, ...b }); new Foo();",
            ];
            List<string> expectedHandlerLines = new(handlerSources.Length);
            foreach (string source in handlerSources)
            {
                (string outputHex, string events) = EmitHandlersWithTypeScriptCS(source);
                expectedHandlerLines.Add(outputHex + "|" + events);
                commands.Add("handlers " + WireHex(source));
            }

            (string Operation, string Source)[] contextScenarios =
            [
                ("comments", "var x = \"é\";"),
                ("noascii", "var x = \"é😀\";"),
                ("multiline", "var o = { a: 1, b: 2 };"),
                ("indirect", "f(a);"),
                ("singleline", "function f() {\n    return 1;\n}\n"),
                ("startnewline", "var x = [a, b];"),
                ("noindent", "var x = a\n    + b;\n"),
                ("surrogate", "var x = \"é\";"),
            ];
            List<string> expectedContextHex = new(contextScenarios.Length);
            foreach ((string operation, string source) in contextScenarios)
            {
                expectedContextHex.Add(WireHex(EmitContextWithTypeScriptCS(operation, source)));
                commands.Add($"context {operation} {WireHex(source)}");
            }

            const string reuseFirst = "/*!\n * header\n */\n\nvar a = 1; // tail\n";
            const string reuseSecond = "// second\nvar b = 2;";
            (string FirstHex, string SecondHex) = EmitReusedPrinterWithTypeScriptCS(reuseFirst, reuseSecond);
            string expectedReuse = FirstHex + "|" + SecondHex;
            commands.Add($"reuse {WireHex(reuseFirst)} {WireHex(reuseSecond)}");

            const string uniqueSource = "var foo = \"bar\"; var baz = 1; var obj = { member: 2n }; let tpl = `raw`;";
            string[] uniqueNames = ["foo", "bar", "baz", "1", "member", "2n", "raw", "missing"];
            List<string> expectedUnique = new(uniqueNames.Length);
            foreach (string name in uniqueNames)
            {
                EmitContext uniqueContext = new();
                SourceFile uniqueFile = ParseSource(uniqueSource, ScriptKind.TS);
                expectedUnique.Add(uniqueContext.IsFileLevelUniqueName(uniqueFile, name, null) ? "1" : "0");
                commands.Add($"unique {WireHex(uniqueSource)} {WireHex(name)}");
            }

            string[] oracleHex = RunOracle(repositoryRoot, temporaryDirectory, commands);
            int totalComparisons = expectedHex.Count + handlerSources.Length + contextScenarios.Length + 1 + uniqueNames.Length;
            if (oracleHex.Length != totalComparisons)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleHex.Length} lines for " +
                    $"{totalComparisons} commands.");
            }

            for (int index = 0; index < expectedHex.Count; index++)
            {
                string actualHex = oracleHex[index].Trim().ToLowerInvariant();
                if (!string.Equals(expectedHex[index], actualHex, StringComparison.Ordinal))
                {
                    EmitCase failedCase = cases[index];
                    string expectedText = EmitWithTypeScriptCS(failedCase);
                    throw new InvalidOperationException(
                        $"Go printer byte mismatch at case {index + 1}:\n" +
                        $"  source:   {EscapeForDisplay(failedCase.Source)}\n" +
                        $"  C# bytes: {expectedHex[index]}\n" +
                        $"  Go bytes: {actualHex}\n" +
                        $"  C# text:  {EscapeForDisplay(expectedText)}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actualHex))}");
                }
            }

            for (int index = 0; index < expectedHandlerLines.Count; index++)
            {
                string actual = oracleHex[expectedHex.Count + index].Trim();
                if (!string.Equals(expectedHandlerLines[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"PrintHandlers lifecycle mismatch at source {index + 1}:\n" +
                        $"  source:   {EscapeForDisplay(handlerSources[index])}\n" +
                        $"  C#:       {EscapeForDisplay(expectedHandlerLines[index])}\n" +
                        $"  Go:       {EscapeForDisplay(actual)}");
                }
            }

            for (int index = 0; index < expectedContextHex.Count; index++)
            {
                string actual = oracleHex[expectedHex.Count + handlerSources.Length + index]
                    .Trim()
                    .ToLowerInvariant();
                if (!string.Equals(expectedContextHex[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"EmitContext scenario mismatch at {contextScenarios[index].Operation}:\n" +
                        $"  C# bytes: {expectedContextHex[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitContextWithTypeScriptCS(contextScenarios[index].Operation, contextScenarios[index].Source))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            int reuseIndex = expectedHex.Count + handlerSources.Length + contextScenarios.Length;
            string actualReuse = oracleHex[reuseIndex].Trim().ToLowerInvariant();
            if (!string.Equals(expectedReuse, actualReuse, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Printer reuse mismatch:\n  C#: {expectedReuse}\n  Go: {actualReuse}");
            }

            for (int index = 0; index < expectedUnique.Count; index++)
            {
                string actual = oracleHex[reuseIndex + 1 + index].Trim();
                if (!string.Equals(expectedUnique[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"IsFileLevelUniqueName mismatch for {uniqueNames[index]}: C#={expectedUnique[index]}, Go={actual}");
                }
            }

            Console.WriteLine(
                $"PASS {cases.Count} real Go printer byte differentials " +
                $"({expectedHex.Sum(hex => hex.Length / 2)} emitted bytes) and " +
                $"{handlerSources.Length} PrintHandlers lifecycle differentials and " +
                $"{contextScenarios.Length + uniqueNames.Length} EmitContext differentials and 1 printer-reuse differential.");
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

    private static string EmitWithTypeScriptCS(EmitCase emitCase)
    {
        SourceFile sourceFile = ParseSource(emitCase.Source, emitCase.ScriptKind);
        PrinterOptions options = new()
        {
            NewLine = emitCase.NewLine,
            Target = emitCase.Target,
            RemoveComments = emitCase.RemoveComments,
            OmitTrailingSemicolon = emitCase.OmitTrailingSemicolon,
            NeverAsciiEscape = emitCase.NeverAsciiEscape,
            PreserveSourceNewlines = emitCase.PreserveSourceNewlines,
            TerminateUnterminatedLiterals = emitCase.TerminateUnterminatedLiterals,
            OnlyPrintJSDocStyle = emitCase.OnlyPrintJSDocStyle,
        };
        Printer printer = new(options, new PrintHandlers(), emitContext: null);
        return printer.Emit(sourceFile, sourceFile);
    }

    private static SourceFile ParseSource(string source, ScriptKind scriptKind)
    {
        const string fileName = "/main.ts";
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            scriptKind);
    }

    private static (string OutputHex, string Events) EmitHandlersWithTypeScriptCS(string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        List<string> events = [];
        PrintHandlers handlers = new()
        {
            OnBeforeEmitNode = node => events.Add("BN:" + (node is null ? "nil" : node.KindString())),
            OnAfterEmitNode = node => events.Add("AN:" + (node is null ? "nil" : node.KindString())),
            OnBeforeEmitNodeList = list => events.Add(list is null
                ? "BL:nil"
                : $"BL:{list.Pos()}:{list.End()}"),
            OnAfterEmitNodeList = list => events.Add(list is null
                ? "AL:nil"
                : $"AL:{list.Pos()}:{list.End()}"),
            OnBeforeEmitToken = node => events.Add("BT:" + (node is null ? "nil" : node.KindString())),
            OnAfterEmitToken = node => events.Add("AT:" + (node is null ? "nil" : node.KindString())),
        };
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF, RemoveComments = true },
            handlers,
            emitContext: null);
        string output = printer.Emit(sourceFile, sourceFile);
        return (WireHex(output), string.Join(',', events));
    }

    private static string EmitContextWithTypeScriptCS(string operation, string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        EmitContext emitContext = new();
        switch (operation)
        {
            case "comments":
            {
                Node node = FindFirstNode(sourceFile, Kind.StringLiteral);
                emitContext.AddSyntheticLeadingComment(node, Kind.MultiLineCommentTrivia, " lead ", false);
                emitContext.AddSyntheticTrailingComment(node, Kind.SingleLineCommentTrivia, " trail", false);
                break;
            }
            case "noascii":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.StringLiteral), EmitFlags.NoAsciiEscaping);
                break;
            case "multiline":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.ObjectLiteralExpression), EmitFlags.MultiLine);
                break;
            case "indirect":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.CallExpression), EmitFlags.IndirectCall);
                break;
            case "singleline":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.Block), EmitFlags.SingleLine);
                break;
            case "startnewline":
            {
                List<Node> identifiers = [];
                CollectNodes(sourceFile, Kind.Identifier, identifiers);
                if (identifiers.Count < 2)
                {
                    throw new InvalidOperationException("startnewline requires two identifiers.");
                }

                emitContext.AddEmitFlags(identifiers[1], EmitFlags.StartOnNewLine);
                break;
            }
            case "noindent":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.BinaryExpression), EmitFlags.NoIndentation);
                break;
            case "surrogate":
                emitContext.AddSyntheticLeadingComment(
                    FindFirstNode(sourceFile, Kind.StringLiteral),
                    Kind.MultiLineCommentTrivia,
                    new string('\uD800', 1),
                    false);
                break;
            default:
                throw new InvalidOperationException("Unknown EmitContext operation: " + operation);
        }

        Printer printer = new(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = operation != "comments",
            },
            new PrintHandlers(),
            emitContext);
        return printer.Emit(sourceFile, sourceFile);
    }

    private static (string FirstHex, string SecondHex) EmitReusedPrinterWithTypeScriptCS(
        string firstSource,
        string secondSource)
    {
        SourceFile firstFile = ParseSource(firstSource, ScriptKind.TS);
        SourceFile secondFile = ParseSource(secondSource, ScriptKind.TS);
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext: null);
        string first = printer.Emit(firstFile, firstFile);
        string second = printer.EmitSourceFile(secondFile);
        return (WireHex(first), WireHex(second));
    }

    private static Node FindFirstNode(Node root, Kind kind)
    {
        List<Node> nodes = [];
        CollectNodes(root, kind, nodes);
        if (nodes.Count == 0)
        {
            throw new InvalidOperationException($"Node kind {kind} was not found.");
        }

        return nodes[0];
    }

    private static void CollectNodes(Node node, Kind kind, List<Node> result)
    {
        if (node.Kind == kind)
        {
            result.Add(node);
        }

        node.ForEachChild(child =>
        {
            CollectNodes(child, kind, result);
            return false;
        });
    }

    private static IReadOnlyList<EmitCase> BuildCases()
    {
        List<EmitCase> cases =
        [];
        AddEmittedCases(cases, "var a = 1; let b = 2, c = a + b; const d = \"x\";");
        AddEmittedCases(cases, "let {a, b: alias = 1, ...rest} = obj; const [first, , ...tail] = items;");
        AddEmittedCases(cases, "a = b = c; a += b * (c + d); a ? b ? c : d : e;");
        AddEmittedCases(cases, "a ?? (b || c); (a && b) ?? c; a || (b ?? c);");
        AddEmittedCases(cases, "a + b * c ** d ** e; a - (b - c); a / (b / c); a << b + c;");
        AddEmittedCases(cases, "a == b < c; (a | b) ^ c & d; ~a; !a;");
        AddEmittedCases(cases, "\"a\" + (\"b\" + \"c\"); a + (b + c); \"a\" + (1 + 2); x * (a * b);");
        AddEmittedCases(cases, "++a; --a; a++; a--; +(+1); -(++a); typeof a; void 0; delete obj.x; await f();");
        AddEmittedCases(cases, "foo(1, ...args); new Foo(); new Foo(1); (new Foo)(); new (foo())(1); new foo().bar();");
        AddEmittedCases(cases, "a.b.c; a?.b?.[c]?.(d); (1).x; 1..toString(); 1e3.toString();");
        AddEmittedCases(cases, "0; 0x1f; 0b101; 0o77; 1.25e+3; 10n; \"a\\n\\u00e9\"; 'b'; /a[b\\/]c/gi; true; false; null; this;");
        AddEmittedCases(cases, "`plain`; `a${b}c${d}e`; tag`x${y}`;");
        AddEmittedCases(cases, "[]; [1, 2, 3]; [, 1, , 2, ]; [...a, b];");
        AddEmittedCases(cases, "({}); ({ a: 1, b, ...rest }); ({ \"x\": 1, [k]: 2, 3: four, });");
        AddEmittedCases(cases, "const f = function named(a, b = 1, ...rest) { return a + b; }; function* gen() { yield 1; yield* other(); }");
        AddEmittedCases(cases, "const g = x => x * 2; const h = (a, b) => ({ a, b }); const i = async (x) => await x;");
        AddEmittedCases(cases, "(function() { return 1; })(); (() => 1)(); (function named() {})();");
        AddEmittedCases(cases, "({a: 1, b: 2}); ({a: 1});");
        AddEmittedCases(cases, "{ var x = 1; x; }");
        AddEmittedCases(cases, "if (a) b(); else if (c) d(); else { e(); }");
        AddEmittedCases(cases, "while (a) { break; } do x++; while (a);");
        AddEmittedCases(cases, "for (let i = 0; i < 3; i++) { continue; } for (const k in obj) f(k); for (const v of list) f(v);");
        AddEmittedCases(cases, "outer: for (;;) { break outer; }");
        AddEmittedCases(cases, "switch (x) { case 1: a(); break; case 2: case 3: { b(); } break; default: c(); }");
        AddEmittedCases(cases, "try { throw new Error(\"x\"); } catch (e) { log(e); } finally { done(); }");
        AddEmittedCases(cases, "try { f(); } catch { recover(); }");
        AddEmittedCases(cases, "function f(a) { if (a) return; return a + 1; }");
        AddEmittedCases(cases, "with (scope) { value = 1; } debugger; ;");
        AddEmittedCases(cases, "var x =\n  a +\n  b;\nvar y = obj\n  .prop\n  [key];\n");
        AddEmittedCases(cases, "var x = (a, b), y = (a ? b : c); f((a, b), c ? d : e);");
        AddEmittedCases(cases, "#!/usr/bin/env node\nvar x = 1;\n");
        AddEmittedCases(cases, "var café = \"é😀\"; café.属性 = \"值\";");
        AddEmittedCases(cases, "var \\u0061 = 1; \\u{62}cd = a;");
        AddEmittedCases(cases, "new Foo(...args, 1,); f(1, 2,); [1, 2,]; ({a: 1,});");
        AddEmittedCases(cases, "a = b ? c ? d : e : f ? g : h; a && (b || c); (a || b) && c;");
        AddEmittedCases(cases, "class A {} class B extends A { x = 1; y; constructor(a) { this.a = a; } method(b = 2) { return this.a + b; } static s() {} get value() { return this.x; } set value(v) { this.x = v; } static { init(); } ; }");
        AddEmittedCases(cases, "const C = class Named extends Base { #x = 1; get value() { return this.#x; } }; (class {});");
        AddEmittedCases(cases, "({ m(a) { return a; }, *g() { yield 1; }, async f() {}, get x() { return 1; }, set x(v) { this._x = v; }, [key]() {} });");
        AddEmittedCases(cases, "({ async *gen(a) { yield await a; }, 'quoted'(x) { return x; }, 1() {} });");
        AddEmittedCases(cases, "10_000; 0x1_F; 0b1010_0101; 1.2_3e+4_5; 10_000n;");
        AddEmittedCases(cases, """var π = 3.14; let \u{1D49C} = π;""");
        AddEmittedCases(cases, "using resource = acquire(); async function f() { await using later = open(); }");
        cases.Add(new EmitCase("var a = \"unterminated\nvar b = 1;", RemoveComments: true));
        cases.Add(new EmitCase("var a = \"unterminated\nvar b = 1;", RemoveComments: true, TerminateUnterminatedLiterals: true));
        AddCommentCases(cases);
        return cases;
    }

    private static void AddEmittedCases(List<EmitCase> cases, string source)
    {
        cases.Add(new EmitCase(source));
        cases.Add(new EmitCase(source, NewLine: NewLineKind.CRLF));
        cases.Add(new EmitCase(source, RemoveComments: false));
        cases.Add(new EmitCase(source, OmitTrailingSemicolon: true));
        cases.Add(new EmitCase(source, Target: ScriptTarget.ES2021));
        cases.Add(new EmitCase(source, NeverAsciiEscape: true));
        cases.Add(new EmitCase(source, PreserveSourceNewlines: true));
    }

    private static void AddCommentCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "// leading\nvar x = 1; // trailing\n/* block */ var y = 2;\n",
            "/*! pinned */\n\nvar x = 1;\n",
            "// one\n// two\n/* three */\nvar x = /* value */ 1 + /* rhs */ 2; // end\n",
            "function f() {\n    /* first\n     * second\n       third */\n    return 1;\n}\n",
            "/* café 😀 */\nvar é = \"é😀\"; // 尾注释\n",
            "var a = 1, /* B */ b = 2; f(/* A */ a, /* B */ b); [1, /* hole */, 2]; ({ a: /* v */ 1, /* next */ b });",
            "var a = [\n  1, // one\n  2 // two\n];\n",
            "/** doc\n * @param x value\n */\nfunction f(x) { return x; }\n/** @type {number} */ var y = 1;\n",
            "/// <reference path=\"x.ts\" />\n/*! license */\nvar z = 1;\n",
            "var x = a /* left */ + /* right */ b; a\n // dot\n .b;\n",
            "f(/* empty */); [/* empty */]; ({ /* empty */ });\n",
            "function f() { // start\n return 1; // ret\n} // after\n",
            "#!/usr/bin/env node\n// after shebang\nvar x = 1;\n",
            "/* first line\n\n   third line */\n\n/* detached two */\n\nvar value = 1; /*! keep */\n",
        ];

        foreach (string source in sources)
        {
            cases.Add(new EmitCase(source, RemoveComments: false));
            cases.Add(new EmitCase(source, RemoveComments: true));
            cases.Add(new EmitCase(source, RemoveComments: false, NewLine: NewLineKind.CRLF));
            cases.Add(new EmitCase(source, RemoveComments: false, OnlyPrintJSDocStyle: true));
            cases.Add(new EmitCase(source, RemoveComments: false, PreserveSourceNewlines: true));
            cases.Add(new EmitCase(source, RemoveComments: false, OmitTrailingSemicolon: true));
        }

        string surrogateSource = "var s = \"" + new string('\uD800', 1) + "\"; /* " + new string('\uDC00', 1) + " */\n";
        cases.Add(new EmitCase(surrogateSource, RemoveComments: false));
        cases.Add(new EmitCase(surrogateSource, RemoveComments: true));
    }

    private static string BuildCommand(EmitCase emitCase)
    {
        return string.Join(
            ' ',
            "emit",
            ((int)emitCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            ((int)emitCase.NewLine).ToString(CultureInfo.InvariantCulture),
            ((int)emitCase.Target).ToString(CultureInfo.InvariantCulture),
            BoolBit(emitCase.RemoveComments),
            BoolBit(emitCase.OmitTrailingSemicolon),
            BoolBit(emitCase.NeverAsciiEscape),
            BoolBit(emitCase.PreserveSourceNewlines),
            BoolBit(emitCase.TerminateUnterminatedLiterals),
            BoolBit(emitCase.OnlyPrintJSDocStyle),
            WireHex(emitCase.Source));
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

        throw new ArgumentException("Usage: PrinterEmitVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "printeremit")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string[] candidates = requestedUpstream is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [requestedUpstream];
        foreach (string candidate in candidates)
        {
            foreach (string internalDirectory in CandidateInternalDirectories(candidate))
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static IEnumerable<string> CandidateInternalDirectories(string candidate)
    {
        string fullPath = Path.GetFullPath(candidate);
        yield return fullPath;
        yield return Path.Combine(fullPath, "internal");
        yield return Path.Combine(fullPath, "tsc", "internal");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
               File.Exists(Path.Combine(tscRoot, "go.sum")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "printer.go")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "emitcontext.go")) &&
               File.Exists(Path.Combine(internalDirectory, "parser", "parser.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "printeremit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/printeremitoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "oracle", "main.go"),
                Path.Combine(temporaryDirectory, "main.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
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
            ProcessStartInfo startInfo = new()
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
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException();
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

    private static string[] RunOracle(
        string repositoryRoot,
        string temporaryDirectory,
        IReadOnlyList<string> commands)
    {
        _ = repositoryRoot;
        string goExecutable = ResolveGoExecutable();
        ProcessStartInfo startInfo = new()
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

        using Process process = new() { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (string command in commands)
            {
                process.StandardInput.WriteLine(command);
            }
        }
        catch (IOException)
        {
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go printer oracle exceeded 180 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        string normalized = standardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    private static string DecodeOracleHex(string hex)
    {
        try
        {
            byte[] bytes = Convert.FromHexString(hex);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return "<invalid>";
        }
    }

    private static string EscapeForDisplay(string value)
    {
        return JsonSerializer.Serialize(value);
    }

    private static string BoolBit(bool value) => value ? "1" : "0";

    private static string WireHex(string value)
    {
        return value.Length == 0
            ? "-"
            : Convert.ToHexString(EncodeJSStringBytes(value)).ToLowerInvariant();
    }

    private static byte[] EncodeJSStringBytes(string value)
    {
        List<byte> bytes = new(value.Length + 4);
        for (int index = 0; index < value.Length;)
        {
            int ch = JsStringEncoding.DecodeRune(value, index, out int charCount, out _);
            if (ch <= 0x7F)
            {
                bytes.Add((byte)ch);
            }
            else if (ch <= 0x7FF)
            {
                bytes.Add((byte)(0xC0 | (ch >> 6)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else if (ch <= 0xFFFF)
            {
                bytes.Add((byte)(0xE0 | (ch >> 12)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (ch >> 18)));
                bytes.Add((byte)(0x80 | ((ch >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }

            index += charCount;
        }

        return bytes.ToArray();
    }
}

internal sealed record EmitCase(
    string Source,
    ScriptKind ScriptKind = ScriptKind.TS,
    NewLineKind NewLine = NewLineKind.LF,
    ScriptTarget Target = ScriptTarget.ES5,
    bool RemoveComments = true,
    bool OmitTrailingSemicolon = false,
    bool NeverAsciiEscape = false,
    bool PreserveSourceNewlines = false,
    bool TerminateUnterminatedLiterals = false,
    bool OnlyPrintJSDocStyle = false);
