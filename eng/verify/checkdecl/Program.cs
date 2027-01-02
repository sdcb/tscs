// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, relater.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for real parsed/bound
// variable declarations, explicit annotations, initializer expressions, and the
// assignability relation seam owned by Checker/Declarations.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckDeclVerifier;

internal static class Program
{
    private readonly record struct Fixture(string Key, string Source);

    private readonly record struct Mode(string Name, bool StrictNullChecks, bool NoImplicitAny);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupported = VerifyUnsupportedPaths();
            int sinkChecks = VerifyFailureSinkWithoutReporter();

            Console.WriteLine(
                $"PASS checker declarations: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover real parsed/bound variable lists, explicit annotations, " +
                "unannotated let/const inference, literal and union widening, template expressions, strict and " +
                "loose null relations, strict noImplicitAny initialization, symbol/type/expression links, " +
                "and relation cache state; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unported paths blocked explicitly; " +
                $"{sinkChecks.ToString(CultureInfo.InvariantCulture)} deferred-diagnostic sink checks passed.");
            return 0;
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

    private static List<Fixture> Fixtures() =>
    [
        new("annotation.string", "let x: string;"),
        new("annotation.number", "let x: number;"),
        new("annotation.boolean", "let x: boolean;"),
        new("annotation.any", "let x: any;"),
        new("annotation.unknown", "let x: unknown;"),
        new("annotation.never", "let x: never;"),
        new("annotation.void", "let x: void;"),
        new("annotation.null", "let x: null;"),
        new("annotation.undefined", "let x: undefined;"),
        new("annotation.bigint", "let x: bigint;"),
        new("annotation.symbol", "let x: symbol;"),
        new("annotation.object", "let x: object;"),
        new("annotation.literalString", "let x: \"hello\";"),
        new("annotation.literalNumber", "let x: 42;"),
        new("annotation.negativeNumber", "let x: -42;"),
        new("annotation.literalBoolean", "let x: true;"),
        new("annotation.union", "let x: string | number | false;"),
        new("annotation.intersection", "let x: string & \"a\";"),
        new("annotation.parenthesized", "let x: (string | number);"),
        new("annotation.ambient", "declare const x: string | number;"),
        new("annotation.definite", "let x!: string;"),
        new("initializer.string", "let x: string = \"hello\";"),
        new("initializer.identifier", "let x: string = undefined;"),
        new("initializer.stringLiteral", "let x: \"hello\" = \"hello\";"),
        new("initializer.stringLiteralMismatch", "let x: \"hello\" = \"world\";"),
        new("initializer.number", "let x: number = 1;"),
        new("initializer.decimal", "let x: number = 1.5;"),
        new("initializer.negativeNumber", "let x: number = -1;"),
        new("initializer.positiveNumber", "let x: number = +1;"),
        new("initializer.numericMismatch", "let x: number = \"1\";"),
        new("initializer.bigint", "let x: bigint = 1n;"),
        new("initializer.negativeBigintHex", "let x: bigint = -0x10n;"),
        new("initializer.bigintMismatch", "let x: bigint = 1;"),
        new("initializer.booleanTrue", "let x: boolean = true;"),
        new("initializer.booleanFalse", "let x: boolean = false;"),
        new("initializer.booleanMismatch", "let x: boolean = 1;"),
        new("initializer.unionNumber", "let x: string | number = 1;"),
        new("initializer.unionString", "let x: string | number = \"a\";"),
        new("initializer.unionMismatch", "let x: string | number = true;"),
        new("initializer.unknown", "let x: unknown = \"x\";"),
        new("initializer.any", "let x: any = 1;"),
        new("initializer.neverMismatch", "let x: never = 1;"),
        new("initializer.literalUnionMatch", "let x: \"a\" | \"b\" = \"a\";"),
        new("initializer.literalUnionMismatch", "let x: \"a\" | \"b\" = \"c\";"),
        new("initializer.mixedLiteralMismatch", "let x: 1 | \"a\" | true | null = false;"),
        new("initializer.nullToNumber", "let x: number = null;"),
        new("initializer.nullToNull", "let x: null = null;"),
        new("initializer.parenthesized", "let x: number = (1);"),
        new("initializer.templateLiteral", "let x: \"hi\" = `hi`;"),
        new("initializer.const", "const x: string = \"value\";"),
        new("initializer.exported", "export let x: number = 1;"),
        new("initializer.multi", "let x: string = \"a\", y: number = 2;"),
        new("initializer.intersectionMatch", "let x: string & \"a\" = \"a\";"),
        new("initializer.nullToSymbol", "let x: symbol = null;"),
        new("initializer.nullToObject", "let x: object = null;"),
        new("initializer.unicodeMismatch", "/*中文😀*/ let x: number = \"é\";"),
        new("infer.let.string", "let x = \"hello\";"),
        new("infer.const.string", "const x = \"hello\";"),
        new("infer.let.stringEscapes", "let x = \"a\\n\";"),
        new("infer.let.number", "let x = 1;"),
        new("infer.const.number", "const x = 1;"),
        new("infer.let.decimal", "let x = 1.5;"),
        new("infer.let.negativeNumber", "let x = -1;"),
        new("infer.const.negativeNumber", "const x = -1;"),
        new("infer.let.positiveNumber", "let x = +1;"),
        new("infer.let.bigint", "let x = 1n;"),
        new("infer.const.bigint", "const x = 1n;"),
        new("infer.let.negativeBigintHex", "let x = -0x10n;"),
        new("infer.const.negativeBigintHex", "const x = -0x10n;"),
        new("infer.let.booleanTrue", "let x = true;"),
        new("infer.const.booleanTrue", "const x = true;"),
        new("infer.let.booleanFalse", "let x = false;"),
        new("infer.const.booleanFalse", "const x = false;"),
        new("infer.let.parenthesized", "let x = (1);"),
        new("infer.const.parenthesized", "const x = (1);"),
        new("infer.let.templateNoSub", "let x = `hello`;"),
        new("infer.const.templateNoSub", "const x = `hello`;"),
        new("infer.let.templateExpression", "let x = `hello${1}`;"),
        new("infer.const.templateExpression", "const x = `hello${1}`;"),
        new("infer.let.conditionalUnion", "let x = true ? \"a\" : \"b\";"),
        new("infer.const.conditionalUnion", "const x = true ? \"a\" : \"b\";"),
        new("infer.let.numericConditionalUnion", "let x = true ? 1 : 2;"),
        new("infer.let.null", "let x = null;"),
        new("infer.const.null", "const x = null;"),
        new("infer.let.multiple", "let a = \"x\", b = 1;"),
        new("infer.exported.let", "export let x = \"a\";"),
    ];

