// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: independent differential verifier for Parser/Parser.JSSyntax.cs.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;

namespace JSSyntaxVerifier;

internal static class Program
{
    private const string DirectSource =
        "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static readonly string[] DirectCaseNames =
    [
        "guard-typescript-file",
        "guard-jsdoc",
        "guard-reparsed",
        "parameter-question-type",
        "parameter-modifiers",
        "parameter-question-type-modifiers",
        "parameter-decorator-only",
        "parameter-reparsed-question-type",
        "parameter-reparsed-type",
        "property-question-type",
        "property-question-type-modifiers",
        "property-js-modifiers",
        "property-ts-modifiers",
        "property-reparsed-modifiers",
        "property-reparsed-type",
        "method-question-type-body",
        "method-decorator",
        "method-signature-only",
        "constructor-signature",
        "constructor-body-type",
        "get-signature",
        "set-signature",
        "function-expression-signature",
        "function-expression-body-type",
        "function-declaration-illegal-decorator",
        "arrow-signature",
        "arrow-body-type",
        "variable-declaration-type",
        "index-signature",
        "import-declaration-type",
        "export-declaration-type",
        "import-specifier-type",
        "export-specifier-type",
        "import-specifier-plain",
        "import-equals",
        "export-assignment-equals",
        "export-assignment-default",
        "heritage-implements",
        "heritage-extends",
        "interface-declaration",
        "module-declaration-namespace",
        "module-declaration-module",
        "module-declaration-global",
        "type-alias-declaration",
        "enum-declaration",
        "non-null-expression",
        "as-expression",
        "satisfies-expression",
        "property-assignment-decorator",
        "shorthand-property-decorator",
        "class-static-block-decorator",
        "missing-declaration-decorator",
        "variable-statement-decorator",
        "js-import-declaration-decorator",
        "namespace-export-declaration-decorator",
        "class-declaration-decorator",
        "class-expression",
        "class-decorator-between-export-default",
        "class-decorator-after-export",
        "class-decorator-before-export",
        "class-decorator-before-export-after",
        "class-decorator-before-export-default-after",
        "class-decorator-export-default-after",
        "class-decorator-multiple-leading-and-trailing",
        "class-reparsed-type-params",
        "class-mixed-type-params",
        "class-reparsed-modifiers",
        "call-expression-type-args",
        "new-expression-type-args",
        "expression-with-type-args",
        "jsx-self-closing-type-args",
        "jsx-opening-type-args",
        "tagged-template-type-args",
        "call-expression-reparsed-type-args",
        "call-expression-mixed-type-args",
        "call-expression-empty-type-args",
        "call-expression-reparsed-node",
        "utf8-trivia-interface",
        "utf8-trivia-class-decorators",
    ];

