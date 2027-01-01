// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go and internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for TypeScriptCS checker relation
// foundations, structured objects, recursive properties, optionality, readonly, and tuples.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.JsNum;
using AstTools = TypeScriptCS.Ast.Ast;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerRelationsVerifier;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            VerifyUnsupportedBranches();

            Console.WriteLine(
                $"PASS checker relations: {expected.Count} differential observations cover " +
                "strict/loose primitive, literal, union, intersection, object, and tuple assignability, " +
                "identity, subtype, strict subtype, comparability, optional/readonly property rules, " +
                "recursive member checks, cache sizes, reliability flags, ternary wrappers, " +
                "and explicit unsupported-branch failures.");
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
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")))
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
        BuildMode(lines, "strict", strict: true);
        BuildMode(lines, "loose", strict: false);
        return lines;
    }

    private static void BuildMode(List<string> lines, string modeName, bool strict)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        (string Name, Type Type)[] scene = BuildScene(checker);
        lines.Add($"relations.{modeName}.scene.typeCount\t{checker.TypeCount.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"relations.{modeName}.scene.entries\t{scene.Length.ToString(CultureInfo.InvariantCulture)}");
        var sceneByName = scene.ToDictionary(entry => entry.Name, entry => entry.Type, StringComparer.Ordinal);
        Type[] repeatedIntersectionStack =
        [
            sceneByName["rawIntersectionStringHello"],
            sceneByName["rawIntersectionStringHello"],
            sceneByName["rawIntersectionStringHello"],
        ];
        lines.Add(
            $"relations.{modeName}.recursion.match\t" +
            FormatBool(checker.IsDeeplyNestedType(sceneByName["stringHello"], repeatedIntersectionStack, 3)));
        lines.Add(
            $"relations.{modeName}.recursion.miss\t" +
            FormatBool(checker.IsDeeplyNestedType(sceneByName["stringOther"], repeatedIntersectionStack, 3)));

        (string Name, Func<Type, Type, bool> Check, Relation Relation)[] relations =
        [
            ("assignable", checker.IsTypeAssignableToRelation, checker.AssignableRelation),
            ("identity", checker.IsTypeIdenticalTo, checker.IdentityRelation),
            ("subtype", checker.IsTypeSubtypeOf, checker.SubtypeRelation),
            ("strictSubtype", checker.IsTypeStrictSubtypeOf, checker.StrictSubtypeRelation),
            ("comparable", checker.IsTypeComparableTo, checker.ComparableRelation),
        ];

        foreach ((string relationName, Func<Type, Type, bool> check, Relation relation) in relations)
        {
            foreach ((string sourceName, Type source) in scene)
            {
                foreach ((string targetName, Type target) in scene)
                {
                    lines.Add(
                        $"relations.{modeName}.{relationName}.{sourceName}.{targetName}\t" +
                        FormatBool(check(source, target)));
                }
            }

            lines.Add(
                $"relations.{modeName}.{relationName}.size\t" +
                relation.Size().ToString(CultureInfo.InvariantCulture));
            lines.Add(
                $"relations.{modeName}.{relationName}.reliability\t" +
                ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));
        }

        (string Source, string Target)[] samples =
        [
            ("string", "unionStringNumber"),
            ("freshStringHello", "string"),
            ("string", "freshStringHello"),
            ("unionLiteralAOrB", "string"),
            ("string", "unionLiteralAOrB"),
            ("rawIntersectionStringHello", "string"),
            ("rawIntersectionStringHello", "stringHello"),
            ("rawIntersectionStringNumber", "string"),
            ("string", "rawIntersectionStringHello"),
            ("string", "rawIntersectionStringUnion"),
            ("unionWithRawIntersection", "string"),
            ("rawUnionFreshLiterals", "unionLiteralAOrB"),
            ("never", "rawIntersectionStringHello"),
            ("rawIntersectionStringHello", "never"),
            ("undefined", "string"),
            ("null", "unionNullUndefinedString"),
        ];

        foreach ((string sourceName, string targetName) in samples)
        {
            Type source = sceneByName[sourceName];
            Type target = sceneByName[targetName];
            string prefix = $"relations.{modeName}.wrapper.{sourceName}.{targetName}";
            lines.Add($"{prefix}.compareIdentical\t{(int)checker.CompareTypesIdentical(source, target)}");
            lines.Add($"{prefix}.compareAssignable\t{(int)checker.CompareTypesAssignableSimple(source, target)}");
            lines.Add(
                $"{prefix}.compareAssignableWorker\t{(int)checker.CompareTypesAssignableWorker(source, target, reportErrors: false)}");
            lines.Add($"{prefix}.compareSubtype\t{(int)checker.CompareTypesSubtypeOf(source, target)}");
            lines.Add($"{prefix}.comparableEither\t{FormatBool(checker.AreTypesComparable(source, target))}");
        }

        lines.Add(
            $"relations.{modeName}.assignable.postSize\t" +
            checker.AssignableRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"relations.{modeName}.identity.postSize\t" +
            checker.IdentityRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"relations.{modeName}.postReliability\t" +
            ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));
        foreach (string typeName in new[]
                 {
                     "unionNullUndefinedString",
                     "rawUnionUndefinedNullString",
                     "rawIntersectionStringHello",
                     "rawIntersectionStringNumber",
                     "rawIntersectionStringUnion",
                     "unionStringNumber",
                     "unionWithRawIntersection",
                 })
        {
            lines.Add(
                $"relations.{modeName}.objectFlags.{typeName}\t" +
                ((uint)sceneByName[typeName].ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        }

        foreach (string typeName in new[]
                 {
                     "unionStringNumber",
                     "unionLiteralAOrB",
                     "unionNullUndefinedString",
                     "rawUnionFreshLiterals",
                 })
        {
            Type keyType = sceneByName[typeName];
            UnionType? union = (keyType.Flags() & TypeFlags.Union) != 0
                ? keyType.AsUnionType()
                : null;
            lines.Add(
                $"relations.{modeName}.keyProperty.computed.{typeName}\t" +
                FormatBool(union is not null && union.KeyPropertyName.Length != 0));
            lines.Add(
                $"relations.{modeName}.keyProperty.missing.{typeName}\t" +
                FormatBool(union is not null && union.KeyPropertyName == AstTools.InternalSymbolNameMissing));
        }

        UnionType reducedUnion = sceneByName["unionWithRawIntersection"].AsUnionType();
        lines.Add(
            $"relations.{modeName}.reducedUnion.computed\t" +
            FormatBool(reducedUnion.ResolvedReducedType is not null));
        lines.Add(
            $"relations.{modeName}.reducedUnion.self\t" +
            FormatBool(ReferenceEquals(reducedUnion.ResolvedReducedType, reducedUnion)));

        BuildStructuredMode(lines, modeName, strict);
    }

    private static (string Name, Type Type)[] BuildScene(Checker checker)
    {
        double negativeZeroBits = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL));
        Type stringHello = checker.GetStringLiteralType("hello");
        Type freshStringHello = checker.GetFreshTypeOfLiteralType(stringHello);
        Type stringOther = checker.GetStringLiteralType("world");
        Type numberOne = checker.GetNumberLiteralType(new Number(1));
        Type freshNumberOne = checker.GetFreshTypeOfLiteralType(numberOne);
        Type bigintOne = checker.GetBigIntLiteralType(PseudoBigInt.NewPseudoBigInt("1", negative: false));
        Type freshBigIntOne = checker.GetFreshTypeOfLiteralType(bigintOne);
        Type uniqueSymbolA = checker.NewUniqueESSymbolType(null, "symbolA");
        Type uniqueSymbolB = checker.NewUniqueESSymbolType(null, "symbolB");

        Type unionStringNumber = checker.GetUnionType([checker.StringType!, checker.NumberType!]);
        Type unionStringLiteralNumber = checker.GetUnionType([stringHello, numberOne]);
        Type unionLiteralAOrB = checker.GetUnionType([stringHello, stringOther]);
        Type unionNullUndefined = checker.GetUnionType([checker.NullType!, checker.UndefinedType!]);
        Type unionNullUndefinedString = checker.GetUnionType(
            [checker.NullType!, checker.UndefinedType!, checker.StringType!]);
        Type unionStringBoolean = checker.GetUnionType([checker.StringType!, checker.BooleanType!]);
        Type unionFreshWithPrimitive = checker.GetUnionType([freshStringHello, checker.StringType!]);
        Type unionLiteralWithStringNumber = checker.GetUnionType([numberOne, unionStringNumber]);
        Type unionAllLiterals = checker.GetUnionType(
            [freshStringHello, freshNumberOne, bigintOne, checker.TrueType!]);

        Type rawUnionStringNumber = checker.NewUnionType(
            ObjectFlags.None,
            [checker.StringType!, checker.NumberType!]);
        Type rawUnionFreshLiterals = checker.NewUnionType(
            ObjectFlags.None,
            [freshStringHello, freshNumberOne]);
        Type rawUnionUndefinedNullString = checker.NewUnionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!, checker.StringType!]);

        Type intersectionStringHello = checker.GetIntersectionType([checker.StringType!, stringHello]);
        Type intersectionStringNumber = checker.GetIntersectionType([checker.StringType!, checker.NumberType!]);
        Type intersectionStringNonPrimitive = checker.GetIntersectionType(
            [checker.StringType!, checker.NonPrimitiveType!]);
        Type intersectionUnionDistributed = checker.GetIntersectionType([unionStringNumber, unionLiteralAOrB]);

        Type rawIntersectionStringHello = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.StringType!, stringHello]);
        Type rawIntersectionStringNumber = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.StringType!, checker.NumberType!]);
        Type rawIntersectionStringUnion = checker.NewIntersectionType(
            ObjectFlags.None,
            [stringHello, unionStringNumber]);
        Type rawIntersectionUndefinedNull = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!]);
        Type rawIntersectionUndefinedNullString = checker.NewIntersectionType(
            ObjectFlags.None,
            [checker.UndefinedType!, checker.NullType!, checker.StringType!]);
        Type rawIntersectionNested = checker.NewIntersectionType(
            ObjectFlags.None,
            [freshNumberOne, rawIntersectionStringHello]);
        Type unionWithRawIntersection = checker.GetUnionType([stringHello, rawIntersectionStringHello]);
        Type rawUnionWithIntersection = checker.NewUnionType(
            ObjectFlags.None,
            [stringHello, rawIntersectionStringHello]);

        return
        [
            ("any", checker.AnyType!),
            ("autoAny", checker.AutoType!),
            ("wildcard", checker.WildcardType!),
            ("errorAny", checker.ErrorType!),
            ("unresolvedAny", checker.UnresolvedType!),
            ("unknown", checker.UnknownType!),
            ("undefined", checker.UndefinedType!),
            ("undefinedWidening", checker.UndefinedWideningType!),
            ("missing", checker.MissingType!),
            ("null", checker.NullType!),
            ("nullWidening", checker.NullWideningType!),
            ("string", checker.StringType!),
            ("number", checker.NumberType!),
            ("bigint", checker.BigIntType!),
            ("boolean", checker.BooleanType!),
            ("symbol", checker.ESSymbolType!),
            ("void", checker.VoidType!),
            ("never", checker.NeverType!),
            ("silentNever", checker.SilentNeverType!),
            ("nonPrimitive", checker.NonPrimitiveType!),
            ("uniqueLiteralNever", checker.UniqueLiteralType!),
            ("emptyString", checker.EmptyStringType!),
            ("stringHello", stringHello),
            ("freshStringHello", freshStringHello),
            ("stringOther", stringOther),
            ("zero", checker.ZeroType!),
            ("numberOne", numberOne),
            ("freshNumberOne", freshNumberOne),
            ("negativeZero", checker.GetNumberLiteralType(new Number(negativeZeroBits))),
            ("infinity", checker.GetNumberLiteralType(Number.Inf(1))),
            ("nan", checker.GetNumberLiteralType(Number.NaN())),
            ("bigintZero", checker.ZeroBigIntType!),
            ("bigintOne", bigintOne),
            ("freshBigIntOne", freshBigIntOne),
            ("bigintNegativeOne", checker.GetBigIntLiteralType(
                PseudoBigInt.NewPseudoBigInt("1", negative: true))),
            ("trueFresh", checker.TrueType!),
            ("falseFresh", checker.FalseType!),
            ("regularTrue", checker.RegularTrueType!),
            ("regularFalse", checker.RegularFalseType!),
            ("uniqueSymbolA", uniqueSymbolA),
            ("uniqueSymbolB", uniqueSymbolB),
            ("unionStringNumber", unionStringNumber),
            ("unionStringLiteralNumber", unionStringLiteralNumber),
            ("unionLiteralAOrB", unionLiteralAOrB),
            ("unionNullUndefined", unionNullUndefined),
            ("unionNullUndefinedString", unionNullUndefinedString),
            ("unionStringBoolean", unionStringBoolean),
            ("unionFreshWithPrimitive", unionFreshWithPrimitive),
            ("unionLiteralWithStringNumber", unionLiteralWithStringNumber),
            ("unionAllLiterals", unionAllLiterals),
            ("rawUnionStringNumber", rawUnionStringNumber),
            ("rawUnionFreshLiterals", rawUnionFreshLiterals),
            ("rawUnionUndefinedNullString", rawUnionUndefinedNullString),
            ("intersectionStringHello", intersectionStringHello),
            ("intersectionStringNumber", intersectionStringNumber),
            ("intersectionStringNonPrimitive", intersectionStringNonPrimitive),
            ("intersectionUnionDistributed", intersectionUnionDistributed),
            ("rawIntersectionStringHello", rawIntersectionStringHello),
            ("rawIntersectionStringNumber", rawIntersectionStringNumber),
            ("rawIntersectionStringUnion", rawIntersectionStringUnion),
            ("rawIntersectionUndefinedNull", rawIntersectionUndefinedNull),
            ("rawIntersectionUndefinedNullString", rawIntersectionUndefinedNullString),
            ("rawIntersectionNested", rawIntersectionNested),
            ("unionWithRawIntersection", unionWithRawIntersection),
            ("rawUnionWithIntersection", rawUnionWithIntersection),
        ];
    }

    private static void BuildStructuredMode(List<string> lines, string modeName, bool strict)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = false,
        };
        checker.InitializePrimitiveTypes();
        (string Name, Type Type)[] scene = BuildStructuredScene(checker);
        lines.Add(
            $"structured.{modeName}.scene.typeCount\t" +
            checker.TypeCount.ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"structured.{modeName}.scene.entries\t" +
            scene.Length.ToString(CultureInfo.InvariantCulture));

        var sceneByName = scene.ToDictionary(entry => entry.Name, entry => entry.Type, StringComparer.Ordinal);
        foreach ((string name, Type type) in scene)
        {
            Symbol[] properties = checker.GetPropertiesOfObjectTypeForRelation(type);
            lines.Add(
                $"structured.{modeName}.properties.{name}\t" +
                string.Join(',', properties.Select(property => property.Name())));
        }

        (string Name, Func<Type, Type, bool> Check, Relation Relation)[] relations =
        [
            ("assignable", checker.IsTypeAssignableToRelation, checker.AssignableRelation),
            ("identity", checker.IsTypeIdenticalTo, checker.IdentityRelation),
            ("subtype", checker.IsTypeSubtypeOf, checker.SubtypeRelation),
            ("strictSubtype", checker.IsTypeStrictSubtypeOf, checker.StrictSubtypeRelation),
            ("comparable", checker.IsTypeComparableTo, checker.ComparableRelation),
        ];

        foreach ((string relationName, Func<Type, Type, bool> check, Relation relation) in relations)
        {
            foreach ((string sourceName, Type source) in scene)
            {
                foreach ((string targetName, Type target) in scene)
                {
                    lines.Add(
                        $"structured.{modeName}.{relationName}.{sourceName}.{targetName}\t" +
                        FormatBool(check(source, target)));
                }
            }

            lines.Add(
                $"structured.{modeName}.{relationName}.size\t" +
                relation.Size().ToString(CultureInfo.InvariantCulture));
            lines.Add(
                $"structured.{modeName}.{relationName}.reliability\t" +
                ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));
        }

        (string Name, Type Type)[] primitiveTargets =
        [
            ("any", checker.AnyType!),
            ("unknown", checker.UnknownType!),
            ("never", checker.NeverType!),
            ("nonPrimitive", checker.NonPrimitiveType!),
            ("string", checker.StringType!),
            ("undefined", checker.UndefinedType!),
            ("null", checker.NullType!),
        ];
        foreach ((string relationName, Func<Type, Type, bool> check, _) in relations)
        {
            foreach ((string sourceName, Type source) in scene)
            {
                foreach ((string targetName, Type target) in primitiveTargets)
                {
                    lines.Add(
                        $"structuredPrimitive.{modeName}.{relationName}.{sourceName}.{targetName}\t" +
                        FormatBool(check(source, target)));
                }
            }

            lines.Add(
                $"structuredPrimitive.{modeName}.{relationName}.size\t" +
                relations.First(entry => entry.Name == relationName).Relation.Size().ToString(CultureInfo.InvariantCulture));
        }

        lines.Add(
            $"structured.{modeName}.assignable.postSize\t" +
            checker.AssignableRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"structured.{modeName}.identity.postSize\t" +
            checker.IdentityRelation.Size().ToString(CultureInfo.InvariantCulture));
        lines.Add(
            $"structured.{modeName}.postReliability\t" +
            ((uint)checker.ReliabilityFlags).ToString(CultureInfo.InvariantCulture));

        foreach (string typeName in new[]
                 {
                     "emptyObject",
                     "aString",
                     "aStringFresh",
                     "aStringExtraFresh",
                     "aStringLiteralTarget",
                     "tupleStringNumber",
                 })
        {
            lines.Add(
                $"structured.{modeName}.objectFlags.{typeName}\t" +
                ((uint)sceneByName[typeName].ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        }

        VerifyStructuredExpectations(checker, sceneByName);
    }

    private static void VerifyStructuredExpectations(Checker checker, Dictionary<string, Type> scene)
    {
        void Expect(
            string label,
            Func<Type, Type, bool> relation,
            string source,
            string target,
            bool expected) => ExpectRelation(label, relation, scene[source], scene[target], expected);

        Expect("assign identical clone", checker.IsTypeAssignableToRelation, "aString", "aStringClone", true);
        Expect("assign readonly to mutable", checker.IsTypeAssignableToRelation, "aStringReadonly", "aString", true);
        Expect("ignore extra nonfresh", checker.IsTypeAssignableToRelation, "aStringExtra", "aString", true);
        Expect("accept fresh known properties", checker.IsTypeAssignableToRelation, "aStringFresh", "aString", true);
        Expect("reject fresh excess property", checker.IsTypeAssignableToRelation, "aStringExtraFresh", "aString", false);
        Expect("allow fresh excess against empty", checker.IsTypeAssignableToRelation, "aStringExtraFresh", "emptyObject", true);
        Expect("reject fresh excess against literal target", checker.IsTypeAssignableToRelation,
            "aStringExtraFresh", "aStringLiteralTarget", false);
        Expect("optional cannot satisfy required", checker.IsTypeAssignableToRelation,
            "aOptionalString", "aString", false);
        Expect("required satisfies optional", checker.IsTypeAssignableToRelation,
            "aString", "aOptionalString", true);
        Expect("reject weak type mismatch", checker.IsTypeAssignableToRelation,
            "bString", "aOptionalString", false);
        Expect("nested property accepts", checker.IsTypeAssignableToRelation,
            "nestedOuter", "nestedOuterClone", true);
        Expect("nested property rejects", checker.IsTypeAssignableToRelation,
            "nestedOuter", "nestedOuterNumber", false);
        Expect("tuple accepts optional target", checker.IsTypeAssignableToRelation,
            "tupleStringNumber", "tupleStringNumberOptional", true);
        Expect("tuple optional rejects required target", checker.IsTypeAssignableToRelation,
            "tupleStringNumberOptional", "tupleStringNumber", false);
        Expect("tuple mutable to readonly accepts", checker.IsTypeAssignableToRelation,
            "tupleStringNumber", "tupleStringNumberReadonly", true);
        Expect("tuple finite to rest accepts", checker.IsTypeAssignableToRelation,
            "tupleStringNumber", "tupleStringNumberRest", true);
        Expect("tuple rest to finite rejects", checker.IsTypeAssignableToRelation,
            "tupleStringNumberRest", "tupleStringNumber", false);

        Expect("identity clone", checker.IsTypeIdenticalTo, "aString", "aStringClone", true);
        Expect("identity readonly differs", checker.IsTypeIdenticalTo,
            "aString", "aStringReadonly", false);
        Expect("identity optional differs", checker.IsTypeIdenticalTo,
            "aString", "aOptionalString", false);
        Expect("identity nested clone", checker.IsTypeIdenticalTo,
            "nestedOuter", "nestedOuterClone", true);
        Expect("identity nested mismatch", checker.IsTypeIdenticalTo,
            "nestedOuter", "nestedOuterNumber", false);
        Expect("identity tuple object clone", checker.IsTypeIdenticalTo,
            "tupleObjectA", "tupleObjectClone", true);
        Expect("identity tuple readonly differs", checker.IsTypeIdenticalTo,
            "tupleStringNumber", "tupleStringNumberReadonly", false);

        Expect("strict subtype mutable to readonly", checker.IsTypeStrictSubtypeOf,
            "aString", "aStringReadonly", true);
        Expect("strict subtype readonly to mutable", checker.IsTypeStrictSubtypeOf,
            "aStringReadonly", "aString", false);
        Expect("subtype empty lacks optional property", checker.IsTypeSubtypeOf,
            "emptyObject", "aOptionalString", false);
        Expect("strict subtype tuple finite to optional", checker.IsTypeStrictSubtypeOf,
            "tupleStringNumber", "tupleStringNumberOptional", true);
    }

    private static void ExpectRelation(
        string label,
        Func<Type, Type, bool> relation,
        Type source,
        Type target,
        bool expected)
    {
        bool actual = relation(source, target);
        if (actual != expected)
        {
            throw new InvalidDataException(
                $"Structured relation expectation '{label}' failed: expected {FormatBool(expected)}, got {FormatBool(actual)}.");
        }
    }

    private static (string Name, Type Type)[] BuildStructuredScene(Checker checker)
    {
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();

        Type emptyObject = MakeObject(checker, factory, arena, "empty", []);
        Type aString = MakeObject(
            checker,
            factory,
            arena,
            "aString",
            [("a", checker.StringType!, false, false)]);
        Type aStringClone = MakeObject(
            checker,
            factory,
            arena,
            "aStringClone",
            [("a", checker.StringType!, false, false)]);
        Type aNumber = MakeObject(
            checker,
            factory,
            arena,
            "aNumber",
            [("a", checker.NumberType!, false, false)]);
        Type bString = MakeObject(
            checker,
            factory,
            arena,
            "bString",
            [("b", checker.StringType!, false, false)]);
        Type aStringB = MakeObject(
            checker,
            factory,
            arena,
            "aStringB",
            [("a", checker.StringType!, false, false), ("b", checker.StringType!, false, false)]);
        Type aOptionalString = MakeObject(
            checker,
            factory,
            arena,
            "aOptionalString",
            [("a", checker.StringType!, true, false)]);
        Type aOptionalStringB = MakeObject(
            checker,
            factory,
            arena,
            "aOptionalStringB",
            [("a", checker.StringType!, true, false), ("b", checker.StringType!, false, false)]);
        Type aStringOptionalB = MakeObject(
            checker,
            factory,
            arena,
            "aStringOptionalB",
            [("a", checker.StringType!, false, false), ("b", checker.BooleanType!, true, false)]);
        Type aStringReadonly = MakeObject(
            checker,
            factory,
            arena,
            "aStringReadonly",
            [("a", checker.StringType!, false, true)]);
        Type aStringExtra = MakeObject(
            checker,
            factory,
            arena,
            "aStringExtra",
            [("a", checker.StringType!, false, false), ("extra", checker.NumberType!, false, false)]);
        Type aStringFresh = MakeObject(
            checker,
            factory,
            arena,
            "aStringFresh",
            [("a", checker.StringType!, false, false)],
            ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral);
        Type aStringExtraFresh = MakeObject(
            checker,
            factory,
            arena,
            "aStringExtraFresh",
            [("a", checker.StringType!, false, false), ("extra", checker.NumberType!, false, false)],
            ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral);
        Type aStringLiteralTarget = MakeObject(
            checker,
            factory,
            arena,
            "aStringLiteralTarget",
            [("a", checker.StringType!, false, false)],
            ObjectFlags.ObjectLiteral);
        Type innerX = MakeObject(
            checker,
            factory,
            arena,
            "innerX",
            [("x", checker.StringType!, false, false)]);
        Type innerXClone = MakeObject(
            checker,
            factory,
            arena,
            "innerXClone",
            [("x", checker.StringType!, false, false)]);
        Type innerXNumber = MakeObject(
            checker,
            factory,
            arena,
            "innerXNumber",
            [("x", checker.NumberType!, false, false)]);
        Type innerXOptionalY = MakeObject(
            checker,
            factory,
            arena,
            "innerXOptionalY",
            [("x", checker.StringType!, false, false), ("y", checker.NumberType!, true, false)]);
        Type nestedOuter = MakeObject(
            checker,
            factory,
            arena,
            "nestedOuter",
            [("child", innerX, false, false)]);
        Type nestedOuterClone = MakeObject(
            checker,
            factory,
            arena,
            "nestedOuterClone",
            [("child", innerXClone, false, false)]);
        Type nestedOuterNumber = MakeObject(
            checker,
            factory,
            arena,
            "nestedOuterNumber",
            [("child", innerXNumber, false, false)]);

        Type tupleStringNumber = MakeTuple(
            checker,
            [checker.StringType!, checker.NumberType!],
            [ElementFlags.Required, ElementFlags.Required],
            isReadonly: false);
        Type tupleStringNumberReadonly = MakeTuple(
            checker,
            [checker.StringType!, checker.NumberType!],
            [ElementFlags.Required, ElementFlags.Required],
            isReadonly: true);
        Type tupleStringNumberOptional = MakeTuple(
            checker,
            [checker.StringType!, checker.NumberType!],
            [ElementFlags.Required, ElementFlags.Optional],
            isReadonly: false);
        Type tupleStringNumberRest = MakeTuple(
            checker,
            [checker.StringType!, checker.NumberType!],
            [ElementFlags.Required, ElementFlags.Rest],
            isReadonly: false);
        Type tupleStringBoolean = MakeTuple(
            checker,
            [checker.StringType!, checker.BooleanType!],
            [ElementFlags.Required, ElementFlags.Required],
            isReadonly: false);
        Type tupleString = MakeTuple(
            checker,
            [checker.StringType!],
            [ElementFlags.Required],
            isReadonly: false);
        Type tupleNumberString = MakeTuple(
            checker,
            [checker.NumberType!, checker.StringType!],
            [ElementFlags.Required, ElementFlags.Required],
            isReadonly: false);
        Type tupleObjectA = MakeTuple(
            checker,
            [innerX],
            [ElementFlags.Required],
            isReadonly: false);
        Type tupleObjectClone = MakeTuple(
            checker,
            [innerXClone],
            [ElementFlags.Required],
            isReadonly: false);
        Type tupleObjectNumber = MakeTuple(
            checker,
            [innerXNumber],
            [ElementFlags.Required],
            isReadonly: false);

        return
        [
            ("emptyObject", emptyObject),
            ("aString", aString),
            ("aStringClone", aStringClone),
            ("aNumber", aNumber),
            ("bString", bString),
            ("aStringB", aStringB),
            ("aOptionalString", aOptionalString),
            ("aOptionalStringB", aOptionalStringB),
            ("aStringOptionalB", aStringOptionalB),
            ("aStringReadonly", aStringReadonly),
            ("aStringExtra", aStringExtra),
            ("aStringFresh", aStringFresh),
            ("aStringExtraFresh", aStringExtraFresh),
            ("aStringLiteralTarget", aStringLiteralTarget),
            ("innerX", innerX),
            ("innerXClone", innerXClone),
            ("innerXNumber", innerXNumber),
            ("innerXOptionalY", innerXOptionalY),
            ("nestedOuter", nestedOuter),
            ("nestedOuterClone", nestedOuterClone),
            ("nestedOuterNumber", nestedOuterNumber),
            ("tupleStringNumber", tupleStringNumber),
            ("tupleStringNumberReadonly", tupleStringNumberReadonly),
            ("tupleStringNumberOptional", tupleStringNumberOptional),
            ("tupleStringNumberRest", tupleStringNumberRest),
            ("tupleStringBoolean", tupleStringBoolean),
            ("tupleString", tupleString),
            ("tupleNumberString", tupleNumberString),
            ("tupleObjectA", tupleObjectA),
            ("tupleObjectClone", tupleObjectClone),
            ("tupleObjectNumber", tupleObjectNumber),
        ];
    }

    private static Type MakeObject(
        Checker checker,
        NodeFactory factory,
        SymbolExtraArena arena,
        string name,
        (string Name, Type Type, bool Optional, bool Readonly)[] properties,
        ObjectFlags extraFlags = ObjectFlags.None)
    {
        Symbol container = Symbol.NewSymbol();
        container.SetFlags(SymbolFlags.TypeLiteral);
        container.SetName("object:" + name);
        SymbolTable members = SymbolTable.NewSymbolTable();
        var declarations = new Node[properties.Length];

        for (int index = 0; index < properties.Length; index++)
        {
            (string propertyName, Type baseType, bool optional, bool isReadonly) = properties[index];
            ModifierList? modifiers = isReadonly
                ? factory.NewModifierList([factory.NewToken(Kind.ReadonlyKeyword)])
                : null;
            Node? questionToken = optional ? factory.NewToken(Kind.QuestionToken) : null;
            Node declaration = factory.NewPropertySignatureDeclaration(
                modifiers,
                factory.NewIdentifier(propertyName),
                questionToken,
                null,
                null);
            declarations[index] = declaration;

            Symbol property = Symbol.NewSymbol();
            property.SetFlags(SymbolFlags.Property | (optional ? SymbolFlags.Optional : SymbolFlags.None));
            property.SetName(propertyName);
            property.SetDeclarations([declaration]);
            property.SetValueDeclaration(declaration);
            Type propertyType = MakeOptionalPropertyType(checker, baseType, optional);
            checker.ValueSymbolLinks.Get(property).ResolvedType = propertyType;
            members.Set(propertyName, property);
        }

        Node typeLiteral = factory.NewTypeLiteralNode(factory.NewNodeList(declarations));
        for (int index = 0; index < declarations.Length; index++)
        {
            declarations[index].Parent = typeLiteral;
        }

        container.SetMembers(members, arena);
        container.SetDeclarations([typeLiteral]);
        container.SetValueDeclaration(typeLiteral);
        return checker.NewObjectType(ObjectFlags.Anonymous | extraFlags, container);
    }

    private static Type MakeOptionalPropertyType(Checker checker, Type baseType, bool optional)
    {
        if (checker.StrictNullChecks && optional)
        {
            return checker.GetUnionType([baseType, checker.UndefinedType!]);
        }

        return baseType;
    }

    private static Type MakeTuple(
        Checker checker,
        Type[] elementTypes,
        ElementFlags[] elementFlags,
        bool isReadonly)
    {
        var elementInfos = new TupleElementInfo[elementFlags.Length];
        for (int index = 0; index < elementFlags.Length; index++)
        {
            elementInfos[index] = new TupleElementInfo(elementFlags[index]);
        }

        return checker.CreateTupleTypeEx(elementTypes, elementInfos, isReadonly);
    }

    private static void VerifyUnsupportedBranches()
    {
        var checker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        checker.InitializePrimitiveTypes();
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();
        Type unresolvedObjectA = checker.NewObjectType(ObjectFlags.Anonymous, null);
        Type unresolvedObjectB = checker.NewObjectType(ObjectFlags.Anonymous, null);
        Type objectWithA = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedA",
            [("a", checker.StringType!, false, false)]);
        Type objectWithASignature = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedSignatureA",
            [("a", checker.StringType!, false, false)]);
        Type objectWithBSignature = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedSignatureB",
            [("a", checker.StringType!, false, false)]);
        Signature firstSignature = checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            [],
            checker.VoidType!,
            null,
            0);
        Signature secondSignature = checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            [],
            checker.VoidType!,
            null,
            0);
        checker.SetStructuredTypeSignatures(
            objectWithASignature.AsStructuredType()!,
            [firstSignature],
            null,
            null);
        checker.SetStructuredTypeSignatures(
            objectWithBSignature.AsStructuredType()!,
            [secondSignature],
            null,
            null);
        Type enumLiteral = checker.NewLiteralType(
            TypeFlags.StringLiteral | TypeFlags.EnumLiteral,
            "enum",
            null);
        Type typeParameter = checker.NewTypeParameter(null);
        Type template = checker.NewTemplateLiteralType([string.Empty, string.Empty], [checker.StringType!]);
        Type objectIntersection = checker.NewIntersectionType(ObjectFlags.None, [checker.StringType!, objectWithA]);
        Type interfaceObject = checker.NewObjectType(ObjectFlags.Interface, null);
        Type variadicTupleTarget = checker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Variadic)],
            isReadonly: false);
        Type objectUnion = checker.GetUnionType([objectWithA, checker.NullType!]);
        Type freshObject = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedFresh",
            [("a", checker.StringType!, false, false)],
            ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral);
        Type protectedTarget = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedProtected",
            [("a", checker.StringType!, false, false)]);
        checker.GetPropertyOfObjectTypeForRelation(protectedTarget, "a")!.SetCheckFlags(
            CheckFlags.SyntheticProperty | CheckFlags.ContainsProtected);

        ExpectUnsupported("anonymous members", () => checker.IsTypeAssignableToRelation(unresolvedObjectA, unresolvedObjectB));
        ExpectUnsupported("protected property", () => checker.IsTypeAssignableToRelation(objectWithA, protectedTarget));
        ExpectUnsupported("object intersection", () => checker.IsTypeAssignableToRelation(objectIntersection, checker.StringType!));
        ExpectUnsupported("interface object", () => checker.IsTypeAssignableToRelation(interfaceObject, checker.StringType!));
        ExpectUnsupported("variadic tuple", () => checker.IsTypeAssignableToRelation(variadicTupleTarget, checker.NeverType!));
        ExpectUnsupported("signature identity", () => checker.IsTypeIdenticalTo(objectWithASignature, objectWithBSignature));
        ExpectUnsupported("object union", () => checker.IsTypeAssignableToRelation(freshObject, objectUnion));
        ExpectUnsupported("enum identity", () => checker.IsTypeRelatedTo(enumLiteral, enumLiteral, checker.IdentityRelation));
        ExpectUnsupported("type parameter", () => checker.IsTypeRelatedTo(typeParameter, checker.StringType!, checker.AssignableRelation));
        ExpectUnsupported("template literal", () => checker.IsTypeIdenticalTo(template, template));
    }

    private static void ExpectUnsupported(string label, Action action)
    {
        try
        {
            action();
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected out-of-slice relation '{label}' to throw NotSupportedException.");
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
            "tscs-checkrelations-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkrelations_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkrelationsoracle\n\n" +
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
            lines, err := checker.RunCheckerRelationsOracle()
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
