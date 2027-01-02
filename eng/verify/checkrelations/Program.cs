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
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.Public.Checking;
using AstTools = TypeScriptCS.Ast.Ast;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerRelationsVerifier;

internal static class Program
{
    private sealed record ElaborationFixture(string Id, string Source);

    private static readonly ElaborationFixture[] ElaborationFixtures =
    [
        new("valid-tuple", "let pair: [number, string] = [1, \"two\"];"),
        new("invalid-tuple-element", "let pair: [number, string] = [1, 2];"),
        new("valid-object", "let point: { x: number; y: number } = { x: 1, y: 2 };"),
        new("invalid-object-property", "let point: { x: number } = { x: \"bad\" };"),
        new(
            "nested-object-property",
            "let point: { outer: { x: number } } = { outer: { x: \"bad\" } };"),
        new(
            "did-you-mean-call",
            "function getValue(): number { return 1; }\nlet result: number = getValue;"),
        new(
            "did-you-mean-call-parameter",
            "function add(value: number): number { return value; }\nlet result: number = add;"),
        new(
            "did-you-mean-construct",
            "declare const C: new () => number;\nlet result: number = C;"),
        new("object-literal-to-primitive", "let value: string = { nested: 1 };\n"),
        new("excess-object-property", "let point: { x: number } = { x: 1, y: 2 };"),
        new("excess-object-property-typo", "let point: { value: number } = { vlaue: 1 };"),
        new("missing-object-property", "let point: { x: number } = {};"),
        new("missing-object-multiple", "let point: { x: number; y: string } = {};"),
        new(
            "missing-object-many",
            "let point: { a: number; b: number; c: number; d: number; e: number; f: number } = {};"),
        new(
            "nested-missing-property",
            "let point: { outer: { x: number } } = { outer: {} };"),
        new("index-signature-property", "let map: { [key: string]: number } = { value: \"bad\" };"),
        new(
            "nested-tuple-object",
            "let value: [number, { x: number }] = [1, { x: \"bad\" }];"),
        new("missing-tuple-element", "let pair: [number, string] = [1];"),
        new("tuple-too-many-elements", "let pair: [number, string] = [1, \"two\", true];"),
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
            VerifyUnsupportedBranches();

            Console.WriteLine(
                $"PASS checker relations: {expected.Count} differential observations cover " +
                "strict/loose/exact-optional primitive, literal, union, intersection, object, tuple, " +
                "and object-union " +
                "assignability, identity, subtype, strict subtype, comparability, index signatures, " +
                "optional/readonly property rules, recursive member checks, cache sizes, reliability flags, " +
                "ternary wrappers, relation error elaboration, did-you-mean call/construct suggestions, " +
                "precise object/tuple/excess/missing diagnostic locations and related information, " +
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
        BuildStructuredMode(lines, "exact", strict: true, exactOptional: true);
        AppendSignatureIdentityLines(lines);
        AppendObjectUnionRelationLines(lines);
        AppendElaborationLines(lines);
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
        InitializeRelationApparentSentinels(checker);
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

        BuildStructuredMode(lines, modeName, strict, exactOptional: false);
    }

    private static void AppendElaborationLines(List<string> lines)
    {
        foreach (ElaborationFixture fixture in ElaborationFixtures)
        {
            try
            {
                AppendElaborationLines(lines, fixture);
            }
            catch (Exception exception)
            {
                throw new InvalidDataException(
                    $"Elaboration fixture '{fixture.Id}' failed: {exception.Message}",
                    exception);
            }
        }
    }

    private static void AppendElaborationLines(List<string> lines, ElaborationFixture fixture)
    {
        string fileName = "/__checkrelations__/" + fixture.Id + ".ts";
        SourceCheckResult result = SourceChecker.CheckSourceFile(fixture.Source, fileName, ScriptKind.TS);
        Checker checker = result.ProductionChecker
            ?? throw new InvalidDataException($"Elaboration fixture '{fixture.Id}' has no production checker.");
        SourceFile file = result.ProductionSourceFile
            ?? throw new InvalidDataException($"Elaboration fixture '{fixture.Id}' has no production source file.");
        Node declaration = FindAnnotatedVariableDeclaration(file);
        Node initializer = NodeAccessors.Initializer(declaration)
            ?? throw new InvalidDataException($"Elaboration fixture '{fixture.Id}' has no initializer.");
        Node typeNode = NodeAccessors.Type(declaration)
            ?? throw new InvalidDataException($"Elaboration fixture '{fixture.Id}' has no type annotation.");
        Type target = checker.GetTypeFromTypeNode(typeNode);
        Type source = checker.CheckExpressionCached(initializer);
        bool assignable = checker.IsTypeRelatedTo(source, target, checker.AssignableRelation);
        var diagnostics = new List<Diagnostic>();
        if (!assignable)
        {
            _ = checker.CheckTypeAssignableToAndOptionallyElaborate(
                source,
                target,
                declaration,
                initializer,
                headMessage: null,
                diagnostics);
        }

        bool elaborated = diagnostics.Count != 0;
        lines.Add($"elaboration.{fixture.Id}.assignable\t{FormatBool(assignable)}");
        lines.Add($"elaboration.{fixture.Id}.elaborated\t{FormatBool(elaborated)}");
        lines.Add($"elaboration.{fixture.Id}.diagCount\t{diagnostics.Count.ToString(CultureInfo.InvariantCulture)}");
        for (int index = 0; index < diagnostics.Count; index++)
        {
            EmitDiagnostic(lines, $"elaboration.{fixture.Id}.diag.{index}", diagnostics[index]);
        }
    }

    private static Node FindAnnotatedVariableDeclaration(SourceFile file)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (found is null &&
                node.Kind == Kind.VariableDeclaration &&
                NodeAccessors.Type(node) is not null &&
                NodeAccessors.Initializer(node) is not null)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidDataException("Elaboration fixture has no annotated variable declaration.");
    }

