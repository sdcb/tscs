// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go and
// checker.go. Apache-2.0 modifications: differential verifier for TypeScriptCS
// signature assignability, variance, this/rest/optional handling, returns,
// callbacks, type predicates, diagnostics, and explicit unsupported branches.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using Type = TypeScriptCS.Checker.Type;

namespace SignaturesVerifier;

internal static class SignatureRelationsVerifier
{
    internal static List<string> BuildExpected()
    {
        var lines = new List<string>();
        BuildMode(lines, "loose", strictFunctionTypes: false);
        BuildMode(lines, "strict", strictFunctionTypes: true);
        return lines;
    }

    internal static int VerifyUnsupportedBranches()
    {
        int failures = 0;
        var fixture = new Fixture(strictFunctionTypes: false);

        Type[] typeParameters = [fixture.Checker.NewTypeParameter(null)];
        Signature genericSource = fixture.Checker.NewSignature(
            SignatureFlags.None,
            null,
            typeParameters,
            null,
            null,
            fixture.StringType,
            null,
            0);
        Signature genericTarget = fixture.Checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            fixture.StringType,
            null,
            0);
        if (ThrowsNotSupported(() => fixture.Checker.CompareSignaturesRelated(
            genericSource,
            genericTarget,
            SignatureCheckMode.None,
            false,
            null,
            fixture.Checker.CompareTypesAssignableWorker,
            null)))
        {
            failures++;
        }

        Node bodyFunction = new NodeFactory().NewFunctionDeclaration(
            null,
            null,
            new NodeFactory().NewIdentifier("f"),
            null,
            null,
            null,
            null,
            new NodeFactory().NewBlock(new NodeFactory().NewNodeList(Array.Empty<Node>()), false));
        Signature unresolvedReturn = fixture.Checker.NewSignature(
            SignatureFlags.None,
            bodyFunction,
            null,
            null,
            null,
            null,
            null,
            0);
        if (ThrowsNotSupported(() => fixture.Checker.GetReturnTypeOfSignature(unresolvedReturn)))
        {
            failures++;
        }

        Signature nonPredicate = fixture.MakeSignature(
            fixture.BooleanType,
            [("value", fixture.StringType)],
            minArgumentCount: 1);
        Signature identifierPredicate = fixture.MakeSignature(
            fixture.BooleanType,
            [("value", fixture.StringType)],
            minArgumentCount: 1,
            predicate: TypePredicate.NewTypePredicate(
                TypePredicateKind.Identifier,
                "value",
                0,
                fixture.StringType));
        if (ThrowsNotSupported(() => fixture.Checker.CompareSignaturesRelated(
            nonPredicate,
            identifierPredicate,
            SignatureCheckMode.None,
            true,
            (Message _, object?[] _) => { },
            fixture.Checker.CompareTypesAssignableWorker,
            null)))
        {
            failures++;
        }

        if (failures != 3)
        {
            throw new InvalidDataException(
                $"Expected 3 explicit unsupported signature-relation branches, got {failures.ToString(CultureInfo.InvariantCulture)}.");
        }

