// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and mapper.go.
// Apache-2.0 modifications: differential transcript for TypeScriptCS signature
// cloning, instantiation, erasure, caching, generic type-parameter mapping, and
// instantiated symbol construction.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using Type = TypeScriptCS.Checker.Type;

namespace SignaturesVerifier;

internal static class SignatureInstantiationVerifier
{
    internal static List<string> BuildExpected()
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

        var checker = new Checker();
        Type anyType = checker.NewIntrinsicType(TypeFlags.Any, "any");
        Type stringType = checker.NewIntrinsicType(TypeFlags.String, "string");
        Type numberType = checker.NewIntrinsicType(TypeFlags.Number, "number");
        Type unknownType = checker.NewIntrinsicType(TypeFlags.Unknown, "unknown");
        checker.AnyType = anyType;
        checker.StringType = stringType;
        checker.NumberType = numberType;
        checker.UnknownType = unknownType;

        Symbol MakeSymbol(
            string name,
            SymbolFlags flags = SymbolFlags.None,
            CheckFlags checkFlags = CheckFlags.None,
            Node[]? declarations = null,
            Node? valueDeclaration = null,
            Type? resolvedType = null)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetName(name);
            symbol.SetFlags(flags);
            symbol.SetCheckFlags(checkFlags);
            symbol.SetDeclarations(declarations);
            symbol.SetValueDeclaration(valueDeclaration);
            if (resolvedType is not null)
            {
                checker.ValueSymbolLinks.Get(symbol).ResolvedType = resolvedType;
            }