    private static List<Fixture> NoImplicitAnyFixtures() =>
    [
        new("noImplicitAny.let.number", "let x = 1;"),
        new("noImplicitAny.let.string", "let x = \"hello\";"),
        new("noImplicitAny.const.number", "const x = 1;"),
        new("noImplicitAny.const.string", "const x = \"a\";"),
        new("noImplicitAny.let.boolean", "let x = true;"),
        new("noImplicitAny.const.template", "const x = `v${1}`;"),
        new("noImplicitAny.let.conditional", "let x = true ? \"a\" : \"b\";"),
        new("noImplicitAny.const.null", "const x = null;"),
        new("noImplicitAny.let.multiple", "let x = 1, y = \"a\";"),
        new("noImplicitAny.annotated", "let x: string = \"a\";"),
        new("noImplicitAny.exported", "export let x = \"a\";"),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            List<VariableDeclaration> declarations = CollectDeclarations(file);
            foreach (Mode mode in Modes())
            {
                BuildMode(lines, fixture, declarations, mode);
            }
        }

        foreach (Fixture fixture in NoImplicitAnyFixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            List<VariableDeclaration> declarations = CollectDeclarations(file);
            BuildMode(
                lines,
                fixture,
                declarations,
                new Mode("strictNoImplicitAny", StrictNullChecks: true, NoImplicitAny: true));
        }

