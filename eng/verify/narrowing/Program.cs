// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for type facts, typeof guards,
// truthiness/falsiness, equality/null checks, reference matching, and optional-chain helpers
// in the TypeScriptCS Checker/Narrowing slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Parser;
using AstHelpers = TypeScriptCS.Ast.Ast;
using Type = TypeScriptCS.Checker.Type;

namespace NarrowingVerifier;

internal static class Program
{
    private sealed record SourceFixture(string Key, string Source);

    private sealed record ParsedFixture(string Key, Node Root);

    private sealed record BoundFixture(string Key, Node Root, IReadOnlyDictionary<string, Node> References);

    private sealed record TypeSceneEntry(string Name, Type Type);

    private static readonly SourceFixture[] ConditionFixtures =
    [
        new("eqNull", "x === null"),
        new("neqNull", "x !== null"),
        new("looseEqNull", "x == null"),
        new("looseNeqNull", "x != null"),
        new("eqString", "x === \"x\""),
        new("neqString", "x !== \"x\""),
        new("looseEqZero", "x == 0"),
        new("looseNeqOne", "x != 1"),
        new("eqNumber", "x === 42"),
        new("eqZero", "x === 0"),
        new("eqBigInt", "x === 42n"),
        new("eqBigIntZero", "x === 0n"),
        new("eqTrue", "x === true"),
        new("eqFalse", "x === false"),
        new("typeofString", "typeof x === \"string\""),
        new("typeofNotString", "typeof x !== \"string\""),
        new("typeofNumber", "typeof x === \"number\""),
        new("literalTypeofString", "\"string\" === typeof x"),
        new("literalTypeofNotNumber", "\"number\" !== typeof x"),
        new("typeofBigint", "typeof x === \"bigint\""),
        new("typeofBoolean", "typeof x === \"boolean\""),
        new("typeofSymbol", "typeof x === \"symbol\""),
        new("typeofUndefined", "typeof x === \"undefined\""),
        new("typeofObject", "typeof x === \"object\""),
        new("typeofHostObject", "typeof x === \"wat\""),
        new("typeofFunction", "typeof x === \"function\""),
        new("truthy", "x"),
        new("not", "!x"),
        new("doubleNot", "!!x"),
        new("paren", "(x)"),
        new("nonNull", "x!"),
        new("notParen", "!(x)"),
        new("andSame", "x && x"),
        new("orSame", "x || x"),
        new("andOther", "x && y"),
        new("orOther", "x || y"),
        new("commaSame", "(0, x)"),
        new("assignTrue", "x = true"),
        new("orAssignFalse", "x ||= false"),
        new("andAssignTrue", "x &&= true"),
        new("nullishAssignZero", "x ??= 0"),
        new("typeofParen", "typeof (x) === \"string\""),
        new("booleanCompare", "(typeof x === \"string\") === true"),
    ];

    private static readonly SourceFixture[] ValueFixtures =
    [
        new("null", "null"),
        new("stringX", "\"x\""),
        new("emptyString", "\"\""),
        new("number42", "42"),
        new("zero", "0"),
        new("negativeOne", "-1"),
        new("bigint42", "42n"),
        new("bigintZero", "0n"),
        new("bigintNegativeOne", "-1n"),
        new("true", "true"),
        new("false", "false"),
    ];

    private static readonly SourceFixture[] LiteralFixtures =
    [
        new("string", "\"string\""),
        new("number", "\"number\""),
        new("bigint", "\"bigint\""),
        new("boolean", "\"boolean\""),
        new("symbol", "\"symbol\""),
        new("undefined", "\"undefined\""),
        new("object", "\"object\""),
        new("function", "\"function\""),
        new("hostObject", "\"wat\""),
    ];

    private static readonly SourceFixture[] AssertionFixtures =
    [
        new("false", "false"),
        new("truthy", "x"),
        new("and", "x && x"),
        new("or", "x || y"),
        new("paren", "(x)"),
    ];

    private static readonly SourceFixture[] ReferenceFixtures =
    [
        new("identifier", "obj"),
        new("parenthesized", "(obj)"),
        new("property", "obj.prop"),
        new("optional", "obj?.prop"),
        new("optionalNested", "obj?.prop?.deep"),
        new("optionalMixed", "obj.prop?.deep"),
        new("optionalCall", "obj?.prop()"),
        new("other", "other"),
    ];

    private static readonly (string Name, Kind Kind)[] EqualityOperators =
    [
        ("eqEq", Kind.EqualsEqualsToken),
        ("notEq", Kind.ExclamationEqualsToken),
        ("strictEq", Kind.EqualsEqualsEqualsToken),
        ("strictNotEq", Kind.ExclamationEqualsEqualsToken),
    ];

