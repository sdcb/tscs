// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, relater.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for the
// Checker/ObjectLiterals slice over the real TypeScriptCS.Core project.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Checking;
using TypeScriptCS.TsPath;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckLiteralObjVerifier;

internal static class Program
{
    private sealed record Fixture(
        string Key,
        string Source,
        int ObjectIndex,
        string Relation = "",
        bool Deferred = false,
        bool StrictOnly = false);

    private sealed record OracleRequest(
        string Key,
        string Source,
        int Index,
        bool Strict,
        string Relation,
        bool Deferred);

    private static readonly Fixture[] Fixtures =
    [
        new(
            "props.basic",
            "const value = { a: 1, b: \"text\", c: true, d: 42n };",
            0),
        new(
            "props.expressions",
            "const value = { a: -0, b: null, c: 1 + 2, d: \"é😀\", e: false };",
            0),
        new(
            "props.shorthandNumeric",
            "let x: number = 1; const value = { x };",
            0),
        new(
            "props.shorthandNullable",
            "let x: number | undefined = 1; const value = { x };",
            0),
        new(
            "props.shorthandLiteral",
            "let x: \"a\" | \"b\" = \"a\"; const value = { x };",
            0),
        new(
            "props.nested",
            "const value = { outer: { inner: \"keep\", n: 3 } };",
            0),
        new(
            "props.const",
            "const value = { a: \"keep\", b: 1, nested: { c: true } } as const;",
            0),
        new(
            "props.typeAssertion",
            "const value = { a: 1 as number };",
            0),
        new(
            "props.arrayConst",
            "const value = [{ a: \"keep\", nested: { b: 1 } }] as const;",
            0),
        new(
            "props.computedLiterals",
            "const value = { [\"a\"]: 1, [2]: \"n\" };",
            0),
        new(
            "props.computedIdentifier",
            "const key: \"a\" = \"a\"; const value = { [key]: 1 };",
            0),
        new(
            "props.computedWide",
            "const value = { [`${true ? \"a\" : \"b\"}`]: 1, static: true };",
            0),
        new(
            "props.contextDynamicComputed",
            "interface Target { [key: string]: number } let key: string = \"a\"; " +
            "const value: Target = { [key]: 1 };",
            0),
        new(
            "props.spread",
            "const value = { c: true, ...{ a: 1, b: \"x\" }, b: \"override\" };",
            0),
        new(
            "props.spreadOverride",
            "const value = { a: 1, ...{ a: 2 } };",
            0),
        new(
            "props.context",
            "interface Target { a: \"keep\"; b: string; n?: number; } " +
            "const value: Target = { a: \"keep\", b: \"wide\", n: 5 };",
            0),
        new(
            "props.contextObject",
            "const value: object = { a: 1 };",
            0),
        new(
            "context.discriminatedProperties",
            "interface Alpha { tag: \"alpha\"; payload: \"ok\"; } " +
            "interface Beta { tag: \"beta\"; payload: \"bad\"; } " +
            "type Choice = Alpha | Beta; " +
            "const value: Choice = { tag: \"alpha\", payload: \"ok\" };",
            0),
        new(
            "context.discriminatedShorthand",
            "interface Alpha { tag: \"alpha\"; payload: \"ok\"; } " +
            "interface Beta { tag: \"beta\"; payload: \"bad\"; } " +
            "type Choice = Alpha | Beta; const tag: \"alpha\" = \"alpha\"; " +
            "const value: Choice = { tag, payload: \"ok\" };",
            0),
        new(
            "context.discriminatedOptionalValid",
            "interface Alpha { tag?: \"alpha\"; payload?: \"ok\"; } " +
            "interface Beta { tag: \"beta\"; payload?: \"bad\"; } " +
            "type Choice = Alpha | Beta; " +
            "const value: Choice = { payload: \"ok\" };",
            0,
            StrictOnly: true),
        new(
            "context.discriminatedOptionalInvalid",
            "interface Alpha { tag?: \"alpha\"; payload?: \"ok\"; } " +
            "interface Beta { tag: \"beta\"; payload?: \"bad\"; } " +
            "type Choice = Alpha | Beta; " +
            "const value: Choice = { payload: \"wrong\" };",
            0,
            StrictOnly: true),
        new(
            "props.empty",
            "const value = {};",
            0),
        new(
            "props.duplicate",
            "/*中文😀*/ const value = { a: 1, a: 2 };",
            0),
        new(
            "props.match",
            "const value = { a: 1 };",
            0,
            "match"),
        new(
            "props.excess",
            "const value = { a: 1, extra: \"x\" };",
            0,
            "excess"),
        new(
            "props.regularRelation",
            "const value = { a: 1, extra: \"x\" };",
            0,
            "regular"),
        new(
            "props.indexRelation",
            "const value = { a: 1, extra: \"x\" };",
            0,
            "index"),
        new(
            "props.emptyRelation",
            "const value = { a: 1, extra: \"x\" };",
            0,
            "empty"),
        new(
            "members.methodExplicit",
            "const value = { add(left: number, right: number): number { return left + right; } };",
            0,
            Deferred: true),
        new(
            "members.methodInferred",
            "const value = { answer() { return 42; } };",
            0,
            Deferred: true),
        new(
            "members.methodContextual",
            "interface Target { format(value: number): string; } " +
            "const value: Target = { format(value) { return \"ok\"; } };",
            0,
            Deferred: true),
        new(
            "members.methodComputed",
            "const value = { [\"add\"](a: number, b: number): number { return a + b; } };",
            0,
            Deferred: true),
        new(
            "members.getterExplicit",
            "const value = { get answer(): number { return 42; } };",
            0,
            Deferred: true),
        new(
            "members.getterInferred",
            "const value = { get answer() { return 42; } };",
            0,
            Deferred: true),
        new(
            "members.accessorPair",
            "const value = { get answer(): number { return 42; }, set answer(value: number) {} };",
            0,
            Deferred: true),
        new(
            "members.getterMissingReturn",
            "const value = { get answer() {} };",
            0,
            Deferred: true),
        new(
            "members.methodReturnError",
            "const value = { answer(): number { return \"bad\"; } };",
            0,
            Deferred: true),
        new(
            "members.methodIfBody",
            "const value = { sign(input: number): number { if (input < 0) { return -1; } return 1; } };",
            0,
            Deferred: true),
        new(
            "members.methodReturnsLiteral",
            "const value = { make() { return { a: 1 }; } };",
            0,
            Deferred: true),
        new(
            "members.getterReturnsLiteral",
            "const value = { get child() { return { a: 1 }; } };",
            0,
            Deferred: true),
        new(
            "members.methodGenericReturn",
            "const value = { identity<T>(input: T): T { return input; } };",
            0,
            Deferred: true),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            (List<string> expected, List<OracleRequest> requests) = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal, requests);
            Compare(expected, actual);
            int programScenes = VerifyProgramScenes();
            int unsupported = VerifyUnsupportedPaths();

