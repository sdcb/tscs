// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/types.go,
// checker.go, relater.go, and utilities.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// checker signature slice using a temporary Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using Type = TypeScriptCS.Checker.Type;

namespace SignaturesVerifier;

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

            Console.WriteLine(
                $"PASS checker signatures: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover flags, IDs, lazy extras, structured signatures, " +
                "links, rest/optional helpers, and type-argument arity.");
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

        Emit("flags.none", (uint)SignatureFlags.None);
        Emit("flags.hasRest", (uint)SignatureFlags.HasRestParameter);
        Emit("flags.hasLiteral", (uint)SignatureFlags.HasLiteralTypes);
        Emit("flags.construct", (uint)SignatureFlags.Construct);
        Emit("flags.abstract", (uint)SignatureFlags.Abstract);
        Emit("flags.innerCall", (uint)SignatureFlags.IsInnerCallChain);
        Emit("flags.outerCall", (uint)SignatureFlags.IsOuterCallChain);
        Emit("flags.untypedJS", (uint)SignatureFlags.IsUntypedSignatureInJSFile);
        Emit("flags.nonInferrable", (uint)SignatureFlags.IsNonInferrable);
        Emit("flags.overloadCandidate", (uint)SignatureFlags.IsSignatureCandidateForOverloadFailure);
        Emit("flags.noPredicate", (uint)SignatureFlags.NoTypePredicate);
        Emit("flags.propagating", (uint)SignatureFlags.PropagatingFlags);
        Emit("flags.callChain", (uint)SignatureFlags.CallChainFlags);

        var factory = new NodeFactory();
        static Symbol MakeSymbol(string name)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetName(name);
            return symbol;
        }

        var checker = new Checker();
        Node declaration = factory.NewIdentifier("signature");
        var returnType = new Type();
        Symbol thisParameter = MakeSymbol("this");
        Symbol[] parameters = [MakeSymbol("a"), MakeSymbol("b"), MakeSymbol("c")];
        SignatureFlags rawFlags = SignatureFlags.HasRestParameter |
            SignatureFlags.HasLiteralTypes |
            SignatureFlags.Abstract |
            SignatureFlags.IsInnerCallChain |
            SignatureFlags.NoTypePredicate |
            (SignatureFlags)(1u << 31);
        Emit("sig.counter.initial", checker.SignatureCount);
        Signature first = checker.NewSignature(
            rawFlags,
            declaration,
            null,
            null,
            parameters,
            returnType,
            null,
            7);
        Emit("sig.first.id", (uint)first.Id());
        Emit("sig.first.count", checker.SignatureCount);
        Emit("sig.first.rawFlags", (uint)first.FlagsValue);
        Emit("sig.first.flags", (uint)first.Flags());
        Emit("sig.first.minArgumentCount", first.MinArgumentCount());
        Emit("sig.first.resolvedMin", first.ResolvedMinArgumentCountValue);
        Emit("sig.first.declaration", ReferenceEquals(first.Declaration(), declaration));
        Emit("sig.first.return", ReferenceEquals(first.ResolvedReturnType, returnType));
        Emit("sig.first.targetNil", first.Target() is null);
        Emit("sig.first.paramsSame", ReferenceEquals(first.Parameters(), parameters));
        Emit("sig.first.paramsLen", first.Parameters()!.Length);
        Emit("sig.first.paramsNames", SymbolNames(first.Parameters()));
        Emit("sig.first.typeParamsNil", first.TypeParameters() is null);
        Emit("sig.first.thisNil", first.ThisParameter() is null);
        Emit("sig.first.extraNil", first.Extra is null);
        Emit("sig.first.predicateNil", first.GetResolvedTypePredicate(checker) is null);
        Emit("sig.first.compositeNil", first.GetComposite() is null);
        Emit("sig.first.isolatedNil", first.GetIsolatedSignatureType() is null);
        Emit("sig.first.hasRest", first.HasRestParameter());

        Node secondDeclaration = factory.NewIdentifier("second");
        var secondReturn = new Type();
        TypePredicate predicate = TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "p",
            0,
            secondReturn);
        Signature second = checker.NewSignature(
            SignatureFlags.Construct | SignatureFlags.Abstract,
            secondDeclaration,
            Array.Empty<Type>(),
            thisParameter,
            null,
            secondReturn,
            predicate,
            -4);
        Emit("sig.second.id", (uint)second.Id());
        Emit("sig.second.count", checker.SignatureCount);
        Emit("sig.second.paramsNil", second.Parameters() is null);
        Emit("sig.second.typeParamsNonNil", second.TypeParameters() is not null);
        Emit("sig.second.typeParamsLen", second.TypeParameters()!.Length);
        Emit("sig.second.thisSame", ReferenceEquals(second.ThisParameter(), thisParameter));
        Emit("sig.second.predicateSame", ReferenceEquals(second.GetResolvedTypePredicate(checker), predicate));
        Emit("sig.second.extraNil", second.Extra is null);
        Emit("sig.second.min", second.MinArgumentCount());
        Emit("sig.second.resolvedMin", second.ResolvedMinArgumentCountValue);
        Emit("sig.second.targetNil", second.Target() is null);

        var otherChecker = new Checker();
        Signature otherSignature = otherChecker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("sig.other.id", (uint)otherSignature.Id());
        Emit("sig.other.count", otherChecker.SignatureCount);
        Emit("sig.other.notSame", !ReferenceEquals(otherSignature, first));

        var wrapped = new Checker { SignatureCount = uint.MaxValue };
        Signature wrappedSignature = wrapped.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("sig.wrap.id", (uint)wrappedSignature.Id());
        Emit("sig.wrap.count", wrapped.SignatureCount);

        var extraChecker = new Checker();
        TypePredicate sentinel = TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "<<unresolved>>",
            0,
            null);
        extraChecker.NoTypePredicate = sentinel;
        Signature lazy = extraChecker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("extra.lazy.initial", lazy.Extra is null);
        Emit("extra.lazy.predicateNil", lazy.GetResolvedTypePredicate(extraChecker) is null);
        lazy.SetResolvedTypePredicate(extraChecker, null);
        Emit("extra.lazy.nullStaysNil", lazy.Extra is null);
        lazy.SetResolvedTypePredicate(extraChecker, sentinel);
        Emit("extra.sentinel.rawFlag", (lazy.FlagsValue & SignatureFlags.NoTypePredicate) != 0);
        Emit("extra.sentinel.storedNil", lazy.Extra is null);
        Emit("extra.sentinel.returnedSame", ReferenceEquals(lazy.GetResolvedTypePredicate(extraChecker), sentinel));
        Emit("extra.sentinel.publicFlags", (uint)lazy.Flags());
        TypePredicate normalPredicate = TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "value",
            1,
            new Type());
        lazy.SetResolvedTypePredicate(extraChecker, normalPredicate);
        Emit("extra.normal.rawFlag", (lazy.FlagsValue & SignatureFlags.NoTypePredicate) != 0);
        Emit("extra.normal.returnedSame", ReferenceEquals(lazy.GetResolvedTypePredicate(extraChecker), normalPredicate));
        Emit("extra.normal.allocated", lazy.Extra is not null);
        Emit("extra.normal.storedSame", lazy.Extra is not null && ReferenceEquals(lazy.Extra.ResolvedTypePredicateData, normalPredicate));
        lazy.SetResolvedTypePredicate(extraChecker, sentinel);
        Emit("extra.sentinelAgain.rawFlag", (lazy.FlagsValue & SignatureFlags.NoTypePredicate) != 0);
        Emit("extra.sentinelAgain.allocated", lazy.Extra is not null);
        Emit("extra.sentinelAgain.storedNil", lazy.Extra is not null && lazy.Extra.ResolvedTypePredicateData is null);
        Emit("extra.sentinelAgain.returnedSame", ReferenceEquals(lazy.GetResolvedTypePredicate(extraChecker), sentinel));
        lazy.SetResolvedTypePredicate(extraChecker, null);
        Emit("extra.cleared.rawFlag", (lazy.FlagsValue & SignatureFlags.NoTypePredicate) != 0);
        Emit("extra.cleared.returnedNil", lazy.GetResolvedTypePredicate(extraChecker) is null);
        Emit("extra.cleared.kept", lazy.Extra is not null);
        SignatureExtra heldExtra = lazy.Extra!;
        lazy.SetTypeParameters(extraChecker, null);
        Emit("extra.typeParams.nilGetter", lazy.TypeParameters() is null);
        Emit("extra.typeParams.nilKept", ReferenceEquals(lazy.Extra, heldExtra));
        lazy.SetTypeParameters(extraChecker, Array.Empty<Type>());
        Emit("extra.typeParams.emptyNonNil", lazy.TypeParameters() is not null);
        Emit("extra.typeParams.emptyLen", lazy.TypeParameters()!.Length);
        Emit("extra.typeParams.emptyKept", ReferenceEquals(lazy.Extra, heldExtra));
        Type[] typeList = [new Type(), new Type()];
        lazy.SetTypeParameters(extraChecker, typeList);
        Emit("extra.typeParams.listSame", ReferenceEquals(lazy.TypeParameters(), typeList));
        Emit("extra.typeParams.listLen", lazy.TypeParameters()!.Length);
        Emit("extra.typeParams.listKept", ReferenceEquals(lazy.Extra, heldExtra));
        Symbol thisSymbol = MakeSymbol("this-param");
        lazy.SetThisParameter(extraChecker, thisSymbol);
        Emit("extra.this.same", ReferenceEquals(lazy.ThisParameter(), thisSymbol));
        Emit("extra.this.kept", ReferenceEquals(lazy.Extra, heldExtra));
        var composite = new CompositeSignature
        {
            IsUnionData = true,
            SignaturesData = [first, second],
        };
        lazy.SetComposite(extraChecker, composite);
        Emit("extra.composite.same", ReferenceEquals(lazy.GetComposite(), composite));
        Emit("extra.composite.kept", ReferenceEquals(lazy.Extra, heldExtra));
        var isolated = new Type();
        lazy.EnsureExtra(extraChecker).IsolatedSignatureType = isolated;
        Emit("extra.isolated.same", ReferenceEquals(lazy.GetIsolatedSignatureType(), isolated));
        lazy.SetThisParameter(extraChecker, null);
        Emit("extra.this.cleared", lazy.ThisParameter() is null);
        Emit("extra.this.clearedKept", ReferenceEquals(lazy.Extra, heldExtra));
        Emit("extra.this.compositeRetained", ReferenceEquals(lazy.GetComposite(), composite));
        Emit("extra.this.isolatedRetained", ReferenceEquals(lazy.GetIsolatedSignatureType(), isolated));
        lazy.SetComposite(extraChecker, null);
        Emit("extra.composite.cleared", lazy.GetComposite() is null);
        Emit("extra.composite.clearedKept", ReferenceEquals(lazy.Extra, heldExtra));
        Emit("extra.composite.isolatedRetained", ReferenceEquals(lazy.GetIsolatedSignatureType(), isolated));
        lazy.SetTypeParameters(extraChecker, null);
        Emit("extra.typeParams.cleared", lazy.TypeParameters() is null);
        Emit("extra.typeParams.clearedKept", ReferenceEquals(lazy.Extra, heldExtra));
        Emit("extra.typeParams.isolatedRetained", ReferenceEquals(lazy.GetIsolatedSignatureType(), isolated));
        Signature fresh = extraChecker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        fresh.SetComposite(extraChecker, null);
        fresh.SetTypeParameters(extraChecker, null);
        fresh.SetThisParameter(extraChecker, null);
        fresh.SetResolvedTypePredicate(extraChecker, null);
        Emit("extra.fresh.staysNil", fresh.Extra is null);
        SignatureExtra freshExtra = fresh.EnsureExtra(extraChecker);
        Emit("extra.fresh.ensureSame", ReferenceEquals(fresh.EnsureExtra(extraChecker), freshExtra));
        Emit("composite.union", composite.IsUnionData);
        Emit("composite.len", composite.SignaturesData!.Length);
        Emit("composite.firstSame", ReferenceEquals(composite.SignaturesData[0], first));
        var emptyComposite = new CompositeSignature { SignaturesData = [] };
        Emit("composite.emptyUnion", emptyComposite.IsUnionData);
        Emit("composite.emptyNil", emptyComposite.SignaturesData is null);
        Emit("composite.emptyLen", emptyComposite.SignaturesData!.Length);

        var initialStructured = new StructuredType();
        Emit("structured.initial.callNil", initialStructured.CallSignatures() is null);
        Emit("structured.initial.constructNil", initialStructured.ConstructSignatures() is null);
        Emit("structured.initial.signaturesNil", initialStructured.GetSignatures() is null);
        Emit("structured.initial.indexNil", initialStructured.GetIndexInfos() is null);
        Emit("structured.initial.extraNil", initialStructured.Extra is null);
        StructuredTypeExtra initialExtra = initialStructured.EnsureExtra();
        Emit("structured.initial.ensureSame", ReferenceEquals(initialStructured.EnsureExtra(), initialExtra));

        var allNull = new StructuredType();
        checker.SetStructuredTypeSignatures(allNull, null, null, null);
        Emit("structured.allNull.extraNil", allNull.Extra is null);
        var allEmpty = new StructuredType();
        checker.SetStructuredTypeSignatures(
            allEmpty,
            Array.Empty<Signature>(),
            Array.Empty<Signature>(),
            Array.Empty<IndexInfo>());
        Emit("structured.allEmpty.extraNil", allEmpty.Extra is null);
        Emit("structured.allEmpty.getNil", allEmpty.GetSignatures() is null);
        Emit("structured.allEmpty.callNil", allEmpty.CallSignatures() is null);
        Emit("structured.allEmpty.constructNil", allEmpty.ConstructSignatures() is null);
        Emit("structured.allEmpty.indexNonNil", allEmpty.GetIndexInfos() is not null);
        Emit("structured.allEmpty.indexLen", allEmpty.GetIndexInfos()!.Length);

        IndexInfo indexA = IndexInfo.NewIndexInfo(new Type(), new Type(), false, null);
        Signature[] callOnly = [first, second];
        IndexInfo[] callOnlyIndex = [indexA];
        var callData = new StructuredType();
        checker.SetStructuredTypeSignatures(callData, callOnly, null, callOnlyIndex);
        Emit("structured.callOnly.extraNil", callData.Extra is null);
        Emit("structured.callOnly.getSame", ReferenceEquals(callData.GetSignatures(), callOnly));
        Emit("structured.callOnly.getIds", SignatureIds(callData.GetSignatures()!));
        Emit("structured.callOnly.callNonNil", callData.CallSignatures() is not null);
        Emit("structured.callOnly.callLen", callData.CallSignatures()!.Length);
        Emit("structured.callOnly.callFirst", ReferenceEquals(callData.CallSignatures()![0], first));
        Emit("structured.callOnly.constructNonNil", callData.ConstructSignatures() is not null);
        Emit("structured.callOnly.constructLen", callData.ConstructSignatures()!.Length);
        Emit("structured.callOnly.indexSame", ReferenceEquals(callData.GetIndexInfos(), callOnlyIndex));
        Emit("structured.callOnly.indexLen", callData.GetIndexInfos()!.Length);

        Signature[] constructOnly = [second];
        var constructData = new StructuredType();
        checker.SetStructuredTypeSignatures(constructData, null, constructOnly, null);
        Emit("structured.constructOnly.extraNil", constructData.Extra is null);
        Emit("structured.constructOnly.getSame", ReferenceEquals(constructData.GetSignatures(), constructOnly));
        Emit("structured.constructOnly.callNonNil", constructData.CallSignatures() is not null);
        Emit("structured.constructOnly.callLen", constructData.CallSignatures()!.Length);
        Emit("structured.constructOnly.constructSame", ReferenceEquals(constructData.ConstructSignatures(), constructOnly));
        Emit("structured.constructOnly.constructLen", constructData.ConstructSignatures()!.Length);
        Emit("structured.constructOnly.indexNil", constructData.GetIndexInfos() is null);

        Signature third = checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Signature[] callBoth = [first];
        Signature[] constructBoth = [second, third];
        var both = new StructuredType();
        checker.SetStructuredTypeSignatures(both, callBoth, constructBoth, null);
        Emit("structured.both.extraNil", both.Extra is null);
        Emit("structured.both.getNil", both.GetSignatures() is null);
        Emit("structured.both.getLen", both.GetSignatures()!.Length);
        Emit("structured.both.getIds", SignatureIds(both.GetSignatures()!));
        Emit("structured.both.sameAsCall", ReferenceEquals(both.GetSignatures(), callBoth));
        Emit("structured.both.sameAsConstruct", ReferenceEquals(both.GetSignatures(), constructBoth));
        Emit("structured.both.callNonNil", both.CallSignatures() is not null);
        Emit("structured.both.callLen", both.CallSignatures()!.Length);
        Emit("structured.both.callIds", SignatureIds(both.CallSignatures()!));
        Emit("structured.both.constructNonNil", both.ConstructSignatures() is not null);
        Emit("structured.both.constructLen", both.ConstructSignatures()!.Length);
        Emit("structured.both.constructIds", SignatureIds(both.ConstructSignatures()!));
        Emit("structured.both.indexNil", both.GetIndexInfos() is null);
        StructuredTypeExtra heldBoth = both.Extra!;
        checker.SetStructuredTypeSignatures(
            both,
            Array.Empty<Signature>(),
            Array.Empty<Signature>(),
            Array.Empty<IndexInfo>());
        Emit("structured.reset.kept", ReferenceEquals(both.Extra, heldBoth));
        Emit("structured.reset.getNil", both.GetSignatures() is null);
        Emit("structured.reset.callNil", both.CallSignatures() is null);
        Emit("structured.reset.constructNil", both.ConstructSignatures() is null);
        Emit("structured.reset.indexNonNil", both.GetIndexInfos() is not null);
        Emit("structured.reset.indexLen", both.GetIndexInfos()!.Length);

        var iface = new InterfaceType();
        Emit("interface.init.callNil", iface.DeclaredCallSignatures is null);
        Emit("interface.init.constructNil", iface.DeclaredConstructSignatures is null);
        iface.DeclaredCallSignatures = callOnly;
        iface.DeclaredConstructSignatures = constructOnly;
        Emit("interface.callSame", ReferenceEquals(iface.DeclaredCallSignatures, callOnly));
        Emit("interface.constructSame", ReferenceEquals(iface.DeclaredConstructSignatures, constructOnly));

        Node linkNode = factory.NewIdentifier("signature-link-node");
        var linkCheckerOne = new Checker();
        var linkCheckerTwo = new Checker();
        Emit("links.hasBefore", linkCheckerOne.SignatureLinks.Has(linkNode));
        Emit("links.secondHasBefore", linkCheckerTwo.SignatureLinks.Has(linkNode));
        Emit("links.tryBefore", linkCheckerOne.SignatureLinks.TryGet(linkNode) is null);
        SignatureLinks linksOne = linkCheckerOne.SignatureLinks.Get(linkNode);
        Emit("links.hasAfter", linkCheckerOne.SignatureLinks.Has(linkNode));
        Emit("links.initialResolvedNil", linksOne.ResolvedSignature is null);
        Emit("links.initialEffectsNil", linksOne.EffectsSignature is null);
        Emit("links.initialDecoratorNil", linksOne.DecoratorSignature is null);
        linksOne.ResolvedSignature = first;
        linksOne.EffectsSignature = second;
        linksOne.DecoratorSignature = third;
        SignatureLinks linksTwo = linkCheckerTwo.SignatureLinks.Get(linkNode);
        Emit("links.twoSeparate", !ReferenceEquals(linksTwo, linksOne));
        Emit("links.twoInitialNil", linksTwo.ResolvedSignature is null);
        linksTwo.ResolvedSignature = third;
        Emit("links.oneRetained", ReferenceEquals(linksOne.ResolvedSignature, first));
        Emit("links.effectsRetained", ReferenceEquals(linksOne.EffectsSignature, second));
        Emit("links.decoratorRetained", ReferenceEquals(linksOne.DecoratorSignature, third));
        Node clonedNode = linkNode.Clone(factory)
            ?? throw new InvalidOperationException("Node clone returned null.");
        Emit("links.cloneNotSameNode", !ReferenceEquals(clonedNode, linkNode));
        Emit("links.cloneHasBefore", linkCheckerOne.SignatureLinks.Has(clonedNode));
        Emit("links.cloneTryBefore", linkCheckerOne.SignatureLinks.TryGet(clonedNode) is null);
        SignatureLinks clonedLinks = linkCheckerOne.SignatureLinks.Get(clonedNode);
        Emit("links.cloneSeparate", !ReferenceEquals(clonedLinks, linksOne));
        Emit("links.cloneInitialNil", clonedLinks.ResolvedSignature is null);
        clonedLinks.ResolvedSignature = second;
        Emit("links.originalAfterClone", ReferenceEquals(linksOne.ResolvedSignature, first));

        Emit("helper.first.hasRest", Checker.SignatureHasRestParameter(first));
        Emit("helper.second.hasRest", Checker.SignatureHasRestParameter(second));
        Emit("helper.first.hasLiteral", Checker.SignatureHasLiteralTypes(first));
        Emit("helper.second.hasLiteral", Checker.SignatureHasLiteralTypes(second));
        Emit("helper.first.nonRestCount", Checker.GetNonRestParameterCount(first));
        Emit("helper.second.nonRestCount", Checker.GetNonRestParameterCount(second));
        Signature noRest = checker.NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            [MakeSymbol("x"), MakeSymbol("y"), MakeSymbol("z")],
            null,
            null,
            0);
        Signature zeroRest = checker.NewSignature(
            SignatureFlags.HasRestParameter,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("helper.noRest.count", Checker.GetNonRestParameterCount(noRest));
        Emit("helper.zeroRest.count", Checker.GetNonRestParameterCount(zeroRest));

        Node dotToken = factory.NewToken(Kind.DotDotDotToken);
        Node questionToken = factory.NewToken(Kind.QuestionToken);
        Node parameterName = factory.NewIdentifier("param");
        Node restParameter = factory.NewParameterDeclaration(
            null,
            dotToken,
            parameterName,
            null,
            null,
            null);
        Node requiredParameter = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("required"),
            null,
            null,
            null);
        Node optionalParameter = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("optional"),
            questionToken,
            null,
            null);
        Node restSignature = factory.NewCallSignatureDeclaration(
            null,
            factory.NewNodeList([restParameter]),
            null);
        Node requiredSignature = factory.NewCallSignatureDeclaration(
            null,
            factory.NewNodeList([requiredParameter]),
            null);
        Node nilParametersSignature = factory.NewCallSignatureDeclaration(
            null,
            factory.NewNodeList(null),
            null);
        Node emptyParametersSignature = factory.NewCallSignatureDeclaration(
            null,
            factory.NewNodeList([]),
            null);
        Emit("helper.node.restTrue", Checker.IsRestParameter(restParameter));
        Emit("helper.node.restFalse", Checker.IsRestParameter(requiredParameter));
        Emit(
            "helper.node.invalidCastPanics",
            DidThrow(() => Checker.IsRestParameter(factory.NewIdentifier("not-param"))));
        Emit("helper.node.hasRestTrue", Checker.HasRestParameter(restSignature));
        Emit("helper.node.hasRestFalse", Checker.HasRestParameter(requiredSignature));
        Emit("helper.node.hasRestNilParams", Checker.HasRestParameter(nilParametersSignature));
        Emit("helper.node.hasRestEmptyParams", Checker.HasRestParameter(emptyParametersSignature));
        Emit("helper.node.optionalTrue", Checker.IsOptionalDeclaration(optionalParameter));
        Emit("helper.node.optionalFalse", Checker.IsOptionalDeclaration(requiredParameter));
        Node optionalProperty = factory.NewPropertySignatureDeclaration(
            null,
            factory.NewIdentifier("p"),
            questionToken,
            null,
            null);
        Node requiredProperty = factory.NewPropertySignatureDeclaration(
            null,
            factory.NewIdentifier("q"),
            null,
            null,
            null);
        Emit("helper.node.propertyOptionalTrue", Checker.IsOptionalDeclaration(optionalProperty));
        Emit("helper.node.propertyOptionalFalse", Checker.IsOptionalDeclaration(requiredProperty));
        Emit("helper.optionalChecker.plain", Checker.IsOptionalDeclaration(optionalParameter));

        Type MakeTypeParameter(Node? defaultNode)
        {
            Node decl = factory.NewTypeParameterDeclaration(
                null,
                factory.NewIdentifier("T"),
                null,
                null,
                defaultNode);
            Symbol symbol = MakeSymbol("T");
            symbol.SetDeclarations([decl]);
            return new Type { SymbolValue = symbol };
        }

        Node defaultNode = factory.NewKeywordTypeNode(Kind.StringKeyword);
        Type requiredTypeParameter = MakeTypeParameter(null);
        Type defaultTypeParameter = MakeTypeParameter(defaultNode);
        Type defaultTypeParameterTwo = MakeTypeParameter(factory.NewKeywordTypeNode(Kind.NumberKeyword));
        Type thirdRequiredTypeParameter = MakeTypeParameter(null);
        Symbol mixedSymbol = MakeSymbol("mixed");
        mixedSymbol.SetDeclarations(
        [
            factory.NewIdentifier("not-a-type-parameter"),
            factory.NewTypeParameterDeclaration(
                null,
                factory.NewIdentifier("Mixed"),
                null,
                null,
                defaultNode),
        ]);
        var mixedTypeParameter = new Type { SymbolValue = mixedSymbol };
        Emit("helper.typeParam.requiredDefault", extraChecker.HasTypeParameterDefault(requiredTypeParameter));
        Emit("helper.typeParam.defaultTrue", extraChecker.HasTypeParameterDefault(defaultTypeParameter));
        Emit("helper.typeParam.nilSymbol", extraChecker.HasTypeParameterDefault(new Type()));
        Emit("helper.typeParam.mixedTrue", extraChecker.HasTypeParameterDefault(mixedTypeParameter));
        Emit("helper.minTypeArgs.nil", extraChecker.GetMinTypeArgumentCount(null));
        Emit("helper.minTypeArgs.empty", extraChecker.GetMinTypeArgumentCount([]));
        Emit("helper.minTypeArgs.required", extraChecker.GetMinTypeArgumentCount([requiredTypeParameter]));
        Emit(
            "helper.minTypeArgs.requiredDefault",
            extraChecker.GetMinTypeArgumentCount([requiredTypeParameter, defaultTypeParameter]));
        Emit(
            "helper.minTypeArgs.requiredDefaultRequired",
            extraChecker.GetMinTypeArgumentCount(
                [requiredTypeParameter, defaultTypeParameter, thirdRequiredTypeParameter]));
        Emit(
            "helper.minTypeArgs.defaults",
            extraChecker.GetMinTypeArgumentCount([defaultTypeParameter, defaultTypeParameterTwo]));
        Emit("helper.minTypeArgs.mixed", extraChecker.GetMinTypeArgumentCount([mixedTypeParameter]));
        Emit(
            "helper.minTypeArgs.requiredNilSymbol",
            extraChecker.GetMinTypeArgumentCount([requiredTypeParameter, new Type()]));

        Node[]? typeArguments0 = null;
        Node[] typeArguments1 = [factory.NewIdentifier("A")];
        Node[] typeArguments2 = [factory.NewIdentifier("A"), factory.NewIdentifier("B")];
        Node[] typeArguments3 =
        [
            factory.NewIdentifier("A"),
            factory.NewIdentifier("B"),
            factory.NewIdentifier("C"),
        ];
        Node[] typeArguments4 =
        [
            factory.NewIdentifier("A"),
            factory.NewIdentifier("B"),
            factory.NewIdentifier("C"),
            factory.NewIdentifier("D"),
        ];
        Signature twoParamSignature = extraChecker.NewSignature(
            SignatureFlags.None,
            null,
            [requiredTypeParameter, defaultTypeParameter],
            null,
            null,
            null,
            null,
            0);
        Emit("helper.typeArity.two.zero", extraChecker.HasCorrectTypeArgumentArity(twoParamSignature, typeArguments0));
        Emit("helper.typeArity.two.one", extraChecker.HasCorrectTypeArgumentArity(twoParamSignature, typeArguments1));
        Emit("helper.typeArity.two.two", extraChecker.HasCorrectTypeArgumentArity(twoParamSignature, typeArguments2));
        Emit("helper.typeArity.two.three", extraChecker.HasCorrectTypeArgumentArity(twoParamSignature, typeArguments3));
        Signature threeParamSignature = extraChecker.NewSignature(
            SignatureFlags.None,
            null,
            [requiredTypeParameter, defaultTypeParameter, thirdRequiredTypeParameter],
            null,
            null,
            null,
            null,
            0);
        Emit("helper.typeArity.three.zero", extraChecker.HasCorrectTypeArgumentArity(threeParamSignature, typeArguments0));
        Emit("helper.typeArity.three.one", extraChecker.HasCorrectTypeArgumentArity(threeParamSignature, typeArguments1));
        Emit("helper.typeArity.three.two", extraChecker.HasCorrectTypeArgumentArity(threeParamSignature, typeArguments2));
        Emit("helper.typeArity.three.three", extraChecker.HasCorrectTypeArgumentArity(threeParamSignature, typeArguments3));
        Emit("helper.typeArity.three.four", extraChecker.HasCorrectTypeArgumentArity(threeParamSignature, typeArguments4));
        Emit("helper.typeArity.zero.zero", extraChecker.HasCorrectTypeArgumentArity(second, typeArguments0));
        Emit("helper.typeArity.zero.one", extraChecker.HasCorrectTypeArgumentArity(second, typeArguments1));

        return lines;
    }

    private static string SymbolNames(Symbol[]? symbols)
    {
        if (symbols is null)
        {
            return "<nil>";
        }

        return string.Join(",", symbols.Select(static symbol => symbol.Name()));
    }

    private static string SignatureIds(IEnumerable<Signature> signatures)
    {
        return string.Join(
            ",",
            signatures.Select(static signature =>
                ((uint)signature.Id()).ToString(CultureInfo.InvariantCulture)));
    }

    private static bool DidThrow(Action work)
    {
        try
        {
            work();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? upstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], "--upstream", StringComparison.Ordinal))
            {
                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException("--upstream requires a path.");
                }

                upstream = args[++index];
            }
        }

        upstream ??= Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        upstream ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string fullPath = Path.GetFullPath(upstream);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("Upstream internal directory was not found: " + fullPath);
        }

        return fullPath;
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainSourcePath = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        if (!File.Exists(mainSourcePath))
        {
            throw new FileNotFoundException("Oracle main source was not found.", mainSourcePath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-signatures-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainSourcePath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_signature_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" +
                EscapeJson(backingPath) + "\"}}",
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
        "module github.com/microsoft/TypeScript/tsc/signaturesoracle\n\n" +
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
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedLine ?? "<missing>"}\n" +
                    $"Go: {actualLine ?? "<missing>"}");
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
