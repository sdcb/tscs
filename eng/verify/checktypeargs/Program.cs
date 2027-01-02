// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline Go differential verifier for defaulted and
// omitted generic type arguments over real parsed/bound declarations and the
// bundled standard-library corpus.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckTypeArgsVerifier;

internal static class Program
{
    private readonly record struct FixtureSpec(
        string Id,
        string Source,
        string ScriptKind,
        bool StrictNullChecks,
        bool NoImplicitAny,
        bool DirectFill,
        string[] Names);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> actual = RunCSharp(upstreamInternal);
            List<string> expected = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int sharedChecks = VerifySharedGetterIntegration();
            Console.WriteLine(
                "ALL PASSED: Checker/TypeArguments " +
                actual.Count.ToString(CultureInfo.InvariantCulture) +
                " observations matched Go, including bundled lib.es2015.iterable.d.ts; " +
                sharedChecks.ToString(CultureInfo.InvariantCulture) +
                " shared getter integration checks passed");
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
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static List<FixtureSpec> Fixtures(string upstreamInternal)
    {
        string iterablePath = Path.Combine(
            upstreamInternal,
            "bundled",
            "libs",
            "lib.es2015.iterable.d.ts");
        string corpus = File.ReadAllText(iterablePath, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        corpus += "\nlet corpusIterable: Iterable<number>;\n" +
            "let corpusIterablePartial: Iterable<number, string>;\n" +
            "let corpusIterableFull: Iterable<number, string, boolean>;\n" +
            "let corpusIteratorResult: IteratorResult<number>;\n" +
            "let corpusIteratorResultExplicit: IteratorResult<number, string>;\n";

        return
        [
            new(
                "alias.basic",
                "type Box<T = string> = T; let a: Box; let b: Box<number>; let c: Box;",
                "TS", true, false, false, ["a", "b", "c"]),
            new(
                "alias.literal",
                "type Lit<T = \"x\"> = T; let a: Lit; let b: Lit<number>;",
                "TS", true, false, false, ["a", "b"]),
            new(
                "alias.chain",
                "type Chain<T = string, U = T> = U; let a: Chain; let b: Chain<number>; let c: Chain<boolean, number>;",
                "TS", true, false, false, ["a", "b", "c"]),
            new(
                "alias.nestedDefault",
                "type Id<X> = X; type Box<T = string, U = Id<T>> = U; let a: Box; let b: Box<number>;",
                "TS", true, false, false, ["a", "b"]),
            new(
                "alias.forward",
                "type Forward<T = U, U = string> = T; let a: Forward;",
                "TS", true, false, false, ["a"]),
            new(
                "alias.circular",
                "type Loop<T = Loop> = T; let a: Loop;",
                "TS", true, false, false, ["a"]),
            new(
                "alias.jsDefaults",
                "type J<T = unknown> = T; type O<T = {}> = T; type S<T = string> = T; let a: J; let b: O; let c: S;",
                "JS", true, false, false, ["a", "b", "c"]),
            new(
                "interface.basic",
                "interface Box<T = string> { value: T; } let a: Box; let b: Box<number>; let c: Box;",
                "TS", true, false, false, ["a", "b", "c"]),
            new(
                "interface.partial",
                "type Id<X> = X; interface Pair<T, U = T> { first: T; second: U; } interface Wrap<T = string, U = Id<T>> { item: U; } let a: Pair<number>; let b: Pair<string, boolean>; let c: Pair<string, boolean>; let d: Wrap; let e: Wrap<number>;",
                "TS", true, false, false, ["a", "b", "c", "d", "e"]),
            new(
                "interface.jsImplicit",
                "interface Box<T = unknown> { value: T; } interface EmptyBox<T = {}> { value: T; } let a: Box; let b: Box<string>; let c: EmptyBox;",
                "JS", true, false, false, ["a", "b", "c"]),
            new(
                "interface.jsNoImplicitAny",
                "interface Box<T = unknown> { value: T; } interface EmptyBox<T = {}> { value: T; } let a: Box; let b: Box<string>; let c: EmptyBox;",
                "JS", true, true, false, ["a", "b", "c"]),
            new(
                "fill.chain",
                "type Multi<T = string, U = T, V = number, W = boolean> = W; let probe: Multi;",
                "TS", true, false, true, ["probe"]),
            new(
                "fill.jsCoercion",
                "type Multi<T = unknown, U = T, V = number> = V; let probe: Multi;",
                "TS", true, false, true, ["probe"]),
            new(
                "constraints",
                "interface TwoBounds<T extends string, U extends T = T> {} interface AnyBound<T extends any> {} let probe: TwoBounds<string, string>; let anyProbe: AnyBound<string>;",
                "TS", true, false, false, ["probe", "anyProbe"]),
            new(
                "constraints.reverseChain",
                "interface Chain<U extends T, T extends string> {} let probe: Chain<string, string>;",
                "TS", true, false, false, ["probe"]),
            new(
                "constraints.circular",
                "interface Cycle<T extends U, U extends T> {} let probe: Cycle<string, string>;",
                "TS", true, false, false, ["probe"]),
            new(
                "reference.lookup",
                "type Id<T = string> = T; interface Box<U = number> {} let a: Id; let b: Box; let c: string;",
                "TS", true, false, false, ["a", "b", "c"]),
            new(
                "corpus.libIterable",
                corpus,
                "TS", true, false, false,
                [
                    "corpusIterable",
                    "corpusIterablePartial",
                    "corpusIterableFull",
                    "corpusIteratorResult",
                    "corpusIteratorResultExplicit",
                ]),
        ];
    }

    private static List<string> RunCSharp(string upstreamInternal)
    {
        var lines = new List<string>();
        foreach (FixtureSpec fixture in Fixtures(upstreamInternal))
        {
            SourceFile file = ParseAndBind(fixture);
            Checker checker = NewChecker(fixture, file);
            var resolved = new List<(string Name, CheckerType Type)>();
            CheckerType[]? firstTypeParameters = null;
            foreach (string name in fixture.Names)
            {
                Node declaration = FindVariableDeclaration(file, name);
                Node typeNode = NodeAccessors.Type(declaration)
                    ?? throw new InvalidOperationException("Variable has no type annotation: " + name);
                string prefix = fixture.Id + "." + name;
                CheckerType type;
                try
                {
                    type = checker.GetTypeFromTypeNode(typeNode);
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        "Failed resolving fixture '" + fixture.Id + "' variable '" + name + "'.",
                        exception);
                }

                Emit(lines, prefix + ".type", DescribeType(checker, type));
                if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
                {
                    CheckerType[]? resolvedArguments = checker.GetTypeArguments(type);
                    Emit(lines, prefix + ".resolvedArgs", DescribeTypes(checker, resolvedArguments));
                }

                CheckerType[]? typeParameters = checker.GetTypeParametersForTypeReferenceOrImport(typeNode);
                if (typeParameters is { Length: > 0 })
                {
                    firstTypeParameters ??= typeParameters;
                    Emit(lines, prefix + ".min", checker.GetMinTypeArgumentCount(typeParameters).ToString(CultureInfo.InvariantCulture));
                    for (int index = 0; index < typeParameters.Length; index++)
                    {
                        CheckerType parameter = typeParameters[index];
                        string parameterPrefix = prefix + ".param." + index.ToString(CultureInfo.InvariantCulture);
                        Emit(lines, parameterPrefix + ".name", SymbolName(parameter.SymbolValue));
                        Emit(lines, parameterPrefix + ".hasDefault", checker.HasTypeParameterDefault(parameter) ? "true" : "false");
                        Emit(
                            lines,
                            parameterPrefix + ".default",
                            DescribeType(checker, checker.GetDefaultFromTypeParameterForTypeArguments(parameter)));
                        Emit(
                            lines,
                            parameterPrefix + ".defaultOrUnknown",
                            DescribeType(checker, checker.GetDefaultOrUnknownFromTypeParameter(parameter)));
                        Emit(
                            lines,
                            parameterPrefix + ".constraint",
                            DescribeType(checker, checker.GetConstraintOfTypeParameterForTypeArguments(parameter)));
                    }

                    Emit(
                        lines,
                        prefix + ".effective",
                        DescribeTypes(checker, checker.GetEffectiveTypeArguments(typeNode, typeParameters)));
                    for (int index = 0; index < typeParameters.Length; index++)
                    {
                        Emit(
                            lines,
                            prefix + ".at." + index.ToString(CultureInfo.InvariantCulture),
                            DescribeType(
                                checker,
                                checker.GetEffectiveTypeArgumentAtIndex(typeNode, typeParameters, index)));
                    }
                }
                else
                {
                    Emit(lines, prefix + ".params", "none");
                }

                foreach ((string previousName, CheckerType previousType) in resolved)
                {
                    Emit(
                        lines,
                        prefix + ".identity." + previousName,
                        ReferenceEquals(type, previousType) ? "true" : "false");
                }

                resolved.Add((name, type));
            }

            if (fixture.DirectFill)
            {
                if (firstTypeParameters is not { Length: > 0 })
                {
                    throw new InvalidOperationException("Direct fill fixture has no type parameters: " + fixture.Id);
                }

                EmitDirectFill(lines, fixture.Id, checker, firstTypeParameters);
            }

            Diagnostic[] diagnostics = checker.GetDiagnosticsForFile(file) ?? [];
            Emit(lines, fixture.Id + ".diagnostics", diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                Emit(
                    lines,
                    fixture.Id + ".diagnostic." + index.ToString(CultureInfo.InvariantCulture),
                    diagnostic.Code().ToString(CultureInfo.InvariantCulture) + ":" +
                    diagnostic.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                    diagnostic.End().ToString(CultureInfo.InvariantCulture));
            }
        }

        return lines;
    }