    private static readonly (string Name, TypeFacts Facts)[] AdjustedFactCases =
    [
        ("truthy", TypeFacts.Truthy),
        ("falsy", TypeFacts.Falsy),
        ("neUndefined", TypeFacts.NEUndefined),
        ("neNull", TypeFacts.NENull),
        ("neUndefinedOrNull", TypeFacts.NEUndefinedOrNull),
        ("eqUndefinedOrNull", TypeFacts.EQUndefinedOrNull),
        ("eqNull", TypeFacts.EQNull),
        ("eqUndefined", TypeFacts.EQUndefined),
        ("typeofEqString", TypeFacts.TypeofEQString),
        ("typeofNeString", TypeFacts.TypeofNEString),
        ("typeofEqObject", TypeFacts.TypeofEQObject),
        ("typeofNeObject", TypeFacts.TypeofNEObject),
        ("typeofEqHostObject", TypeFacts.TypeofEQHostObject),
        ("typeofEqFunction", TypeFacts.TypeofEQFunction),
    ];

    private static readonly HashSet<string> TruthinessConditionKeys =
    [
        "truthy",
        "not",
        "doubleNot",
        "paren",
        "nonNull",
        "notParen",
        "andSame",
        "orSame",
        "andOther",
        "orOther",
        "commaSame",
        "assignTrue",
        "orAssignFalse",
        "andAssignTrue",
        "nullishAssignZero",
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
                $"PASS narrowing: {expected.Count.ToString(CultureInfo.InvariantCulture)} differential observations " +
                "cover strict and loose type-fact adjustment, truthiness/falsiness, typeof guards, null and literal " +
                "equality, primitive/literal/union identity and allocation order, assertion narrowing, reference " +
                "matching, and optional-chain helpers; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unimplemented branches failed explicitly.");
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
        ParsedFixture[] parsedConditions = ParseFixtures(ConditionFixtures);
        ParsedFixture[] parsedValues = ParseFixtures(ValueFixtures);
        ParsedFixture[] parsedLiterals = ParseFixtures(LiteralFixtures);
        ParsedFixture[] parsedAssertions = ParseFixtures(AssertionFixtures);
        ParsedFixture[] parsedReferences = ParseFixtures(ReferenceFixtures);

        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => FormatBool(boolean),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        (string ModeName, bool Strict)[] modes = [("strict", true), ("loose", false)];
        foreach ((string modeName, bool strict) in modes)
        {
            Checker checker = CreateChecker(strict);
            TypeSceneEntry[] scene = BuildScene(checker);
            var symbols = new Dictionary<string, Symbol>(StringComparer.Ordinal);
            BoundFixture[] conditions = parsedConditions
                .Select(fixture => BindFixture(checker, fixture, symbols))
                .ToArray();
            BoundFixture[] assertions = parsedAssertions
                .Select(fixture => BindFixture(checker, fixture, symbols))
                .ToArray();
            BoundFixture[] references = parsedReferences
                .Select(fixture => BindFixture(checker, fixture, symbols))
                .ToArray();
            BoundFixture truthyCondition = conditions.Single(fixture => fixture.Key == "truthy");

            foreach (TypeSceneEntry entry in scene)
            {
                Emit($"scene.{modeName}.{entry.Name}", DescribeType(entry.Type));
            }

            foreach (TypeSceneEntry entry in scene)
            {
                foreach ((string factName, TypeFacts facts) in AdjustedFactCases)
                {
                    if (IsUnsupportedAdjusted(strict, entry.Name, factName))
                    {
                        continue;
                    }

                    Emit(
                        $"adjusted.{modeName}.{entry.Name}.{factName}",
                        DescribeType(checker.GetAdjustedTypeWithFacts(entry.Type, facts)));
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                foreach (bool assumeTrue in new[] { true, false })
                {
                    if (IsUnsupportedTruthiness(strict, entry.Name, assumeTrue))
                    {
                        continue;
                    }

                    Emit(
                        $"truthy.{modeName}.{entry.Name}.{FormatBool(assumeTrue)}",
                        DescribeType(checker.NarrowTypeByTruthiness(
                            truthyCondition.References["x"],
                            entry.Type,
                            truthyCondition.Root,
                            assumeTrue)));
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                foreach (ParsedFixture value in parsedValues)
                {
                    foreach ((string operatorName, Kind @operator) in EqualityOperators)
                    {
                        foreach (bool assumeTrue in new[] { true, false })
                        {
                            if (IsUnsupportedEquality(strict, entry.Name, value.Key))
                            {
                                continue;
                            }

                            Emit(
                                $"equality.{modeName}.{entry.Name}.{value.Key}.{operatorName}.{FormatBool(assumeTrue)}",
                                DescribeType(checker.NarrowTypeByEquality(
                                    entry.Type,
                                    @operator,
                                    value.Root,
                                    assumeTrue)));
                        }
                    }
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                foreach (ParsedFixture literal in parsedLiterals)
                {
                    foreach (bool assumeTrue in new[] { true, false })
                    {
                        if (IsUnsupportedLiteral(strict, entry.Name, literal.Key, assumeTrue))
                        {
                            continue;
                        }

                        Emit(
                            $"literal.{modeName}.{entry.Name}.{literal.Key}.{FormatBool(assumeTrue)}",
                            DescribeType(checker.NarrowTypeByLiteralExpression(
                                entry.Type,
                                literal.Root,
                                assumeTrue)));
                    }
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                foreach (BoundFixture condition in conditions)
                {
                    foreach (bool assumeTrue in new[] { true, false })
                    {
                        if (IsUnsupportedCondition(strict, entry.Name, condition.Key, assumeTrue))
                        {
                            continue;
                        }

                        Emit(
                            $"condition.{modeName}.{entry.Name}.{condition.Key}.{FormatBool(assumeTrue)}",
                            DescribeType(checker.NarrowType(
                                condition.References["x"],
                                entry.Type,
                                condition.Root,
                                assumeTrue)));
                    }
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                if (strict && entry.Name is "any" or "unknown")
                {
                    continue;
                }

                foreach (BoundFixture assertion in assertions)
                {
                    Node assertionReference = assertion.References.TryGetValue("x", out Node? boundReference)
                        ? boundReference
                        : truthyCondition.References["x"];
                    Emit(
                        $"assertion.{modeName}.{entry.Name}.{assertion.Key}",
                        DescribeType(checker.NarrowTypeByAssertion(
                            assertionReference,
                            entry.Type,
                            assertion.Root)));
                }
            }

            foreach (TypeSceneEntry entry in scene)
            {
                if (strict && entry.Name is "any" or "unknown")
                {
                    continue;
                }

                foreach (ParsedFixture value in parsedValues)
                {
                    foreach ((string operatorName, Kind @operator) in EqualityOperators)
                    {
                        foreach (bool assumeTrue in new[] { true, false })
                        {
                            Emit(
                                $"optional.{modeName}.{entry.Name}.{value.Key}.{operatorName}.{FormatBool(assumeTrue)}",
                                DescribeType(checker.NarrowTypeByOptionalChainContainment(
                                    entry.Type,
                                    @operator,
                                    value.Root,
                                    assumeTrue)));
                        }
                    }
                }
            }

            Node objReference = references.Single(fixture => fixture.Key == "identifier").References["obj"];
            Node otherReference = references.Single(fixture => fixture.Key == "other").References["other"];
            foreach (BoundFixture reference in references)
            {
                Emit(
                    $"reference.optional.{modeName}.{reference.Key}.obj",
                    checker.OptionalChainContainsReference(reference.Root, objReference));
                Emit(
                    $"reference.optional.{modeName}.{reference.Key}.other",
                    checker.OptionalChainContainsReference(reference.Root, otherReference));
                Emit(
                    $"reference.match.{modeName}.{reference.Key}.obj",
                    checker.IsMatchingReference(objReference, reference.Root));
                Emit(
                    $"reference.match.{modeName}.{reference.Key}.other",
                    checker.IsMatchingReference(otherReference, reference.Root));
            }

            Emit($"count.{modeName}", checker.TypeCount);
        }

        return lines;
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

    private static TypeSceneEntry[] BuildScene(Checker checker)
    {
        Type stringType = checker.StringType!;
        Type numberType = checker.NumberType!;
        Type bigIntType = checker.BigIntType!;
        Type booleanType = checker.BooleanType!;
        Type nullType = checker.NullType!;
        Type undefinedType = checker.UndefinedType!;
        Type helloType = checker.GetStringLiteralType("hello");
        Type worldType = checker.GetStringLiteralType("world");
        Type numberOne = checker.GetNumberLiteralType(new Number(1));
        Type bigIntOne = checker.GetBigIntLiteralType(
            PseudoBigInt.NewPseudoBigInt("1", negative: false));

        return
        [
            new("any", checker.AnyType!),
            new("unknown", checker.UnknownType!),
            new("undefined", undefinedType),
            new("null", nullType),
            new("string", stringType),
            new("number", numberType),
            new("bigint", bigIntType),
            new("boolean", booleanType),
            new("symbol", checker.ESSymbolType!),
            new("void", checker.VoidType!),
            new("never", checker.NeverType!),
            new("nonPrimitive", checker.NonPrimitiveType!),
            new("emptyString", checker.EmptyStringType!),
            new("hello", helloType),
            new("zero", checker.ZeroType!),
            new("one", numberOne),
            new("bigintZero", checker.ZeroBigIntType!),
            new("bigintOne", bigIntOne),
            new("true", checker.TrueType!),
            new("false", checker.FalseType!),
            new("regularTrue", checker.RegularTrueType!),
            new("regularFalse", checker.RegularFalseType!),
            new("stringOrNumber", checker.GetUnionType([stringType, numberType])),
            new("stringOrNull", checker.GetUnionType([stringType, nullType])),
            new("stringOrNullOrUndefined", checker.GetUnionType([stringType, nullType, undefinedType])),
            new("undefinedOrNull", checker.GetUnionType([undefinedType, nullType])),
            new("numberOrStringOrBoolean", checker.GetUnionType([numberType, stringType, booleanType])),
            new("helloOrWorld", checker.GetUnionType([helloType, worldType])),
            new("zeroOrOne", checker.GetUnionType([checker.ZeroType!, numberOne])),
            new("bigintZeroOrOne", checker.GetUnionType([checker.ZeroBigIntType!, bigIntOne])),
            new("trueOrFalse", checker.GetUnionType([checker.TrueType!, checker.FalseType!])),
            new("mixedLiteralPrimitive", checker.GetUnionType([helloType, numberType])),
            new("maybeString", checker.GetUnionType(
                [checker.EmptyStringType!, helloType, nullType, undefinedType])),
            new("typeof", checker.TypeOfType!),
        ];
    }

    private static ParsedFixture[] ParseFixtures(SourceFixture[] fixtures) =>
        fixtures.Select(fixture => new ParsedFixture(fixture.Key, ParseExpression(fixture.Source)))
            .ToArray();

    private static Node ParseExpression(string source)
    {
        SourceFile file = Parser.ParseSourceFile(default, source + ";", ScriptKind.TS);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Fixture '{source}' produced {diagnostics.Length.ToString(CultureInfo.InvariantCulture)} parse diagnostic(s).");
        }

        Node statement = file.Statements?.Nodes?[0]
            ?? throw new InvalidDataException($"Fixture '{source}' produced no statement.");
        return statement is ExpressionStatement { Expression: not null } expressionStatement
            ? expressionStatement.Expression
            : throw new InvalidDataException($"Fixture '{source}' is not an expression statement.");
    }

    private static BoundFixture BindFixture(
        Checker checker,
        ParsedFixture fixture,
        Dictionary<string, Symbol> symbols)
    {
        var references = new Dictionary<string, Node>(StringComparer.Ordinal);
        void Visit(Node node)
        {
            if (node.Kind == Kind.Identifier)
            {
                string name = NodeAccessors.Text(node);
                references.TryAdd(name, node);
                if (!symbols.TryGetValue(name, out Symbol? symbol))
                {
                    symbol = Symbol.NewSymbol();
                    symbol.SetName(name);
                    symbols[name] = symbol;
                }

                checker.SymbolNodeLinks.Get(node).ResolvedSymbol = symbol;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(fixture.Root);
        return new BoundFixture(fixture.Key, fixture.Root, references);
    }

    private static bool IsUnsupportedAdjusted(bool strict, string typeName, string factName) =>
        strict && typeName == "unknown" ||
        strict && typeName == "any" &&
            factName is "neUndefined" or "neNull" or "neUndefinedOrNull" or "truthy";

    private static bool IsUnsupportedTruthiness(bool strict, string typeName, bool assumeTrue) =>
        strict && typeName == "unknown" ||
        strict && typeName == "any" && assumeTrue;

    private static bool IsUnsupportedEquality(bool strict, string typeName, string valueKey) =>
        strict && typeName == "unknown" && valueKey == "null";

    private static bool IsUnsupportedLiteral(
        bool strict,
        string typeName,
        string literalKey,
        bool assumeTrue) =>
        strict && typeName == "unknown" && !assumeTrue ||
        strict && typeName == "any" && !assumeTrue && literalKey == "undefined" ||
        assumeTrue && literalKey == "function" && typeName is not ("any" or "never");

    private static bool IsUnsupportedCondition(
        bool strict,
        string typeName,
        string conditionKey,
        bool assumeTrue) =>
        strict && typeName == "unknown" ||
        strict && typeName == "any" && TruthinessConditionKeys.Contains(conditionKey) ||
        strict && typeName == "any" && conditionKey == "typeofUndefined" && !assumeTrue ||
        conditionKey == "typeofFunction" && typeName is not ("any" or "never") && assumeTrue;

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
        uint regular = type.AsLiteralType().RegularType()?.Id().Value
            ?? throw new InvalidOperationException("Literal regular type is null.");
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

    private static int VerifyUnsupportedFailures()
    {
        Checker checker = CreateChecker(strict: true);
        var symbols = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        Node x = BindFixture(checker, new ParsedFixture("x", ParseExpression("x")), symbols).Root;
        BoundFixture typeofUndefined = BindFixture(
            checker,
            new ParsedFixture("typeofUndefined", ParseExpression("typeof x === \"undefined\"")),
            symbols);
        BoundFixture nullEquality = BindFixture(
            checker,
            new ParsedFixture("eqNull", ParseExpression("x === null")),
            symbols);
        var cases = new (string Name, Action Action)[]
        {
            ("strict any truthy", () => checker.NarrowTypeByTruthiness(x, checker.AnyType!, x, true)),
            ("strict any nullable intersection", () => checker.GetAdjustedTypeWithFacts(checker.AnyType!, TypeFacts.NENull)),
            ("strict any typeof undefined false", () => checker.NarrowType(
                typeofUndefined.References["x"],
                checker.AnyType!,
                typeofUndefined.Root,
                false)),
            ("strict unknown facts", () => checker.GetAdjustedTypeWithFacts(checker.UnknownType!, TypeFacts.Truthy)),
            ("strict unknown null equality", () => checker.NarrowType(
                nullEquality.References["x"],
                checker.UnknownType!,
                nullEquality.Root,
                true)),
            ("strict unknown truthy", () => checker.NarrowTypeByTruthiness(x, checker.UnknownType!, x, true)),
            ("global function type", () => checker.NarrowTypeByTypeName(checker.StringType!, "function")),
            ("instanceof", () => checker.NarrowType(
                BindFixture(checker, new ParsedFixture("instanceof", ParseExpression("x instanceof Object")), symbols).Root,
                checker.StringType!,
                BindFixture(checker, new ParsedFixture("instanceof", ParseExpression("x instanceof Object")), symbols).Root,
                true)),
            ("in keyword", () => checker.NarrowType(
                BindFixture(checker, new ParsedFixture("in", ParseExpression("\"x\" in x")), symbols).References["x"],
                checker.StringType!,
                BindFixture(checker, new ParsedFixture("in", ParseExpression("\"x\" in x")), symbols).Root,
                true)),
            ("call predicate", () => checker.NarrowType(
                BindFixture(checker, new ParsedFixture("call", ParseExpression("x()")), symbols).References["x"],
                checker.StringType!,
                BindFixture(checker, new ParsedFixture("call", ParseExpression("x()")), symbols).Root,
                true)),
            ("discriminant property", () => checker.NarrowType(
                BindFixture(checker, new ParsedFixture("discriminant", ParseExpression("x.flag === true")), symbols).References["x"],
                checker.GetUnionType([checker.GetStringLiteralType("a"), checker.GetStringLiteralType("b")]),
                BindFixture(checker, new ParsedFixture("discriminant", ParseExpression("x.flag === true")), symbols).Root,
                true)),
            ("function typeof guard", () => checker.NarrowType(
                BindFixture(checker, new ParsedFixture("typeofFunction", ParseExpression("typeof x === \"function\"")), symbols).References["x"],
                checker.StringType!,
                BindFixture(checker, new ParsedFixture("typeofFunction", ParseExpression("typeof x === \"function\"")), symbols).Root,
                true)),
        };

        int failures = 0;
        foreach ((string name, Action action) in cases)
        {
            try
            {
                action();
            }
            catch (NotSupportedException)
            {
                failures++;
                continue;
            }

            throw new InvalidDataException($"Unsupported narrowing case '{name}' did not fail explicitly.");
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
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "flow.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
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
            "tscs-narrowing-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_narrowing_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string request = JsonSerializer.Serialize(
                new { conditions = ConditionFixtures, values = ValueFixtures },
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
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
        "module github.com/microsoft/TypeScript/tsc/narrowingoracle\n\n" +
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
            Conditions []checker.NarrowingFixture `json:"conditions"`
            Values     []checker.NarrowingFixture `json:"values"`
        }

        func main() {
            var input request
            if err := json.NewDecoder(os.Stdin).Decode(&input); err != nil {
                fmt.Fprintln(os.Stderr, "decode request:", err)
                os.Exit(2)
            }
            lines, err := checker.RunNarrowingOracle(input.Conditions, input.Values)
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
