// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the TypeScriptCS checker flow slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Parser;
using Type = TypeScriptCS.Checker.Type;

namespace CheckFlowVerifier;

internal static class Program
{
    private sealed record CaseSpec(
        string Name,
        bool Strict,
        string Source,
        bool NoImplicitAny = false,
        string Mode = "flow",
        string? ExpectedShape = null);

    private static readonly CaseSpec[] Cases =
    [
        new("assign_literal_number", true,
            "let x: string | number = \"initial\"; x = 1; x;"),
        new("assign_literal_string", true,
            "let x: string | number = 1; x = \"value\"; x;"),
        new("assign_outside_union_keeps_declared", true,
            "let x: string | number = \"initial\"; x = true; x;"),
        new("assign_nonunion_keeps_declared", true,
            "let x: string = \"a\"; x = \"b\"; x;"),
        new("assign_string_literal_union", true,
            "let x: \"a\" | \"b\" = \"a\"; x = \"b\"; x;"),
        new("assign_boolean_literal_union", true,
            "let x: true | false = true; x = false; x;"),
        new("assign_sequential_reassignment", true,
            "let x: string | number = \"a\"; x = 1; x = \"b\"; x;"),
        new("assign_skips_unrelated_variable", true,
            "let x: string | number = \"a\"; let y: string | number = 2; x = 1; x;"),
        new("declaration_initializer_union", true,
            "let x: string | number = \"a\"; x;"),
        new("declaration_initializer_literal", true,
            "let x: \"a\" | \"b\" = \"a\"; x;"),
        new("alias_const_typeof_true", true,
            "declare const x: string | number; const isString = typeof x === \"string\"; if (isString) { x; }",
            ExpectedShape: "intrinsic:string"),
        new("alias_const_typeof_false", true,
            "declare const x: string | number; const isString = typeof x === \"string\"; if (isString) { 0; } else { x; }",
            ExpectedShape: "intrinsic:number"),
        new("alias_const_null_not_equal", true,
            "declare const x: string | null; const present = x !== null; if (present) { x; }",
            ExpectedShape: "intrinsic:string"),
        new("alias_const_truthy_initializer", true,
            "declare const x: string | null | undefined; const present = x; if (present) { x; }",
            ExpectedShape: "intrinsic:string"),
        new("alias_const_equal_literal", true,
            "declare const x: \"a\" | \"b\"; const isA = x === \"a\"; if (isA) { x; }",
            ExpectedShape: "string:61:"),
        new("alias_const_negated_true", true,
            "declare const x: string | number; const isString = typeof x === \"string\"; if (!isString) { x; }",
            ExpectedShape: "intrinsic:number"),
        new("alias_const_negated_else", true,
            "declare const x: string | number; const isString = typeof x === \"string\"; if (!isString) { 0; } else { x; }",
            ExpectedShape: "intrinsic:string"),
        new("alias_const_chain_five", true,
            "declare const x: string | number; const c1 = typeof x === \"string\"; const c2 = c1; " +
            "const c3 = c2; const c4 = c3; const c5 = c4; if (c5) { x; }",
            ExpectedShape: "intrinsic:string"),
        new("alias_const_chain_six_stops", true,
            "declare const x: string | number; const c1 = typeof x === \"string\"; const c2 = c1; " +
            "const c3 = c2; const c4 = c3; const c5 = c4; const c6 = c5; if (c6) { x; }",
            ExpectedShape: "union:["),
        new("alias_const_annotated_no_inline", true,
            "declare const x: string | number; const isString: boolean = typeof x === \"string\"; if (isString) { x; }",
            ExpectedShape: "union:["),
        new("alias_let_condition_no_inline", true,
            "declare const x: string | number; let isString = typeof x === \"string\"; if (isString) { x; }",
            ExpectedShape: "union:["),
        new("alias_function_local_let_reference", true,
            "function f() { let x: string | number; const isString = typeof x === \"string\"; if (isString) { x; } }",
            ExpectedShape: "intrinsic:string"),
        new("alias_function_local_assigned_falls_back", true,
            "function f() { let x: string | number; if (false) { x = 1; } " +
            "const isString = typeof x === \"string\"; if (isString) { x; } }",
            ExpectedShape: "union:["),
        new("alias_parameter_nonassigned", true,
            "function f(x: string | number) { const isString = typeof x === \"string\"; if (isString) { x; } }",
            ExpectedShape: "intrinsic:string"),
        new("typeof_string_true", true,
            "let x: string | number; if (typeof x === \"string\") { x; }"),
        new("typeof_string_false", true,
            "let x: string | number; if (typeof x === \"string\") { 0; } else { x; }"),
        new("typeof_number_false", true,
            "let x: string | number; if (typeof x === \"number\") { 0; } else { x; }"),
        new("typeof_reversed_strict", true,
            "let x: string | number; if (\"string\" === typeof x) { x; }"),
        new("typeof_loose_not_equal_else", true,
            "let x: string | number; if (typeof x != \"string\") { 0; } else { x; }"),
        new("null_neq_true", true,
            "let x: string | null; if (x !== null) { x; }"),
        new("null_neq_false", true,
            "let x: string | null; if (x !== null) { 0; } else { x; }"),
        new("null_reversed_neq_true", true,
            "let x: string | null; if (null !== x) { x; }"),
        new("null_loose_neq_true", true,
            "let x: string | null; if (x != null) { x; }"),
        new("null_loose_eq_else", true,
            "let x: string | null; if (x == null) { 0; } else { x; }"),
        new("typeof_undefined_true", true,
            "let x: string | undefined; if (typeof x === \"undefined\") { x; }"),
        new("typeof_undefined_false", true,
            "let x: string | undefined; if (typeof x === \"undefined\") { 0; } else { x; }"),
        new("truthy_string", true,
            "let x: string | null | undefined; if (x) { x; }"),
        new("falsy_nullable", true,
            "let x: string | null | undefined; if (x) { 0; } else { x; }"),
        new("truthy_literal_union", true,
            "let x: \"a\" | \"b\" | \"\"; if (x) { x; }"),
        new("nonnull_parent_restores_declared", true,
            "let x: string | null; if (x === null) { x!; }"),
        new("if_else_merge_literals", true,
            "let x: \"a\" | \"b\" | \"c\"; if (typeof x === \"string\") { x = \"a\"; } else { x = \"b\"; } x;"),
        new("if_else_merge_same_number", true,
            "let x: string | number; if (typeof x === \"string\") { x = 1; } else { x = 2; } x;"),
        new("if_else_merge_declared_union", true,
            "let x: string | number; if (typeof x === \"string\") { x = \"b\"; } else { x = 1; } x;"),
        new("if_without_else_merge", true,
            "let x: string | number; if (typeof x === \"string\") { x = 1; } x;"),
        new("if_without_else_declared_fastpath", true,
            "let x: string | number; if (typeof x === \"string\") { 0; } x;"),
        new("logical_and_condition", true,
            "let x: string | number | undefined; if (x && typeof x === \"string\") { x; }"),
        new("logical_or_condition_true", true,
            "let x: string | number | boolean; if (typeof x === \"string\" || typeof x === \"number\") { x; }"),
        new("logical_or_condition_false", true,
            "let x: string | number | boolean; if (typeof x === \"string\" || typeof x === \"number\") { 0; } else { x; }"),
        new("nested_if_else", true,
            "let x: string | number | boolean; if (typeof x === \"string\") { 0; } else { if (typeof x === \"number\") { x; } }"),
        new("literal_equality_else", true,
            "let x: \"a\" | \"b\"; if (x === \"a\") { 0; } else { x; }"),
        new("compound_assignment_base_type", true,
            "let x: \"a\" | \"b\"; x += \"c\"; x;"),
        new("loop_while_typeof_fixed_point", true,
            "let x: string | number = \"a\"; while (typeof x === \"string\") { x = 1; } x;"),
        new("loop_while_assignment_merge", true,
            "let x: string | number = \"a\"; while (x) { x = 1; } x;"),
        new("loop_while_null_reassignment", true,
            "let x: string | null = \"a\"; while (x) { x = null; } x;"),
        new("loop_do_while_merge", true,
            "let x: string | number = \"a\"; do { x = 1; } while (x); x;"),
        new("loop_for_declaration_and_update", true,
            "let x: string | number = \"a\"; for (let i: number = 0; i < 2; i++) { x = 1; } x;"),
        new("loop_nested_same_reference", true,
            "let x: string | number = \"a\"; while (x) { while (x) { x = 1; } } x;"),
        new("loop_repeat_uses_cache", true,
            "let x: string | number = \"a\"; while (typeof x === \"string\") { x = 1; } x;",
            Mode: "flow-repeat"),
        new("loop_property_dotted_merge", true,
            "let x: { p: string | null } = { p: \"a\" }; while (x.p) { x.p = null; } x.p;",
            Mode: "flow-property"),
        new("loop_element_stable_mutable_key", true,
            "let x: { p: string | null } = { p: \"a\" }; let y: { p: string | null } = { p: null }; " +
            "let k: string = \"p\"; while (1 < 2) { x = y; } x[k];",
            Mode: "flow-element"),
        new("loop_element_const_entity_key", true,
            "let x: { p: string | null } = { p: \"a\" }; let y: { p: string | null } = { p: null }; " +
            "const k = \"p\"; while (1 < 2) { x = y; } x[k];",
            Mode: "flow-element"),
        new("loop_element_assigned_key_fallback", true,
            "let x: { p: string | null } = { p: \"a\" }; let y: { p: string | null } = { p: null }; " +
            "let k: string = \"p\"; k = \"q\"; while (1 < 2) { x = y; } x[k];",
            Mode: "flow-element"),
        new("loose_null_branch_keeps_declared", false,
            "let x: string | null; if (x !== null) { 0; } else { x; }"),
        new("auto_assign_number", true,
            "let x; x = 1; x;", NoImplicitAny: true),
        new("auto_assign_string", true,
            "let x; x = \"value\"; x;", NoImplicitAny: true),
        new("auto_assign_boolean", true,
            "let x; x = true; x;", NoImplicitAny: true),
        new("auto_reassign_after_null", true,
            "let x = null; x = \"a\"; x = 1; x;", NoImplicitAny: true),
        new("auto_assign_declared_union", true,
            "declare let source: string | number; let x; x = source; x;", NoImplicitAny: true),
        new("auto_if_without_else", true,
            "declare let cond: { flag: boolean }; let x; if (cond.flag) { x = \"a\"; } x;", NoImplicitAny: true),
        new("auto_if_else_union", true,
            "declare let cond: { flag: boolean }; let x; if (cond.flag) { x = \"a\"; } else { x = 1; } x;", NoImplicitAny: true),
        new("auto_array_empty_final", true,
            "let x = []; x;", NoImplicitAny: true),
        new("array_mutation_declared_non_auto", true,
            "let x: string | number; x[0] = \"a\"; x;"),
        new("auto_array_push_string", true,
            "let x = []; x.push(\"a\"); x;", NoImplicitAny: true),
        new("auto_array_push_union", true,
            "let x = []; x.push(\"a\"); x.push(1); x;", NoImplicitAny: true),
        new("auto_array_unshift_number", true,
            "let x = []; x.unshift(1); x;", NoImplicitAny: true),
        new("auto_array_numeric_element_assignment", true,
            "let x = []; x[0] = 1; x;", NoImplicitAny: true),
        new("auto_array_non_numeric_element_assignment", true,
            "let x = []; x[\"k\"] = 1; x;", NoImplicitAny: true),
        new("symbol.auto_uninitialized", true,
            "let x;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.auto_null", true,
            "let x = null;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.auto_parenthesized_null", true,
            "let x = (null);", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.no_implicit_any_false", true,
            "let x;", NoImplicitAny: false, Mode: "symbol"),
        new("symbol.infer_number", true,
            "let x = 1;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.infer_const_string", true,
            "const x = \"a\";", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.infer_boolean", true,
            "let x = true;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.forward_noncircular", true,
            "let first = 1;\nlet second = first;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.circular_inference", true,
            "let first = second;\nlet second = first;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.circular_const", true,
            "const first = second;\nconst second = first;", NoImplicitAny: true, Mode: "symbol"),
        new("symbol.circular_self", true,
            "let x = x;", NoImplicitAny: true, Mode: "symbol"),
        new("constraint_property", true,
            "function f(x: any) { x.length; }", Mode: "constraint", ExpectedShape: "union:["),
        new("constraint_call", true,
            "function f(x: any) { x(); }", Mode: "constraint", ExpectedShape: "union:["),
        new("constraint_contextual", true,
            "function f(x: any) { const y: string = x; }", Mode: "constraint", ExpectedShape: "union:["),
        new("constraint_plain", true,
            "function f(x: any) { x; }", Mode: "constraint", ExpectedShape: "other"),
        new("constraint_union_property", true,
            "function f(x: any) { x.length; }", Mode: "constraint-union", ExpectedShape: "union:["),
        new("constraint_inferential", true,
            "function f(x: any) { x.length; }", Mode: "constraint-inferential", ExpectedShape: "other"),
        new("constraint_noinfer_property", true,
            "function f(x: any) { x.length; }", Mode: "constraint-noinfer", ExpectedShape: "union:["),
        new("constraint_noinfer_plain", true,
            "function f(x: any) { x; }", Mode: "constraint-noinfer", ExpectedShape: "other"),
        new("constraint_noinfer_inferential", true,
            "function f(x: any) { x.length; }", Mode: "constraint-noinfer-inferential", ExpectedShape: "other"),
        new("constraint_noinfer_contextual", true,
            "function f(x: any) { const y: string = x; }", Mode: "constraint-noinfer", ExpectedShape: "union:["),
        new("valid-keyof-constraint", true,
            "function f<T, K extends keyof T>(obj: T, key: K) { obj[key]; }", Mode: "constraint-keyof", ExpectedShape: "union:["),
        new("invalid-keyof-constraint", true,
            "function f<T extends string | undefined, K extends keyof T>(obj: T, key: K) { obj[key]; }",
            Mode: "constraint-keyof", ExpectedShape: "union:["),
        new("constraint_literal_index", true,
            "function f(obj: any) { obj[\"a\"]; }", Mode: "constraint-literal-index", ExpectedShape: "union:["),
        new("constraint_check_narrow", true,
            "function f(x: any) { if (typeof x === \"string\") { x.length; } }",
            Mode: "constraint-check", ExpectedShape: "intrinsic:string"),
        new("constraint_check_noinfer_narrow", true,
            "function f(x: any) { if (typeof x === \"string\") { x.length; } }",
            Mode: "constraint-check-noinfer", ExpectedShape: "intrinsic:string"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitFailures = VerifyUnsupportedFailures();

            Console.WriteLine(
                $"PASS checkflow: {expected.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                "cover simple assignment/declaration narrowing, typeof/null/truthiness branches, logical conditions, " +
                "compound assignment, if/else branch merging, loop-label fixed-point convergence, loop cache " +
                "reuse/keying, array-mutation evolution, noImplicitAny auto typing, and circular inference diagnostics over real Binder " +
                "flow nodes, plus generic/NoInfer constraint substitution and keyof-constrained index preservation; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported branches failed explicitly.");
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

    private static List<string> BuildExpected()
    {
        var lines = new List<string>(Cases.Length);
        foreach (CaseSpec item in Cases)
        {
            string value = EvaluateCase(item);
            if (item.ExpectedShape is not null)
            {
                string shape = ExtractShape(value);
                if (!shape.StartsWith(item.ExpectedShape, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"C# case '{item.Name}' produced shape '{shape}', expected prefix '{item.ExpectedShape}'.");
                }
            }

            lines.Add(item.Name + "\t" + value);
        }

        return lines;
    }

    private static string ExtractShape(string description)
    {
        const string marker = ";shape=";
        int index = description.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidDataException("Type description has no shape field: " + description);
        }

        return description[(index + marker.Length)..];
    }

    private static string EvaluateCase(CaseSpec item)
    {
        if (item.Mode == "symbol")
        {
            return EvaluateSymbolCase(item);
        }

        if (item.Mode is "flow-property" or "flow-element")
        {
            return EvaluateAccessCase(item);
        }

        if (item.Mode.StartsWith("constraint", StringComparison.Ordinal))
        {
            return EvaluateConstraintCase(item);
        }

        if (item.Mode is not ("flow" or "flow-repeat"))
        {
            throw new InvalidOperationException("Unknown checkflow case mode: " + item.Mode);
        }

        try
        {
            (Checker checker, Node reference, Type declaredType, Type initialType) =
                BindCase(item.Source, item.Strict, item.NoImplicitAny);
            Type result = checker.GetFlowTypeOfReferenceEx(
                reference,
                declaredType,
                initialType,
                flowContainer: null,
                flowNode: null);
            if (item.Mode == "flow-repeat")
            {
                Type repeated = checker.GetFlowTypeOfReferenceEx(
                    reference,
                    declaredType,
                    initialType,
                    flowContainer: null,
                    flowNode: null);
                return DescribeType(result) + "|" + DescribeType(repeated);
            }

            return DescribeType(result);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"C# case '{item.Name}': {exception.Message}", exception);
        }
    }

