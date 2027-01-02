// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/checker/checker.go and internal/checker/relater.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for literal-expression typing,
// signed unary literals, type identity, and independently checked primitive predicates.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Parser;
using Type = TypeScriptCS.Checker.Type;

namespace LiteralTypesVerifier;

internal static class Program
{
    private static readonly string[] ExpressionSourceLines =
    [
        "null;",
        "\"hello\";",
        "\"\";",
        "\"a\\nb\\t\\\"c\\\"\";",
        "'single';",
        "\"é😀\";",
        "`template`;",
        "`line\\nnext`;",
        "0;",
        "42;",
        "42;",
        "1.5;",
        "0x1_f;",
        "0b1010;",
        "0o17;",
        "1e3;",
        "1e999;",
        "9007199254740993;",
        "+0;",
        "-0;",
        "+0;",
        "-0;",
        "+42;",
        "-42;",
        "-42;",
        "-1e999;",
        "1n;",
        "0n;",
        "42n;",
        "0xFFn;",
        "1_000n;",
        "-42n;",
        "-0n;",
        "-0n;",
        "!0;",
        "!1;",
        "!2;",
        "!true;",
        "!false;",
        "!\"\";",
        "!\"x\";",
        "!null;",
        "!0n;",
        "!1n;",
        "~0;",
        "~1n;",
        "~true;",
        "+\"1\";",
        "-\"1\";",
        "+true;",
        "-true;",
        "(1);",
        "((true));",
        "(-1);",
        "-(42);",
        "- -42;",
        "-(42n);",
        "- -42n;",
        "+(-0);",
        "!~true;",
        "!~1n;",
        "!- -42;",
        "false ? \"a\" : 2;",
        "0 ? 1 : 2;",
        "null ? 1 : 2;",
        "0 ? true : false;",
        "0 ? \"x\" : \"y\";",
        "0 ? 1 : 1;",
        "0 ? 1 : - -1;",
        "0 ? \"x\" : -\"x\";",
        "0 ? null : 2;",
        "0 ? 42n : 1n;",
        "0 ? (0 ? \"a\" : 1) : 2;",
        "0 ? !0 : !1;",
        "0 ? typeof 1 : 0;",
        "typeof 1;",
        "typeof \"x\";",
        "typeof null;",
        "typeof true;",
        "typeof -1;",
        "typeof 1n;",
        "typeof (1 - -1);",
        "0 ? typeof 42 : typeof 0;",
        "null!;",
        "1!;",
        "42n!;",
        "\"x\"!;",
        "(0 ? null : 2)!;",
        "((0 ? 1 : 2))!;",
        "(0 ? null : null)!;",
        "typeof 1!;",
        "null!!;",
        "++1;",
        "--1;",
        "++1n;",
        "--1n;",
        "1++;",
        "1--;",
        "1n++;",
        "1n--;",
        "1 + 2;",
        "1 + \"x\";",
        "\"x\" + 1;",
        "true + \"x\";",
        "1n + 2n;",
        "1 - 2;",
        "1n - 2n;",
        "1 * 2;",
        "1 ** 2;",
        "1 / 0;",
        "1 % 2;",
        "1 << 2;",
        "1 >> 2;",
        "1 >>> 2;",
        "1 | 2;",
        "1 ^ 2;",
        "1 & 2;",
        "1 += 2;",
        "1n -= 2n;",
        "1 <<= 2;",
        "1 < 2;",
        "1 <= 2;",
        "1 > 2;",
        "1 >= 2;",
        "1n < 2n;",
        "1n >= 2n;",
        "\"a\" < \"b\";",
        "1 == 1;",
        "1 === 1;",
        "\"a\" != \"a\";",
        "true === true;",
        "null == null;",
        "0 && 2;",
        "\"\" && 2;",
        "false && 2;",
        "1 || 2;",
        "0 || 2;",
        "\"\" || \"x\";",
        "1n || 2n;",
        "true || 2;",
        "null ?? 2;",
        "1 ?? 2;",
        "\"x\" ?? \"y\";",
        "null ?? null;",
        "1 &&= 2;",
        "1 ||= 2;",
        "null ??= 2;",
        "1 = 2;",
        "1, 2;",
        "1 + 2 * 3;",
        "typeof (0 ? 1 : \"x\");",
        "0 ? (1 - 2) : (1 + 2);",
        "0 ? (0 ? 1n : 2n) : 3n;",
        "`plain${1}`;",
        "`sum${1 + 2}`;",
        "`mix${\"a\" + 1}`;",
        "`nested${`in${2}`}`;",
        "`bits${1 << 3}`;",
        "`paren${(1)}`;",
        "`bool${true}`;",
        "`big${1n}`;",
        "`nullv${null}`;",
        "`nonnull${1!}`;",
        "`cond${0 ? 1 : 2}`;",
        "`num${-\"x\"}`;",
    ];