        return failures;
    }

    private static bool ThrowsNotSupported(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (NotSupportedException)
        {
            return true;
        }
    }

    private static void BuildMode(List<string> lines, string modeName, bool strictFunctionTypes)
    {
        var fixture = new Fixture(strictFunctionTypes);
        Checker checker = fixture.Checker;
        NodeFactory factory = fixture.Factory;
        Type any = fixture.AnyType;
        Type unknown = fixture.UnknownType;
        Type @string = fixture.StringType;
        Type number = fixture.NumberType;
        Type boolean = fixture.BooleanType;
        Type @void = fixture.VoidType;
        Type never = fixture.NeverType;
        Type undefined = fixture.UndefinedType;
        Type stringNumber = checker.GetUnionType([@string, number]);
        Type stringUndefined = checker.GetUnionType([@string, undefined]);
        Type stringArray = checker.CreateTypeReference(checker.GlobalArrayType!, [@string]);
        Type numberArray = checker.CreateTypeReference(checker.GlobalArrayType!, [number]);
        Type anyArray = checker.AnyArrayType!;
        Type neverArray = checker.CreateTypeReference(checker.GlobalArrayType!, [never]);
        Type fixedTuple = checker.CreateTupleTypeEx(
            [@string, number],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Required)],
            false);
        Type optionalTuple = checker.CreateTupleTypeEx(
            [@string, number],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Optional)],
            false);

        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool booleanValue => booleanValue ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add($"relations.{modeName}.{key}\t{text}");
        }

        void EmitTernary(string key, Ternary value) => Emit(key, (int)value);

        Ternary Compare(
            Signature source,
            Signature target,
            SignatureCheckMode mode = SignatureCheckMode.None) =>
            checker.CompareSignaturesRelated(
                source,
                target,
                mode,
                false,
                null,
                checker.CompareTypesAssignableWorker,
                null);

        Signature Make(
            Type returnType,
            (string Name, Type Type)[] parameters,
            int minArgumentCount,
            bool rest = false,
            Type? thisType = null,
            TypePredicate? predicate = null,
            SignatureFlags flags = SignatureFlags.None,
            Node? declaration = null,
            Type[]? typeParameters = null) =>
            fixture.MakeSignature(
                returnType,
                parameters,
                minArgumentCount,
                rest,
                thisType,
                predicate,
                flags,
                declaration,
                typeParameters);

        Signature topAnyArrayUnknown = Make(unknown, [("args", anyArray)], 0, rest: true);
        Signature topAnyPrimitiveAny = Make(any, [("args", any)], 0, rest: true);
        Signature topNeverArrayAny = Make(any, [("args", neverArray)], 0, rest: true);
        Signature topStringArrayAny = Make(any, [("args", stringArray)], 0, rest: true);
        Signature topAnyArrayString = Make(@string, [("args", anyArray)], 0, rest: true);
        Signature topFixedAny = Make(any, [("args", any)], 0);
        Signature topAnyReturn = Make(any, [("args", anyArray)], 0, rest: true);

        Emit("helper.top.anyArrayUnknown", checker.IsTopSignature(topAnyArrayUnknown));
        Emit("helper.top.anyPrimitiveAny", checker.IsTopSignature(topAnyPrimitiveAny));
        Emit("helper.top.neverArrayAny", checker.IsTopSignature(topNeverArrayAny));
        Emit("helper.top.stringArrayAny", checker.IsTopSignature(topStringArrayAny));
        Emit("helper.top.anyArrayString", checker.IsTopSignature(topAnyArrayString));
        Emit("helper.top.fixedAny", checker.IsTopSignature(topFixedAny));

        Signature restString = Make(@void, [("args", stringArray)], 0, rest: true);
        Signature restNumber = Make(@void, [("args", numberArray)], 0, rest: true);
        Signature restAnyPrimitive = Make(@void, [("args", any)], 0, rest: true);
        Signature restAnyArray = Make(@void, [("args", anyArray)], 0, rest: true);
        Signature restTupleFixed = Make(@void, [("args", fixedTuple)], 2, rest: true);
        Signature restTupleOptional = Make(@void, [("args", optionalTuple)], 1, rest: true);

        Emit("helper.effectiveRest.anyArray.same", ReferenceEquals(checker.GetEffectiveRestType(restAnyArray), anyArray));
        Emit("helper.effectiveRest.anyPrimitive.sameAnyArray", ReferenceEquals(checker.GetEffectiveRestType(restAnyPrimitive), anyArray));
        Emit("helper.effectiveRest.stringArray.same", ReferenceEquals(checker.GetEffectiveRestType(restString), stringArray));
        Emit("helper.effectiveRest.fixedTuple.nil", checker.GetEffectiveRestType(restTupleFixed) is null);
        Emit("helper.effectiveRest.optionalTuple.nil", checker.GetEffectiveRestType(restTupleOptional) is null);
        Emit("helper.nonArrayRest.anyArray.nil", checker.GetNonArrayRestType(restAnyArray) is null);
        Emit("helper.nonArrayRest.stringArray.nil", checker.GetNonArrayRestType(restString) is null);

        Emit("helper.count.tupleFixed.params", checker.GetParameterCount(restTupleFixed));
        Emit("helper.count.tupleFixed.min", checker.GetMinArgumentCount(restTupleFixed));
        Emit("helper.count.tupleOptional.params", checker.GetParameterCount(restTupleOptional));
        Emit("helper.count.tupleOptional.min", checker.GetMinArgumentCount(restTupleOptional));
        Emit("helper.count.restString.effective", checker.HasEffectiveRestParameter(restString));
        Emit("helper.count.tupleFixed.effective", checker.HasEffectiveRestParameter(restTupleFixed));

        Signature oneString = Make(@void, [("a", @string)], 1);
        Signature oneStringB = Make(@void, [("b", @string)], 1);
        Signature oneNumber = Make(@void, [("a", number)], 1);
        Signature twoString = Make(@void, [("a", @string), ("b", @string)], 2);
        Signature oneStringOptional = Make(@void, [("a", @string), ("b", @string)], 1);
        Signature oneStringUndefinedOptional = Make(@void, [("x", stringUndefined)], 0);
        Signature oneStringUndefinedRequired = Make(@void, [("x", stringUndefined)], 1);
        Signature oneStringNumber = Make(@void, [("x", stringNumber)], 1);
        Signature zero = Make(@void, [], 0);

        Emit("helper.this.presentSame", ReferenceEquals(checker.GetThisTypeOfSignature(Make(@void, [], 0, thisType: @string)), @string));
        Emit("helper.this.absentNil", checker.GetThisTypeOfSignature(oneString) is null);

        Emit("helper.position.fixed0", ReferenceEquals(checker.TryGetTypeAtPosition(oneString, 0), @string));
        Emit("helper.position.fixed1Nil", checker.TryGetTypeAtPosition(oneString, 1) is null);
        Emit("helper.position.twoPos1", ReferenceEquals(checker.TryGetTypeAtPosition(twoString, 1), @string));
        Emit("helper.position.rest0", ReferenceEquals(checker.TryGetTypeAtPosition(restString, 0), @string));
        Emit("helper.position.rest5", ReferenceEquals(checker.TryGetTypeAtPosition(restString, 5), @string));
        Emit("helper.position.anyArray3", ReferenceEquals(checker.TryGetTypeAtPosition(restAnyArray, 3), any));
        Emit("helper.position.tupleFixed0", ReferenceEquals(checker.TryGetTypeAtPosition(restTupleFixed, 0), @string));
        Emit("helper.position.tupleFixed1", ReferenceEquals(checker.TryGetTypeAtPosition(restTupleFixed, 1), number));
        Emit("helper.position.tupleFixed2Nil", checker.TryGetTypeAtPosition(restTupleFixed, 2) is null);
        Emit("helper.position.tupleOptional0", ReferenceEquals(checker.TryGetTypeAtPosition(restTupleOptional, 0), @string));
        Emit("helper.position.tupleOptional1", ReferenceEquals(checker.TryGetTypeAtPosition(restTupleOptional, 1), number));
        Emit("helper.position.tupleOptional2Nil", checker.TryGetTypeAtPosition(restTupleOptional, 2) is null);

        Type restAtFixed = checker.GetRestTypeAtPosition(oneString, 0, false);
        Emit("helper.restAt.fixed.isTuple", restAtFixed.IsTupleType());
        Emit("helper.restAt.fixed.length", restAtFixed.TargetTupleType()!.FixedLength());
        Emit("helper.restAt.fixed.flag", (uint)restAtFixed.TargetTupleType()!.ElementInfosData![0].FlagsData);
        Emit("helper.restAt.fixed.type", ReferenceEquals(checker.GetTypeArguments(restAtFixed)![0], @string));

        Type restAtOptional = checker.GetRestTypeAtPosition(oneStringOptional, 1, false);
        Emit("helper.restAt.optional.isTuple", restAtOptional.IsTupleType());
        Emit("helper.restAt.optional.flag", (uint)restAtOptional.TargetTupleType()!.ElementInfosData![0].FlagsData);
        Emit("helper.restAt.optional.type", ReferenceEquals(checker.GetTypeArguments(restAtOptional)![0], @string));

        Type restAtRest0 = checker.GetRestTypeAtPosition(restString, 0, false);
        Type restAtRest1 = checker.GetRestTypeAtPosition(restString, 1, false);
        Emit("helper.restAt.rest0.same", ReferenceEquals(restAtRest0, stringArray));
        Emit("helper.restAt.rest0.element", ReferenceEquals(checker.GetElementTypeOfArrayType(restAtRest0), @string));
        Emit("helper.restAt.rest1.isArray", checker.IsArrayType(restAtRest1));
        Emit("helper.restAt.rest1.element", ReferenceEquals(checker.GetElementTypeOfArrayType(restAtRest1), @string));

        Type restAtTwo = checker.GetRestTypeAtPosition(twoString, 1, false);
        Emit("helper.restAt.two.isTuple", restAtTwo.IsTupleType());
        Emit("helper.restAt.two.length", restAtTwo.TargetTupleType()!.FixedLength());
        Emit("helper.restAt.two.type", ReferenceEquals(checker.GetTypeArguments(restAtTwo)![0], @string));

        Emit("helper.restOrAny.anyArray.isAny", ReferenceEquals(checker.GetRestOrAnyTypeAtPosition(restAnyArray, 0), any));
        Emit("helper.restOrAny.stringArray.same", ReferenceEquals(checker.GetRestOrAnyTypeAtPosition(restString, 0), stringArray));

        Signature callA = Make(number, [("x", @string)], 1);
        Signature callB = Make(boolean, [("x", @string)], 1);
        Type callable = fixture.MakeCallableObject([callA]);
        Type callableWithProperty = fixture.MakeCallableObject([callA], withProperty: true);
        Type twoCalls = fixture.MakeCallableObject([callA, callB]);
        Type callAndConstruct = fixture.MakeCallableObject([callA], [callB]);
        Type constructOnly = fixture.MakeCallableObject([], [callB]);
        Type lazyCallable = fixture.MakeLazyCallableReference(callA);
        Emit("helper.singleCall.objectSame", ReferenceEquals(checker.GetSingleCallSignature(callable), callA));
        Emit("helper.singleCall.objectWithPropertyNil", checker.GetSingleCallSignature(callableWithProperty) is null);
        Emit("helper.singleCall.primitiveNil", checker.GetSingleCallSignature(@string) is null);
        Emit("helper.singleCall.anyNil", checker.GetSingleCallSignature(any) is null);
        Emit("helper.singleCall.stringArrayNil", checker.GetSingleCallSignature(stringArray) is null);
        Emit("helper.singleCall.twoCallsNil", checker.GetSingleCallSignature(twoCalls) is null);
        Emit("helper.singleCall.callAndConstructNil", checker.GetSingleCallSignature(callAndConstruct) is null);
        Emit("helper.singleCall.constructOnlyNil", checker.GetSingleCallSignature(constructOnly) is null);
        Emit(
            "helper.singleCall.lazyBeforeUnresolved",
            (lazyCallable.ObjectFlagsValue & ObjectFlags.MembersResolved) == 0);
        Emit("helper.singleCall.lazyNil", checker.GetSingleCallSignature(lazyCallable) is null);
        Emit(
            "helper.singleCall.lazyResolved",
            (lazyCallable.ObjectFlagsValue & ObjectFlags.MembersResolved) != 0);
        Emit(
            "helper.singleCall.lazyPropertiesUnmaterialized",
            lazyCallable.AsStructuredType()!.PropertiesData is null);
        Emit("helper.singleCall.lazyHasProperties", lazyCallable.AsStructuredType()!.HasProperties());

        TypePredicate predString = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "x", 0, @string);
        TypePredicate predString2 = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "x", 0, @string);
        TypePredicate predUnion = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "x", 0, stringNumber);
        TypePredicate predNumber1 = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "y", 1, number);
        TypePredicate predThisString = TypePredicate.NewTypePredicate(TypePredicateKind.This, string.Empty, 0, @string);
        TypePredicate predAssertsIdent = TypePredicate.NewTypePredicate(TypePredicateKind.AssertsIdentifier, "x", 0, @string);
        TypePredicate predAssertsThis = TypePredicate.NewTypePredicate(TypePredicateKind.AssertsThis, string.Empty, 0, @string);
        TypePredicate predNoType = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "x", 0, null);
        TypePredicate predNoType2 = TypePredicate.NewTypePredicate(TypePredicateKind.Identifier, "x", 0, null);

        Ternary PredCmp(TypePredicate source, TypePredicate target) =>
            checker.CompareTypePredicateRelatedTo(
                source,
                target,
                false,
                null,
                checker.CompareTypesAssignableWorker);

        EmitTernary("helper.predicate.sameRef", PredCmp(predString, predString));
        EmitTernary("helper.predicate.sameType", PredCmp(predString, predString2));
        EmitTernary("helper.predicate.covariant", PredCmp(predString, predUnion));
        EmitTernary("helper.predicate.contravariantFail", PredCmp(predUnion, predString));
        EmitTernary("helper.predicate.kindMismatch", PredCmp(predThisString, predString));
        EmitTernary("helper.predicate.indexMismatch", PredCmp(predString, predNumber1));
        EmitTernary("helper.predicate.bothNoType", PredCmp(predNoType, predNoType2));
        EmitTernary("helper.predicate.nilToType", PredCmp(predNoType, predString));

        Signature compositeReturnString = Make(@string, [], 0);
        Signature compositeReturnNumber = Make(number, [], 0);
        Signature intersectionReturnComposite = checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        intersectionReturnComposite.SetComposite(
            checker,
            new CompositeSignature
            {
                IsUnionData = false,
                SignaturesData = [compositeReturnString, compositeReturnNumber],
            });
        Type intersectionReturn = checker.GetReturnTypeOfSignature(intersectionReturnComposite);
        Emit(
            "helper.returnComposite.intersectionNever",
            (intersectionReturn.FlagsValue & TypeFlags.Never) != 0);
        Emit(
            "helper.returnComposite.intersectionCached",
            ReferenceEquals(
                checker.GetReturnTypeOfSignature(intersectionReturnComposite),
                intersectionReturn));

        Node numberTypeNode = factory.NewKeywordTypeNode(Kind.NumberKeyword);
        Node innerDeclaration = factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("inner"),
            null,
            null,
            numberTypeNode,
            null,
            null);
        numberTypeNode.Parent = innerDeclaration;
        innerDeclaration.Parent = factory.NewExpressionStatement(factory.NewIdentifier("innerStatement"));
        Signature innerChain = checker.NewSignature(
            SignatureFlags.IsInnerCallChain,
            innerDeclaration,
            null,
            null,
            null,
            null,
            null,
            0);
        Type innerReturn = checker.GetReturnTypeOfSignature(innerChain);
        Emit("helper.returnChain.innerUnion", (innerReturn.FlagsValue & TypeFlags.Union) != 0);
        Emit(
            "helper.returnChain.innerCached",
            ReferenceEquals(checker.GetReturnTypeOfSignature(innerChain), innerReturn));

        Node outerNumberTypeNode = factory.NewKeywordTypeNode(Kind.NumberKeyword);
        Node outerDeclaration = factory.NewFunctionDeclaration(
            null,
            null,
            factory.NewIdentifier("outer"),
            null,
            null,
            outerNumberTypeNode,
            null,
            null);
        outerNumberTypeNode.Parent = outerDeclaration;
        outerDeclaration.Parent = factory.NewExpressionStatement(factory.NewIdentifier("outerStatement"));
        Signature outerChain = checker.NewSignature(
            SignatureFlags.IsOuterCallChain,
            outerDeclaration,
            null,
            null,
            null,
            null,
            null,
            0);
        Type outerReturn = checker.GetReturnTypeOfSignature(outerChain);
        Emit("helper.returnChain.outerUnion", (outerReturn.FlagsValue & TypeFlags.Union) != 0);
        Emit(
            "helper.returnChain.outerCached",
            ReferenceEquals(checker.GetReturnTypeOfSignature(outerChain), outerReturn));

        EmitTernary("compare.identity.sameRef", Compare(oneString, oneString));
        Signature noArgNumber = Make(number, [], 0);
        Signature noArgNumber2 = Make(number, [], 0);
        EmitTernary("compare.identity.distinct", Compare(noArgNumber, noArgNumber2));
        EmitTernary("compare.top.targetNormal", Compare(oneString, topAnyReturn));
        EmitTernary("compare.top.sourceAnyReturnNormal", Compare(topAnyReturn, noArgNumber));
        EmitTernary("compare.top.sourceAnyReturnStrictTop", Compare(topAnyReturn, noArgNumber, SignatureCheckMode.StrictTopSignature));
        EmitTernary("compare.top.normalSourceStrictTop", Compare(noArgNumber, topAnyReturn, SignatureCheckMode.StrictTopSignature));
        EmitTernary("compare.top.topSameStrictTop", Compare(topAnyReturn, topAnyReturn, SignatureCheckMode.StrictTopSignature));

        Node methodDeclaration = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("m"),
            null,
            null,
            null,
            null,
            null,
            null);
        Signature oneStringUndefinedMethod = Make(
            @void,
            [("x", stringUndefined)],
            1,
            declaration: methodDeclaration);
        Signature oneStringNumberMethod = Make(
            @void,
            [("x", stringNumber)],
            1,
            declaration: methodDeclaration);

        EmitTernary("compare.arity.moreRequired", Compare(twoString, oneString));
        EmitTernary("compare.arity.moreRequired.strict", Compare(twoString, oneString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.moreOptional.none", Compare(oneStringOptional, oneString));
        EmitTernary("compare.arity.moreOptional.strict", Compare(oneStringOptional, oneString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.fewerToMore.none", Compare(oneString, twoString));
        EmitTernary("compare.arity.fewerToMore.strict", Compare(oneString, twoString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.optionalSourceRequiredTarget.none", Compare(oneStringUndefinedOptional, oneStringUndefinedRequired));
        EmitTernary("compare.arity.optionalSourceRequiredTarget.strict", Compare(oneStringUndefinedOptional, oneStringUndefinedRequired, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.requiredSourceOptionalTarget.strict", Compare(oneStringUndefinedRequired, oneStringUndefinedOptional, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.stringUndefinedToOptional.none", Compare(oneStringUndefinedRequired, oneStringUndefinedOptional));
        EmitTernary("compare.arity.stringUndefinedToOptional.strict", Compare(oneStringUndefinedRequired, oneStringUndefinedOptional, SignatureCheckMode.StrictArity));
        EmitTernary("compare.arity.stringToUndefinedUnion.none", Compare(oneString, oneStringUndefinedOptional));
        EmitTernary("compare.arity.stringToUndefinedUnion.method", Compare(oneString, oneStringUndefinedMethod));
        EmitTernary("compare.arity.undefinedUnionToString.none", Compare(oneStringUndefinedOptional, oneString));
        EmitTernary("compare.arity.stringToStringNumber.none", Compare(oneString, oneStringNumber));
        EmitTernary("compare.arity.stringToStringNumber.method", Compare(oneString, oneStringNumberMethod));
        EmitTernary("compare.arity.stringNumberToString.none", Compare(oneStringNumber, oneString));

        EmitTernary("compare.rest.targetFixedSourceMore.none", Compare(twoString, restString));
        EmitTernary("compare.rest.targetFixedSourceMore.strict", Compare(twoString, restString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.targetMismatch.none", Compare(oneNumber, restString));
        EmitTernary("compare.rest.targetMismatch.strict", Compare(oneNumber, restString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.sourceToEmpty.none", Compare(restString, zero));
        EmitTernary("compare.rest.sourceToEmpty.strict", Compare(restString, zero, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.sourceToTwo.none", Compare(restString, twoString));
        EmitTernary("compare.rest.sourceToTwo.strict", Compare(restString, twoString, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.anyPrimitiveToFixed.none", Compare(restAnyPrimitive, oneString));
        EmitTernary("compare.rest.anyArrayToFixed.none", Compare(restAnyArray, oneString));
        Signature twoStringNumber = Make(@void, [("a", @string), ("b", number)], 2);
        Signature twoStringString = Make(@void, [("a", @string), ("b", @string)], 2);
        Signature twoStringNumberOptional = Make(@void, [("a", @string), ("b", number)], 1);
        EmitTernary("compare.rest.tupleFixedToMatching.none", Compare(restTupleFixed, twoStringNumber));
        EmitTernary("compare.rest.tupleFixedToMatching.strict", Compare(restTupleFixed, twoStringNumber, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.tupleFixedMismatch.none", Compare(restTupleFixed, twoStringString));
        EmitTernary("compare.rest.fixedToTupleFixed.strict", Compare(oneString, restTupleFixed, SignatureCheckMode.StrictArity));
        EmitTernary("compare.rest.tupleOptionalToMatching.none", Compare(restTupleOptional, twoStringNumberOptional));
        EmitTernary("compare.rest.tupleOptionalToRequired.none", Compare(restTupleOptional, twoStringNumber));
        EmitTernary("compare.rest.tupleOptionalToShort.none", Compare(restTupleOptional, oneString));
        EmitTernary("compare.rest.tupleOptionalToShort.strict", Compare(restTupleOptional, oneString, SignatureCheckMode.StrictArity));

        Signature thisString = Make(@void, [], 0, thisType: @string);
        Signature thisNumber = Make(@void, [], 0, thisType: number);
        Signature thisUnion = Make(@void, [], 0, thisType: stringNumber);
        Signature thisVoid = Make(@void, [], 0, thisType: @void);
        Signature thisUnionMethod = Make(@void, [], 0, thisType: stringNumber, declaration: methodDeclaration);
        EmitTernary("compare.this.stringToUnion.none", Compare(thisString, thisUnion));
        EmitTernary("compare.this.stringToUnion.strict", Compare(thisString, thisUnion));
        EmitTernary("compare.this.stringToUnion.method", Compare(thisString, thisUnionMethod));
        EmitTernary("compare.this.unionToString.none", Compare(thisUnion, thisString));
        EmitTernary("compare.this.unionToString.strict", Compare(thisUnion, thisString));
        EmitTernary("compare.this.voidToString.none", Compare(thisVoid, thisString));
        EmitTernary("compare.this.voidToString.strict", Compare(thisVoid, thisString));
        EmitTernary("compare.this.sourcePresentTargetAbsent", Compare(thisString, zero));
        EmitTernary("compare.this.sourceAbsentTargetPresent", Compare(zero, thisNumber));
        EmitTernary("compare.this.numberToString.none", Compare(thisNumber, thisString));
        EmitTernary("compare.this.numberToString.strict", Compare(thisNumber, thisString));

        Signature returnNumber = Make(number, [("x", @string)], 1);
        Signature returnString = Make(@string, [("x", @string)], 1);
        Signature returnStringNumber = Make(stringNumber, [("x", @string)], 1);
        Signature returnVoid = Make(@void, [("x", @string)], 1);
        Signature returnAny = Make(any, [("x", @string)], 1);
        Signature returnNumberConstruct = Make(number, [("x", @string)], 1, flags: SignatureFlags.Construct);
        Signature returnStringConstruct = Make(@string, [("x", @string)], 1, flags: SignatureFlags.Construct);
        EmitTernary("compare.return.covariant", Compare(returnString, returnStringNumber));
        EmitTernary("compare.return.invariantFail", Compare(returnStringNumber, returnString));
        EmitTernary("compare.return.bivariantCallback", Compare(returnStringNumber, returnString, SignatureCheckMode.BivariantCallback));
        EmitTernary("compare.return.strictCallback", Compare(returnStringNumber, returnString, SignatureCheckMode.StrictCallback));
        EmitTernary("compare.return.ignoreTypes", Compare(returnStringNumber, returnString, SignatureCheckMode.IgnoreReturnTypes));
        EmitTernary("compare.return.targetVoid", Compare(returnNumber, returnVoid));
        EmitTernary("compare.return.targetAny", Compare(returnNumber, returnAny));
        EmitTernary("compare.return.mismatch", Compare(returnNumber, returnString));
        EmitTernary("compare.return.constructMismatch", Compare(returnNumberConstruct, returnStringConstruct));

        Signature callbackSource = Make(@string, [("x", @string)], 1);
        Signature callbackTarget = Make(stringNumber, [("x", stringNumber)], 1);
        Type callbackSourceObject = fixture.MakeCallableObject([callbackSource]);
        Type callbackTargetObject = fixture.MakeCallableObject([callbackTarget]);
        Signature outerCallbackSource = Make(@void, [("cb", callbackSourceObject)], 1);
        Signature outerCallbackTarget = Make(@void, [("cb", callbackTargetObject)], 1);
        Signature outerCallbackTargetMethod = Make(
            @void,
            [("cb", callbackTargetObject)],
            1,
            declaration: methodDeclaration);
        EmitTernary("compare.callback.sourceToTarget", Compare(outerCallbackSource, outerCallbackTarget));
        EmitTernary("compare.callback.methodTarget", Compare(outerCallbackSource, outerCallbackTargetMethod));

        Signature predReturnString = Make(
            boolean,
            [("value", @string)],
            1,
            predicate: predString);
        Signature predReturnUnion = Make(
            boolean,
            [("value", @string)],
            1,
            predicate: predUnion);
        Signature predReturnThis = Make(
            boolean,
            [("value", @string)],
            1,
            predicate: predThisString);
        Signature predReturnAssertsIdent = Make(
            boolean,
            [("value", @string)],
            1,
            predicate: predAssertsIdent);
        Signature predReturnAssertsThis = Make(
            boolean,
            [("value", @string)],
            1,
            predicate: predAssertsThis);
        Signature returnBooleanNoPredicate = Make(boolean, [("value", @string)], 1);
        EmitTernary("compare.predicate.signatureCovariant", Compare(predReturnString, predReturnUnion));
        EmitTernary("compare.predicate.signatureContravariantFail", Compare(predReturnUnion, predReturnString));
        EmitTernary("compare.predicate.nonPredicateToIdentifier", Compare(returnBooleanNoPredicate, predReturnString));
        EmitTernary("compare.predicate.nonPredicateToThis", Compare(returnBooleanNoPredicate, predReturnThis));
        EmitTernary("compare.predicate.nonPredicateToAssertsIdentifier", Compare(returnBooleanNoPredicate, predReturnAssertsIdent));
        EmitTernary("compare.predicate.nonPredicateToAssertsThis", Compare(returnBooleanNoPredicate, predReturnAssertsThis));

        Signature noArgString = Make(@string, [], 0);
        Emit("wrapper.isAssignable.fail", checker.IsSignatureAssignableTo(noArgNumber, noArgString, false));
        Emit("wrapper.isAssignable.ignoreReturn", checker.IsSignatureAssignableTo(noArgNumber, noArgString, true));
        Emit("wrapper.isAssignable.covariant", checker.IsSignatureAssignableTo(returnString, returnStringNumber, false));
        EmitTernary("wrapper.ignoreTypes.none", Compare(noArgNumber, noArgString, SignatureCheckMode.IgnoreReturnTypes));

        Signature returnNumberNoArgs = Make(number, [], 0);
        Signature returnStringNoArgs = Make(@string, [], 0);
        Signature returnNumberNoArgsConstruct = Make(number, [], 0, flags: SignatureFlags.Construct);
        Signature returnStringNoArgsConstruct = Make(@string, [], 0, flags: SignatureFlags.Construct);

        void CheckDiagnostics(
            string key,
            Signature source,
            Signature target,
            SignatureCheckMode mode = SignatureCheckMode.None)
        {
            var captured = new List<string>();
            ErrorReporter reporter = (Message message, object?[] args) =>
            {
                string text = message.Code.ToString(CultureInfo.InvariantCulture);
                if (args.Length != 0)
                {
                    text += ":" + string.Join("|", args.Select(static arg =>
                        arg is IFormattable formattable
                            ? formattable.ToString(null, CultureInfo.InvariantCulture)
                            : arg?.ToString() ?? string.Empty));
                }

                captured.Add(text);
            };
            Ternary result = checker.CompareSignaturesRelated(
                source,
                target,
                mode,
                true,
                reporter,
                checker.CompareTypesAssignableWorker,
                null);
            Emit($"{key}.result", (int)result);
            Emit($"{key}.diagCount", captured.Count);
            for (int index = 0; index < captured.Count; index++)
            {
                Emit($"{key}.diag{index.ToString(CultureInfo.InvariantCulture)}", captured[index]);
            }
        }

        CheckDiagnostics("diag.arity", twoString, oneString);
        CheckDiagnostics("diag.arityStrict", twoString, oneString, SignatureCheckMode.StrictArity);
        CheckDiagnostics("diag.this", thisNumber, thisString);
        CheckDiagnostics("diag.param", oneNumber, oneStringB);
        CheckDiagnostics("diag.returnCall", returnNumber, returnString);
        CheckDiagnostics("diag.returnConstruct", returnNumberConstruct, returnStringConstruct);
        CheckDiagnostics("diag.returnCallNoArgs", returnNumberNoArgs, returnStringNoArgs);
        CheckDiagnostics("diag.returnConstructNoArgs", returnNumberNoArgsConstruct, returnStringNoArgsConstruct);
        CheckDiagnostics("diag.predicateKind", predReturnThis, predReturnString);
        CheckDiagnostics("diag.predicateIndex", predReturnString, Make(boolean, [("value", @string)], 1, predicate: predNumber1));
        CheckDiagnostics("diag.predicateType", predReturnUnion, predReturnString);

    }

    private sealed class Fixture
    {
        internal readonly Checker Checker;
        internal readonly NodeFactory Factory = new();
        internal readonly Type AnyType;
        internal readonly Type UnknownType;
        internal readonly Type StringType;
        internal readonly Type NumberType;
        internal readonly Type BooleanType;
        internal readonly Type VoidType;
        internal readonly Type NeverType;
        internal readonly Type UndefinedType;
        internal readonly Type NonPrimitiveType;

        internal Fixture(bool strictFunctionTypes)
        {
            Checker = new Checker
            {
                StrictNullChecks = true,
                ExactOptionalPropertyTypes = false,
                StrictFunctionTypes = strictFunctionTypes,
                CompilerOptions = new CompilerOptions(),
            };
            Checker.InitializePrimitiveTypes();
            AnyType = Checker.AnyType!;
            UnknownType = Checker.UnknownType!;
            StringType = Checker.StringType!;
            NumberType = Checker.NumberType!;
            BooleanType = Checker.BooleanType!;
            VoidType = Checker.VoidType!;
            NeverType = Checker.NeverType!;
            UndefinedType = Checker.UndefinedType!;
            NonPrimitiveType = Checker.NonPrimitiveType!;
            Checker.NoTypePredicate = TypePredicate.NewTypePredicate(
                TypePredicateKind.Identifier,
                "<<unresolved>>",
                0,
                AnyType);
            Checker.EmptyGenericType = Checker.NewObjectType(ObjectFlags.Anonymous, null);
            Checker.EmptyObjectType = Checker.NewObjectType(ObjectFlags.Anonymous, null);
            Checker.GlobalArrayType = Checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(Checker, Checker.GlobalArrayType);
            Checker.GlobalReadonlyArrayType = Checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(Checker, Checker.GlobalReadonlyArrayType);
            Checker.AnyArrayType = Checker.CreateTypeReference(Checker.GlobalArrayType, [AnyType]);
            Checker.AnyReadonlyArrayType = Checker.CreateTypeReference(Checker.GlobalReadonlyArrayType, [AnyType]);
        }

        internal Signature MakeSignature(
            Type returnType,
            (string Name, Type Type)[] parameters,
            int minArgumentCount,
            bool rest = false,
            Type? thisType = null,
            TypePredicate? predicate = null,
            SignatureFlags flags = SignatureFlags.None,
            Node? declaration = null,
            Type[]? typeParameters = null)
        {
            Symbol[]? parameterSymbols = null;
            if (parameters.Length != 0)
            {
                parameterSymbols = new Symbol[parameters.Length];
                for (int index = 0; index < parameters.Length; index++)
                {
                    parameterSymbols[index] = MakeSymbol(parameters[index].Name, parameters[index].Type);
                }
            }

            Symbol? thisSymbol = thisType is not null ? MakeSymbol("this", thisType) : null;
            if (rest)
            {
                flags |= SignatureFlags.HasRestParameter;
            }

            return Checker.NewSignature(
                flags,
                declaration,
                typeParameters,
                thisSymbol,
                parameterSymbols,
                returnType,
                predicate,
                minArgumentCount);
        }

        internal Type MakeCallableObject(
            Signature[] callSignatures,
            Signature[]? constructSignatures = null,
            bool withProperty = false)
        {
            Type type = Checker.NewObjectType(ObjectFlags.Anonymous, null);
            SymbolTable? members = null;
            if (withProperty)
            {
                members = SymbolTable.NewSymbolTable();
                Symbol property = Symbol.NewSymbol();
                property.SetName("p");
                property.SetFlags(SymbolFlags.Property);
                Checker.ValueSymbolLinks.Get(property).ResolvedType = NumberType;
                members.Set("p", property);
            }

            Checker.SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, null);
            return type;
        }

        internal Type MakeLazyCallableReference(Signature callSignature)
        {
            Type target = Checker.NewObjectType(ObjectFlags.Interface, null);
            InterfaceType data = target.AsInterfaceType()!;
            Type typeParameter = Checker.NewTypeParameter(null);
            Type thisType = Checker.NewTypeParameter(null);
            thisType.AsTypeParameter().IsThisTypeData = true;
            thisType.AsTypeParameter().Constraint = target;
            data.AllTypeParameters = [typeParameter, thisType];
            data.ThisTypeData = thisType;
            data.Instantiations = new Dictionary<CacheHashKey, Type>();
            data.BaseTypesResolved = true;
            data.DeclaredMembersResolved = true;
            SymbolTable members = SymbolTable.NewSymbolTable();
            Symbol property = Symbol.NewSymbol();
            property.SetName("p");
            property.SetFlags(SymbolFlags.Property);
            Checker.ValueSymbolLinks.Get(property).ResolvedType = typeParameter;
            members.Set("p", property);
            data.DeclaredMembers = members;
            data.DeclaredCallSignatures = [callSignature];
            return Checker.CreateTypeReference(target, [StringType]);
        }

        private Symbol MakeSymbol(string name, Type resolvedType)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetName(name);
            symbol.SetFlags(SymbolFlags.FunctionScopedVariable);
            Checker.ValueSymbolLinks.Get(symbol).ResolvedType = resolvedType;
            return symbol;
        }

        private static void InitializeArrayTarget(Checker checker, Type target)
        {
            Type arrayParameter = checker.NewTypeParameter(null);
            Type arrayThis = checker.NewTypeParameter(null);
            arrayThis.AsTypeParameter().IsThisTypeData = true;
            arrayThis.AsTypeParameter().Constraint = target;
            InterfaceType data = target.AsInterfaceType()!;
            data.AllTypeParameters = [arrayParameter, arrayThis];
            data.ThisTypeData = arrayThis;
            data.Instantiations = new Dictionary<CacheHashKey, Type>();
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = SymbolTable.NewSymbolTable();
            data.DeclaredIndexInfos = [IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, false, null)];
            data.BaseTypesResolved = true;
        }
    }
}