    private static void EmitDiagnostic(List<string> lines, string prefix, Diagnostic diagnostic)
    {
        lines.Add($"{prefix}.code\t{diagnostic.Code().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.category\t{((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.pos\t{diagnostic.Pos().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.end\t{diagnostic.End().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.message\t{EscapeField(diagnostic.ToString())}");
        Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
        lines.Add($"{prefix}.relatedCount\t{related.Length.ToString(CultureInfo.InvariantCulture)}");
        for (int index = 0; index < related.Length; index++)
        {
            Diagnostic item = related[index];
            string itemPrefix = $"{prefix}.related.{index}";
            lines.Add($"{itemPrefix}.code\t{item.Code().ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"{itemPrefix}.category\t{((int)item.Category()).ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"{itemPrefix}.pos\t{item.Pos().ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"{itemPrefix}.end\t{item.End().ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"{itemPrefix}.message\t{EscapeField(item.ToString())}");
        }

        Diagnostic[] chain = diagnostic.MessageChain() ?? [];
        lines.Add($"{prefix}.chainCount\t{chain.Length.ToString(CultureInfo.InvariantCulture)}");
        for (int index = 0; index < chain.Length; index++)
        {
            EmitChainDiagnostic(lines, $"{prefix}.chain.{index}", chain[index]);
        }
    }

    private static void EmitChainDiagnostic(List<string> lines, string prefix, Diagnostic diagnostic)
    {
        lines.Add($"{prefix}.code\t{diagnostic.Code().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.category\t{((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.pos\t{diagnostic.Pos().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.end\t{diagnostic.End().ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{prefix}.message\t{EscapeField(diagnostic.ToString())}");
        Diagnostic[] chain = diagnostic.MessageChain() ?? [];
        lines.Add($"{prefix}.chainCount\t{chain.Length.ToString(CultureInfo.InvariantCulture)}");
        for (int index = 0; index < chain.Length; index++)
        {
            EmitChainDiagnostic(lines, $"{prefix}.chain.{index}", chain[index]);
        }
    }

    private static string EscapeField(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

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
        Type enumStringLiteral = checker.NewLiteralType(
            TypeFlags.StringLiteral | TypeFlags.EnumLiteral,
            "enum",
            null);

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
            ("enumStringLiteral", enumStringLiteral),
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

    private static void BuildStructuredMode(
        List<string> lines,
        string modeName,
        bool strict,
        bool exactOptional)
    {
        var checker = new Checker
        {
            StrictNullChecks = strict,
            ExactOptionalPropertyTypes = exactOptional,
        };
        checker.InitializePrimitiveTypes();
        InitializeRelationApparentSentinels(checker);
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
            checker.PrepareTupleMembersForRelation(type);
            Symbol[] properties = checker.GetPropertiesOfObjectType(type) ?? [];
            lines.Add(
                $"structured.{modeName}.properties.{name}\t" +
                string.Join(',', properties.Select(property => property.Name())));
        }

        AttachStructuredIndexInfos(checker, sceneByName);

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

        Expect("inferred string index from property", checker.IsTypeAssignableToRelation,
            "aString", "stringIndexString", true);
        Expect("inferred string index from all properties", checker.IsTypeAssignableToRelation,
            "aStringB", "stringIndexString", true);
        Expect("inferred string index rejects number property", checker.IsTypeAssignableToRelation,
            "aNumber", "stringIndexString", false);
        Expect("explicit string index rejects mismatched value", checker.IsTypeAssignableToRelation,
            "aString", "stringIndexNumber", false);
        Expect("numeric string key matches number index", checker.IsTypeAssignableToRelation,
            "numericPropertyString", "numberIndexString", true);
        Expect("numeric string key rejects number value target", checker.IsTypeAssignableToRelation,
            "numericPropertyString", "numberIndexNumber", false);
        Expect("readonly index remains assignable", checker.IsTypeAssignableToRelation,
            "stringIndexNumber", "stringIndexNumberReadonly", true);
        Expect("index readonly differs under identity", checker.IsTypeIdenticalTo,
            "stringIndexNumber", "stringIndexNumberReadonly", false);
        Expect("property and explicit index both checked", checker.IsTypeAssignableToRelation,
            "propAWithStringNumberIndex", "stringIndexString", false);
        Expect("optional property exact index compatibility", checker.IsTypeAssignableToRelation,
            "aOptionalString", "stringIndexString",
            true);
        Expect("undefined union index compatibility", checker.IsTypeAssignableToRelation,
            "aStringOrUndefined", "stringIndexString",
            !checker.StrictNullChecks);

        Expect("required string to nullable union", checker.IsTypeAssignableToRelation,
            "aString", "aStringOrUndefined", true);
        Expect("undefined union to required property", checker.IsTypeAssignableToRelation,
            "aStringOrUndefined", "aString", !checker.StrictNullChecks);
        Expect("null union to required property", checker.IsTypeAssignableToRelation,
            "aStringOrNull", "aString", !checker.StrictNullChecks);
        Expect("required string to optional nullable", checker.IsTypeAssignableToRelation,
            "aString", "aOptionalStringOrNull", true);
        Expect("partial target adds optionality", checker.IsTypeAssignableToRelation,
            "aStringOrUndefined", "aPartialString", true);
        Expect("partial target rejects mismatched type", checker.IsTypeAssignableToRelation,
            "aNumber", "aPartialString", false);
        Expect("required nullable to optional nullable", checker.IsTypeAssignableToRelation,
            "aStringOrNull", "aOptionalStringOrNull", true);
        Expect("optional nullable rejects required nullable", checker.IsTypeAssignableToRelation,
            "aOptionalStringOrNull", "aStringOrNull", false);

        Expect("tuple finite values to rest", checker.IsTypeAssignableToRelation,
            "tupleStringNumberNumber", "tupleStringNumberRest", true);
        Expect("tuple leading rest trailing required", checker.IsTypeAssignableToRelation,
            "tupleRestNumberStringSource", "tupleRestNumberString", true);
        Expect("tuple leading rest mismatch", checker.IsTypeAssignableToRelation,
            "tupleRestNumberStringMismatch", "tupleRestNumberString", false);
        Expect("tuple-like object accepts", checker.IsTypeAssignableToRelation,
            "tupleLikeString", "tupleString", true);
        Expect("tuple-like object wrong length rejects", checker.IsTypeAssignableToRelation,
            "tupleLikeStringWrongLength", "tupleString", false);

        Expect("recursive object assignable", checker.IsTypeAssignableToRelation,
            "recursiveStringA", "recursiveStringB", true);
        Expect("recursive object identical", checker.IsTypeIdenticalTo,
            "recursiveStringA", "recursiveStringB", true);
        Expect("recursive object mismatch rejects", checker.IsTypeAssignableToRelation,
            "recursiveStringA", "recursiveNumber", false);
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
        Type aPartialString = MakeObject(
            checker,
            factory,
            arena,
            "aPartialString",
            [("a", checker.StringType!, false, false)]);
        checker.GetPropertyOfObjectType(aPartialString, "a")!.SetCheckFlags(
            CheckFlags.SyntheticProperty | CheckFlags.Partial);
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
        Type stringOrUndefined = checker.GetUnionType([checker.StringType!, checker.UndefinedType!]);
        Type stringOrNull = checker.GetUnionType([checker.StringType!, checker.NullType!]);
        Type aStringOrUndefined = MakeObject(
            checker,
            factory,
            arena,
            "aStringOrUndefined",
            [("a", stringOrUndefined, false, false)]);
        Type aStringOrNull = MakeObject(
            checker,
            factory,
            arena,
            "aStringOrNull",
            [("a", stringOrNull, false, false)]);
        Type stringOrNullForOptional = checker.GetUnionType([checker.StringType!, checker.NullType!]);
        Type aOptionalStringOrNull = MakeObject(
            checker,
            factory,
            arena,
            "aOptionalStringOrNull",
            [("a", stringOrNullForOptional, true, false)]);
        Type numberOneLiteral = checker.GetNumberLiteralType(new Number(1));
        Type numberTwoLiteral = checker.GetNumberLiteralType(new Number(2));
        Type numericPropertyString = MakeObject(
            checker,
            factory,
            arena,
            "numericPropertyString",
            [("0", checker.StringType!, false, false)]);
        Type tupleLikeString = MakeObject(
            checker,
            factory,
            arena,
            "tupleLikeString",
            [("0", checker.StringType!, false, false), ("length", numberOneLiteral, false, false)]);
        Type tupleLikeStringWrongLength = MakeObject(
            checker,
            factory,
            arena,
            "tupleLikeStringWrongLength",
            [("0", checker.StringType!, false, false), ("length", numberTwoLiteral, false, false)]);

        Type recursiveStringA = MakeObject(
            checker,
            factory,
            arena,
            "recursiveStringA",
            [("next", checker.StringType!, false, false)]);
        Type recursiveStringB = MakeObject(
            checker,
            factory,
            arena,
            "recursiveStringB",
            [("next", checker.StringType!, false, false)]);
        Type recursiveNumber = MakeObject(
            checker,
            factory,
            arena,
            "recursiveNumber",
            [("next", checker.NumberType!, false, false)]);
        checker.ValueSymbolLinks.Get(
            checker.GetPropertyOfObjectType(recursiveStringA, "next")!).ResolvedType = recursiveStringA;
        checker.ValueSymbolLinks.Get(
            checker.GetPropertyOfObjectType(recursiveStringB, "next")!).ResolvedType = recursiveStringB;

        Type stringIndexString = MakeObject(checker, factory, arena, "stringIndexString", []);
        Type stringIndexNumber = MakeObject(checker, factory, arena, "stringIndexNumber", []);
        Type stringIndexNumberReadonly = MakeObject(checker, factory, arena, "stringIndexNumberReadonly", []);
        Type stringIndexAny = MakeObject(checker, factory, arena, "stringIndexAny", []);
        Type numberIndexNumber = MakeObject(checker, factory, arena, "numberIndexNumber", []);
        Type numberIndexString = MakeObject(checker, factory, arena, "numberIndexString", []);
        Type numberIndexAny = MakeObject(checker, factory, arena, "numberIndexAny", []);
        Type bothIndexStringNumber = MakeObject(checker, factory, arena, "bothIndexStringNumber", []);
        Type bothIndexNumberString = MakeObject(checker, factory, arena, "bothIndexNumberString", []);
        Type propAWithStringNumberIndex = MakeObject(
            checker,
            factory,
            arena,
            "propAWithStringNumberIndex",
            [("a", checker.StringType!, false, false)]);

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
        Type tupleStringNumberNumber = MakeTuple(
            checker,
            [checker.StringType!, checker.NumberType!, checker.NumberType!],
            [ElementFlags.Required, ElementFlags.Required, ElementFlags.Required],
            isReadonly: false);
        Type tupleRestNumberString = MakeTuple(
            checker,
            [checker.NumberType!, checker.StringType!],
            [ElementFlags.Rest, ElementFlags.Required],
            isReadonly: false);
        Type tupleRestNumberStringSource = MakeTuple(
            checker,
            [checker.NumberType!, checker.NumberType!, checker.StringType!],
            [ElementFlags.Required, ElementFlags.Required, ElementFlags.Required],
            isReadonly: false);
        Type tupleRestNumberStringMismatch = MakeTuple(
            checker,
            [checker.BooleanType!, checker.StringType!],
            [ElementFlags.Required, ElementFlags.Required],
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
            ("aPartialString", aPartialString),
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
            ("aStringOrUndefined", aStringOrUndefined),
            ("aStringOrNull", aStringOrNull),
            ("aOptionalStringOrNull", aOptionalStringOrNull),
            ("numericPropertyString", numericPropertyString),
            ("tupleLikeString", tupleLikeString),
            ("tupleLikeStringWrongLength", tupleLikeStringWrongLength),
            ("recursiveStringA", recursiveStringA),
            ("recursiveStringB", recursiveStringB),
            ("recursiveNumber", recursiveNumber),
            ("stringIndexString", stringIndexString),
            ("stringIndexNumber", stringIndexNumber),
            ("stringIndexNumberReadonly", stringIndexNumberReadonly),
            ("stringIndexAny", stringIndexAny),
            ("numberIndexNumber", numberIndexNumber),
            ("numberIndexString", numberIndexString),
            ("numberIndexAny", numberIndexAny),
            ("bothIndexStringNumber", bothIndexStringNumber),
            ("bothIndexNumberString", bothIndexNumberString),
            ("propAWithStringNumberIndex", propAWithStringNumberIndex),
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
            ("tupleStringNumberNumber", tupleStringNumberNumber),
            ("tupleRestNumberString", tupleRestNumberString),
            ("tupleRestNumberStringSource", tupleRestNumberStringSource),
            ("tupleRestNumberStringMismatch", tupleRestNumberStringMismatch),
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
            return checker.GetUnionType([baseType, checker.UndefinedOrMissingType!]);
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

    private static void AttachStructuredIndexInfos(Checker checker, Dictionary<string, Type> scene)
    {
        void Attach(string name, (Type Key, Type Value, bool IsReadonly)[] specs)
        {
            Type type = scene[name];
            StructuredType data = checker.ResolveStructuredTypeMembers(type);
            var infos = new IndexInfo[specs.Length];
            for (int index = 0; index < specs.Length; index++)
            {
                infos[index] = IndexInfo.NewIndexInfo(
                    specs[index].Key,
                    specs[index].Value,
                    specs[index].IsReadonly,
                    declaration: null);
            }

            checker.SetStructuredTypeSignatures(data, null, null, infos);
        }

        Attach("stringIndexString", [(checker.StringType!, checker.StringType!, false)]);
        Attach("stringIndexNumber", [(checker.StringType!, checker.NumberType!, false)]);
        Attach("stringIndexNumberReadonly", [(checker.StringType!, checker.NumberType!, true)]);
        Attach("stringIndexAny", [(checker.StringType!, checker.AnyType!, false)]);
        Attach("numberIndexNumber", [(checker.NumberType!, checker.NumberType!, false)]);
        Attach("numberIndexString", [(checker.NumberType!, checker.StringType!, false)]);
        Attach("numberIndexAny", [(checker.NumberType!, checker.AnyType!, false)]);
        Attach("bothIndexStringNumber",
            [
                (checker.StringType!, checker.StringType!, false),
                (checker.NumberType!, checker.NumberType!, false),
            ]);
        Attach("bothIndexNumberString",
            [
                (checker.StringType!, checker.NumberType!, false),
                (checker.NumberType!, checker.StringType!, false),
            ]);
        Attach("propAWithStringNumberIndex", [(checker.StringType!, checker.NumberType!, false)]);
    }

    private static void AppendSignatureIdentityLines(List<string> lines)
    {
        var checker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        checker.InitializePrimitiveTypes();
        InitializeRelationApparentSentinels(checker);
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();
        Type signatureA = MakeObject(
            checker,
            factory,
            arena,
            "signatureA",
            [("a", checker.StringType!, false, false)]);
        Type signatureB = MakeObject(
            checker,
            factory,
            arena,
            "signatureB",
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
            checker.ResolveStructuredTypeMembers(signatureA),
            [firstSignature],
            null,
            null);
        checker.SetStructuredTypeSignatures(
            checker.ResolveStructuredTypeMembers(signatureB),
            [secondSignature],
            null,
            null);

        const string prefix = "relations.signatureIdentity";
        lines.Add(
            prefix + ".differentObjects\t" +
            FormatBool(checker.IsTypeIdenticalTo(signatureA, signatureB)));
        lines.Add(
            prefix + ".reverse\t" +
            FormatBool(checker.IsTypeIdenticalTo(signatureB, signatureA)));
        lines.Add(
            prefix + ".self\t" +
            FormatBool(checker.IsTypeIdenticalTo(signatureA, signatureA)));
    }

    private static void AppendObjectUnionRelationLines(List<string> lines)
    {
        var checker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        checker.InitializePrimitiveTypes();
        InitializeRelationApparentSentinels(checker);
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();
        Type objectWithA = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedA",
            [("a", checker.StringType!, false, false)]);
        Type objectUnion = checker.GetUnionType([objectWithA, checker.NullType!]);
        Type freshObject = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedFresh",
            [("a", checker.StringType!, false, false)],
            ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral);
        (string Name, Func<Type, Type, bool> Check)[] relations =
        [
            ("assignable", checker.IsTypeAssignableToRelation),
            ("identity", checker.IsTypeIdenticalTo),
            ("subtype", checker.IsTypeSubtypeOf),
            ("strictSubtype", checker.IsTypeStrictSubtypeOf),
            ("comparable", checker.IsTypeComparableTo),
        ];

        const string prefix = "relations.objectUnion";
        foreach ((string relationName, Func<Type, Type, bool> check) in relations)
        {
            lines.Add(
                $"{prefix}.{relationName}.freshToUnion\t{FormatBool(check(freshObject, objectUnion))}");
            lines.Add(
                $"{prefix}.{relationName}.unionToFresh\t{FormatBool(check(objectUnion, freshObject))}");
        }
    }

    private static void VerifyUnsupportedBranches()
    {
        var checker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        checker.InitializePrimitiveTypes();
        InitializeRelationApparentSentinels(checker);
        var factory = new NodeFactory();
        var arena = new SymbolExtraArena();
        Type objectWithA = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedA",
            [("a", checker.StringType!, false, false)]);
        Type typeParameter = checker.NewTypeParameter(null);
        Type template = checker.NewTemplateLiteralType([string.Empty, string.Empty], [checker.StringType!]);
        Type objectIntersection = checker.NewIntersectionType(ObjectFlags.None, [checker.StringType!, objectWithA]);
        Type interfaceObject = checker.NewObjectType(ObjectFlags.Interface, null);
        Type variadicTupleTarget = checker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Variadic)],
            isReadonly: false);
        Type protectedTarget = MakeObject(
            checker,
            factory,
            arena,
            "unsupportedProtected",
            [("a", checker.StringType!, false, false)]);
        checker.GetPropertyOfObjectType(protectedTarget, "a")!.SetCheckFlags(
            CheckFlags.SyntheticProperty | CheckFlags.ContainsProtected);

        ExpectUnsupported("protected property", () => checker.IsTypeAssignableToRelation(objectWithA, protectedTarget));
        ExpectUnsupported("object intersection", () => checker.IsTypeAssignableToRelation(objectIntersection, checker.StringType!));
        ExpectUnsupported("interface object", () => checker.IsTypeAssignableToRelation(interfaceObject, checker.StringType!));
        ExpectUnsupported("variadic tuple", () => checker.IsTypeAssignableToRelation(variadicTupleTarget, checker.NeverType!));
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

    private static void InitializeRelationApparentSentinels(Checker checker)
    {
        Type sentinel = checker.AnyType!;
        checker.GlobalObjectType = sentinel;
        checker.GlobalStringType = sentinel;
        checker.GlobalNumberType = sentinel;
        checker.GlobalBigIntType = sentinel;
        checker.GlobalBooleanType = sentinel;
        checker.GlobalESSymbolType = sentinel;
        checker.EmptyObjectType = sentinel;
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
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "elaboration_fixtures.json"),
                JsonSerializer.Serialize(
                    ElaborationFixtures,
                    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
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
            "context"
            "encoding/json"
            "fmt"
            "os"
            "strings"
            "time"

            "github.com/microsoft/TypeScript/tsc/internal/ast"
            "github.com/microsoft/TypeScript/tsc/internal/checker"
            "github.com/microsoft/TypeScript/tsc/internal/compiler"
            "github.com/microsoft/TypeScript/tsc/internal/core"
            "github.com/microsoft/TypeScript/tsc/internal/tsoptions"
            "github.com/microsoft/TypeScript/tsc/internal/tspath"
            "github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
        )

        const (
            sourceFileName = "/__checkrelations__/src/main.ts"
            configFileName = "/__checkrelations__/src/main.ts.tscsconfig.json"
            configText = "{\n" +
                "  \"compilerOptions\": {\n" +
                "    \"noLib\": true,\n" +
                "    \"strict\": true,\n" +
                "    \"target\": \"es2022\",\n" +
                "    \"module\": \"esnext\",\n" +
                "    \"moduleResolution\": \"bundler\",\n" +
                "    \"types\": []\n" +
                "  },\n" +
                "  \"files\": [\"main.ts\"]\n" +
                "}\n"
        )

        type elaborationFixture struct {
            ID     string `json:"id"`
            Source string `json:"source"`
        }

        func main() {
            lines, err := checker.RunCheckerRelationsOracle()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            elaborationLines, err := runElaborations()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            lines = append(lines, elaborationLines...)
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }

        func runElaborations() ([]string, error) {
            data, err := os.ReadFile("elaboration_fixtures.json")
            if err != nil {
                return nil, err
            }
            var fixtures []elaborationFixture
            if err := json.Unmarshal(data, &fixtures); err != nil {
                return nil, err
            }
            result := make([]string, 0)
            for _, fixture := range fixtures {
                fixtureLines, err := runElaboration(fixture)
                if err != nil {
                    return nil, fmt.Errorf("elaboration %s: %w", fixture.ID, err)
                }
                result = append(result, fixtureLines...)
            }
            return result, nil
        }

        func runElaboration(fixture elaborationFixture) ([]string, error) {
            fs := vfstest.FromMap(map[string]any{
                configFileName: configText,
                sourceFileName: fixture.Source,
            }, tspath.CaseSensitive)
            parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
                tspath.RootedFilePath(configFileName),
                nil,
                nil,
                tsoptions.NewDefaultParseConfigHost(fs),
                nil,
            )
            if parsed == nil || len(readErrors) != 0 {
                return nil, fmt.Errorf("configuration could not be read")
            }
            if configDiagnostics := parsed.GetConfigFileParsingDiagnostics(); len(configDiagnostics) != 0 {
                return nil, fmt.Errorf("configuration diagnostics: %s", configDiagnostics[0].String())
            }

            ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
            defer cancel()
            host := compiler.NewCompilerHost(fs, "/", nil, nil, nil)
            program, err := compiler.NewProgram(ctx, compiler.ProgramOptions{
                ProgramConfig: compiler.ProgramConfig{
                    Config:         parsed,
                    SingleThreaded: core.TSTrue,
                },
                ProgramHosts: compiler.ProgramHosts{
                    Host: host,
                },
            })
            if err != nil {
                return nil, err
            }
            file := program.GetSourceFile(tspath.RootedFilePath(sourceFileName))
            if file == nil {
                return nil, fmt.Errorf("program did not load the in-memory source file")
            }
            diagnostics := program.GetSemanticDiagnostics(ctx, file)
            if err := ctx.Err(); err != nil {
                return nil, err
            }

            lines := []string{
                fmt.Sprintf("elaboration.%s.assignable\t%t", fixture.ID, len(diagnostics) == 0),
                fmt.Sprintf("elaboration.%s.elaborated\t%t", fixture.ID, len(diagnostics) != 0),
                fmt.Sprintf("elaboration.%s.diagCount\t%d", fixture.ID, len(diagnostics)),
            }
            for index, diagnostic := range diagnostics {
                appendGoDiagnostic(&lines, fmt.Sprintf("elaboration.%s.diag.%d", fixture.ID, index), diagnostic)
            }
            return lines, nil
        }

        func appendGoDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic) {
            *lines = append(*lines,
                fmt.Sprintf("%s.code\t%d", prefix, diagnostic.Code()),
                fmt.Sprintf("%s.category\t%d", prefix, int32(diagnostic.Category())),
                fmt.Sprintf("%s.pos\t%d", prefix, diagnostic.Pos()),
                fmt.Sprintf("%s.end\t%d", prefix, diagnostic.End()),
                fmt.Sprintf("%s.message\t%s", prefix, escapeField(diagnostic.String())),
            )
            related := diagnostic.RelatedInformation()
            *lines = append(*lines, fmt.Sprintf("%s.relatedCount\t%d", prefix, len(related)))
            for index, item := range related {
                itemPrefix := fmt.Sprintf("%s.related.%d", prefix, index)
                *lines = append(*lines,
                    fmt.Sprintf("%s.code\t%d", itemPrefix, item.Code()),
                    fmt.Sprintf("%s.category\t%d", itemPrefix, int32(item.Category())),
                    fmt.Sprintf("%s.pos\t%d", itemPrefix, item.Pos()),
                    fmt.Sprintf("%s.end\t%d", itemPrefix, item.End()),
                    fmt.Sprintf("%s.message\t%s", itemPrefix, escapeField(item.String())),
                )
            }
            chain := diagnostic.MessageChain()
            *lines = append(*lines, fmt.Sprintf("%s.chainCount\t%d", prefix, len(chain)))
            for index, item := range chain {
                appendGoChainDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item)
            }
        }

        func appendGoChainDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic) {
            *lines = append(*lines,
                fmt.Sprintf("%s.code\t%d", prefix, diagnostic.Code()),
                fmt.Sprintf("%s.category\t%d", prefix, int32(diagnostic.Category())),
                fmt.Sprintf("%s.pos\t%d", prefix, diagnostic.Pos()),
                fmt.Sprintf("%s.end\t%d", prefix, diagnostic.End()),
                fmt.Sprintf("%s.message\t%s", prefix, escapeField(diagnostic.String())),
            )
            chain := diagnostic.MessageChain()
            *lines = append(*lines, fmt.Sprintf("%s.chainCount\t%d", prefix, len(chain)))
            for index, item := range chain {
                appendGoChainDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item)
            }
        }

        func escapeField(value string) string {
            return strings.NewReplacer("\\", "\\\\", "\t", "\\t", "\r", "\\r", "\n", "\\n").Replace(value)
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