    private static readonly string[] ContextSourceLines =
    [
        "const ca: \"a\" = \"a\";",
        "const cb: \"a\" | \"b\" = \"a\";",
        "const cc: string = \"a\";",
        "const cd: \"a\" = 0 ? \"a\" : \"b\";",
        "const ce: \"a\" = 0 ? `a${true}` : \"b\";",
        "const cf: \"a\" = `a${true}` || \"b\";",
        "0[`a${true}`];",
        "`c${true}` as const;",
        "`p${true}`;",
        "`n${-\"x\"}`;",
        "`u${0 ? 1 : 2}`;",
        "`v${null}`;",
        "\"g\" = `g${true}`;",
        "`s${true + \"x\"}`;",
        "`${true + \"x\"}`;",
        "`w${0 ? - -1 : \"a\"}`;",
        "`b${!- -1}`;",
        "const ci: \"a\" = `i${true}` ?? \"b\";",
        "const cj: \"j1\" = `j${1}`;",
        "0 ? `w${-\"x\"}` : \"wa\";",
        "`w${-\"x\"}` || \"wa\";",
    ];

    private static readonly string[] DiagnosticSourceLines =
    [
        "!2;",
        "!null;",
        "-null;",
        "null - 1;",
        "++1;",
        "1++;",
        "++true;",
        "1 = 2;",
        "1 += 2;",
        "1 &&= 2;",
        "true - false;",
        "true & false;",
        "+\"x\";",
        "1 < 2;",
        "1 === \"1\";",
        "1 == \"1\";",
        "true === false;",
        "1 === 1;",
        "1 === 2;",
        "\"a\" === \"a\";",
        "\"a\" === \"b\";",
        "1 < \"1\";",
        "true < false;",
        "true < 1;",
        "\"a\" < \"b\";",
        "true + false;",
        "true + \"x\";",
        "1, 2;",
        "(1, 2);",
        "\"x\", 2;",
        "(1 + 2, 3);",
        "(!true, 2);",
        "(-1, 2);",
        "(1 << 2, 3);",
        "((1), 2);",
        "(1, (2, 3));",
        "1 ?? 2;",
        "\"x\" ?? \"y\";",
        "true ?? false;",
        "null ?? 2;",
        "null ?? null;",
        "(null ?? 2) ?? 3;",
        "(0 ? null : 1) ?? 2;",
        "1 << 32;",
        "2 >> 33;",
        "1 << 64;",
        "1 << 31;",
        "(-1) << 32;",
        "1 << (32 + 1);",
        "1 << 2 + 30;",
        "1 << -32;",
    ];

    private static string ExpressionSource => string.Join('\n', ExpressionSourceLines) + "\n";
    private static string ContextSource => string.Join('\n', ContextSourceLines) + "\n";
    private static string DiagnosticSource => string.Join('\n', DiagnosticSourceLines) + "\n";

    private static string BoundarySource
    {
        get
        {
            const string conditionalUnion10 =
                "0 ? \"a\" : 0 ? \"b\" : 0 ? \"c\" : 0 ? \"d\" : 0 ? \"e\" : " +
                "0 ? \"f\" : 0 ? \"g\" : 0 ? \"h\" : 0 ? \"i\" : \"j\"";
            string span = "${" + conditionalUnion10 + "}";
            return "0[`" + string.Concat(span, span, span, span, span) + "`];\n";
        }
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);