    private static string EvaluateAccessCase(CaseSpec item)
    {
        try
        {
            (SourceFile file, Checker checker, List<Symbol> _) =
                BindDeclarations(item.Source, item.Strict, item.NoImplicitAny);
            Node lastStatement = file.Statements is { Nodes: { Length: > 0 } statements }
                ? statements[^1]
                : throw new InvalidDataException("Access fixture has no final expression statement: " + item.Source);
            if (lastStatement.Kind != Kind.ExpressionStatement)
            {
                throw new InvalidDataException("Access fixture has no trailing expression statement: " + item.Source);
            }

            Node reference = NodeAccessors.Expression(lastStatement)
                ?? throw new InvalidDataException("Trailing expression statement has no expression: " + item.Source);
            string propertyName;
            if (item.Mode == "flow-property")
            {
                if (reference.Kind != Kind.PropertyAccessExpression)
                {
                    throw new InvalidDataException("Property fixture is missing a trailing property access: " + item.Source);
                }

                PropertyAccessExpression access = NodeCasts.AsPropertyAccessExpression(reference);
                propertyName = NodeAccessors.Text(
                    access.Name ?? throw new InvalidDataException("Property access has no name: " + item.Source));
            }
            else
            {
                if (reference.Kind != Kind.ElementAccessExpression)
                {
                    throw new InvalidDataException("Element fixture is missing a trailing element access: " + item.Source);
                }

                ElementAccessExpression access = NodeCasts.AsElementAccessExpression(reference);
                Node argument = access.ArgumentExpression
                    ?? throw new InvalidDataException("Element access has no argument: " + item.Source);
                if (Ast.IsStringOrNumericLiteralLike(argument))
                {
                    propertyName = NodeAccessors.Text(argument);
                }
                else if (argument.Kind == Kind.Identifier)
                {
                    propertyName = FindStringInitializer(file, NodeAccessors.Text(argument))
                        ?? throw new InvalidDataException(
                            "Element fixture key has no string initializer: " + item.Source);
                }
                else
                {
                    throw new InvalidDataException(
                        "Element fixture key is neither a literal nor an identifier: " + item.Source);
                }
            }

            Node baseExpression = NodeAccessors.Expression(reference)
                ?? throw new InvalidDataException("Trailing access has no base expression: " + item.Source);
            if (baseExpression.Kind != Kind.Identifier)
            {
                throw new InvalidDataException("Trailing access base must be x: " + item.Source);
            }

            string baseName = NodeAccessors.Text(baseExpression);
            Node declaration = FindVariableDeclaration(file, baseName)
                ?? throw new InvalidDataException("Trailing access base declaration not found: " + item.Source);
            Symbol symbol = NodeAccessors.DeclarationData(declaration)?.Symbol
                ?? throw new InvalidDataException("Trailing access base declaration has no symbol: " + item.Source);
            Type baseType = checker.TryGetTypeFromTypeNode(declaration)
                ?? checker.GetTypeOfSymbol(symbol);
            Type propertyType = checker.GetTypeOfPropertyOfType(baseType, propertyName)
                ?? throw new InvalidDataException(
                    $"Access property '{propertyName}' has no type: " + item.Source);
            Type result = checker.GetFlowTypeOfReferenceEx(
                reference,
                propertyType,
                propertyType,
                flowContainer: null,
                flowNode: null);
            return DescribeType(result);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"C# access case '{item.Name}': {exception.Message}", exception);
        }
    }

    private static string EvaluateConstraintCase(CaseSpec item)
    {
        try
        {
            (SourceFile file, Checker checker, List<Symbol> symbols) =
                BindDeclarations(item.Source, item.Strict, item.NoImplicitAny);
            Type nullableParameter = checker.NewTypeParameter(checker.NewSymbol(SymbolFlags.TypeParameter, "T"));
            nullableParameter.AsTypeParameter().Constraint = checker.GetUnionType(
                [checker.StringType!, checker.UndefinedType!]);
            Type nonNullableParameter = checker.NewTypeParameter(checker.NewSymbol(SymbolFlags.TypeParameter, "U"));
            nonNullableParameter.AsTypeParameter().Constraint = checker.StringType!;
            Type genericIndex = checker.NewTypeParameter(checker.NewSymbol(SymbolFlags.TypeParameter, "K"));

            bool isElement = item.Mode is "constraint-keyof" or "constraint-literal-index";
            string referenceName = isElement ? "obj" : "x";
            Node reference = FindLastValueReference(file, referenceName)
                ?? throw new InvalidDataException($"Constraint fixture has no reference '{referenceName}': {item.Source}");
            if (isElement && item.Mode == "constraint-keyof")
            {
                Symbol keySymbol = symbols.First(symbol => symbol.Name() == "key");
                checker.ValueSymbolLinks.Get(keySymbol).ResolvedType = genericIndex;
            }

            if (item.Mode is "constraint-check" or "constraint-check-noinfer")
            {
                Type symbolType = item.Mode == "constraint-check-noinfer"
                    ? checker.GetOrCreateSubstitutionType(
                        nullableParameter,
                        checker.UnknownType ?? throw new InvalidOperationException("UnknownType is not initialized."))
                    : nullableParameter;
                Symbol xSymbol = symbols.First(symbol => symbol.Name() == "x");
                checker.ValueSymbolLinks.Get(xSymbol).ResolvedType = symbolType;
                return DescribeType(checker.CheckExpression(reference));
            }

            Type type = item.Name switch
            {
                "constraint_union_property" =>
                    checker.GetUnionType([nullableParameter, checker.NumberType!]),
                "valid-keyof-constraint" or "constraint_literal_index" =>
                    checker.GetUnionType([nonNullableParameter, nullableParameter]),
                "invalid-keyof-constraint" => nullableParameter,
                "constraint_noinfer_property" or "constraint_noinfer_plain" or
                    "constraint_noinfer_inferential" or "constraint_noinfer_contextual" =>
                    checker.GetOrCreateSubstitutionType(
                        nullableParameter,
                        checker.UnknownType ?? throw new InvalidOperationException("UnknownType is not initialized.")),
                _ => nullableParameter,
            };
            CheckMode checkMode = item.Name is "constraint_inferential" or "constraint_noinfer_inferential"
                ? CheckMode.Inferential
                : CheckMode.Normal;
            Type narrowed = checker.GetNarrowableTypeForReferenceForFlow(type, reference, checkMode);
            Type flow = checker.GetFlowTypeOfReferenceEx(
                reference,
                narrowed,
                narrowed,
                flowContainer: null,
                flowNode: null);
            return DescribeType(narrowed) + "|" + DescribeType(flow);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"C# constraint case '{item.Name}': {exception.Message}", exception);
        }
    }

    private static Node? FindLastValueReference(Node root, string name)
    {
        Node? reference = null;
        void Visit(Node node)
        {
            if (node.Kind == Kind.Identifier && NodeAccessors.Text(node) == name)
            {
                bool isDeclarationName = node.Parent is not null &&
                    node.Parent.Kind is Kind.VariableDeclaration or Kind.Parameter &&
                    ReferenceEquals(NodeAccessors.Name(node.Parent), node);
                if (!isDeclarationName)
                {
                    reference = node;
                }
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(root);
        return reference;
    }

    private static Node? FindVariableDeclaration(Node root, string name)
    {
        Node? declaration = null;
        void Visit(Node node)
        {
            if (declaration is null &&
                node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } identifier &&
                NodeAccessors.Text(identifier) == name)
            {
                declaration = node;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(root);
        return declaration;
    }

    private static string? FindStringInitializer(Node root, string variableName)
    {
        Node? declaration = FindVariableDeclaration(root, variableName);
        Node? initializer = declaration is null ? null : NodeAccessors.Initializer(declaration);
        return initializer?.Kind == Kind.StringLiteral ? NodeAccessors.Text(initializer) : null;
    }

    private static string EvaluateSymbolCase(CaseSpec item)
    {
        try
        {
            (SourceFile file, Checker checker, List<Symbol> symbols) =
                BindDeclarations(item.Source, item.Strict, item.NoImplicitAny);
            var types = new string[symbols.Count];
            for (int index = 0; index < symbols.Count; index++)
            {
                types[index] = DescribeType(checker.GetTypeOfSymbol(symbols[index]));
            }

            TypeScriptCS.Ast.Diagnostic[] errors =
                checker.Diagnostics.GetDiagnosticsForFile(file) ?? [];
            TypeScriptCS.Ast.Diagnostic[] suggestions =
                checker.SuggestionDiagnostics.GetDiagnosticsForFile(file) ?? [];
            return string.Join(',', types) +
                ";errors=" + DescribeDiagnostics(errors) +
                ";suggestions=" + DescribeDiagnostics(suggestions);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"C# symbol case '{item.Name}': {exception.Message}", exception);
        }
    }

    private static (Checker Checker, Node Reference, Type DeclaredType, Type InitialType) BindCase(
        string source,
        bool strict,
        bool noImplicitAny = false)
    {
        (SourceFile file, Checker checker, List<Symbol> _) =
            BindDeclarations(source, strict, noImplicitAny);

        Node? declaration = null;
        Node? reference = null;
        void VisitReference(Node node)
        {
            if (node.Kind is Kind.VariableDeclaration or Kind.Parameter &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } name &&
                NodeAccessors.Text(name) == "x" &&
                declaration is null)
            {
                declaration = node;
            }

            if (node.Kind == Kind.Identifier && NodeAccessors.Text(node) == "x")
            {
                reference = node;
            }

            node.ForEachChild(child =>
            {
                VisitReference(child);
                return false;
            });
        }

        VisitReference(file);
        if (declaration is null || reference is null)
        {
            throw new InvalidDataException("Fixture is missing its x declaration or reference: " + source);
        }

        bool isTrailingReference = reference.Parent is not null &&
            (reference.Parent.Kind == Kind.ExpressionStatement ||
             (reference.Parent.Kind == Kind.NonNullExpression &&
              reference.Parent.Parent?.Kind == Kind.ExpressionStatement));
        if (!isTrailingReference)
        {
            throw new InvalidDataException("Fixture is missing its trailing x reference: " + source);
        }

        Symbol symbol = NodeAccessors.DeclarationData(declaration)?.Symbol
            ?? throw new InvalidDataException("Bound x declaration has no symbol: " + source);
        Type declaredType = checker.TryGetTypeFromTypeNode(declaration)
            ?? checker.GetTypeOfSymbol(symbol);
        Type initialType = ReferenceEquals(declaredType, checker.AutoType) ||
            ReferenceEquals(declaredType, checker.AutoArrayType)
            ? checker.UndefinedType
                ?? throw new InvalidOperationException("UndefinedType is not initialized.")
            : declaredType;
        return (checker, reference, declaredType, initialType);
    }

    private static (SourceFile File, Checker Checker, List<Symbol> Symbols) BindDeclarations(
        string source,
        bool strict,
        bool noImplicitAny)
    {
        SourceFile file = Parser.ParseSourceFile(default, source, ScriptKind.TS);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Fixture produced {diagnostics.Length.ToString(CultureInfo.InvariantCulture)} parse diagnostic(s): {source}");
        }

        Binder.BindSourceFile(file);
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = noImplicitAny,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        InitializeStandaloneArrayTypes(checker);

        var declarations = new List<Symbol>();
        var symbolsByName = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        void Visit(Node node)
        {
            if (node.Kind is Kind.VariableDeclaration or Kind.Parameter &&
                NodeAccessors.Name(node) is { Kind: Kind.Identifier } name &&
                NodeAccessors.DeclarationData(node)?.Symbol is { } symbol)
            {
                declarations.Add(symbol);
                symbolsByName.TryAdd(NodeAccessors.Text(name), symbol);
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(file);
        void WireIdentifiers(Node node)
        {
            if (node.Kind == Kind.Identifier &&
                symbolsByName.TryGetValue(NodeAccessors.Text(node), out Symbol? symbol))
            {
                checker.SymbolNodeLinks.Get(node).ResolvedSymbol = symbol;
            }

            node.ForEachChild(child =>
            {
                WireIdentifiers(child);
                return false;
            });
        }

        WireIdentifiers(file);
        return (file, checker, declarations);
    }

    private static void InitializeStandaloneArrayTypes(Checker checker)
    {
        checker.GlobalArrayType ??= checker.NewObjectType(
            ObjectFlags.Interface,
            checker.NewSymbol(SymbolFlags.Interface, "Array"));
        checker.AutoArrayType ??= checker.CreateArrayType(
            checker.AutoType ?? throw new InvalidOperationException("AutoType is not initialized."));
        checker.AnyArrayType ??= checker.CreateArrayType(
            checker.AnyType ?? throw new InvalidOperationException("AnyType is not initialized."));
    }

    private static string DescribeDiagnostics(TypeScriptCS.Ast.Diagnostic[] diagnostics)
    {
        var parts = new string[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            TypeScriptCS.Ast.Diagnostic diagnostic = diagnostics[index];
            string messageHex = Convert.ToHexString(Encoding.UTF8.GetBytes(diagnostic.ToString()));
            parts[index] = FormattableString.Invariant(
                $"{diagnostic.Code()}:{(int)diagnostic.Category()}:{diagnostic.Pos()}:{diagnostic.End()}:{messageHex}");
        }

        return string.Join(',', parts);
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
            $"kind={(int)type.Kind()};flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};shape={shape}");
    }

    private static string DescribeLiteral(Type type)
    {
        string fresh = FormatBool(Checker.IsFreshLiteralType(type));
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = Checker.GetStringLiteralValue(type);
            string hex = Convert.ToHexString(Encoding.UTF8.GetBytes(value));
            return $"string:{hex}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = Checker.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return $"number:{bits.ToString("X16", CultureInfo.InvariantCulture)}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = Checker.GetBigIntLiteralValue(type);
            return $"bigint:{FormatBool(value.Negative)}:{value.Base10Value}:fresh={fresh}";
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = Checker.GetBooleanLiteralValue(type);
            return $"boolean:{FormatBool(value)}:fresh={fresh}";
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

    private static int VerifyUnsupportedFailures()
    {
        (string Name, string Source)[] cases =
        [
            ("switch clause", "let x: string | number; switch (x) { case \"a\": x; }"),
            ("call condition", "let x: string | number; if (f(x)) { x; }"),
            ("property condition", "let x: string | number; if (x.flag) { x; }"),
        ];

        int failures = 0;
        foreach ((string name, string source) in cases)
        {
            (Checker checker, Node reference, Type declaredType, Type _) = BindCase(source, strict: true);
            try
            {
                _ = checker.GetFlowTypeOfReference(reference, declaredType);
            }
            catch (NotSupportedException)
            {
                failures++;
                continue;
            }

            throw new InvalidDataException($"Unsupported flow case '{name}' did not fail explicitly.");
        }

        return failures;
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
            if (File.Exists(Path.Combine(fullPath, "checker", "flow.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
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
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainPath))
        {
            throw new FileNotFoundException("Oracle hook, main source, or upstream go.sum was not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkflow-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            string goDirectory = Path.Combine(tempDirectory, "oracle");
            Directory.CreateDirectory(overlayDirectory);
            Directory.CreateDirectory(goDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainPath, Path.Combine(goDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkflow_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string request = JsonSerializer.Serialize(
                Cases,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "../overlay.json", "."],
                goDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                },
                request);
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
        "module github.com/microsoft/TypeScript/tsc/checkfloworacle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedText}\nGo: {actualText}");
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

    private static string FormatBool(bool value) => value ? "true" : "false";
}