    private static readonly SourceCase[] SourceCases =
    [
        new("source-import-type", "import type { A } from \"./m\";", ScriptKind.JS, [8006]),
        new("source-import-specifier-type", "import { type A } from \"./m\";", ScriptKind.JS, [8006]),
        new("source-import-mixed", "import { type A, B } from \"./m\";", ScriptKind.JS, [8006]),
        new("source-import-plain", "import value from \"./m\";", ScriptKind.JS, []),
        new("source-export-type", "export type { A } from \"./m\";", ScriptKind.JS, [8006]),
        new("source-export-specifier-type", "export { type A };", ScriptKind.JS, [8006]),
        new("source-export-plain", "export { A };", ScriptKind.JS, []),
        new("source-as-expression", "x as T;", ScriptKind.JS, [8016]),
        new("source-satisfies-expression", "x satisfies T;", ScriptKind.JS, [8037]),
        new("source-js-variable-type", "var b: boolean = true;", ScriptKind.JS, [8010],
            FullEntry: true, ExpectedParseCodes: []),
        new("source-js-declare-variable", "declare var v;", ScriptKind.JS, [8009],
            FullEntry: true, ExpectedParseCodes: []),
        new("source-js-variable-function-type", "var v: () => number;", ScriptKind.JS, [8010],
            FullEntry: true, ExpectedParseCodes: []),
        new("source-js-variable-and-function-types",
            "var a = \"a\";\nvar b: boolean = true;\nfunction foo(): string { }\nvar var = \"c\";\n",
            ScriptKind.JS, [8010, 8010], FullEntry: true, ExpectedParseCodes: [1389, 1134, 1134]),
        new("source-js-interface-declare-variable",
            "// @ts-check\ninterface I { a: number; b: number; }\ninterface J { b: number; c: number; }\ndeclare const ij: I | J;\nij.\n",
            ScriptKind.JS, [8006, 8006, 8010, 8009], FullEntry: true, ExpectedParseCodes: [1003]),
        new("source-js-arrow-default", "export default () => { return 1; };", ScriptKind.JS, [],
            FullEntry: true, ExpectedParseCodes: []),
        new("source-js-arrow-types", "export default (x: number): string => x;", ScriptKind.JS, [8010, 8010],
            FullEntry: true, ExpectedParseCodes: []),
        new("source-ts-variable-type", "var v: () => number;", ScriptKind.TS, [],
            FullEntry: true, ExpectedParseCodes: []),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            OracleInput input = new()
            {
                Direct = DirectCaseNames,
                Sources = SourceCases.Select(static item => new OracleSourceCase
                {
                    Name = item.Name,
                    Source = item.Source,
                    ScriptKind = item.ScriptKind == ScriptKind.JS ? "JS" : "TS",
                }).ToArray(),
            };
            OracleOutput output = await RunOracleAsync(options, input);
            VerifyDirectCases(output.Direct);
            VerifySourceCases(output.Sources);
            VerifyAttachmentIdentity();

            await Console.Out.WriteLineAsync(
                $"PASS jssyntax ({DirectCaseNames.Length} direct Go-oracle cases, {SourceCases.Length} source Go-oracle cases, "
                + "all switch branches, decorator/modifier ordering, Reparsed guards, UTF-8 trivia ranges, related diagnostics, "
                + "variable/arrow integration, parse diagnostics, node flags, and file attachment)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static Options ParseOptions(string[] args)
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
                        $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <jssyntax_oracle_test.go>]");
            }
        }

        upstream ??= Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal");
        string internalDirectory = Path.GetFullPath(upstream);
        Require(File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")),
            $"Upstream parser.go not found under '{internalDirectory}'.");

        oracle ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "jssyntax",
            "jssyntax_oracle_test.go");
        string oraclePath = Path.GetFullPath(oracle);
        Require(File.Exists(oraclePath), $"Oracle test source not found: '{oraclePath}'.");
        return new Options(internalDirectory, oraclePath);
    }

    private static async Task<OracleOutput> RunOracleAsync(Options options, OracleInput input)
    {
        string tscRoot = Directory.GetParent(options.InternalDirectory)?.FullName
            ?? throw new InvalidOperationException("The upstream internal directory has no parent tsc root.");
        foreach (string relativePath in new[]
        {
            "go.mod",
            Path.Combine("internal", "parser", "parser.go"),
        })
        {
            string path = Path.Combine(tscRoot, relativePath);
            Require(File.Exists(path), $"Upstream file not found: '{path}'.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-jssyntax-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string oracleTestPath = Path.Combine(temporaryDirectory, "jssyntax_oracle_test.go");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");

            File.Copy(options.OracleSourcePath, oracleTestPath);
            await File.WriteAllTextAsync(
                emptyTestPath,
                "package parser_test\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                inputPath,
                JsonSerializer.Serialize(input, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string parserDirectory = Path.Combine(tscRoot, "internal", "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_jssyntax_oracle_test.go")] = oracleTestPath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(overlay, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
                ["GOFLAGS"] = "-mod=readonly",
                ["TSCS_JSSYNTAX_ORACLE_INPUT"] = inputPath,
                ["TSCS_JSSYNTAX_ORACLE_OUTPUT"] = outputPath,
            };
            ProcessResult result = await RunProcessAsync(
                goExecutable,
                [
                    "test",
                    "-overlay",
                    overlayPath,
                    "-run",
                    "^TestTSCSJSSyntaxOracle$",
                    "-count=1",
                    "./internal/parser",
                ],
                tscRoot,
                environment,
                120_000);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go JavaScript syntax oracle failed (exit {result.ExitCode}).\n{result.StandardOutput}\n{result.StandardError}");
            }

            Require(File.Exists(outputPath), "Go JavaScript syntax oracle produced no output file.");
            string outputText = await File.ReadAllTextAsync(outputPath);
            return JsonSerializer.Deserialize<OracleOutput>(outputText, JsonOptions)
                ?? throw new InvalidOperationException("Go JavaScript syntax oracle returned no JSON output.");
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

    private static void VerifyDirectCases(OracleResult[]? oracleResults)
    {
        Require(oracleResults is not null, "Go oracle returned no direct results.");
        Require(oracleResults.Length == DirectCaseNames.Length,
            $"Go oracle returned {oracleResults.Length} direct results; expected {DirectCaseNames.Length}.");
        for (int index = 0; index < DirectCaseNames.Length; index++)
        {
            string name = DirectCaseNames[index];
            Require(oracleResults[index].Name == name,
                $"Direct oracle name mismatch at {index}: expected '{name}', got '{oracleResults[index].Name}'.");
            DiagnosticSnapshot[]? actual = RunDirectCase(name);
            CompareDiagnosticLists(name, actual, oracleResults[index].Diagnostics);
        }
    }

    private static void VerifySourceCases(OracleResult[]? oracleResults)
    {
        Require(oracleResults is not null, "Go oracle returned no source results.");
        Require(oracleResults.Length == SourceCases.Length,
            $"Go oracle returned {oracleResults.Length} source results; expected {SourceCases.Length}.");
        for (int index = 0; index < SourceCases.Length; index++)
        {
            SourceCase item = SourceCases[index];
            Require(oracleResults[index].Name == item.Name,
                $"Source oracle name mismatch at {index}: expected '{item.Name}', got '{oracleResults[index].Name}'.");
            int[] oracleCodes = oracleResults[index].Diagnostics?.Select(static diagnostic => diagnostic.Code).ToArray() ?? [];
            Require(oracleCodes.SequenceEqual(item.ExpectedCodes),
                $"{item.Name}: oracle codes [{string.Join(',', oracleCodes)}] did not match expected [{string.Join(',', item.ExpectedCodes)}].");
            if (item.FullEntry)
            {
                int[] oracleParseCodes = oracleResults[index].ParseDiagnostics?.Select(static diagnostic => diagnostic.Code).ToArray() ?? [];
                int[] expectedParseCodes = item.ExpectedParseCodes ?? [];
                Require(oracleParseCodes.SequenceEqual(expectedParseCodes),
                    $"{item.Name}: oracle parse codes [{string.Join(',', oracleParseCodes)}] did not match expected [{string.Join(',', expectedParseCodes)}].");
            }

            SourceSnapshot actual = RunSourceCase(item);
            CompareDiagnosticLists(item.Name, actual.JSDiagnostics, oracleResults[index].Diagnostics);
            if (item.FullEntry)
            {
                CompareDiagnosticLists(item.Name + ".parseDiagnostics", actual.ParseDiagnostics, oracleResults[index].ParseDiagnostics);
                CompareNodeLists(item.Name, actual.Nodes, oracleResults[index].Nodes);
            }
        }
    }

    private static DiagnosticSnapshot[]? RunDirectCase(string name)
    {
        if (name == "utf8-trivia-interface")
        {
            const string source = "/*😀*/ \ninterface Café {}";
            Parser parser = NewParser(source, ScriptKind.JS);
            int end = Utf8ByteIndex(source, " {");
            Node nameNode = Identifier(parser, "Café", 0, end);
            Node node = Finish(parser, parser.Factory.NewInterfaceDeclaration(null, nameNode, null, null, null),
                0, Encoding.UTF8.GetByteCount(source));
            return CompleteDirectCase(parser, source, node);
        }

        if (name == "utf8-trivia-class-decorators")
        {
            const string source = "/*é*/ @a export @b class C {}";
            Parser parser = NewParser(source, ScriptKind.JS);
            int aEnd = Utf8ByteIndex(source, " export");
            int bPos = Utf8ByteIndex(source, " @b");
            int bEnd = bPos + Encoding.UTF8.GetByteCount(" @b");
            ModifierList modifiers = parser.NewModifierList(
                new TextRange(0, bEnd),
                [
                    Token(parser, Kind.Decorator, 0, aEnd),
                    Token(parser, Kind.ExportKeyword, aEnd, bPos),
                    Token(parser, Kind.Decorator, bPos, bEnd),
                ]);
            Node nameNode = Identifier(parser, "C", bEnd + 7, bEnd + 8);
            Node node = Finish(parser, parser.Factory.NewClassDeclaration(modifiers, nameNode, null, null, null),
                0, Encoding.UTF8.GetByteCount(source));
            return CompleteDirectCase(parser, source, node);
        }

        bool javascript = name != "guard-typescript-file";
        Parser p = NewParser(DirectSource, javascript ? ScriptKind.JS : ScriptKind.TS);
        Node directNode = name switch
        {
            "guard-typescript-file" or "guard-jsdoc" or "guard-reparsed" => BuildGuard(p, name),
            "parameter-question-type" => BuildParameterQuestionType(p, NodeFlags.None, NodeFlags.None),
            "parameter-modifiers" => BuildParameterModifiers(p, false),
            "parameter-question-type-modifiers" => BuildParameterQuestionTypeModifiers(p),
            "parameter-decorator-only" => BuildParameterModifiers(p, true),
            "parameter-reparsed-question-type" => BuildParameterQuestionType(p, NodeFlags.Reparsed, NodeFlags.None),
            "parameter-reparsed-type" => BuildParameterQuestionType(p, NodeFlags.None, NodeFlags.Reparsed),
            "property-question-type" => BuildPropertyQuestionType(p),
            "property-question-type-modifiers" => BuildPropertyQuestionTypeModifiers(p),
            "property-js-modifiers" => BuildPropertyJSModifiers(p),
            "property-ts-modifiers" => BuildPropertyTSModifiers(p),
            "property-reparsed-modifiers" => BuildPropertyReparsedModifiers(p),
            "property-reparsed-type" => BuildPropertyReparsedType(p),
            "method-question-type-body" => BuildMethodQuestionTypeBody(p),
            "method-decorator" => BuildMethodDecorator(p),
            "method-signature-only" => BuildMethodSignature(p),
            "constructor-signature" => BuildConstructorSignature(p),
            "constructor-body-type" => BuildConstructorBodyType(p),
            "get-signature" => BuildAccessorSignature(p, isGet: true),
            "set-signature" => BuildAccessorSignature(p, isGet: false),
            "function-expression-signature" => BuildFunctionExpressionSignature(p),
            "function-expression-body-type" => BuildFunctionExpressionBodyType(p),
            "function-declaration-illegal-decorator" => BuildFunctionDeclarationIllegalDecorator(p),
            "arrow-signature" => BuildArrowSignature(p),
            "arrow-body-type" => BuildArrowBodyType(p),
            "variable-declaration-type" => BuildVariableDeclarationType(p),
            "index-signature" => BuildIndexSignature(p),
            "import-declaration-type" => BuildImportDeclarationType(p),
            "export-declaration-type" => BuildExportDeclarationType(p),
            "import-specifier-type" => BuildSpecifier(p, isImport: true, isTypeOnly: true),
            "export-specifier-type" => BuildSpecifier(p, isImport: false, isTypeOnly: true),
            "import-specifier-plain" => BuildSpecifier(p, isImport: true, isTypeOnly: false),
            "import-equals" => BuildImportEquals(p),
            "export-assignment-equals" => BuildExportAssignment(p, isExportEquals: true),
            "export-assignment-default" => BuildExportAssignment(p, isExportEquals: false),
            "heritage-implements" => BuildHeritage(p, Kind.ImplementsKeyword),
            "heritage-extends" => BuildHeritage(p, Kind.ExtendsKeyword),
            "interface-declaration" => BuildInterfaceDeclaration(p),
            "module-declaration-namespace" => BuildModuleDeclaration(p, isNamespace: true),
            "module-declaration-module" => BuildModuleDeclaration(p, isNamespace: false),
            "module-declaration-global" => BuildGlobalDeclaration(p),
            "type-alias-declaration" => BuildTypeAliasDeclaration(p),
            "enum-declaration" => BuildEnumDeclaration(p),
            "non-null-expression" => BuildNonNullExpression(p),
            "as-expression" => BuildAssertionExpression(p, isSatisfies: false),
            "satisfies-expression" => BuildAssertionExpression(p, isSatisfies: true),
            "property-assignment-decorator" => BuildPropertyAssignmentDecorator(p),
            "shorthand-property-decorator" => BuildShorthandPropertyDecorator(p),
            "class-static-block-decorator" => BuildClassStaticBlockDecorator(p),
            "missing-declaration-decorator" => BuildMissingDeclarationDecorator(p),
            "variable-statement-decorator" => BuildVariableStatementDecorator(p),
            "js-import-declaration-decorator" => BuildJSImportDeclarationDecorator(p),
            "namespace-export-declaration-decorator" => BuildNamespaceExportDeclarationDecorator(p),
            "class-declaration-decorator" => BuildClassWithTypeParameters(p, isExpression: false),
            "class-expression" => BuildClassWithTypeParameters(p, isExpression: true),
            "class-decorator-between-export-default" => BuildClassDecoratorCase(p, 1),
            "class-decorator-after-export" => BuildClassDecoratorCase(p, 2),
            "class-decorator-before-export" => BuildClassDecoratorCase(p, 3),
            "class-decorator-before-export-after" => BuildClassDecoratorCase(p, 4),
            "class-decorator-before-export-default-after" => BuildClassDecoratorCase(p, 5),
            "class-decorator-export-default-after" => BuildClassDecoratorCase(p, 6),
            "class-decorator-multiple-leading-and-trailing" => BuildClassDecoratorCase(p, 7),
            "class-reparsed-type-params" => BuildClassTypeParameterFlags(p, [NodeFlags.Reparsed]),
            "class-mixed-type-params" => BuildClassTypeParameterFlags(p, [NodeFlags.Reparsed, NodeFlags.None]),
            "class-reparsed-modifiers" => BuildClassReparsedModifiers(p),
            "call-expression-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.Call, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "new-expression-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.New, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "expression-with-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.ExpressionWithTypeArguments, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "jsx-self-closing-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.JsxSelfClosing, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "jsx-opening-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.JsxOpening, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "tagged-template-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.TaggedTemplate, [NodeFlags.None], nodeFlags: NodeFlags.None),
            "call-expression-reparsed-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.Call, [NodeFlags.Reparsed], nodeFlags: NodeFlags.None),
            "call-expression-mixed-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.Call, [NodeFlags.Reparsed, NodeFlags.None], nodeFlags: NodeFlags.None),
            "call-expression-empty-type-args" => BuildTypeArgumentExpression(p, TypeArgumentHost.Call, [], nodeFlags: NodeFlags.None),
            "call-expression-reparsed-node" => BuildTypeArgumentExpression(p, TypeArgumentHost.Call, [NodeFlags.None], nodeFlags: NodeFlags.Reparsed),
            _ => throw new InvalidDataException($"Unknown direct JavaScript syntax case '{name}'."),
        };
        return CompleteDirectCase(p, DirectSource, directNode);
    }

    private static DiagnosticSnapshot[]? CompleteDirectCase(Parser parser, string source, Node node)
    {
        Node returned = parser.CheckJSSyntax(node);
        Require(ReferenceEquals(node, returned), "CheckJSSyntax must return the same node identity.");
        SourceFile file = FinishSourceFileThroughWorker(parser, source);
        Diagnostic[]? attached = file.JSDiagnostics();
        DiagnosticSnapshot[]? snapshot = SnapshotDiagnostics(attached);
        VerifyFileAssociation(snapshot);
        return snapshot;
    }

    private static SourceSnapshot RunSourceCase(SourceCase item)
    {
        if (item.FullEntry)
        {
            SourceFile fullSourceFile = Parser.ParseSourceFile(default, item.Source, item.ScriptKind);
            DiagnosticSnapshot[]? jsDiagnostics = SnapshotDiagnostics(fullSourceFile.JSDiagnostics());
            DiagnosticSnapshot[]? parseDiagnostics = SnapshotDiagnostics(fullSourceFile.Diagnostics());
            VerifyFileAssociation(jsDiagnostics);
            VerifyFileAssociation(parseDiagnostics);
            return new SourceSnapshot(jsDiagnostics, parseDiagnostics, SnapshotNodes(fullSourceFile));
        }

        Parser parser = NewParser(item.Source, item.ScriptKind);
        if (item.Name.StartsWith("source-import", StringComparison.Ordinal)
            || item.Name.StartsWith("source-export", StringComparison.Ordinal))
        {
            parser.CheckJSSyntaxDelegate = static (active, node) => active.CheckJSSyntax(node);
            Node declaration = item.Name.StartsWith("source-export", StringComparison.Ordinal)
                ? parser.ParseExportDeclaration()
                : parser.ParseImportDeclaration();
            Require(declaration.Kind is Kind.ImportDeclaration or Kind.ExportDeclaration,
                $"{item.Name}: unexpected declaration kind {declaration.Kind}.");
            Require(parser.Token == Kind.EndOfFile, $"{item.Name}: parser did not consume the declaration.");
        }
        else
        {
            var dependencies = new BinaryExpressionParseDependencies(
                static active => active.ParseUnaryExpressionOrHigher(),
                static active => active.ParseType(),
                static (active, node) => active.CheckJSSyntax(node),
                static (_, node) => node);
            Node expression = parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Comma, dependencies);
            Require(expression.Kind is Kind.AsExpression or Kind.SatisfiesExpression,
                $"{item.Name}: unexpected expression kind {expression.Kind}.");
            Require(parser.Token is Kind.SemicolonToken or Kind.EndOfFile,
                $"{item.Name}: parser stopped at unexpected token {parser.Token}.");
        }

        SourceFile file = FinishSourceFileThroughWorker(parser, item.Source);
        DiagnosticSnapshot[]? snapshot = SnapshotDiagnostics(file.JSDiagnostics());
        VerifyFileAssociation(snapshot);
        return new SourceSnapshot(snapshot, null, null);
    }

    private static NodeSnapshot[] SnapshotNodes(Node root)
    {
        var nodes = new List<NodeSnapshot>(64);
        void Collect(Node node)
        {
            nodes.Add(new NodeSnapshot
            {
                Kind = (int)node.Kind,
                Pos = node.Pos(),
                End = node.End(),
                Flags = unchecked((uint)node.Flags),
            });
            node.ForEachChild(child =>
            {
                Collect(child);
                return false;
            });
        }

        Collect(root);
        return nodes.ToArray();
    }

    private static void CompareNodeLists(string name, NodeSnapshot[]? actual, NodeSnapshot[]? expected)
    {
        if (actual is null || expected is null)
        {
            Require(actual is null && expected is null,
                $"{name}: node snapshot null mismatch. C#={Format(actual)} Go={Format(expected)}");
            return;
        }

        Require(actual.Length == expected.Length,
            $"{name}: node count mismatch. C#={actual.Length} Go={expected.Length}");
        for (int index = 0; index < actual.Length; index++)
        {
            NodeSnapshot a = actual[index];
            NodeSnapshot e = expected[index];
            Require(a.Kind == e.Kind && a.Pos == e.Pos && a.End == e.End && a.Flags == e.Flags,
                $"{name}: node[{index}] mismatch. C#={Format(a)} Go={Format(e)}");
        }
    }

    private static void VerifyAttachmentIdentity()
    {
        Parser parser = NewParser(DirectSource, ScriptKind.JS);
        Node node = BuildInterfaceDeclaration(parser);
        _ = parser.CheckJSSyntax(node);
        SourceFile first = FinishSourceFileThroughWorker(parser, DirectSource);
        Diagnostic[]? firstDiagnostics = first.JSDiagnostics();
        Require(firstDiagnostics is { Length: 2 }, "attachment fixture must produce two diagnostics");
        for (int index = 0; index < firstDiagnostics.Length; index++)
        {
            Require(ReferenceEquals(firstDiagnostics[index].File(), first), "first attachment file identity");
        }

        SourceFile second = FinishSourceFileThroughWorker(parser, DirectSource);
        Diagnostic[]? secondDiagnostics = second.JSDiagnostics();
        Require(secondDiagnostics is { Length: 2 }, "re-attachment must preserve diagnostic count");
        for (int index = 0; index < firstDiagnostics.Length; index++)
        {
            Require(ReferenceEquals(firstDiagnostics[index], secondDiagnostics[index]),
                "re-attachment must preserve diagnostic object identity");
            Require(ReferenceEquals(secondDiagnostics[index].File(), second), "second attachment file identity");
        }

        Parser emptyParser = NewParser(string.Empty, ScriptKind.JS);
        SourceFile emptyFile = FinishSourceFileThroughWorker(emptyParser, string.Empty);
        Require(emptyFile.JSDiagnostics() is null, "empty JavaScript diagnostics must remain null");

        SourceFile staticEntry = Parser.ParseSourceFile(default, string.Empty, ScriptKind.JS);
        Require(staticEntry.JSDiagnostics() is null, "static source-file entry must keep empty JS diagnostics null");
    }

    private static Node BuildGuard(Parser p, string name)
    {
        Node nameNode = Identifier(p, "I", 3, 4);
        NodeFlags flags = name switch
        {
            "guard-jsdoc" => NodeFlags.JSDoc,
            "guard-reparsed" => NodeFlags.Reparsed,
            _ => NodeFlags.None,
        };
        return Finish(p, p.Factory.NewInterfaceDeclaration(null, nameNode, null, null, null), 0, 10, flags);
    }

    private static Node BuildParameterQuestionType(Parser p, NodeFlags questionFlags, NodeFlags typeFlags)
    {
        Node nameNode = Identifier(p, "x", 0, 1);
        Node question = Token(p, Kind.QuestionToken, 1, 2, questionFlags);
        Node typeNode = Type(p, 3, 8, typeFlags);
        return Finish(p, p.Factory.NewParameterDeclaration(null, null, nameNode, question, typeNode, null), 0, 10);
    }

    private static Node BuildParameterModifiers(Parser p, bool decoratorOnly)
    {
        ModifierList modifiers = decoratorOnly
            ? Modifiers(p, 2, M(Kind.Decorator))
            : Modifiers(p, 2, M(Kind.PublicKeyword), M(Kind.ReadonlyKeyword), M(Kind.Decorator));
        Node nameNode = Identifier(p, "x", 0, 1);
        return Finish(p, p.Factory.NewParameterDeclaration(modifiers, null, nameNode, null, null, null), 0, 20);
    }

    private static Node BuildParameterQuestionTypeModifiers(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 12, M(Kind.PublicKeyword));
        Node nameNode = Identifier(p, "x", 0, 1);
        Node question = Token(p, Kind.QuestionToken, 1, 2);
        Node typeNode = Type(p, 3, 8);
        return Finish(p, p.Factory.NewParameterDeclaration(
            modifiers, null, nameNode, question, typeNode, null), 0, 20);
    }

    private static Node BuildPropertyQuestionType(Parser p)
    {
        Node nameNode = Identifier(p, "x", 0, 1);
        Node question = Token(p, Kind.QuestionToken, 1, 2);
        Node typeNode = Type(p, 3, 8);
        return Finish(p, p.Factory.NewPropertyDeclaration(null, nameNode, question, typeNode, null), 0, 10);
    }

    private static Node BuildPropertyQuestionTypeModifiers(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 12, M(Kind.ReadonlyKeyword));
        Node nameNode = Identifier(p, "x", 0, 1);
        Node question = Token(p, Kind.QuestionToken, 1, 2);
        Node typeNode = Type(p, 3, 8);
        return Finish(p, p.Factory.NewPropertyDeclaration(
            modifiers, nameNode, question, typeNode, null), 0, 20);
    }

    private static Node BuildPropertyJSModifiers(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0,
            M(Kind.ExportKeyword), M(Kind.StaticKeyword), M(Kind.AccessorKeyword),
            M(Kind.AsyncKeyword), M(Kind.DefaultKeyword), M(Kind.Decorator));
        Node nameNode = Identifier(p, "x", 40, 41);
        return Finish(p, p.Factory.NewPropertyDeclaration(modifiers, nameNode, null, null, null), 0, 50);
    }

    private static Node BuildPropertyTSModifiers(Parser p)
    {
        ModifierSpec[] items =
        [
            M(Kind.Decorator), M(Kind.ExportKeyword), M(Kind.StaticKeyword), M(Kind.AccessorKeyword),
            M(Kind.AsyncKeyword), M(Kind.DefaultKeyword), .. NonJSModifiers(),
        ];
        ModifierList modifiers = Modifiers(p, 0, items);
        Node nameNode = Identifier(p, "x", 100, 101);
        return Finish(p, p.Factory.NewPropertyDeclaration(modifiers, nameNode, null, null, null), 0, 110);
    }

    private static Node BuildPropertyReparsedModifiers(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0,
            M(Kind.PublicKeyword, NodeFlags.Reparsed), M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "x", 20, 21);
        return Finish(p, p.Factory.NewPropertyDeclaration(modifiers, nameNode, null, null, null), 0, 30);
    }

    private static Node BuildPropertyReparsedType(Parser p)
    {
        Node nameNode = Identifier(p, "x", 0, 1);
        Node typeNode = Type(p, 3, 8, NodeFlags.Reparsed);
        return Finish(p, p.Factory.NewPropertyDeclaration(null, nameNode, null, typeNode, null), 0, 10);
    }

    private static Node BuildMethodQuestionTypeBody(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "m", 10, 11);
        Node question = Token(p, Kind.QuestionToken, 11, 12);
        NodeList typeParameters = TypeParameters(p, 14, 20, NodeFlags.None);
        Node typeNode = Type(p, 22, 25);
        Node body = Block(p, 28, 30);
        return Finish(p, p.Factory.NewMethodDeclaration(
            modifiers, null, nameNode, question, typeParameters, null, typeNode, null, body), 0, 30);
    }

    private static Node BuildMethodDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "m", 10, 11);
        Node body = Block(p, 15, 17);
        return Finish(p, p.Factory.NewMethodDeclaration(
            modifiers, null, nameNode, null, null, null, null, null, body), 0, 20);
    }

    private static Node BuildMethodSignature(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "m", 10, 11);
        Node question = Token(p, Kind.QuestionToken, 11, 12);
        NodeList typeParameters = TypeParameters(p, 14, 20, NodeFlags.None);
        Node typeNode = Type(p, 22, 25);
        return Finish(p, p.Factory.NewMethodSignatureDeclaration(
            modifiers, nameNode, question, typeParameters, null, typeNode), 0, 30);
    }

    private static Node BuildConstructorSignature(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.PublicKeyword));
        NodeList typeParameters = TypeParameters(p, 12, 18, NodeFlags.None);
        Node typeNode = Type(p, 18, 20);
        return Finish(p, p.Factory.NewConstructorDeclaration(
            modifiers, typeParameters, null, typeNode, null, null), 0, 24);
    }

    private static Node BuildConstructorBodyType(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.PublicKeyword));
        NodeList typeParameters = TypeParameters(p, 8, 14, NodeFlags.None);
        Node typeNode = Type(p, 14, 16);
        Node body = Block(p, 20, 22);
        return Finish(p, p.Factory.NewConstructorDeclaration(
            modifiers, typeParameters, null, typeNode, null, body), 0, 24);
    }

    private static Node BuildAccessorSignature(Parser p, bool isGet)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.PublicKeyword));
        Node nameNode = Identifier(p, "x", 12, 13);
        NodeList typeParameters = TypeParameters(p, 15, 21, NodeFlags.None);
        Node typeNode = Type(p, 21, 23);
        Node factoryNode = isGet
            ? p.Factory.NewGetAccessorDeclaration(modifiers, nameNode, typeParameters, null, typeNode, null, null)
            : p.Factory.NewSetAccessorDeclaration(modifiers, nameNode, typeParameters, null, typeNode, null, null);
        return Finish(p, factoryNode, 0, 28);
    }

    private static Node BuildFunctionExpressionSignature(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.PublicKeyword));
        NodeList typeParameters = TypeParameters(p, 8, 14, NodeFlags.None);
        Node typeNode = Type(p, 14, 16);
        return Finish(p, p.Factory.NewFunctionExpression(
            modifiers, null, null, typeParameters, null, typeNode, null, null), 0, 20);
    }

    private static Node BuildFunctionExpressionBodyType(Parser p)
    {
        Node typeNode = Type(p, 2, 6);
        Node body = Block(p, 8, 10);
        return Finish(p, p.Factory.NewFunctionExpression(
            null, null, null, null, null, typeNode, null, body), 0, 12);
    }

    private static Node BuildFunctionDeclarationIllegalDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "f", 12, 13);
        NodeList typeParameters = TypeParameters(p, 14, 20, NodeFlags.None);
        Node typeNode = Type(p, 20, 22);
        return Finish(p, p.Factory.NewFunctionDeclaration(
            modifiers, null, nameNode, typeParameters, null, typeNode, null, null), 0, 24);
    }

    private static Node BuildArrowSignature(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.PublicKeyword));
        NodeList typeParameters = TypeParameters(p, 8, 14, NodeFlags.None);
        Node typeNode = Type(p, 14, 16);
        return Finish(p, p.Factory.NewArrowFunction(
            modifiers, typeParameters, null, typeNode, null, null, null), 0, 20);
    }

    private static Node BuildArrowBodyType(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.AsyncKeyword), M(Kind.PublicKeyword));
        NodeList typeParameters = TypeParameters(p, 12, 18, NodeFlags.None);
        Node typeNode = Type(p, 18, 20);
        Node body = Block(p, 22, 24);
        return Finish(p, p.Factory.NewArrowFunction(
            modifiers, typeParameters, null, typeNode, null, null, body), 0, 26);
    }

    private static Node BuildVariableDeclarationType(Parser p)
    {
        Node nameNode = Identifier(p, "x", 0, 1);
        Node typeNode = Type(p, 2, 6);
        return Finish(p, p.Factory.NewVariableDeclaration(nameNode, null, typeNode, null), 0, 8);
    }

    private static Node BuildIndexSignature(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.ReadonlyKeyword));
        Node typeNode = Type(p, 10, 12);
        return Finish(p, p.Factory.NewIndexSignatureDeclaration(modifiers, null, typeNode), 0, 16);
    }

    private static Node BuildImportDeclarationType(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "A", 10, 11);
        Node clause = Finish(p, p.Factory.NewImportClause(Kind.TypeKeyword, nameNode, null), 8, 12);
        return Finish(p, p.Factory.NewImportDeclaration(modifiers, clause, nameNode, null), 0, 30);
    }

    private static Node BuildExportDeclarationType(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        return Finish(p, p.Factory.NewExportDeclaration(modifiers, isTypeOnly: true, null, null, null), 0, 30);
    }

    private static Node BuildSpecifier(Parser p, bool isImport, bool isTypeOnly)
    {
        Node nameNode = Identifier(p, "A", 8, 9);
        Node node = isImport
            ? p.Factory.NewImportSpecifier(isTypeOnly, null, nameNode)
            : p.Factory.NewExportSpecifier(isTypeOnly, null, nameNode);
        return Finish(p, node, 0, 10);
    }

    private static Node BuildImportEquals(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "A", 10, 11);
        Node reference = Identifier(p, "B", 16, 17);
        return Finish(p, p.Factory.NewImportEqualsDeclaration(modifiers, isTypeOnly: false, nameNode, reference), 0, 20);
    }

    private static Node BuildExportAssignment(Parser p, bool isExportEquals)
    {
        ModifierList? modifiers = isExportEquals ? Modifiers(p, 0, M(Kind.Decorator)) : null;
        Node expression = Identifier(p, "x", 12, 13);
        return Finish(p, p.Factory.NewExportAssignment(modifiers, isExportEquals, null, expression), 0, 20);
    }

    private static Node BuildHeritage(Parser p, Kind token)
    {
        return Finish(p, p.Factory.NewHeritageClause(token, null), 0, 10);
    }

    private static Node BuildInterfaceDeclaration(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "I", 12, 13);
        NodeList typeParameters = TypeParameters(p, 14, 20, NodeFlags.None);
        return Finish(p, p.Factory.NewInterfaceDeclaration(modifiers, nameNode, typeParameters, null, null), 0, 24);
    }

    private static Node BuildModuleDeclaration(Parser p, bool isNamespace)
    {
        ModifierList? modifiers = isNamespace ? Modifiers(p, 0, M(Kind.Decorator)) : null;
        Node nameNode = Identifier(p, "N", 12, 13);
        Kind keyword = isNamespace ? Kind.NamespaceKeyword : Kind.ModuleKeyword;
        return Finish(p, p.Factory.NewModuleDeclaration(modifiers, keyword, nameNode, null, null), 0, 24);
    }

    private static Node BuildGlobalDeclaration(Parser p)
    {
        Node nameNode = Identifier(p, "global", 12, 18);
        return Finish(p, p.Factory.NewModuleDeclaration(null, Kind.GlobalKeyword, nameNode, null, null), 0, 24);
    }

    private static Node BuildTypeAliasDeclaration(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "T", 12, 13);
        return Finish(p, p.Factory.NewTypeAliasDeclaration(modifiers, nameNode, null, null), 0, 24);
    }

    private static Node BuildEnumDeclaration(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "E", 12, 13);
        return Finish(p, p.Factory.NewEnumDeclaration(modifiers, nameNode, null), 0, 24);
    }

    private static Node BuildNonNullExpression(Parser p)
    {
        Node expression = Identifier(p, "x", 2, 3);
        return Finish(p, p.Factory.NewNonNullExpression(expression, NodeFlags.None), 0, 5);
    }

    private static Node BuildAssertionExpression(Parser p, bool isSatisfies)
    {
        Node expression = Identifier(p, "x", 0, 4);
        Node typeNode = Type(p, 8, 12);
        Node node = isSatisfies
            ? p.Factory.NewSatisfiesExpression(expression, typeNode)
            : p.Factory.NewAsExpression(expression, typeNode);
        return Finish(p, node, 0, 12);
    }

    private static Node BuildPropertyAssignmentDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "x", 8, 9);
        return Finish(p, p.Factory.NewPropertyAssignment(modifiers, nameNode, null, null, null), 0, 12);
    }

    private static Node BuildShorthandPropertyDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "x", 8, 9);
        return Finish(p, p.Factory.NewShorthandPropertyAssignment(
            modifiers, nameNode, null, null, null, null), 0, 12);
    }

    private static Node BuildClassStaticBlockDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node body = Block(p, 8, 10);
        return Finish(p, p.Factory.NewClassStaticBlockDeclaration(modifiers, body), 0, 12);
    }

    private static Node BuildMissingDeclarationDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        return Finish(p, p.Factory.NewMissingDeclaration(modifiers), 0, 10);
    }

    private static Node BuildVariableStatementDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator), M(Kind.DeclareKeyword));
        return Finish(p, p.Factory.NewVariableStatement(modifiers, null), 0, 20);
    }

    private static Node BuildJSImportDeclarationDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        return Finish(p, p.Factory.NewJSImportDeclaration(modifiers, null, null, null), 0, 20);
    }

    private static Node BuildNamespaceExportDeclarationDecorator(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "N", 8, 9);
        return Finish(p, p.Factory.NewNamespaceExportDeclaration(modifiers, nameNode), 0, 12);
    }

    private static Node BuildClassWithTypeParameters(Parser p, bool isExpression)
    {
        ModifierList modifiers = Modifiers(p, 0, M(Kind.Decorator));
        Node nameNode = Identifier(p, "C", 8, 9);
        NodeList typeParameters = TypeParameters(p, 10, 16, NodeFlags.None);
        Node node = isExpression
            ? p.Factory.NewClassExpression(modifiers, nameNode, typeParameters, null, null)
            : p.Factory.NewClassDeclaration(modifiers, nameNode, typeParameters, null, null);
        return Finish(p, node, 0, 20);
    }

    private static Node BuildClassDecoratorCase(Parser p, int variant)
    {
        ModifierList modifiers = variant switch
        {
            1 => Modifiers(p, 0, M(Kind.ExportKeyword), M(Kind.Decorator), M(Kind.DefaultKeyword)),
            2 => Modifiers(p, 0, M(Kind.ExportKeyword), M(Kind.Decorator)),
            3 => Modifiers(p, 0, M(Kind.Decorator), M(Kind.ExportKeyword)),
            4 => Modifiers(p, 0, M(Kind.Decorator), M(Kind.ExportKeyword), M(Kind.Decorator)),
            5 => Modifiers(p, 0, M(Kind.Decorator), M(Kind.ExportKeyword), M(Kind.DefaultKeyword), M(Kind.Decorator)),
            6 => Modifiers(p, 0, M(Kind.ExportKeyword), M(Kind.DefaultKeyword), M(Kind.Decorator)),
            7 => Modifiers(p, 0, M(Kind.Decorator), M(Kind.Decorator), M(Kind.ExportKeyword), M(Kind.Decorator), M(Kind.Decorator)),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };
        (int namePos, int nodeEnd) = variant switch
        {
            5 or 6 => (20, 26),
            7 => (24, 30),
            _ => (16, 24),
        };
        Node nameNode = Identifier(p, "C", namePos, namePos + 1);
        return Finish(p, p.Factory.NewClassDeclaration(modifiers, nameNode, null, null, null), 0, nodeEnd);
    }

    private static Node BuildClassTypeParameterFlags(Parser p, NodeFlags[] flags)
    {
        Node nameNode = Identifier(p, "C", 0, 1);
        NodeList typeParameters = TypeParameters(p, 2, 8, flags);
        return Finish(p, p.Factory.NewClassDeclaration(null, nameNode, typeParameters, null, null), 0, 10);
    }

    private static Node BuildClassReparsedModifiers(Parser p)
    {
        ModifierList modifiers = Modifiers(p, 0,
            M(Kind.PublicKeyword, NodeFlags.Reparsed), M(Kind.DeclareKeyword));
        Node nameNode = Identifier(p, "C", 12, 13);
        return Finish(p, p.Factory.NewClassDeclaration(modifiers, nameNode, null, null, null), 0, 16);
    }

    private enum TypeArgumentHost
    {
        Call,
        New,
        ExpressionWithTypeArguments,
        JsxSelfClosing,
        JsxOpening,
        TaggedTemplate,
    }

    private static Node BuildTypeArgumentExpression(
        Parser p,
        TypeArgumentHost host,
        NodeFlags[] argumentFlags,
        NodeFlags nodeFlags)
    {
        Node expression = host == TypeArgumentHost.TaggedTemplate
            ? Identifier(p, "tag", 0, 3)
            : Identifier(p, host == TypeArgumentHost.New ? "F" : "f", 0, 1);
        NodeList typeArguments = TypeArguments(p, 10, 16, argumentFlags);
        Node node = host switch
        {
            TypeArgumentHost.Call => p.Factory.NewCallExpression(expression, null, typeArguments, null, NodeFlags.None),
            TypeArgumentHost.New => p.Factory.NewNewExpression(expression, typeArguments, null),
            TypeArgumentHost.ExpressionWithTypeArguments => p.Factory.NewExpressionWithTypeArguments(expression, typeArguments),
            TypeArgumentHost.JsxSelfClosing => p.Factory.NewJsxSelfClosingElement(expression, typeArguments, null),
            TypeArgumentHost.JsxOpening => p.Factory.NewJsxOpeningElement(expression, typeArguments, null),
            TypeArgumentHost.TaggedTemplate => p.Factory.NewTaggedTemplateExpression(
                expression, null, typeArguments, Identifier(p, "tpl", 18, 21), NodeFlags.None),
            _ => throw new ArgumentOutOfRangeException(nameof(host)),
        };
        return Finish(p, node, 0, host == TypeArgumentHost.TaggedTemplate ? 24 : 20, nodeFlags);
    }

    private static Parser NewParser(string source, ScriptKind scriptKind)
    {
        var parser = new Parser();
        parser.InitializeState(source, scriptKind);
        parser.NextToken();
        return parser;
    }

    private static SourceFile FinishSourceFileThroughWorker(Parser parser, string source)
    {
        int end = Encoding.UTF8.GetByteCount(source);
        parser.Scanner.ResetPos(end);
        parser.NextToken();
        Require(parser.Token == Kind.EndOfFile, "source-file worker fixture must end at EOF");
        return parser.ParseSourceFileWorker();
    }

    private static Node Finish(Parser parser, Node node, int pos, int end, NodeFlags flags = NodeFlags.None)
    {
        Node result = parser.FinishNodeWithEnd(node, pos, end);
        result.Flags |= flags;
        return result;
    }

    private static Node Token(Parser parser, Kind kind, int pos, int end, NodeFlags flags = NodeFlags.None)
    {
        Node node = kind == Kind.Decorator
            ? parser.Factory.NewDecorator(null)
            : parser.Factory.NewToken(kind);
        return Finish(parser, node, pos, end, flags);
    }

    private static Node Identifier(Parser parser, string text, int pos, int end)
    {
        return Finish(parser, parser.Factory.NewIdentifier(text), pos, end);
    }

    private static Node Type(Parser parser, int pos, int end, NodeFlags flags = NodeFlags.None)
    {
        Node name = Identifier(parser, "T", pos, end);
        return Finish(parser, parser.Factory.NewTypeReferenceNode(name, null), pos, end, flags);
    }

    private static Node Block(Parser parser, int pos, int end)
    {
        return Finish(parser, parser.Factory.NewBlock(
            parser.NewNodeList(new TextRange(pos, end), []), multiLine: true), pos, end);
    }

    private readonly record struct ModifierSpec(Kind Kind, NodeFlags Flags);

    private static ModifierSpec M(Kind kind, NodeFlags flags = NodeFlags.None)
    {
        return new ModifierSpec(kind, flags);
    }

    private static ModifierList Modifiers(Parser parser, int start, params ModifierSpec[] items)
    {
        Node[] nodes = new Node[items.Length];
        for (int index = 0; index < items.Length; index++)
        {
            int pos = start + index * 4;
            nodes[index] = Token(parser, items[index].Kind, pos, pos + 1, items[index].Flags);
        }

        return parser.NewModifierList(new TextRange(start, start + (items.Length - 1) * 4 + 1), nodes);
    }

    private static NodeList TypeParameters(Parser parser, int pos, int end, params NodeFlags[] flags)
    {
        Node[] nodes = new Node[flags.Length];
        for (int index = 0; index < flags.Length; index++)
        {
            int itemPos = pos + index;
            Node name = Identifier(parser, "T", itemPos, itemPos + 1);
            nodes[index] = Finish(
                parser,
                parser.Factory.NewTypeParameterDeclaration(null, name, null, null, null),
                itemPos,
                itemPos + 1,
                flags[index]);
        }

        return parser.NewNodeList(new TextRange(pos, end), nodes);
    }

    private static NodeList TypeArguments(Parser parser, int pos, int end, params NodeFlags[] flags)
    {
        Node[] nodes = new Node[flags.Length];
        for (int index = 0; index < flags.Length; index++)
        {
            int itemPos = pos + index * 2;
            nodes[index] = Type(parser, itemPos, itemPos + 1, flags[index]);
        }

        return parser.NewNodeList(new TextRange(pos, end), nodes);
    }

    private static ModifierSpec[] NonJSModifiers()
    {
        return
        [
            M(Kind.PublicKeyword), M(Kind.PrivateKeyword), M(Kind.ProtectedKeyword), M(Kind.ReadonlyKeyword),
            M(Kind.AbstractKeyword), M(Kind.DeclareKeyword), M(Kind.ConstKeyword), M(Kind.OverrideKeyword),
            M(Kind.InKeyword), M(Kind.OutKeyword),
        ];
    }

    private static int Utf8ByteIndex(string text, string value)
    {
        int charIndex = text.IndexOf(value, StringComparison.Ordinal);
        Require(charIndex >= 0, $"Text '{value}' was not found in source text.");
        return Encoding.UTF8.GetByteCount(text[..charIndex]);
    }

    private static DiagnosticSnapshot[]? SnapshotDiagnostics(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return null;
        }

        DiagnosticSnapshot[] result = new DiagnosticSnapshot[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            result[index] = SnapshotDiagnostic(diagnostics[index]);
        }

        return result;
    }

    private static DiagnosticSnapshot SnapshotDiagnostic(Diagnostic diagnostic)
    {
        string[]? args = diagnostic.MessageArgs();
        Diagnostic[]? related = diagnostic.RelatedInformation();
        return new DiagnosticSnapshot
        {
            Code = diagnostic.Code(),
            Category = (int)diagnostic.Category(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
            Key = diagnostic.MessageKey().Value,
            Args = args is null ? null : (string[])args.Clone(),
            Message = diagnostic.ToString(),
            FileSet = diagnostic.File() is not null,
            Related = related is null
                ? null
                : related.Select(SnapshotDiagnostic).ToArray(),
        };
    }

    private static void VerifyFileAssociation(DiagnosticSnapshot[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return;
        }

        foreach (DiagnosticSnapshot diagnostic in diagnostics)
        {
            Require(diagnostic.FileSet, "JavaScript diagnostic must be associated with its SourceFile.");
            VerifyFileAssociation(diagnostic.Related);
        }
    }

    private static void CompareDiagnosticLists(string name, DiagnosticSnapshot[]? actual, DiagnosticSnapshot[]? expected)
    {
        if (actual is null || expected is null)
        {
            Require(actual is null && expected is null,
                $"{name}: nil/empty mismatch. C#={Format(actual)} Go={Format(expected)}");
            return;
        }

        Require(actual.Length == expected.Length,
            $"{name}: diagnostic count mismatch. C#={Format(actual)} Go={Format(expected)}");
        for (int index = 0; index < actual.Length; index++)
        {
            CompareDiagnostic(name, index, actual[index], expected[index]);
        }
    }

    private static void CompareDiagnostic(string name, int index, DiagnosticSnapshot actual, DiagnosticSnapshot expected)
    {
        Require(actual.Code == expected.Code,
            $"{name}[{index}]: code. C#={Format(actual)} Go={Format(expected)}");
        Require(actual.Category == expected.Category,
            $"{name}[{index}]: category. C#={Format(actual)} Go={Format(expected)}");
        Require(actual.Pos == expected.Pos && actual.End == expected.End,
            $"{name}[{index}]: range. C#={Format(actual)} Go={Format(expected)}");
        Require(actual.Key == expected.Key,
            $"{name}[{index}]: message key. C#={Format(actual)} Go={Format(expected)}");
        Require(actual.Message == expected.Message,
            $"{name}[{index}]: message text. C#={Format(actual)} Go={Format(expected)}");
        Require(actual.FileSet == expected.FileSet,
            $"{name}[{index}]: file association. C#={Format(actual)} Go={Format(expected)}");
        CompareStringArrays(name, index, actual.Args, expected.Args);
        CompareDiagnosticLists($"{name}[{index}].related", actual.Related, expected.Related);
    }

    private static void CompareStringArrays(string name, int index, string[]? actual, string[]? expected)
    {
        if (actual is null || expected is null)
        {
            Require(actual is null && expected is null,
                $"{name}[{index}]: null message args mismatch. C#={Format(actual)} Go={Format(expected)}");
            return;
        }

        Require(actual.SequenceEqual(expected, StringComparer.Ordinal),
            $"{name}[{index}]: message args mismatch. C#={Format(actual)} Go={Format(expected)}");
    }

    private static string Format<T>(T value)
    {
        return JsonSerializer.Serialize(value, JsonOptions);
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

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        int timeoutMilliseconds)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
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

        string standardOutput = await outputTask;
        string standardError = await errorTask;
        return new ProcessResult(process.ExitCode, standardOutput, standardError);
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private readonly record struct Options(string InternalDirectory, string OracleSourcePath);

    private sealed record SourceCase(
        string Name,
        string Source,
        ScriptKind ScriptKind,
        int[] ExpectedCodes,
        bool FullEntry = false,
        int[]? ExpectedParseCodes = null);

    private sealed record SourceSnapshot(
        DiagnosticSnapshot[]? JSDiagnostics,
        DiagnosticSnapshot[]? ParseDiagnostics,
        NodeSnapshot[]? Nodes);

    private sealed class OracleInput
    {
        public string[] Direct { get; set; } = [];

        public OracleSourceCase[] Sources { get; set; } = [];
    }

    private sealed class OracleSourceCase
    {
        public string Name { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = "JS";
    }

    private sealed class OracleOutput
    {
        public OracleResult[]? Direct { get; set; }

        public OracleResult[]? Sources { get; set; }
    }

    private sealed class OracleResult
    {
        public string Name { get; set; } = string.Empty;

        public DiagnosticSnapshot[]? Diagnostics { get; set; }

        public DiagnosticSnapshot[]? ParseDiagnostics { get; set; }

        public NodeSnapshot[]? Nodes { get; set; }
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }

        public int Category { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }

        public string Key { get; set; } = string.Empty;

        public string[]? Args { get; set; }

        public string Message { get; set; } = string.Empty;

        public bool FileSet { get; set; }

        public DiagnosticSnapshot[]? Related { get; set; }
    }

    private readonly record struct ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