    private static void EmitDirectFill(
        List<string> lines,
        string fixtureId,
        Checker checker,
        CheckerType[] typeParameters)
    {
        int min = checker.GetMinTypeArgumentCount(typeParameters);
        CheckerType[] one = [checker.NumberType!];
        CheckerType[] full = BuildArguments(typeParameters.Length, checker);
        CheckerType[] extra = BuildArguments(typeParameters.Length + 2, checker);

        EmitFill(lines, fixtureId + ".fill.nil.ts", checker, null, typeParameters, min, false);
        EmitFill(lines, fixtureId + ".fill.nil.js", checker, null, typeParameters, min, true);
        EmitFill(lines, fixtureId + ".fill.one.ts", checker, one, typeParameters, min, false);
        EmitFill(lines, fixtureId + ".fill.one.js", checker, one, typeParameters, min, true);
        EmitFill(lines, fixtureId + ".fill.full.ts", checker, full, typeParameters, min, false);
        EmitFill(lines, fixtureId + ".fill.full.js", checker, full, typeParameters, min, true);
        EmitFill(lines, fixtureId + ".fill.extra.ts", checker, extra, typeParameters, min, false);
        EmitFill(lines, fixtureId + ".fill.extra.js", checker, extra, typeParameters, min, true);
    }

