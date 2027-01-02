// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/checker/flow.go
// (getReturnTypeFromBody, checkAndAggregateReturnExpressionTypes,
// functionHasImplicitReturn, mayReturnNever, isConstantReference, isSymbolAssigned),
// parser/binder APIs, and a pinned Go oracle compiled through a temporary overlay.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the
// Checker/ReturnInference slice using real parsed and bound source files.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckReturnVerifier;

internal static class Program
{
    private sealed record Fixture(
        string Key,
        string Source,
        short TargetKind,
        string? TargetName = null,
        string Mode = "body",
        bool StrictNullChecks = true);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<Fixture> fixtures = Fixtures();
            List<string> expected = BuildExpected(fixtures);
            List<string> actual = await RunGoOracleAsync(upstreamInternal, fixtures);
            Compare(expected, actual);
            int gapChecks = VerifyExplicitGaps();
            int identityChecks = VerifyIdentityAndCaching();

            Console.WriteLine(
                $"PASS checkreturn: {expected.Count.ToString(CultureInfo.InvariantCulture)} strict Go differential observations " +
                $"across {fixtures.Count.ToString(CultureInfo.InvariantCulture)} fixtures cover expression and block bodies, " +
                "multiple returns, branches, loops, void and bare returns, strict-null augmentation, contextual widening, " +
                "ordinary calls, and bare recursive never inference; " +
                $"{gapChecks.ToString(CultureInfo.InvariantCulture)} explicit gap checks and " +
                $"{identityChecks.ToString(CultureInfo.InvariantCulture)} identity/cache checks passed.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures()
    {
        const short declaration = (short)Kind.FunctionDeclaration;
        const short functionExpression = (short)Kind.FunctionExpression;
        const short arrow = (short)Kind.ArrowFunction;

        return
        [
            new("body.missing", "declare function f(): number;", declaration, "f"),
            new("expr.arrow.identifier", "const f = (x: number) => x;", arrow),
            new("expr.function.string", "const f = function () { return \"ok\"; };", functionExpression),
            new("block.single.number", "function f() { return 1; }", declaration, "f"),
            new("block.single.string", "function f() { return \"ok\"; }", declaration, "f"),
            new("block.single.boolean", "function f() { return true; }", declaration, "f"),
            new(
                "block.multiple.if",
                "function f(c: boolean) { if (c) { return 1; } return \"ok\"; }",
                declaration,
                "f"),
            new(
                "block.ifelse",
                "function f(c: boolean) { if (c) { return true; } else { return 2; } }",
                declaration,
                "f"),
            new(
                "block.nested.branches",
                "function f(a: boolean, b: number) { if (a) { if (b > 0) { return \"a\"; } else { return 1; } } else { while (a) { return true; } } return 2; }",
                declaration,
                "f"),
            new(
                "block.switch",
                "function f(x: number) { switch (x) { case 1: return \"one\"; default: return 2; } }",
                declaration,
                "f"),
            new(
                "block.try.catch",
                "function f() { try { return 1; } catch { return \"err\"; } }",
                declaration,
                "f"),
            new(
                "block.loop.while.implicit",
                "function f(c: boolean) { while (c) { return 1; } }",
                declaration,
                "f"),
            new(
                "block.loop.do.return",
                "function f() { do { return \"x\"; } while (false); }",
                declaration,
                "f"),
            new(
                "block.loop.for.multiple",
                "function f(c: boolean) { for (let i = 0; i < 2; i++) { if (c) { return 1; } } return \"z\"; }",
                declaration,
                "f"),
            new("block.no.return", "function f() { }", declaration, "f"),
            new("block.bare.return", "function f() { return; }", declaration, "f"),
            new("block.if.bare.return", "function f(c: boolean) { if (c) { return; } }", declaration, "f"),
            new(
                "block.mixed.bare.strict",
                "function f(c: boolean) { if (c) { return 1; } return; }",
                declaration,
                "f"),
            new(
                "block.mixed.bare.loose",
                "function f(c: boolean) { if (c) { return 1; } return; }",
                declaration,
                "f",
                StrictNullChecks: false),
            new(
                "block.unreachable.return",
                "function f() { return 1; return \"later\"; }",
                declaration,
                "f"),
            new(
                "block.throw.after.return",
                "function f() { return 1; throw \"no\"; }",
                declaration,
                "f"),
            new("block.only.throw", "function f() { throw 1; }", declaration, "f"),
            new("block.recursive.declaration", "function f() { return f(); }", declaration, "f"),
            new("block.recursive.arrow", "const f = () => { return f(); };", arrow),
            new(
                "block.recursive.function",
                "const f = function g() { return g(); };",
                functionExpression),
            new(
                "block.recursive.mixed",
                "function f(c: boolean) { if (c) { return 1; } return f(); }",
                declaration,
                "f"),
            new(
                "block.recursive.with.bare",
                "function f(c: boolean) { if (c) { return f(); } return; }",
                declaration,
                "f"),
            new(
                "block.call.helper.number",
                "function helper(): number { return 1; } function f() { return helper(); }",
                declaration,
                "f"),
            new(
                "block.call.helper.union",
                "function helper(c: boolean): string | number { return c ? \"n\" : 1; } function f() { return helper(true); }",
                declaration,
                "f"),
            new(
                "block.call.helper.literal",
                "function helper(): \"yes\" { return \"yes\"; } function f() { return helper(); }",
                declaration,
                "f"),
            new(
                "block.call.never",
                "function stop(): never { throw 1; } function f() { return stop(); }",
                declaration,
                "f"),
            new(
                "block.conditional.expression",
                "function f(c: boolean) { return c ? 1 : \"x\"; }",
                declaration,
                "f"),
            new(
                "block.multiple.same.widen",
                "function f(c: boolean) { if (c) { return \"x\"; } return \"y\"; }",
                declaration,
                "f"),
            new("block.unicode.string", "function f() { return \"你好\"; }", declaration, "f"),
            new(
                "contextual.literal.preserve",
                "let f: () => \"yes\" = () => \"no\";",
                arrow,
                Mode: "contextual"),
            new(
                "contextual.number.widen",
                "let f: () => number = () => 1;",
                arrow,
                Mode: "contextual"),
            new(
                "contextual.undefined",
                "let f: () => number | undefined = () => { return; };",
                arrow,
                Mode: "contextual"),
            new(
                "contextual.void",
                "let f: () => number = () => { };",
                arrow,
                Mode: "contextual"),
            new(
                "contextual.function.literal",
                "let f: () => \"yes\" = function () { return \"no\"; };",
                functionExpression,
                Mode: "contextual"),
            new(
                "skipgeneric.number",
                "function f() { return 1; }",
                declaration,
                "f",
                Mode: "skipGeneric"),
        ];
    }

    private static List<string> BuildExpected(IReadOnlyList<Fixture> fixtures)
    {
        var lines = new List<string>();
        foreach (Fixture fixture in fixtures)
        {
            try
            {
                RunFixture(fixture, lines);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                throw new InvalidDataException(
                    $"C# fixture '{fixture.Key}' failed:\n{exception}",
                    exception);
            }
        }

        return lines;
    }

    private static void RunFixture(Fixture fixture, List<string> lines)
    {
        void Emit(string field, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "nil",
            };
            lines.Add(fixture.Key + "." + field + "\t" + text);
        }

        SourceFile file = ParseAndBindSource(fixture.Source);
        Checker checker = CreateChecker(fixture.StrictNullChecks);
        InitializeFileGlobals(checker, file);
        Node node = FindTarget(file, fixture);
        Emit("node.kind", ((short)node.Kind).ToString(CultureInfo.InvariantCulture));
        Emit("node.pos", node.Pos());
        Emit("node.end", node.End());

        if (fixture.Mode == "contextual")
        {
            Node declaration = FindNodes(file, Kind.VariableDeclaration)[0];
            CheckerType contextualType = checker.GetTypeFromTypeNode(
                NodeAccessors.Type(declaration)
                ?? throw new InvalidOperationException("Contextual fixture has no type annotation."));
            CheckerType contextResult = checker.CheckFunctionExpressionWithContextualType(
                node,
                contextualType,
                CheckMode.Normal);
            Emit("context.type", TypeSummary(checker, contextResult));
        }

        CheckMode checkMode = fixture.Mode == "skipGeneric"
            ? CheckMode.SkipGenericFunctions
            : CheckMode.Normal;
        CheckerType result = checker.GetReturnTypeFromBodyForFunctions(node, checkMode);
        Emit("returnBody", TypeSummary(checker, result));
    }