            Console.WriteLine(
                $"PASS check literal object: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover real parsed and bound object literals, property " +
                "initialization, nested literals, const contexts, computed names and index infos, " +
                "spread composition and overrides, contextual typing, fresh-to-regular identity, " +
                "non-const type assertions, grammar diagnostics with UTF-8 ranges, and " +
                "excess-property relation outcomes, including generic method return narrowing; " +
                $"critical C# semantics and {programScenes.ToString(CultureInfo.InvariantCulture)} " +
                "real-Program scene outcomes are asserted directly; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unsupported paths fail explicitly.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static (List<string> Lines, List<OracleRequest> Requests) BuildExpected()
    {
        var lines = new List<string>();
        var requests = new List<OracleRequest>();
        foreach (bool strict in new[] { false, true })
        {
            string mode = strict ? "strict" : "loose";
            foreach (Fixture fixture in Fixtures)
            {
                if (fixture.StrictOnly && !strict)
                {
                    continue;
                }

                string prefix = mode + "." + fixture.Key;
                lines.AddRange(RunFixture(prefix, fixture, strict));
                requests.Add(new OracleRequest(
                    prefix,
                    fixture.Source,
                    fixture.ObjectIndex,
                    strict,
                    fixture.Relation,
                    fixture.Deferred));
            }
        }

        return (lines, requests);
    }

    private static List<string> RunFixture(string prefix, Fixture fixture, bool strict)
    {
        var lines = new List<string>();
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? "<nil>",
            };
            lines.Add(prefix + "." + key + "\t" + text);
        }

        SourceFile file = ParseAndBind(fixture.Source);
        Checker checker = NewChecker(strict, file);
        Node node = FindObjectLiteral(file, fixture.ObjectIndex);
        CheckerType result = checker.CheckExpression(node);
        checker.ProduceDeferredDiagnostics();
        Emit("type", DescribeType(result));
        Emit("typeCount", checker.TypeCount);
        Emit("emptyIdentity", checker.EmptyObjectType is not null);

        Symbol[]? properties = checker.GetPropertiesOfType(result);
        Emit("properties.names", DescribeNames(properties));
        Emit("properties.count", properties?.Length ?? 0);
        if (properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol property = properties[index];
                string item = "property." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".name", Hex(property.Name()));
                Emit(item + ".flags", (uint)property.Flags());
                Emit(item + ".checkFlags", (uint)property.CheckFlags());
                CheckerType propertyType = (property.Flags() & SymbolFlags.Accessor) != 0
                    ? checker.GetTypeOfSymbolForObjectLiteral(property)
                    : checker.GetTypeOfSymbol(property);
                Emit(item + ".type", DescribeType(propertyType));
                Emit(item + ".fresh", Checker.IsFreshLiteralType(propertyType));
                Signature[]? callSignatures = checker.GetSignaturesOfType(
                    propertyType,
                    SignatureKind.Call);
                Emit(item + ".call.count", callSignatures?.Length ?? 0);
                if (callSignatures is not null)
                {
                    for (int callIndex = 0; callIndex < callSignatures.Length; callIndex++)
                    {
                        Signature call = callSignatures[callIndex];
                        string callItem = item + ".call." + callIndex.ToString(CultureInfo.InvariantCulture);
                        Emit(callItem + ".id", call.IdValue.Value);
                        Emit(callItem + ".minArgs", call.MinArgumentCount());
                        Emit(callItem + ".typeParameterCount", call.TypeParameters()?.Length ?? 0);
                        Emit(callItem + ".thisParameter", call.ThisParameter() is not null);
                        Symbol[] parameters = call.Parameters() ?? [];
                        Emit(callItem + ".parameterCount", parameters.Length);
                        for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                        {
                            Emit(
                                callItem + ".parameter." + parameterIndex.ToString(CultureInfo.InvariantCulture) + ".type",
                                DescribeType(checker.GetTypeOfSymbol(parameters[parameterIndex])));
                        }

                        Emit(
                            callItem + ".return",
                            DescribeType(checker.GetReturnTypeOfSignature(call)));
                    }
                }
                Node? declaration = property.ValueDeclaration();
                if (declaration is null)
                {
                    Emit(item + ".declaration", "<nil>");
                    Emit(item + ".targetIdentity", false);
                }
                else
                {
                    Emit(
                        item + ".declaration",
                        $"kind={(byte)declaration.Kind};pos={declaration.Pos()};end={declaration.End()}");
                    Symbol? declarationSymbol = NodeAccessors.DeclarationData(declaration)?.Symbol;
                    Emit(
                        item + ".targetIdentity",
                        ReferenceEquals(
                            checker.ValueSymbolLinks.Get(property).Target,
                            declarationSymbol));
                }