            Console.WriteLine(
                $"PASS literal expressions: {expected.Count} differential observations cover " +
                $"{ExpressionSourceLines.Length} parsed expressions (strict/loose), template evaluation and literal types, " +
                "contextual freshness, binary diagnostics with UTF-8 ranges/messages/related information and TypeOnly suppression, " +
                "comma/nullish diagnostics, shift-simplification suggestions, " +
                "signed literals, conditional/typeof/non-null/update/binary " +
                "results, the shared tuple/template cross-product boundary, non-nullable filtering, primitive kind checks, " +
                "assignability, and type facts.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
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
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        SourceFile sourceFile = Parser.ParseSourceFile(default, ExpressionSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Expression matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed expression source has no statement list.");
        var expressions = new List<Node>(statements.Length);
        foreach (Node statement in statements)
        {
            if (statement is not ExpressionStatement { Expression: not null } expressionStatement)
            {
                throw new InvalidDataException(
                    $"Expression matrix contains non-expression statement kind '{statement.Kind}'.");
            }

            expressions.Add(expressionStatement.Expression);
        }

        if (expressions.Count != ExpressionSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {ExpressionSourceLines.Length} expression statements, parsed {expressions.Count}.");
        }

        (string Name, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            for (int index = 0; index < expressions.Count; index++)
            {
                Type type = checker.CheckExpression(expressions[index]);
                lines.Add($"expr.{modeName}.{index:D2}\t{DescribeType(type)}");
                lines.Add($"expr.{modeName}.{index:D2}.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
            }

            lines.Add($"expr.{modeName}.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach ((string modeName, bool strict) in modes)
        {
            BuildPrimitiveExpected(lines, modeName, strict);
        }

        BuildContextExpected(lines);
        BuildDiagnosticExpected(lines);
        BuildBoundaryExpected(lines);
        return lines;
    }

    private static void BuildContextExpected(List<string> lines)
    {
        SourceFile sourceFile = Parser.ParseSourceFile(default, ContextSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Context matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed context source has no statement list.");
        if (statements.Length != ContextSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {ContextSourceLines.Length} context statements, parsed {statements.Length}.");
        }

        Checker declarationChecker = CreateChecker(strict: true);
        var initializers = new List<Node>();
        for (int index = 0; index < 6; index++)
        {
            VariableStatement variableStatement = statements[index] as VariableStatement
                ?? throw new InvalidDataException("Expected a context variable statement.");
            VariableDeclarationList declarationList = variableStatement.DeclarationList as VariableDeclarationList
                ?? throw new InvalidDataException("Variable statement has no declaration list.");
            Node[] declarations = declarationList.Declarations?.Nodes
                ?? throw new InvalidDataException("Variable declaration list is empty.");
            VariableDeclaration declaration = declarations[0] as VariableDeclaration
                ?? throw new InvalidDataException("Expected a variable declaration.");
            Node typeNode = declaration.Type
                ?? throw new InvalidDataException("Context variable has no type annotation.");
            Node initializer = declaration.Initializer
                ?? throw new InvalidDataException("Context variable has no initializer.");
            Identifier name = declaration.Name as Identifier
                ?? throw new InvalidDataException("Context variable name is not an identifier.");
            Type annotationType = declarationChecker.GetTypeFromTypeNode(typeNode);
            Type directType = declarationChecker.CheckExpression(initializer);
            Type contextualType = declarationChecker.CheckExpressionWithContextualType(
                initializer,
                annotationType,
                CheckMode.Normal);
            lines.Add($"context.{name.Text}.annotation\t{DescribeType(annotationType)}");
            lines.Add($"context.{name.Text}.direct\t{DescribeType(directType)}");
            lines.Add($"context.{name.Text}.contextual\t{DescribeType(contextualType)}");
            initializers.Add(initializer);
        }

        ConditionalExpression ce = (ConditionalExpression)initializers[4];
        TemplateExpression ceTemplate = ce.WhenTrue as TemplateExpression
            ?? throw new InvalidDataException("ce conditional branch is not a template expression.");
        BinaryExpression cf = (BinaryExpression)initializers[5];
        TemplateExpression cfTemplate = cf.Left as TemplateExpression
            ?? throw new InvalidDataException("cf logical operand is not a template expression.");
        Type ceContext = declarationChecker.GetContextualType(ceTemplate)
            ?? throw new InvalidDataException("ce template has no contextual type.");
        Type cfContext = declarationChecker.GetContextualType(cfTemplate)
            ?? throw new InvalidDataException("cf template has no contextual type.");
        lines.Add($"context.ce.templateContext\t{DescribeType(ceContext)}");
        lines.Add($"context.ce.templateType\t{DescribeType(declarationChecker.CheckExpression(ceTemplate))}");
        lines.Add($"context.cf.templateContext\t{DescribeType(cfContext)}");
        lines.Add($"context.cf.templateType\t{DescribeType(declarationChecker.CheckExpression(cfTemplate))}");

        ExpressionStatement elementStatement = (ExpressionStatement)statements[6];
        ElementAccessExpression elementAccess = elementStatement.Expression as ElementAccessExpression
            ?? throw new InvalidDataException("Expected an element-access context expression.");
        Node elementArgument = elementAccess.ArgumentExpression
            ?? throw new InvalidDataException("Element access has no argument expression.");
        lines.Add($"context.template.elemental\t{DescribeType(declarationChecker.CheckExpression(elementArgument))}");

        ExpressionStatement constStatement = (ExpressionStatement)statements[7];
        AsExpression constAssertion = constStatement.Expression as AsExpression
            ?? throw new InvalidDataException("Expected an as-const expression.");
        Node constExpression = constAssertion.Expression
            ?? throw new InvalidDataException("As expression has no expression operand.");
        lines.Add($"context.template.constassert\t{DescribeType(declarationChecker.CheckExpression(constExpression))}");

        ExpressionStatement assignmentStatement = (ExpressionStatement)statements[12];
        BinaryExpression assignment = assignmentStatement.Expression as BinaryExpression
            ?? throw new InvalidDataException("Expected an assignment context expression.");
        Node assignmentTemplate = assignment.Right
            ?? throw new InvalidDataException("Assignment expression has no right operand.");
        Type assignmentContext = declarationChecker.GetContextualType(assignmentTemplate)
            ?? throw new InvalidDataException("Assignment template has no contextual type.");
        lines.Add($"context.assignment.templateContext\t{DescribeType(assignmentContext)}");
        lines.Add($"context.assignment.templateType\t{DescribeType(declarationChecker.CheckExpression(assignmentTemplate))}");

        Checker templateChecker = CreateChecker(strict: true);
        (string Name, string[] Texts, Type Placeholder)[] templateCases =
        [
            ("p", ["p", ""], templateChecker.NumberType!),
            ("n", ["n", ""], templateChecker.NumberType!),
            ("u", ["", ""], templateChecker.NumberType!),
            ("v", ["v", ""], templateChecker.StringType!),
            ("s", ["s", ""], templateChecker.NumberType!),
            ("empty", ["", ""], templateChecker.NumberType!),
            ("w", ["w", ""], templateChecker.NumberType!),
            ("b", ["b", ""], templateChecker.NumberType!),
        ];
        for (int offset = 0; offset < templateCases.Length; offset++)
        {
            int statementIndex = offset < 4 ? 8 + offset : 13 + (offset - 4);
            ExpressionStatement statement = (ExpressionStatement)statements[statementIndex];
            TemplateExpression template = statement.Expression as TemplateExpression
                ?? throw new InvalidDataException("Expected a template-expression context case.");
            Type directType = templateChecker.CheckExpression(template);
            Type contextualType = templateChecker.GetTemplateLiteralType(
                templateCases[offset].Texts,
                [templateCases[offset].Placeholder]);
            Type contextualResult = templateChecker.CheckExpressionWithContextualType(
                template,
                contextualType,
                CheckMode.Normal);
            lines.Add($"context.template.{templateCases[offset].Name}.direct\t{DescribeType(directType)}");
            lines.Add($"context.template.{templateCases[offset].Name}.contextualType\t{DescribeType(contextualType)}");
            lines.Add($"context.template.{templateCases[offset].Name}.contextual\t{DescribeType(contextualResult)}");
        }

        VariableStatement ciStatement = (VariableStatement)statements[17];
        VariableDeclaration ciDeclaration = (VariableDeclaration)((VariableDeclarationList)ciStatement.DeclarationList!).Declarations!.Nodes![0];
        BinaryExpression ciBinary = ciDeclaration.Initializer as BinaryExpression
            ?? throw new InvalidDataException("ci initializer is not a binary expression.");
        Node ciTemplate = ciBinary.Left
            ?? throw new InvalidDataException("ci nullish-coalesce operand is missing.");
        Type ciContext = declarationChecker.GetContextualType(ciTemplate)
            ?? throw new InvalidDataException("ci template has no contextual type.");
        lines.Add($"context.ci.templateContext\t{DescribeType(ciContext)}");
        lines.Add($"context.ci.templateType\t{DescribeType(declarationChecker.CheckExpression(ciTemplate))}");

        VariableStatement cjStatement = (VariableStatement)statements[18];
        VariableDeclaration cjDeclaration = (VariableDeclaration)((VariableDeclarationList)cjStatement.DeclarationList!).Declarations!.Nodes![0];
        Node cjInitializer = cjDeclaration.Initializer
            ?? throw new InvalidDataException("cj initializer is missing.");
        Type cjDirect = declarationChecker.CheckExpression(cjInitializer);
        Type cjContext = declarationChecker.GetTypeFromTypeNode(
            cjDeclaration.Type ?? throw new InvalidDataException("cj annotation is missing."));
        Type cjContextual = declarationChecker.CheckExpressionWithContextualType(
            cjInitializer,
            cjContext,
            CheckMode.Normal);
        lines.Add($"context.cj.direct\t{DescribeType(cjDirect)}");
        lines.Add($"context.cj.contextual\t{DescribeType(cjContextual)}");

        Checker mappedTemplateChecker = CreateChecker(strict: true);
        Type mappedContext = mappedTemplateChecker.GetTemplateLiteralType(
            ["w", ""],
            [mappedTemplateChecker.NumberType!]);
        lines.Add($"context.template.mappedTruthy\t{FormatBool(mappedTemplateChecker.HasTypeFacts(mappedContext, TypeFacts.Truthy))}");
        lines.Add($"context.template.mappedFalsy\t{FormatBool(mappedTemplateChecker.HasTypeFacts(mappedContext, TypeFacts.Falsy))}");
        Node mixedConditional = ((ExpressionStatement)statements[19]).Expression!;
        Node mixedLogical = ((ExpressionStatement)statements[20]).Expression!;
        Type mixedConditionalType = mappedTemplateChecker.CheckExpressionWithContextualType(
            mixedConditional,
            mappedContext,
            CheckMode.Normal);
        Type mixedLogicalType = mappedTemplateChecker.CheckExpressionWithContextualType(
            mixedLogical,
            mappedContext,
            CheckMode.Normal);
        lines.Add($"context.template.mixedConditionalType\t{DescribeType(mappedContext)}");
        lines.Add($"context.template.mixedConditional\t{DescribeType(mixedConditionalType)}");
        lines.Add($"context.template.mixedLogical\t{DescribeType(mixedLogicalType)}");
        lines.Add($"context.mappedTypeCount\t{mappedTemplateChecker.TypeCount.ToString(CultureInfo.InvariantCulture)}");

        lines.Add($"context.typeCount\t{templateChecker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
    }

    private static void BuildDiagnosticExpected(List<string> lines)
    {
        SourceFile sourceFile = Parser.ParseSourceFile(default, DiagnosticSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Diagnostic matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed diagnostic source has no statement list.");
        if (statements.Length != DiagnosticSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {DiagnosticSourceLines.Length} diagnostic statements, parsed {statements.Length}.");
        }

        (string ModeName, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            foreach (Node statement in statements)
            {
                ExpressionStatement expressionStatement = (ExpressionStatement)statement;
                _ = checker.CheckExpression(
                    expressionStatement.Expression
                    ?? throw new InvalidDataException("Diagnostic expression statement is empty."));
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            lines.Add($"diagnostics.{modeName}.count\t{diagnostics.Length.ToString(CultureInfo.InvariantCulture)}");
            for (int index = 0; index < diagnostics.Length; index++)
            {
                lines.Add(FormattableString.Invariant(
                    $"diagnostics.{modeName}.{index:D2}\t{DescribeDiagnostic(diagnostics[index])}"));
            }

            Diagnostic[] suggestions = checker.SuggestionDiagnostics.GetDiagnostics();
            lines.Add($"suggestions.{modeName}.count\t{suggestions.Length.ToString(CultureInfo.InvariantCulture)}");
            for (int index = 0; index < suggestions.Length; index++)
            {
                lines.Add(FormattableString.Invariant(
                    $"suggestions.{modeName}.{index:D2}\t{DescribeDiagnostic(suggestions[index])}"));
            }

            Checker typeOnlyChecker = CreateChecker(strict);
            foreach (Node statement in statements)
            {
                ExpressionStatement expressionStatement = (ExpressionStatement)statement;
                _ = typeOnlyChecker.GetTypeOfExpression(
                    expressionStatement.Expression
                    ?? throw new InvalidDataException("Diagnostic expression statement is empty."));
            }

            Diagnostic[] typeOnlyDiagnostics = typeOnlyChecker.Diagnostics.GetDiagnostics();
            lines.Add(
                $"diagnostics.{modeName}.typeOnly.count\t{typeOnlyDiagnostics.Length.ToString(CultureInfo.InvariantCulture)}");
            for (int index = 0; index < typeOnlyDiagnostics.Length; index++)
            {
                lines.Add(FormattableString.Invariant(
                    $"diagnostics.{modeName}.typeOnly.{index:D2}\t{DescribeDiagnostic(typeOnlyDiagnostics[index])}"));
            }

            Diagnostic[] typeOnlySuggestions = typeOnlyChecker.SuggestionDiagnostics.GetDiagnostics();
            lines.Add(
                $"suggestions.{modeName}.typeOnly.count\t{typeOnlySuggestions.Length.ToString(CultureInfo.InvariantCulture)}");
            for (int index = 0; index < typeOnlySuggestions.Length; index++)
            {
                lines.Add(FormattableString.Invariant(
                    $"suggestions.{modeName}.typeOnly.{index:D2}\t{DescribeDiagnostic(typeOnlySuggestions[index])}"));
            }
        }
    }

    private static string DescribeDiagnostic(Diagnostic diagnostic)
    {
        Diagnostic[]? related = diagnostic.RelatedInformation();
        var builder = new StringBuilder();
        builder.Append(diagnostic.Code().ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(diagnostic.Pos().ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(diagnostic.End().ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(EncodeDiagnosticText(diagnostic.ToString()))
            .Append(':')
            .Append((related?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        if (related is not null)
        {
            foreach (Diagnostic item in related)
            {
                builder.Append('|')
                    .Append(item.Code().ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(item.Pos().ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(item.End().ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(((int)item.Category()).ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(EncodeDiagnosticText(item.ToString()));
            }
        }

        return builder.ToString();
    }

    private static string EncodeDiagnosticText(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static void BuildBoundaryExpected(List<string> lines)
    {
        SourceFile sourceFile = Parser.ParseSourceFile(default, BoundarySource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Boundary matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed boundary source has no statement list.");
        if (statements.Length != 1 || statements[0] is not ExpressionStatement { Expression: ElementAccessExpression elementAccess })
        {
            throw new InvalidDataException("Boundary source did not parse as an element-access expression.");
        }

        Node template = elementAccess.ArgumentExpression
            ?? throw new InvalidDataException("Boundary element access has no template argument.");
        if (template.Kind != Kind.TemplateExpression)
        {
            throw new InvalidDataException("Boundary element-access argument is not a template expression.");
        }

        (string ModeName, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            Type type = checker.CheckExpression(template);
            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            lines.Add($"boundary.{modeName}.type\t{DescribeType(type)}");
            lines.Add($"boundary.{modeName}.diagnostics.count\t{diagnostics.Length.ToString(CultureInfo.InvariantCulture)}");
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                lines.Add(FormattableString.Invariant(
                    $"boundary.{modeName}.diagnostic.{index:D2}\t{diagnostic.Code()}:{diagnostic.Pos()}:{diagnostic.End()}:{(int)diagnostic.Category()}"));
            }
        }
    }

    private static Checker CreateChecker(bool strict)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        return checker;
    }

    private static void BuildPrimitiveExpected(List<string> lines, string modeName, bool strict)
    {
        Checker checker = CreateChecker(strict);
        (string Name, Type Type)[] scene = BuildPrimitiveScene(checker);
        (string Name, TypeFlags Flags)[] kinds =
        [
            ("numberLike", TypeFlags.NumberLike),
            ("bigIntLike", TypeFlags.BigIntLike),
            ("stringLike", TypeFlags.StringLike),
            ("booleanLike", TypeFlags.BooleanLike),
            ("esSymbolLike", TypeFlags.ESSymbolLike),
            ("voidLike", TypeFlags.VoidLike),
            ("primitive", TypeFlags.Primitive),
            ("definitelyFalsy", TypeFlags.DefinitelyFalsy),
            ("unit", TypeFlags.Unit),
            ("never", TypeFlags.Never),
        ];

        foreach ((string name, Type type) in scene)
        {
            lines.Add($"primitive.{modeName}.type.{name}\t{DescribeType(type)}");
        }

        foreach ((string name, Type type) in scene)
        {
            uint facts = (uint)checker.GetTypeFacts(type, TypeFacts.All);
            lines.Add($"primitive.{modeName}.facts.{name}\t{facts.ToString(CultureInfo.InvariantCulture)}");
        }

        foreach ((string name, Type type) in scene)
        {
            foreach ((string kindName, TypeFlags flags) in kinds)
            {
                lines.Add(
                    $"primitive.{modeName}.maybe.{name}.{kindName}\t" +
                    FormatBool(checker.MaybeTypeOfKind(type, flags)));
            }
        }

        foreach ((string name, Type type) in scene)
        {
            foreach ((string kindName, TypeFlags flags) in kinds)
            {
                lines.Add(
                    $"primitive.{modeName}.kindassign.{name}.{kindName}\t" +
                    FormatBool(checker.IsTypeAssignableToKind(type, flags)));
            }
        }

        foreach ((string sourceName, Type sourceType) in scene)
        {
            foreach ((string targetName, Type targetType) in scene)
            {
                lines.Add(
                    $"primitive.{modeName}.assign.{sourceName}.{targetName}\t" +
                    FormatBool(checker.IsTypeAssignableTo(sourceType, targetType)));
            }
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.unary.{name}\t{DescribeType(checker.GetUnaryResultType(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.base.{name}\t{DescribeType(checker.GetBaseTypeOfLiteralTypeExpression(type))}");
            lines.Add(
                $"primitive.{modeName}.comparisonbase.{name}\t{DescribeType(checker.GetBaseTypeOfLiteralTypeForComparisonExpression(type))}");
            lines.Add(
                $"primitive.{modeName}.falsy.{name}\t{DescribeType(checker.ExtractDefinitelyFalsyTypes(type))}");
            lines.Add(
                $"primitive.{modeName}.truthy.{name}\t{DescribeType(checker.RemoveDefinitelyFalsyTypes(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            if (strict && (name == "any" || name == "unknown"))
            {
                continue;
            }

            lines.Add(
                $"primitive.{modeName}.nonnullable.{name}\t{DescribeType(checker.GetNonNullableType(type))}");
            lines.Add(
                $"primitive.{modeName}.nullable.{name}\t{FormatBool(checker.IsNullableType(type))}");
        }

        foreach ((string name, Type type) in scene)
        {
            lines.Add(
                $"primitive.{modeName}.nonnullableifneeded.{name}\t{DescribeType(checker.GetNonNullableTypeIfNeeded(type))}");
        }

        lines.Add($"primitive.{modeName}.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
    }

    private static (string Name, Type Type)[] BuildPrimitiveScene(Checker checker)
    {
        double negativeZeroBits = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL));
        return
        [
            ("any", checker.AnyType!),
            ("unknown", checker.UnknownType!),
            ("undefined", checker.UndefinedType!),
            ("null", checker.NullType!),
            ("string", checker.StringType!),
            ("number", checker.NumberType!),
            ("bigint", checker.BigIntType!),
            ("boolean", checker.BooleanType!),
            ("symbol", checker.ESSymbolType!),
            ("void", checker.VoidType!),
            ("never", checker.NeverType!),
            ("nonPrimitive", checker.NonPrimitiveType!),
            ("emptyString", checker.EmptyStringType!),
            ("hello", checker.GetStringLiteralType("hello")),
            ("zero", checker.ZeroType!),
            ("one", checker.GetNumberLiteralType(new Number(1))),
            ("negativeZero", checker.GetNumberLiteralType(new Number(negativeZeroBits))),
            ("infinity", checker.GetNumberLiteralType(Number.Inf(1))),
            ("nan", checker.GetNumberLiteralType(Number.NaN())),
            ("bigintZero", checker.ZeroBigIntType!),
            ("bigintOne", checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: false))),
            ("bigintNegativeOne", checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: true))),
            ("true", checker.TrueType!),
            ("false", checker.FalseType!),
            ("regularTrue", checker.RegularTrueType!),
            ("regularFalse", checker.RegularFalseType!),
            ("stringOrNumber", checker.GetUnionType([checker.StringType!, checker.NumberType!])),
            ("typeof", checker.TypeOfType!),
            ("stringOrNull", checker.GetUnionType([checker.StringType!, checker.NullType!])),
            ("helloOrNull", checker.GetUnionType([checker.GetStringLiteralType("hello"), checker.NullType!])),
            ("voidOrUndefined", checker.GetUnionType([checker.VoidType!, checker.UndefinedType!])),
            ("helloOrNullOrUndefined", checker.GetUnionType([
                checker.GetStringLiteralType("hello"),
                checker.NullType!,
                checker.UndefinedType!,
            ])),
        ];
    }

    private static string DescribeType(Type type)
    {
        string shape = type.Kind() switch
        {
            TypeKind.Intrinsic => "intrinsic:" + type.AsIntrinsicType().IntrinsicName(),
            TypeKind.Literal => DescribeLiteral(type),
            TypeKind.Union => DescribeUnion(type),
            TypeKind.Intersection => "intersection",
            _ => "other",
        };
        return FormattableString.Invariant(
            $"kind={(int)type.Kind()};flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};id={type.Id().Value};shape={shape}");
    }

    private static string DescribeLiteral(Type type)
    {
        string fresh = FormatBool(Checker.IsFreshLiteralType(type));
        uint regular = type.AsLiteralType().RegularType()!.Id().Value;
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = Checker.GetStringLiteralValue(type);
            string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(value));
            return $"string:{hex}:fresh={fresh}:regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = Checker.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return $"number:{bits.ToString("X16", CultureInfo.InvariantCulture)}:fresh={fresh}:" +
                   $"regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = Checker.GetBigIntLiteralValue(type);
            return $"bigint:{FormatBool(value.Negative)}:{value.Base10Value}:fresh={fresh}:" +
                   $"regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = Checker.GetBooleanLiteralValue(type);
            return $"boolean:{FormatBool(value)}:fresh={fresh}:regular={regular.ToString(CultureInfo.InvariantCulture)}";
        }

        return "literal:unknown";
    }

    private static string DescribeUnion(Type type)
    {
        Type[] constituents = type.Types() ?? [];
        var parts = new string[constituents.Length];
        for (int index = 0; index < constituents.Length; index++)
        {
            parts[index] = DescribeType(constituents[index]);
        }

        return "union:[" + string.Join(',', parts) + "]";
    }

    private static string FormatBool(bool value) => value ? "true" : "false";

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
            "tscs-literaltypes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_literaltypes_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                },
                JsonSerializer.Serialize(new
                {
                    source = ExpressionSource,
                    contextSource = ContextSource,
                    diagnosticSource = DiagnosticSource,
                    boundarySource = BoundarySource,
                }));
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
        "module github.com/microsoft/TypeScript/tsc/literaltypesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "encoding/json"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        type request struct {
            Source           string `json:"source"`
            ContextSource    string `json:"contextSource"`
            DiagnosticSource string `json:"diagnosticSource"`
            BoundarySource   string `json:"boundarySource"`
        }

        func main() {
            var input request
            if err := json.NewDecoder(os.Stdin).Decode(&input); err != nil {
                fmt.Fprintln(os.Stderr, "decode request:", err)
                os.Exit(2)
            }
            lines, err := checker.RunLiteralTypesOracle(input.Source, input.ContextSource, input.DiagnosticSource, input.BoundarySource)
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
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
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
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        await process.WaitForExitAsync();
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
