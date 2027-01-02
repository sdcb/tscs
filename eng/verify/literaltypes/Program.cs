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
using TypeScriptCS.TsPath;
using BinderApi = TypeScriptCS.Binder.Binder;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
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

    private static readonly string[] TemplateContextSourceLines =
    [
        "[`arr${1!}`] as const;",
        "[...[`spread${1!}`]] as const;",
        "({ key: `prop${1!}` }) as const;",
        "0[((`nested${1!}`))];",
        "(((`plain${1!}`)));",
        "0[(`elem${1!}`)];",
        "const cs: string = `tag${1!}`;",
        "const cn: number = `tag${1!}`;",
        "const cl: \"tag1\" = `tag${1!}`;",
        "const cast = `tag${1!}` as const;",
        "`tag${1!}`;",
        "`union${1!}`;",
        "`first${1!}`;",
    ];

    private static readonly string[] RegexSourceLines =
    [
        "/a/;",
        "/a/gi;",
        "/[a/b]/;",
        """/[a\/b]+/gi;""",
        """/\p{Script=Greek}/u;""",
        """/\p{Script=Greek}/v;""",
        """/a/dgimsuy;""",
        """/a/v;""",
        """/(?<name>a)\k<name>/;""",
        "/*é😀*/ /a/u;",
        "/a/;",
    ];

    private const string TemplateEntitySource =
        "const k = \"K\";\n" +
        "const n = 4;\n" +
        "const paren = (1 + 2);\n" +
        "`x${k}y${n + 2}z${paren}w`;\n";

    private static readonly RegexDiagnosticCase[] RegexDiagnosticCases =
    [
        new("unknown-flag", "/a/z;", ScriptTarget.Latest),
        new("duplicate-flag", "/a/gg;", ScriptTarget.Latest),
        new("unicode-and-sets", "/a/uv;", ScriptTarget.Latest),
        new("flag-d-es2021", "/a/d;", ScriptTarget.ES2021),
        new("flag-d-es2022", "/a/d;", ScriptTarget.ES2022),
        new("flag-s-es2017", "/a/s;", ScriptTarget.ES2017),
        new("flag-s-es2018", "/a/s;", ScriptTarget.ES2018),
        new("flag-v-es2023", "/a/v;", ScriptTarget.ES2023),
        new("flag-v-es2024", "/a/v;", ScriptTarget.ES2024),
        new("pattern-modifier-es2024", "/(?i:a)/;", ScriptTarget.ES2024),
        new("pattern-modifier-es2025", "/(?i:a)/;", ScriptTarget.ES2025),
        new("pattern-quantifier", "/a{2,1}/;", ScriptTarget.Latest),
        new("pattern-class-range", "/[z-a]/u;", ScriptTarget.Latest),
        new("pattern-unicode-suggestion", """/\p{Script=Greeek}/u;""", ScriptTarget.Latest),
        new("pattern-and-flag-errors", "/a{2,1}/z;", ScriptTarget.Latest),
        new("utf8-offset", "/*é😀*/ /a/zz;", ScriptTarget.Latest),
        new("unterminated", "/abc", ScriptTarget.Latest),
        new("parse-diagnostic-suppression", "@\n/a/zz;", ScriptTarget.Latest),
    ];

    private sealed record RegexDiagnosticCase(string Name, string Source, ScriptTarget Target);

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

    private static readonly string[] UnknownLikeSourceLines =
    [
        "let empty: undefined | null | {} = null;",
        "let reordered: {} | null | undefined = null;",
        "let extra: string | undefined | null | {} = null;",
        "let duplicate: undefined | null | {} | {} = null;",
        "let nullable: undefined | null = null;",
        "let missingNull: undefined | {} = null;",
        "let emptyTypeOnly: {} = null;",
    ];

    private static string ExpressionSource => string.Join('\n', ExpressionSourceLines) + "\n";
    private static string ContextSource => string.Join('\n', ContextSourceLines) + "\n";
    private static string DiagnosticSource => string.Join('\n', DiagnosticSourceLines) + "\n";
    private static string TemplateContextSource => string.Join('\n', TemplateContextSourceLines) + "\n";
    private static string RegexSource => string.Join('\n', RegexSourceLines) + "\n";
    private static string UnknownLikeSource => string.Join('\n', UnknownLikeSourceLines) + "\n";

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
                $"{ExpressionSourceLines.Length} parsed expressions (strict/loose), shared template evaluator and " +
                "contextual propagation, regular-expression grammar diagnostics with target gating and UTF-8 ranges, " +
                "contextual freshness, binary diagnostics with UTF-8 ranges/messages/related information and TypeOnly suppression, " +
                "comma/nullish diagnostics, shift-simplification suggestions, " +
                "signed literals, conditional/typeof/non-null/update/binary " +
                "results, the shared tuple/template cross-product boundary, non-nullable filtering, primitive kind checks, " +
                "assignability, type facts, and unknown-like unions with parsed object constituents.");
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

        BuildUnknownLikeExpected(lines);
        BuildContextExpected(lines);
        BuildDiagnosticExpected(lines);
        BuildTemplateContextExpected(lines);
        BuildTemplateEntityExpected(lines);
        BuildRegexExpected(lines);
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

    private static void BuildTemplateContextExpected(List<string> lines)
    {
        SourceFile sourceFile = Parser.ParseSourceFile(default, TemplateContextSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Template-context matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        var templates = new List<TemplateExpression>();
        CollectNodes(sourceFile, templates);
        if (templates.Count != TemplateContextSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {TemplateContextSourceLines.Length} template expressions, parsed {templates.Count}.");
        }

        (string ModeName, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            for (int index = 0; index < templates.Count; index++)
            {
                TemplateExpression template = templates[index];
                bool isConstContext = checker.IsConstContext(template);
                bool isLiteralContext = checker.IsTemplateLiteralContext(template);
                Type type = checker.CheckExpression(template);
                bool expectedConst = index is 0 or 1 or 2 or 9;
                bool expectedLiteralContext = index is 3 or 5;
                if (isConstContext != expectedConst || isLiteralContext != expectedLiteralContext)
                {
                    throw new InvalidDataException(
                        $"Template context fixture {index} produced const={isConstContext}, literal={isLiteralContext}.");
                }

                if (index is 4 or 6 or 7 or 10 or 11 or 12 &&
                    (type.Flags() & TypeFlags.String) == 0)
                {
                    throw new InvalidDataException(
                        $"Template context fixture {index} did not fall back to string.");
                }

                if (index is 0 or 1 or 2 or 3 or 5 or 8 or 9 &&
                    (type.Flags() & TypeFlags.StringLiteral) == 0)
                {
                    throw new InvalidDataException(
                        $"Template context fixture {index} did not produce a string literal type.");
                }

                lines.Add($"template.context.{modeName}.{index:D2}.const\t{FormatBool(isConstContext)}");
                lines.Add($"template.context.{modeName}.{index:D2}.literalContext\t{FormatBool(isLiteralContext)}");
                lines.Add($"template.context.{modeName}.{index:D2}.type\t{DescribeType(type)}");
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            lines.Add($"template.context.{modeName}.diagnostics.count\t" +
                      diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                lines.Add($"template.context.{modeName}.diagnostics.{index:D2}\t" +
                          DescribeDiagnostic(diagnostics[index]));
            }

            lines.Add($"template.context.{modeName}.typeCount\t" +
                      checker.TypeCount.ToString(CultureInfo.InvariantCulture));
        }

        Checker contextualChecker = CreateChecker(strict: true);
        Type tagTemplate = contextualChecker.GetTemplateLiteralType(
            ["tag", ""],
            [contextualChecker.NumberType!]);
        Type tagOrNull = contextualChecker.GetUnionType([tagTemplate, contextualChecker.NullType!]);
        Type nullOrTag = contextualChecker.GetUnionType([contextualChecker.NullType!, tagTemplate]);
        (string Name, int TemplateIndex, Type ContextType)[] contextualCases =
        [
            ("template", 10, tagTemplate),
            ("union", 11, tagOrNull),
            ("reverseUnion", 12, nullOrTag),
        ];
        foreach ((string name, int templateIndex, Type contextType) in contextualCases)
        {
            Type result = contextualChecker.CheckExpressionWithContextualType(
                templates[templateIndex],
                contextType,
                CheckMode.Normal);
            lines.Add($"template.contextual.{name}.contextualType\t{DescribeType(contextType)}");
            lines.Add($"template.contextual.{name}.result\t{DescribeType(result)}");
        }

        lines.Add($"template.contextual.typeCount\t" +
                  contextualChecker.TypeCount.ToString(CultureInfo.InvariantCulture));
    }

    private static void BuildTemplateEntityExpected(List<string> lines)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/template-entity.ts");
        var parseOptions = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile sourceFile = Parser.ParseSourceFile(parseOptions, TemplateEntitySource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Template-entity matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        BinderApi.BindSourceFile(sourceFile);
        var templates = new List<TemplateExpression>();
        CollectNodes(sourceFile, templates);
        if (templates.Count != 1)
        {
            throw new InvalidDataException(
                $"Expected one entity-backed template expression, parsed {templates.Count}.");
        }

        Checker checker = CreateChecker(strict: true);
        checker.Files = [sourceFile];
        checker.FileIndexMap = new Dictionary<SourceFile, int>(ReferenceEqualityComparer.Instance)
        {
            [sourceFile] = 0,
        };
        checker.LanguageVersion = ScriptTarget.ESNext;
        checker.ModuleKind = ModuleKind.ESNext;
        checker.CompilerOptions = new CompilerOptions();
        foreach ((_, Symbol? symbol) in sourceFile.Locals?.All() ?? [])
        {
            if (symbol is not null)
            {
                checker.MergeGlobalSymbol(symbol);
            }
        }

        foreach (string name in new[] { "Infinity", "NaN" })
        {
            checker.Globals.Set(name, checker.NewSymbol(SymbolFlags.BlockScopedVariable, name));
        }

        TemplateExpression template = templates[0];
        Type type = checker.CheckExpression(template);
        if ((type.Flags() & TypeFlags.StringLiteral) == 0 ||
            Checker.GetStringLiteralValue(type) != "xKy6z3w")
        {
            throw new InvalidDataException(
                $"Entity-backed template did not evaluate through shared Checker.Evaluate: {DescribeType(type)}.");
        }

        lines.Add($"template.entity.type\t{DescribeType(type)}");
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        lines.Add($"template.entity.diagnostics.count\t{diagnostics.Length.ToString(CultureInfo.InvariantCulture)}");
        for (int index = 0; index < diagnostics.Length; index++)
        {
            lines.Add($"template.entity.diagnostics.{index:D2}\t{DescribeDiagnostic(diagnostics[index])}");
        }
    }

    private static void BuildRegexExpected(List<string> lines)
    {
        SourceFile validSource = Parser.ParseSourceFile(default, RegexSource, ScriptKind.TS);
        if (validSource.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Regex matrix produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        var literals = new List<RegularExpressionLiteral>();
        CollectNodes(validSource, literals);
        if (literals.Count != RegexSourceLines.Length)
        {
            throw new InvalidDataException(
                $"Expected {RegexSourceLines.Length} regular-expression literals, parsed {literals.Count}.");
        }

        (string ModeName, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            checker.GlobalRegExpType = checker.BooleanType!;
            for (int index = 0; index < literals.Count; index++)
            {
                RegularExpressionLiteral literal = literals[index];
                Type first = checker.CheckExpression(literal);
                Type second = checker.CheckExpression(literal);
                lines.Add($"regex.valid.{modeName}.{index:D2}.first\t{DescribeType(first)}");
                lines.Add($"regex.valid.{modeName}.{index:D2}.firstIdentity\t" +
                          FormatBool(ReferenceEquals(first, checker.GlobalRegExpType)));
                lines.Add($"regex.valid.{modeName}.{index:D2}.second\t{DescribeType(second)}");
                lines.Add($"regex.valid.{modeName}.{index:D2}.secondIdentity\t" +
                          FormatBool(ReferenceEquals(second, checker.GlobalRegExpType)));
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            lines.Add($"regex.valid.{modeName}.diagnostics.count\t" +
                      diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                lines.Add($"regex.valid.{modeName}.diagnostics.{index:D2}\t" +
                          DescribeDiagnostic(diagnostics[index]));
            }

            lines.Add($"regex.valid.{modeName}.typeCount\t" +
                      checker.TypeCount.ToString(CultureInfo.InvariantCulture));
        }

        foreach (RegexDiagnosticCase item in RegexDiagnosticCases)
        {
            SourceFile sourceFile = Parser.ParseSourceFile(default, item.Source, ScriptKind.TS);
            var caseLiterals = new List<RegularExpressionLiteral>();
            CollectNodes(sourceFile, caseLiterals);
            if (caseLiterals.Count == 0)
            {
                throw new InvalidDataException(
                    $"Regex diagnostic case '{item.Name}' contained no regular-expression literal.");
            }

            string prefix = "regex.case." + item.Name;
            Checker checker = CreateChecker(strict: true);
            checker.LanguageVersion = item.Target;
            checker.GlobalRegExpType = checker.BooleanType!;
            for (int index = 0; index < caseLiterals.Count; index++)
            {
                RegularExpressionLiteral literal = caseLiterals[index];
                Type first = checker.CheckExpression(literal);
                Type second = checker.CheckExpression(literal);
                lines.Add($"{prefix}.literal.{index:D2}.first\t{DescribeType(first)}");
                lines.Add($"{prefix}.literal.{index:D2}.firstIdentity\t" +
                          FormatBool(ReferenceEquals(first, checker.GlobalRegExpType)));
                lines.Add($"{prefix}.literal.{index:D2}.secondIdentity\t" +
                          FormatBool(ReferenceEquals(second, checker.GlobalRegExpType)));
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            int parseCount = sourceFile.Diagnostics()?.Length ?? 0;
            bool expectParseDiagnostics = item.Name is "unterminated" or "parse-diagnostic-suppression";
            bool expectGrammarDiagnostics = !expectParseDiagnostics &&
                item.Name is not ("flag-d-es2022" or "flag-s-es2018" or "flag-v-es2024" or "pattern-modifier-es2025");
            if (expectParseDiagnostics != (parseCount > 0))
            {
                throw new InvalidDataException(
                    $"Regex diagnostic case '{item.Name}' produced {parseCount} parse diagnostic(s).");
            }

            if (expectParseDiagnostics)
            {
                if (diagnostics.Length != 0)
                {
                    throw new InvalidDataException(
                        $"Regex diagnostic case '{item.Name}' reported checker diagnostics despite parse diagnostics.");
                }
            }
            else if (expectGrammarDiagnostics != (diagnostics.Length > 0))
            {
                throw new InvalidDataException(
                    $"Regex diagnostic case '{item.Name}' produced {diagnostics.Length} checker diagnostic(s).");
            }

            if (item.Name == "pattern-unicode-suggestion" &&
                !diagnostics.Any(diagnostic => diagnostic.RelatedInformation() is { Length: > 0 }))
            {
                throw new InvalidDataException("Regex unicode-property case did not attach its spelling suggestion.");
            }

            if (item.Name == "utf8-offset" &&
                !diagnostics.Any(diagnostic =>
                    diagnostic.Code() == 1499 && diagnostic.Pos() == 14 && diagnostic.End() == 15))
            {
                throw new InvalidDataException("Regex UTF-8 diagnostic offset did not match byte position 14.");
            }

            if (item.Name == "pattern-and-flag-errors" && diagnostics.Length < 2)
            {
                throw new InvalidDataException(
                    $"Regex multi-error case produced only {diagnostics.Length} diagnostic(s).");
            }

            lines.Add($"{prefix}.parseCount\t" +
                      parseCount.ToString(CultureInfo.InvariantCulture));
            lines.Add($"{prefix}.diagnostics.count\t" +
                      diagnostics.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < diagnostics.Length; index++)
            {
                lines.Add($"{prefix}.diagnostics.{index:D2}\t{DescribeDiagnostic(diagnostics[index])}");
            }

            lines.Add($"{prefix}.typeCount\t" +
                      checker.TypeCount.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void CollectNodes<T>(Node node, List<T> result)
        where T : Node
    {
        if (node is T match)
        {
            result.Add(match);
        }

        node.ForEachChild(child =>
        {
            CollectNodes(child, result);
            return false;
        });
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

        Type symbolConstraint = checker.NewTypeParameter(null);
        symbolConstraint.AsTypeParameter().Constraint = checker.ESSymbolType!;
        Type stringConstraint = checker.NewTypeParameter(null);
        stringConstraint.AsTypeParameter().Constraint = checker.StringType!;
        lines.Add($"primitive.{modeName}.constraint.symbol.esSymbolLike\t" +
                  FormatBool(checker.MaybeTypeOfKindConsideringBaseConstraint(
                      symbolConstraint, TypeFlags.ESSymbolLike)));
        lines.Add($"primitive.{modeName}.constraint.symbol.stringLike\t" +
                  FormatBool(checker.MaybeTypeOfKindConsideringBaseConstraint(
                      symbolConstraint, TypeFlags.StringLike)));
        lines.Add($"primitive.{modeName}.constraint.string.esSymbolLike\t" +
                  FormatBool(checker.MaybeTypeOfKindConsideringBaseConstraint(
                      stringConstraint, TypeFlags.ESSymbolLike)));
        lines.Add($"primitive.{modeName}.constraint.string.stringLike\t" +
                  FormatBool(checker.MaybeTypeOfKindConsideringBaseConstraint(
                      stringConstraint, TypeFlags.StringLike)));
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

    private static void BuildUnknownLikeExpected(List<string> lines)
    {
        (string Name, Node TypeNode)[] corpusNodes = ParseUnknownLikeCorpus();
        (string Name, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateUnknownLikeChecker(strict);
            var factory = new NodeFactory();
            var arena = new SymbolExtraArena();

            Type emptyTypeLiteral = checker.EmptyTypeLiteralType!;
            Type typedEmptyUnresolved = MakeUnknownLikeObject(checker, factory, arena, "typedEmptyUnresolved", null);
            Type nonEmptyProperty = MakeUnknownLikeObject(
                checker, factory, arena, "nonEmptyProperty", checker.StringType!);
            Type nonEmptyPropertyResolved = MakeUnknownLikeObject(
                checker, factory, arena, "nonEmptyPropertyResolved", checker.StringType!);
            _ = checker.ResolveStructuredTypeMembers(nonEmptyPropertyResolved);
            Type nonEmptyPropertyClone = MakeUnknownLikeObject(
                checker, factory, arena, "nonEmptyPropertyClone", checker.StringType!);
            _ = checker.ResolveStructuredTypeMembers(nonEmptyPropertyClone);
            Type nonEmptyNumberProperty = MakeUnknownLikeObject(
                checker, factory, arena, "nonEmptyNumberProperty", checker.NumberType!);
            _ = checker.ResolveStructuredTypeMembers(nonEmptyNumberProperty);
            Type emptyAnonymous = checker.NewAnonymousType(null, null, null, null, null);
            Type lazyAnonymous = checker.NewObjectType(ObjectFlags.Anonymous, null);
            Type nonTypeLiteralEmpty = checker.NewAnonymousType(
                checker.NewSymbolEx(SymbolFlags.None, "nonTypeLiteral", CheckFlags.None), null, null, null, null);
            Signature callSignature = checker.NewSignature(
                SignatureFlags.None,
                null,
                null,
                null,
                [],
                checker.VoidType!,
                null,
                0);
            Type callSignatureOnly = checker.NewAnonymousType(null, null, [callSignature], null, null);
            IndexInfo indexInfo = IndexInfo.NewIndexInfo(
                checker.StringType!, checker.NumberType!, isReadonly: false, declaration: null);
            Type indexSignatureOnly = checker.NewAnonymousType(null, null, null, null, [indexInfo]);
            Type anyFunction = checker.AnyFunctionType!;
            Type cacheObject = MakeUnknownLikeObject(
                checker, factory, arena, "cacheObject", checker.StringType!);
            Type stringOrNumber = checker.GetUnionType([checker.StringType!, checker.NumberType!]);

            Type rawUnknownLike = checker.NewUnionType(
                ObjectFlags.None,
                [checker.UndefinedType!, checker.NullType!, emptyAnonymous]);
            Type rawWrongOrder = checker.NewUnionType(
                ObjectFlags.None,
                [checker.NullType!, checker.UndefinedType!, emptyAnonymous]);
            Type rawMissingNull = checker.NewUnionType(
                ObjectFlags.None,
                [checker.UndefinedType!, checker.StringType!, emptyAnonymous]);
            Type rawObjectFirst = checker.NewUnionType(
                ObjectFlags.None,
                [emptyAnonymous, checker.UndefinedType!, checker.NullType!]);

            Type unknownLike = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, emptyAnonymous]);
            Type unknownLikeReordered = checker.GetUnionType(
                [emptyAnonymous, checker.NullType!, checker.UndefinedType!]);
            Type unknownLikeExtra = checker.GetUnionType([
                checker.UndefinedType!,
                checker.NullType!,
                checker.StringType!,
                emptyAnonymous,
            ]);
            Type unknownLikeTypedEmpty = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, typedEmptyUnresolved]);
            Type unknownLikeProperty = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, nonEmptyProperty]);
            Type unknownLikeResolvedProperty = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, nonEmptyPropertyResolved]);
            Type unknownLikeCallSignature = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, callSignatureOnly]);
            Type unknownLikeIndexSignature = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, indexSignatureOnly]);
            Type unknownLikeAnyFunction = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, anyFunction]);
            Type unknownLikeLazy = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, lazyAnonymous]);
            Type unknownLikeNonTypeLiteralEmpty = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, nonTypeLiteralEmpty]);
            Type cacheUnion = checker.GetUnionType(
                [checker.UndefinedType!, checker.NullType!, cacheObject]);

            Type[] corpusTypes = new Type[corpusNodes.Length];
            for (int index = 0; index < corpusNodes.Length; index++)
            {
                corpusTypes[index] = checker.GetTypeFromTypeNode(corpusNodes[index].TypeNode);
            }

            (string Name, Type Type)[] scene =
            [
                ("any", checker.AnyType!),
                ("unknown", checker.UnknownType!),
                ("undefined", checker.UndefinedType!),
                ("null", checker.NullType!),
                ("string", checker.StringType!),
                ("number", checker.NumberType!),
                ("boolean", checker.BooleanType!),
                ("emptyTypeLiteral", emptyTypeLiteral),
                ("typedEmptyUnresolved", typedEmptyUnresolved),
                ("nonEmptyProperty", nonEmptyProperty),
                ("nonEmptyPropertyResolved", nonEmptyPropertyResolved),
                ("nonEmptyPropertyClone", nonEmptyPropertyClone),
                ("nonEmptyNumberProperty", nonEmptyNumberProperty),
                ("emptyAnonymous", emptyAnonymous),
                ("lazyAnonymous", lazyAnonymous),
                ("nonTypeLiteralEmpty", nonTypeLiteralEmpty),
                ("callSignatureOnly", callSignatureOnly),
                ("indexSignatureOnly", indexSignatureOnly),
                ("anyFunction", anyFunction),
                ("cacheObject", cacheObject),
                ("stringOrNumber", stringOrNumber),
                ("rawUnknownLike", rawUnknownLike),
                ("rawWrongOrder", rawWrongOrder),
                ("rawMissingNull", rawMissingNull),
                ("rawObjectFirst", rawObjectFirst),
                ("unknownLike", unknownLike),
                ("unknownLikeReordered", unknownLikeReordered),
                ("unknownLikeExtra", unknownLikeExtra),
                ("unknownLikeTypedEmpty", unknownLikeTypedEmpty),
                ("unknownLikeProperty", unknownLikeProperty),
                ("unknownLikeResolvedProperty", unknownLikeResolvedProperty),
                ("unknownLikeCallSignature", unknownLikeCallSignature),
                ("unknownLikeIndexSignature", unknownLikeIndexSignature),
                ("unknownLikeAnyFunction", unknownLikeAnyFunction),
                ("unknownLikeLazy", unknownLikeLazy),
                ("unknownLikeNonTypeLiteralEmpty", unknownLikeNonTypeLiteralEmpty),
                ("cacheUnion", cacheUnion),
                ("corpus.empty", corpusTypes[0]),
                ("corpus.reordered", corpusTypes[1]),
                ("corpus.extra", corpusTypes[2]),
                ("corpus.duplicate", corpusTypes[3]),
                ("corpus.nullable", corpusTypes[4]),
                ("corpus.missingNull", corpusTypes[5]),
                ("corpus.emptyTypeOnly", corpusTypes[6]),
            ];
            Dictionary<string, Type> sceneByName = scene.ToDictionary(
                entry => entry.Name,
                entry => entry.Type,
                StringComparer.Ordinal);

            foreach ((string name, Type type) in scene)
            {
                lines.Add($"unknownLike.{modeName}.type.{name}\t{DescribeType(type)}");
            }

            string[] emptyCandidates =
            [
                "emptyTypeLiteral",
                "typedEmptyUnresolved",
                "nonEmptyProperty",
                "nonEmptyPropertyResolved",
                "nonEmptyPropertyClone",
                "nonEmptyNumberProperty",
                "emptyAnonymous",
                "lazyAnonymous",
                "nonTypeLiteralEmpty",
                "callSignatureOnly",
                "indexSignatureOnly",
                "cacheObject",
            ];
            foreach (string name in emptyCandidates)
            {
                lines.Add(
                    $"unknownLike.{modeName}.empty.{name}\t" +
                    FormatBool(checker.IsEmptyAnonymousObjectTypeForRelation(sceneByName[name])));
            }

            string[] nonUnionNames =
            [
                "any",
                "unknown",
                "undefined",
                "null",
                "string",
                "number",
                "boolean",
                "emptyTypeLiteral",
                "typedEmptyUnresolved",
                "nonEmptyProperty",
                "nonEmptyPropertyResolved",
                "nonEmptyPropertyClone",
                "nonEmptyNumberProperty",
                "emptyAnonymous",
                "lazyAnonymous",
                "nonTypeLiteralEmpty",
                "callSignatureOnly",
                "indexSignatureOnly",
                "anyFunction",
                "cacheObject",
                "stringOrNumber",
            ];
            foreach (string name in nonUnionNames)
            {
                Type type = sceneByName[name];
                lines.Add(
                    $"unknownLike.{modeName}.nonunion.{name}.result\t" +
                    FormatBool(checker.IsUnknownLikeUnionType(type)));
                lines.Add(
                    $"unknownLike.{modeName}.nonunion.{name}.flags\t" +
                    ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
            }

            for (int index = 0; index < corpusNodes.Length; index++)
            {
                Type type = corpusTypes[index];
                string name = corpusNodes[index].Name;
                lines.Add(
                    $"unknownLike.{modeName}.corpus.{name}.result\t" +
                    FormatBool(checker.IsUnknownLikeUnionType(type)));
                lines.Add(
                    $"unknownLike.{modeName}.corpus.{name}.flags\t" +
                    ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
            }

            lines.Add(
                $"unknownLike.{modeName}.corpus.reorderedSameAsEmpty\t" +
                FormatBool(ReferenceEquals(corpusTypes[0], corpusTypes[1])));
            lines.Add(
                $"unknownLike.{modeName}.corpus.duplicateSameAsEmpty\t" +
                FormatBool(ReferenceEquals(corpusTypes[0], corpusTypes[3])));

            string[] unionNames =
            [
                "rawUnknownLike",
                "rawWrongOrder",
                "rawMissingNull",
                "rawObjectFirst",
                "unknownLike",
                "unknownLikeReordered",
                "unknownLikeExtra",
                "unknownLikeTypedEmpty",
                "unknownLikeProperty",
                "unknownLikeResolvedProperty",
                "unknownLikeCallSignature",
                "unknownLikeIndexSignature",
                "unknownLikeAnyFunction",
                "unknownLikeLazy",
                "unknownLikeNonTypeLiteralEmpty",
                "cacheUnion",
            ];
            foreach (string name in unionNames)
            {
                Type type = sceneByName[name];
                string prefix = $"unknownLike.{modeName}.union.{name}";
                lines.Add($"{prefix}.first\t{FormatBool(checker.IsUnknownLikeUnionType(type))}");
                lines.Add($"{prefix}.firstFlags\t{((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture)}");
                uint beforeSecond = checker.TypeCount;
                lines.Add($"{prefix}.second\t{FormatBool(checker.IsUnknownLikeUnionType(type))}");
                lines.Add($"{prefix}.secondFlags\t{((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"{prefix}.secondTypeDelta\t{(checker.TypeCount - beforeSecond).ToString(CultureInfo.InvariantCulture)}");
            }

            if (strict)
            {
                (string Name, Type Type)[] assignSources =
                [
                    ("any", checker.AnyType!),
                    ("unknown", checker.UnknownType!),
                    ("undefined", checker.UndefinedType!),
                    ("null", checker.NullType!),
                    ("string", checker.StringType!),
                    ("number", checker.NumberType!),
                    ("boolean", checker.BooleanType!),
                    ("emptyTypeLiteral", emptyTypeLiteral),
                    ("emptyAnonymous", emptyAnonymous),
                    ("typedEmptyUnresolved", typedEmptyUnresolved),
                    ("nonEmptyProperty", nonEmptyProperty),
                    ("callSignatureOnly", callSignatureOnly),
                    ("indexSignatureOnly", indexSignatureOnly),
                    ("anyFunction", anyFunction),
                    ("lazyAnonymous", lazyAnonymous),
                    ("stringOrNumber", stringOrNumber),
                ];
                (string Name, Type Type)[] assignTargets =
                [
                    ("unknownLike", unknownLike),
                    ("unknownLikeExtra", unknownLikeExtra),
                    ("unknownLikeTypedEmpty", unknownLikeTypedEmpty),
                    ("unknownLikeNonTypeLiteralEmpty", unknownLikeNonTypeLiteralEmpty),
                    ("corpus.empty", corpusTypes[0]),
                    ("corpus.extra", corpusTypes[2]),
                ];
                foreach ((string targetName, Type target) in assignTargets)
                {
                    foreach ((string sourceName, Type source) in assignSources)
                    {
                        lines.Add(
                            $"unknownLike.strict.assign.{targetName}.{sourceName}\t" +
                            FormatBool(checker.IsTypeAssignableTo(source, target)));
                    }
                }

                string[] objectNames =
                [
                    "emptyTypeLiteral",
                    "emptyAnonymous",
                    "typedEmptyUnresolved",
                    "nonEmptyProperty",
                    "nonEmptyPropertyResolved",
                    "nonEmptyPropertyClone",
                    "nonEmptyNumberProperty",
                ];
                foreach (string sourceName in objectNames)
                {
                    foreach (string targetName in objectNames)
                    {
                        lines.Add(
                            $"unknownLike.strict.object.{sourceName}.{targetName}\t" +
                            FormatBool(checker.IsTypeAssignableTo(
                                sceneByName[sourceName],
                                sceneByName[targetName])));
                    }
                }
            }

            Symbol typedEmptySymbol = typedEmptyUnresolved.SymbolValue!;
            Symbol lateProperty = checker.NewSymbolEx(SymbolFlags.Property, "late", CheckFlags.None);
            SymbolTable typedEmptyMembers = typedEmptySymbol.Members()
                ?? throw new InvalidDataException("Typed empty symbol has no member table.");
            typedEmptyMembers.Set("late", lateProperty);
            lines.Add(
                $"unknownLike.{modeName}.cache.typedEmptyMembers\t" +
                typedEmptyMembers.Len().ToString(CultureInfo.InvariantCulture));
            lines.Add(
                $"unknownLike.{modeName}.cache.typedEmptyResult\t" +
                FormatBool(checker.IsUnknownLikeUnionType(unknownLikeTypedEmpty)));
            lines.Add(
                $"unknownLike.{modeName}.cache.typedEmptyFlags\t" +
                ((uint)unknownLikeTypedEmpty.ObjectFlags()).ToString(CultureInfo.InvariantCulture));

            _ = checker.ResolveStructuredTypeMembers(nonEmptyProperty);
            lines.Add(
                $"unknownLike.{modeName}.cache.propertyResult\t" +
                FormatBool(checker.IsUnknownLikeUnionType(unknownLikeProperty)));
            lines.Add(
                $"unknownLike.{modeName}.cache.propertyFlags\t" +
                ((uint)unknownLikeProperty.ObjectFlags()).ToString(CultureInfo.InvariantCulture));

            Symbol cacheSymbol = cacheObject.SymbolValue!;
            SymbolTable cacheMembers = cacheSymbol.Members()
                ?? throw new InvalidDataException("Cached object symbol has no member table.");
            cacheMembers.Delete("x");
            lines.Add(
                $"unknownLike.{modeName}.cache.cacheMembers\t" +
                cacheMembers.Len().ToString(CultureInfo.InvariantCulture));
            lines.Add(
                $"unknownLike.{modeName}.cache.cacheResult\t" +
                FormatBool(checker.IsUnknownLikeUnionType(cacheUnion)));
            lines.Add(
                $"unknownLike.{modeName}.cache.cacheFlags\t" +
                ((uint)cacheUnion.ObjectFlags()).ToString(CultureInfo.InvariantCulture));

            lines.Add(
                $"unknownLike.{modeName}.typeCount\t" +
                checker.TypeCount.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static Checker CreateUnknownLikeChecker(bool strict)
    {
        Checker checker = CreateChecker(strict);
        _ = checker.EnsureEmptyTypeLiteralType();
        checker.GlobalObjectType = checker.AnyType!;
        checker.GlobalStringType = checker.AnyType!;
        checker.GlobalNumberType = checker.AnyType!;
        checker.GlobalBigIntType = checker.AnyType!;
        checker.GlobalBooleanType = checker.AnyType!;
        checker.GlobalESSymbolType = checker.AnyType!;
        checker.EmptyObjectType = checker.AnyType!;
        Type anyFunction = checker.NewAnonymousType(null, null, null, null, null);
        anyFunction.ObjectFlagsValue |= ObjectFlags.NonInferrableType;
        checker.AnyFunctionType = anyFunction;
        return checker;
    }

    private static Type MakeUnknownLikeObject(
        Checker checker,
        NodeFactory factory,
        SymbolExtraArena arena,
        string name,
        Type? propertyType)
    {
        Symbol container = Symbol.NewSymbol();
        container.SetFlags(SymbolFlags.TypeLiteral);
        container.SetName("unknownLike:" + name);
        SymbolTable members = SymbolTable.NewSymbolTable();
        var declarations = new List<Node>(propertyType is null ? 0 : 1);
        if (propertyType is not null)
        {
            Node declaration = factory.NewPropertySignatureDeclaration(
                null,
                factory.NewIdentifier("x"),
                null,
                null,
                null);
            declarations.Add(declaration);
            Symbol property = Symbol.NewSymbol();
            property.SetFlags(SymbolFlags.Property);
            property.SetName("x");
            property.SetDeclarations([declaration]);
            property.SetValueDeclaration(declaration);
            checker.ValueSymbolLinks.Get(property).ResolvedType = propertyType;
            members.Set("x", property);
        }

        Node[] declarationArray = declarations.ToArray();
        Node typeLiteral = factory.NewTypeLiteralNode(factory.NewNodeList(declarationArray));
        for (int index = 0; index < declarationArray.Length; index++)
        {
            declarationArray[index].Parent = typeLiteral;
        }

        container.SetMembers(members, arena);
        container.SetDeclarations([typeLiteral]);
        container.SetValueDeclaration(typeLiteral);
        return checker.NewObjectType(ObjectFlags.Anonymous, container);
    }

    private static (string Name, Node TypeNode)[] ParseUnknownLikeCorpus()
    {
        string[] names =
        [
            "empty",
            "reordered",
            "extra",
            "duplicate",
            "nullable",
            "missingNull",
            "emptyTypeOnly",
        ];
        SourceFile sourceFile = Parser.ParseSourceFile(default, UnknownLikeSource, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidDataException(
                $"Unknown-like corpus produced {parseDiagnostics.Length} unexpected parser diagnostic(s).");
        }

        Node[] statements = sourceFile.Statements?.Nodes
            ?? throw new InvalidDataException("Parsed unknown-like corpus has no statement list.");
        if (statements.Length != names.Length)
        {
            throw new InvalidDataException(
                $"Expected {names.Length} unknown-like statements, parsed {statements.Length}.");
        }

        var result = new (string Name, Node TypeNode)[names.Length];
        for (int index = 0; index < names.Length; index++)
        {
            VariableStatement statement = statements[index] as VariableStatement
                ?? throw new InvalidDataException("Expected an unknown-like variable statement.");
            VariableDeclarationList declarationList = statement.DeclarationList as VariableDeclarationList
                ?? throw new InvalidDataException("Unknown-like variable statement has no declaration list.");
            Node[] declarations = declarationList.Declarations?.Nodes
                ?? throw new InvalidDataException("Unknown-like declaration list is empty.");
            if (declarations.Length != 1 || declarations[0] is not VariableDeclaration declaration)
            {
                throw new InvalidDataException("Expected one unknown-like variable declaration.");
            }

            Node typeNode = declaration.Type
                ?? throw new InvalidDataException("Unknown-like declaration has no type annotation.");
            result[index] = (names[index], typeNode);
        }

        return result;
    }

    private static string DescribeType(Type type)
    {
        string shape = type.Kind() switch
        {
            TypeKind.Intrinsic => "intrinsic:" + type.AsIntrinsicType().IntrinsicName(),
            TypeKind.Literal => DescribeLiteral(type),
            TypeKind.Object => "object",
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
                    templateContextSource = TemplateContextSource,
                    templateEntitySource = TemplateEntitySource,
                    regexSource = RegexSource,
                    regexDiagnosticCases = Array.ConvertAll(
                        RegexDiagnosticCases,
                        item => new
                        {
                            name = item.Name,
                            source = item.Source,
                            target = (int)item.Target,
                        }),
                    boundarySource = BoundarySource,
                    unknownLikeSource = UnknownLikeSource,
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
            Source                 string                       `json:"source"`
            ContextSource          string                       `json:"contextSource"`
            DiagnosticSource       string                       `json:"diagnosticSource"`
            TemplateContextSource  string                       `json:"templateContextSource"`
            TemplateEntitySource   string                       `json:"templateEntitySource"`
            RegexSource            string                       `json:"regexSource"`
            RegexDiagnosticCases   []checker.RegexDiagnosticCase `json:"regexDiagnosticCases"`
            BoundarySource         string                       `json:"boundarySource"`
            UnknownLikeSource      string                       `json:"unknownLikeSource"`
        }

        func main() {
            var input request
            if err := json.NewDecoder(os.Stdin).Decode(&input); err != nil {
                fmt.Fprintln(os.Stderr, "decode request:", err)
                os.Exit(2)
            }
            lines, err := checker.RunLiteralTypesOracle(
                input.Source,
                input.ContextSource,
                input.DiagnosticSource,
                input.TemplateContextSource,
                input.TemplateEntitySource,
                input.RegexSource,
                input.RegexDiagnosticCases,
                input.BoundarySource,
                input.UnknownLikeSource,
            )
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