            return symbol;
        }

        Type MakeTypeParameter(
            Symbol symbol,
            Type? constraint = null,
            Type? target = null,
            TypeMapper? mapper = null,
            bool isThis = false)
        {
            Type type = checker.NewTypeParameter(symbol);
            TypeParameter data = type.AsTypeParameter();
            data.Constraint = constraint;
            data.TargetData = target;
            data.Mapper = mapper;
            data.IsThisTypeData = isThis;
            return type;
        }

        Signature NewSignature(
            SignatureFlags flags,
            Node? declaration,
            Type[]? typeParameters,
            Symbol? thisParameter,
            Symbol[]? parameters,
            Type? returnType,
            TypePredicate? predicate,
            int minArgumentCount)
        {
            return checker.NewSignature(
                flags,
                declaration,
                typeParameters,
                thisParameter,
                parameters,
                returnType,
                predicate,
                minArgumentCount);
        }

        NodeFactory factory = new();
        Symbol symT = MakeSymbol("T");
        Symbol symU = MakeSymbol("U");
        Symbol symV = MakeSymbol("V");
        Type tType = MakeTypeParameter(symT);
        Type uType = MakeTypeParameter(symU);

        Symbol thisSymbol = MakeSymbol("this", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol paramA = MakeSymbol("a", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol paramB = MakeSymbol("b", SymbolFlags.FunctionScopedVariable, resolvedType: numberType);
        Symbol paramC = MakeSymbol("c", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol[] originalParameters = [paramA, paramB, paramC];
        Type[] originalTypeParameters = [tType];
        Node mainDeclaration = factory.NewIdentifier("clone-main");
        Type returnType = checker.NewIntrinsicType(TypeFlags.Boolean, "boolean");
        TypePredicate originalPredicate = TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "p",
            0,
            returnType);
        SignatureFlags originalFlags =
            SignatureFlags.HasRestParameter |
            SignatureFlags.HasLiteralTypes |
            SignatureFlags.Construct |
            SignatureFlags.Abstract |
            SignatureFlags.IsUntypedSignatureInJSFile |
            SignatureFlags.IsSignatureCandidateForOverloadFailure |
            SignatureFlags.IsInnerCallChain |
            SignatureFlags.IsOuterCallChain |
            SignatureFlags.IsNonInferrable |
            (SignatureFlags)(1u << 31);
        Signature targetSignature = NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        TypeMapper simpleMapper = Checker.NewSimpleTypeMapper(tType, stringType);
        var originalComposite = new CompositeSignature
        {
            IsUnionData = false,
            SignaturesData = [targetSignature],
        };
        Signature original = NewSignature(
            originalFlags,
            mainDeclaration,
            originalTypeParameters,
            thisSymbol,
            originalParameters,
            returnType,
            originalPredicate,
            3);
        original.ResolvedMinArgumentCountValue = 2;
        original.TargetData = targetSignature;
        original.Mapper = simpleMapper;
        original.SetComposite(checker, originalComposite);
        original.FlagsValue |= SignatureFlags.NoTypePredicate;
        original.EnsureExtra(checker).IsolatedSignatureType = returnType;

        uint cloneCountBefore = checker.SignatureCount;
        Signature cloned = checker.CloneSignature(original);
        Emit("clone.newIdentity", !ReferenceEquals(cloned, original));
        Emit("clone.sigCountDelta", checker.SignatureCount - cloneCountBefore);
        Emit("clone.rawFlags", (uint)cloned.FlagsValue);
        Emit("clone.flags", (uint)cloned.Flags());
        Emit("clone.declarationSame", ReferenceEquals(cloned.DeclarationValue, mainDeclaration));
        Emit("clone.typeParamsSameSlice", ReferenceEquals(cloned.TypeParameters(), originalTypeParameters));
        Emit("clone.thisSame", ReferenceEquals(cloned.ThisParameter(), thisSymbol));
        Emit("clone.paramsSameSlice", ReferenceEquals(cloned.ParametersData, originalParameters));
        Emit("clone.min", cloned.MinArgumentCountValue);
        Emit("clone.resolvedMin", cloned.ResolvedMinArgumentCountValue);
        Emit("clone.returnNil", cloned.ResolvedReturnType is null);
        Emit("clone.predicateNil", cloned.GetResolvedTypePredicate(checker) is null);
        Emit("clone.targetSame", ReferenceEquals(cloned.TargetData, targetSignature));
        Emit("clone.mapperSame", ReferenceEquals(cloned.Mapper, simpleMapper));
        Emit("clone.compositeSame", ReferenceEquals(cloned.GetComposite(), originalComposite));
        Emit("clone.isolatedNil", cloned.GetIsolatedSignatureType() is null);

        Signature minimal = NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        Signature minimalClone = checker.CloneSignature(minimal);
        Emit("clone.minimalExtraNil", minimalClone.Extra is null);
        Emit("clone.minimalFlags", (uint)minimalClone.FlagsValue);
        Emit("clone.minimalParamsNil", minimalClone.ParametersData is null);

        Signature[] unionMembers = [targetSignature, minimal];
        uint unionCountBefore = checker.SignatureCount;
        Signature unionSignature = checker.CreateUnionSignature(original, unionMembers);
        Emit("union.sigCountDelta", checker.SignatureCount - unionCountBefore);
        Emit("union.newIdentity", !ReferenceEquals(unionSignature, original));
        Emit("union.targetNil", unionSignature.TargetData is null);
        Emit("union.mapperNil", unionSignature.Mapper is null);
        Emit("union.compositeNotSame", !ReferenceEquals(unionSignature.GetComposite(), originalComposite));
        Emit("union.isUnion", unionSignature.GetComposite()?.IsUnionData == true);
        Emit("union.memberCount", unionSignature.GetComposite()?.SignaturesData?.Length ?? -1);
        Emit(
            "union.member0Same",
            ReferenceEquals(unionSignature.GetComposite()?.SignaturesData?[0], targetSignature));
        Emit(
            "union.member1Same",
            ReferenceEquals(unionSignature.GetComposite()?.SignaturesData?[1], minimal));
        Emit("union.typeParamsSame", ReferenceEquals(unionSignature.TypeParameters(), originalTypeParameters));
        Emit("union.paramsSame", ReferenceEquals(unionSignature.ParametersData, originalParameters));
        Emit("union.flags", (uint)unionSignature.FlagsValue);

        Type[] typeParamPair = [tType, uType];
        Symbol[] typeParamSignatureParams = [MakeSymbol("x", SymbolFlags.FunctionScopedVariable, resolvedType: tType)];
        Signature typeParamSignature = NewSignature(
            SignatureFlags.HasLiteralTypes | SignatureFlags.Construct | SignatureFlags.IsInnerCallChain,
            factory.NewIdentifier("tp-signature"),
            typeParamPair,
            null,
            typeParamSignatureParams,
            null,
            null,
            1);
        Type[]? unchangedMapped = checker.GetTypeParametersForMapper(typeParamSignature);
        Emit("tpMapper.nullList", checker.GetTypeParametersForMapper(minimal) is null);
        Signature emptyTypeParamSignature = NewSignature(
            SignatureFlags.None,
            null,
            [],
            null,
            null,
            null,
            null,
            0);
        Type[]? emptyMapped = checker.GetTypeParametersForMapper(emptyTypeParamSignature);
        Emit("tpMapper.emptyNonNil", emptyMapped is not null && emptyMapped.Length == 0);
        Emit("tpMapper.unchangedSameSlice", ReferenceEquals(unchangedMapped, typeParamPair));

        tType.AsTypeParameter().Mapper = Checker.NewSimpleTypeMapper(tType, stringType);
        Type[]? changedMapped = checker.GetTypeParametersForMapper(typeParamSignature);
        Emit("tpMapper.changedNewSlice", !ReferenceEquals(changedMapped, typeParamPair));
        Emit("tpMapper.changedFirst", ReferenceEquals(changedMapped?[0], stringType));
        Emit("tpMapper.changedSecondSame", ReferenceEquals(changedMapped?[1], uType));
        tType.AsTypeParameter().Mapper = null;

        TypeMapper singleMapper = checker.CreateSignatureTypeMapper(
            NewSignature(SignatureFlags.None, null, [tType], null, null, null, null, 0),
            [stringType]);
        Emit("sigMapper.singleKind", (int)singleMapper.KindValue);
        Emit("sigMapper.singleFirst", ReferenceEquals(singleMapper.Map(tType), stringType));
        Emit("sigMapper.singleOther", ReferenceEquals(singleMapper.Map(numberType), numberType));

        Type[] mapperArgs = [stringType, numberType];
        TypeMapper arrayMapper = checker.CreateSignatureTypeMapper(typeParamSignature, mapperArgs);
        Emit("sigMapper.arrayKind", (int)arrayMapper.KindValue);
        Emit("sigMapper.arrayFirst", ReferenceEquals(arrayMapper.Map(tType), stringType));
        Emit("sigMapper.arraySecond", ReferenceEquals(arrayMapper.Map(uType), numberType));
        Emit("sigMapper.arrayOther", ReferenceEquals(arrayMapper.Map(anyType), anyType));
        Emit(
            "sigMapper.arraySourcesSame",
            ReferenceEquals(((ArrayTypeMapper)arrayMapper).Sources, typeParamPair));
        Emit(
            "sigMapper.arrayTargetsSame",
            ReferenceEquals(((ArrayTypeMapper)arrayMapper).Targets, mapperArgs));
        Emit(
            "sigMapper.zeroKind",
            (int)checker.CreateSignatureTypeMapper(minimal, null).KindValue);

        Type vType = MakeTypeParameter(symV);
        vType.AsTypeParameter().Mapper = Checker.NewSimpleTypeMapper(vType, numberType);
        Signature mappedTypeParamSignature = NewSignature(
            SignatureFlags.None,
            null,
            [vType],
            null,
            null,
            null,
            null,
            0);
        TypeMapper remappedMapper = checker.CreateSignatureTypeMapper(mappedTypeParamSignature, [stringType]);
        Emit("sigMapper.instantiatedSourceFirst", ReferenceEquals(remappedMapper.Map(numberType), stringType));
        Emit("sigMapper.instantiatedSourceOriginal", ReferenceEquals(remappedMapper.Map(vType), vType));

        Type[] cacheArgsOne = [stringType, numberType];
        Type[] cacheArgsOneCopy = [stringType, numberType];
        Type[] cacheArgsTwo = [numberType, stringType];
        Signature cachedOne = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            cacheArgsOne);
        Emit("cache.firstNew", !ReferenceEquals(cachedOne, typeParamSignature));
        Emit("cache.count1", checker.CachedSignatures?.Count ?? 0);
        Emit("cache.firstTarget", ReferenceEquals(cachedOne.TargetData, typeParamSignature));
        Emit("cache.firstTypeParamsNil", cachedOne.TypeParameters() is null);
        Emit("cache.firstMapT", ReferenceEquals(cachedOne.Mapper?.Map(tType), stringType));
        Emit("cache.firstMapU", ReferenceEquals(cachedOne.Mapper?.Map(uType), numberType));
        Emit("cache.firstMinReset", cachedOne.ResolvedMinArgumentCountValue);
        Emit(
            "cache.firstFlags",
            cachedOne.FlagsValue == (typeParamSignature.FlagsValue & SignatureFlags.PropagatingFlags));
        Emit(
            "cache.firstKeyPresent",
            checker.CachedSignatures?.TryGetValue(
                new CachedSignatureKey(typeParamSignature, Checker.GetTypeListKey(cacheArgsOne)),
                out Signature? keyed) == true && ReferenceEquals(keyed, cachedOne));
        Signature cachedOneAgain = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            cacheArgsOneCopy);
        Emit("cache.sameArgsHit", ReferenceEquals(cachedOneAgain, cachedOne));
        Emit("cache.countAfterHit", checker.CachedSignatures?.Count ?? 0);
        Signature cachedTwo = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            cacheArgsTwo);
        Emit("cache.differentArgsNew", !ReferenceEquals(cachedTwo, cachedOne));
        Emit("cache.count2", checker.CachedSignatures?.Count ?? 0);
        Emit("cache.secondMapT", ReferenceEquals(cachedTwo.Mapper?.Map(tType), numberType));
        Emit("cache.secondMapU", ReferenceEquals(cachedTwo.Mapper?.Map(uType), stringType));
        Signature cachedNullArgs = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            null);
        Emit("cache.nullArgsNew", !ReferenceEquals(cachedNullArgs, cachedOne));
        Emit("cache.count3", checker.CachedSignatures?.Count ?? 0);
        Signature cachedEmptyArgs = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            []);
        Emit("cache.emptyMatchesNullKey", ReferenceEquals(cachedEmptyArgs, cachedNullArgs));
        Emit("cache.countAfterEmpty", checker.CachedSignatures?.Count ?? 0);

        Signature cachedPlainNull = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(minimal, null);
        Signature cachedPlainEmpty = checker.GetSignatureInstantiationWithoutFillingInTypeArguments(minimal, []);
        Emit("cache.plainNullEmptySame", ReferenceEquals(cachedPlainNull, cachedPlainEmpty));
        Emit("cache.countAfterPlain", checker.CachedSignatures?.Count ?? 0);

        var otherChecker = new Checker();
        Signature otherCached = otherChecker.GetSignatureInstantiationWithoutFillingInTypeArguments(
            typeParamSignature,
            cacheArgsOne);
        Emit("cache.otherCheckerSeparate", !ReferenceEquals(otherCached, cachedOne));
        Emit("cache.otherCheckerCount", otherChecker.CachedSignatures?.Count ?? 0);
        Emit("cache.mainCountAfterOther", checker.CachedSignatures?.Count ?? 0);

        Signature directInstantiation = checker.CreateSignatureInstantiation(typeParamSignature, cacheArgsOne);
        Emit("cache.directNewIdentity", !ReferenceEquals(directInstantiation, cachedOne));
        Emit("cache.directNoCacheAdd", checker.CachedSignatures?.Count ?? 0);
        Emit("cache.directMapT", ReferenceEquals(directInstantiation.Mapper?.Map(tType), stringType));

        Signature erasedPlain = checker.GetErasedSignature(minimal);
        Emit("erased.plainSame", ReferenceEquals(erasedPlain, minimal));
        Emit("erased.countAfterPlain", checker.CachedSignatures?.Count ?? 0);
        Signature erasedEmpty = checker.GetErasedSignature(emptyTypeParamSignature);
        Emit("erased.emptySame", ReferenceEquals(erasedEmpty, emptyTypeParamSignature));
        Emit("erased.countAfterEmpty", checker.CachedSignatures?.Count ?? 0);
        Signature erased = checker.GetErasedSignature(typeParamSignature);
        Emit("erased.newSignature", !ReferenceEquals(erased, typeParamSignature));
        Emit("erased.count1", checker.CachedSignatures?.Count ?? 0);
        Emit("erased.typeParamsNil", erased.TypeParameters() is null);
        Emit("erased.targetSame", ReferenceEquals(erased.TargetData, typeParamSignature));
        Emit("erased.mapperKind", (int)erased.Mapper!.KindValue);
        Emit("erased.mapFirstAny", ReferenceEquals(erased.Mapper.Map(tType), anyType));
        Emit("erased.mapSecondAny", ReferenceEquals(erased.Mapper.Map(uType), anyType));
        Emit(
            "erased.flags",
            erased.FlagsValue == (typeParamSignature.FlagsValue & SignatureFlags.PropagatingFlags));
        Emit(
            "erased.keyPresent",
            checker.CachedSignatures?.TryGetValue(
                new CachedSignatureKey(typeParamSignature, Checker.SignatureKeyErased),
                out Signature? erasedKeyed) == true && ReferenceEquals(erasedKeyed, erased));
        Signature erasedAgain = checker.GetErasedSignature(typeParamSignature);
        Emit("erased.cacheHit", ReferenceEquals(erasedAgain, erased));
        Emit("erased.countAfterHit", checker.CachedSignatures?.Count ?? 0);

        Signature basePlain = checker.GetBaseSignature(minimal);
        Emit("base.plainSame", ReferenceEquals(basePlain, minimal));
        Emit("base.countAfterPlain", checker.CachedSignatures?.Count ?? 0);
        Signature baseUnconstrained = checker.GetBaseSignature(typeParamSignature);
        Emit("base.unconstrainedNew", !ReferenceEquals(baseUnconstrained, typeParamSignature));
        Emit("base.unconstrainedCount", checker.CachedSignatures?.Count ?? 0);
        Emit("base.unconstrainedTypeParamsNil", baseUnconstrained.TypeParameters() is null);
        Emit("base.unconstrainedTarget", ReferenceEquals(baseUnconstrained.TargetData, typeParamSignature));
        Emit("base.unconstrainedKind", (int)baseUnconstrained.Mapper!.KindValue);
        Emit("base.unconstrainedTUnknown", ReferenceEquals(baseUnconstrained.Mapper.Map(tType), unknownType));
        Emit("base.unconstrainedUUnknown", ReferenceEquals(baseUnconstrained.Mapper.Map(uType), unknownType));
        Emit(
            "base.unconstrainedKeyPresent",
            checker.CachedSignatures?.TryGetValue(
                new CachedSignatureKey(typeParamSignature, Checker.SignatureKeyBase),
                out Signature? baseKeyed) == true && ReferenceEquals(baseKeyed, baseUnconstrained));
        Emit("base.unconstrainedHit", ReferenceEquals(checker.GetBaseSignature(typeParamSignature), baseUnconstrained));
        Emit("base.unconstrainedCountAfterHit", checker.CachedSignatures?.Count ?? 0);

        Type constrainedT = MakeTypeParameter(MakeSymbol("CT"), constraint: stringType);
        Type constrainedU = MakeTypeParameter(MakeSymbol("CU"), constraint: constrainedT);
        Signature constrainedSignature = NewSignature(
            SignatureFlags.None,
            null,
            [constrainedT, constrainedU],
            null,
            null,
            null,
            null,
            0);
        Signature baseConstrained = checker.GetBaseSignature(constrainedSignature);
        Emit("base.constrainedCount", checker.CachedSignatures?.Count ?? 0);
        Emit("base.constrainedT", ReferenceEquals(baseConstrained.Mapper?.Map(constrainedT), stringType));
        Emit("base.constrainedU", ReferenceEquals(baseConstrained.Mapper?.Map(constrainedU), stringType));
        Emit(
            "base.constrainedHit",
            ReferenceEquals(checker.GetBaseSignature(constrainedSignature), baseConstrained));

        Type cyclicType = MakeTypeParameter(MakeSymbol("CY"));
        cyclicType.AsTypeParameter().Constraint = cyclicType;
        Type freeType = MakeTypeParameter(MakeSymbol("FREE"));
        Signature cyclicSignature = NewSignature(
            SignatureFlags.None,
            null,
            [cyclicType, freeType],
            null,
            null,
            null,
            null,
            0);
        Signature baseCyclic = checker.GetBaseSignature(cyclicSignature);
        Emit("base.cyclicCount", checker.CachedSignatures?.Count ?? 0);
        Emit("base.cyclicSelfUnknown", ReferenceEquals(baseCyclic.Mapper?.Map(cyclicType), unknownType));
        Emit("base.cyclicFreeUnknown", ReferenceEquals(baseCyclic.Mapper?.Map(freeType), unknownType));

        Node stringKeyword = factory.NewKeywordTypeNode(Kind.StringKeyword);
        Node thisKeyword = factory.NewThisTypeNode();
        Node arrayString = factory.NewArrayTypeNode(stringKeyword);
        Node arrayThis = factory.NewArrayTypeNode(thisKeyword);
        Node refEmpty = factory.NewTypeReferenceNode(factory.NewIdentifier("Box"), null);
        Node refString = factory.NewTypeReferenceNode(
            factory.NewIdentifier("Box"),
            factory.NewNodeList([stringKeyword]));
        Node refThis = factory.NewTypeReferenceNode(
            factory.NewIdentifier("Box"),
            factory.NewNodeList([thisKeyword]));
        Node literalTypeNode = factory.NewLiteralTypeNode(factory.NewStringLiteral("lit", 0));
        Emit("thisless.typeString", Checker.IsThislessType(stringKeyword));
        Emit("thisless.typeArrayString", Checker.IsThislessType(arrayString));
        Emit("thisless.typeArrayThis", Checker.IsThislessType(arrayThis));
        Emit("thisless.typeRefEmpty", Checker.IsThislessType(refEmpty));
        Emit("thisless.typeRefString", Checker.IsThislessType(refString));
        Emit("thisless.typeRefThis", Checker.IsThislessType(refThis));
        Emit("thisless.typeLiteral", Checker.IsThislessType(literalTypeNode));

        Node stringParam = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("p"),
            null,
            stringKeyword,
            null);
        Node bareParam = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("bare"),
            null,
            null,
            null);
        Node initializedParam = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("init"),
            null,
            null,
            factory.NewNumericLiteral("0", 0));
        Node thisParamNode = factory.NewParameterDeclaration(
            null,
            null,
            factory.NewIdentifier("self"),
            null,
            thisKeyword,
            null);
        Emit("thisless.varTyped", Checker.IsThislessVariableLikeDeclaration(stringParam));
        Emit("thisless.varBare", Checker.IsThislessVariableLikeDeclaration(bareParam));
        Emit("thisless.varInitialized", Checker.IsThislessVariableLikeDeclaration(initializedParam));
        Emit("thisless.varThisType", Checker.IsThislessVariableLikeDeclaration(thisParamNode));

        Node constraintString = factory.NewTypeParameterDeclaration(
            null,
            factory.NewIdentifier("T"),
            stringKeyword,
            null,
            null);
        Node constraintThis = factory.NewTypeParameterDeclaration(
            null,
            factory.NewIdentifier("T"),
            thisKeyword,
            null,
            null);
        Node stringMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("m"),
            null,
            factory.NewNodeList([constraintString]),
            factory.NewNodeList([stringParam]),
            stringKeyword,
            null,
            null);
        Node thisReturnMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("m"),
            null,
            null,
            factory.NewNodeList([stringParam]),
            thisKeyword,
            null,
            null);
        Node thisParamMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("m"),
            null,
            null,
            factory.NewNodeList([thisParamNode]),
            stringKeyword,
            null,
            null);
        Node thisConstraintMethod = factory.NewMethodDeclaration(
            null,
            null,
            factory.NewIdentifier("m"),
            null,
            factory.NewNodeList([constraintThis]),
            factory.NewNodeList([stringParam]),
            stringKeyword,
            null,
            null);
        Emit("thisless.functionTrue", Checker.IsThislessFunctionLikeDeclaration(stringMethod));
        Emit("thisless.functionReturnThis", Checker.IsThislessFunctionLikeDeclaration(thisReturnMethod));
        Emit("thisless.functionParamThis", Checker.IsThislessFunctionLikeDeclaration(thisParamMethod));
        Emit("thisless.functionConstraintThis", Checker.IsThislessFunctionLikeDeclaration(thisConstraintMethod));

        Symbol symbolThislessParam = MakeSymbol(
            "thislessParam",
            SymbolFlags.FunctionScopedVariable,
            declarations: [stringParam]);
        Symbol symbolThisParam = MakeSymbol(
            "thisParam",
            SymbolFlags.FunctionScopedVariable,
            declarations: [thisParamNode]);
        Symbol symbolStringMethod = MakeSymbol(
            "stringMethod",
            SymbolFlags.Method,
            declarations: [stringMethod]);
        Symbol symbolMultiDecl = MakeSymbol(
            "multi",
            SymbolFlags.FunctionScopedVariable,
            declarations: [stringParam, bareParam]);
        Emit("thisless.symbolParamTrue", Checker.IsThisless(symbolThislessParam));
        Emit("thisless.symbolParamFalse", Checker.IsThisless(symbolThisParam));
        Emit("thisless.symbolMethodTrue", Checker.IsThisless(symbolStringMethod));
        Emit("thisless.symbolMultiFalse", Checker.IsThisless(symbolMultiDecl));

        var symbolChecker = new Checker();
        Type thisTypeParameter = symbolChecker.NewTypeParameter(MakeSymbol("thisTP"));
        thisTypeParameter.AsTypeParameter().IsThisTypeData = true;
        TypeMapper thisOnlyMapper = Checker.NewSimpleTypeMapper(thisTypeParameter, stringType);
        Emit("thisOnly.maps", thisOnlyMapper.MapsThisOnly());
        Emit("instSymbol.nullSymbol", symbolChecker.InstantiateSymbol(null, thisOnlyMapper) is null);
        Symbol plainLinkSymbol = MakeSymbol("plain", SymbolFlags.FunctionScopedVariable);
        Emit(
            "instSymbol.nullMapper",
            ReferenceEquals(symbolChecker.InstantiateSymbol(plainLinkSymbol, null), plainLinkSymbol));

        Symbol thislessSymbol = MakeSymbol(
            "thisless",
            SymbolFlags.FunctionScopedVariable,
            declarations: [stringParam],
            valueDeclaration: stringParam);
        Emit(
            "instSymbol.thislessFastPath",
            ReferenceEquals(symbolChecker.InstantiateSymbol(thislessSymbol, thisOnlyMapper), thislessSymbol));
        Emit("instSymbol.thislessCount", symbolChecker.SymbolCount);
        Symbol thisSymbolDecl = MakeSymbol(
            "usesThis",
            SymbolFlags.FunctionScopedVariable,
            declarations: [thisParamNode],
            valueDeclaration: thisParamNode);
        Symbol thisInstantiated = symbolChecker.InstantiateSymbol(thisSymbolDecl, thisOnlyMapper)!;
        Emit("instSymbol.thisNew", !ReferenceEquals(thisInstantiated, thisSymbolDecl));
        Emit("instSymbol.thisCount", symbolChecker.SymbolCount);
        Emit("instSymbol.thisCheckFlags", (uint)thisInstantiated.CheckFlags());
        Emit("instSymbol.thisFlags", ReferenceEquals(thisInstantiated, thisSymbolDecl) ? 0u : (uint)(thisInstantiated.Flags() & SymbolFlags.Transient));
        Emit("instSymbol.thisTarget", ReferenceEquals(symbolChecker.ValueSymbolLinks.Get(thisInstantiated).Target, thisSymbolDecl));
        Emit("instSymbol.thisMapper", ReferenceEquals(symbolChecker.ValueSymbolLinks.Get(thisInstantiated).Mapper, thisOnlyMapper));
        Emit("instSymbol.thisName", thisInstantiated.Name());

        Symbol constantSymbol = MakeSymbol(
            "constant",
            SymbolFlags.FunctionScopedVariable,
            resolvedType: numberType);
        Emit(
            "instSymbol.constantFastPath",
            ReferenceEquals(symbolChecker.InstantiateSymbol(constantSymbol, thisOnlyMapper), constantSymbol));
        Symbol variableSymbol = MakeSymbol(
            "variable",
            SymbolFlags.FunctionScopedVariable,
            resolvedType: tType);
        Symbol variableInstantiated = symbolChecker.InstantiateSymbol(variableSymbol, thisOnlyMapper)!;
        Emit("instSymbol.variableNew", !ReferenceEquals(variableInstantiated, variableSymbol));
        Emit("instSymbol.variableCount", symbolChecker.SymbolCount);

        Symbol setterSymbol = MakeSymbol(
            "setter",
            SymbolFlags.Property | SymbolFlags.SetAccessor,
            resolvedType: numberType);
        Symbol setterNoWrite = symbolChecker.InstantiateSymbol(setterSymbol, thisOnlyMapper)!;
        Emit("instSymbol.setterNoWriteNew", !ReferenceEquals(setterNoWrite, setterSymbol));
        symbolChecker.ValueSymbolLinks.Get(setterSymbol).SetWriteType(symbolChecker, numberType);
        Emit(
            "instSymbol.setterConstantWriteFastPath",
            ReferenceEquals(symbolChecker.InstantiateSymbol(setterSymbol, thisOnlyMapper), setterSymbol));
        symbolChecker.ValueSymbolLinks.Get(setterSymbol).SetWriteType(symbolChecker, tType);
        Symbol setterVariableWrite = symbolChecker.InstantiateSymbol(setterSymbol, thisOnlyMapper)!;
        Emit("instSymbol.setterVariableWriteNew", !ReferenceEquals(setterVariableWrite, setterSymbol));

        Symbol preserveSymbol = MakeSymbol(
            "preserved",
            SymbolFlags.FunctionScopedVariable | SymbolFlags.Optional,
            CheckFlags.Readonly |
            CheckFlags.Late |
            CheckFlags.OptionalParameter |
            CheckFlags.RestParameter |
            CheckFlags.SyntheticProperty |
            CheckFlags.Mapped,
            resolvedType: tType);
        symbolChecker.ValueSymbolLinks.Get(preserveSymbol).SetNameType(symbolChecker, stringType);
        Symbol preserved = symbolChecker.InstantiateSymbol(preserveSymbol, thisOnlyMapper)!;
        Emit("instSymbol.preserveCheckFlags", (uint)preserved.CheckFlags());
        Emit("instSymbol.preserveFlags", (uint)preserved.Flags());
        Emit(
            "instSymbol.preserveNameType",
            ReferenceEquals(symbolChecker.ValueSymbolLinks.Get(preserved).GetNameType(), stringType));
        preserveSymbol.SetName("preservedRenamed");
        Emit("instSymbol.sharedName", preserved.Name());
        Emit(
            "instSymbol.sharedDeclarations",
            ReferenceEquals(preserved.Declarations(), preserveSymbol.Declarations()));

        Symbol chainOriginal = MakeSymbol(
            "chain",
            SymbolFlags.FunctionScopedVariable,
            resolvedType: tType);
        TypeMapper mapperOne = Checker.NewSimpleTypeMapper(tType, uType);
        Symbol chainFirst = symbolChecker.InstantiateSymbol(chainOriginal, mapperOne)!;
        TypeMapper mapperTwo = Checker.NewSimpleTypeMapper(uType, stringType);
        Symbol chainSecond = symbolChecker.InstantiateSymbol(chainFirst, mapperTwo)!;
        ValueSymbolLinks chainSecondLinks = symbolChecker.ValueSymbolLinks.Get(chainSecond);
        Emit("instSymbol.chainNew", !ReferenceEquals(chainSecond, chainFirst));
        Emit("instSymbol.chainTargetOriginal", ReferenceEquals(chainSecondLinks.Target, chainOriginal));
        Emit("instSymbol.chainCompositeKind", (int)chainSecondLinks.Mapper!.KindValue);
        Emit("instSymbol.chainMapOriginal", ReferenceEquals(chainSecondLinks.Mapper.Map(tType), stringType));
        Emit("instSymbol.chainMapIntermediate", ReferenceEquals(chainSecondLinks.Mapper.Map(uType), stringType));

        Symbol sharedSource = MakeSymbol(
            "shared",
            SymbolFlags.FunctionScopedVariable | SymbolFlags.Optional,
            declarations: [stringParam],
            valueDeclaration: stringParam);
        var wrapChecker = new Checker { SymbolCount = uint.MaxValue };
        Symbol wrapped = wrapChecker.NewSharedDataSymbol(sharedSource);
        Emit("sharedSymbol.counterWrap", wrapChecker.SymbolCount);
        Emit("sharedSymbol.flags", (uint)wrapped.Flags());
        Emit("sharedSymbol.name", wrapped.Name());
        sharedSource.SetName("sharedRenamed");
        Emit("sharedSymbol.sharedMutation", wrapped.Name());

        Symbol fixedConst1 = MakeSymbol("c1", SymbolFlags.FunctionScopedVariable, resolvedType: numberType);
        Symbol fixedConst2 = MakeSymbol("c2", SymbolFlags.FunctionScopedVariable, resolvedType: stringType);
        Symbol fixedVar = MakeSymbol("v", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol[] unchangedSymbols = [fixedConst1, fixedConst2];
        Symbol[] mixedSymbols = [fixedConst1, fixedVar, fixedConst2];
        Symbol[] emptySymbols = [];
        var listChecker = new Checker();
        Emit("instSymbols.nil", listChecker.InstantiateSymbols(null, mapperOne) is null);
        Symbol[]? emptyInstantiated = listChecker.InstantiateSymbols(emptySymbols, mapperOne);
        Emit("instSymbols.emptySame", ReferenceEquals(emptyInstantiated, emptySymbols));
        uint symbolListBefore = listChecker.SymbolCount;
        Symbol[]? unchangedInstantiated = listChecker.InstantiateSymbols(unchangedSymbols, mapperOne);
        Emit("instSymbols.unchangedSameSlice", ReferenceEquals(unchangedInstantiated, unchangedSymbols));
        Emit("instSymbols.unchangedNoAlloc", listChecker.SymbolCount - symbolListBefore);
        Symbol[] mixedInstantiated = listChecker.InstantiateSymbols(mixedSymbols, mapperOne)!;
        Emit("instSymbols.mixedNewSlice", !ReferenceEquals(mixedInstantiated, mixedSymbols));
        Emit("instSymbols.mixedFirstSame", ReferenceEquals(mixedInstantiated[0], fixedConst1));
        Emit(
            "instSymbols.mixedSecondTarget",
            ReferenceEquals(listChecker.ValueSymbolLinks.Get(mixedInstantiated[1]).Target, fixedVar));
        Emit("instSymbols.mixedThirdSame", ReferenceEquals(mixedInstantiated[2], fixedConst2));
        Emit("instSymbols.mixedAlloc", listChecker.SymbolCount - symbolListBefore);

        var instChecker = new Checker();
        instChecker.AnyType = anyType;
        instChecker.UnknownType = unknownType;
        Symbol instThis = MakeSymbol("instThis", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol instA = MakeSymbol(
            "instA",
            SymbolFlags.FunctionScopedVariable | SymbolFlags.Optional,
            CheckFlags.Readonly | CheckFlags.OptionalParameter | CheckFlags.RestParameter,
            resolvedType: tType);
        Symbol instB = MakeSymbol("instB", SymbolFlags.FunctionScopedVariable, resolvedType: numberType);
        Symbol instC = MakeSymbol("instC", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol[] instOriginalParams = [instA, instB, instC];
        Signature nonGeneric = instChecker.NewSignature(
            originalFlags,
            factory.NewIdentifier("non-generic"),
            null,
            instThis,
            instOriginalParams,
            returnType,
            originalPredicate,
            2);
        nonGeneric.SetComposite(instChecker, originalComposite);
        nonGeneric.FlagsValue |= SignatureFlags.NoTypePredicate;
        uint instSigBefore = instChecker.SignatureCount;
        uint instSymBefore = instChecker.SymbolCount;
        Signature instNonGeneric = instChecker.InstantiateSignature(nonGeneric, thisOnlyMapper);
        Emit("instantiate.sigCountDelta", instChecker.SignatureCount - instSigBefore);
        Emit("instantiate.symCountDelta", instChecker.SymbolCount - instSymBefore);
        Emit("instantiate.flagsMasked", instNonGeneric.FlagsValue == (originalFlags & SignatureFlags.PropagatingFlags));
        Emit("instantiate.noPredicateStripped", (instNonGeneric.FlagsValue & SignatureFlags.NoTypePredicate) == 0);
        Emit("instantiate.targetOriginal", ReferenceEquals(instNonGeneric.TargetData, nonGeneric));
        Emit("instantiate.mapperSame", ReferenceEquals(instNonGeneric.Mapper, thisOnlyMapper));
        Emit("instantiate.typeParamsNil", instNonGeneric.TypeParameters() is null);
        Emit("instantiate.declarationSame", ReferenceEquals(instNonGeneric.DeclarationValue, nonGeneric.DeclarationValue));
        Emit("instantiate.minCopied", instNonGeneric.MinArgumentCountValue);
        Emit("instantiate.resolvedMinReset", instNonGeneric.ResolvedMinArgumentCountValue);
        Emit("instantiate.returnNil", instNonGeneric.ResolvedReturnType is null);
        Emit("instantiate.predicateNil", instNonGeneric.GetResolvedTypePredicate(instChecker) is null);
        Emit("instantiate.compositeNil", instNonGeneric.GetComposite() is null);
        Emit("instantiate.paramsNewSlice", !ReferenceEquals(instNonGeneric.ParametersData, instOriginalParams));
        Emit("instantiate.thisInstantiated", !ReferenceEquals(instNonGeneric.ThisParameter(), instThis));
        Emit(
            "instantiate.thisTarget",
            ReferenceEquals(instChecker.ValueSymbolLinks.Get(instNonGeneric.ThisParameter()!).Target, instThis));
        Emit(
            "instantiate.param0Instantiated",
            !ReferenceEquals(instNonGeneric.ParametersData![0], instA));
        Emit(
            "instantiate.param0Target",
            ReferenceEquals(instChecker.ValueSymbolLinks.Get(instNonGeneric.ParametersData[0]).Target, instA));
        Emit(
            "instantiate.param0CheckFlags",
            (uint)instNonGeneric.ParametersData[0].CheckFlags());
        Emit(
            "instantiate.param0SymbolFlags",
            (uint)instNonGeneric.ParametersData[0].Flags());
        Emit("instantiate.param1Same", ReferenceEquals(instNonGeneric.ParametersData![1], instB));
        Emit("instantiate.param2Instantiated", !ReferenceEquals(instNonGeneric.ParametersData![2], instC));
        Emit(
            "instantiate.param0Map",
            ReferenceEquals(
                instChecker.ValueSymbolLinks.Get(instNonGeneric.ParametersData[0]).Mapper?.Map(tType),
                stringType));

        uint nullMapSigBefore = instChecker.SignatureCount;
        uint nullMapSymBefore = instChecker.SymbolCount;
        Signature nullMapped = instChecker.InstantiateSignature(nonGeneric, null);
        Emit("instantiate.nullMapSigDelta", instChecker.SignatureCount - nullMapSigBefore);
        Emit("instantiate.nullMapSymDelta", instChecker.SymbolCount - nullMapSymBefore);
        Emit("instantiate.nullMapMapperNil", nullMapped.Mapper is null);
        Emit("instantiate.nullMapParamsSame", ReferenceEquals(nullMapped.ParametersData, instOriginalParams));
        Emit("instantiate.nullMapThisSame", ReferenceEquals(nullMapped.ThisParameter(), instThis));

        Type[] genericParams = [tType, uType];
        Symbol genThis = MakeSymbol("genThis", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol genA = MakeSymbol("genA", SymbolFlags.FunctionScopedVariable, resolvedType: tType);
        Symbol genB = MakeSymbol("genB", SymbolFlags.FunctionScopedVariable, resolvedType: uType);
        Symbol genC = MakeSymbol("genC", SymbolFlags.FunctionScopedVariable, resolvedType: numberType);
        Symbol[] genOriginalParams = [genA, genB, genC];
        Signature genericSignature = instChecker.NewSignature(
            SignatureFlags.HasLiteralTypes | SignatureFlags.Construct | SignatureFlags.IsInnerCallChain,
            factory.NewIdentifier("generic"),
            genericParams,
            genThis,
            genOriginalParams,
            returnType,
            originalPredicate,
            2);
        genericSignature.SetComposite(instChecker, originalComposite);
        TypeMapper pairMapper = Checker.NewTypeMapper(
            [tType, uType],
            [stringType, numberType]);
        uint genSigBefore = instChecker.SignatureCount;
        uint genSymBefore = instChecker.SymbolCount;
        Signature instantiatedGeneric = instChecker.InstantiateSignatureEx(
            genericSignature,
            pairMapper,
            eraseTypeParameters: false);
        Emit("instantiate.genericSigDelta", instChecker.SignatureCount - genSigBefore);
        Emit("instantiate.genericSymDelta", instChecker.SymbolCount - genSymBefore);
        Type[]? freshParams = instantiatedGeneric.TypeParameters();
        Emit("instantiate.genericFreshLen", freshParams?.Length ?? -1);
        Emit("instantiate.genericFirstFresh", !ReferenceEquals(freshParams?[0], tType));
        Emit("instantiate.genericFirstTarget", ReferenceEquals(freshParams?[0].Target(), tType));
        Emit("instantiate.genericFirstSymbolSame", ReferenceEquals(freshParams?[0].Symbol(), symT));
        Emit("instantiate.genericSecondFresh", !ReferenceEquals(freshParams?[1], uType));
        Emit("instantiate.genericSecondTarget", ReferenceEquals(freshParams?[1].Target(), uType));
        Emit("instantiate.genericSecondSymbolSame", ReferenceEquals(freshParams?[1].Symbol(), symU));
        Emit(
            "instantiate.genericFreshMapper",
            ReferenceEquals(freshParams?[0].AsTypeParameter().Mapper, instantiatedGeneric.Mapper));
        Emit(
            "instantiate.genericFreshSecondMapper",
            ReferenceEquals(freshParams?[1].AsTypeParameter().Mapper, instantiatedGeneric.Mapper));
        Emit("instantiate.genericMapperComposite", (int)instantiatedGeneric.Mapper!.KindValue);
        Emit(
            "instantiate.genericMapOriginal",
            ReferenceEquals(instantiatedGeneric.Mapper.Map(tType), freshParams?[0]));
        Emit(
            "instantiate.genericMapSecond",
            ReferenceEquals(instantiatedGeneric.Mapper.Map(uType), freshParams?[1]));
        Emit(
            "instantiate.genericMapPrimitive",
            ReferenceEquals(instantiatedGeneric.Mapper.Map(stringType), stringType));
        Emit("instantiate.originalTUnmapped", tType.AsTypeParameter().Mapper is null);
        Emit("instantiate.originalUUnmapped", uType.AsTypeParameter().Mapper is null);
        Emit("instantiate.genericParamsNew", !ReferenceEquals(instantiatedGeneric.ParametersData, genOriginalParams));
        Emit(
            "instantiate.genericParamAMapped",
            ReferenceEquals(
                instChecker.ValueSymbolLinks.Get(instantiatedGeneric.ParametersData![0]).Mapper?.Map(tType),
                freshParams?[0]));
        Emit(
            "instantiate.genericParamBMapped",
            ReferenceEquals(
                instChecker.ValueSymbolLinks.Get(instantiatedGeneric.ParametersData![1]).Mapper?.Map(uType),
                freshParams?[1]));
        Emit("instantiate.genericParamCSame", ReferenceEquals(instantiatedGeneric.ParametersData![2], genC));
        Emit("instantiate.genericThisNew", !ReferenceEquals(instantiatedGeneric.ThisParameter(), genThis));
        Emit(
            "instantiate.genericFlags",
            instChecker.SignatureCount > 0 &&
            instantiatedGeneric.FlagsValue ==
                ((SignatureFlags.HasLiteralTypes | SignatureFlags.Construct | SignatureFlags.IsInnerCallChain) &
                 SignatureFlags.PropagatingFlags));
        Emit("instantiate.genericTarget", ReferenceEquals(instantiatedGeneric.TargetData, genericSignature));
        Emit("instantiate.genericReturnNil", instantiatedGeneric.ResolvedReturnType is null);
        Emit("instantiate.genericPredicateNil", instantiatedGeneric.GetResolvedTypePredicate(instChecker) is null);
        Emit("instantiate.genericCompositeNil", instantiatedGeneric.GetComposite() is null);

        uint eraseSigBefore = instChecker.SignatureCount;
        uint eraseSymBefore = instChecker.SymbolCount;
        Signature erasedGeneric = instChecker.InstantiateSignatureEx(
            genericSignature,
            pairMapper,
            eraseTypeParameters: true);
        Emit("instantiate.eraseSigDelta", instChecker.SignatureCount - eraseSigBefore);
        Emit("instantiate.eraseSymDelta", instChecker.SymbolCount - eraseSymBefore);
        Emit("instantiate.eraseTypeParamsNil", erasedGeneric.TypeParameters() is null);
        Emit("instantiate.eraseMapperSame", ReferenceEquals(erasedGeneric.Mapper, pairMapper));
        Emit(
            "instantiate.eraseMapT",
            ReferenceEquals(instChecker.ValueSymbolLinks.Get(erasedGeneric.ParametersData![0]).Mapper?.Map(tType), stringType));
        Emit(
            "instantiate.eraseMapU",
            ReferenceEquals(instChecker.ValueSymbolLinks.Get(erasedGeneric.ParametersData![1]).Mapper?.Map(uType), numberType));
        Emit("instantiate.eraseParamCSame", ReferenceEquals(erasedGeneric.ParametersData![2], genC));

        Signature normalInstantiated = instChecker.InstantiateSignature(genericSignature, pairMapper);
        Emit("instantiate.normalRetainsTypeParams", normalInstantiated.TypeParameters()?.Length == 2);
        Emit("instantiate.normalMapperComposite", (int)normalInstantiated.Mapper!.KindValue);

        Signature[] signatureList = [nonGeneric, genericSignature];
        Signature[] emptySignatureList = [];
        uint listSigBefore = instChecker.SignatureCount;
        Emit("instSignatures.nil", instChecker.InstantiateSignatures(null, thisOnlyMapper) is null);
        Signature[]? emptySignatures = instChecker.InstantiateSignatures(emptySignatureList, thisOnlyMapper);
        Emit("instSignatures.emptySame", ReferenceEquals(emptySignatures, emptySignatureList));
        Signature[] instantiatedList = instChecker.InstantiateSignatures(signatureList, thisOnlyMapper)!;
        Emit("instSignatures.newSlice", !ReferenceEquals(instantiatedList, signatureList));
        Emit("instSignatures.firstTarget", ReferenceEquals(instantiatedList[0].TargetData, nonGeneric));
        Emit("instSignatures.secondTarget", ReferenceEquals(instantiatedList[1].TargetData, genericSignature));
        Emit("instSignatures.secondFreshParams", instantiatedList[1].TypeParameters()?.Length == 2);
        Emit("instSignatures.signatureDelta", instChecker.SignatureCount - listSigBefore);

        var counterChecker = new Checker();
        Emit("counter.symbolInitial", counterChecker.SymbolCount);
        Symbol createdSymbol = counterChecker.NewSymbol(
            SymbolFlags.FunctionScopedVariable,
            "created");
        Emit("counter.afterNewSymbol", counterChecker.SymbolCount);
        Emit("counter.newSymbolTransient", (createdSymbol.Flags() & SymbolFlags.Transient) != 0);
        Symbol sharedCreated = counterChecker.NewSharedDataSymbol(createdSymbol);
        Emit("counter.afterSharedData", counterChecker.SymbolCount);
        Emit("counter.sharedNameBefore", sharedCreated.Name());
        createdSymbol.SetName("createdRenamed");
        Emit("counter.sharedNameMutated", sharedCreated.Name());
        Symbol explicitSymbol = counterChecker.NewSymbolEx(
            SymbolFlags.Property,
            "explicit",
            CheckFlags.Readonly);
        Emit("counter.afterNewSymbolEx", counterChecker.SymbolCount);
        Emit("counter.explicitCheckFlags", (uint)explicitSymbol.CheckFlags());
        Emit("counter.explicitFlags", (uint)explicitSymbol.Flags());
        Emit("counter.signatureInitial", counterChecker.SignatureCount);
        Signature counterSignatureOne = counterChecker.NewSignature(
            SignatureFlags.None,
            factory.NewIdentifier("counter-one"),
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("counter.afterSignatureOne", counterChecker.SignatureCount);
        Emit(
            "counter.signatureOneIdMatches",
            (uint)counterSignatureOne.Id() == counterChecker.SignatureCount);
        Signature counterSignatureTwo = counterChecker.NewSignature(
            SignatureFlags.Construct,
            factory.NewIdentifier("counter-two"),
            null,
            null,
            null,
            null,
            null,
            0);
        Emit("counter.afterSignatureTwo", counterChecker.SignatureCount);
        Emit(
            "counter.signatureTwoIdMatches",
            (uint)counterSignatureTwo.Id() == counterChecker.SignatureCount);
        Emit(
            "counter.signatureIdsDistinct",
            counterSignatureOne.Id() != counterSignatureTwo.Id());

        return lines;
    }
}