        return lines;
    }

    private static void BuildMode(
        List<string> lines,
        Fixture fixture,
        List<VariableDeclaration> declarations,
        Mode mode)
    {
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".id", (uint)type.Id());
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
                case TypeKind.Union:
                case TypeKind.Intersection:
                {
                    Emit(prefix + ".aliasNull", type.Alias() is null);
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        Emit(prefix + $".{index}.id", (uint)constituents[index].Id());
                        Emit(prefix + $".{index}.flags", (uint)constituents[index].Flags());
                    }

                    break;
                }
            }
        }

        Checker checker = NewChecker(mode.StrictNullChecks, mode.NoImplicitAny);
        var failures = new List<TypeAssignabilityFailure>();
        checker.TypeAssignabilityFailureSink = failures.Add;
        string prefix = fixture.Key + "." + mode.Name;
        Emit(prefix + ".baseCount", checker.TypeCount);

        foreach (VariableDeclaration declaration in declarations)
        {
            int failureStart = failures.Count;
            checker.CheckVariableDeclaration(declaration);
            for (int index = failureStart; index < failures.Count; index++)
            {
                TypeAssignabilityFailure failure = failures[index];
                if (!ReferenceEquals(failure.ErrorNode, declaration) ||
                    !ReferenceEquals(failure.Expression, declaration.Initializer))
                {
                    throw new InvalidDataException(
                        $"Failure sink received the wrong node for '{fixture.Key}'.");
                }
            }
        }

        Emit(prefix + ".count", checker.TypeCount);
        Emit(prefix + ".assignable.size", checker.AssignableRelation.Size());
        Emit(prefix + ".reliability", (uint)checker.ReliabilityFlags);
        Emit(prefix + ".failures", failures.Count);
        Emit(prefix + ".otherDiagnostics", 0);

        for (int index = 0; index < declarations.Count; index++)
        {
            VariableDeclaration declaration = declarations[index];
            string declarationPrefix = prefix + $".decl.{index.ToString(CultureInfo.InvariantCulture)}";
            Emit(declarationPrefix + ".pos", declaration.Pos());
            Emit(declarationPrefix + ".end", declaration.End());

            Symbol? symbol = NodeAccessors.DeclarationData(declaration)?.Symbol;
            Emit(declarationPrefix + ".symbol.present", symbol is not null);
            if (symbol is null)
            {
                continue;
            }

            uint countBeforeRead = checker.TypeCount;
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            EmitType(declarationPrefix + ".type", type);
            Emit(declarationPrefix + ".symbol.readCountDelta", checker.TypeCount - countBeforeRead);
            ValueSymbolLinks? valueLinks = checker.ValueSymbolLinks.TryGet(symbol);
            Emit(
                declarationPrefix + ".valueLink.identity",
                valueLinks is not null && ReferenceEquals(valueLinks.ResolvedType, type));
            uint countBeforeRepeat = checker.TypeCount;
            CheckerType repeated = checker.GetTypeOfSymbol(symbol);
            Emit(declarationPrefix + ".symbol.repeat.identity", ReferenceEquals(repeated, type));
            Emit(declarationPrefix + ".symbol.repeat.countDelta", checker.TypeCount - countBeforeRepeat);

            Node? typeNode = declaration.Type;
            Emit(declarationPrefix + ".typeNode.present", typeNode is not null);
            TypeNodeLinks? typeLinks = typeNode is not null
                ? checker.TypeNodeLinks.TryGet(typeNode)
                : null;
            Emit(declarationPrefix + ".typeNode.cached", typeLinks?.ResolvedType is not null);
            Emit(
                declarationPrefix + ".typeNode.identity",
                typeLinks?.ResolvedType is not null && ReferenceEquals(typeLinks.ResolvedType, type));

            Node? initializer = declaration.Initializer;
            Emit(declarationPrefix + ".initializer.present", initializer is not null);
            if (initializer is not null)
            {
                Emit(declarationPrefix + ".initializer.pos", initializer.Pos());
                Emit(declarationPrefix + ".initializer.end", initializer.End());
            }

            TypeNodeLinks? expressionLinks = initializer is not null
                ? checker.TypeNodeLinks.TryGet(initializer)
                : null;
            Emit(declarationPrefix + ".initializer.cached", expressionLinks?.ResolvedType is not null);
            if (expressionLinks?.ResolvedType is not null)
            {
                EmitType(declarationPrefix + ".initializer.type", expressionLinks.ResolvedType);
            }
        }
    }

    private static List<Mode> Modes() =>
    [
        new("strict", StrictNullChecks: true, NoImplicitAny: false),
        new("loose", StrictNullChecks: false, NoImplicitAny: false),
    ];

    private static Checker NewChecker(bool strictNullChecks, bool noImplicitAny = false)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = noImplicitAny,
            UseUnknownInCatchVariables = false,
        };
        Symbol undefinedSymbol = checker.NewSymbol(SymbolFlags.Property, "undefined");
        checker.UndefinedSymbol = undefinedSymbol;
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        checker.Globals.Set(undefinedSymbol.Name(), undefinedSymbol);
        checker.ValueSymbolLinks.Get(undefinedSymbol).ResolvedType = checker.UndefinedWideningType;
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-decl.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static List<VariableDeclaration> CollectDeclarations(SourceFile file)
    {
        var result = new List<VariableDeclaration>();
        Node[]? statements = file.Statements?.Nodes;
        if (statements is null)
        {
            return result;
        }

        foreach (Node statement in statements)
        {
            if (statement is not VariableStatement variableStatement ||
                variableStatement.DeclarationList is not VariableDeclarationList declarationList)
            {
                throw new InvalidDataException("Fixture statement is not a variable statement.");
            }

            Node[]? declarations = declarationList.Declarations?.Nodes;
            if (declarations is null)
            {
                continue;
            }

            foreach (Node declaration in declarations)
            {
                if (declaration is VariableDeclaration variableDeclaration)
                {
                    result.Add(variableDeclaration);
                }
            }
        }

        return result;
    }

    private static VariableDeclaration FindFirstVariableDeclaration(SourceFile file)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node is VariableDeclaration declaration)
            {
                found = declaration;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found as VariableDeclaration
            ?? throw new InvalidOperationException("Fixture has no variable declaration.");
    }

    private static int VerifyUnsupportedPaths()
    {
        (string Key, string Source, string ExpectedToken)[] cases =
        [
            ("unannotated.empty", "let x;", "unannotated declaration type inference"),
            ("bindingPattern", "let { x }: any = null;", "binding-pattern variable declarations"),
            ("typeReference", "let x: Missing;", "TypeReference"),
            ("typeOperator", "let x: readonly string = \"x\";", "type operator annotations"),
            ("callInitializer", "let x: string = make();", "CallExpression"),
            ("varShadow", "var x: number = 1;", "var-declared name shadow checking"),
            ("exportEsModuleMarker", "export let __esModule: number = 1;", "__esModule exported binding-name"),
            ("collisionObject", "let Object: string = \"x\";", "code-generation collision check for 'Object'"),
            ("definiteWithInitializer", "let x!: string = \"x\";", "invalid definite assignment assertion placement"),
            ("constMissingInitializer", "const x: number;", "grammar diagnostic"),
            ("mergedDeclarations", "var x: number; var x: number;", "merged variable declaration modifier comparison"),
            ("forIn", "for (let x: number in obj) {}", "for-in variable declaration checking"),
            ("usingInitializer", "using x: any = null;", "using declaration external-emit-helper"),
            ("catchVariable", "try {} catch (e: any) {}", "outside a variable declaration list"),
        ];

        foreach ((string key, string source, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            VariableDeclaration declaration = FindFirstVariableDeclaration(file);
            Checker checker = NewChecker(strictNullChecks: true);
            ExpectUnsupported(
                () => checker.CheckVariableDeclaration(declaration),
                expectedToken,
                key);
        }

        SourceFile bindingFile = ParseAndBind("let { x }: any = null;");
        Node? bindingElement = null;
        bool FindBinding(Node node)
        {
            if (node.Kind == Kind.BindingElement)
            {
                bindingElement = node;
                return true;
            }

            return node.ForEachChild(FindBinding);
        }

        bindingFile.AsNode().ForEachChild(FindBinding);
        ExpectUnsupported(
            () => NewChecker(strictNullChecks: true).CheckVariableLikeDeclaration(
                bindingElement ?? throw new InvalidOperationException("Fixture has no binding element.")),
            "checkVariableLikeDeclaration for binding elements",
            "bindingElement");

        (string Key, string Source, string ExpectedToken)[] noImplicitAnyCases =
        [
            ("noImplicitAny.autoType.empty", "let x;", "AutoType"),
            ("noImplicitAny.autoType.null", "let x = null;", "AutoType"),
            ("noImplicitAny.autoType.parenthesizedNull", "let x = (null);", "AutoType"),
            ("noImplicitAny.autoArrayType.let", "let x = [];", "AutoArrayType"),
            ("noImplicitAny.autoArrayType.const", "const x = [];", "AutoArrayType"),
        ];

        foreach ((string key, string source, string expectedToken) in noImplicitAnyCases)
        {
            SourceFile file = ParseAndBind(source);
            VariableDeclaration declaration = FindFirstVariableDeclaration(file);
            Checker checker = NewChecker(strictNullChecks: true, noImplicitAny: true);
            ExpectUnsupported(
                () => checker.CheckVariableDeclaration(declaration),
                expectedToken,
                key);
        }

        return cases.Length + 1 + noImplicitAnyCases.Length;
    }

    private static int VerifyFailureSinkWithoutReporter()
    {
        SourceFile file = ParseAndBind("let x: number = \"bad\";");
        VariableDeclaration declaration = CollectDeclarations(file).Single();

        Checker silent = NewChecker(strictNullChecks: true);
        silent.CheckVariableDeclaration(declaration);

        Checker observed = NewChecker(strictNullChecks: true);
        var failures = new List<TypeAssignabilityFailure>();
        observed.TypeAssignabilityFailureSink = failures.Add;
        observed.CheckVariableDeclaration(declaration);
        if (failures.Count != 1)
        {
            throw new InvalidDataException(
                $"Expected one deferred assignability failure, got {failures.Count}.");
        }

        TypeAssignabilityFailure failure = failures[0];
        if (!ReferenceEquals(failure.Target, observed.NumberType) ||
            (failure.Source.Flags() & TypeFlags.StringLiteral) == 0 ||
            !ReferenceEquals(failure.ErrorNode, declaration) ||
            !ReferenceEquals(failure.Expression, declaration.Initializer))
        {
            throw new InvalidDataException(
                "Deferred assignability failure did not preserve real source, target, and node identity.");
        }

        return 2;
    }

    private static void ExpectUnsupported(Action action, string expectedToken, string key)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}' for '{key}'.");
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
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
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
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
            "tscs-checkdecl-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));

            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkdecl_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configuredGo
                ? configuredGo
                : "go";
            string output = await RunProcessAsync(
                goExecutable,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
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
        "module github.com/microsoft/TypeScript/tsc/checkdecloracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            lines, err := checker.RunTSCSCheckDeclOracle()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }
        """;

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
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
            }
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }
}