                Emit(
                    item + ".nameType",
                    DescribeType(checker.ValueSymbolLinks.Get(property).GetNameType()));
            }
        }

        IndexInfo[]? indexInfos = checker.GetIndexInfosOfType(result);
        Emit("index.null", indexInfos is null);
        if (indexInfos is not null)
        {
            Emit("index.count", indexInfos.Length);
            for (int index = 0; index < indexInfos.Length; index++)
            {
                IndexInfo info = indexInfos[index];
                string item = "index." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".key", DescribeType(info.KeyTypeData!));
                Emit(item + ".value", DescribeType(info.ValueTypeData!));
                Emit(item + ".readonly", info.IsReadonlyData);
                Emit(item + ".components", info.Components?.Length ?? 0);
            }
        }

        CheckerType regular = checker.GetRegularTypeOfObjectLiteral(result);
        Emit("regular.type", DescribeType(regular));
        Emit("regular.distinct", !ReferenceEquals(regular, result));
        Emit(
            "regular.repeatIdentity",
            ReferenceEquals(regular, checker.GetRegularTypeOfObjectLiteral(result)));
        Symbol[]? regularProperties = checker.GetPropertiesOfType(regular);
        Emit("regular.properties.names", DescribeNames(regularProperties));
        if (regularProperties is not null)
        {
            for (int index = 0; index < regularProperties.Length; index++)
            {
                Symbol regularProperty = regularProperties[index];
                CheckerType propertyType = (regularProperty.Flags() & SymbolFlags.Accessor) != 0
                    ? checker.GetTypeOfSymbolForObjectLiteral(regularProperty)
                    : checker.GetTypeOfSymbol(regularProperty);
                Emit("regular.property." + index.ToString(CultureInfo.InvariantCulture) + ".type", DescribeType(propertyType));
                Emit(
                    "regular.property." + index.ToString(CultureInfo.InvariantCulture) + ".fresh",
                    (propertyType.Flags() & TypeFlags.Object) != 0 &&
                    (propertyType.ObjectFlags() & ObjectFlags.FreshLiteral) != 0);
            }
        }

        Emit("typeCount.afterRegular", checker.TypeCount);
        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics() ?? [];
        AppendDiagnostics(lines, prefix + ".diagnostics", diagnostics);
        VerifyFixtureSemantics(
            fixture,
            strict,
            checker,
            node,
            result,
            regular,
            properties,
            indexInfos,
            diagnostics);

        if (fixture.Relation.Length != 0)
        {
            (bool hasExcess, bool assignable) = RunRelation(checker, result, fixture.Relation, Emit);
            VerifyRelationSemantics(fixture.Relation, hasExcess, assignable);
        }

        return lines;
    }

    private static (bool HasExcess, bool Assignable) RunRelation(
        Checker checker,
        CheckerType result,
        string relation,
        Action<string, object?> emit)
    {
        CheckerType target;
        bool hasExcess;
        bool assignable;
        switch (relation)
        {
            case "excess":
            case "match":
            case "index":
            case "empty":
            {
                SymbolTable? members = null;
                if (relation != "empty")
                {
                    Symbol property = checker.NewSymbol(SymbolFlags.Property, "a");
                    checker.ValueSymbolLinks.Get(property).ResolvedType = checker.NumberType;
                    members = SymbolTable.NewSymbolTableWithCapacity(1);
                    members.Set("a", property);
                }

                IndexInfo[]? indexInfos = relation == "index"
                    ? [IndexInfo.NewIndexInfo(checker.StringType!, checker.AnyType!, isReadonly: false, declaration: null)]
                    : null;
                target = relation == "empty"
                    ? checker.EmptyObjectType!
                    : checker.NewAnonymousType(null, members, null, null, indexInfos);
                hasExcess = checker.HasExcessPropertiesForRelation(
                    result,
                    target,
                    checker.AssignableRelation,
                    reportErrors: false);
                assignable = checker.IsTypeAssignableTo(result, target);
                break;
            }
            case "regular":
            {
                CheckerType regularSource = checker.GetRegularTypeOfObjectLiteral(result);
                Symbol property = checker.NewSymbol(SymbolFlags.Property, "a");
                checker.ValueSymbolLinks.Get(property).ResolvedType = checker.NumberType;
                SymbolTable members = SymbolTable.NewSymbolTableWithCapacity(1);
                members.Set("a", property);
                target = checker.NewAnonymousType(null, members, null, null, null);
                hasExcess = checker.HasExcessPropertiesForRelation(
                    regularSource,
                    target,
                    checker.AssignableRelation,
                    reportErrors: false);
                assignable = checker.IsTypeAssignableTo(regularSource, target);
                break;
            }
            default:
                throw new InvalidOperationException("Unknown relation: " + relation);
        }

        emit("relation.target", DescribeType(target));
        emit("relation.hasExcess", hasExcess);
        emit("relation.assignable", assignable);
        emit("relation.typeCount", checker.TypeCount);
        return (hasExcess, assignable);
    }

    private static void VerifyFixtureSemantics(
        Fixture fixture,
        bool strict,
        Checker checker,
        Node node,
        CheckerType result,
        CheckerType regular,
        Symbol[]? properties,
        IndexInfo[]? indexInfos,
        Diagnostic[] diagnostics)
    {
        static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException("Semantic assertion failed: " + message);
            }
        }

        static Symbol Property(Symbol[]? symbols, string name)
        {
            Symbol? found = symbols?.FirstOrDefault(symbol => symbol.Name() == name);
            return found ?? throw new InvalidDataException(
                $"Expected object literal property '{name}' was not present.");
        }

        static Signature SingleCall(Checker checker, Symbol property)
        {
            CheckerType propertyType = (property.Flags() & SymbolFlags.Accessor) != 0
                ? checker.GetTypeOfSymbolForObjectLiteral(property)
                : checker.GetTypeOfSymbol(property);
            Signature[] calls = checker.GetSignaturesOfType(propertyType, SignatureKind.Call) ?? [];
            return calls.Length == 1
                ? calls[0]
                : throw new InvalidDataException(
                    $"Expected one call signature for '{property.Name()}', observed {calls.Length}.");
        }

        bool isObjectLiteral = (result.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0;
        bool isFresh = (result.ObjectFlags() & ObjectFlags.FreshLiteral) != 0;
        bool regularFresh = (regular.ObjectFlags() & ObjectFlags.FreshLiteral) != 0;
        Require(
            ReferenceEquals(regular, checker.GetRegularTypeOfObjectLiteral(result)) &&
            ReferenceEquals(regular, checker.GetRegularTypeOfObjectLiteralCore(result)),
            "GetRegularTypeOfObjectLiteral delegates to the object-literal core");

        switch (fixture.Key)
        {
            case "props.basic":
                Require(isObjectLiteral && isFresh, "basic literal flags");
                Require(!regularFresh && (regular.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0,
                    "regular object literal flags");
                Require(properties is { Length: 4 }, "basic property count");
                Require(Property(properties, "a").Name() == "a" &&
                        checker.GetTypeOfSymbol(Property(properties, "a")) == checker.NumberType,
                    "widened number property");
                Require(checker.GetTypeOfSymbol(Property(properties, "b")) == checker.StringType,
                    "widened string property");
                Require(checker.GetTypeOfSymbol(Property(properties, "c")) == checker.BooleanType,
                    "widened boolean property");
                Require(checker.GetTypeOfSymbol(Property(properties, "d")) == checker.BigIntType,
                    "widened bigint property");
                break;

            case "props.expressions":
                Require(properties is { Length: 5 }, "expression property count");
                Require(checker.GetTypeOfSymbol(Property(properties, "a")) == checker.NumberType,
                    "unary negative zero widens to number");
                Require((checker.GetTypeOfSymbol(Property(properties, "b")).Flags() & TypeFlags.Null) != 0,
                    "null keeps its null type");
                Require(checker.GetTypeOfSymbol(Property(properties, "c")) == checker.NumberType,
                    "binary addition returns number");
                Require(checker.GetTypeOfSymbol(Property(properties, "d")) == checker.StringType,
                    "unicode string widens to string");
                Require(checker.GetTypeOfSymbol(Property(properties, "e")) == checker.BooleanType,
                    "boolean literal widens to boolean");
                break;

            case "props.shorthandNumeric":
                Require(isObjectLiteral && isFresh && properties is { Length: 1 },
                    "numeric shorthand object literal shape");
                Require(Property(properties, "x").ValueDeclaration()?.Kind == Kind.ShorthandPropertyAssignment,
                    "numeric shorthand preserves the shorthand declaration");
                Require(checker.GetTypeOfSymbol(Property(properties, "x")) == checker.NumberType,
                    "numeric shorthand checks the identifier reference");
                break;

            case "props.shorthandNullable":
                Require(isObjectLiteral && isFresh && properties is { Length: 1 },
                    "nullable shorthand object literal shape");
                Require(checker.GetTypeOfSymbol(Property(properties, "x")) == checker.NumberType,
                    "nullable shorthand narrows through its identifier initializer");
                break;

            case "props.shorthandLiteral":
                Require(isObjectLiteral && isFresh && properties is { Length: 1 },
                    "literal shorthand object literal shape");
                CheckerType shorthandLiteralType = checker.GetTypeOfSymbol(Property(properties, "x"));
                Require((shorthandLiteralType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(shorthandLiteralType) == "a" &&
                        !Checker.IsFreshLiteralType(shorthandLiteralType),
                    "literal shorthand narrows to the regular matching union constituent");
                break;

            case "props.computedIdentifier":
                Require(isObjectLiteral && isFresh && properties is { Length: 1 },
                    "identifier computed object literal shape");
                Symbol computedIdentifierProperty = properties![0];
                Require(computedIdentifierProperty.Name() == "a" &&
                        (computedIdentifierProperty.CheckFlags() & CheckFlags.Late) != 0,
                    "identifier computed name resolves to a late-bound property");
                CheckerType? computedIdentifierNameType =
                    checker.ValueSymbolLinks.Get(computedIdentifierProperty).GetNameType();
                Require(computedIdentifierNameType is not null &&
                        (computedIdentifierNameType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(computedIdentifierNameType) == "a",
                    "identifier computed name records its literal name type");
                Require(checker.GetTypeOfSymbol(computedIdentifierProperty) == checker.NumberType,
                    "identifier computed property value type");
                break;

            case "props.nested":
                CheckerType nested = checker.GetTypeOfSymbol(Property(properties, "outer"));
                Require((nested.ObjectFlags() & (ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral)) ==
                        (ObjectFlags.ObjectLiteral | ObjectFlags.FreshLiteral),
                    "nested literal remains a fresh object literal");
                CheckerType regularNested = checker.GetTypeOfSymbol(
                    Property(checker.GetPropertiesOfType(regular), "outer"));
                Require((regularNested.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0 &&
                        (regularNested.ObjectFlags() & ObjectFlags.FreshLiteral) == 0,
                    "regularization recurses through nested literal properties");
                break;

            case "props.const":
                Require(isFresh, "const object remains fresh");
                Symbol constA = Property(properties, "a");
                Require((constA.CheckFlags() & CheckFlags.Readonly) != 0, "const property readonly flag");
                Require((checker.GetTypeOfSymbol(constA).Flags() & TypeFlags.StringLiteral) != 0 &&
                        !Checker.IsFreshLiteralType(checker.GetTypeOfSymbol(constA)),
                    "const string literal stays literal and regular");
                CheckerType constNested = checker.GetTypeOfSymbol(Property(properties, "nested"));
                Symbol nestedC = Property(checker.GetPropertiesOfType(constNested), "c");
                Require((nestedC.CheckFlags() & CheckFlags.Readonly) != 0,
                    "nested const property is readonly");
                break;

            case "props.typeAssertion":
                Require(isObjectLiteral && isFresh && properties is { Length: 1 } &&
                        diagnostics.Length == 0,
                    "non-const type assertion preserves the fresh object literal shape");
                Require(checker.GetTypeOfSymbol(Property(properties, "a")) == checker.NumberType,
                    "non-const type assertion resolves its asserted property type");
                break;

            case "props.arrayConst":
                Require(isFresh, "const object inside array remains fresh");
                Symbol arrayConstA = Property(properties, "a");
                Require((arrayConstA.CheckFlags() & CheckFlags.Readonly) != 0,
                    "array-propagated const property is readonly");
                CheckerType arrayConstLiteral = checker.GetTypeOfSymbol(arrayConstA);
                Require((arrayConstLiteral.Flags() & TypeFlags.StringLiteral) != 0 &&
                        !Checker.IsFreshLiteralType(arrayConstLiteral) &&
                        Checker.GetStringLiteralValue(arrayConstLiteral) == "keep",
                    "array-propagated const string stays literal and regular");
                CheckerType arrayConstNested = checker.GetTypeOfSymbol(Property(properties, "nested"));
                CheckerType arrayConstB = checker.GetTypeOfSymbol(Property(checker.GetPropertiesOfType(arrayConstNested), "b"));
                Require((arrayConstB.Flags() & TypeFlags.NumberLiteral) != 0 &&
                        !Checker.IsFreshLiteralType(arrayConstB),
                    "nested array-propagated const number stays literal");
                break;

            case "props.computedLiterals":
                Require(properties is { Length: 2 }, "computed literal property count");
                Symbol[] computedProperties = properties is { Length: 2 }
                    ? properties
                    : throw new InvalidDataException("Missing computed literal properties.");
                Require(computedProperties[0].Name() == "a" && computedProperties[1].Name() == "2",
                    "computed literal names");
                Require(computedProperties.All(property => (property.CheckFlags() & CheckFlags.Late) != 0),
                    "usable computed property names carry the late flag");
                break;

            case "props.computedWide":
                Require(indexInfos is { Length: 1 }, "wide computed string index count");
                IndexInfo computedIndex = indexInfos is { Length: 1 }
                    ? indexInfos[0]
                    : throw new InvalidDataException("Missing wide computed index info.");
                Require(ReferenceEquals(computedIndex.KeyTypeData, checker.StringType),
                    "wide computed index key is string");
                Require(computedIndex.Components is { Length: 1 },
                    "wide computed index records its component declaration");
                CheckerType indexValue = computedIndex.ValueTypeData!;
                CheckerType[] indexConstituents = indexValue.Types() ?? [];
                Require(indexConstituents.Length == 3 &&
                        indexConstituents.Any(type => ReferenceEquals(type, checker.NumberType)) &&
                        indexConstituents.Count(type => (type.Flags() & TypeFlags.BooleanLiteral) != 0) == 2,
                    "wide computed index value merges number and boolean properties");
                break;

            case "props.spread":
                Require((result.ObjectFlags() & ObjectFlags.ContainsSpread) != 0,
                    "spread object carries ContainsSpread");
                Require(properties is { Length: 3 } &&
                        properties.All(property => property.Name() is "a" or "b" or "c"),
                    "spread property names");
                Require(checker.GetTypeOfSymbol(Property(properties, "b")) == checker.StringType,
                    "right-hand property overrides spread property");
                break;

            case "props.spreadOverride":
                if (strict)
                {
                    Require(diagnostics.Length == 1 && diagnostics[0].Code() == 2783,
                        "strict spread override emits TS2783");
                    Require(diagnostics[0].RelatedInformation() is { Length: 1 } related &&
                            related[0].Code() == 2785,
                        "spread override includes TS2785 related information");
                }
                else
                {
                    Require(diagnostics.Length == 0, "loose spread override has no all-properties table diagnostic");
                }
                break;

            case "props.context":
                CheckerType contextualA = checker.GetTypeOfSymbol(Property(properties, "a"));
                Require((contextualA.Flags() & TypeFlags.StringLiteral) != 0 &&
                        !Checker.IsFreshLiteralType(contextualA) &&
                        Checker.GetStringLiteralValue(contextualA) == "keep",
                    "contextual literal preserves regular literal property type");
                Require(checker.GetTypeOfSymbol(Property(properties, "b")) == checker.StringType,
                    "contextual primitive widens string property");
                Require(checker.GetTypeOfSymbol(Property(properties, "n")) == checker.NumberType,
                    "contextual optional primitive widens number property");
                break;

            case "props.contextObject":
                Require((result.ObjectFlags() & ObjectFlags.JSLiteral) == 0,
                    "contextually typed literal is not a JS literal");
                Require(checker.GetTypeOfSymbol(Property(properties, "a")) == checker.NumberType,
                    "object contextual type still widens numeric property");
                break;

            case "context.discriminatedProperties":
            case "context.discriminatedShorthand":
            {
                Require(properties is { Length: 2 } && diagnostics.Length == 0,
                    "discriminated union literal has both properties and no diagnostics");
                CheckerType? selected = checker.GetApparentTypeOfContextualType(node, ContextFlags.None);
                Require(selected?.Symbol()?.Name() == "Alpha",
                    "discriminant property selects the Alpha contextual constituent");
                CheckerType tagType = checker.GetTypeOfSymbol(Property(properties, "tag"));
                Require((tagType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(tagType) == "alpha" &&
                        !Checker.IsFreshLiteralType(tagType),
                    "discriminant property preserves the selected regular literal type");
                CheckerType payloadType = checker.GetTypeOfSymbol(Property(properties, "payload"));
                Require((payloadType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(payloadType) == "ok" &&
                        !Checker.IsFreshLiteralType(payloadType),
                    "discriminated payload preserves Alpha's contextual literal");
                break;
            }

            case "context.discriminatedOptionalValid":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "omitted optional discriminant chooses Alpha without diagnostics");
                CheckerType? selected = checker.GetApparentTypeOfContextualType(node, ContextFlags.None);
                Require(selected?.Symbol()?.Name() == "Alpha",
                    "omitted optional discriminant selects the Alpha contextual constituent");
                CheckerType payloadType = checker.GetTypeOfSymbol(Property(properties, "payload"));
                Require((payloadType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(payloadType) == "ok" &&
                        !Checker.IsFreshLiteralType(payloadType),
                    "optional member lookup uses Alpha's contextual literal type");
                break;
            }

            case "context.discriminatedOptionalInvalid":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "invalid optional member is checked against the selected Alpha constituent");
                CheckerType? selected = checker.GetApparentTypeOfContextualType(node, ContextFlags.None);
                Require(selected?.Symbol()?.Name() == "Alpha",
                    "omitted optional discriminant selects Alpha before checking the member");
                CheckerType payloadType = checker.GetTypeOfSymbol(Property(properties, "payload"));
                Require((payloadType.Flags() & TypeFlags.StringLiteral) != 0 &&
                        Checker.GetStringLiteralValue(payloadType) == "wrong" &&
                        !Checker.IsFreshLiteralType(payloadType),
                    "invalid optional member retains its regular literal for assignment elaboration");
                break;
            }

            case "props.empty":
                Require(isObjectLiteral && isFresh && (properties?.Length ?? 0) == 0,
                    "empty literal is a fresh object literal with no properties");
                break;

            case "props.duplicate":
                Require(diagnostics.Length == 1 && diagnostics[0].Code() == 1117,
                    "duplicate property emits TS1117");
                Require(diagnostics[0].Pos() == 37 && diagnostics[0].End() == 38,
                    "duplicate diagnostic uses UTF-8 byte offsets");
                Require(properties is { Length: 1 } && properties[0].Name() == "a",
                    "duplicate name leaves one resolved property");
                break;

            case "members.methodExplicit":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "explicit object method has one property and no diagnostics");
                Symbol method = Property(properties, "add");
                Require(method.Flags() ==
                        (SymbolFlags.Property | SymbolFlags.Method | SymbolFlags.Transient),
                    "object method property preserves Property|Method|Transient flags");
                Signature signature = SingleCall(checker, method);
                Require(signature.MinArgumentCount() == 2 &&
                        signature.ParametersData is { Length: 2 } parameters &&
                        checker.GetTypeOfSymbol(parameters[0]) == checker.NumberType &&
                        checker.GetTypeOfSymbol(parameters[1]) == checker.NumberType &&
                        checker.GetReturnTypeOfSignature(signature) == checker.NumberType,
                    "explicit object method retains ordered number parameters and return type");
                break;
            }

            case "members.methodInferred":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "inferred object method has one property and no diagnostics");
                Signature signature = SingleCall(checker, Property(properties, "answer"));
                CheckerType inferredReturn = checker.GetReturnTypeOfSignature(signature);
                Require(signature.MinArgumentCount() == 0 &&
                        signature.ParametersData is null or { Length: 0 } &&
                        inferredReturn == checker.NumberType,
                    "inferred object method widens its return type to number");
                break;
            }

            case "members.methodContextual":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "contextual object method has one property and no diagnostics");
                Signature signature = SingleCall(checker, Property(properties, "format"));
                Require(signature.ParametersData is { Length: 1 } parameters &&
                        checker.GetTypeOfSymbol(parameters[0]) == checker.NumberType &&
                        checker.GetReturnTypeOfSignature(signature) == checker.StringType,
                    "contextual object method receives parameter and return types from Target");
                break;
            }

            case "members.methodComputed":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "computed method has one property and no diagnostics");
                Symbol method = Property(properties, "add");
                Require((method.CheckFlags() & CheckFlags.Late) != 0 &&
                        SingleCall(checker, method).ParametersData is { Length: 2 },
                    "computed literal method is late-bound and retains its signature");
                break;
            }

            case "members.getterExplicit":
            case "members.getterInferred":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "getter literal has one property and no diagnostics");
                Symbol getter = Property(properties, "answer");
                CheckerType getterType = checker.GetTypeOfSymbolForObjectLiteral(getter);
                Require(getter.Flags() == SymbolFlags.GetAccessor &&
                        getter.CheckFlags() == CheckFlags.None &&
                        getterType == checker.NumberType &&
                        (checker.GetSignaturesOfType(getterType, SignatureKind.Call)?.Length ?? 0) == 0,
                    "getter preserves accessor identity and resolves number without a call signature");
                break;
            }

            case "members.accessorPair":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "paired accessor literal has one property and no diagnostics");
                Symbol accessor = Property(properties, "answer");
                Require(accessor.Flags() == (SymbolFlags.GetAccessor | SymbolFlags.SetAccessor) &&
                        accessor.CheckFlags() == CheckFlags.None &&
                        checker.GetTypeOfSymbolForObjectLiteral(accessor) == checker.NumberType,
                    "getter and setter merge on one accessor symbol with number read type");
                break;
            }

            case "members.getterMissingReturn":
            {
                Require(diagnostics.Length == 1 && diagnostics[0].Code() == 2378,
                    "getter without a return reports TS2378");
                CheckerType getterType = checker.GetTypeOfSymbolForObjectLiteral(
                    Property(properties, "answer"));
                Require((getterType.Flags() & TypeFlags.Void) != 0,
                    "getter with no return value resolves to void");
                break;
            }

            case "members.methodReturnError":
            {
                Require(diagnostics.Length == 1 && diagnostics[0].Code() == 2322,
                    "object method return mismatch reports TS2322");
                Signature signature = SingleCall(checker, Property(properties, "answer"));
                Require(checker.GetReturnTypeOfSignature(signature) == checker.NumberType,
                    "method return annotation remains number after body error");
                break;
            }

            case "members.methodIfBody":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "method with if returns has one property and no diagnostics");
                Signature signature = SingleCall(checker, Property(properties, "sign"));
                Require(signature.ParametersData is { Length: 1 } parameters &&
                        checker.GetTypeOfSymbol(parameters[0]) == checker.NumberType &&
                        checker.GetReturnTypeOfSignature(signature) == checker.NumberType,
                    "object-member if traversal aggregates both numeric return paths");
                break;
            }

            case "members.methodReturnsLiteral":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "object-returning method has one property and no diagnostics");
                CheckerType returned = checker.GetReturnTypeOfSignature(
                    SingleCall(checker, Property(properties, "make")));
                Symbol[] returnedProperties = checker.GetPropertiesOfType(returned) ?? [];
                Require((returned.ObjectFlags() & ObjectFlags.ObjectLiteral) == 0 &&
                        returnedProperties is { Length: 1 } &&
                        returnedProperties[0].Name() == "a" &&
                        checker.GetTypeOfSymbol(returnedProperties[0]) == checker.NumberType,
                    "object-literal method return is widened through the anonymous object path");
                break;
            }

            case "members.getterReturnsLiteral":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "object-returning getter has one property and no diagnostics");
                CheckerType returned = checker.GetTypeOfSymbolForObjectLiteral(
                    Property(properties, "child"));
                Symbol[] returnedProperties = checker.GetPropertiesOfType(returned) ?? [];
                Require((returned.ObjectFlags() & ObjectFlags.ObjectLiteral) == 0 &&
                        returnedProperties is { Length: 1 } &&
                        returnedProperties[0].Name() == "a" &&
                        checker.GetTypeOfSymbol(returnedProperties[0]) == checker.NumberType,
                    "inferred getter return widens a returned object literal");
                break;
            }

            case "members.methodGenericReturn":
            {
                Require(properties is { Length: 1 } && diagnostics.Length == 0,
                    "generic object method has one property and no diagnostics");
                Signature signature = SingleCall(checker, Property(properties, "identity"));
                CheckerType[]? typeParameters = signature.TypeParameters();
                Symbol[] parameters = signature.Parameters() ?? [];
                Require(typeParameters is { Length: 1 } && parameters.Length == 1,
                    "generic object method preserves one type parameter and one value parameter");
                CheckerType inputType = checker.GetTypeOfSymbol(parameters[0]);
                CheckerType returnType = checker.GetReturnTypeOfSignature(signature);
                Require((inputType.Flags() & TypeFlags.TypeParameter) != 0 &&
                        ReferenceEquals(inputType, typeParameters![0]) &&
                        ReferenceEquals(returnType, typeParameters[0]),
                    "generic object method narrows the returned input through its declared type parameter");
                break;
            }
        }
    }

    private static void VerifyRelationSemantics(string relation, bool hasExcess, bool assignable)
    {
        (bool expectedExcess, bool expectedAssignable) = relation switch
        {
            "match" => (false, true),
            "excess" => (true, false),
            // The helper itself does not gate on freshness; the relation caller does.
            "regular" => (true, true),
            "index" => (false, true),
            "empty" => (false, true),
            _ => throw new InvalidOperationException("Unknown relation: " + relation),
        };
        if (hasExcess != expectedExcess || assignable != expectedAssignable)
        {
            throw new InvalidDataException(
                $"Relation '{relation}' expected excess={expectedExcess}, assignable={expectedAssignable} " +
                $"but observed excess={hasExcess}, assignable={assignable}.");
        }
    }

    private static Checker NewChecker(bool strictNullChecks, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
            LanguageVersion = ScriptTarget.ESNext,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        checker.InitializeObjectLiteralTypes();
        checker.GlobalObjectType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalCallableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNewableFunctionType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalStringType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalNumberType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBigIntType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalBooleanType = checker.NewAnonymousType(null, null, null, null, null);
        checker.GlobalESSymbolType = checker.NewAnonymousType(null, null, null, null, null);
        if (!Ast.IsExternalOrCommonJSModule(file) && file.Locals is not null)
        {
            foreach ((_, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.MergeGlobalSymbol(symbol);
                }
            }
        }

        // Upstream materializes three type-parameter constraint sentinels in
        // NewChecker. Materialize the function-expression resolving/circular
        // sentinels on a synthetic type parameter so generic method checking uses
        // the same allocation sequence as the Go oracle's three sentinels.
        CheckerType constraintSentinel = checker.NewTypeParameter(null);
        constraintSentinel.AsTypeParameter().ResolvedDefaultType = constraintSentinel;
        _ = checker.GetFunctionExpressionDefaultFromTypeParameter(constraintSentinel);

        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/object-literals.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        if (file.Diagnostics() is { Length: > 0 } diagnostics)
        {
            throw new InvalidDataException(
                $"Fixture produced {diagnostics.Length} parse diagnostics: {source}");
        }

        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindObjectLiteral(SourceFile file, int wantedIndex)
    {
        Node? found = null;
        int seen = 0;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.ObjectLiteralExpression)
            {
                if (seen == wantedIndex)
                {
                    found = node;
                    return true;
                }

                seen++;
            }

            return node.ForEachChild(Visit);
        }

        file.ForEachChild(Visit);
        return found ?? throw new InvalidDataException(
            $"Object literal index {wantedIndex.ToString(CultureInfo.InvariantCulture)} was not found.");
    }

    private static string DescribeType(CheckerType? type)
    {
        if (type is null)
        {
            return "<nil>";
        }

        Symbol? symbol = type.Symbol();
        int symbolNull = symbol is null ? 1 : 0;
        string symbolName = symbol?.Name() ?? string.Empty;
        uint symbolFlags = symbol is null ? 0u : (uint)symbol.Flags();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"kind={(byte)type.Kind()};flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};id={type.Id().Value};symbolNull={symbolNull};symbol={Hex(symbolName)};symbolFlags={symbolFlags}");
    }

    private static string DescribeNames(Symbol[]? symbols)
    {
        if (symbols is null)
        {
            return "<null>";
        }

        return string.Join(',', symbols.Select(symbol => Hex(symbol.Name())));
    }

    // Go internal symbol names begin with the raw byte 0xFE, while C# represents that
    // marker as U+00FE in its UTF-16 strings. Normalize that sentinel to its upstream byte
    // when comparing transcripts; all other text uses UTF-8 bytes.
    private static string Hex(string value)
    {
        const char internalMarker = '\u00FE';
        if (!value.Contains(internalMarker))
        {
            return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
        }

        var bytes = new List<byte>(value.Length);
        int start = 0;
        for (int index = 0; index < value.Length; index++)
        {
            if (value[index] != internalMarker)
            {
                continue;
            }

            if (index > start)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[start..index]));
            }

            bytes.Add(0xFE);
            start = index + 1;
        }

        if (start < value.Length)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(value[start..]));
        }

        return Convert.ToHexString(bytes.ToArray()).ToLowerInvariant();
    }

    private static void AppendDiagnostics(List<string> lines, string prefix, Diagnostic[] diagnostics)
    {
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            string indexText = index.ToString(CultureInfo.InvariantCulture);
            lines.Add(prefix + "." + indexText + "\t" + FormatDiagnostic(diagnostic, null));
            Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                lines.Add(
                    prefix + ".related." + indexText + "." +
                    relatedIndex.ToString(CultureInfo.InvariantCulture) + "\t" +
                    FormatDiagnostic(related[relatedIndex], diagnostic));
            }
        }
    }

    private static string FormatDiagnostic(Diagnostic diagnostic, Diagnostic? parent)
    {
        string args = string.Join('\u001f', diagnostic.MessageArgs() ?? []);
        string key = Convert.ToBase64String(Encoding.UTF8.GetBytes(diagnostic.MessageKey().Value));
        string encodedArgs = Convert.ToBase64String(Encoding.UTF8.GetBytes(args));
        string related = parent is null
            ? (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture)
            : "-";
        return string.Join(
            ';',
            "file=" + (diagnostic.File() is null ? "0" : "1"),
            "pos=" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            "end=" + diagnostic.End().ToString(CultureInfo.InvariantCulture),
            "code=" + diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            "category=" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            "key=" + key,
            "args=" + encodedArgs,
            "related=" + related);
    }

    private static int VerifyUnsupportedPaths()
    {
        (string Source, string ExpectedToken)[] cases =
        [
            ("const value = { m(flag: boolean): number { while (flag) { return 1; } return 0; } };",
                "Return statements nested in control-flow"),
        ];

        foreach ((string source, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Checker checker = NewChecker(strictNullChecks: true, file);
            Node node = FindObjectLiteral(file, 0);
            try
            {
                _ = checker.CheckExpression(node);
                checker.ProduceDeferredDiagnostics();
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }

            throw new InvalidDataException(
                $"Expected explicit NotSupportedException containing '{expectedToken}' for: {source}");
        }

        return cases.Length;
    }

    private static int VerifyProgramScenes()
    {
        (string Source, SourceCheckStatus Status, int? Code, string MessageToken)[] scenes =
        [
            (
                "const box = { add(left: number, right: number): number { return left + right; } }; " +
                "const total: number = box.add(1, 2);",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "const box = { add(left: number, right: number): number { return left + right; } }; " +
                "const total: number = box.add(1, \"2\");",
                SourceCheckStatus.SemanticErrors,
                2345,
                "Argument of type 'string'"),
            (
                "const box = { answer() { return 42; } }; const n: number = box.answer();",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "const box = { get answer(): number { return 42; } };",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "const box = { get answer() { return 42; } };",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "const box = { get answer() {} };",
                SourceCheckStatus.SemanticErrors,
                2378,
                "A 'get' accessor must return a value"),
            (
                "const box = { get answer(): number { return \"bad\"; } };",
                SourceCheckStatus.SemanticErrors,
                2322,
                "Type 'string' is not assignable to type 'number'"),
            (
                "const box = { get value(): number { return 1; }, set value(next: number) {} };",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "const box = { get value(): number { return 1; } }; const n: number = box.value;",
                SourceCheckStatus.Unsupported,
                null,
                "getTypeOfAccessors"),
            (
                "interface Alpha { tag?: \"alpha\"; format(value: string): number; } " +
                "interface Beta { tag: \"beta\"; format(value: number): string; } " +
                "type Choice = Alpha | Beta; " +
                "const value = { format(value) { return 1; } } as Choice;",
                SourceCheckStatus.Succeeded,
                null,
                ""),
            (
                "interface Alpha { tag?: \"alpha\"; format(value: string): number; } " +
                "interface Beta { tag: \"beta\"; format(value: number): string; } " +
                "type Choice = Alpha | Beta; " +
                "const value = { format(value): number { return value; } } as Choice;",
                SourceCheckStatus.SemanticErrors,
                2322,
                "Type 'string' is not assignable to type 'number'"),
            (
                "interface Alpha { tag?: \"alpha\"; payload?: \"ok\"; } " +
                "interface Beta { tag: \"beta\"; payload?: \"bad\"; } " +
                "type Choice = Alpha | Beta; const value = { payload: \"ok\" } as Choice;",
                SourceCheckStatus.Succeeded,
                null,
                ""),
        ];

        for (int index = 0; index < scenes.Length; index++)
        {
            (string source, SourceCheckStatus status, int? code, string messageToken) = scenes[index];
            SourceCheckResult result = SourceChecker.CheckSourceFile(
                source,
                "/oracle/object-literal-program-" + index.ToString(CultureInfo.InvariantCulture) + ".ts",
                ScriptKind.TS);
            if (result.Status != status)
            {
                string detail = result.Diagnostics.Count == 0
                    ? "<no diagnostics>"
                    : string.Join(" | ", result.Diagnostics.Select(diagnostic =>
                        (diagnostic.Code?.ToString(CultureInfo.InvariantCulture) ?? "unsupported") + ":" +
                        diagnostic.Message));
                throw new InvalidDataException(
                    $"Program scene {index} expected {status} but observed {result.Status}: {detail}");
            }

            if (code is not null)
            {
                SourceCheckDiagnostic? diagnostic = result.Diagnostics.FirstOrDefault(item => item.Code == code);
                if (diagnostic is null)
                {
                    throw new InvalidDataException(
                        $"Program scene {index} did not report expected diagnostic TS{code?.ToString(CultureInfo.InvariantCulture)}.");
                }
            }

            if (messageToken.Length != 0 &&
                !result.Diagnostics.Any(diagnostic =>
                    diagnostic.Message.Contains(messageToken, StringComparison.Ordinal)))
            {
                throw new InvalidDataException(
                    $"Program scene {index} did not contain expected diagnostic text '{messageToken}'.");
            }
        }

        return scenes.Length;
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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "grammarchecks.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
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
        List<OracleRequest> requests)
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
            "tscs-checkliteralobj-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                utf8);
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                utf8);
            string requestsPath = Path.Combine(tempDirectory, "requests.json");
            await File.WriteAllTextAsync(
                requestsPath,
                JsonSerializer.Serialize(requests),
                utf8);
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_object_literal_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                utf8);

            string output = await RunProcessAsync(
                "go",
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["TSCS_LITERAL_OBJECT_REQUESTS"] = requestsPath,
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
        "module github.com/microsoft/TypeScript/tsc/checkliteralobjoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() => string.Join('\n',
    [
        "package main",
        "",
        "import (",
        "    \"bufio\"",
        "    \"encoding/json\"",
        "    \"fmt\"",
        "    \"os\"",
        "",
        "    \"github.com/microsoft/TypeScript/tsc/internal/checker\"",
        ")",
        "",
        "type request struct {",
        "    Key      string `json:\"Key\"`",
        "    Source   string `json:\"Source\"`",
        "    Index    int    `json:\"Index\"`",
        "    Strict   bool   `json:\"Strict\"`",
        "    Relation string `json:\"Relation\"`",
        "    Deferred bool   `json:\"Deferred\"`",
        "}",
        "",
        "func main() {",
        "    data, err := os.ReadFile(os.Getenv(\"TSCS_LITERAL_OBJECT_REQUESTS\"))",
        "    if err != nil {",
        "        panic(err)",
        "    }",
        "    var requests []request",
        "    if err := json.Unmarshal(data, &requests); err != nil {",
        "        panic(err)",
        "    }",
        "    w := bufio.NewWriter(os.Stdout)",
        "    for _, req := range requests {",
        "        for _, line := range checker.RunTSCObjectLiteralFixtureOracle(req.Key, req.Source, req.Index, req.Strict, req.Relation, req.Deferred) {",
        "            if _, err := fmt.Fprintln(w, line); err != nil {",
        "                panic(err)",
        "            }",
        "        }",
        "    }",
        "    if err := w.Flush(); err != nil {",
        "        panic(err)",
        "    }",
        "}",
    ]);

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                var context = new StringBuilder();
                int first = Math.Max(0, index - 4);
                int last = Math.Min(count - 1, index + 4);
                for (int contextIndex = first; contextIndex <= last; contextIndex++)
                {
                    string? contextExpected = contextIndex < expected.Count ? expected[contextIndex] : null;
                    string? contextActual = contextIndex < actual.Count ? actual[contextIndex] : null;
                    if (contextIndex == index)
                    {
                        context.Append("\n> ");
                    }
                    else
                    {
                        context.Append("\n  ");
                    }

                    context.Append((contextIndex + 1).ToString(CultureInfo.InvariantCulture))
                        .Append(" C#: ").Append(contextExpected ?? "<missing>")
                        .Append(" | Go: ").Append(contextActual ?? "<missing>");
                }
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}" + context);
            }
        }
    }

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