    private static Checker CreateChecker(bool strictNullChecks)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            CompilerOptions = new CompilerOptions(),
        };
        checker.UndefinedSymbol = checker.NewSymbol(SymbolFlags.Property, "undefined");
        checker.ArgumentsSymbol = checker.NewSymbol(SymbolFlags.Property, "arguments");
        checker.RequireSymbol = checker.NewSymbol(SymbolFlags.Property, "require");
        checker.UnknownSymbol = checker.NewSymbol(SymbolFlags.Property, "unknown");
        checker.InitializePrimitiveTypes();
        checker.ValueSymbolLinks.Get(checker.UnknownSymbol).ResolvedType = checker.ErrorType;
        checker.InitializeExpressionTypes();
        return checker;
    }

    private static void InitializeFileGlobals(Checker checker, SourceFile file)
    {
        checker.Files = [file];
        if (AstApi.IsExternalOrCommonJSModule(file) || file.Locals is null)
        {
            return;
        }

        foreach ((_, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is not null)
            {
                checker.MergeGlobalSymbol(symbol);
            }
        }
    }

    private static SourceFile ParseAndBindSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/return.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindTarget(SourceFile file, Fixture fixture)
    {
        Kind targetKind = (Kind)fixture.TargetKind;
        var matches = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                Node? name = NodeAccessors.Name(current);
                if (fixture.TargetName is null ||
                    (name is not null && NodeAccessors.Text(name) == fixture.TargetName))
                {
                    matches.Add(current);
                }
            }

            return current.ForEachChild(Visit);
        }

        _ = file.ForEachChild(Visit);
        if (matches.Count == 0)
        {
            throw new InvalidDataException(
                $"Fixture '{fixture.Key}' did not contain target {targetKind} '{fixture.TargetName}'.");
        }

        return matches[0];
    }

    private static List<Node> FindNodes(SourceFile file, Kind kind)
    {
        var result = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                result.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        _ = file.ForEachChild(Visit);
        return result;
    }

    private static string TypeSummary(Checker checker, CheckerType? type, int depth = 0)
    {
        if (type is null)
        {
            return "nil";
        }

        if (depth > 8)
        {
            throw new InvalidDataException("Type summary recursion exceeded its bound.");
        }

        string body;
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            CheckerType[] constituents = type.Types() ?? [];
            body = "union[" + string.Join(
                "|",
                constituents.Select(constituent => TypeSummary(checker, constituent, depth + 1))) + "]";
        }
        else if ((type.Flags() & TypeFlags.Freshable) != 0)
        {
            object value = type.AsLiteralType().ValueData
                ?? throw new InvalidOperationException("Literal type has no value.");
            string valueText = value switch
            {
                string text => "s:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
                Number number => "n:" + number.Value.ToString("R", CultureInfo.InvariantCulture),
                bool boolean => boolean ? "b:true" : "b:false",
                PseudoBigInt bigInt => "bi:" + bigInt.ToString(),
                _ => throw new InvalidDataException("Unsupported literal summary value."),
            };
            body = "lit=" + valueText +
                ";fresh=" + (Checker.IsFreshLiteralType(type) ? "true" : "false");
        }
        else if ((type.Flags() & TypeFlags.Intrinsic) != 0)
        {
            body = "intr=" + type.AsIntrinsicType().IntrinsicName();
        }
        else if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            body = "tp=" + NormalizeSymbolName(type.SymbolValue?.Name() ?? "");
        }
        else if ((type.Flags() & TypeFlags.Object) != 0)
        {
            string symbol = NormalizeSymbolName(type.SymbolValue?.Name() ?? "");
            string reference = "";
            if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                CheckerType[] arguments = type.AsTypeReference()?.ResolvedTypeArguments ?? [];
                reference = ";ta=[" + string.Join(
                    "|",
                    arguments.Select(argument => TypeSummary(checker, argument, depth + 1))) + "]";
            }

            Signature[] callSignatures = checker.GetSignaturesOfType(type, SignatureKind.Call) ?? [];
            string calls = string.Join(
                "|",
                callSignatures.Select(signature => SignatureSummary(checker, signature)));
            body = "sym=" + symbol + reference + ";calls=[" + calls + "]";
        }
        else
        {
            body = "other";
        }

        return "T(f=" + ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) +
            ",o=" + ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture) +
            ",b=" + body + ")";
    }

    private static string SignatureSummary(Checker checker, Signature signature)
    {
        int parameterCount = checker.GetParameterCount(signature);
        var parameters = new string[parameterCount];
        for (int index = 0; index < parameterCount; index++)
        {
            parameters[index] = TypeSummary(checker, checker.GetTypeAtPosition(signature, index));
        }

        CheckerType? returnType = checker.GetFunctionExpressionReturnTypeOfSignature(signature);
        CompositeSignature? composite = signature.GetComposite();
        string compositeSummary = composite is null
            ? "0"
            : (composite.IsUnionData ? "u" : "i") +
              (composite.SignaturesData?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
        return "flags=" + ((uint)signature.Flags()).ToString(CultureInfo.InvariantCulture) +
            ";pc=" + parameterCount.ToString(CultureInfo.InvariantCulture) +
            ";min=" + checker.GetMinArgumentCount(signature).ToString(CultureInfo.InvariantCulture) +
            ";rest=" + (checker.HasEffectiveRestParameter(signature) ? "true" : "false") +
            ";tp=" + (signature.TypeParameters()?.Length ?? 0).ToString(CultureInfo.InvariantCulture) +
            ";comp=" + compositeSummary +
            ";params=[" + string.Join("|", parameters) + "]" +
            ";return=" + TypeSummary(checker, returnType);
    }

    private static string NormalizeSymbolName(string name) =>
        name.Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);

    private static int VerifyExplicitGaps()
    {
        ExpectGap(
            "async return inference",
            "const f = async () => 1;",
            Kind.ArrowFunction,
            "async");
        ExpectGap(
            "generator return inference",
            "function* f() { return 1; }",
            Kind.FunctionDeclaration,
            "generator");
        return 2;
    }

    private static void ExpectGap(string name, string source, Kind kind, string expectedToken)
    {
        SourceFile file = ParseAndBindSource(source);
        Checker checker = CreateChecker(strictNullChecks: true);
        Node node = FindNodes(file, kind)[0];
        try
        {
            _ = checker.GetReturnTypeFromBodyForFunctions(node, CheckMode.Normal);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException($"Expected explicit unsupported gap for {name}.");
    }

    private static int VerifyIdentityAndCaching()
    {
        SourceFile file = ParseAndBindSource(
            "function f(c: boolean) { if (c) { return 1; } return \"ok\"; }");
        Checker checker = CreateChecker(strictNullChecks: true);
        InitializeFileGlobals(checker, file);
        Node fn = FindNodes(file, Kind.FunctionDeclaration)[0];
        List<Node> returns = FindNodes(file, Kind.ReturnStatement);
        Node[] expressions = returns
            .Select(statement => NodeAccessors.Expression(statement)
                ?? throw new InvalidOperationException("Return statement has no expression."))
            .ToArray();
        if (expressions.Any(expression => checker.TypeNodeLinks.TryGet(expression)?.ResolvedType is not null))
        {
            throw new InvalidDataException("Return expressions were cached before body inference.");
        }

        CheckerType first = checker.GetReturnTypeFromBodyForFunctions(fn, CheckMode.Normal);
        CheckerType second = checker.GetReturnTypeFromBodyForFunctions(fn, CheckMode.Normal);
        if (!ReferenceEquals(first, second) ||
            expressions.Any(expression => checker.TypeNodeLinks.TryGet(expression)?.ResolvedType is null))
        {
            throw new InvalidDataException(
                "Repeated return inference did not preserve result identity and return-expression caching.");
        }

        SourceFile skippedFile = ParseAndBindSource("function f() { return 1; }");
        Checker skippedChecker = CreateChecker(strictNullChecks: true);
        InitializeFileGlobals(skippedChecker, skippedFile);
        Node skippedFn = FindNodes(skippedFile, Kind.FunctionDeclaration)[0];
        Node skippedExpression = NodeAccessors.Expression(FindNodes(skippedFile, Kind.ReturnStatement)[0])
            ?? throw new InvalidOperationException("Skipped return statement has no expression.");
        _ = skippedChecker.GetReturnTypeFromBodyForFunctions(skippedFn, CheckMode.TypeOnly);
        if (skippedChecker.TypeNodeLinks.TryGet(skippedExpression)?.ResolvedType is not null)
        {
            throw new InvalidDataException("Non-normal check mode unexpectedly cached a return expression.");
        }

        SourceFile duplicateFile = ParseAndBindSource("function f() { return 1; return 1; }");
        Checker duplicateChecker = CreateChecker(strictNullChecks: true);
        InitializeFileGlobals(duplicateChecker, duplicateFile);
        Node duplicateFn = FindNodes(duplicateFile, Kind.FunctionDeclaration)[0];
        List<Node> duplicateReturns = FindNodes(duplicateFile, Kind.ReturnStatement);
        _ = duplicateChecker.GetReturnTypeFromBodyForFunctions(duplicateFn, CheckMode.Normal);
        CheckerType? duplicateFirst = duplicateChecker.TypeNodeLinks.TryGet(
            NodeAccessors.Expression(duplicateReturns[0])!)?.ResolvedType;
        CheckerType? duplicateSecond = duplicateChecker.TypeNodeLinks.TryGet(
            NodeAccessors.Expression(duplicateReturns[1])!)?.ResolvedType;
        if (duplicateFirst is null || !ReferenceEquals(duplicateFirst, duplicateSecond))
        {
            throw new InvalidDataException("Duplicate literal return expressions did not reuse cached type identity.");
        }

        return 3;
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
            : [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        IReadOnlyList<Fixture> fixtures)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkreturn-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkreturn_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = ResolveGoCommand();
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                    ["TSCS_CHECK_RETURN_FIXTURES"] = JsonSerializer.Serialize(fixtures, JsonOptions),
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkreturnoooracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckReturnOracle(os.Getenv(\"TSCS_CHECK_RETURN_FIXTURES\")) {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static string ResolveGoCommand()
    {
        if (Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } explicitGo)
        {
            return explicitGo;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            string? goPath = Environment.GetEnvironmentVariable("GOPATH");
            moduleCache = !string.IsNullOrWhiteSpace(goPath)
                ? Path.Combine(goPath, "pkg", "mod")
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "go",
                    "pkg",
                    "mod");
        }

        string architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "386",
            Architecture.Arm64 => "arm64",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string platform = (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "darwin") +
            "-" + architecture;
        string executable = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string cached = Path.Combine(
            moduleCache,
            "golang.org",
            "toolchain@v0.0.1-go1.27.4." + platform,
            "bin",
            executable);
        return File.Exists(cached) ? cached : "go";
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {fileName}.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Go oracle failed with exit code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.\n" +
                stderr + stdout);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var mismatches = new List<string>();
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                mismatches.Add(
                    $"line {index + 1}:\nC#: {expectedText}\nGo: {actualText}");
                if (mismatches.Count == 12)
                {
                    break;
                }
            }
        }


        if (mismatches.Count > 0)
        {
            throw new InvalidDataException(
                "Go oracle mismatches:\n" + string.Join("\n", mismatches));
        }
    }
}