    private static CheckerType[] BuildArguments(int count, Checker checker)
    {
        CheckerType[] pool = [checker.StringType!, checker.NumberType!, checker.BooleanType!];
        var result = new CheckerType[count];
        for (int index = 0; index < count; index++)
        {
            result[index] = pool[index % pool.Length];
        }

        return result;
    }

    private static void EmitFill(
        List<string> lines,
        string key,
        Checker checker,
        CheckerType[]? typeArguments,
        CheckerType[] typeParameters,
        int min,
        bool isJavaScriptImplicitAny)
    {
        CheckerType[] result = checker.FillMissingTypeArguments(
            typeArguments,
            typeParameters,
            min,
            isJavaScriptImplicitAny);
        Emit(lines, key + ".length", result.Length.ToString(CultureInfo.InvariantCulture));
        Emit(lines, key + ".types", DescribeTypes(checker, result));
        Emit(
            lines,
            key + ".same",
            typeArguments is not null && ReferenceEquals(result, typeArguments) ? "true" : "false");
    }

    private static string DescribeTypes(Checker checker, CheckerType[]? types)
    {
        if (types is null || types.Length == 0)
        {
            return "[]";
        }

        var builder = new StringBuilder();
        builder.Append('[');
        for (int index = 0; index < types.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(DescribeType(checker, types[index], 0));
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static string DescribeType(Checker checker, CheckerType? type, int depth = 0)
    {
        if (type is null)
        {
            return "<nil>";
        }

        uint flags = (uint)type.Flags();
        if (depth >= 6)
        {
            return "D" + ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + ":" +
                flags.ToString(CultureInfo.InvariantCulture);
        }

        switch (type.Kind())
        {
            case TypeKind.Intrinsic:
                return "I(" + type.AsIntrinsicType().IntrinsicName() + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.Literal:
                return "L(" + Escape(type.AsLiteralType().ToString()) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.TypeParameter:
                return "TP(" + Escape(SymbolName(type.SymbolValue)) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
            case TypeKind.TypeReference:
            {
                TypeReference reference = type.AsTypeReference()!;
                CheckerType[]? arguments = checker.GetTypeArguments(type);
                return "R(" + flags.ToString(CultureInfo.InvariantCulture) + ")<" +
                    Escape(SymbolName(reference.TargetData?.SymbolValue)) + ">[" +
                    JoinTypes(checker, arguments, depth + 1) + "]";
            }
            case TypeKind.Union:
            case TypeKind.Intersection:
            {
                string prefix = (type.Flags() & TypeFlags.Intersection) != 0 ? "X" : "U";
                return prefix + "(" + flags.ToString(CultureInfo.InvariantCulture) + ")[" +
                    JoinTypes(checker, type.Types(), depth + 1) + "]";
            }
            default:
                return "K(" + ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture) + ";" +
                    flags.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    private static string JoinTypes(Checker checker, CheckerType[]? types, int depth)
    {
        if (types is null || types.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (int index = 0; index < types.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(DescribeType(checker, types[index], depth));
        }

        return builder.ToString();
    }

    private static string SymbolName(Symbol? symbol)
    {
        if (symbol is null)
        {
            return "<none>";
        }

        return symbol.Name().Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);
    }

    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("[", "\\[", StringComparison.Ordinal)
        .Replace("]", "\\]", StringComparison.Ordinal);

    private static void Emit(List<string> lines, string key, string value)
    {
        lines.Add(key + "\t" + value);
    }

    private static SourceFile ParseAndBind(FixtureSpec fixture)
    {
        ScriptKind kind = fixture.ScriptKind == "JS" ? ScriptKind.JS : ScriptKind.TS;
        string extension = fixture.ScriptKind == "JS" ? ".js" : ".ts";
        string path = "/oracle/" + fixture.Id + extension;
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(path);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, fixture.Source, kind);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Checker NewChecker(FixtureSpec fixture, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = fixture.StrictNullChecks,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.EmptyObjectType ??= checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(checker.EmptyObjectType, null, null, null, null);
        _ = checker.EnsureEmptyTypeLiteralType();
        checker.CompilerOptions ??= new CompilerOptions();
        checker.NoImplicitAny = fixture.NoImplicitAny;
        if (!AstApi.IsExternalOrCommonJSModule(file) && file.Locals is not null)
        {
            foreach ((string _, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.MergeGlobalSymbol(symbol);
                }
            }
        }

        return checker;
    }

    private static int VerifySharedGetterIntegration()
    {
        const string source =
            "type Chain<T = string, U = T, V> = U; " +
            "interface Box<A = number, B> { value: A; } " +
            "let chain: Chain<string, string, number>; let box: Box<number, string>;";
        var fixture = new FixtureSpec("shared.getter", source, "TS", true, false, false, ["chain", "box"]);
        SourceFile file = ParseAndBind(fixture);
        Checker checker = NewChecker(fixture, file);
        int checks = 0;

        Node chainNode = NodeAccessors.Type(FindVariableDeclaration(file, "chain"))!;
        CheckerType chainType = checker.GetTypeFromTypeNode(chainNode);
        if (!ReferenceEquals(chainType, checker.StringType))
        {
            throw new InvalidDataException("Shared default priming did not produce the chained default type.");
        }

        CheckerType[] chainParameters = checker.GetTypeParametersForTypeReferenceOrImport(chainNode)
            ?? throw new InvalidDataException("Shared default fixture has no alias type parameters.");
        CheckerType[] filledChain = checker.FillMissingTypeArguments(null, chainParameters, 0, false);
        if (filledChain.Length != 3 ||
            !ReferenceEquals(filledChain[0], checker.StringType) ||
            !ReferenceEquals(filledChain[1], checker.StringType) ||
            !ReferenceEquals(filledChain[2], checker.UnknownType))
        {
            throw new InvalidDataException("Shared fill did not resolve chained and fallback defaults.");
        }

        if (!ReferenceEquals(checker.GetDefaultFromTypeParameter(chainParameters[0]), checker.StringType) ||
            !ReferenceEquals(checker.GetDefaultFromTypeParameter(chainParameters[1]), chainParameters[0]) ||
            checker.GetDefaultFromTypeParameter(chainParameters[2]) is not null)
        {
            throw new InvalidDataException("Shared GetDefaultFromTypeParameter cache leaked a resolution marker.");
        }

        checks += 4;
        Node boxNode = NodeAccessors.Type(FindVariableDeclaration(file, "box"))!;
        CheckerType boxType = checker.GetTypeFromTypeNode(boxNode);
        CheckerType[] boxArguments = checker.GetTypeArguments(boxType)
            ?? throw new InvalidDataException("Shared default fixture interface has no resolved arguments.");
        if (boxArguments.Length != 2 ||
            !ReferenceEquals(boxArguments[0], checker.NumberType) ||
            !ReferenceEquals(boxArguments[1], checker.StringType))
        {
            throw new InvalidDataException("Shared default fixture interface arguments did not fill as expected.");
        }

        CheckerType[] boxParameters = checker.GetTypeParametersForTypeReferenceOrImport(boxNode)
            ?? throw new InvalidDataException("Shared default fixture has no interface type parameters.");
        CheckerType[] filledBox = checker.FillMissingTypeArguments(null, boxParameters, 0, false);
        if (filledBox.Length != 2 ||
            !ReferenceEquals(filledBox[0], checker.NumberType) ||
            !ReferenceEquals(filledBox[1], checker.UnknownType))
        {
            throw new InvalidDataException("Shared interface fill did not resolve its default and fallback.");
        }

        if (!ReferenceEquals(checker.GetDefaultFromTypeParameter(boxParameters[0]), checker.NumberType) ||
            checker.GetDefaultFromTypeParameter(boxParameters[1]) is not null)
        {
            throw new InvalidDataException("Shared interface default getter returned an unexpected result.");
        }

        return checks + 2;
    }

    private static Node FindVariableDeclaration(SourceFile file, string name)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } identifier &&
                NodeAccessors.Text(identifier) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException("Variable declaration not found: " + name);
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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "bundled", "libs", "lib.es2015.iterable.d.ts")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath))
        {
            throw new FileNotFoundException("Go oracle inputs were not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checktypeargs-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_typeargs_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", upstreamInternal],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                });
            var lines = output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
            if (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return lines;
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checktypeargsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tif len(os.Args) != 2 { panic(\"usage: oracle <tsc/internal>\") }\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckTypeArgsOracle(os.Args[1]) {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil { panic(err) }\n" +
        "}\n";

    private static string EscapeJson(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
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
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go type-arguments oracle exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go type-arguments oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Go type-arguments oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
        }
    }
}
