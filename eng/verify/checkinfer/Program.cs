// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/inference.go,
// checker.go, mapper.go, and checker_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic differential verifier for inference
// contexts, candidate collection, priority replacement, result synthesis,
// mapper fixing, constraints/defaults, contextual returns, contextual signature
// instantiation, ordinary generic calls, and explicit unsupported boundaries.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
using Type = TypeScriptCS.Checker.Type;

namespace CheckInferVerifier;

internal static class Program
{
    private const string InferenceSource = """
        interface Box<out T> { value: T; }
        interface Fn<A> { (y: A): number; }
        declare function identity<T>(x: T): T;
        declare function discard<T>(x: T): void;
        declare function pair<T, U>(a: T, b: U): [T, U];
        declare function pick<T>(a: T, b: T): T;
        declare function list<T>(x: T[]): T[];
        declare function unbox<T>(box: Box<T>): T;
        declare function badRest<T>(...args: T): void;
        declare function constrained<T extends string>(x: T): T;
        declare function bounded<T extends string | number>(x: T): T;
        declare function unionParam<T>(x: T | "literal"): T;
        declare function make<T>(): T;
        declare function withDefault<T extends string = "fallback">(x?: T): T;
        declare function fallbackDefault<T = boolean, U = T>(x: U): T | U;
        declare function sourceGeneric<T>(x: T): T[];
        declare function sourceReturn<T>(): T[];
        declare function contextualSignature(x: string): number[];
        declare function factory<T>(x: T): Fn<T>;
        declare function second<T>(x: T): T;

        identity(42);
        identity("hello");
        identity(true);
        discard(1);
        pair(1, "two");
        pick(1, 2);
        pick("x", "y");
        badRest(1);
        constrained("ok");
        constrained(1);
        bounded(true);
        unionParam("literal");
        unionParam(42);
        const contextual: string = make();
        const contextualArg: string = identity(42);
        withDefault();
        fallbackDefault(1);
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupported = VerifyUnsupportedBranches();
            Console.WriteLine(
                $"PASS check inference: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go/C# observations cover identities, multi-parameter calls, direct candidates, " +
                "priority replacement, array references, widening, mapper fixing, cloning, " +
                "signature instantiation, contextual returns, constraints/defaults, and " +
                "contextual-signature linking; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unported branches failed explicitly.");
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

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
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

        string FormatType(Type type)
        {
            string detail = "-";
            if ((type.Flags() & TypeFlags.StringLiteral) != 0)
            {
                detail = "s=" + Checker.GetStringLiteralValue(type);
            }
            else if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
            {
                detail = "n=" + Checker.GetNumberLiteralValue(type).ToString();
            }
            else if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
            {
                detail = "b=" + (Checker.GetBooleanLiteralValue(type) ? "true" : "false");
            }
            else if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
            {
                Type[] types = type.Types() ?? [];
                detail = ((type.Flags() & TypeFlags.Union) != 0 ? "u=" : "x=") +
                    string.Join("|", types.Select(FormatType));
            }
            else if ((type.Flags() & TypeFlags.Intrinsic) != 0)
            {
                detail = "i=" + type.AsIntrinsicType().IntrinsicName();
            }

            int fresh = Checker.IsFreshLiteralType(type) ? 1 : 0;
            return $"f={(uint)type.Flags():X};o={(uint)type.ObjectFlags():X};fr={fresh};d={detail}";
        }

        string FormatTypes(IEnumerable<Type> types) => string.Join(",", types.Select(FormatType));

        SourceFile file = ParseAndBind(InferenceSource);
        Node[] declarations = FindAll(file, Kind.FunctionDeclaration);
        Node[] calls = FindAll(file, Kind.CallExpression);
        if (declarations.Length != 18 || calls.Length != 17)
        {
            throw new InvalidDataException(
                $"Expected 18 declarations and 17 calls, got {declarations.Length.ToString(CultureInfo.InvariantCulture)} and {calls.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        Checker checker = CreateChecker(strictNullChecks: true);
        var signatures = new Dictionary<string, Signature>(StringComparer.Ordinal);
        foreach (Node declaration in declarations)
        {
            string name = NodeAccessors.Text(NodeAccessors.Name(declaration)!) ??
                throw new InvalidOperationException("Function declaration has no name.");
            signatures.Add(name, checker.GetSignatureFromDeclaration(declaration));
        }

        for (int index = 0; index < calls.Length; index++)
        {
            if (index == 7)
            {
                continue;
            }

            Node call = calls[index];
            string name = NodeAccessors.Text(NodeAccessors.Expression(call)!) ??
                throw new InvalidOperationException("Call expression has no callee name.");
            Signature signature = signatures[name];
            Node[] args = checker.GetEffectiveCallArguments(call);
            string prefix = $"call.{index}.{name}";
            Emit(prefix + ".arity", checker.HasCorrectArity(call, args, signature, false));
            bool applicable = checker.TryInferGenericCallCandidate(
                call,
                signature,
                args,
                checker.SubtypeRelation,
                CheckMode.Normal,
                out InferredGenericCall? result);
            Emit(prefix + ".applicable", applicable);
            if (result is null)
            {
                throw new InvalidDataException($"Generic call {index.ToString(CultureInfo.InvariantCulture)} produced no inference result.");
            }

            if (index == 13 &&
                (result.Context.ReturnMapper is null ||
                 result.TypeArguments[0].Flags() != TypeFlags.String))
            {
                throw new InvalidDataException(
                    "Contextual return inference did not infer the contextual string type for make().");
            }

            if (index == 14 &&
                (result.Context.ReturnMapper is null ||
                 (result.TypeArguments[0].Flags() & TypeFlags.NumberLiteral) == 0))
            {
                throw new InvalidDataException(
                    "Argument inference did not replace contextual return inference for identity(42).");
            }

            Emit(prefix + ".typeArgs", FormatTypes(result.TypeArguments));
            Emit(prefix + ".candidateCounts", string.Join(
                ",",
                result.Context.Inferences.Select(info =>
                    (info.CandidatesData?.Count ?? 0).ToString(CultureInfo.InvariantCulture) + ":" +
                    (info.ContraCandidatesData?.Count ?? 0).ToString(CultureInfo.InvariantCulture))));
            Emit(prefix + ".candidates", string.Join(
                "|",
                result.Context.Inferences.Select(info =>
                    FormatTypes(info.CandidatesData ?? []))));
            Emit(prefix + ".priorities", string.Join(
                ",",
                result.Context.Inferences.Select(info => ((int)info.Priority).ToString(CultureInfo.InvariantCulture))));
            Emit(prefix + ".topLevel", string.Join(
                ",",
                result.Context.Inferences.Select(info => info.TopLevel ? "true" : "false")));
            Emit(prefix + ".resultParam0", FormatType(
                checker.GetTypeAtPosition(result.InstantiatedSignature, 0)));
            Emit(prefix + ".resultReturn", FormatType(
                checker.GetReturnTypeOfSignature(result.InstantiatedSignature)));

            TypeMapper? mapper = checker.GetMapperFromContext(result.Context);
            Emit(prefix + ".mapperPresent", mapper is not null);
            Emit(prefix + ".beforeMapFixed", string.Join(
                ",",
                result.Context.Inferences.Select(info => info.IsFixed ? "true" : "false")));
            Type firstParameter = signature.TypeParameters()![0];
            Type? mapped = mapper is null ? null : checker.InstantiateType(firstParameter, mapper);
            Emit(prefix + ".mappedSame", ReferenceEquals(mapped, result.TypeArguments[0]));
            Emit(prefix + ".afterMapFirstFixed", result.Context.Inferences[0].IsFixed);
            Emit(prefix + ".returnMapperPresent", result.Context.ReturnMapper is not null);
        }

        Signature identity = signatures["identity"];
        Type identityT = identity.TypeParameters()![0];
        Signature list = signatures["list"];
        Type listT = list.TypeParameters()![0];
        Signature pair = signatures["pair"];
        Type pairT = pair.TypeParameters()![0];

        Type arraySource = checker.CreateArrayType(checker.GetStringLiteralType("z"));
        Type arrayTarget = checker.CreateArrayType(listT);
        InferenceContext arrayContext = checker.NewInferenceContext(
            [listT],
            list,
            InferenceFlags.None,
            null);
        checker.InferTypes(
            arrayContext.Inferences,
            arraySource,
            arrayTarget,
            InferencePriority.None,
            false);
        Emit("direct.array.candidateCounts", (arrayContext.Inferences[0].CandidatesData?.Count ?? 0).ToString(CultureInfo.InvariantCulture));
        Emit("direct.array.candidates", FormatTypes(arrayContext.Inferences[0].CandidatesData ?? []));
        Emit("direct.array.topLevel", arrayContext.Inferences[0].TopLevel);
        Emit("direct.array.result", FormatType(checker.GetInferredType(arrayContext, 0)));

        Node interfaceDeclaration = FindAll(file, Kind.InterfaceDeclaration).Single(node =>
            NodeAccessors.Text(NodeAccessors.Name(node)!) == "Box");
        Symbol boxSymbol = NodeCasts.AsInterfaceDeclaration(interfaceDeclaration).Symbol
            ?? throw new InvalidOperationException("Bound Box interface has no symbol.");
        Type declaredBox = checker.GetDeclaredTypeOfSymbol(boxSymbol);
        Type boxOfString = checker.CreateTypeReference(declaredBox, [checker.StringType!]);
        Signature unbox = signatures["unbox"];
        Type unboxT = unbox.TypeParameters()![0];
        Type boxOfT = checker.CreateTypeReference(declaredBox, [unboxT]);
        InferenceContext boxContext = checker.NewInferenceContext(
            [unboxT],
            unbox,
            InferenceFlags.None,
            null);
        checker.InferTypes(
            boxContext.Inferences,
            boxOfString,
            boxOfT,
            InferencePriority.None,
            false);
        Emit("direct.box.candidateCount", boxContext.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("direct.box.candidates", FormatTypes(boxContext.Inferences[0].CandidatesData ?? []));
        Emit("direct.box.result", FormatType(checker.GetInferredType(boxContext, 0)));
        Type? instantiatedBox = checker.InstantiateType(boxOfT, checker.GetMapperFromContext(boxContext));
        Emit("direct.box.instantiatedSameSource", ReferenceEquals(instantiatedBox, boxOfString));
        Emit("direct.box.fixed", boxContext.Inferences[0].IsFixed);

        Type numberOne = checker.GetNumberLiteralType(new Number(1));
        Type numberTwo = checker.GetNumberLiteralType(new Number(2));
        InferenceContext multiple = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.None,
            null);
        checker.InferTypes(multiple.Inferences, numberOne, identityT, InferencePriority.None, false);
        checker.InferTypes(multiple.Inferences, numberTwo, identityT, InferencePriority.None, false);
        Emit("direct.multiple.candidateCount", multiple.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("direct.multiple.candidates", FormatTypes(multiple.Inferences[0].CandidatesData ?? []));
        Emit("direct.multiple.priority", (int)multiple.Inferences[0].Priority);
        Emit("direct.multiple.result", FormatType(checker.GetInferredType(multiple, 0)));

        InferenceContext priority = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.None,
            null);
        checker.InferTypes(
            priority.Inferences,
            checker.GetStringLiteralType("unused"),
            identityT,
            InferencePriority.ReturnType,
            false);
        checker.InferTypes(
            priority.Inferences,
            checker.GetNumberLiteralType(new Number(7)),
            identityT,
            InferencePriority.None,
            false);
        Emit("direct.priority.candidateCount", priority.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("direct.priority.candidates", FormatTypes(priority.Inferences[0].CandidatesData ?? []));
        Emit("direct.priority.priority", (int)priority.Inferences[0].Priority);
        Emit("direct.priority.result", FormatType(checker.GetInferredType(priority, 0)));

        InferenceContext normal = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.None,
            null);
        Emit("default.normal", FormatType(checker.GetInferredType(normal, 0)));
        InferenceContext noDefault = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.NoDefault,
            null);
        Emit("default.noDefault", FormatType(checker.GetInferredType(noDefault, 0)));
        InferenceContext anyDefault = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.AnyDefault,
            null);
        Emit("default.anyDefault", FormatType(checker.GetInferredType(anyDefault, 0)));

        InferenceContext original = checker.NewInferenceContext(
            [identityT],
            identity,
            InferenceFlags.None,
            null);
        InferenceContext cloned = checker.CloneInferenceContext(original, InferenceFlags.NoDefault)!;
        checker.InferTypes(original.Inferences, checker.GetStringLiteralType("x"), identityT, InferencePriority.None, false);
        Emit("clone.originalCandidates", original.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("clone.cloneCandidates", cloned.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("clone.originalResult", FormatType(checker.GetInferredType(original, 0)));
        Emit("clone.cloneDefault", FormatType(checker.GetInferredType(cloned, 0)));

        InferenceContext cloneSource = checker.NewInferenceContext(
            [pairT, pair.TypeParameters()![1]],
            pair,
            InferenceFlags.None,
            null);
        checker.InferTypes(cloneSource.Inferences, numberOne, pairT, InferencePriority.None, false);
        InferenceContext? inferredPart = checker.CloneInferredPartOfContext(cloneSource);
        Emit("clone.inferredPartPresent", inferredPart is not null);
        Emit("clone.inferredPartCount", inferredPart?.Inferences.Length ?? -1);
        Emit("clone.inferredPartOverlap", inferredPart is not null && Checker.HasOverlappingInferences(cloneSource.Inferences, inferredPart.Inferences));

        InferenceContext mergeTarget = checker.NewInferenceContext([identityT], identity, InferenceFlags.None, null);
        InferenceContext mergeSource = checker.NewInferenceContext([identityT], identity, InferenceFlags.None, null);
        checker.InferTypes(mergeSource.Inferences, numberOne, identityT, InferencePriority.None, false);
        Checker.MergeInferences(mergeTarget.Inferences, mergeSource.Inferences);
        Emit("merge.identity", ReferenceEquals(mergeTarget.Inferences[0], mergeSource.Inferences[0]));
        Emit("merge.candidateCount", mergeTarget.Inferences[0].CandidatesData?.Count ?? 0);

        InferenceContext contra = checker.NewInferenceContext([identityT], identity, InferenceFlags.None, null);
        checker.InferTypes(
            contra.Inferences,
            checker.GetStringLiteralType("contra"),
            identityT,
            InferencePriority.None,
            contravariant: true);
        Emit("contra.candidateCount", contra.Inferences[0].CandidatesData?.Count ?? 0);
        Emit("contra.contraCount", contra.Inferences[0].ContraCandidatesData?.Count ?? 0);
        Emit("contra.result", FormatType(checker.GetInferredType(contra, 0)));

        InferenceContext fixing = checker.NewInferenceContext([identityT], identity, InferenceFlags.None, null);
        checker.InferTypes(fixing.Inferences, checker.GetNumberLiteralType(new Number(9)), identityT, InferencePriority.None, false);
        Type fixedExpected = checker.GetInferredType(fixing, 0);
        TypeMapper fixingMapper = checker.GetMapperFromContext(fixing)!;
        Emit("fixing.before", fixing.Inferences[0].IsFixed);
        Type fixedActual = checker.InstantiateType(identityT, fixingMapper)!;
        Emit("fixing.same", ReferenceEquals(fixedExpected, fixedActual));
        Emit("fixing.after", fixing.Inferences[0].IsFixed);
        Emit("fixing.distinctMapper", !ReferenceEquals(fixingMapper, fixing.NonFixingMapper));

        Signature constrained = signatures["constrained"];
        Signature bounded = signatures["bounded"];
        Signature withDefault = signatures["withDefault"];
        Signature fallbackDefault = signatures["fallbackDefault"];
        Signature sourceGeneric = signatures["sourceGeneric"];
        Signature sourceReturn = signatures["sourceReturn"];
        Signature contextualSignature = signatures["contextualSignature"];
        Signature factory = signatures["factory"];
        Signature second = signatures["second"];

        Type constrainedT = constrained.TypeParameters()![0];
        Type withDefaultT = withDefault.TypeParameters()![0];
        Type? resolvedConstraint = checker.GetConstraintOfTypeParameterForInference(constrainedT);
        Type? resolvedDefault = checker.GetDefaultFromTypeParameterForInference(withDefaultT);
        Emit("constraint.resolved", FormatType(resolvedConstraint!));
        Emit("constraint.bounded", FormatType(checker.GetConstraintOfTypeParameterForInference(bounded.TypeParameters()![0])!));
        Emit("default.resolved", FormatType(resolvedDefault!));

        Signature withDefaultInstantiation = checker.GetSignatureInstantiation(
            withDefault,
            null,
            isJavaScript: false,
            inferredTypeParameters: null);
        Emit("instantiation.withDefault.param0", FormatType(
            checker.GetTypeAtPosition(withDefaultInstantiation, 0)));
        Emit("instantiation.withDefault.return", FormatType(
            checker.GetReturnTypeOfSignature(withDefaultInstantiation)));

        Signature fallbackInstantiation = checker.GetSignatureInstantiation(
            fallbackDefault,
            [checker.NumberType!],
            isJavaScript: false,
            inferredTypeParameters: null);
        Emit("instantiation.fallback.param0", FormatType(
            checker.GetTypeAtPosition(fallbackInstantiation, 0)));
        Emit("instantiation.fallback.return", FormatType(
            checker.GetReturnTypeOfSignature(fallbackInstantiation)));

        Signature parameterContext = checker.InstantiateSignatureInContextOf(
            sourceGeneric,
            contextualSignature,
            inferenceContext: null,
            compareTypes: null);
        Emit("contextSignature.parameter.param0", FormatType(
            checker.GetTypeAtPosition(parameterContext, 0)));
        Emit("contextSignature.parameter.return", FormatType(
            checker.GetReturnTypeOfSignature(parameterContext)));

        Signature returnContext = checker.InstantiateSignatureInContextOf(
            sourceReturn,
            contextualSignature,
            inferenceContext: null,
            compareTypes: null);
        Emit("contextSignature.return.paramCount", checker.GetParameterCount(returnContext));
        Emit("contextSignature.return.return", FormatType(
            checker.GetReturnTypeOfSignature(returnContext)));

        Node fnInterfaceDeclaration = FindAll(file, Kind.InterfaceDeclaration).Single(node =>
            NodeAccessors.Text(NodeAccessors.Name(node)!) == "Fn");
        Symbol fnSymbol = NodeCasts.AsInterfaceDeclaration(fnInterfaceDeclaration).Symbol
            ?? throw new InvalidOperationException("Bound Fn interface has no symbol.");
        Type declaredFn = checker.GetDeclaredTypeOfSymbol(fnSymbol);
        factory.ResolvedReturnType = checker.CreateTypeReference(
            declaredFn,
            [factory.TypeParameters()![0]]);
        Type inferredTypeParameter = pair.TypeParameters()![1];
        Signature factoryInstantiation = checker.GetSignatureInstantiation(
            factory,
            [checker.StringType!],
            isJavaScript: false,
            [inferredTypeParameter]);
        Type factoryReturn = checker.GetReturnTypeOfSignature(factoryInstantiation);
        Signature? factoryReturnSignature = checker.GetSingleCallOrConstructSignature(factoryReturn);
        Emit("instantiation.special.returnSignaturePresent", factoryReturnSignature is not null);
        Type[] returnTypeParameters = factoryReturnSignature?.TypeParameters() ?? [];
        Emit("instantiation.special.returnTypeParameterCount", returnTypeParameters.Length);
        Emit("instantiation.special.sameInferredTypeParameter",
            returnTypeParameters.Length == 1 && ReferenceEquals(returnTypeParameters[0], inferredTypeParameter));
        Emit("instantiation.special.param0", FormatType(
            checker.GetTypeAtPosition(factoryInstantiation, 0)));
        Emit("instantiation.special.returnTypeParameter0", FormatType(
            checker.GetTypeAtPosition(factoryReturnSignature!, 0)));
        Emit("instantiation.special.returnReturn", FormatType(
            checker.GetReturnTypeOfSignature(factoryReturnSignature!)));
        Emit("instantiation.special.singleSignatureFlag",
            (factoryReturn.ObjectFlags() & ObjectFlags.SingleSignatureType) != 0);
        Emit("instantiation.special.objectCached",
            ReferenceEquals(checker.GetOrCreateTypeFromSignature(factoryReturnSignature!), factoryReturn));

        Signature canonical = checker.GetCanonicalSignature(identity);
        Emit("canonical.distinct", !ReferenceEquals(canonical, identity));
        Emit("canonical.cachedSame", ReferenceEquals(checker.GetCanonicalSignature(identity), canonical));
        Emit("canonical.typeParameterCount", canonical.TypeParameters()?.Length ?? 0);
        Emit("canonical.param0SameOriginal", ReferenceEquals(
            checker.GetTypeAtPosition(canonical, 0),
            identityT));
        Emit("canonical.returnSameOriginal", ReferenceEquals(
            checker.GetReturnTypeOfSignature(canonical),
            identityT));

        Type secondT = second.TypeParameters()![0];
        InferenceContext uniqueContext = checker.NewInferenceContext([], identity, InferenceFlags.None, null);
        uniqueContext.InferredTypeParameters = [identityT];
        Type[] unique = checker.GetUniqueTypeParameters(uniqueContext, second.TypeParameters()!);
        Emit("unique.typeParameterCount", unique.Length);
        Emit("unique.name", unique[0].SymbolValue?.Name() ?? string.Empty);
        Emit("unique.targetSame", ReferenceEquals(
            unique[0].AsTypeParameter().TargetData,
            secondT));
        Emit("unique.mapperPresent", unique[0].AsTypeParameter().Mapper is not null);
        InferenceContext noCollisionContext = checker.NewInferenceContext([], identity, InferenceFlags.None, null);
        Type[] noCollision = checker.GetUniqueTypeParameters(
            noCollisionContext,
            second.TypeParameters()!);
        Emit("unique.noCollisionSame", ReferenceEquals(noCollision[0], secondT));

        return lines;
    }

    private static int VerifyUnsupportedBranches()
    {
        int count = 0;
        SourceFile file = ParseAndBind(InferenceSource);
        Node[] declarations = FindAll(file, Kind.FunctionDeclaration);
        Node[] calls = FindAll(file, Kind.CallExpression);
        Checker checker = CreateChecker(strictNullChecks: true);
        Node declaration = declarations.Single(node =>
            NodeAccessors.Text(NodeAccessors.Name(node)!) == "badRest");
        Signature signature = checker.GetSignatureFromDeclaration(declaration);
        Node call = calls[7];
        Node[] args = checker.GetEffectiveCallArguments(call);
        ExpectNotSupported(() =>
        {
            _ = checker.TryInferGenericCallCandidate(
                call,
                signature,
                args,
                checker.SubtypeRelation,
                CheckMode.Normal,
                out _);
        }, "Non-array rest generic inference");
        count++;

        SourceFile explicitFile = ParseAndBind(
            "declare function identity<T>(x: T): T; identity<number>(1);");
        Checker explicitChecker = CreateChecker(strictNullChecks: true);
        Signature explicitSignature = explicitChecker.GetSignatureFromDeclaration(
            FindAll(explicitFile, Kind.FunctionDeclaration).Single());
        Node explicitCall = FindAll(explicitFile, Kind.CallExpression).Single();
        Node[] explicitArgs = explicitChecker.GetEffectiveCallArguments(explicitCall);
        ExpectNotSupported(() =>
        {
            _ = explicitChecker.TryInferGenericCallCandidate(
                explicitCall,
                explicitSignature,
                explicitArgs,
                explicitChecker.SubtypeRelation,
                CheckMode.Normal,
                out _);
        }, "Explicit type-argument node inference");
        count++;

        SourceFile looseFile = ParseAndBind(
            "interface Loose<T> { value: T; } declare function loose<T>(x: Loose<T>): T;");
        Checker looseChecker = CreateChecker(strictNullChecks: true);
        Node looseInterface = FindAll(looseFile, Kind.InterfaceDeclaration).Single();
        Symbol looseSymbol = NodeCasts.AsInterfaceDeclaration(looseInterface).Symbol
            ?? throw new InvalidOperationException("Bound Loose interface has no symbol.");
        Type declaredLoose = looseChecker.GetDeclaredTypeOfSymbol(looseSymbol);
        Type looseOfString = looseChecker.CreateTypeReference(declaredLoose, [looseChecker.StringType!]);
        Signature looseSignature = looseChecker.GetSignatureFromDeclaration(
            FindAll(looseFile, Kind.FunctionDeclaration).Single());
        Type looseT = looseSignature.TypeParameters()![0];
        Type looseOfT = looseChecker.CreateTypeReference(declaredLoose, [looseT]);
        InferenceContext looseContext = looseChecker.NewInferenceContext(
            [looseT],
            looseSignature,
            InferenceFlags.None,
            null);
        ExpectNotSupported(
            () => looseChecker.InferTypes(
                looseContext.Inferences,
                looseOfString,
                looseOfT,
                InferencePriority.None,
                false),
            "Implicit structural variance computation");
        count++;
        return count;
    }

    private static void ExpectNotSupported(Action action, string feature)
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
            $"{feature} must fail explicitly until its upstream dependencies are ported.");
    }

    private static Checker CreateChecker(bool strictNullChecks)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            ArrayVariances = [VarianceFlags.Covariant],
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        Type arrayTarget = checker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType arrayData = arrayTarget.AsInterfaceType()!;
        Type arrayParameter = checker.NewTypeParameter(null);
        Type arrayThis = checker.NewTypeParameter(null);
        arrayThis.AsTypeParameter().IsThisTypeData = true;
        arrayData.AllTypeParameters = [arrayParameter, arrayThis];
        arrayData.ThisTypeData = arrayThis;
        arrayData.Instantiations = new Dictionary<CacheHashKey, Type>();
        arrayData.DeclaredMembers = SymbolTable.NewSymbolTable();
        arrayData.DeclaredMembersResolved = true;
        arrayData.BaseTypesResolved = true;
        arrayTarget.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        checker.GlobalArrayType = arrayTarget;
        checker.GlobalReadonlyArrayType = arrayTarget;
        checker.AnyArrayType = checker.CreateTypeReference(arrayTarget, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.AnyArrayType;
        return checker;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/inference.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node[] FindAll(Node root, Kind kind)
    {
        var found = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                found.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found.ToArray();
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
            if (File.Exists(Path.Combine(fullPath, "checker", "inference.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "mapper.go")))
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
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath))
        {
            throw new FileNotFoundException("Required Go oracle input was not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkinfer-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/checkinferoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                "package main\n\n" +
                "import (\n\t\"bufio\"\n\t\"fmt\"\n\t\"os\"\n\n" +
                "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n)\n\n" +
                "func main() {\n\tw := bufio.NewWriter(os.Stdout)\n" +
                "\tfor _, line := range checker.RunTSCSInferOracle() {\n" +
                "\t\tif _, err := fmt.Fprintln(w, line); err != nil { panic(err) }\n\t}\n" +
                "\tif err := w.Flush(); err != nil { panic(err) }\n}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_infer_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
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
}
