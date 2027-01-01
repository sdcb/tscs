// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/checker/types.go and type-allocation helpers in internal/checker/checker.go.
// Offline differential verifier against the pinned Go package through a temporary overlay.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.JsNum;
using Type = TypeScriptCS.Checker.Type;

namespace CheckerTypesVerifier;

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
                $"PASS checker types: {expected.Count} differential observations cover IDs, casts, " +
                "primitive singletons, literal interning, fresh/regular, widening, unions, intersections, " +
                "type references, type parameters, mappers, instantiation, substitutions, guards, and links.");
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

        Emit("size.typeId", Unsafe.SizeOf<TypeId>());
        Emit("size.signatureId", Unsafe.SizeOf<SignatureId>());

        var checker = new Checker();
        Type anyType = checker.NewIntrinsicType(TypeFlags.Any, "any");
        Emit("counter.initial", 0u);
        Emit("counter.afterFirst", checker.TypeCount);
        Emit("intrinsic.id", (uint)anyType.Id());
        Emit("intrinsic.flags", (uint)anyType.Flags());
        Emit("intrinsic.objectFlags", (uint)anyType.ObjectFlags());
        Emit("intrinsic.kind", (byte)anyType.Kind());
        Emit("intrinsic.name", anyType.AsIntrinsicType().IntrinsicName());
        Emit("intrinsic.owner", ReferenceEquals(anyType.Owner(), checker));

        var otherChecker = new Checker();
        Type otherType = otherChecker.NewIntrinsicType(TypeFlags.Unknown, "unknown");
        Emit("counter.independent", (uint)otherType.Id());

        Type masked = checker.NewIntrinsicTypeEx(
            TypeFlags.Any,
            "masked",
            ObjectFlags.NonInferrableType | ObjectFlags.ContainsWideningType |
            ObjectFlags.CouldContainTypeVariablesComputed | ObjectFlags.MembersResolved);
        Emit("intrinsic.maskedId", (uint)masked.Id());
        Emit("intrinsic.maskedObjectFlags", (uint)masked.ObjectFlags());

        var wrappedChecker = new Checker { TypeCount = uint.MaxValue };
        Type wrapped = wrappedChecker.NewIntrinsicType(TypeFlags.Any, "wrapped");
        Emit("counter.wrappedId", (uint)wrapped.Id());
        Emit("counter.wrappedCount", wrappedChecker.TypeCount);

        var castCases = new (string Name, TypeKind Kind, TypeBase Data, Func<Type, object> Cast)[]
        {
            ("IntrinsicType", TypeKind.Intrinsic, new IntrinsicType(), static t => t.AsIntrinsicType()),
            ("LiteralType", TypeKind.Literal, new LiteralType(), static t => t.AsLiteralType()),
            ("UniqueESSymbolType", TypeKind.UniqueESSymbol, new UniqueESSymbolType(), static t => t.AsUniqueESSymbolType()),
            ("TypeParameter", TypeKind.TypeParameter, new TypeParameter(), static t => t.AsTypeParameter()),
            ("IndexType", TypeKind.Index, new IndexType(), static t => t.AsIndexType()),
            ("IndexedAccessType", TypeKind.IndexedAccess, new IndexedAccessType(), static t => t.AsIndexedAccessType()),
            ("TemplateLiteralType", TypeKind.TemplateLiteral, new TemplateLiteralType(), static t => t.AsTemplateLiteralType()),
            ("StringMappingType", TypeKind.StringMapping, new StringMappingType(), static t => t.AsStringMappingType()),
            ("SubstitutionType", TypeKind.Substitution, new SubstitutionType(), static t => t.AsSubstitutionType()),
            ("ConditionalType", TypeKind.Conditional, new ConditionalType(), static t => t.AsConditionalType()),
            ("ObjectType", TypeKind.Object, new ObjectType(), static t => t.AsObjectType()!),
            ("TypeReference", TypeKind.TypeReference, new TypeReference(), static t => t.AsTypeReference()!),
            ("InterfaceType", TypeKind.Interface, new InterfaceType(), static t => t.AsInterfaceType()!),
            ("TupleType", TypeKind.Tuple, new TupleType(), static t => t.AsTupleType()),
            ("InstantiationExpressionType", TypeKind.InstantiationExpression, new InstantiationExpressionType(), static t => t.AsInstantiationExpressionType()),
            ("MappedType", TypeKind.Mapped, new MappedType(), static t => t.AsMappedType()),
            ("ReverseMappedType", TypeKind.ReverseMapped, new ReverseMappedType(), static t => t.AsReverseMappedType()),
            ("EvolvingArrayType", TypeKind.EvolvingArray, new EvolvingArrayType(), static t => t.AsEvolvingArrayType()),
            ("UnionType", TypeKind.Union, new UnionType(), static t => t.AsUnionType()),
            ("IntersectionType", TypeKind.Intersection, new IntersectionType(), static t => t.AsIntersectionType()),
        };
        foreach ((string name, TypeKind kind, TypeBase data, Func<Type, object> cast) in castCases)
        {
            var castChecker = new Checker();
            Type type = castChecker.NewType(TypeFlags.Any, ObjectFlags.None, data.AsType(), kind);
            Emit("cast." + name + ".concrete", ReferenceEquals(cast(type), data));
            Emit("cast." + name + ".constrained", ReferenceEquals(type.AsConstrainedType(), data.AsConstrainedType()));
            Emit("cast." + name + ".structured", ReferenceEquals(type.AsStructuredType(), data.AsStructuredType()));
            Emit("cast." + name + ".object", ReferenceEquals(type.AsObjectType(), data.AsObjectType()));
            Emit("cast." + name + ".reference", ReferenceEquals(type.AsTypeReference(), data.AsTypeReference()));
            Emit("cast." + name + ".interface", ReferenceEquals(type.AsInterfaceType(), data.AsInterfaceType()));
            Emit("cast." + name + ".unionOrIntersection", ReferenceEquals(type.AsUnionOrIntersectionType(), data.AsUnionOrIntersectionType()));
            type.FlagsValue = TypeFlags.Never;
            type.ObjectFlagsValue = ObjectFlags.Reference;
            Emit("cast." + name + ".afterMutation", ReferenceEquals(cast(type), data));
            Emit("cast." + name + ".invalidLiteralPanic", DidPanic(() => _ = type.AsLiteralType()));
        }

        Type regularFalse = checker.NewLiteralType(TypeFlags.BooleanLiteral, false, null);
        LiteralType falseType = regularFalse.AsLiteralType();
        Emit("literal.false.id", (uint)falseType.Id());
        Emit("literal.false.flags", (uint)falseType.Flags());
        Emit("literal.false.regularSelf", ReferenceEquals(falseType.RegularType(), falseType.AsType()));
        Emit("literal.false.freshNil", falseType.FreshType() is null);
        Emit("literal.false.value", falseType.Value() is false);
        Emit("literal.false.string", falseType.ToString());
        Emit("literal.false.booleanLike", regularFalse.IsBooleanLike());
        Emit("literal.false.stringLike", regularFalse.IsStringLike());

        Type regularTrue = checker.NewLiteralType(TypeFlags.BooleanLiteral, true, null);
        Type freshTrue = checker.NewLiteralType(TypeFlags.BooleanLiteral, true, regularTrue);
        Emit("literal.true.regularIdentity", ReferenceEquals(freshTrue.AsLiteralType().RegularType(), regularTrue));
        Emit("literal.true.freshNil", freshTrue.AsLiteralType().FreshType() is null);
        Emit("literal.true.string", freshTrue.AsLiteralType().ToString());

        string[] stringCases =
        [
            "plain",
            "a\"b\\c",
            "line\ncol\t\r\b\f\v\x01",
            "\u00000",
            "\u0000x",
            "'single'",
            "\u2028\u2029\u0085",
            "é😀",
        ];
        for (int index = 0; index < stringCases.Length; index++)
        {
            Type literal = checker.NewLiteralType(TypeFlags.StringLiteral, stringCases[index], null);
            Emit($"literal.string.{index}", literal.AsLiteralType().ToString());
        }

        Number[] numberCases = [new Number(1.5), new Number(42)];
        for (int index = 0; index < numberCases.Length; index++)
        {
            Type literal = checker.NewLiteralType(TypeFlags.NumberLiteral, numberCases[index], null);
            Emit($"literal.number.{index}", literal.AsLiteralType().ToString());
        }

        Type bigIntLiteral = checker.NewLiteralType(
            TypeFlags.BigIntLiteral,
            new PseudoBigInt(true, "123"),
            null);
        Emit("literal.bigint", bigIntLiteral.AsLiteralType().ToString());
        Type zeroBigIntLiteral = checker.NewLiteralType(TypeFlags.BigIntLiteral, default(PseudoBigInt), null);
        Emit("literal.bigintZero", zeroBigIntLiteral.AsLiteralType().ToString());

        Type computedEnum = checker.NewLiteralType(TypeFlags.Enum, null, null);
        Emit("literal.enum.nilValue", computedEnum.AsLiteralType().Value() is null);
        Emit("literal.enum.stringPanic", DidPanic(() => _ = computedEnum.AsLiteralType().ToString()));
        Emit("valueToString.invalidPanic", DidPanic(() => _ = Checker.ValueToString(42)));

        Type guard = checker.NewIntrinsicType(
            TypeFlags.Union | TypeFlags.StringLiteral | TypeFlags.NumberLiteral | TypeFlags.BigIntLiteral |
            TypeFlags.EnumLiteral | TypeFlags.BooleanLike | TypeFlags.StringLike |
            TypeFlags.TypeParameter | TypeFlags.Index,
            "guard");
        guard.ObjectFlagsValue = ObjectFlags.Class;
        Emit("guard.union", guard.IsUnion());
        Emit("guard.intersection", guard.IsIntersection());
        Emit("guard.string", guard.IsString());
        Emit("guard.stringLiteral", guard.IsStringLiteral());
        Emit("guard.numberLiteral", guard.IsNumberLiteral());
        Emit("guard.bigIntLiteral", guard.IsBigIntLiteral());
        Emit("guard.enumLiteral", guard.IsEnumLiteral());
        Emit("guard.booleanLike", guard.IsBooleanLike());
        Emit("guard.stringLike", guard.IsStringLike());
        Emit("guard.class", guard.IsClass());
        Emit("guard.typeParameter", guard.IsTypeParameter());
        Emit("guard.index", guard.IsIndex());

        Symbol symbol = Symbol.NewSymbol();
        Type unique = checker.NewUniqueESSymbolType(symbol, "uniqueName");
        Emit("unique.flags", (uint)unique.Flags());
        Emit("unique.symbolIdentity", ReferenceEquals(unique.Symbol(), symbol));
        Emit("unique.name", unique.AsUniqueESSymbolType().Name());
        Emit("unique.castIdentity", ReferenceEquals(unique.AsUniqueESSymbolType().AsType(), unique));

        var objectCases = new (string Name, ObjectFlags Flags, TypeKind Kind)[]
        {
            ("Interface", ObjectFlags.Interface, TypeKind.Interface),
            ("Class", ObjectFlags.Class, TypeKind.Interface),
            ("Tuple", ObjectFlags.Tuple, TypeKind.Tuple),
            ("Reference", ObjectFlags.Reference, TypeKind.TypeReference),
            ("Mapped", ObjectFlags.Mapped, TypeKind.Mapped),
            ("ReverseMapped", ObjectFlags.ReverseMapped, TypeKind.ReverseMapped),
            ("EvolvingArray", ObjectFlags.EvolvingArray, TypeKind.EvolvingArray),
            ("InstantiationExpression", ObjectFlags.InstantiationExpressionType, TypeKind.InstantiationExpression),
            ("Anonymous", ObjectFlags.Anonymous, TypeKind.Object),
        };
        foreach ((string name, ObjectFlags flags, TypeKind expectedKind) in objectCases)
        {
            Type objectType = checker.NewObjectType(flags, symbol);
            Emit("object." + name + ".kind", (byte)objectType.Kind());
            Emit("object." + name + ".expectedKind", (byte)expectedKind);
            Emit("object." + name + ".flags", (uint)objectType.Flags());
            Emit("object." + name + ".objectFlags", (uint)objectType.ObjectFlags());
            Emit("object." + name + ".symbolIdentity", ReferenceEquals(objectType.Symbol(), symbol));
            Emit("object." + name + ".objectCast", objectType.AsObjectType() is not null);
            Emit("object." + name + ".structuredCast", objectType.AsStructuredType() is not null);
            Emit("object." + name + ".constrainedCast", objectType.AsConstrainedType() is not null);
        }

        Emit("object.invalidPanic", DidPanic(() => _ = checker.NewObjectType(ObjectFlags.None, null)));

        Type typeParameter = checker.NewTypeParameter(symbol);
        Emit("typeParameter.flags", (uint)typeParameter.Flags());
        Emit("typeParameter.symbolIdentity", ReferenceEquals(typeParameter.Symbol(), symbol));
        Emit("typeParameter.castIdentity", ReferenceEquals(typeParameter.AsTypeParameter().AsType(), typeParameter));
        Emit("typeParameter.constrainedIdentity", ReferenceEquals(typeParameter.AsConstrainedType(), typeParameter.AsTypeParameter()));
        Emit("typeParameter.structuredNil", typeParameter.AsStructuredType() is null);
        Emit("typeParameter.guard", typeParameter.IsTypeParameter());

        Type partA = checker.NewIntrinsicType(TypeFlags.String, "a");
        Type partB = checker.NewIntrinsicType(TypeFlags.Number, "b");
        Type partC = checker.NewIntrinsicType(TypeFlags.Boolean, "c");
        Type[] input = [partA, partB];
        Type union = checker.NewUnionType(ObjectFlags.PrimitiveUnion, input);
        UnionType unionType = union.AsUnionType();
        input[0] = partC;
        Emit("union.flags", (uint)union.Flags());
        Emit("union.objectFlags", (uint)union.ObjectFlags());
        Emit("union.copied", ReferenceEquals(unionType.Types()![0], partA) && ReferenceEquals(unionType.Types()![1], partB));
        Emit("union.distributedFirst", ReferenceEquals(union.Distributed()![0], partA));
        Emit("union.originNil", unionType.Origin() is null);
        Type nilUnion = checker.NewUnionType(ObjectFlags.None, null);
        Type emptyUnion = checker.NewUnionType(ObjectFlags.None, []);
        Emit("union.nilTypes", nilUnion.AsUnionType().Types() is null);
        Emit("union.emptyTypes", emptyUnion.AsUnionType().Types() is null);
        Emit("never.distributedNil", checker.NewIntrinsicType(TypeFlags.Never, "never").Distributed() is null);
        Type[] stringParts = partA.Distributed()!;
        Emit("single.distributedLength", stringParts.Length);
        Emit("single.distributedIdentity", stringParts.Length == 1 && ReferenceEquals(stringParts[0], partA));

        Type[] intersectionInput = [partA, partB];
        Type intersection = checker.NewIntersectionType(ObjectFlags.None, intersectionInput);
        intersectionInput[1] = partC;
        Emit("intersection.flags", (uint)intersection.Flags());
        Emit("intersection.copied", ReferenceEquals(intersection.AsIntersectionType().Types()![1], partB));
        Emit("intersection.guard", intersection.IsIntersection());

        Type indexedAccess = checker.NewIndexedAccessType(partA, partB, AccessFlags.Persistent);
        IndexedAccessType indexed = indexedAccess.AsIndexedAccessType();
        Emit("indexedAccess.flags", (uint)indexedAccess.Flags());
        Emit("indexedAccess.objectIdentity", ReferenceEquals(indexed.ObjectType(), partA));
        Emit("indexedAccess.indexIdentity", ReferenceEquals(indexed.IndexType(), partB));
        Emit("indexedAccess.accessFlags", (uint)indexed.AccessFlags);
        Emit("indexedAccess.constrainedIdentity", ReferenceEquals(indexedAccess.AsConstrainedType(), indexed));

        Type indexType = checker.NewIndexType(partA, IndexFlags.StringsOnly);
        Emit("index.flags", (uint)indexType.Flags());
        Emit("index.targetIdentity", ReferenceEquals(indexType.Target(), partA));
        Emit("index.guard", indexType.IsIndex());
        Emit("index.castIdentity", ReferenceEquals(indexType.AsIndexType().AsType(), indexType));

        string[] templateTexts = ["", "_"];
        Type[] templateTypes = [partA];
        Type templateLiteral = checker.NewTemplateLiteralType(templateTexts, templateTypes);
        templateTypes[0] = partC;
        Emit("template.flags", (uint)templateLiteral.Flags());
        Emit("template.textsShared", templateLiteral.AsTemplateLiteralType().Texts()![1] == "_");
        Emit("template.typesShared", ReferenceEquals(templateLiteral.Types()![0], partC));
        templateLiteral.AsTemplateLiteralType().Types()![0] = partB;
        Emit("template.inputShared", ReferenceEquals(templateTypes[0], partB));

        Type stringMapping = checker.NewStringMappingType(symbol, partA);
        Emit("stringMapping.flags", (uint)stringMapping.Flags());
        Emit("stringMapping.symbolIdentity", ReferenceEquals(stringMapping.Symbol(), symbol));
        Emit("stringMapping.targetIdentity", ReferenceEquals(stringMapping.Target(), partA));
        Emit("stringMapping.stringLike", stringMapping.IsStringLike());

        Type substitution = checker.NewSubstitutionType(partA, partB);
        SubstitutionType substitutionData = substitution.AsSubstitutionType();
        Emit("substitution.flags", (uint)substitution.Flags());
        Emit("substitution.baseIdentity", ReferenceEquals(substitutionData.BaseType(), partA));
        Emit("substitution.constraintIdentity", ReferenceEquals(substitutionData.SubstConstraint(), partB));

        InterfaceType interfaceType = checker.NewObjectType(ObjectFlags.Interface, null).AsInterfaceType()!;
        Type p0 = checker.NewIntrinsicType(TypeFlags.Any, "p0");
        Type p1 = checker.NewIntrinsicType(TypeFlags.Any, "p1");
        Type p2 = checker.NewIntrinsicType(TypeFlags.Any, "p2");
        Type thisParam = checker.NewIntrinsicType(TypeFlags.Any, "this");
        interfaceType.AllTypeParameters = [p0, p1, p2, thisParam];
        interfaceType.OuterTypeParameterCount = 1;
        interfaceType.ThisTypeData = thisParam;
        Emit("interface.outerLength", interfaceType.OuterTypeParameters()!.Length);
        Emit("interface.outerIdentity", ReferenceEquals(interfaceType.OuterTypeParameters()![0], p0));
        Emit("interface.localLength", interfaceType.LocalTypeParameters()!.Length);
        Emit("interface.localIdentity", ReferenceEquals(interfaceType.LocalTypeParameters()![0], p1));
        Emit("interface.parametersLength", interfaceType.TypeParameters()!.Length);
        Emit("interface.parametersLast", ReferenceEquals(interfaceType.TypeParameters()![1], p2));
        Emit("interface.thisIdentity", ReferenceEquals(interfaceType.ThisType(), thisParam));
        InterfaceType emptyInterface = new InterfaceType();
        Emit("interface.emptyOuterNil", emptyInterface.OuterTypeParameters() is null);
        Emit("interface.emptyLocalNil", emptyInterface.LocalTypeParameters() is null);
        Emit("interface.emptyParametersNil", emptyInterface.TypeParameters() is null);

        TupleType tuple = checker.NewObjectType(ObjectFlags.Tuple, null).AsTupleType()!;
        tuple.ElementInfosData =
        [
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Optional),
            new TupleElementInfo(ElementFlags.Rest),
        ];
        tuple.MinLength = 2;
        tuple.FixedLengthData = 2;
        tuple.CombinedFlags = ElementFlags.Required | ElementFlags.Optional | ElementFlags.Rest;
        tuple.Readonly = true;
        ElementFlags[] elementFlags = tuple.ElementFlags();
        Emit("tuple.fixedLength", tuple.FixedLength());
        Emit("tuple.readonly", tuple.IsReadonly());
        Emit("tuple.infoLength", tuple.ElementInfos()!.Length);
        Emit("tuple.flags0", (uint)elementFlags[0]);
        Emit("tuple.flags1", (uint)elementFlags[1]);
        Emit("tuple.flags2", (uint)elementFlags[2]);
        var emptyTuple = new TupleType();
        Emit("tuple.emptyFlagsNil", false);
        Emit("tuple.emptyFlagsLength", emptyTuple.ElementFlags().Length);

        TypeReference refType = checker.NewObjectType(ObjectFlags.Reference | ObjectFlags.Tuple, null).AsTypeReference()!;
        refType.TargetData = tuple.AsType();
        Type tupleRef = refType.AsType();
        Emit("tupleRef.guard", tupleRef.IsTupleType());
        Emit("tupleRef.targetIdentity", ReferenceEquals(tupleRef.Target(), tuple.AsType()));
        Emit("tupleRef.targetTupleIdentity", ReferenceEquals(tupleRef.TargetTupleType(), tuple));
        TypeReference interfaceRef = checker.NewObjectType(ObjectFlags.Reference, null).AsTypeReference()!;
        interfaceRef.TargetData = interfaceType.AsType();
        Emit("interfaceRef.targetInterfaceIdentity", ReferenceEquals(interfaceRef.AsType().TargetInterfaceType(), interfaceType));

        var valueLinks = new ValueSymbolLinks();
        Emit("valueLinks.initialExtraNil", valueLinks.Extra is null);
        valueLinks.SetWriteType(checker, null);
        Emit("valueLinks.nullWriteNoAlloc", valueLinks.Extra is null);
        valueLinks.SetWriteType(checker, partA);
        Emit("valueLinks.writeIdentity", ReferenceEquals(valueLinks.GetWriteType(), partA));
        valueLinks.SetNameType(checker, partB);
        valueLinks.SetContainingType(checker, partC);
        Emit("valueLinks.nameIdentity", ReferenceEquals(valueLinks.GetNameType(), partB));
        Emit("valueLinks.containingIdentity", ReferenceEquals(valueLinks.GetContainingType(), partC));
        valueLinks.SetWriteType(checker, null);
        Emit("valueLinks.extraRetained", valueLinks.Extra is not null);
        Emit("valueLinks.writeCleared", valueLinks.GetWriteType() is null);

        var typeLinks = new TypeNodeLinks();
        Emit("typeLinks.initialNil", typeLinks.GetOuterTypeParameters() is null);
        typeLinks.SetOuterTypeParameters(checker, Array.Empty<Type>());
        Emit("typeLinks.emptyNonNil", typeLinks.GetOuterTypeParameters() is not null);
        Emit("typeLinks.emptyLength", typeLinks.GetOuterTypeParameters()!.Length);
        typeLinks.SetOuterTypeParameters(checker, [partA]);
        Emit("typeLinks.identity", ReferenceEquals(typeLinks.GetOuterTypeParameters()![0], partA));
        typeLinks.SetOuterTypeParameters(checker, null);
        Emit("typeLinks.resetNil", typeLinks.GetOuterTypeParameters() is null);

        TypeAlias? nilAlias = null;
        Emit("alias.nilSymbol", nilAlias.Symbol() is null);
        Emit("alias.nilArguments", nilAlias.TypeArguments() is null);
        Type[] aliasArgs = [partA];
        var alias = new TypeAlias(symbol, aliasArgs);
        Emit("alias.symbolIdentity", ReferenceEquals(alias.Symbol(), symbol));
        Emit("alias.argumentsIdentity", ReferenceEquals(alias.TypeArguments()![0], partA));

        TypePredicate predicate = TypePredicate.NewTypePredicate(
            TypePredicateKind.AssertsIdentifier,
            "value",
            3,
            partA);
        Emit("predicate.kind", (int)predicate.Kind());
        Emit("predicate.name", predicate.ParameterName());
        Emit("predicate.index", predicate.ParameterIndex());
        Emit("predicate.typeIdentity", ReferenceEquals(predicate.Type(), partA));
        IndexInfo indexInfo = IndexInfo.NewIndexInfo(partA, partB, true, null);
        Emit("indexInfo.keyIdentity", ReferenceEquals(indexInfo.KeyType(), partA));
        Emit("indexInfo.valueIdentity", ReferenceEquals(indexInfo.ValueType(), partB));
        Emit("indexInfo.readonly", indexInfo.IsReadonly());
        Emit("indexInfo.declarationNil", indexInfo.Declaration() is null);
        Emit("indexInfo.indexSymbolNil", indexInfo.IndexSymbol is null);
        Emit("indexInfo.componentsNil", indexInfo.Components is null);

        var nodeLinks = new NodeLinks();
        Emit("nodeLinks.flags", (uint)nodeLinks.Flags);
        Emit("nodeLinks.scopeChange", (byte)nodeLinks.DeclarationRequiresScopeChange);
        Emit("nodeLinks.ambientReported", nodeLinks.HasReportedStatementInAmbientContext);
        var computedName = new ComputedNameNodeLinks();
        Emit("computedName.nameEmpty", computedName.Name.Length == 0);
        var sourceLinks = new SourceFileLinks();
        Emit("sourceLinks.typeChecked", sourceLinks.TypeChecked);
        Emit("sourceLinks.namespaceEmpty", sourceLinks.LocalJsxNamespace.Length == 0 && sourceLinks.LocalJsxFragmentNamespace.Length == 0);
        var membersAndExports = new MembersAndExportsLinks();
        Emit("membersAndExports.slot0Nil", membersAndExports.Values[0] is null);
        Emit("membersAndExports.slot1Nil", membersAndExports.Values[1] is null);

        void EmitPrimitiveInitialization(string prefix, bool strictNullChecks, bool exactOptionalPropertyTypes)
        {
            var primitiveChecker = new Checker
            {
                StrictNullChecks = strictNullChecks,
                ExactOptionalPropertyTypes = exactOptionalPropertyTypes,
            };
            primitiveChecker.InitializePrimitiveTypes();
            Type any = primitiveChecker.AnyType!;
            Type auto = primitiveChecker.AutoType!;
            Type wildcard = primitiveChecker.WildcardType!;
            Type blocked = primitiveChecker.BlockedStringType!;
            Type error = primitiveChecker.ErrorType!;
            Type unresolved = primitiveChecker.UnresolvedType!;
            Type nonInferrableAny = primitiveChecker.NonInferrableAnyType!;
            Type intrinsicMarker = primitiveChecker.IntrinsicMarkerType!;
            Type unknown = primitiveChecker.UnknownType!;
            Type undefined = primitiveChecker.UndefinedType!;
            Type undefinedWidening = primitiveChecker.UndefinedWideningType!;
            Type missing = primitiveChecker.MissingType!;
            Type optional = primitiveChecker.OptionalType!;
            Type undefinedOrMissing = primitiveChecker.UndefinedOrMissingType!;
            Type nullType = primitiveChecker.NullType!;
            Type nullWidening = primitiveChecker.NullWideningType!;
            Type stringType = primitiveChecker.StringType!;
            Type numberType = primitiveChecker.NumberType!;
            Type bigIntType = primitiveChecker.BigIntType!;
            Type regularFalse = primitiveChecker.RegularFalseType!;
            Type falseType = primitiveChecker.FalseType!;
            Type regularTrue = primitiveChecker.RegularTrueType!;
            Type trueType = primitiveChecker.TrueType!;
            Type booleanType = primitiveChecker.BooleanType!;
            Type esSymbol = primitiveChecker.ESSymbolType!;
            Type voidType = primitiveChecker.VoidType!;
            Type neverType = primitiveChecker.NeverType!;
            Type silentNever = primitiveChecker.SilentNeverType!;
            Type implicitNever = primitiveChecker.ImplicitNeverType!;
            Type unreachableNever = primitiveChecker.UnreachableNeverType!;
            Type nonPrimitive = primitiveChecker.NonPrimitiveType!;
            Type uniqueLiteral = primitiveChecker.UniqueLiteralType!;
            Type emptyString = primitiveChecker.EmptyStringType!;
            Type zero = primitiveChecker.ZeroType!;
            Type zeroBigInt = primitiveChecker.ZeroBigIntType!;

            Emit(prefix + "count", primitiveChecker.TypeCount);
            Emit(prefix + "any.id", (uint)any.Id());
            Emit(prefix + "any.name", any.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "any.flags", (uint)any.Flags());
            Emit(prefix + "auto.objectFlags", (uint)auto.ObjectFlags());
            Emit(prefix + "wildcardDistinct", !ReferenceEquals(wildcard, any));
            Emit(prefix + "blockedDistinct", !ReferenceEquals(blocked, any));
            Emit(prefix + "error.name", error.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "unresolved.name", unresolved.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "nonInferrableAny.objectFlags", (uint)nonInferrableAny.ObjectFlags());
            Emit(prefix + "intrinsicMarker.name", intrinsicMarker.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "unknown.name", unknown.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "undefined.name", undefined.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "undefinedWidening.same", ReferenceEquals(undefinedWidening, undefined));
            Emit(prefix + "undefinedWidening.objectFlags", (uint)undefinedWidening.ObjectFlags());
            Emit(prefix + "missingDistinct", !ReferenceEquals(missing, undefined));
            Emit(prefix + "optionalDistinct", !ReferenceEquals(optional, undefined) && !ReferenceEquals(optional, missing));
            Emit(prefix + "undefinedOrMissing.isMissing", ReferenceEquals(undefinedOrMissing, missing));
            Emit(prefix + "undefinedOrMissing.isUndefined", ReferenceEquals(undefinedOrMissing, undefined));
            Emit(prefix + "null.name", nullType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "nullWidening.same", ReferenceEquals(nullWidening, nullType));
            Emit(prefix + "nullWidening.objectFlags", (uint)nullWidening.ObjectFlags());
            Emit(prefix + "string.name", stringType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "number.name", numberType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "bigint.name", bigIntType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "regularFalse.regularSelf", ReferenceEquals(regularFalse.AsLiteralType().RegularType(), regularFalse));
            Emit(prefix + "regularFalse.freshIdentity", ReferenceEquals(regularFalse.AsLiteralType().FreshType(), falseType));
            Emit(prefix + "false.regularIdentity", ReferenceEquals(falseType.AsLiteralType().RegularType(), regularFalse));
            Emit(prefix + "false.freshSelf", ReferenceEquals(falseType.AsLiteralType().FreshType(), falseType));
            Emit(prefix + "regularTrue.regularSelf", ReferenceEquals(regularTrue.AsLiteralType().RegularType(), regularTrue));
            Emit(prefix + "regularTrue.freshIdentity", ReferenceEquals(regularTrue.AsLiteralType().FreshType(), trueType));
            Emit(prefix + "true.regularIdentity", ReferenceEquals(trueType.AsLiteralType().RegularType(), regularTrue));
            Emit(prefix + "true.freshSelf", ReferenceEquals(trueType.AsLiteralType().FreshType(), trueType));
            Emit(prefix + "boolean.flags", (uint)booleanType.Flags());
            Emit(prefix + "boolean.objectFlags", (uint)booleanType.ObjectFlags());
            Type[] booleanTypes = booleanType.Types()!;
            Emit(prefix + "boolean.typeCount", booleanTypes.Length);
            Emit(prefix + "boolean.firstFalse", ReferenceEquals(booleanTypes[0], regularFalse));
            Emit(prefix + "boolean.secondTrue", ReferenceEquals(booleanTypes[1], regularTrue));
            Emit(prefix + "esSymbol.name", esSymbol.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "void.name", voidType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "never.name", neverType.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "silentNever.objectFlags", (uint)silentNever.ObjectFlags());
            Emit(prefix + "neverVariantsDistinct",
                !ReferenceEquals(neverType, silentNever) &&
                !ReferenceEquals(neverType, implicitNever) &&
                !ReferenceEquals(neverType, unreachableNever) &&
                !ReferenceEquals(silentNever, implicitNever) &&
                !ReferenceEquals(implicitNever, unreachableNever));
            Emit(prefix + "nonPrimitive.name", nonPrimitive.AsIntrinsicType().IntrinsicName());
            Emit(prefix + "nonPrimitive.flags", (uint)nonPrimitive.Flags());
            Emit(prefix + "uniqueLiteral.flags", (uint)uniqueLiteral.Flags());
            Emit(prefix + "uniqueLiteral.distinct", !ReferenceEquals(uniqueLiteral, neverType));
            Emit(prefix + "emptyString.identity", ReferenceEquals(emptyString, primitiveChecker.StringLiteralTypes![""]));
            Emit(prefix + "emptyString.value", emptyString.AsLiteralType().Value() is "");
            Emit(prefix + "zero.identity", ReferenceEquals(zero, primitiveChecker.NumberLiteralTypes![new Number(0)]));
            Emit(prefix + "zeroBigInt.identity", ReferenceEquals(zeroBigInt, primitiveChecker.BigIntLiteralTypes![default]));
            Emit(prefix + "stringCacheSize", primitiveChecker.StringLiteralTypes!.Count);
            Emit(prefix + "numberCacheSize", primitiveChecker.NumberLiteralTypes!.Count);
            Emit(prefix + "bigintCacheSize", primitiveChecker.BigIntLiteralTypes!.Count);
        }

        EmitPrimitiveInitialization("primitive.strict.", true, true);
        EmitPrimitiveInitialization("primitive.loose.", false, false);

        var literals = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        literals.InitializePrimitiveTypes();

        Type s1 = literals.GetStringLiteralType("a\"b");
        Type s2 = literals.GetStringLiteralType("a\"b");
        Type s3 = literals.GetStringLiteralType("ab");
        Emit("intern.string.identity", ReferenceEquals(s1, s2));
        Emit("intern.string.distinct", !ReferenceEquals(s1, s3));
        Emit("intern.string.cacheSize", literals.StringLiteralTypes!.Count);
        Emit("intern.string.flags", (uint)s1.Flags());
        Emit("intern.string.value", Checker.GetStringLiteralValue(s1));
        Emit("intern.string.regularSelf", ReferenceEquals(s1.AsLiteralType().RegularType(), s1));
        Emit("intern.string.freshNil", s1.AsLiteralType().FreshType() is null);

        Symbol literalSymbol = Symbol.NewSymbol();
        s1.SymbolValue = literalSymbol;
        Type freshString = literals.GetFreshTypeOfLiteralType(s1);
        Type freshStringAgain = literals.GetFreshTypeOfLiteralType(s1);
        Emit("fresh.string.identity", ReferenceEquals(freshString, freshStringAgain));
        Emit("fresh.string.distinctFromRegular", !ReferenceEquals(freshString, s1));
        Emit("fresh.string.symbolIdentity", ReferenceEquals(freshString.Symbol(), literalSymbol));
        Emit("fresh.string.flags", (uint)freshString.Flags());
        Emit("fresh.string.regularIdentity", ReferenceEquals(freshString.AsLiteralType().RegularType(), s1));
        Emit("fresh.string.freshSelf", ReferenceEquals(freshString.AsLiteralType().FreshType(), freshString));
        Emit("fresh.string.regularFreshBacklink", ReferenceEquals(s1.AsLiteralType().FreshType(), freshString));
        Emit("fresh.string.onFreshIdentity", ReferenceEquals(literals.GetFreshTypeOfLiteralType(freshString), freshString));
        Emit("fresh.string.nonFreshableIdentity", ReferenceEquals(literals.GetFreshTypeOfLiteralType(literals.AnyType!), literals.AnyType));
        Emit("fresh.string.guardRegular", Checker.IsFreshLiteralType(s1));
        Emit("fresh.string.guardFresh", Checker.IsFreshLiteralType(freshString));
        Emit("fresh.string.guardPrimitive", Checker.IsFreshLiteralType(literals.StringType!));
        Emit("regular.string.identity", ReferenceEquals(literals.GetRegularTypeOfLiteralType(freshString), s1));
        Emit("regular.string.regularIdentity", ReferenceEquals(literals.GetRegularTypeOfLiteralType(s1), s1));
        Emit("regular.string.nonFreshableIdentity", ReferenceEquals(literals.GetRegularTypeOfLiteralType(literals.AnyType!), literals.AnyType));
        Emit("widen.string.fresh", ReferenceEquals(literals.GetWidenedLiteralType(freshString), literals.StringType));
        Emit("widen.string.regular", ReferenceEquals(literals.GetWidenedLiteralType(s1), s1));
        Emit("widen.string.primitive", ReferenceEquals(literals.GetWidenedLiteralType(literals.AnyType!), literals.AnyType));

        Type zeroAgain = literals.GetNumberLiteralType(new Number(0));
        double negativeZeroBits = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000UL));
        Type negativeZero = literals.GetNumberLiteralType(new Number(negativeZeroBits));
        Type one = literals.GetNumberLiteralType(new Number(1.5));
        Type oneAgain = literals.GetNumberLiteralType(new Number(1.5));
        Emit("intern.number.zeroIdentity", ReferenceEquals(zeroAgain, literals.ZeroType));
        Emit("intern.number.negativeZeroIdentity", ReferenceEquals(negativeZero, literals.ZeroType));
        Emit("intern.number.identity", ReferenceEquals(one, oneAgain));
        Emit("intern.number.distinct", !ReferenceEquals(one, literals.ZeroType));
        Emit("intern.number.cacheSize", literals.NumberLiteralTypes!.Count);
        Emit("intern.number.flags", (uint)one.Flags());
        Emit("intern.number.value", Checker.GetNumberLiteralValue(one).Equals(new Number(1.5)));
        Type nan1 = literals.GetNumberLiteralType(Number.NaN());
        Type nan2 = literals.GetNumberLiteralType(Number.NaN());
        Emit("intern.nan.identity", ReferenceEquals(nan1, nan2));
        Emit("intern.nan.distinct", !ReferenceEquals(nan1, literals.ZeroType));
        Emit("intern.nan.cacheSizeUnchanged", literals.NumberLiteralTypes!.Count);
        Emit("intern.nan.isNaN", Checker.GetNumberLiteralValue(nan1).IsNaN());
        Emit("intern.nan.regularSelf", ReferenceEquals(nan1.AsLiteralType().RegularType(), nan1));
        Type freshOne = literals.GetFreshTypeOfLiteralType(one);
        Emit("widen.number.fresh", ReferenceEquals(literals.GetWidenedLiteralType(freshOne), literals.NumberType));
        Type freshNan = literals.GetFreshTypeOfLiteralType(nan1);
        Emit("widen.nan.fresh", ReferenceEquals(literals.GetWidenedLiteralType(freshNan), literals.NumberType));

        var canonicalBigInt = new PseudoBigInt(true, "16");
        Type parsedBigInt = literals.ParseBigIntLiteralType("-0x10");
        Type directBigInt = literals.GetBigIntLiteralType(canonicalBigInt);
        Emit("intern.bigint.parseIdentity", ReferenceEquals(parsedBigInt, directBigInt));
        Emit("intern.bigint.zeroIdentity", ReferenceEquals(literals.GetBigIntLiteralType(default), literals.ZeroBigIntType));
        Emit("intern.bigint.cacheSize", literals.BigIntLiteralTypes!.Count);
        Emit("intern.bigint.value", Checker.GetBigIntLiteralValue(parsedBigInt).Equals(canonicalBigInt));
        Type freshBigInt = literals.GetFreshTypeOfLiteralType(parsedBigInt);
        Emit("widen.bigint.fresh", ReferenceEquals(literals.GetWidenedLiteralType(freshBigInt), literals.BigIntType));

        Type plainE = literals.GetStringLiteralType("E");
        Type plainFive = literals.GetNumberLiteralType(new Number(5));
        Symbol enumSymbol1 = Symbol.NewSymbol();
        Symbol enumSymbol2 = Symbol.NewSymbol();
        Symbol memberSymbol1 = Symbol.NewSymbol();
        Symbol memberSymbol2 = Symbol.NewSymbol();
        Type enumString1 = literals.GetEnumLiteralType("E", enumSymbol1, memberSymbol1);
        Type enumString2 = literals.GetEnumLiteralType("E", enumSymbol1, memberSymbol2);
        Type enumStringOther = literals.GetEnumLiteralType("E", enumSymbol2, memberSymbol2);
        Emit("intern.enumString.identity", ReferenceEquals(enumString1, enumString2));
        Emit("intern.enumString.otherEnumDistinct", !ReferenceEquals(enumString1, enumStringOther));
        Emit("intern.enumString.flags", (uint)enumString1.Flags());
        Emit("intern.enumString.firstSymbol", ReferenceEquals(enumString1.Symbol(), memberSymbol1));
        Emit("intern.enumString.cachedFirstSymbol", ReferenceEquals(enumString2.Symbol(), memberSymbol1));
        Emit("intern.enumString.matchingPlain", ReferenceEquals(literals.GetMatchingNonEnumLiteral(enumString1), plainE));
        Type missingEnumString = literals.GetEnumLiteralType("missing", enumSymbol1, memberSymbol1);
        Emit("intern.enumString.missingPlainNil", literals.GetMatchingNonEnumLiteral(missingEnumString) is null);
        Type enumNumber1 = literals.GetEnumLiteralType(new Number(5), enumSymbol1, memberSymbol1);
        Type enumNumber2 = literals.GetEnumLiteralType(new Number(5), enumSymbol1, memberSymbol2);
        Emit("intern.enumNumber.identity", ReferenceEquals(enumNumber1, enumNumber2));
        Emit("intern.enumNumber.flags", (uint)enumNumber1.Flags());
        Emit("intern.enumNumber.matchingPlain", ReferenceEquals(literals.GetMatchingNonEnumLiteral(enumNumber1), plainFive));
        Type enumNan1 = literals.GetEnumLiteralType(Number.NaN(), enumSymbol1, memberSymbol1);
        Type enumNan2 = literals.GetEnumLiteralType(Number.NaN(), enumSymbol1, memberSymbol2);
        Type enumNanOther = literals.GetEnumLiteralType(Number.NaN(), enumSymbol2, memberSymbol2);
        Emit("intern.enumNaN.identity", ReferenceEquals(enumNan1, enumNan2));
        Emit("intern.enumNaN.otherEnumDistinct", !ReferenceEquals(enumNan1, enumNanOther));
        Emit("intern.enumNaN.matchingPlainNil", literals.GetMatchingNonEnumLiteral(enumNan1) is null);
        Emit("intern.enumNaN.naNCacheSize", literals.EnumNaNLiteralTypes!.Count);
        Emit("intern.enum.normalCacheSize", literals.EnumLiteralTypes!.Count);
        Emit("intern.enum.invalidPanic", DidPanic(() => _ = literals.GetEnumLiteralType(true, enumSymbol1, memberSymbol1)));
        Emit("intern.enum.noSymbolMatchingNil", literals.GetMatchingNonEnumLiteral(s1) is null);
        Emit("value.stringInvalidPanic", DidPanic(() => _ = Checker.GetStringLiteralValue(one)));
        Emit("value.numberInvalidPanic", DidPanic(() => _ = Checker.GetNumberLiteralValue(s1)));
        Emit("value.bigintInvalidPanic", DidPanic(() => _ = Checker.GetBigIntLiteralValue(s1)));
        Emit("value.booleanInvalidPanic", DidPanic(() => _ = Checker.GetBooleanLiteralValue(s1)));

        Type unitUnion = literals.NewUnionType(ObjectFlags.None, [s1, one]);
        Type primitiveUnion = literals.NewUnionType(ObjectFlags.None, [literals.StringType!, one]);
        Type enumUnion = literals.NewUnionType(ObjectFlags.None, [literals.StringType!]);
        enumUnion.FlagsValue |= TypeFlags.EnumLiteral;
        Emit("literalType.boolean", Checker.IsLiteralType(literals.BooleanType!));
        Emit("literalType.stringLiteral", Checker.IsLiteralType(s1));
        Emit("literalType.primitive", Checker.IsLiteralType(literals.StringType!));
        Emit("literalType.unitUnion", Checker.IsLiteralType(unitUnion));
        Emit("literalType.primitiveUnion", Checker.IsLiteralType(primitiveUnion));
        Emit("literalType.enumFlaggedUnion", Checker.IsLiteralType(enumUnion));
        Emit("unit.stringLiteral", Checker.IsUnitType(s1));
        Emit("unit.stringPrimitive", Checker.IsUnitType(literals.StringType!));
        Emit("neither.literal", Checker.IsNeitherUnitTypeNorNever(s1));
        Emit("neither.never", Checker.IsNeitherUnitTypeNorNever(literals.NeverType!));
        Emit("neither.primitive", Checker.IsNeitherUnitTypeNorNever(literals.StringType!));
        Type unitIntersection = literals.NewIntersectionType(ObjectFlags.None, [literals.StringType!, s1]);
        Emit("extract.intersectionUnit", ReferenceEquals(literals.ExtractUnitType(unitIntersection), s1));
        Type primitiveIntersection = literals.NewIntersectionType(ObjectFlags.None, [literals.StringType!, literals.NumberType!]);
        Emit("extract.primitiveIntersectionSelf", ReferenceEquals(literals.ExtractUnitType(primitiveIntersection), primitiveIntersection));

        Type templateType = literals.NewIntrinsicType(TypeFlags.TemplateLiteral, "template");
        Type stringMappingType = literals.NewIntrinsicType(TypeFlags.StringMapping, "mapping");
        Type enumType = literals.NewIntrinsicType(TypeFlags.Enum | TypeFlags.NumberLiteral, "enum");
        Type enumNumberLiteralLike = literals.NewIntrinsicType(TypeFlags.EnumLiteral | TypeFlags.NumberLiteral, "enumLiteral");
        Emit("base.string", ReferenceEquals(literals.GetBaseTypeOfLiteralType(s1), literals.StringType));
        Emit("base.number", ReferenceEquals(literals.GetBaseTypeOfLiteralType(one), literals.NumberType));
        Emit("base.bigint", ReferenceEquals(literals.GetBaseTypeOfLiteralType(parsedBigInt), literals.BigIntType));
        Emit("base.boolean", ReferenceEquals(literals.GetBaseTypeOfLiteralType(literals.FalseType!), literals.BooleanType));
        Emit("base.template", ReferenceEquals(literals.GetBaseTypeOfLiteralType(templateType), literals.StringType));
        Emit("base.stringMapping", ReferenceEquals(literals.GetBaseTypeOfLiteralType(stringMappingType), literals.StringType));
        Emit("base.unchanged", ReferenceEquals(literals.GetBaseTypeOfLiteralType(literals.AnyType!), literals.AnyType));
        Emit("compare.string", ReferenceEquals(literals.GetBaseTypeOfLiteralTypeForComparison(s1), literals.StringType));
        Emit("compare.enumNumber", ReferenceEquals(literals.GetBaseTypeOfLiteralTypeForComparison(enumType), literals.NumberType));
        Emit("compare.enumNumberLiteral", ReferenceEquals(literals.GetBaseTypeOfLiteralTypeForComparison(enumNumberLiteralLike), literals.NumberType));
        Emit("compare.bigint", ReferenceEquals(literals.GetBaseTypeOfLiteralTypeForComparison(parsedBigInt), literals.BigIntType));
        Emit("compare.boolean", ReferenceEquals(literals.GetBaseTypeOfLiteralTypeForComparison(literals.FalseType!), literals.BooleanType));

        Type uniqueSymbol = literals.NewUniqueESSymbolType(Symbol.NewSymbol(), "unique");
        Type wideUnique = literals.GetWidenedUniqueESSymbolType(uniqueSymbol);
        Emit("widen.uniqueSymbol", ReferenceEquals(wideUnique, literals.ESSymbolType));
        Emit("widen.uniqueSymbol.nonUniqueUnchanged", ReferenceEquals(literals.GetWidenedUniqueESSymbolType(s1), s1));
        Type freshBooleanFalse = literals.GetFreshTypeOfLiteralType(literals.RegularFalseType!);
        Type freshBooleanTrue = literals.GetFreshTypeOfLiteralType(literals.RegularTrueType!);
        Emit("widen.boolean.false", ReferenceEquals(literals.GetWidenedLiteralType(freshBooleanFalse), literals.BooleanType));
        Emit("widen.boolean.true", ReferenceEquals(literals.GetWidenedLiteralType(freshBooleanTrue), literals.BooleanType));
        Emit("widen.boolean.regularFalseUnchanged", ReferenceEquals(literals.GetWidenedLiteralType(literals.RegularFalseType!), literals.RegularFalseType));
        Emit("widen.boolean.regularTrueUnchanged", ReferenceEquals(literals.GetWidenedLiteralType(literals.RegularTrueType!), literals.RegularTrueType));
        Emit("regular.boolean.false", ReferenceEquals(literals.GetRegularTypeOfLiteralType(literals.FalseType!), literals.RegularFalseType));
        Emit("regular.boolean.true", ReferenceEquals(literals.GetRegularTypeOfLiteralType(literals.TrueType!), literals.RegularTrueType));

        literals = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        literals.InitializePrimitiveTypes();
        Emit("union.init.cacheSize", literals.UnionTypes().Count());
        Emit("union.boolean.cacheIdentity", ReferenceEquals(
            literals.GetUnionType([literals.RegularFalseType!, literals.RegularTrueType!]),
            literals.BooleanType));
        Emit("union.boolean.reversedIdentity", ReferenceEquals(
            literals.GetUnionType([literals.RegularTrueType!, literals.RegularFalseType!]),
            literals.BooleanType));
        Emit("union.empty.nilNever", ReferenceEquals(literals.GetUnionType(null), literals.NeverType));
        Emit("union.empty.sliceNever", ReferenceEquals(literals.GetUnionType([]), literals.NeverType));
        Emit("union.single.identity", ReferenceEquals(literals.GetUnionType([literals.StringType!]), literals.StringType));
        Emit("union.never.only", ReferenceEquals(literals.GetUnionType([literals.NeverType!]), literals.NeverType));
        Emit("union.never.removed", ReferenceEquals(literals.GetUnionType([literals.StringType!, literals.NeverType!]), literals.StringType));

        Type unionSA = literals.GetStringLiteralType("a");
        Type unionSB = literals.GetStringLiteralType("b");
        Type unionN10 = literals.GetNumberLiteralType(new Number(10));
        Type unionN2 = literals.GetNumberLiteralType(new Number(2));
        Type unionBigTen = literals.GetBigIntLiteralType(new PseudoBigInt(false, "10"));
        Type unionBigNegTwo = literals.GetBigIntLiteralType(new PseudoBigInt(true, "2"));
        Type[] combinedInput =
        [
            unionSB, unionN10, unionSA, unionN2, unionBigTen, unionBigNegTwo,
            literals.RegularFalseType!, literals.RegularTrueType!,
        ];
        Type combinedUnion = literals.GetUnionType(combinedInput);
        Type[] combinedTypes = combinedUnion.Types()!;
        Emit("union.combined.count", combinedTypes.Length);
        Emit("union.combined.flags", (uint)combinedUnion.Flags());
        Emit("union.combined.objectFlags", (uint)combinedUnion.ObjectFlags());
        for (int index = 0; index < combinedTypes.Length; index++)
        {
            Emit($"union.combined.{index}.id", (uint)combinedTypes[index].Id().Value);
            Emit($"union.combined.{index}.flags", (uint)combinedTypes[index].Flags());
        }

        combinedInput[0] = literals.NeverType!;
        Emit("union.combined.ownsArray", ReferenceEquals(combinedUnion.Types()![0], unionSA));
        Type[] combinedReversed =
        [
            literals.RegularTrueType!, literals.RegularFalseType!, unionBigNegTwo, unionBigTen,
            unionN2, unionN10, unionSA, unionSB,
        ];
        Emit("union.combined.reversedIdentity", ReferenceEquals(literals.GetUnionType(combinedReversed), combinedUnion));
        Emit("union.combined.duplicateIdentity", ReferenceEquals(
            literals.GetUnionType(
            [
                unionSA, unionN2, unionSA, literals.RegularFalseType!, unionBigTen,
                unionBigNegTwo, unionSB, unionN10, unionN2,
            ]),
            combinedUnion));
        Emit("union.duplicate.single", ReferenceEquals(literals.GetUnionType([unionSA, unionSA]), unionSA));

        Type innerUnion = literals.GetUnionType([unionSA, unionN2]);
        Type flattenedUnion = literals.GetUnionType([innerUnion, unionBigTen, literals.RegularFalseType!]);
        Type flattenedDirect = literals.GetUnionType([unionSA, unionN2, unionBigTen, literals.RegularFalseType!]);
        Emit("union.flatten.identity", ReferenceEquals(flattenedUnion, flattenedDirect));
        Emit("union.flatten.count", flattenedUnion.Types()!.Length);

        Emit("union.redundant.stringFirst", ReferenceEquals(literals.GetUnionType([literals.StringType!, unionSA]), literals.StringType));
        Emit("union.redundant.stringLast", ReferenceEquals(literals.GetUnionType([unionSA, literals.StringType!]), literals.StringType));
        Emit("union.redundant.number", ReferenceEquals(literals.GetUnionType([literals.NumberType!, unionN10]), literals.NumberType));
        Emit("union.redundant.bigint", ReferenceEquals(literals.GetUnionType([literals.BigIntType!, unionBigTen]), literals.BigIntType));
        Type uniqueForUnion = literals.NewUniqueESSymbolType(Symbol.NewSymbol(), "u");
        Emit("union.redundant.uniqueSymbol", ReferenceEquals(literals.GetUnionType([literals.ESSymbolType!, uniqueForUnion]), literals.ESSymbolType));
        Type freshUnionSA = literals.GetFreshTypeOfLiteralType(unionSA);
        Emit("union.redundant.freshRegular", ReferenceEquals(literals.GetUnionType([unionSA, freshUnionSA]), unionSA));
        Emit("union.redundant.freshFirst", ReferenceEquals(literals.GetUnionType([freshUnionSA, unionSA]), unionSA));
        Emit("union.redundant.booleanFresh", ReferenceEquals(
            literals.GetUnionType([literals.RegularFalseType!, literals.FalseType!]),
            literals.RegularFalseType));

        Type withoutMissing = literals.GetUnionType([literals.UndefinedType!, literals.StringType!]);
        Type withMissing = literals.GetUnionType([literals.MissingType!, literals.UndefinedType!, literals.StringType!]);
        Emit("union.missing.identity", ReferenceEquals(withMissing, withoutMissing));
        Emit("union.missing.count", withMissing.Types()!.Length);
        Emit("union.missing.firstUndefined", ReferenceEquals(withMissing.Types()![0], literals.UndefinedType));

        Emit("union.absorb.any", ReferenceEquals(literals.GetUnionType([literals.StringType!, literals.AnyType!]), literals.AnyType));
        Emit("union.absorb.unknown", ReferenceEquals(literals.GetUnionType([literals.UnknownType!, literals.NumberType!]), literals.UnknownType));
        Emit("union.absorb.autoAny", ReferenceEquals(literals.GetUnionType([literals.StringType!, literals.AutoType!]), literals.AnyType));
        Emit("union.absorb.wildcard", ReferenceEquals(literals.GetUnionType([literals.StringType!, literals.WildcardType!]), literals.WildcardType));
        Emit("union.absorb.error", ReferenceEquals(literals.GetUnionType([literals.ErrorType!, literals.StringType!]), literals.ErrorType));

        Type noReduction = literals.GetUnionTypeEx(
            [literals.AnyType!, literals.StringType!],
            UnionReduction.None,
            null,
            null);
        Emit("union.noReduction.anyKept", noReduction.Types()!.Length == 2);
        Emit("union.noReduction.firstAny", ReferenceEquals(noReduction.Types()![0], literals.AnyType));
        Emit("union.noReduction.neverStillDropped", ReferenceEquals(
            literals.GetUnionTypeEx([literals.StringType!, literals.NeverType!], UnionReduction.None, null, null),
            literals.StringType));

        Type stringNumberUnion = literals.GetUnionType([literals.StringType!, literals.NumberType!]);
        Emit("union.stringNumber.flags", (uint)stringNumberUnion.Flags());
        Emit("union.stringNumber.objectFlags", (uint)stringNumberUnion.ObjectFlags());
        Emit("union.stringNumber.count", stringNumberUnion.Types()!.Length);
        Type undefinedStringUnion = literals.GetUnionType([literals.UndefinedType!, literals.StringType!]);
        Emit("union.undefString.objectFlags", (uint)undefinedStringUnion.ObjectFlags());
        Emit("union.undefString.flags", (uint)undefinedStringUnion.Flags());
        Type voidUndefinedUnion = literals.GetUnionType([literals.VoidType!, literals.UndefinedType!]);
        Emit("union.voidUndefined.objectFlags", (uint)voidUndefinedUnion.ObjectFlags());
        Emit("union.voidUndefined.count", voidUndefinedUnion.Types()!.Length);
        Type stringNumberIntersection = literals.NewIntersectionType(
            ObjectFlags.None,
            [literals.StringType!, literals.NumberType!]);
        Type withIntersectionUnion = literals.GetUnionType([literals.StringType!, stringNumberIntersection]);
        Emit("union.intersection.objectFlags", (uint)withIntersectionUnion.ObjectFlags());
        Emit("union.intersection.count", withIntersectionUnion.Types()!.Length);

        Type unionWithBoolean = literals.GetUnionType([stringNumberUnion, literals.BooleanType!]);
        Type unionWithBooleanAgain = literals.GetUnionType([literals.BooleanType!, stringNumberUnion]);
        Emit("union.ofUnion.identity", ReferenceEquals(unionWithBoolean, unionWithBooleanAgain));
        Emit("union.ofUnion.cacheSize", literals.UnionOfUnionTypeCount());
        int afterFirstUnionCacheSize = literals.UnionTypes().Count();
        _ = literals.GetUnionType([stringNumberUnion, literals.BooleanType!]);
        Emit("union.cache.repeatStable", literals.UnionTypes().Count() == afterFirstUnionCacheSize);

        var zeroKey = default(CacheHashKey);
        CacheHashKey listKey1 = Checker.GetTypeListKey([unionSA, unionN2]);
        CacheHashKey listKey2 = Checker.GetTypeListKey([unionSA, unionN2]);
        CacheHashKey listKeyOtherOrder = Checker.GetTypeListKey([unionN2, unionSA]);
        CacheHashKey emptyKey = Checker.GetTypeListKey([]);
        CacheHashKey nilKey = Checker.GetTypeListKey(null);
        Emit("key.zero", zeroKey.IsZero());
        Emit("key.emptyNotZero", emptyKey.IsZero());
        Emit("key.nilEmptySame", nilKey == emptyKey);
        Emit("key.listSame", listKey1 == listKey2);
        Emit("key.listOrderDiffers", listKey1 != listKeyOtherOrder);
        Emit("key.unionNilOriginDiffers",
            Checker.GetUnionKey([unionSA, unionN2], null, null) !=
            Checker.GetUnionKey([unionSA, unionN2], stringNumberUnion, null));
        Symbol aliasSymbol = Symbol.NewSymbol();
        Type[] unionAliasArgs = [unionSA];
        var alias1 = new TypeAlias(aliasSymbol, unionAliasArgs);
        var alias2 = new TypeAlias(aliasSymbol, [unionSA]);
        var aliasOther = new TypeAlias(aliasSymbol, [unionN2]);
        Emit("key.aliasSame", Checker.GetAliasKey(alias1) == Checker.GetAliasKey(alias2));
        Emit("key.aliasArgsDiffer", Checker.GetAliasKey(alias1) != Checker.GetAliasKey(aliasOther));
        Emit("key.aliasNilDiffers", Checker.GetAliasKey(null) != Checker.GetAliasKey(alias1));
        Emit("key.unionAliasSame",
            Checker.GetUnionKey([unionSA, unionN2], null, alias1) ==
            Checker.GetUnionKey([unionSA, unionN2], null, alias2));

        Emit("compare.stringVsNumber", Sign(literals.CompareTypes(unionSA, unionN2)));
        Emit("compare.stringValue", Sign(literals.CompareTypes(unionSA, unionSB)));
        Emit("compare.stringValueReverse", Sign(literals.CompareTypes(unionSB, unionSA)));
        Emit("compare.numberValue", Sign(literals.CompareTypes(unionN2, unionN10)));
        Emit("compare.numberValueReverse", Sign(literals.CompareTypes(unionN10, unionN2)));
        Emit("compare.bigintValue", Sign(literals.CompareTypes(unionBigNegTwo, unionBigTen)));
        Emit("compare.booleanValue", Sign(literals.CompareTypes(literals.RegularFalseType!, literals.RegularTrueType!)));
        Emit("compare.booleanReverse", Sign(literals.CompareTypes(literals.RegularTrueType!, literals.RegularFalseType!)));
        Emit("compare.identity", Sign(literals.CompareTypes(unionSA, unionSA)));
        Emit("compare.nullBeforeString", Sign(literals.CompareTypes(null, unionSA)));

        var looseChecker = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        looseChecker.InitializePrimitiveTypes();
        Emit("union.loose.nullString", ReferenceEquals(looseChecker.GetUnionType([looseChecker.NullType!, looseChecker.StringType!]), looseChecker.StringType));
        Emit("union.loose.undefinedString", ReferenceEquals(looseChecker.GetUnionType([looseChecker.UndefinedType!, looseChecker.StringType!]), looseChecker.StringType));
        Emit("union.loose.wideningPair", ReferenceEquals(looseChecker.GetUnionType([looseChecker.UndefinedWideningType!, looseChecker.NullWideningType!]), looseChecker.NullWideningType));
        Emit("union.loose.nonWideningUndefined", ReferenceEquals(looseChecker.GetUnionType([looseChecker.UndefinedType!, looseChecker.MissingType!]), looseChecker.UndefinedType));
        Emit("union.loose.wideningUndefinedWithMissing", ReferenceEquals(looseChecker.GetUnionType([looseChecker.UndefinedWideningType!, looseChecker.MissingType!]), looseChecker.UndefinedType));
        Emit("union.loose.nullUndefined", ReferenceEquals(looseChecker.GetUnionType([looseChecker.NullType!, looseChecker.UndefinedType!]), looseChecker.NullType));
        Emit("union.loose.wideningNullUndefined", ReferenceEquals(looseChecker.GetUnionType([looseChecker.NullWideningType!, looseChecker.UndefinedWideningType!]), looseChecker.NullWideningType));

        var intersections = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        intersections.InitializePrimitiveTypes();
        Emit("inter.init.cacheSize", intersections.IntersectionTypeCount());
        Emit("inter.empty.nilUnknown", ReferenceEquals(intersections.GetIntersectionType(null), intersections.UnknownType));
        Emit("inter.empty.sliceUnknown", ReferenceEquals(intersections.GetIntersectionType([]), intersections.UnknownType));

        Type interSA = intersections.GetStringLiteralType("a");
        Type interSB = intersections.GetStringLiteralType("b");
        Type interN2 = intersections.GetNumberLiteralType(new Number(2));

        Emit("inter.single.identity", ReferenceEquals(intersections.GetIntersectionType([interSA]), interSA));
        Emit("inter.single.cacheSize", intersections.IntersectionTypeCount());
        Emit("inter.never", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.NeverType!]), intersections.NeverType));
        Emit("inter.silentNever", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.SilentNeverType!]), intersections.SilentNeverType));
        Emit("inter.duplicate.single", ReferenceEquals(intersections.GetIntersectionType([interSA, interSA]), interSA));

        Type interUS = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, null);
        Type interSU = intersections.GetIntersectionTypeEx([interSA, intersections.StringType!], IntersectionFlags.NoSupertypeReduction, null);
        Emit("inter.two.cacheIdentity", ReferenceEquals(intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, null), interUS));
        Emit("inter.two.reversedDistinct", !ReferenceEquals(interUS, interSU));
        Emit("inter.two.firstOrder", ReferenceEquals(interUS.Types()![0], intersections.StringType) && ReferenceEquals(interUS.Types()![1], interSA));
        Emit("inter.two.reverseOrder", ReferenceEquals(interSU.Types()![0], interSA) && ReferenceEquals(interSU.Types()![1], intersections.StringType));
        Emit("inter.two.flags", (uint)interUS.Flags());
        Emit("inter.two.objectFlags", (uint)interUS.ObjectFlags());
        Emit("inter.two.cacheSize", intersections.IntersectionTypeCount());

        Type interInner = interUS;
        Type interFlattened = intersections.GetIntersectionTypeEx([interInner, intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, null);
        Type interFlatDirect = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, null);
        Emit("inter.flatten.identity", ReferenceEquals(interFlattened, interFlatDirect));
        Emit("inter.flatten.count", interFlattened.Types()!.Length);
        Emit("inter.flatten.order",
            ReferenceEquals(interFlattened.Types()![0], intersections.StringType) &&
            ReferenceEquals(interFlattened.Types()![1], interSA));

        Emit("inter.disjoint.stringNumber", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.NumberType!]), intersections.NeverType));
        Emit("inter.disjoint.stringBigInt", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.BigIntType!]), intersections.NeverType));
        Emit("inter.disjoint.stringLiteralNumber", ReferenceEquals(intersections.GetIntersectionType([interSA, intersections.NumberType!]), intersections.NeverType));
        Emit("inter.disjoint.stringSymbol", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.ESSymbolType!]), intersections.NeverType));
        Emit("inter.disjoint.voidString", ReferenceEquals(intersections.GetIntersectionType([intersections.VoidType!, intersections.StringType!]), intersections.NeverType));
        Emit("inter.disjoint.nonPrimitiveString", ReferenceEquals(intersections.GetIntersectionType([intersections.NonPrimitiveType!, intersections.StringType!]), intersections.NeverType));
        Emit("inter.disjoint.nullString", ReferenceEquals(intersections.GetIntersectionType([intersections.NullType!, intersections.StringType!]), intersections.NeverType));
        Emit("inter.undefinedString.never", ReferenceEquals(
            intersections.GetIntersectionType([intersections.UndefinedType!, intersections.StringType!]),
            intersections.NeverType));
        Emit("inter.undefinedNull.never", ReferenceEquals(
            intersections.GetIntersectionType([intersections.UndefinedType!, intersections.NullType!]),
            intersections.NeverType));

        Emit("inter.absorb.any", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, intersections.AnyType!]), intersections.AnyType));
        Emit("inter.unknown.reduced", ReferenceEquals(
            intersections.GetIntersectionType([intersections.UnknownType!, intersections.StringType!]),
            intersections.StringType));
        Emit("inter.unknown.duplicate", ReferenceEquals(intersections.GetIntersectionType([intersections.UnknownType!, intersections.UnknownType!]), intersections.UnknownType));
        Emit("inter.absorb.wildcard", ReferenceEquals(intersections.GetIntersectionType([intersections.WildcardType!, intersections.StringType!]), intersections.WildcardType));
        Emit("inter.absorb.error", ReferenceEquals(intersections.GetIntersectionType([intersections.ErrorType!, intersections.StringType!]), intersections.ErrorType));

        Type interUnique = intersections.NewUniqueESSymbolType(Symbol.NewSymbol(), "u");
        Emit("inter.supertype.stringLiteral", ReferenceEquals(intersections.GetIntersectionType([intersections.StringType!, interSA]), interSA));
        Emit("inter.supertype.stringLiteralReverse", ReferenceEquals(intersections.GetIntersectionType([interSA, intersections.StringType!]), interSA));
        Emit("inter.supertype.numberLiteral", ReferenceEquals(intersections.GetIntersectionType([intersections.NumberType!, interN2]), interN2));
        Emit("inter.supertype.bigint", ReferenceEquals(intersections.GetIntersectionType([intersections.BigIntType!, intersections.ZeroBigIntType!]), intersections.ZeroBigIntType));
        Emit("inter.supertype.symbol", ReferenceEquals(intersections.GetIntersectionType([intersections.ESSymbolType!, interUnique]), interUnique));
        Emit("inter.supertype.voidUndefined", ReferenceEquals(intersections.GetIntersectionType([intersections.VoidType!, intersections.UndefinedType!]), intersections.UndefinedType));
        Type interNoSuper = intersections.GetIntersectionTypeEx(
            [intersections.StringType!, interSA],
            IntersectionFlags.NoSupertypeReduction,
            null);
        Emit("inter.noSupertype.count", interNoSuper.Types()!.Length);
        Emit("inter.noSupertype.order",
            ReferenceEquals(interNoSuper.Types()![0], intersections.StringType) &&
            ReferenceEquals(interNoSuper.Types()![1], interSA));
        Type interFreshA = intersections.GetFreshTypeOfLiteralType(interSA);
        Type interRegularized = intersections.GetIntersectionType([interFreshA, intersections.StringType!]);
        Emit("inter.freshRegularized.identity", ReferenceEquals(interRegularized, interSA));
        Emit("inter.freshRegularized.notFresh", !ReferenceEquals(interRegularized, interFreshA));

        Emit("inter.unitConflict", ReferenceEquals(intersections.GetIntersectionType([interSA, interSB]), intersections.NeverType));
        Type interPlainE = intersections.GetStringLiteralType("E");
        Symbol interEnumSymbol = Symbol.NewSymbol();
        Symbol interMemberSymbol = Symbol.NewSymbol();
        Type interEnumE = intersections.GetEnumLiteralType("E", interEnumSymbol, interMemberSymbol);
        Emit("inter.enumReplace.plainFirst", ReferenceEquals(intersections.GetIntersectionType([interPlainE, interEnumE]), interEnumE));
        Emit("inter.enumReplace.enumFirst", ReferenceEquals(intersections.GetIntersectionType([interEnumE, interPlainE]), interEnumE));
        Emit("inter.missingUndefined", ReferenceEquals(intersections.GetIntersectionType([intersections.MissingType!, intersections.UndefinedType!]), intersections.MissingType));
        Emit("inter.missingString.never", ReferenceEquals(
            intersections.GetIntersectionType([intersections.MissingType!, intersections.StringType!]),
            intersections.NeverType));

        var interLoose = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        interLoose.InitializePrimitiveTypes();
        Emit("inter.loose.nullString", ReferenceEquals(interLoose.GetIntersectionType([interLoose.NullType!, interLoose.StringType!]), interLoose.NullType));
        Emit("inter.loose.undefinedString", ReferenceEquals(interLoose.GetIntersectionType([interLoose.UndefinedType!, interLoose.StringType!]), interLoose.UndefinedType));
        Emit("inter.loose.nullUndefined", ReferenceEquals(interLoose.GetIntersectionType([interLoose.NullType!, interLoose.UndefinedType!]), interLoose.UndefinedType));

        Symbol interAliasSymbol = Symbol.NewSymbol();
        var interAlias1 = new TypeAlias(interAliasSymbol, [interSA]);
        var interAlias2 = new TypeAlias(interAliasSymbol, [interSA]);
        var interAliasOther = new TypeAlias(interAliasSymbol, [interN2]);
        Type interAliased = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, interAlias1);
        Type interAliasedSame = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, interAlias2);
        Type interAliasedOther = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction, interAliasOther);
        Emit("inter.alias.cacheIdentity", ReferenceEquals(interAliased, interAliasedSame));
        Emit("inter.alias.differentArgs", !ReferenceEquals(interAliased, interAliasedOther));
        Emit("inter.alias.firstAliasIdentity", ReferenceEquals(interAliased.Alias(), interAlias1));
        Type interNoConstraint1 = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction | IntersectionFlags.NoConstraintReduction, interAlias1);
        Type interNoConstraint2 = intersections.GetIntersectionTypeEx([intersections.StringType!, interSA], IntersectionFlags.NoSupertypeReduction | IntersectionFlags.NoConstraintReduction, interAliasOther);
        Emit("inter.alias.noConstraintIgnoresAlias", ReferenceEquals(interNoConstraint1, interNoConstraint2));
        Emit("inter.alias.noConstraintFirstAlias", ReferenceEquals(interNoConstraint1.Alias(), interAlias1));
        Emit("inter.intersectTypes.leftNil", ReferenceEquals(intersections.IntersectTypes(null, interSA), interSA));
        Emit("inter.intersectTypes.rightNil", ReferenceEquals(intersections.IntersectTypes(interSA, null), interSA));
        Emit("inter.intersectTypes.conflict", ReferenceEquals(intersections.IntersectTypes(interSA, interSB), intersections.NeverType));

        Type interUStringNumber = intersections.GetUnionType([intersections.StringType!, intersections.NumberType!]);
        Type interUNumberBoolean = intersections.GetUnionType([intersections.NumberType!, intersections.BooleanType!]);
        Emit("inter.primitiveUnions.common", ReferenceEquals(
            intersections.GetIntersectionType([interUStringNumber, interUNumberBoolean]),
            intersections.NumberType));
        Type interUBigIntBoolean = intersections.GetUnionType([intersections.BigIntType!, intersections.BooleanType!]);
        Emit("inter.primitiveUnions.empty", ReferenceEquals(
            intersections.GetIntersectionType([interUStringNumber, interUBigIntBoolean]),
            intersections.NeverType));
        Type interUVoidStringLiteral = intersections.GetUnionType([intersections.VoidType!, interSA]);
        Emit("inter.distribute.literal", ReferenceEquals(
            intersections.GetIntersectionType([interUVoidStringLiteral, interSA]),
            interSA));
        Type interUVoidUndefined = intersections.GetUnionType([intersections.VoidType!, intersections.UndefinedType!]);
        Type interUUndefinedString = intersections.GetUnionType([intersections.UndefinedType!, intersections.StringType!]);
        Emit("inter.unionUndefined", ReferenceEquals(
            intersections.GetIntersectionType([interUVoidUndefined, interUUndefinedString]),
            intersections.UndefinedType));
        Type interUNullVoid = intersections.GetUnionType([intersections.NullType!, intersections.VoidType!]);
        Type interUNullString = intersections.GetUnionType([intersections.NullType!, intersections.StringType!]);
        Emit("inter.unionNull", ReferenceEquals(
            intersections.GetIntersectionType([interUNullVoid, interUNullString]),
            intersections.NullType));

        CacheHashKey interKey1 = Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, null);
        CacheHashKey interKey2 = Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, null);
        CacheHashKey interKeyOrder = Checker.GetIntersectionKey([interN2, interSA], IntersectionFlags.None, null);
        Emit("inter.key.same", interKey1 == interKey2);
        Emit("inter.key.orderDiffers", interKey1 != interKeyOrder);
        Emit("inter.key.aliasDiffers",
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, interAlias1) !=
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, null));
        Emit("inter.key.aliasSame",
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, interAlias1) ==
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, interAlias2));
        Emit("inter.key.noConstraintIgnoresAlias",
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.NoConstraintReduction, interAlias1) ==
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.NoConstraintReduction, interAliasOther));
        Emit("inter.key.noConstraintDiffers",
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.NoConstraintReduction, null) !=
            Checker.GetIntersectionKey([interSA, interN2], IntersectionFlags.None, null));

        Type interRawFreshUnion = intersections.NewUnionType(ObjectFlags.None, [interSA, interFreshA]);
        Type interRegularFreshUnion = intersections.GetRegularTypeOfLiteralType(interRawFreshUnion)!;
        Emit("inter.regularUnion.mappedIdentity", ReferenceEquals(interRegularFreshUnion, interSA));
        Emit("inter.regularUnion.cache", ReferenceEquals(interRawFreshUnion.AsUnionType().RegularType, interSA));
        Type interRawRegularUnion = intersections.NewUnionType(ObjectFlags.None, [interSA, interN2]);
        Type interRegularRegularUnion = intersections.GetRegularTypeOfLiteralType(interRawRegularUnion)!;
        Emit("inter.regularUnion.unchangedIdentity", ReferenceEquals(interRegularRegularUnion, interRawRegularUnion));
        Emit("inter.regularUnion.unchangedCache", ReferenceEquals(interRawRegularUnion.AsUnionType().RegularType, interRawRegularUnion));

        Type objectForIntersection = intersections.NewObjectType(ObjectFlags.Anonymous, null);
        if (!DidPanic(() => _ = intersections.GetIntersectionType([objectForIntersection, interSA])))
        {
            throw new InvalidDataException("Object intersection normalization must fail explicitly until member resolution exists.");
        }

        Type templateForIntersection = intersections.NewIntrinsicType(TypeFlags.TemplateLiteral, "template");
        if (!DidPanic(() => _ = intersections.GetIntersectionType([templateForIntersection, interSA])))
        {
            throw new InvalidDataException("Template literal intersection reduction must fail explicitly until template matching exists.");
        }

        Type typeParameterForIntersection = intersections.NewTypeParameter(Symbol.NewSymbol());
        if (!DidPanic(() => _ = intersections.GetIntersectionType([typeParameterForIntersection, intersections.StringType!])))
        {
            throw new InvalidDataException("Type-variable intersection reduction must fail explicitly until relations exist.");
        }

        if (!DidPanic(() => _ = literals.GetUnionTypeEx([unionSA, unionN2], UnionReduction.Subtype, null, null)))
        {
            throw new InvalidDataException("Subtype union reduction must fail explicitly until the relation checker exists.");
        }

        Type templateForUnion = literals.NewIntrinsicType(TypeFlags.TemplateLiteral, "template");
        if (!DidPanic(() => _ = literals.GetUnionType([templateForUnion, unionSA])))
        {
            throw new InvalidDataException("Template literal union reduction must fail explicitly until template matching exists.");
        }

        Type anonymous1 = literals.NewObjectType(ObjectFlags.Anonymous, null);
        Type anonymous2 = literals.NewObjectType(ObjectFlags.Anonymous, null);
        if (!DidPanic(() => _ = literals.CompareTypes(anonymous1, anonymous2)))
        {
            throw new InvalidDataException("Object type ordering must fail explicitly until symbol/mapper comparison exists.");
        }

        if (!DidPanic(() => _ = literals.CompareTypes(unionSA, looseChecker.StringType)))
        {
            throw new InvalidDataException("Comparing types from different checkers must fail.");
        }

        var references = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        references.InitializePrimitiveTypes();
        Type refSA = references.GetStringLiteralType("a");
        Type refN2 = references.GetNumberLiteralType(new Number(2));
        Symbol refSymbol = Symbol.NewSymbol();
        Type refTarget = references.NewObjectType(ObjectFlags.Interface, refSymbol);
        InterfaceType refTargetInterface = refTarget.AsInterfaceType()!;
        refTargetInterface.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type[] refArgs = [refSA, refN2];
        Type createdReference = references.CreateTypeReference(refTarget, refArgs);
        Emit("ref.flags", (uint)createdReference.Flags());
        Emit("ref.objectFlags", (uint)createdReference.ObjectFlags());
        Emit("ref.kind", (byte)createdReference.Kind());
        Emit("ref.targetIdentity", ReferenceEquals(createdReference.Target(), refTarget));
        Emit("ref.targetInterfaceIdentity", ReferenceEquals(createdReference.TargetInterfaceType(), refTargetInterface));
        Emit("ref.symbolIdentity", ReferenceEquals(createdReference.Symbol(), refSymbol));
        Type[]? refTypeArgs = references.GetTypeArguments(createdReference);
        Emit("ref.argsCount", refTypeArgs?.Length ?? 0);
        Emit("ref.arg0Identity", ReferenceEquals(refTypeArgs![0], refSA));
        Emit("ref.arg1Identity", ReferenceEquals(refTypeArgs[1], refN2));
        Emit("ref.cacheSize", refTargetInterface.Instantiations.Count);
        Emit("ref.cacheIdentity", ReferenceEquals(references.CreateTypeReference(refTarget, [refSA, refN2]), createdReference));
        Type refReversed = references.CreateTypeReference(refTarget, [refN2, refSA]);
        Emit("ref.reversedDistinct", !ReferenceEquals(refReversed, createdReference));
        Emit("ref.reversedArgs",
            ReferenceEquals(references.GetTypeArguments(refReversed)![0], refN2) &&
            ReferenceEquals(references.GetTypeArguments(refReversed)![1], refSA));
        Emit("ref.cacheSizeTwo", refTargetInterface.Instantiations.Count);
        Type refWithFlags = references.CreateTypeReferenceEx(refTarget, [refSA, refN2], ObjectFlags.NonInferrableType);
        Emit("ref.cachedIgnoresNewFlags",
            ReferenceEquals(refWithFlags, createdReference) && refWithFlags.ObjectFlags() == createdReference.ObjectFlags());
        Type refOne = references.CreateTypeReferenceEx(refTarget, [refSA], ObjectFlags.ContainsWideningType);
        Emit("ref.extraFlags", (uint)refOne.ObjectFlags());
        Type refPropArg = references.NewIntrinsicTypeEx(
            TypeFlags.String,
            "prop",
            ObjectFlags.ContainsWideningType | ObjectFlags.ContainsObjectOrArrayLiteral | ObjectFlags.NonInferrableType);
        Type refProp = references.CreateTypeReference(refTarget, [refPropArg]);
        Emit("ref.propagatingFlags", (uint)refProp.ObjectFlags());

        Type nilRef = references.CreateTypeReference(refTarget, null);
        Type emptyRef = references.CreateTypeReference(refTarget, []);
        Emit("ref.nilEmptySame", ReferenceEquals(nilRef, emptyRef));
        Emit("ref.nilArgsNil", nilRef.AsTypeReference()!.ResolvedTypeArguments is null);
        Type refTarget2 = references.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType refTarget2Interface = refTarget2.AsInterfaceType()!;
        refTarget2Interface.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type emptyFirstRef = references.CreateTypeReference(refTarget2, []);
        Type[]? emptyFirstArgs = references.GetTypeArguments(emptyFirstRef);
        Emit("ref.emptyFirstNonNil", emptyFirstArgs is not null);
        Emit("ref.emptyFirstLength", emptyFirstArgs?.Length ?? -1);
        Type refTarget2Ref = references.CreateTypeReference(refTarget2, [refSA, refN2]);
        Emit("ref.perTargetIsolation", !ReferenceEquals(refTarget2Ref, createdReference));
        Emit("ref.perTargetCache", refTarget2Interface.Instantiations.Count);

        Type sharedTarget = references.NewObjectType(ObjectFlags.Interface, null);
        sharedTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type[] sharedArgs = [refSA, refN2];
        Type sharedRef = references.CreateTypeReference(sharedTarget, sharedArgs);
        sharedArgs[0] = refPropArg;
        Emit("ref.argsShare", ReferenceEquals(references.GetTypeArguments(sharedRef)![0], refPropArg));
        Type tupleTarget = references.NewObjectType(ObjectFlags.Tuple, null);
        tupleTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type tupleReference = references.CreateTypeReference(tupleTarget, [refSA]);
        Emit("ref.tupleTargetIdentity", ReferenceEquals(tupleReference.TargetTupleType(), tupleTarget.AsTupleType()));
        Emit("ref.tupleTargetInterface", ReferenceEquals(tupleReference.TargetInterfaceType(), tupleTarget.AsInterfaceType()));

        Type sourceRef = createdReference;
        sourceRef.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        Type cloneRef = references.CloneTypeReference(sourceRef);
        Emit("clone.distinct", !ReferenceEquals(cloneRef, sourceRef));
        Emit("clone.objectFlags", (uint)cloneRef.ObjectFlags());
        Emit("clone.targetIdentity", ReferenceEquals(cloneRef.Target(), createdReference.Target()));
        Emit("clone.args0Identity", ReferenceEquals(references.GetTypeArguments(cloneRef)![0], refSA));
        Emit("clone.symbolIdentity", ReferenceEquals(cloneRef.Symbol(), createdReference.Symbol()));
        Emit("clone.cacheUnchanged", refTargetInterface.Instantiations.Count);

        references.EmptyGenericType = references.NewObjectType(ObjectFlags.Anonymous, null);
        Emit("ref.tryEmptyGenericUnknown", ReferenceEquals(
            references.TryCreateTypeReference(references.EmptyGenericType, [refSA]),
            references.UnknownType));

        var parameters = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        parameters.InitializePrimitiveTypes();
        Type tpString = parameters.NewTypeParameter(Symbol.NewSymbol());
        tpString.AsTypeParameter().Constraint = parameters.StringType;
        Type tpUnconstrained = parameters.NewTypeParameter(null);
        Emit("tp.constraint", ReferenceEquals(parameters.GetConstraintFromTypeParameter(tpString), parameters.StringType));
        Emit("tp.constraintNonParameter", parameters.GetConstraintFromTypeParameter(parameters.StringType!) is null);
        Emit("tp.constraintOrUnknown", ReferenceEquals(parameters.GetConstraintOrUnknownFromTypeParameter(tpString), parameters.StringType));
        Emit("tp.constraintOrUnknownAbsent", ReferenceEquals(parameters.GetConstraintOrUnknownFromTypeParameter(tpUnconstrained), parameters.UnknownType));
        Emit("tp.constraintOfTypeParameter", ReferenceEquals(parameters.GetConstraintOfTypeParameter(tpString), parameters.StringType));
        Emit("tp.baseConstraint", ReferenceEquals(parameters.GetBaseConstraintOfType(tpString), parameters.StringType));
        Emit("tp.baseConstraintCache", ReferenceEquals(tpString.AsTypeParameter().ResolvedBaseConstraint, parameters.StringType));
        Emit("tp.baseConstraintOrType", ReferenceEquals(parameters.GetBaseConstraintOrType(tpUnconstrained), tpUnconstrained));
        Emit("tp.unconstrainedNil", parameters.GetBaseConstraintOfType(tpUnconstrained) is null);
        Emit("tp.constraintOfNonParameter", parameters.GetConstraintOfTypeParameter(parameters.StringType!) is null);
        Emit("tp.constraintOfPrimitive", parameters.GetConstraintOfType(parameters.StringType!) is null);

        Type tpChain = parameters.NewTypeParameter(null);
        tpChain.AsTypeParameter().Constraint = tpString;
        Emit("tp.chainConstraint", ReferenceEquals(parameters.GetConstraintOfType(tpChain), tpString));
        Emit("tp.chainBaseConstraint", ReferenceEquals(parameters.GetBaseConstraintOfType(tpChain), parameters.StringType));
        Emit("tp.chainCache", ReferenceEquals(tpChain.AsTypeParameter().ResolvedBaseConstraint, parameters.StringType));

        Type tpUnionCore = parameters.GetUnionType([parameters.StringType!, parameters.NumberType!]);
        Type tpUnionConstraint = parameters.NewTypeParameter(null);
        tpUnionConstraint.AsTypeParameter().Constraint = tpUnionCore;
        Emit("tp.unionConstraint", ReferenceEquals(parameters.GetBaseConstraintOfType(tpUnionConstraint), tpUnionCore));
        Type tpUnionVariable = parameters.GetUnionType([tpString, parameters.NumberType!]);
        Emit("tp.unionBaseMapped", ReferenceEquals(parameters.GetBaseConstraintOfType(tpUnionVariable), tpUnionCore));
        Emit("tp.unionBaseCached", ReferenceEquals(tpUnionVariable.AsUnionType().ResolvedBaseConstraint, tpUnionCore));
        Type rawTypeVariableIntersection = parameters.NewIntersectionType(ObjectFlags.None, [tpString, parameters.NumberType!]);
        Type noSuperIntersection = parameters.GetIntersectionTypeEx(
            [parameters.StringType!, refSA],
            IntersectionFlags.NoSupertypeReduction,
            null);
        Type tpIntersectionConstraint = parameters.NewTypeParameter(null);
        tpIntersectionConstraint.AsTypeParameter().Constraint = noSuperIntersection;
        Emit("tp.intersectionConstraint", ReferenceEquals(parameters.GetBaseConstraintOfType(tpIntersectionConstraint), noSuperIntersection));
        Emit("tp.typeVariableIntersectionBase", ReferenceEquals(parameters.GetBaseConstraintOfType(rawTypeVariableIntersection), parameters.NeverType));

        Type tpCircularA = parameters.NewTypeParameter(null);
        Type tpCircularB = parameters.NewTypeParameter(null);
        tpCircularA.AsTypeParameter().Constraint = tpCircularB;
        tpCircularB.AsTypeParameter().Constraint = tpCircularA;
        Emit("tp.circularConstraint", parameters.GetConstraintOfTypeParameter(tpCircularA) is null);
        Emit("tp.circularBase", parameters.GetBaseConstraintOfType(tpCircularA) is null);

        Type tpDefault = parameters.NewTypeParameter(null);
        tpDefault.AsTypeParameter().ResolvedDefaultType = parameters.NumberType;
        Emit("tp.default", ReferenceEquals(parameters.GetDefaultFromTypeParameter(tpDefault), parameters.NumberType));
        Emit("tp.defaultResolved", ReferenceEquals(parameters.GetResolvedTypeParameterDefault(tpDefault), parameters.NumberType));
        Emit("tp.defaultAbsent", parameters.GetDefaultFromTypeParameter(tpString) is null);
        Emit("tp.defaultNonParameter", parameters.GetDefaultFromTypeParameter(parameters.StringType!) is null);
        Emit("tp.defaultTypeArgJS", ReferenceEquals(parameters.GetDefaultTypeArgumentType(true), parameters.AnyType));
        Emit("tp.defaultTypeArgTS", ReferenceEquals(parameters.GetDefaultTypeArgumentType(false), parameters.UnknownType));
        Emit("tp.minCountNil", parameters.GetMinTypeArgumentCount(null));
        Emit("tp.minCountTwo", parameters.GetMinTypeArgumentCount([tpUnconstrained, tpString]));

        Type tpDistributed = parameters.NewTypeParameter(null);
        tpDistributed.AsTypeParameter().Constraint = parameters.StringType;
        tpDistributed.AsTypeParameter().IsDistributed = true;
        Emit("tp.nonDistributed", ReferenceEquals(Checker.GetNonDistributedTypeParameter(tpDistributed), parameters.StringType));
        Emit("tp.nonDistributedRegular", ReferenceEquals(Checker.GetNonDistributedTypeParameter(tpUnconstrained), tpUnconstrained));
        Emit("tp.actualDistributed", ReferenceEquals(parameters.GetActualTypeVariable(tpDistributed), parameters.StringType));
        Emit("tp.actualRegular", ReferenceEquals(parameters.GetActualTypeVariable(tpUnconstrained), tpUnconstrained));
        Type subDistributed = parameters.NewSubstitutionType(tpDistributed, parameters.StringType!);
        Type subRegular = parameters.NewSubstitutionType(tpString, parameters.StringType!);
        Emit("tp.actualSubstitutionDistributed", ReferenceEquals(parameters.GetActualTypeVariable(subDistributed), parameters.StringType));
        Emit("tp.actualSubstitutionRegular", ReferenceEquals(parameters.GetActualTypeVariable(subRegular), tpString));
        Type tpThis = parameters.NewTypeParameter(null);
        tpThis.AsTypeParameter().Constraint = parameters.StringType;
        tpThis.AsTypeParameter().IsThisTypeData = true;
        Emit("tp.thisGuard", Checker.IsThisTypeParameter(tpThis));
        Emit("tp.nonThisGuard", Checker.IsThisTypeParameter(tpString));

        parameters.StringNumberSymbolType = parameters.GetUnionType(
            [parameters.StringType!, parameters.NumberType!, parameters.ESSymbolType!]);
        Type tpIndexType = parameters.NewIndexType(parameters.StringType!, IndexFlags.None);
        Emit("tp.indexBase", ReferenceEquals(parameters.GetBaseConstraintOfType(tpIndexType), parameters.StringNumberSymbolType));
        Type subUnknown = parameters.NewSubstitutionType(parameters.StringType!, parameters.UnknownType!);
        Emit("tp.substitutionUnknownBase", ReferenceEquals(parameters.GetBaseConstraintOfType(subUnknown), parameters.StringType));
        Type subConstrained = parameters.NewSubstitutionType(parameters.UnknownType!, parameters.StringType!);
        Emit("tp.substitutionConstrainedBase", ReferenceEquals(parameters.GetBaseConstraintOfType(subConstrained), parameters.StringType));
        Type coreUnionBase = parameters.GetBaseConstraintOfType(tpUnionCore)!;
        Emit("tp.unionBaseIdentity", ReferenceEquals(coreUnionBase, tpUnionCore));
        Emit("tp.unionBaseCacheIdentity", ReferenceEquals(tpUnionCore.AsUnionType().ResolvedBaseConstraint, tpUnionCore));
        Type indexedUnchanged = parameters.NewIndexedAccessType(parameters.StringType!, parameters.NumberType!, AccessFlags.None);
        Emit("tp.actualIndexedUnchanged", ReferenceEquals(parameters.GetActualTypeVariable(indexedUnchanged), indexedUnchanged));

        if (!DidPanic(() => _ = references.CreateTypeReference(refSA, [refN2])))
        {
            throw new InvalidDataException("Creating a type reference from a non-interface target must fail.");
        }

        Type changedIndexed = parameters.NewIndexedAccessType(tpDistributed, parameters.NumberType!, AccessFlags.None);
        if (!DidPanic(() => _ = parameters.GetActualTypeVariable(changedIndexed)))
        {
            throw new InvalidDataException("Reconstructing a changed indexed-access type variable must fail until indexed-access interning exists.");
        }

        var mapperChecker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        mapperChecker.InitializePrimitiveTypes();
        Type mapTpA = mapperChecker.NewTypeParameter(Symbol.NewSymbol());
        Type mapTpB = mapperChecker.NewTypeParameter(Symbol.NewSymbol());
        Type mapTpC = mapperChecker.NewTypeParameter(Symbol.NewSymbol());
        Type mapTpThis = mapperChecker.NewTypeParameter(Symbol.NewSymbol());
        mapTpThis.AsTypeParameter().IsThisTypeData = true;

        TypeMapper simpleMapper = Checker.NewSimpleTypeMapper(mapTpA, mapperChecker.StringType);
        Emit("mapper.simple.kind", (byte)simpleMapper.Kind());
        Emit("mapper.simple.mapped", ReferenceEquals(simpleMapper.Map(mapTpA), mapperChecker.StringType));
        Emit("mapper.simple.unmapped", ReferenceEquals(simpleMapper.Map(mapTpB), mapTpB));
        Emit("mapper.simple.thisOnlyFalse", simpleMapper.MapsThisOnly());
        TypeMapper simpleThis = Checker.NewSimpleTypeMapper(mapTpThis, mapperChecker.NumberType);
        Emit("mapper.simple.thisOnlyTrue", simpleThis.MapsThisOnly());

        TypeMapper arrayMapper = Checker.NewTypeMapper([mapTpA, mapTpB], [mapperChecker.StringType!, mapperChecker.NumberType!]);
        Emit("mapper.array.kind", (byte)arrayMapper.Kind());
        Emit("mapper.array.first", ReferenceEquals(arrayMapper.Map(mapTpA), mapperChecker.StringType));
        Emit("mapper.array.second", ReferenceEquals(arrayMapper.Map(mapTpB), mapperChecker.NumberType));
        Emit("mapper.array.unmapped", ReferenceEquals(arrayMapper.Map(mapTpC), mapTpC));
        Emit("mapper.array.thisOnlyFalse", arrayMapper.MapsThisOnly());
        Emit("mapper.singleFactory.kind", (byte)Checker.NewTypeMapper([mapTpA], [mapperChecker.StringType!]).Kind());
        Emit("mapper.arrayThisOnly", Checker.NewArrayTypeMapper([mapTpThis], [mapperChecker.NumberType!]).MapsThisOnly());

        TypeMapper arraySingle = Checker.NewArrayToSingleTypeMapper([mapTpA, mapTpB], mapperChecker.UnknownType);
        Emit("mapper.arrayToSingle.kind", (byte)arraySingle.Kind());
        Emit("mapper.arrayToSingle.first", ReferenceEquals(arraySingle.Map(mapTpA), mapperChecker.UnknownType));
        Emit("mapper.arrayToSingle.second", ReferenceEquals(arraySingle.Map(mapTpB), mapperChecker.UnknownType));
        Emit("mapper.arrayToSingle.unmapped", ReferenceEquals(arraySingle.Map(mapTpC), mapTpC));
        Emit("mapper.arrayToSingle.thisOnly", Checker.NewArrayToSingleTypeMapper([mapTpThis], mapperChecker.UnknownType).MapsThisOnly());

        int deferredCalls = 0;
        TypeMapper deferredMapper = Checker.NewDeferredTypeMapper(
            [mapTpA],
            new Func<Type?>?[]
            {
                () =>
                {
                    deferredCalls++;
                    return mapperChecker.NumberType;
                },
            });
        Emit("mapper.deferred.kind", (byte)deferredMapper.Kind());
        Emit("mapper.deferred.unmappedNoCall", ReferenceEquals(deferredMapper.Map(mapTpB), mapTpB) && deferredCalls == 0);
        Emit("mapper.deferred.first", ReferenceEquals(deferredMapper.Map(mapTpA), mapperChecker.NumberType) && deferredCalls == 1);
        Emit("mapper.deferred.reevaluates", ReferenceEquals(deferredMapper.Map(mapTpA), mapperChecker.NumberType) && deferredCalls == 2);
        Emit("mapper.deferred.thisOnly", Checker.NewDeferredTypeMapper(
            [mapTpThis],
            new Func<Type?>?[] { () => mapperChecker.UnknownType }).MapsThisOnly());

        TypeMapper functionMapper = Checker.NewFunctionTypeMapper(
            type => ReferenceEquals(type, mapTpA) ? mapperChecker.StringType : type);
        Emit("mapper.function.kind", (byte)functionMapper.Kind());
        Emit("mapper.function.mapped", ReferenceEquals(functionMapper.Map(mapTpA), mapperChecker.StringType));
        Emit("mapper.function.unmapped", ReferenceEquals(functionMapper.Map(mapTpB), mapTpB));

        TypeMapper mapperAB = Checker.NewSimpleTypeMapper(mapTpA, mapTpB);
        TypeMapper mapperBString = Checker.NewSimpleTypeMapper(mapTpB, mapperChecker.StringType);
        TypeMapper mergedMapper = Checker.NewMergedTypeMapper(mapperAB, mapperBString);
        Emit("mapper.merged.kind", (byte)mergedMapper.Kind());
        Emit("mapper.merged.chain", ReferenceEquals(mergedMapper.Map(mapTpA), mapperChecker.StringType));
        Emit("mapper.merged.unmapped", ReferenceEquals(mergedMapper.Map(mapTpC), mapTpC));
        Emit("mapper.merged.thisOnly", mergedMapper.MapsThisOnly());
        Emit("mapper.mergeNil", ReferenceEquals(Checker.MergeTypeMappers(null, mapperBString), mapperBString));

        Type mapperNumberStringUnion = mapperChecker.GetUnionType([mapperChecker.NumberType!, mapperChecker.StringType!]);
        TypeMapper mapperAUnion = Checker.NewSimpleTypeMapper(
            mapTpA,
            mapperChecker.GetUnionType([mapTpB, mapperChecker.NumberType!]));
        TypeMapper mapperBStr = Checker.NewSimpleTypeMapper(mapTpB, mapperChecker.StringType);
        TypeMapper compositeMapper = mapperChecker.CombineTypeMappers(mapperAUnion, mapperBStr)!;
        Emit("mapper.composite.kind", (byte)compositeMapper.Kind());
        Emit("mapper.composite.mapped", ReferenceEquals(compositeMapper.Map(mapTpA), mapperNumberStringUnion));
        Emit("mapper.composite.unmapped", ReferenceEquals(compositeMapper.Map(mapTpC), mapTpC));
        Emit("mapper.combineNil", ReferenceEquals(mapperChecker.CombineTypeMappers(null, mapperBStr), mapperBStr));
        Emit("mapper.mapWithComposite.changed", ReferenceEquals(
            mapperChecker.MapTypeWithCompositeMapper(mapTpA, mapperAUnion, mapperBStr),
            mapperNumberStringUnion));
        Emit("mapper.mapWithComposite.unchanged", ReferenceEquals(
            mapperChecker.MapTypeWithCompositeMapper(mapTpC, mapperAUnion, mapperBStr),
            mapTpC));

        TypeMapper baseMapper = Checker.NewSimpleTypeMapper(mapTpA, mapTpB);
        TypeMapper prependedMapper = Checker.PrependTypeMapping(mapTpA, mapTpC, baseMapper);
        TypeMapper appendedMapper = Checker.AppendTypeMapping(baseMapper, mapTpA, mapTpC);
        Emit("mapper.prepend.kind", (byte)prependedMapper.Kind());
        Emit("mapper.prepend.newWins", ReferenceEquals(prependedMapper.Map(mapTpA), mapTpC));
        Emit("mapper.append.kind", (byte)appendedMapper.Kind());
        Emit("mapper.append.oldWins", ReferenceEquals(appendedMapper.Map(mapTpA), mapTpB));
        Emit("mapper.prependNil", Checker.PrependTypeMapping(mapTpA, mapTpC, null).Kind() == TypeMapperKind.Simple);
        Emit("mapper.appendNil", Checker.AppendTypeMapping(null, mapTpA, mapTpC).Kind() == TypeMapperKind.Simple);

        Type mapTpDistributed = mapperChecker.NewTypeParameter(null);
        mapTpDistributed.AsTypeParameter().Constraint = mapperChecker.StringType;
        mapTpDistributed.AsTypeParameter().IsDistributed = true;
        TypeMapper mapperStringNumber = Checker.NewSimpleTypeMapper(mapperChecker.StringType, mapperChecker.NumberType);
        Emit("mapper.nonDistributedMapped", ReferenceEquals(
            Checker.GetMappedType(mapTpDistributed, mapperStringNumber),
            mapperChecker.NumberType));

        var instChecker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        instChecker.InitializePrimitiveTypes();
        Type instA = instChecker.NewTypeParameter(Symbol.NewSymbol());
        Type instB = instChecker.NewTypeParameter(Symbol.NewSymbol());
        Type instC = instChecker.NewTypeParameter(Symbol.NewSymbol());
        Type instD = instChecker.NewTypeParameter(Symbol.NewSymbol());
        Emit("contain.primitive", instChecker.CouldContainTypeVariables(instChecker.StringType!));
        Emit("contain.typeParameter", instChecker.CouldContainTypeVariables(instA));
        Type containedUnion = instChecker.GetUnionType([instA, instChecker.NumberType!]);
        Emit("contain.union", instChecker.CouldContainTypeVariables(containedUnion));
        Emit("contain.unionCachedFlag",
            (containedUnion.ObjectFlags() & ObjectFlags.CouldContainTypeVariablesComputed) != 0 &&
            (containedUnion.ObjectFlags() & ObjectFlags.CouldContainTypeVariables) != 0);
        Type plainUnion = instChecker.GetUnionType([instChecker.StringType!, instChecker.NumberType!]);
        Emit("contain.plainUnion", instChecker.CouldContainTypeVariables(plainUnion));
        Emit("contain.plainUnionCachedFlag",
            (plainUnion.ObjectFlags() & ObjectFlags.CouldContainTypeVariablesComputed) != 0 &&
            (plainUnion.ObjectFlags() & ObjectFlags.CouldContainTypeVariables) == 0);
        Type containTarget = instChecker.NewObjectType(ObjectFlags.Interface, null);
        containTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type containRef = instChecker.CreateTypeReference(containTarget, [instA, instChecker.StringType!]);
        Emit("contain.reference", instChecker.CouldContainTypeVariables(containRef));
        Type containPlainRef = instChecker.CreateTypeReference(containTarget, [instChecker.StringType!, instChecker.NumberType!]);
        Emit("contain.plainReference", instChecker.CouldContainTypeVariables(containPlainRef));

        TypeMapper mapperAString = Checker.NewSimpleTypeMapper(instA, instChecker.StringType);
        TypeMapper mapperABPair = Checker.NewTypeMapper([instA, instB], [instChecker.StringType!, instChecker.NumberType!]);
        Emit("instantiate.parameter", ReferenceEquals(instChecker.InstantiateType(instA, mapperAString), instChecker.StringType));
        Emit("instantiate.parameterUnmapped", ReferenceEquals(instChecker.InstantiateType(instB, mapperAString), instB));
        uint totalBeforePrimitive = instChecker.TotalInstantiationCount;
        Emit("instantiate.primitive", ReferenceEquals(instChecker.InstantiateType(instChecker.StringType!, mapperAString), instChecker.StringType));
        Emit("instantiate.primitiveNoCount", instChecker.TotalInstantiationCount == totalBeforePrimitive);
        Emit("instantiate.noMapper", ReferenceEquals(instChecker.InstantiateType(instA, null), instA));

        Type instantiationTarget = instChecker.NewObjectType(ObjectFlags.Interface, Symbol.NewSymbol());
        instantiationTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type instantiationInput = instChecker.CreateTypeReference(instantiationTarget, [instA, instB]);
        Type instantiationResult = instChecker.InstantiateType(instantiationInput, mapperABPair)!;
        Emit("instantiate.ref.distinct", !ReferenceEquals(instantiationResult, instantiationInput));
        Emit("instantiate.ref.target", ReferenceEquals(instantiationResult.Target(), instantiationTarget));
        Emit("instantiate.ref.args0", ReferenceEquals(instChecker.GetTypeArguments(instantiationResult)![0], instChecker.StringType));
        Emit("instantiate.ref.args1", ReferenceEquals(instChecker.GetTypeArguments(instantiationResult)![1], instChecker.NumberType));
        Emit("instantiate.ref.originalArgs", ReferenceEquals(instChecker.GetTypeArguments(instantiationInput)![0], instA));
        Emit("instantiate.ref.repeatIdentity", ReferenceEquals(instChecker.InstantiateType(instantiationInput, mapperABPair), instantiationResult));
        Emit("instantiate.ref.unchangedIdentity", ReferenceEquals(
            instChecker.InstantiateType(instantiationInput, Checker.NewSimpleTypeMapper(instC, instChecker.StringType)),
            instantiationInput));

        Type[] argumentList = [instA, instChecker.StringType!];
        Type[]? unchangedArguments = instChecker.InstantiateTypes(argumentList, Checker.NewSimpleTypeMapper(instC, instChecker.StringType));
        Emit("instantiate.list.unchangedSameSlice", ReferenceEquals(unchangedArguments, argumentList));
        Type[]? changedArguments = instChecker.InstantiateTypes(argumentList, mapperAString);
        Emit("instantiate.list.changedNewSlice", !ReferenceEquals(changedArguments, argumentList));
        Emit("instantiate.list.originalUnchanged", ReferenceEquals(argumentList[0], instA) && ReferenceEquals(changedArguments![0], instChecker.StringType));
        Emit("instantiate.list.nil", instChecker.InstantiateTypes(null, mapperAString) is null);
        Type[] emptyArguments = [];
        Type[]? emptyArgumentsResult = instChecker.InstantiateTypes(emptyArguments, mapperAString);
        Emit("instantiate.list.emptySame", ReferenceEquals(emptyArgumentsResult, emptyArguments) && emptyArgumentsResult!.Length == 0);
        Symbol instantiationAliasSymbol = Symbol.NewSymbol();
        var instantiationAliasInput = new TypeAlias(instantiationAliasSymbol, [instA]);
        TypeAlias? instantiationAlias = instChecker.InstantiateTypeAlias(instantiationAliasInput, mapperAString);
        Emit("instantiate.alias.symbol", ReferenceEquals(instantiationAlias!.Symbol(), instantiationAliasSymbol));
        Emit("instantiate.alias.arg", ReferenceEquals(instantiationAlias.TypeArguments()![0], instChecker.StringType));
        Emit("instantiate.alias.nil", instChecker.InstantiateTypeAlias(null, mapperAString) is null);

        Type stringNumberCore = instChecker.GetUnionType([instChecker.StringType!, instChecker.NumberType!]);
        Type unionWithVariable = instChecker.GetUnionType([instA, instChecker.NumberType!]);
        Emit("instantiate.union.changedCore", ReferenceEquals(instChecker.InstantiateType(unionWithVariable, mapperAString), stringNumberCore));
        Emit("instantiate.union.unchanged", ReferenceEquals(
            instChecker.InstantiateType(unionWithVariable, Checker.NewSimpleTypeMapper(instC, instChecker.StringType)),
            unionWithVariable));
        Type unionAliasInput = instChecker.GetUnionTypeEx([instA, instChecker.NumberType!], UnionReduction.Literal, instantiationAliasInput, null);
        Type unionAliasResult = instChecker.InstantiateType(unionAliasInput, mapperAString)!;
        Emit("instantiate.unionAlias.symbol", ReferenceEquals(unionAliasResult.Alias()!.Symbol(), instantiationAliasSymbol));
        Emit("instantiate.unionAlias.arg", ReferenceEquals(unionAliasResult.Alias()!.TypeArguments()![0], instChecker.StringType));
        Emit("instantiate.unionAlias.types",
            unionAliasResult.Types()!.Length == stringNumberCore.Types()!.Length &&
            ReferenceEquals(unionAliasResult.Types()![0], stringNumberCore.Types()![0]) &&
            ReferenceEquals(unionAliasResult.Types()![1], stringNumberCore.Types()![1]));
        Type plainUnionAliasInput = instChecker.GetUnionTypeEx([instChecker.StringType!, instChecker.NumberType!], UnionReduction.Literal, instantiationAliasInput, null);
        Type plainUnionAliasResult = instChecker.InstantiateType(plainUnionAliasInput, mapperAString)!;
        Emit("instantiate.unionAliasOnly.distinct", !ReferenceEquals(plainUnionAliasResult, plainUnionAliasInput));
        Emit("instantiate.unionAliasOnly.symbol", ReferenceEquals(plainUnionAliasResult.Alias()!.Symbol(), instantiationAliasSymbol));
        Emit("instantiate.unionAliasOnly.arg", ReferenceEquals(plainUnionAliasResult.Alias()!.TypeArguments()![0], instChecker.StringType));

        Type rawValueIntersection = instChecker.NewIntersectionType(ObjectFlags.None, [instA, instChecker.StringType!]);
        Emit("instantiate.intersection.toLiteral", ReferenceEquals(instChecker.InstantiateType(rawValueIntersection, mapperAString), instChecker.StringType));
        Emit("instantiate.intersection.unchanged", ReferenceEquals(
            instChecker.InstantiateType(rawValueIntersection, Checker.NewSimpleTypeMapper(instC, instChecker.StringType)),
            rawValueIntersection));
        TypeMapper mapperANumber = Checker.NewSimpleTypeMapper(instA, instChecker.NumberType);
        Emit("instantiate.intersection.toNever", ReferenceEquals(instChecker.InstantiateType(rawValueIntersection, mapperANumber), instChecker.NeverType));

        Type valueTupleTarget = instChecker.NewObjectType(ObjectFlags.Tuple, null);
        valueTupleTarget.AsTupleType()!.CombinedFlags = ElementFlags.Required;
        valueTupleTarget.AsTupleType()!.ElementInfosData = [new TupleElementInfo(ElementFlags.Required)];
        valueTupleTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type tupleInputRef = instChecker.CreateTypeReference(valueTupleTarget, [instA]);
        Type tupleResultRef = instChecker.InstantiateType(tupleInputRef, mapperAString)!;
        Emit("instantiate.tuple.mapped", ReferenceEquals(instChecker.GetTypeArguments(tupleResultRef)![0], instChecker.StringType));
        Emit("instantiate.tuple.target", ReferenceEquals(tupleResultRef.TargetTupleType(), valueTupleTarget.AsTupleType()));

        Type substitutionAny = instChecker.NewSubstitutionType(instA, instChecker.AnyType!);
        Emit("instantiate.substitution.any", ReferenceEquals(instChecker.InstantiateType(substitutionAny, mapperAString), instChecker.StringType));
        Type substitutionUnknown = instChecker.NewSubstitutionType(instA, instChecker.UnknownType!);
        Emit("instantiate.substitution.unknown", ReferenceEquals(instChecker.InstantiateType(substitutionUnknown, mapperAString), instChecker.StringType));
        TypeMapper mapperAToB = Checker.NewSimpleTypeMapper(instA, instB);
        Type substitutionNoInfer = instChecker.NewSubstitutionType(instA, instChecker.UnknownType!);
        Type? substitutionNoInferResult = instChecker.InstantiateType(substitutionNoInfer, mapperAToB);
        Type directNoInfer = instChecker.GetOrCreateSubstitutionType(instB, instChecker.UnknownType!);
        Emit("instantiate.substitution.noInferIdentity", ReferenceEquals(substitutionNoInferResult, directNoInfer));
        Emit("instantiate.substitution.noInferBase", ReferenceEquals(substitutionNoInferResult!.AsSubstitutionType().BaseType(), instB));
        Emit("instantiate.substitution.noInferConstraint", ReferenceEquals(substitutionNoInferResult.AsSubstitutionType().SubstConstraint(), instChecker.UnknownType));
        Type substitutionGeneric = instChecker.NewSubstitutionType(instA, instC);
        TypeMapper mapperABToCD = Checker.NewTypeMapper([instA, instC], [instB, instD]);
        Type? substitutionGenericResult = instChecker.InstantiateType(substitutionGeneric, mapperABToCD);
        Type directGenericSubstitution = instChecker.GetSubstitutionType(instB, instD);
        Emit("instantiate.substitution.genericIdentity", ReferenceEquals(substitutionGenericResult, directGenericSubstitution));
        Emit("instantiate.substitution.genericBase", ReferenceEquals(substitutionGenericResult!.AsSubstitutionType().BaseType(), instB));
        Emit("instantiate.substitution.genericConstraint", ReferenceEquals(substitutionGenericResult.AsSubstitutionType().SubstConstraint(), instD));
        Emit("substitution.vacuousUnknown", ReferenceEquals(instChecker.GetSubstitutionType(instB, instChecker.UnknownType!), instB));
        Emit("substitution.vacuousSame", ReferenceEquals(instChecker.GetSubstitutionType(instB, instB), instB));
        Emit("substitution.vacuousAnyBase", ReferenceEquals(instChecker.GetSubstitutionType(instChecker.AnyType!, instChecker.StringType!), instChecker.AnyType));
        Emit("substitution.cacheCount", instChecker.SubstitutionTypeCount());

        var instantiationCacheChecker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        instantiationCacheChecker.InitializePrimitiveTypes();
        Type cacheTp = instantiationCacheChecker.NewTypeParameter(null);
        Type cacheTarget = instantiationCacheChecker.NewObjectType(ObjectFlags.Interface, null);
        cacheTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type cacheRef = instantiationCacheChecker.CreateTypeReference(cacheTarget, [cacheTp, cacheTp]);
        TypeMapper cacheMapper = Checker.NewSimpleTypeMapper(cacheTp, instantiationCacheChecker.StringType);
        uint counterBefore = instantiationCacheChecker.TotalInstantiationCount;
        Type cacheResult = instantiationCacheChecker.InstantiateType(cacheRef, cacheMapper)!;
        Emit("cache.totalDelta", instantiationCacheChecker.TotalInstantiationCount - counterBefore);
        Emit("cache.resultArgs",
            ReferenceEquals(instantiationCacheChecker.GetTypeArguments(cacheResult)![0], instantiationCacheChecker.StringType) &&
            ReferenceEquals(instantiationCacheChecker.GetTypeArguments(cacheResult)![1], instantiationCacheChecker.StringType));
        uint counterAfterFirst = instantiationCacheChecker.TotalInstantiationCount;
        _ = instantiationCacheChecker.InstantiateType(cacheRef, cacheMapper);
        Emit("cache.repeatDelta", instantiationCacheChecker.TotalInstantiationCount - counterAfterFirst);
        instantiationCacheChecker.ClearActiveMapperCaches();
        Emit("cache.clearPreservesCount", instantiationCacheChecker.TotalInstantiationCount - counterAfterFirst == 2);

        Type constrainedForMappers = instChecker.NewTypeParameter(Symbol.NewSymbol());
        constrainedForMappers.AsTypeParameter().Constraint = instChecker.StringType;
        Type permissiveInstantiation = instChecker.GetPermissiveInstantiation(constrainedForMappers);
        Emit("instantiate.permissive.wildcard", ReferenceEquals(permissiveInstantiation, instChecker.WildcardType));
        Emit("instantiate.permissive.cached", ReferenceEquals(instChecker.GetPermissiveInstantiation(constrainedForMappers), permissiveInstantiation));
        Emit("instantiate.permissive.primitive", ReferenceEquals(instChecker.GetPermissiveInstantiation(instChecker.StringType!), instChecker.StringType));
        Type restrictiveInstantiation = instChecker.GetRestrictiveInstantiation(constrainedForMappers);
        Emit("instantiate.restrictive.distinct", !ReferenceEquals(restrictiveInstantiation, constrainedForMappers));
        Emit("instantiate.restrictive.typeParameter", (restrictiveInstantiation.Flags() & TypeFlags.TypeParameter) != 0);
        Emit("instantiate.restrictive.symbol", ReferenceEquals(restrictiveInstantiation.Symbol(), constrainedForMappers.Symbol()));
        Emit("instantiate.restrictive.unconstrained", restrictiveInstantiation.AsTypeParameter().Constraint is null);
        Emit("instantiate.restrictive.cached", ReferenceEquals(instChecker.GetRestrictiveInstantiation(constrainedForMappers), restrictiveInstantiation));
        Emit("instantiate.restrictive.resultCached", ReferenceEquals(instChecker.GetRestrictiveInstantiation(restrictiveInstantiation), restrictiveInstantiation));
        Emit("instantiate.restrictive.baseNil", instChecker.GetBaseConstraintOfType(restrictiveInstantiation) is null);
        Type unconstrainedForMappers = instChecker.NewTypeParameter(null);
        Emit("instantiate.restrictive.noConstraint", ReferenceEquals(instChecker.GetRestrictiveInstantiation(unconstrainedForMappers), unconstrainedForMappers));
        Emit("instantiate.restrictive.primitive", ReferenceEquals(instChecker.GetRestrictiveInstantiation(instChecker.StringType!), instChecker.StringType));

        Type genericUnionCheck = instChecker.GetUnionType([constrainedForMappers, instChecker.StringType!]);
        Emit("generic.parameter", instChecker.IsGenericType(constrainedForMappers));
        Emit("generic.string", instChecker.IsGenericType(instChecker.StringType!));
        Emit("generic.union", instChecker.IsGenericType(genericUnionCheck));
        Emit("generic.unionComputed",
            (genericUnionCheck.ObjectFlags() & ObjectFlags.IsGenericTypeComputed) != 0 &&
            (genericUnionCheck.ObjectFlags() & ObjectFlags.IsGenericType) != 0);
        Emit("generic.plainUnion", instChecker.IsGenericType(plainUnion));
        Emit("generic.plainUnionNoFlags",
            (plainUnion.ObjectFlags() & ObjectFlags.IsGenericTypeComputed) != 0 &&
            (plainUnion.ObjectFlags() & ObjectFlags.IsGenericType) == 0);
        Type genericSubstitution = instChecker.NewSubstitutionType(constrainedForMappers, instChecker.StringType!);
        Emit("generic.substitution", instChecker.IsGenericType(genericSubstitution));
        Emit("generic.substitutionFlags",
            (genericSubstitution.ObjectFlags() & ObjectFlags.IsGenericTypeComputed) != 0 &&
            (genericSubstitution.ObjectFlags() & ObjectFlags.IsGenericType) != 0);

        if (!DidPanic(() => _ = instChecker.InstantiateType(
                instChecker.NewSubstitutionType(instA, instChecker.StringType!),
                Checker.NewSimpleTypeMapper(instA, instChecker.NumberType))))
        {
            throw new InvalidDataException("Relation-dependent substitution instantiation must fail explicitly.");
        }

        Type indexForInstantiation = instChecker.NewIndexType(instA, IndexFlags.None);
        if (!DidPanic(() => _ = instChecker.InstantiateType(indexForInstantiation, mapperAString)))
        {
            throw new InvalidDataException("Index type instantiation must fail explicitly until index caching exists.");
        }

        return lines;
    }

    private static bool DidPanic(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static int Sign(int value) => Math.Sign(value);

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
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "utilities.go")))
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
            "tscs-checkertypes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_type_oracle.go")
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

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkertypesoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSTypeOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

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
