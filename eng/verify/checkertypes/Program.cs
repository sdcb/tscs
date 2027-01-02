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
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;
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
                "cross-file, conditional, and mapper ordering, type references, type parameters, " +
                "lazy outer-parameter discovery, " +
                "index/template/conditional instantiation, substitutions, guards, and links.");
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

        var deferredCompare = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        deferredCompare.InitializePrimitiveTypes();
        Type deferredTarget = deferredCompare.NewObjectType(ObjectFlags.Interface, null);
        deferredTarget.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type mapperLitA = deferredCompare.GetStringLiteralType("a");
        Type mapperLitB = deferredCompare.GetStringLiteralType("b");
        Type mapperLitC = deferredCompare.GetStringLiteralType("c");
        TypeMapper simpleAC = Checker.NewSimpleTypeMapper(mapperLitA, mapperLitC);
        TypeMapper simpleBA = Checker.NewSimpleTypeMapper(mapperLitB, mapperLitA);
        TypeMapper simpleAB = Checker.NewSimpleTypeMapper(mapperLitA, mapperLitB);

        var deferredFactory = new NodeFactory();
        Node deferredFileNode1 = deferredFactory.NewSourceFile(default, "first", null, null);
        Node deferredFileNode2 = deferredFactory.NewSourceFile(default, "second", null, null);
        SourceFile deferredFile1 = deferredFileNode1.AsSourceFile();
        SourceFile deferredFile2 = deferredFileNode2.AsSourceFile();
        deferredCompare.FileIndexMap[deferredFile1] = 2;
        deferredCompare.FileIndexMap[deferredFile2] = 7;

        Node deferredNodeEarly = deferredFactory.NewIdentifier("earlyNode");
        deferredNodeEarly.Parent = deferredFileNode1;
        deferredNodeEarly.Loc = new TextRange(10, 19);
        Node deferredNodeLate = deferredFactory.NewIdentifier("lateNode");
        deferredNodeLate.Parent = deferredFileNode1;
        deferredNodeLate.Loc = new TextRange(40, 48);
        Type createdEarlyAtLateNode = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            deferredNodeLate,
            simpleAC,
            null);
        Type createdLateAtEarlyNode = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            deferredNodeEarly,
            simpleBA,
            null);
        Emit("compare.deferred.nodePositionDelta", deferredCompare.CompareTypes(
            createdEarlyAtLateNode,
            createdLateAtEarlyNode));
        Emit("compare.deferred.nodePositionReverseDelta", deferredCompare.CompareTypes(
            createdLateAtEarlyNode,
            createdEarlyAtLateNode));
        Type deferredUnion = deferredCompare.GetUnionTypeEx(
            [createdEarlyAtLateNode, createdLateAtEarlyNode],
            UnionReduction.None,
            null,
            null);
        Type deferredUnionReversed = deferredCompare.GetUnionTypeEx(
            [createdLateAtEarlyNode, createdEarlyAtLateNode],
            UnionReduction.None,
            null,
            null);
        Emit("compare.deferred.unionIdentity", ReferenceEquals(deferredUnion, deferredUnionReversed));
        Emit("compare.deferred.unionCount", deferredUnion.Types()?.Length ?? 0);
        Emit("compare.deferred.unionFirstEarlierNode", ReferenceEquals(
            deferredUnion.Types()![0],
            createdLateAtEarlyNode));
        Emit("compare.deferred.unionSecondLaterNode", ReferenceEquals(
            deferredUnion.Types()![1],
            createdEarlyAtLateNode));
        Emit("compare.deferred.repeatStable",
            Sign(deferredCompare.CompareTypes(createdEarlyAtLateNode, createdLateAtEarlyNode)) == 1 &&
            Sign(deferredCompare.CompareTypes(createdEarlyAtLateNode, createdLateAtEarlyNode)) == 1);

        Type eagerReference = deferredCompare.CreateTypeReference(deferredTarget, [mapperLitA]);
        Emit("compare.deferred.vsEager", Sign(deferredCompare.CompareTypes(
            createdEarlyAtLateNode,
            eagerReference)));
        Emit("compare.deferred.vsEagerReverse", Sign(deferredCompare.CompareTypes(
            eagerReference,
            createdEarlyAtLateNode)));

        Node crossNodeFile1 = deferredFactory.NewIdentifier("crossFileFirst");
        crossNodeFile1.Parent = deferredFileNode1;
        crossNodeFile1.Loc = new TextRange(100, 114);
        Node crossNodeFile2 = deferredFactory.NewIdentifier("crossFileSecond");
        crossNodeFile2.Parent = deferredFileNode2;
        crossNodeFile2.Loc = new TextRange(5, 20);
        Type crossReferenceFile1 = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            crossNodeFile1,
            simpleBA,
            null);
        Type crossReferenceFile2 = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            crossNodeFile2,
            simpleAC,
            null);
        Emit("compare.deferred.crossFileIndexDelta", deferredCompare.CompareTypes(
            crossReferenceFile1,
            crossReferenceFile2));
        Emit("compare.deferred.crossFileIndexReverseDelta", deferredCompare.CompareTypes(
            crossReferenceFile2,
            crossReferenceFile1));
        Type crossUnion = deferredCompare.GetUnionTypeEx(
            [crossReferenceFile2, crossReferenceFile1],
            UnionReduction.None,
            null,
            null);
        Type crossUnionReversed = deferredCompare.GetUnionTypeEx(
            [crossReferenceFile1, crossReferenceFile2],
            UnionReduction.None,
            null,
            null);
        Emit("compare.deferred.crossFileUnionIdentity", ReferenceEquals(crossUnion, crossUnionReversed));
        Emit("compare.deferred.crossFileUnionFirst", ReferenceEquals(
            crossUnion.Types()![0],
            crossReferenceFile1));
        Emit("compare.deferred.crossFileUnionSecond", ReferenceEquals(
            crossUnion.Types()![1],
            crossReferenceFile2));

        Node nestedParent1 = deferredFactory.NewIdentifier("nestedParentFirst");
        nestedParent1.Parent = deferredFileNode1;
        Node nestedParent2 = deferredFactory.NewIdentifier("nestedParentSecond");
        nestedParent2.Parent = deferredFileNode1;
        Node nestedNodeEarly = deferredFactory.NewIdentifier("nestedEarly");
        nestedNodeEarly.Parent = nestedParent1;
        nestedNodeEarly.Loc = new TextRange(20, 31);
        Node nestedNodeLate = deferredFactory.NewIdentifier("nestedLate");
        nestedNodeLate.Parent = nestedParent2;
        nestedNodeLate.Loc = new TextRange(80, 90);
        Type nestedReferenceEarly = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            nestedNodeEarly,
            simpleBA,
            null);
        Type nestedReferenceLate = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            nestedNodeLate,
            simpleAC,
            null);
        Emit("compare.deferred.sameFileNestedParentDelta", deferredCompare.CompareTypes(
            nestedReferenceEarly,
            nestedReferenceLate));
        Emit("compare.deferred.sameFileNestedParentReverseDelta", deferredCompare.CompareTypes(
            nestedReferenceLate,
            nestedReferenceEarly));

        var unindexedDeferred = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        unindexedDeferred.InitializePrimitiveTypes();
        Type unindexedTarget = unindexedDeferred.NewObjectType(ObjectFlags.Interface, null);
        Type unindexedFirst = unindexedDeferred.CreateDeferredTypeReference(
            unindexedTarget,
            crossNodeFile1,
            null,
            null);
        Type unindexedSecond = unindexedDeferred.CreateDeferredTypeReference(
            unindexedTarget,
            crossNodeFile2,
            null,
            null);
        Emit("compare.deferred.unindexedFilesIdOrder", Sign(unindexedDeferred.CompareTypes(
            unindexedFirst,
            unindexedSecond)));
        Emit("compare.deferred.unindexedFilesReverseOrder", Sign(unindexedDeferred.CompareTypes(
            unindexedSecond,
            unindexedFirst)));

        Node sharedMapperNode = deferredFactory.NewIdentifier("sharedMapperNode");
        sharedMapperNode.Parent = deferredFileNode1;
        sharedMapperNode.Loc = new TextRange(12, 28);
        Type noMapperFirst = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            null,
            null);
        Type mapperACReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            simpleAC,
            null);
        Type noMapperSecond = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            null,
            null);
        Emit("compare.mapper.nonNilBeforeNil", Sign(deferredCompare.CompareTypes(
            mapperACReference,
            noMapperFirst)));
        Emit("compare.mapper.nonNilBeforeNilReverse", Sign(deferredCompare.CompareTypes(
            noMapperFirst,
            mapperACReference)));
        Emit("compare.mapper.bothNilIdOrder", Sign(deferredCompare.CompareTypes(
            noMapperFirst,
            noMapperSecond)));
        Emit("compare.mapper.bothNilReverseOrder", Sign(deferredCompare.CompareTypes(
            noMapperSecond,
            noMapperFirst)));

        Type simpleACReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            simpleAC,
            null);
        Type simpleBAReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            simpleBA,
            null);
        Type simpleABReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            simpleAB,
            null);
        Emit("compare.mapper.simpleSourceOrder", Sign(deferredCompare.CompareTypes(
            simpleACReference,
            simpleBAReference)));
        Emit("compare.mapper.simpleSourceReverse", Sign(deferredCompare.CompareTypes(
            simpleBAReference,
            simpleACReference)));
        Emit("compare.mapper.simpleTargetOrder", Sign(deferredCompare.CompareTypes(
            simpleABReference,
            simpleACReference)));
        Emit("compare.mapper.simpleTargetReverse", Sign(deferredCompare.CompareTypes(
            simpleACReference,
            simpleABReference)));
        Type simpleNullSourceReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewSimpleTypeMapper(null, mapperLitA),
            null);
        Type simpleNullTargetReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewSimpleTypeMapper(mapperLitA, null),
            null);
        Emit("compare.mapper.simpleNullSourceOrder", Sign(deferredCompare.CompareTypes(
            simpleNullSourceReference,
            simpleBAReference)));
        Emit("compare.mapper.simpleNullTargetOrder", Sign(deferredCompare.CompareTypes(
            simpleNullTargetReference,
            simpleABReference)));

        TypeMapper arraySourceA = Checker.NewArrayTypeMapper(
            [mapperLitA, mapperLitC],
            [mapperLitC]);
        TypeMapper arraySourceB = Checker.NewArrayTypeMapper(
            [mapperLitB, mapperLitA],
            [mapperLitA]);
        TypeMapper arrayTargetB = Checker.NewArrayTypeMapper(
            [mapperLitA, mapperLitC],
            [mapperLitB]);
        TypeMapper arrayTargetC = Checker.NewArrayTypeMapper(
            [mapperLitA, mapperLitC],
            [mapperLitC]);
        Type arraySourceAReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, arraySourceA, null);
        Type arraySourceBReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, arraySourceB, null);
        Type arrayTargetBReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, arrayTargetB, null);
        Type arrayTargetCReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, arrayTargetC, null);
        Emit("compare.mapper.arraySourceOrder", Sign(deferredCompare.CompareTypes(
            arraySourceAReference,
            arraySourceBReference)));
        Emit("compare.mapper.arraySourceReverse", Sign(deferredCompare.CompareTypes(
            arraySourceBReference,
            arraySourceAReference)));
        Emit("compare.mapper.arrayTargetOrder", Sign(deferredCompare.CompareTypes(
            arrayTargetBReference,
            arrayTargetCReference)));
        Emit("compare.mapper.arrayTargetReverse", Sign(deferredCompare.CompareTypes(
            arrayTargetCReference,
            arrayTargetBReference)));
        Type arrayLengthShortReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewArrayTypeMapper([mapperLitA], [mapperLitB]),
            null);
        Type arrayLengthLongReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewArrayTypeMapper(
                [mapperLitA, mapperLitA],
                [mapperLitB, mapperLitB]),
            null);
        Emit("compare.mapper.arrayLengthOrder", Sign(deferredCompare.CompareTypes(
            arrayLengthShortReference,
            arrayLengthLongReference)));
        Type arrayNilReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewArrayTypeMapper(null, null),
            null);
        Type arrayEmptyReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewArrayTypeMapper([], []),
            null);
        Emit("compare.mapper.arrayNilEmptyIdOrder", Sign(deferredCompare.CompareTypes(
            arrayNilReference,
            arrayEmptyReference)));
        Emit("compare.mapper.arrayNilEmptyReverseOrder", Sign(deferredCompare.CompareTypes(
            arrayEmptyReference,
            arrayNilReference)));

        TypeMapper mergedSourceA = Checker.NewMergedTypeMapper(simpleAC, arrayTargetB);
        TypeMapper mergedSourceB = Checker.NewMergedTypeMapper(simpleBA, arrayTargetC);
        TypeMapper mergedSecondB = Checker.NewMergedTypeMapper(simpleAC, arrayTargetB);
        TypeMapper mergedSecondC = Checker.NewMergedTypeMapper(simpleAC, arrayTargetC);
        TypeMapper mergedNilFirst = Checker.NewMergedTypeMapper(null, arrayTargetB);
        TypeMapper mergedNonNilFirst = Checker.NewMergedTypeMapper(simpleAC, arrayTargetB);
        Type mergedSourceAReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedSourceA, null);
        Type mergedSourceBReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedSourceB, null);
        Type mergedSecondBReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedSecondB, null);
        Type mergedSecondCReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedSecondC, null);
        Type mergedNilFirstReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedNilFirst, null);
        Type mergedNonNilFirstReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, mergedNonNilFirst, null);
        Emit("compare.mapper.mergedFirstOrder", Sign(deferredCompare.CompareTypes(
            mergedSourceAReference,
            mergedSourceBReference)));
        Emit("compare.mapper.mergedFirstReverse", Sign(deferredCompare.CompareTypes(
            mergedSourceBReference,
            mergedSourceAReference)));
        Emit("compare.mapper.mergedSecondOrder", Sign(deferredCompare.CompareTypes(
            mergedSecondBReference,
            mergedSecondCReference)));
        Emit("compare.mapper.mergedSecondReverse", Sign(deferredCompare.CompareTypes(
            mergedSecondCReference,
            mergedSecondBReference)));
        Emit("compare.mapper.mergedNilFirstOrder", Sign(deferredCompare.CompareTypes(
            mergedNilFirstReference,
            mergedNonNilFirstReference)));
        Emit("compare.mapper.mergedNilFirstReverse", Sign(deferredCompare.CompareTypes(
            mergedNonNilFirstReference,
            mergedNilFirstReference)));
        Emit("compare.mapper.kindSimpleMinusMerged", deferredCompare.CompareTypes(
            simpleACReference,
            mergedNilFirstReference));
        Emit("compare.mapper.kindSimpleMinusMergedReverse", deferredCompare.CompareTypes(
            mergedNilFirstReference,
            simpleACReference));

        Type unknownMapperReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            new TypeMapper(),
            null);
        Type inferenceMapperReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            new TypeMapper(TypeMapperKind.Inference),
            null);
        Emit("compare.mapper.unknownBeforeSimple", Sign(deferredCompare.CompareTypes(
            unknownMapperReference,
            simpleACReference)));
        Emit("compare.mapper.inferenceBeforeSimple", Sign(deferredCompare.CompareTypes(
            inferenceMapperReference,
            simpleACReference)));
        Emit("compare.mapper.unknownInferenceIdOrder", Sign(deferredCompare.CompareTypes(
            unknownMapperReference,
            inferenceMapperReference)));
        Emit("compare.mapper.unknownInferenceReverse", Sign(deferredCompare.CompareTypes(
            inferenceMapperReference,
            unknownMapperReference)));

        int deferredMapperCalls = 0;
        TypeMapper orderDeferredMapper = Checker.NewDeferredTypeMapper(
            [mapperLitA],
            new Func<Type?>?[]
            {
                () =>
                {
                    deferredMapperCalls++;
                    return mapperLitC;
                },
            });
        Type deferredMapperReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget, sharedMapperNode, orderDeferredMapper, null);
        Type arraySingleReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewArrayToSingleTypeMapper([mapperLitA], mapperLitB),
            null);
        Emit("compare.mapper.deferredArraySingleIdOrder", Sign(deferredCompare.CompareTypes(
            deferredMapperReference,
            arraySingleReference)));
        Emit("compare.mapper.deferredArraySingleReverse", Sign(deferredCompare.CompareTypes(
            arraySingleReference,
            deferredMapperReference)));

        int functionMapperCalls = 0;
        Type functionMapperReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewFunctionTypeMapper(_ =>
            {
                functionMapperCalls++;
                return mapperLitC;
            }),
            null);
        Type compositeMapperReference = deferredCompare.CreateDeferredTypeReference(
            deferredTarget,
            sharedMapperNode,
            Checker.NewCompositeTypeMapper(deferredCompare, simpleAC, null),
            null);
        Emit("compare.mapper.functionCompositeIdOrder", Sign(deferredCompare.CompareTypes(
            functionMapperReference,
            compositeMapperReference)));
        Emit("compare.mapper.functionCompositeReverse", Sign(deferredCompare.CompareTypes(
            compositeMapperReference,
            functionMapperReference)));

        Type stableDeferredUnion = deferredCompare.GetUnionTypeEx(
            [arraySingleReference, deferredMapperReference],
            UnionReduction.None,
            null,
            null);
        Type stableDeferredUnionReversed = deferredCompare.GetUnionTypeEx(
            [deferredMapperReference, arraySingleReference],
            UnionReduction.None,
            null,
            null);
        Type stableDeferredUnionRepeat = deferredCompare.GetUnionTypeEx(
            [arraySingleReference, deferredMapperReference],
            UnionReduction.None,
            null,
            null);
        Emit("compare.mapper.stableUnionIdentity", ReferenceEquals(
            stableDeferredUnion,
            stableDeferredUnionReversed));
        Emit("compare.mapper.stableUnionRepeatIdentity", ReferenceEquals(
            stableDeferredUnion,
            stableDeferredUnionRepeat));
        Emit("compare.mapper.stableUnionCount", stableDeferredUnion.Types()?.Length ?? 0);
        Emit("compare.mapper.stableUnionFirstLowerId", ReferenceEquals(
            stableDeferredUnion.Types()![0],
            deferredMapperReference));
        Emit("compare.mapper.stableUnionSecondHigherId", ReferenceEquals(
            stableDeferredUnion.Types()![1],
            arraySingleReference));
        Emit("compare.mapper.lazyDeferredCalls", deferredMapperCalls);
        Emit("compare.mapper.lazyFunctionCalls", functionMapperCalls);

        ConditionalTypeNode conditionalSharedNode = NodeCasts.AsConditionalTypeNode(
            deferredFactory.NewConditionalTypeNode(null, null, null, null));
        conditionalSharedNode.Parent = deferredFileNode1;
        conditionalSharedNode.Loc = new TextRange(50, 51);
        var conditionalSharedRoot = new ConditionalRoot
        {
            NodeData = conditionalSharedNode,
            CheckTypeData = mapperLitA,
            ExtendsTypeData = mapperLitB,
        };
        Type conditionalSharedNilFirst = deferredCompare.NewConditionalType(
            conditionalSharedRoot, null, null);
        Type conditionalSharedNilSecond = deferredCompare.NewConditionalType(
            conditionalSharedRoot, null, null);
        Type conditionalSharedBA = deferredCompare.NewConditionalType(
            conditionalSharedRoot, simpleBA, null);
        Type conditionalSharedAC = deferredCompare.NewConditionalType(
            conditionalSharedRoot, simpleAC, null);
        Emit("compare.conditional.mapperOrder", Sign(deferredCompare.CompareTypes(
            conditionalSharedAC,
            conditionalSharedBA)));
        Emit("compare.conditional.mapperReverse", Sign(deferredCompare.CompareTypes(
            conditionalSharedBA,
            conditionalSharedAC)));
        Emit("compare.conditional.nonNilBeforeNil", Sign(deferredCompare.CompareTypes(
            conditionalSharedAC,
            conditionalSharedNilFirst)));
        Emit("compare.conditional.nonNilBeforeNilReverse", Sign(deferredCompare.CompareTypes(
            conditionalSharedNilFirst,
            conditionalSharedAC)));
        Emit("compare.conditional.sameNodeNilIdOrder", Sign(deferredCompare.CompareTypes(
            conditionalSharedNilFirst,
            conditionalSharedNilSecond)));
        Emit("compare.conditional.sameNodeNilReverse", Sign(deferredCompare.CompareTypes(
            conditionalSharedNilSecond,
            conditionalSharedNilFirst)));

        ConditionalTypeNode conditionalEarlyNode = NodeCasts.AsConditionalTypeNode(
            deferredFactory.NewConditionalTypeNode(null, null, null, null));
        conditionalEarlyNode.Parent = deferredFileNode1;
        conditionalEarlyNode.Loc = new TextRange(30, 31);
        var conditionalEarlyRoot = new ConditionalRoot
        {
            NodeData = conditionalEarlyNode,
            CheckTypeData = mapperLitA,
            ExtendsTypeData = mapperLitB,
        };
        ConditionalTypeNode conditionalLateNode = NodeCasts.AsConditionalTypeNode(
            deferredFactory.NewConditionalTypeNode(null, null, null, null));
        conditionalLateNode.Parent = deferredFileNode1;
        conditionalLateNode.Loc = new TextRange(70, 71);
        var conditionalLateRoot = new ConditionalRoot
        {
            NodeData = conditionalLateNode,
            CheckTypeData = mapperLitA,
            ExtendsTypeData = mapperLitB,
        };
        Type conditionalLate = deferredCompare.NewConditionalType(
            conditionalLateRoot, simpleAC, null);
        Type conditionalEarly = deferredCompare.NewConditionalType(
            conditionalEarlyRoot, simpleBA, null);
        Emit("compare.conditional.nodePositionDelta", deferredCompare.CompareTypes(
            conditionalEarly,
            conditionalLate));
        Emit("compare.conditional.nodePositionReverseDelta", deferredCompare.CompareTypes(
            conditionalLate,
            conditionalEarly));
        Type conditionalUnion = deferredCompare.GetUnionTypeEx(
            [conditionalLate, conditionalEarly],
            UnionReduction.None,
            null,
            null);
        Type conditionalUnionReversed = deferredCompare.GetUnionTypeEx(
            [conditionalEarly, conditionalLate],
            UnionReduction.None,
            null,
            null);
        Emit("compare.conditional.unionIdentity", ReferenceEquals(
            conditionalUnion,
            conditionalUnionReversed));
        Emit("compare.conditional.unionCount", conditionalUnion.Types()?.Length ?? 0);
        Emit("compare.conditional.unionFirstEarlierNode", ReferenceEquals(
            conditionalUnion.Types()![0],
            conditionalEarly));
        Emit("compare.conditional.unionSecondLaterNode", ReferenceEquals(
            conditionalUnion.Types()![1],
            conditionalLate));

        ConditionalTypeNode conditionalFile1Node = NodeCasts.AsConditionalTypeNode(
            deferredFactory.NewConditionalTypeNode(null, null, null, null));
        conditionalFile1Node.Parent = deferredFileNode1;
        conditionalFile1Node.Loc = new TextRange(100, 101);
        var conditionalFile1Root = new ConditionalRoot
        {
            NodeData = conditionalFile1Node,
            CheckTypeData = mapperLitA,
            ExtendsTypeData = mapperLitB,
        };
        ConditionalTypeNode conditionalFile2Node = NodeCasts.AsConditionalTypeNode(
            deferredFactory.NewConditionalTypeNode(null, null, null, null));
        conditionalFile2Node.Parent = deferredFileNode2;
        conditionalFile2Node.Loc = new TextRange(5, 6);
        var conditionalFile2Root = new ConditionalRoot
        {
            NodeData = conditionalFile2Node,
            CheckTypeData = mapperLitA,
            ExtendsTypeData = mapperLitB,
        };
        Type conditionalFile2 = deferredCompare.NewConditionalType(
            conditionalFile2Root, simpleAC, null);
        Type conditionalFile1 = deferredCompare.NewConditionalType(
            conditionalFile1Root, simpleBA, null);
        Emit("compare.conditional.crossFileIndexDelta", deferredCompare.CompareTypes(
            conditionalFile1,
            conditionalFile2));
        Emit("compare.conditional.crossFileIndexReverseDelta", deferredCompare.CompareTypes(
            conditionalFile2,
            conditionalFile1));

        var comparisonFactory = new NodeFactory();
        SourceFile comparisonFileA = comparisonFactory.NewSourceFile(
            default,
            string.Empty,
            null,
            null).AsSourceFile();
        SourceFile comparisonFileB = comparisonFactory.NewSourceFile(
            default,
            string.Empty,
            null,
            null).AsSourceFile();
        Node comparisonDeclarationA = comparisonFactory.NewIdentifier("crossFileA");
        comparisonDeclarationA.Parent = comparisonFileA;
        comparisonDeclarationA.Loc = new TextRange(100, 106);
        Node comparisonDeclarationB = comparisonFactory.NewIdentifier("crossFileB");
        comparisonDeclarationB.Parent = comparisonFileB;
        comparisonDeclarationB.Loc = new TextRange(5, 11);
        Symbol comparisonSymbolA = literals.NewSymbol(SymbolFlags.Interface, "CrossA");
        comparisonSymbolA.SetDeclarations([comparisonDeclarationA]);
        Symbol comparisonSymbolB = literals.NewSymbol(SymbolFlags.Interface, "CrossB");
        comparisonSymbolB.SetDeclarations([comparisonDeclarationB]);
        Type comparisonTypeA = literals.NewObjectType(ObjectFlags.Interface, comparisonSymbolA);
        Type comparisonTypeB = literals.NewObjectType(ObjectFlags.Interface, comparisonSymbolB);
        literals.FileIndexMap = new Dictionary<SourceFile, int>(ReferenceEqualityComparer.Instance)
        {
            [comparisonFileA] = 0,
            [comparisonFileB] = 1,
        };
        Emit("compare.crossFile.forward", Sign(literals.CompareTypes(comparisonTypeA, comparisonTypeB)));
        Emit("compare.crossFile.reverse", Sign(literals.CompareTypes(comparisonTypeB, comparisonTypeA)));
        literals.FileIndexMap[comparisonFileA] = 1;
        literals.FileIndexMap[comparisonFileB] = 0;
        Emit("compare.crossFile.swappedForward", Sign(literals.CompareTypes(comparisonTypeA, comparisonTypeB)));
        Emit("compare.crossFile.swappedReverse", Sign(literals.CompareTypes(comparisonTypeB, comparisonTypeA)));
        literals.FileIndexMap.Clear();
        Emit("compare.crossFile.missingIndexByName", Sign(literals.CompareTypes(comparisonTypeA, comparisonTypeB)));
        Emit("compare.crossFile.missingIndexReverse", Sign(literals.CompareTypes(comparisonTypeB, comparisonTypeA)));

        Node comparisonSiblingA = comparisonFactory.NewIdentifier("siblingA");
        comparisonSiblingA.Parent = comparisonFileB;
        comparisonSiblingA.Loc = new TextRange(40, 47);
        Node comparisonSiblingB = comparisonFactory.NewIdentifier("siblingB");
        comparisonSiblingB.Parent = comparisonFileB;
        comparisonSiblingB.Loc = new TextRange(5, 12);
        Symbol comparisonSiblingSymbolA = literals.NewSymbol(SymbolFlags.Interface, "SiblingA");
        comparisonSiblingSymbolA.SetDeclarations([comparisonSiblingA]);
        Symbol comparisonSiblingSymbolB = literals.NewSymbol(SymbolFlags.Interface, "SiblingB");
        comparisonSiblingSymbolB.SetDeclarations([comparisonSiblingB]);
        Type comparisonSiblingTypeA = literals.NewObjectType(ObjectFlags.Interface, comparisonSiblingSymbolA);
        Type comparisonSiblingTypeB = literals.NewObjectType(ObjectFlags.Interface, comparisonSiblingSymbolB);
        Emit("compare.sameParent.position", Sign(literals.CompareTypes(comparisonSiblingTypeA, comparisonSiblingTypeB)));
        Emit("compare.sameParent.positionReverse", Sign(literals.CompareTypes(comparisonSiblingTypeB, comparisonSiblingTypeA)));

        literals.FileIndexMap[comparisonFileA] = 0;
        literals.FileIndexMap[comparisonFileB] = 1;
        Node deferredNodeA = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("Deferred"),
            null);
        deferredNodeA.Parent = comparisonFileA;
        deferredNodeA.Loc = new TextRange(20, 29);
        Node deferredNodeB = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("Deferred"),
            null);
        deferredNodeB.Parent = comparisonFileB;
        deferredNodeB.Loc = new TextRange(10, 19);
        Symbol deferredTargetSymbol = literals.NewSymbol(SymbolFlags.Interface, "DeferredTarget");
        Type comparisonDeferredTarget = literals.NewObjectType(
            ObjectFlags.Interface,
            deferredTargetSymbol);
        Type deferredReferenceA = literals.NewObjectType(ObjectFlags.Reference, deferredTargetSymbol);
        TypeReference deferredReferenceDataA = deferredReferenceA.AsTypeReference()!;
        deferredReferenceDataA.TargetData = comparisonDeferredTarget;
        deferredReferenceDataA.Node = deferredNodeA;
        Type deferredReferenceB = literals.NewObjectType(ObjectFlags.Reference, deferredTargetSymbol);
        TypeReference deferredReferenceDataB = deferredReferenceB.AsTypeReference()!;
        deferredReferenceDataB.TargetData = comparisonDeferredTarget;
        deferredReferenceDataB.Node = deferredNodeB;
        Emit("compare.deferred.nodeForward", Sign(literals.CompareTypes(deferredReferenceA, deferredReferenceB)));
        Emit("compare.deferred.nodeReverse", Sign(literals.CompareTypes(deferredReferenceB, deferredReferenceA)));

        Type deferredMappedA = literals.NewObjectType(ObjectFlags.Reference, deferredTargetSymbol);
        TypeReference deferredMappedDataA = deferredMappedA.AsTypeReference()!;
        deferredMappedDataA.TargetData = comparisonDeferredTarget;
        deferredMappedDataA.Node = deferredNodeA;
        deferredMappedDataA.Mapper = Checker.NewSimpleTypeMapper(literals.StringType!, literals.NumberType!);
        Type deferredMappedB = literals.NewObjectType(ObjectFlags.Reference, deferredTargetSymbol);
        TypeReference deferredMappedDataB = deferredMappedB.AsTypeReference()!;
        deferredMappedDataB.TargetData = comparisonDeferredTarget;
        deferredMappedDataB.Node = deferredNodeA;
        deferredMappedDataB.Mapper = Checker.NewSimpleTypeMapper(literals.StringType!, literals.StringType!);
        Type deferredUnmapped = literals.NewObjectType(ObjectFlags.Reference, deferredTargetSymbol);
        TypeReference deferredUnmappedData = deferredUnmapped.AsTypeReference()!;
        deferredUnmappedData.TargetData = comparisonDeferredTarget;
        deferredUnmappedData.Node = deferredNodeA;
        Emit("compare.deferred.mapperForward", Sign(literals.CompareTypes(deferredMappedA, deferredMappedB)));
        Emit("compare.deferred.mapperReverse", Sign(literals.CompareTypes(deferredMappedB, deferredMappedA)));
        Emit("compare.deferred.mapperNilForward", Sign(literals.CompareTypes(deferredUnmapped, deferredMappedA)));
        Emit("compare.deferred.mapperNilReverse", Sign(literals.CompareTypes(deferredMappedA, deferredUnmapped)));

        Node conditionalCompareCheck = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("T"),
            null);
        Node conditionalCompareExtends = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("U"),
            null);
        Node conditionalCompareTrue = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("X"),
            null);
        Node conditionalCompareFalse = comparisonFactory.NewTypeReferenceNode(
            comparisonFactory.NewIdentifier("Y"),
            null);
        ConditionalTypeNode conditionalCompareNodeA = NodeCasts.AsConditionalTypeNode(
            comparisonFactory.NewConditionalTypeNode(
                conditionalCompareCheck,
                conditionalCompareExtends,
                conditionalCompareTrue,
                conditionalCompareFalse));
        conditionalCompareNodeA.Parent = comparisonFileA;
        conditionalCompareNodeA.Loc = new TextRange(30, 40);
        ConditionalTypeNode conditionalCompareNodeB = NodeCasts.AsConditionalTypeNode(
            comparisonFactory.NewConditionalTypeNode(
                conditionalCompareCheck,
                conditionalCompareExtends,
                conditionalCompareTrue,
                conditionalCompareFalse));
        conditionalCompareNodeB.Parent = comparisonFileB;
        conditionalCompareNodeB.Loc = new TextRange(2, 12);
        var conditionalCompareRootA = new ConditionalRoot
        {
            NodeData = conditionalCompareNodeA,
            CheckTypeData = literals.StringType!,
            ExtendsTypeData = literals.NumberType!,
        };
        var conditionalCompareRootB = new ConditionalRoot
        {
            NodeData = conditionalCompareNodeB,
            CheckTypeData = literals.StringType!,
            ExtendsTypeData = literals.NumberType!,
        };
        Type conditionalCompareA = literals.NewConditionalType(
            conditionalCompareRootA,
            mapper: null,
            combinedMapper: null);
        Type conditionalCompareB = literals.NewConditionalType(
            conditionalCompareRootB,
            mapper: null,
            combinedMapper: null);
        Emit("compare.conditional.rootForward", Sign(literals.CompareTypes(conditionalCompareA, conditionalCompareB)));
        Emit("compare.conditional.rootReverse", Sign(literals.CompareTypes(conditionalCompareB, conditionalCompareA)));
        Type conditionalMappedA = literals.NewConditionalType(
            conditionalCompareRootA,
            Checker.NewSimpleTypeMapper(literals.StringType!, literals.NumberType!),
            combinedMapper: null);
        Type conditionalMappedB = literals.NewConditionalType(
            conditionalCompareRootA,
            Checker.NewSimpleTypeMapper(literals.StringType!, literals.StringType!),
            combinedMapper: null);
        Emit("compare.conditional.mapperForward", Sign(literals.CompareTypes(conditionalMappedA, conditionalMappedB)));
        Emit("compare.conditional.mapperReverse", Sign(literals.CompareTypes(conditionalMappedB, conditionalMappedA)));

        Node expressionDeclaration = comparisonFactory.NewIdentifier("expressionDeclaration");
        expressionDeclaration.Parent = comparisonFileA;
        expressionDeclaration.Loc = new TextRange(60, 69);
        Node expressionNodeA = comparisonFactory.NewIdentifier("expressionA");
        expressionNodeA.Parent = comparisonFileA;
        expressionNodeA.Loc = new TextRange(70, 75);
        Node expressionNodeB = comparisonFactory.NewIdentifier("expressionB");
        expressionNodeB.Parent = comparisonFileB;
        expressionNodeB.Loc = new TextRange(2, 7);
        Symbol expressionSymbolA = literals.NewSymbol(SymbolFlags.TypeLiteral, "ExpressionA");
        expressionSymbolA.SetDeclarations([expressionDeclaration]);
        Symbol expressionSymbolB = literals.NewSymbol(SymbolFlags.TypeLiteral, "ExpressionB");
        expressionSymbolB.SetDeclarations([expressionDeclaration]);
        Type expressionTypeA = literals.NewObjectType(ObjectFlags.InstantiationExpressionType, expressionSymbolA);
        expressionTypeA.AsInstantiationExpressionType().Node = expressionNodeA;
        Type expressionTypeB = literals.NewObjectType(ObjectFlags.InstantiationExpressionType, expressionSymbolB);
        expressionTypeB.AsInstantiationExpressionType().Node = expressionNodeB;
        Emit("compare.instantiationExpression.nodeForward", Sign(literals.CompareTypes(expressionTypeA, expressionTypeB)));
        Emit("compare.instantiationExpression.nodeReverse", Sign(literals.CompareTypes(expressionTypeB, expressionTypeA)));

        Type reverseMappedA = literals.NewObjectType(ObjectFlags.ReverseMapped, null);
        ReverseMappedType reverseMappedDataA = reverseMappedA.AsReverseMappedType();
        reverseMappedDataA.Source = literals.StringType;
        reverseMappedDataA.MappedType = literals.NumberType;
        reverseMappedDataA.ConstraintType = literals.StringType;
        Type reverseMappedB = literals.NewObjectType(ObjectFlags.ReverseMapped, null);
        ReverseMappedType reverseMappedDataB = reverseMappedB.AsReverseMappedType();
        reverseMappedDataB.Source = literals.StringType;
        reverseMappedDataB.MappedType = literals.StringType;
        reverseMappedDataB.ConstraintType = literals.NumberType;
        Emit("compare.reverseMapped.forward", Sign(literals.CompareTypes(reverseMappedA, reverseMappedB)));
        Emit("compare.reverseMapped.reverse", Sign(literals.CompareTypes(reverseMappedB, reverseMappedA)));

        Type mappedCompareA = literals.NewObjectType(ObjectFlags.Mapped, null);
        mappedCompareA.AsObjectType()!.Mapper = Checker.NewCompositeTypeMapper(
            literals,
            null,
            Checker.NewSimpleTypeMapper(literals.StringType!, literals.NumberType!));
        Type mappedCompareB = literals.NewObjectType(ObjectFlags.Mapped, null);
        mappedCompareB.AsObjectType()!.Mapper = Checker.NewCompositeTypeMapper(
            literals,
            null,
            Checker.NewSimpleTypeMapper(literals.StringType!, literals.StringType!));
        Emit("compare.mapped.effectiveMapperForward", Sign(literals.CompareTypes(mappedCompareA, mappedCompareB)));
        Emit("compare.mapped.effectiveMapperReverse", Sign(literals.CompareTypes(mappedCompareB, mappedCompareA)));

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
        Type objectIntersection = intersections.GetIntersectionType([objectForIntersection, interSA]);
        Emit("inter.object.unresolvedCount", objectIntersection.Types()?.Length ?? -1);
        Emit("inter.object.unresolvedFirst", ReferenceEquals(objectIntersection.Types()?[0], objectForIntersection));
        Emit("inter.object.unresolvedSecond", ReferenceEquals(objectIntersection.Types()?[1], interSA));
        Emit("inter.object.unresolvedFlags", (uint)objectIntersection.ObjectFlags());

        Type emptyObjectForIntersection = intersections.NewObjectType(ObjectFlags.Anonymous, null);
        emptyObjectForIntersection.ObjectFlagsValue |= ObjectFlags.MembersResolved;
        Type emptyObjectIntersection = intersections.GetIntersectionType([emptyObjectForIntersection, interSA]);
        Emit("inter.object.emptySupertypeReduction", ReferenceEquals(emptyObjectIntersection, interSA));

        Type unconstrainedTypeParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        Type unconstrainedIntersection = intersections.GetIntersectionType([unconstrainedTypeParameter, intersections.StringType!]);
        Emit("inter.typeVar.unconstrainedCount", unconstrainedIntersection.Types()?.Length ?? -1);
        Emit("inter.typeVar.unconstrainedFirst", ReferenceEquals(unconstrainedIntersection.Types()?[0], unconstrainedTypeParameter));
        Emit("inter.typeVar.unconstrainedFlags", (uint)unconstrainedIntersection.ObjectFlags());
        Type unconstrainedEmptyObjectIntersection = intersections.GetIntersectionType(
            [unconstrainedTypeParameter, emptyObjectForIntersection]);
        Emit("inter.typeVar.emptyObjectCount", unconstrainedEmptyObjectIntersection.Types()?.Length ?? -1);
        Emit("inter.typeVar.emptyObjectSecond", ReferenceEquals(unconstrainedEmptyObjectIntersection.Types()?[1], emptyObjectForIntersection));

        Type literalConstrainedParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        literalConstrainedParameter.AsTypeParameter().Constraint = interSA;
        Emit("inter.typeVar.literalString", ReferenceEquals(
            intersections.GetIntersectionType([literalConstrainedParameter, intersections.StringType!]),
            literalConstrainedParameter));
        Emit("inter.typeVar.stringLiteralReversed", ReferenceEquals(
            intersections.GetIntersectionType([intersections.StringType!, literalConstrainedParameter]),
            literalConstrainedParameter));
        Emit("inter.typeVar.literalSame", ReferenceEquals(
            intersections.GetIntersectionType([literalConstrainedParameter, interSA]),
            literalConstrainedParameter));
        Emit("inter.typeVar.literalConflict", ReferenceEquals(
            intersections.GetIntersectionType([literalConstrainedParameter, interSB]),
            intersections.NeverType));
        Emit("inter.typeVar.literalNumberConflict", ReferenceEquals(
            intersections.GetIntersectionType([literalConstrainedParameter, intersections.NumberType!]),
            intersections.NeverType));

        Type noConstraintReduction = intersections.GetIntersectionTypeEx(
            [literalConstrainedParameter, intersections.StringType!],
            IntersectionFlags.NoConstraintReduction,
            null);
        Emit("inter.typeVar.noConstraintCount", noConstraintReduction.Types()?.Length ?? -1);
        Emit("inter.typeVar.noConstraintFlags", (uint)noConstraintReduction.ObjectFlags());

        Type choiceConstraint = intersections.GetUnionType([interSA, interSB]);
        Type choiceParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        choiceParameter.AsTypeParameter().Constraint = choiceConstraint;
        Emit("inter.typeVar.choiceString", ReferenceEquals(
            intersections.GetIntersectionType([choiceParameter, intersections.StringType!]),
            choiceParameter));
        Type choiceAndLiteral = intersections.GetIntersectionType([choiceParameter, interSA]);
        TypeKind choiceFlags = choiceAndLiteral.Kind();
        Emit("inter.typeVar.choiceConstrainedKind", (byte)choiceFlags);
        Emit("inter.typeVar.choiceConstrainedCount", choiceAndLiteral.Types()?.Length ?? -1);
        Emit("inter.typeVar.choiceConstrainedFlags", (uint)choiceAndLiteral.ObjectFlags());
        Emit("inter.typeVar.choiceConstrainedCache", ReferenceEquals(
            intersections.GetIntersectionType([choiceParameter, interSA]),
            choiceAndLiteral));
        Emit("inter.typeVar.choiceNumberConflict", ReferenceEquals(
            intersections.GetIntersectionType([choiceParameter, intersections.NumberType!]),
            intersections.NeverType));

        Type wideConstraint = intersections.GetUnionType([intersections.StringType!, intersections.NumberType!]);
        Type wideParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        wideParameter.AsTypeParameter().Constraint = wideConstraint;
        Type wideAndLiteral = intersections.GetIntersectionType([wideParameter, interSA]);
        Emit("inter.typeVar.wideConstrainedCount", wideAndLiteral.Types()?.Length ?? -1);
        Emit("inter.typeVar.wideConstrainedFlags", (uint)wideAndLiteral.ObjectFlags());
        Type wideAndNumber = intersections.GetIntersectionType([wideParameter, intersections.NumberType!]);
        Emit("inter.typeVar.wideNumberConstrainedCount", wideAndNumber.Types()?.Length ?? -1);
        Emit("inter.typeVar.wideNumberConstrainedFlags", (uint)wideAndNumber.ObjectFlags());
        Emit("inter.typeVar.wideBooleanConflict", ReferenceEquals(
            intersections.GetIntersectionType([wideParameter, intersections.BooleanType!]),
            intersections.NeverType));

        Type objectConstrainedParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        objectConstrainedParameter.AsTypeParameter().Constraint = intersections.NonPrimitiveType;
        Emit("inter.typeVar.objectConstraint", ReferenceEquals(
            intersections.GetIntersectionType([objectConstrainedParameter, intersections.NonPrimitiveType!]),
            objectConstrainedParameter));
        Emit("inter.typeVar.objectStringConflict", ReferenceEquals(
            intersections.GetIntersectionType([objectConstrainedParameter, intersections.StringType!]),
            intersections.NeverType));

        Type emptyObjectConstrainedParameter = intersections.NewTypeParameter(Symbol.NewSymbol());
        emptyObjectConstrainedParameter.AsTypeParameter().Constraint = emptyObjectForIntersection;
        Emit("inter.typeVar.emptyObjectConstraint", ReferenceEquals(
            intersections.GetIntersectionType([emptyObjectConstrainedParameter, emptyObjectForIntersection]),
            emptyObjectConstrainedParameter));

        Type templateForIntersection = intersections.NewIntrinsicType(TypeFlags.TemplateLiteral, "template");
        if (!DidPanic(() => _ = intersections.GetIntersectionType([templateForIntersection, interSA])))
        {
            throw new InvalidDataException("Template literal intersection reduction must fail explicitly until template matching exists.");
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
        Emit("compare.anonymousObject.forward", Sign(literals.CompareTypes(anonymous1, anonymous2)));
        Emit("compare.anonymousObject.reverse", Sign(literals.CompareTypes(anonymous2, anonymous1)));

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

        Type substitutionRelationNever = instChecker.NewSubstitutionType(
            instChecker.StringType!,
            instChecker.NumberType!);
        Emit("instantiate.substitution.relationNever", ReferenceEquals(
            instChecker.InstantiateType(
                substitutionRelationNever,
                Checker.NewSimpleTypeMapper(instC, instChecker.NumberType)),
            instChecker.NeverType));
        Type substitutionRelationBase = instChecker.NewSubstitutionType(
            instChecker.StringType!,
            instChecker.StringType!);
        Emit("instantiate.substitution.relationBase", ReferenceEquals(
            instChecker.InstantiateType(
                substitutionRelationBase,
                Checker.NewSimpleTypeMapper(instC, instChecker.NumberType)),
            instChecker.StringType));
        Type substitutionTypeVariable = instChecker.NewSubstitutionType(
            instA,
            instChecker.StringType!);
        Type? substitutionTypeVariableResult = instChecker.InstantiateType(
            substitutionTypeVariable,
            Checker.NewSimpleTypeMapper(instA, instB));
        Type directTypeVariableSubstitution = instChecker.GetSubstitutionType(
            instB,
            instChecker.StringType!);
        Emit("instantiate.substitution.typeVariableIdentity", ReferenceEquals(
            substitutionTypeVariableResult,
            directTypeVariableSubstitution));
        Emit("instantiate.substitution.typeVariableBase", ReferenceEquals(
            substitutionTypeVariableResult!.AsSubstitutionType().BaseType(),
            instB));
        Emit("instantiate.substitution.typeVariableConstraint", ReferenceEquals(
            substitutionTypeVariableResult.AsSubstitutionType().SubstConstraint(),
            instChecker.StringType));
        Emit("instantiate.substitution.typeVariableDistinct", !ReferenceEquals(
            substitutionTypeVariableResult,
            substitutionTypeVariable));
        Type substitutionRelationTypeVariable = instChecker.InstantiateType(
            instChecker.NewSubstitutionType(instA, instChecker.StringType!),
            Checker.NewSimpleTypeMapper(instA, instB))!;
        Type expectedSubstitutionRelationTypeVariable = instChecker.GetSubstitutionType(
            instB,
            instChecker.StringType!);
        Emit("instantiate.substitution.relationTypeVariableIdentity", ReferenceEquals(
            substitutionRelationTypeVariable,
            expectedSubstitutionRelationTypeVariable));
        Emit("instantiate.substitution.relationTypeVariableFlags", (uint)substitutionRelationTypeVariable.Flags());
        Emit("instantiate.substitution.relationTypeVariableBase", ReferenceEquals(
            substitutionRelationTypeVariable.AsSubstitutionType().BaseType(),
            instB));
        Emit("instantiate.substitution.relationTypeVariableConstraint", ReferenceEquals(
            substitutionRelationTypeVariable.AsSubstitutionType().SubstConstraint(),
            instChecker.StringType));

        Type indexForInstantiation = instChecker.GetIndexType(instA);
        Type indexInstantiated = instChecker.InstantiateType(
            indexForInstantiation,
            Checker.NewSimpleTypeMapper(instA, instChecker.UnknownType))!;
        Emit("instantiate.indexType.toNever", ReferenceEquals(indexInstantiated, instChecker.NeverType));
        Emit("instantiate.indexType.unchanged", ReferenceEquals(
            instChecker.InstantiateType(
                indexForInstantiation,
                Checker.NewSimpleTypeMapper(instC, instChecker.StringType)),
            indexForInstantiation));

        Type indexedForInstantiation = instChecker.NewIndexedAccessType(
            instA,
            instB,
            AccessFlags.None);
        Type indexedInstantiated = instChecker.InstantiateType(
            indexedForInstantiation,
            Checker.NewTypeMapper(
                [instA, instB],
                [instChecker.WildcardType!, instChecker.StringType!]))!;
        Emit("instantiate.indexedType.wildcard",
            ReferenceEquals(indexedInstantiated, instChecker.WildcardType));
        Emit("instantiate.indexedType.distinct",
            !ReferenceEquals(indexedInstantiated, indexedForInstantiation));

        Type templateForInstantiation = instChecker.NewTemplateLiteralType(
            ["prefix-", ""],
            [instA]);
        Type templateInstantiated = instChecker.InstantiateType(
            templateForInstantiation,
            Checker.NewSimpleTypeMapper(instA, instChecker.GetStringLiteralType("value")))!;
        Emit("instantiate.templateType.literal", ReferenceEquals(
            templateInstantiated,
            instChecker.GetStringLiteralType("prefix-value")));
        Emit("instantiate.templateType.distinct",
            !ReferenceEquals(templateInstantiated, templateForInstantiation));

        var branchFactory = new NodeFactory();
        Node conditionalCheckNode = branchFactory.NewTypeReferenceNode(branchFactory.NewIdentifier("T"), null);
        Node conditionalExtendsNode = branchFactory.NewTypeReferenceNode(branchFactory.NewIdentifier("string"), null);
        Node conditionalTrueNode = branchFactory.NewTypeReferenceNode(branchFactory.NewIdentifier("trueBranch"), null);
        Node conditionalFalseNode = branchFactory.NewTypeReferenceNode(branchFactory.NewIdentifier("falseBranch"), null);
        Node conditionalContainer = branchFactory.NewTypeAliasDeclaration(
            null,
            branchFactory.NewIdentifier("ConditionalContainer"),
            null,
            null);
        conditionalTrueNode.Parent = conditionalContainer;
        conditionalFalseNode.Parent = conditionalContainer;
        instChecker.TypeNodeLinks.Get(conditionalTrueNode).ResolvedType = instChecker.StringType;
        instChecker.TypeNodeLinks.Get(conditionalFalseNode).ResolvedType = instChecker.NumberType;
        ConditionalTypeNode conditionalNode = NodeCasts.AsConditionalTypeNode(
            branchFactory.NewConditionalTypeNode(
                conditionalCheckNode,
                conditionalExtendsNode,
                conditionalTrueNode,
                conditionalFalseNode));
        var conditionalRoot = new ConditionalRoot
        {
            NodeData = conditionalNode,
            CheckTypeData = instA,
            ExtendsTypeData = instChecker.StringType,
            IsDistributiveData = true,
            OuterTypeParametersData = [instA],
            Instantiations = new Dictionary<CacheHashKey, Type>(),
        };
        Type conditionalForInstantiation = instChecker.NewConditionalType(
            conditionalRoot,
            mapper: null,
            combinedMapper: null)!;
        Type conditionalInstantiated = instChecker.InstantiateType(
            conditionalForInstantiation,
            mapperAString)!;
        Emit("instantiate.conditionalType.trueBranch",
            ReferenceEquals(conditionalInstantiated, instChecker.StringType));
        Emit("instantiate.conditionalType.cacheCount", conditionalRoot.Instantiations!.Count);
        Emit("instantiate.conditionalType.repeat", ReferenceEquals(
            instChecker.InstantiateType(conditionalForInstantiation, mapperAString),
            conditionalInstantiated));

        void InitializeTupleOracle(Checker checker)
        {
            checker.InitializePrimitiveTypes();
            checker.EmptyGenericType = checker.NewObjectType(ObjectFlags.Anonymous, null);
            checker.EmptyObjectType = checker.NewObjectType(ObjectFlags.Anonymous, null);
            checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(checker, checker.GlobalArrayType!);
            checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
            InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType!);
            checker.AnyArrayType = checker.CreateTypeReference(checker.GlobalArrayType!, [checker.AnyType!]);
            checker.AnyReadonlyArrayType = checker.CreateTypeReference(checker.GlobalReadonlyArrayType!, [checker.AnyType!]);
        }

        void InitializeArrayTarget(Checker checker, Type target)
        {
            Type arrayParameter = checker.NewTypeParameter(null);
            Type arrayThis = checker.NewTypeParameter(null);
            arrayThis.AsTypeParameter().IsThisTypeData = true;
            arrayThis.AsTypeParameter().Constraint = target;
            var data = target.AsInterfaceType()!;
            data.AllTypeParameters = [arrayParameter, arrayThis];
            data.ThisTypeData = arrayThis;
            data.Instantiations = new Dictionary<CacheHashKey, Type>();
            data.DeclaredMembersResolved = true;
            data.DeclaredMembers = SymbolTable.NewSymbolTable();
            data.DeclaredIndexInfos = [IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, false, null)];
            data.BaseTypesResolved = true;
        }

        string TupleMemberKeys(SymbolTable columns)
        {
            var keys = new List<string>();
            foreach (string key in columns.Keys())
            {
                keys.Add(key);
            }

            return string.Join(",", keys);
        }

        var tupleFactory = new NodeFactory();
        Node tupleLabelA = tupleFactory.NewNamedTupleMember(
            null,
            tupleFactory.NewIdentifier("first"),
            null,
            null);
        Node tupleLabelB = tupleFactory.NewNamedTupleMember(
            null,
            tupleFactory.NewIdentifier("second"),
            null,
            null);
        TupleElementInfo[] tupleRequired = [new TupleElementInfo(ElementFlags.Required)];
        TupleElementInfo[] tupleOptional = [new TupleElementInfo(ElementFlags.Optional)];
        TupleElementInfo[] tupleRest = [new TupleElementInfo(ElementFlags.Rest)];
        TupleElementInfo[] tupleVariadic = [new TupleElementInfo(ElementFlags.Variadic)];
        TupleElementInfo[] tupleNoneFlags = [new TupleElementInfo(ElementFlags.None)];
        TupleElementInfo[] tupleRequiredOptional = [new TupleElementInfo(ElementFlags.Required | ElementFlags.Optional)];
        TupleElementInfo[] tupleLabeledA = [new TupleElementInfo(ElementFlags.Required, tupleLabelA)];
        TupleElementInfo[] tupleLabeledB = [new TupleElementInfo(ElementFlags.Required, tupleLabelB)];
        TupleElementInfo[] tupleLabeledRequired = [
            new TupleElementInfo(ElementFlags.Required, tupleLabelA),
            new TupleElementInfo(ElementFlags.Required),
        ];
        TupleElementInfo[] tupleRequiredLabeled = [
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Required, tupleLabelA),
        ];
        TupleElementInfo[] tupleMixedA = [
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Optional),
            new TupleElementInfo(ElementFlags.Rest),
        ];
        TupleElementInfo[] tupleMixedB = [
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Optional),
            new TupleElementInfo(ElementFlags.Rest),
        ];
        Emit("tuple.key.sameRequired", Checker.GetTupleKey(tupleRequired, false) == Checker.GetTupleKey(tupleRequired, false));
        Emit("tuple.key.requiredOptional", Checker.GetTupleKey(tupleRequired, false) != Checker.GetTupleKey(tupleOptional, false));
        Emit("tuple.key.requiredRest", Checker.GetTupleKey(tupleRequired, false) != Checker.GetTupleKey(tupleRest, false));
        Emit("tuple.key.requiredVariadic", Checker.GetTupleKey(tupleRequired, false) != Checker.GetTupleKey(tupleVariadic, false));
        Emit("tuple.key.restVariadic", Checker.GetTupleKey(tupleRest, false) != Checker.GetTupleKey(tupleVariadic, false));
        Emit("tuple.key.readonly", Checker.GetTupleKey(tupleRequired, false) != Checker.GetTupleKey(tupleRequired, true));
        Emit("tuple.key.requiredPrecedence", Checker.GetTupleKey(tupleRequired, false) == Checker.GetTupleKey(tupleRequiredOptional, false));
        Emit("tuple.key.variadicDefault", Checker.GetTupleKey(tupleVariadic, false) == Checker.GetTupleKey(tupleNoneFlags, false));
        Emit("tuple.key.nilEmpty", Checker.GetTupleKey(null, false) == Checker.GetTupleKey(Array.Empty<TupleElementInfo>(), false));
        Emit("tuple.key.labelDistinct", Checker.GetTupleKey(tupleRequired, false) != Checker.GetTupleKey(tupleLabeledA, false));
        Emit("tuple.key.labelSameNode", Checker.GetTupleKey(tupleLabeledA, false) == Checker.GetTupleKey([new TupleElementInfo(ElementFlags.Required, tupleLabelA)], false));
        Emit("tuple.key.labelDifferentNode", Checker.GetTupleKey(tupleLabeledA, false) != Checker.GetTupleKey(tupleLabeledB, false));
        Emit("tuple.key.labelOrder", Checker.GetTupleKey(tupleLabeledRequired, false) != Checker.GetTupleKey(tupleRequiredLabeled, false));
        Emit("tuple.key.labelReadonly", Checker.GetTupleKey(tupleLabeledA, false) != Checker.GetTupleKey(tupleLabeledA, true));
        Emit("tuple.key.mixedSame", Checker.GetTupleKey(tupleMixedA, false) == Checker.GetTupleKey(tupleMixedB, false));

        var tupleChecker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(tupleChecker);
        uint tupleTypeBefore = tupleChecker.TypeCount;
        uint tupleSymbolBefore = tupleChecker.SymbolCount;
        Type tupleEmptyTarget = tupleChecker.GetTupleTargetType(null, false);
        TupleType emptyData = tupleEmptyTarget.AsTupleType();
        Emit("tuple.empty.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.empty.symbolDelta", tupleChecker.SymbolCount - tupleSymbolBefore);
        Emit("tuple.empty.tupleCount", tupleChecker.TupleTypeCount());
        Emit("tuple.empty.kind", (byte)tupleEmptyTarget.Kind());
        Emit("tuple.empty.flags", (uint)tupleEmptyTarget.Flags());
        Emit("tuple.empty.objectFlags", (uint)tupleEmptyTarget.ObjectFlags());
        Emit("tuple.empty.symbolNil", tupleEmptyTarget.Symbol() is null);
        Emit("tuple.empty.minLength", emptyData.MinLength);
        Emit("tuple.empty.fixedLength", emptyData.FixedLength());
        Emit("tuple.empty.combinedFlags", (uint)emptyData.CombinedFlags);
        Emit("tuple.empty.readonly", emptyData.IsReadonly());
        Emit("tuple.empty.infosNil", emptyData.ElementInfos() is null);
        Emit("tuple.empty.flagsCount", emptyData.ElementFlags().Length);
        Emit("tuple.empty.flagsNonNil", emptyData.ElementFlags() is not null);
        Emit("tuple.empty.allParamCount", emptyData.AllTypeParameters!.Length);
        Emit("tuple.empty.paramCount", emptyData.TypeParameters()!.Length);
        Emit("tuple.empty.localCount", emptyData.LocalTypeParameters()!.Length);
        Emit("tuple.empty.outerCount", emptyData.OuterTypeParameters()!.Length);
        Emit("tuple.empty.thisIsLast", ReferenceEquals(emptyData.ThisType(), emptyData.AllTypeParameters![0]));
        Emit("tuple.empty.thisFlag", emptyData.ThisType()!.AsTypeParameter().IsThisType());
        Emit("tuple.empty.thisConstraint", ReferenceEquals(emptyData.ThisType()!.AsTypeParameter().Constraint, tupleEmptyTarget));
        Emit("tuple.empty.targetSelf", ReferenceEquals(tupleEmptyTarget.Target(), tupleEmptyTarget));
        Emit("tuple.empty.targetArgsCount", tupleChecker.GetTypeArguments(tupleEmptyTarget)!.Length);
        Emit("tuple.empty.instCount", emptyData.Instantiations!.Count);
        Emit("tuple.empty.instSelf", ReferenceEquals(emptyData.Instantiations[Checker.GetTypeListKey(emptyData.TypeParameters())], tupleEmptyTarget));
        Emit("tuple.empty.declaredResolved", emptyData.DeclaredMembersResolved);
        Emit("tuple.empty.memberKeys", TupleMemberKeys(emptyData.DeclaredMembers!));
        Emit("tuple.empty.memberCount", emptyData.DeclaredMembers!.Len());
        Emit("tuple.empty.arity", Checker.GetTypeReferenceArity(tupleEmptyTarget));
        Emit("tuple.empty.startRequired", Checker.GetStartElementCount(emptyData, ElementFlags.Required));
        Emit("tuple.empty.endFixed", Checker.GetEndElementCount(emptyData, ElementFlags.Fixed));
        Emit("tuple.empty.totalFixed", Checker.GetTotalFixedElementCount(emptyData));

        tupleTypeBefore = tupleChecker.TypeCount;
        Type emptyTupleAgain = tupleChecker.GetTupleTargetType(Array.Empty<TupleElementInfo>(), false);
        Emit("tuple.empty.cachedIdentity", ReferenceEquals(emptyTupleAgain, tupleEmptyTarget));
        Emit("tuple.empty.cachedDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.empty.cachedKeepsNilInfos", emptyTupleAgain.AsTupleType().ElementInfos() is null);

        tupleTypeBefore = tupleChecker.TypeCount;
        Type readonlyEmpty = tupleChecker.GetTupleTargetType(null, true);
        TupleType readonlyEmptyData = readonlyEmpty.AsTupleType();
        Emit("tuple.emptyReadonly.distinct", !ReferenceEquals(readonlyEmpty, tupleEmptyTarget));
        Emit("tuple.emptyReadonly.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.emptyReadonly.readonly", readonlyEmptyData.IsReadonly());
        Emit("tuple.emptyReadonly.combinedFlags", (uint)readonlyEmptyData.CombinedFlags);
        Symbol readonlyLength = readonlyEmptyData.DeclaredMembers!.Get("length")!;
        Emit("tuple.emptyReadonly.lengthFlags", (uint)readonlyLength.Flags());
        Emit("tuple.emptyReadonly.lengthCheckFlags", (uint)readonlyLength.CheckFlags());
        Emit("tuple.emptyReadonly.lengthTypeZero", ReferenceEquals(tupleChecker.ValueSymbolLinks.Get(readonlyLength).ResolvedType, tupleChecker.ZeroType));
        tupleTypeBefore = tupleChecker.TypeCount;
        Emit("tuple.emptyReadonly.cachedIdentity", ReferenceEquals(tupleChecker.GetTupleTargetType(null, true), readonlyEmpty));
        Emit("tuple.emptyReadonly.cachedDelta", tupleChecker.TypeCount - tupleTypeBefore);

        TupleElementInfo[] layoutInfos = [
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Optional),
            new TupleElementInfo(ElementFlags.Rest),
        ];
        tupleTypeBefore = tupleChecker.TypeCount;
        tupleSymbolBefore = tupleChecker.SymbolCount;
        Type layoutTarget = tupleChecker.GetTupleTargetType(layoutInfos, false);
        TupleType layoutData = layoutTarget.AsTupleType();
        Emit("tuple.layout.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.layout.symbolDelta", tupleChecker.SymbolCount - tupleSymbolBefore);
        Emit("tuple.layout.kind", (byte)layoutTarget.Kind());
        Emit("tuple.layout.objectFlags", (uint)layoutTarget.ObjectFlags());
        Emit("tuple.layout.minLength", layoutData.MinLength);
        Emit("tuple.layout.fixedLength", layoutData.FixedLength());
        Emit("tuple.layout.combinedFlags", (uint)layoutData.CombinedFlags);
        Emit("tuple.layout.infosCount", layoutData.ElementInfos()!.Length);
        Emit("tuple.layout.flags", string.Join(",", layoutData.ElementFlags().Select(flag => ((uint)flag).ToString(CultureInfo.InvariantCulture))));
        Emit("tuple.layout.paramCount", layoutData.TypeParameters()!.Length);
        Emit("tuple.layout.allParamCount", layoutData.AllTypeParameters!.Length);
        Emit("tuple.layout.thisIsLast", ReferenceEquals(layoutData.ThisType(), layoutData.AllTypeParameters![^1]));
        Emit("tuple.layout.memberKeys", TupleMemberKeys(layoutData.DeclaredMembers!));
        Symbol layoutMember0 = layoutData.DeclaredMembers!.Get("0")!;
        Symbol layoutMember1 = layoutData.DeclaredMembers!.Get("1")!;
        Symbol layoutLength = layoutData.DeclaredMembers!.Get("length")!;
        Emit("tuple.layout.member0Flags", (uint)layoutMember0.Flags());
        Emit("tuple.layout.member0CheckFlags", (uint)layoutMember0.CheckFlags());
        Emit("tuple.layout.member1Flags", (uint)layoutMember1.Flags());
        Emit("tuple.layout.member1CheckFlags", (uint)layoutMember1.CheckFlags());
        Emit("tuple.layout.member2Nil", layoutData.DeclaredMembers!.Get("2") is null);
        Emit("tuple.layout.member0Type", ReferenceEquals(tupleChecker.ValueSymbolLinks.Get(layoutMember0).ResolvedType, layoutData.TypeParameters()![0]));
        Emit("tuple.layout.member1Type", ReferenceEquals(tupleChecker.ValueSymbolLinks.Get(layoutMember1).ResolvedType, layoutData.TypeParameters()![1]));
        Emit("tuple.layout.lengthFlags", (uint)layoutLength.Flags());
        Emit("tuple.layout.lengthCheckFlags", (uint)layoutLength.CheckFlags());
        Emit("tuple.layout.lengthTypeNumber", ReferenceEquals(tupleChecker.ValueSymbolLinks.Get(layoutLength).ResolvedType, tupleChecker.NumberType));
        Emit("tuple.layout.instCount", layoutData.Instantiations!.Count);
        Emit("tuple.layout.instSelf", ReferenceEquals(layoutData.Instantiations[Checker.GetTypeListKey(layoutData.TypeParameters())], layoutTarget));
        Emit("tuple.layout.startRequired", Checker.GetStartElementCount(layoutData, ElementFlags.Required));
        Emit("tuple.layout.endNonRequired", Checker.GetEndElementCount(layoutData, ElementFlags.NonRequired));
        Emit("tuple.layout.endFixed", Checker.GetEndElementCount(layoutData, ElementFlags.Fixed));
        Emit("tuple.layout.totalFixed", Checker.GetTotalFixedElementCount(layoutData));
        tupleTypeBefore = tupleChecker.TypeCount;
        Emit("tuple.layout.cachedIdentity", ReferenceEquals(tupleChecker.GetTupleTargetType([
            new TupleElementInfo(ElementFlags.Required),
            new TupleElementInfo(ElementFlags.Optional),
            new TupleElementInfo(ElementFlags.Rest),
        ], false), layoutTarget));
        Emit("tuple.layout.cachedDelta", tupleChecker.TypeCount - tupleTypeBefore);

        tupleTypeBefore = tupleChecker.TypeCount;
        Type readonlyLayout = tupleChecker.GetTupleTargetType(layoutInfos, true);
        TupleType readonlyLayoutData = readonlyLayout.AsTupleType();
        Emit("tuple.layoutReadonly.distinct", !ReferenceEquals(readonlyLayout, layoutTarget));
        Emit("tuple.layoutReadonly.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.layoutReadonly.readonly", readonlyLayoutData.IsReadonly());
        Emit("tuple.layoutReadonly.member0CheckFlags", (uint)readonlyLayoutData.DeclaredMembers!.Get("0")!.CheckFlags());
        Emit("tuple.layoutReadonly.member1CheckFlags", (uint)readonlyLayoutData.DeclaredMembers!.Get("1")!.CheckFlags());
        Emit("tuple.layoutReadonly.lengthCheckFlags", (uint)readonlyLayoutData.DeclaredMembers!.Get("length")!.CheckFlags());
        Emit("tuple.layoutReadonly.member1Optional", (readonlyLayoutData.DeclaredMembers!.Get("1")!.Flags() & SymbolFlags.Optional) != 0);
        Emit("tuple.layoutReadonly.tupleCount", tupleChecker.TupleTypeCount());

        tupleTypeBefore = tupleChecker.TypeCount;
        tupleSymbolBefore = tupleChecker.SymbolCount;
        int tupleCountBefore = tupleChecker.TupleTypeCount();
        Type requiredTuple = tupleChecker.CreateTupleType([tupleChecker.StringType!, tupleChecker.NumberType!]);
        TupleType requiredTupleTarget = requiredTuple.TargetTupleType()!;
        Emit("tuple.ref.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.ref.symbolDelta", tupleChecker.SymbolCount - tupleSymbolBefore);
        Emit("tuple.ref.tupleCountDelta", tupleChecker.TupleTypeCount() - tupleCountBefore);
        Emit("tuple.ref.kind", (byte)requiredTuple.Kind());
        Emit("tuple.ref.flags", (uint)requiredTuple.Flags());
        Emit("tuple.ref.objectFlags", (uint)requiredTuple.ObjectFlags());
        Emit("tuple.ref.targetKind", (byte)requiredTupleTarget.Kind());
        Emit("tuple.ref.targetMin", requiredTupleTarget.MinLength);
        Emit("tuple.ref.targetFixed", requiredTupleTarget.FixedLength());
        Emit("tuple.ref.targetCombined", (uint)requiredTupleTarget.CombinedFlags);
        Emit("tuple.ref.targetMemberKeys", TupleMemberKeys(requiredTupleTarget.DeclaredMembers!));
        Emit("tuple.ref.targetLengthLiteral2", ReferenceEquals(
            tupleChecker.ValueSymbolLinks.Get(requiredTupleTarget.DeclaredMembers!.Get("length")!).ResolvedType,
            tupleChecker.GetNumberLiteralType(new Number(2))));
        Type[]? requiredArguments1 = tupleChecker.GetTypeArguments(requiredTuple);
        Emit("tuple.ref.argCount", requiredArguments1!.Length);
        Emit("tuple.ref.arg0", ReferenceEquals(requiredArguments1[0], tupleChecker.StringType));
        Emit("tuple.ref.arg1", ReferenceEquals(requiredArguments1[1], tupleChecker.NumberType));
        Emit("tuple.ref.elementArgsSameSlice", ReferenceEquals(tupleChecker.GetElementTypes(requiredTuple), requiredArguments1));
        Emit("tuple.ref.arity", Checker.GetTypeReferenceArity(requiredTuple));
        Emit("tuple.ref.isArray", tupleChecker.IsArrayType(requiredTuple));
        Emit("tuple.ref.isReadonlyArray", tupleChecker.IsReadonlyArrayType(requiredTuple));
        Emit("tuple.ref.isTuple", Checker.IsTupleType(requiredTuple));
        Emit("tuple.ref.isMutableTuple", Checker.IsMutableTupleType(requiredTuple));
        Emit("tuple.ref.isGenericTuple", Checker.IsGenericTupleType(requiredTuple));
        Emit("tuple.ref.isSingleGeneric", Checker.IsSingleElementGenericTupleType(requiredTuple));
        Emit("tuple.ref.isArrayOrTuple", tupleChecker.IsArrayOrTupleType(requiredTuple));
        Emit("tuple.ref.isMutableArrayOrTuple", tupleChecker.IsMutableArrayOrTuple(requiredTuple));
        Emit("tuple.ref.arrayElementNil", tupleChecker.GetElementTypeOfArrayType(requiredTuple) is null);
        Emit("tuple.ref.restNil", tupleChecker.GetRestTypeOfTupleType(requiredTuple) is null);
        Emit("tuple.ref.outOfStartUndefined", ReferenceEquals(
            tupleChecker.GetTupleElementTypeOutOfStartCount(requiredTuple, new Number(2), null),
            tupleChecker.UndefinedType));

        tupleTypeBefore = tupleChecker.TypeCount;
        Type requiredTupleAgain = tupleChecker.CreateTupleType([tupleChecker.StringType!, tupleChecker.NumberType!]);
        Emit("tuple.ref.cachedIdentity", ReferenceEquals(requiredTupleAgain, requiredTuple));
        Emit("tuple.ref.cachedDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.ref.cachedArgsIdentity", ReferenceEquals(tupleChecker.GetTypeArguments(requiredTupleAgain), requiredArguments1));
        Emit("tuple.ref.instCountAfterFirst", requiredTupleTarget.Instantiations!.Count);

        Type tupleParam = tupleChecker.NewTypeParameter(null);
        tupleTypeBefore = tupleChecker.TypeCount;
        Type requiredTupleWithParam = tupleChecker.CreateTypeReference(requiredTuple.Target()!, [tupleChecker.StringType!, tupleParam]);
        Emit("tuple.ref.paramDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.ref.paramArg0", ReferenceEquals(tupleChecker.GetTypeArguments(requiredTupleWithParam)![0], tupleChecker.StringType));
        Emit("tuple.ref.paramArg1", ReferenceEquals(tupleChecker.GetTypeArguments(requiredTupleWithParam)![1], tupleParam));
        Emit("tuple.ref.instCountAfterParam", requiredTupleTarget.Instantiations!.Count);

        tupleTypeBefore = tupleChecker.TypeCount;
        Type requiredTupleReversed = tupleChecker.CreateTypeReference(requiredTuple.Target()!, [tupleParam, tupleChecker.StringType!]);
        Emit("tuple.ref.reversedDistinct", !ReferenceEquals(requiredTupleReversed, requiredTupleWithParam));
        Emit("tuple.ref.reversedDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.ref.reversedArg0", ReferenceEquals(tupleChecker.GetTypeArguments(requiredTupleReversed)![0], tupleParam));
        Emit("tuple.ref.reversedArg1", ReferenceEquals(tupleChecker.GetTypeArguments(requiredTupleReversed)![1], tupleChecker.StringType));

        tupleTypeBefore = tupleChecker.TypeCount;
        Type targetSelfReference = tupleChecker.CreateTypeReference(requiredTuple.Target()!, requiredTupleTarget.TypeParameters());
        Emit("tuple.ref.targetSelf", ReferenceEquals(targetSelfReference, requiredTuple.Target()));
        Emit("tuple.ref.targetSelfDelta", tupleChecker.TypeCount - tupleTypeBefore);

        tupleTypeBefore = tupleChecker.TypeCount;
        Type extraThisTuple = tupleChecker.CreateNormalizedTupleTypeEx(
            requiredTuple.Target()!,
            [tupleChecker.StringType!, tupleChecker.NumberType!, tupleParam],
            ObjectFlags.None);
        Emit("tuple.ref.extraThisDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.ref.extraThisArgCount", tupleChecker.GetTypeArguments(extraThisTuple)!.Length);
        Emit("tuple.ref.extraThisThird", ReferenceEquals(tupleChecker.GetTypeArguments(extraThisTuple)![2], tupleParam));
        Emit("tuple.ref.extraThisElementsCount", tupleChecker.GetElementTypes(extraThisTuple)!.Length);
        Emit("tuple.ref.extraThisElement1", ReferenceEquals(tupleChecker.GetElementTypes(extraThisTuple)![1], tupleChecker.NumberType));

        tupleTypeBefore = tupleChecker.TypeCount;
        Type restTuple = tupleChecker.CreateTupleTypeEx(
            [tupleChecker.StringType!, tupleChecker.NumberType!],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Rest)],
            false);
        TupleType restData = restTuple.TargetTupleType()!;
        Emit("tuple.restRef.delta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.restRef.targetCombined", (uint)restData.CombinedFlags);
        Emit("tuple.restRef.targetMin", restData.MinLength);
        Emit("tuple.restRef.targetFixed", restData.FixedLength());
        Emit("tuple.restRef.memberKeys", TupleMemberKeys(restData.DeclaredMembers!));
        Emit("tuple.restRef.argsCount", tupleChecker.GetTypeArguments(restTuple)!.Length);
        Emit("tuple.restRef.restTypeNumber", ReferenceEquals(tupleChecker.GetRestTypeOfTupleType(restTuple), tupleChecker.NumberType));
        Emit("tuple.restRef.outOfStartPlain", ReferenceEquals(
            tupleChecker.GetTupleElementTypeOutOfStartCount(restTuple, new Number(1), null),
            tupleChecker.NumberType));
        tupleTypeBefore = tupleChecker.TypeCount;
        Type outOfStartUnion = tupleChecker.GetTupleElementTypeOutOfStartCount(
            restTuple,
            new Number(1),
            tupleChecker.UndefinedType)!;
        Emit("tuple.restRef.outOfStartUnionDelta", tupleChecker.TypeCount - tupleTypeBefore);
        Emit("tuple.restRef.outOfStartUnion", ReferenceEquals(
            outOfStartUnion,
            tupleChecker.GetUnionType([tupleChecker.NumberType!, tupleChecker.UndefinedType!])));

        Type labeledTargetA = tupleChecker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required, tupleLabelA)],
            false);
        Type labeledTargetB = tupleChecker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required, tupleLabelB)],
            false);
        Type labeledTargetReadonly = tupleChecker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required, tupleLabelA)],
            true);
        Type labeledRefA = tupleChecker.CreateNormalizedTypeReference(labeledTargetA, [tupleChecker.StringType!]);
        Type labeledRefB = tupleChecker.CreateNormalizedTypeReference(labeledTargetB, [tupleChecker.StringType!]);
        Type labeledRefReadonly = tupleChecker.CreateNormalizedTypeReference(labeledTargetReadonly, [tupleChecker.StringType!]);
        Emit("tuple.compare.labelOrder", Sign(tupleChecker.CompareTypes(labeledRefA, labeledRefB)));
        Emit("tuple.compare.labelReverse", Sign(tupleChecker.CompareTypes(labeledRefB, labeledRefA)));
        Emit("tuple.compare.readonlyOrder", Sign(tupleChecker.CompareTypes(labeledRefA, labeledRefReadonly)));
        Emit("tuple.compare.readonlyReverse", Sign(tupleChecker.CompareTypes(labeledRefReadonly, labeledRefA)));

        var crossChecker = new Checker();
        InitializeTupleOracle(crossChecker);
        Type[] tenTypes = new Type[10];
        Array.Fill(tenTypes, crossChecker.StringType!);
        Type crossUnion10 = crossChecker.NewUnionType(ObjectFlags.None, tenTypes);
        Emit("tuple.cross.one", Checker.GetCrossProductUnionSize([crossUnion10]));
        Emit("tuple.cross.five", Checker.GetCrossProductUnionSize([crossUnion10, crossUnion10, crossUnion10, crossUnion10, crossUnion10]));
        Type[] crossTwenty = new Type[20];
        Array.Fill(crossTwenty, crossUnion10);
        Emit("tuple.cross.twenty", Checker.GetCrossProductUnionSize(crossTwenty));
        Emit("tuple.cross.never", Checker.GetCrossProductUnionSize([crossUnion10, crossChecker.NeverType!]));
        Emit("tuple.cross.plain", Checker.GetCrossProductUnionSize([crossChecker.StringType!, crossChecker.NumberType!]));

        var normStrict = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normStrict);
        uint normTypeBefore = normStrict.TypeCount;
        uint normSymbolBefore = normStrict.SymbolCount;
        Type optionalTarget = normStrict.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Optional)],
            false);
        Emit("tuple.normOptional.targetDelta", normStrict.TypeCount - normTypeBefore);
        Emit("tuple.normOptional.targetSymbolDelta", normStrict.SymbolCount - normSymbolBefore);
        normTypeBefore = normStrict.TypeCount;
        Type strictOptional = normStrict.CreateTupleTypeEx(
            [normStrict.StringType!],
            [new TupleElementInfo(ElementFlags.Optional)],
            false);
        Emit("tuple.normOptional.strictDelta", normStrict.TypeCount - normTypeBefore);
        Emit("tuple.normOptional.targetIdentity", ReferenceEquals(strictOptional.Target(), optionalTarget));
        Emit("tuple.normOptional.argCount", normStrict.GetTypeArguments(strictOptional)!.Length);
        Emit("tuple.normOptional.argUnion", ReferenceEquals(
            normStrict.GetTypeArguments(strictOptional)![0],
            normStrict.GetUnionType([normStrict.StringType!, normStrict.UndefinedType!])));
        Emit("tuple.normOptional.argUndefinedFirst", ReferenceEquals(
            normStrict.GetTypeArguments(strictOptional)![0].Types()![0],
            normStrict.UndefinedType));
        normTypeBefore = normStrict.TypeCount;
        Emit("tuple.normOptional.idempotentIdentity", ReferenceEquals(
            normStrict.CreateTupleTypeEx(
                [normStrict.GetTypeArguments(strictOptional)![0]],
                [new TupleElementInfo(ElementFlags.Optional)],
                false),
            strictOptional));
        Emit("tuple.normOptional.idempotentDelta", normStrict.TypeCount - normTypeBefore);
        normTypeBefore = normStrict.TypeCount;
        Emit("tuple.normOptional.normalizedIdentity", ReferenceEquals(
            normStrict.CreateNormalizedTypeReference(optionalTarget, [normStrict.StringType!]),
            strictOptional));
        Emit("tuple.normOptional.normalizedDelta", normStrict.TypeCount - normTypeBefore);
        normTypeBefore = normStrict.TypeCount;
        Type strictOptionalNumber = normStrict.CreateTupleTypeEx(
            [normStrict.NumberType!],
            [new TupleElementInfo(ElementFlags.Optional)],
            false);
        Emit("tuple.normOptional.numberDelta", normStrict.TypeCount - normTypeBefore);
        Emit("tuple.normOptional.numberTarget", ReferenceEquals(strictOptionalNumber.Target(), optionalTarget));
        Emit("tuple.normOptional.numberArg", ReferenceEquals(
            normStrict.GetTypeArguments(strictOptionalNumber)![0],
            normStrict.GetUnionType([normStrict.NumberType!, normStrict.UndefinedType!])));

        var normExact = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = true };
        InitializeTupleOracle(normExact);
        normTypeBefore = normExact.TypeCount;
        Type exactOptional = normExact.CreateTupleTypeEx(
            [normExact.StringType!],
            [new TupleElementInfo(ElementFlags.Optional)],
            false);
        Emit("tuple.normExact.delta", normExact.TypeCount - normTypeBefore);
        Emit("tuple.normExact.argUnion", ReferenceEquals(
            normExact.GetTypeArguments(exactOptional)![0],
            normExact.GetUnionType([normExact.StringType!, normExact.MissingType!])));
        Emit("tuple.normExact.notUndefined", !ReferenceEquals(
            normExact.GetTypeArguments(exactOptional)![0],
            normExact.GetUnionType([normExact.StringType!, normExact.UndefinedType!])));

        var normStrictReorder = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normStrictReorder);
        normTypeBefore = normStrictReorder.TypeCount;
        normSymbolBefore = normStrictReorder.SymbolCount;
        Type strictReorder = normStrictReorder.CreateTupleTypeEx(
            [normStrictReorder.StringType!, normStrictReorder.NumberType!],
            [new TupleElementInfo(ElementFlags.Optional), new TupleElementInfo(ElementFlags.Required)],
            false);
        TupleType strictReorderTarget = strictReorder.TargetTupleType()!;
        Emit("tuple.normReorder.strictDelta", normStrictReorder.TypeCount - normTypeBefore);
        Emit("tuple.normReorder.strictSymbolDelta", normStrictReorder.SymbolCount - normSymbolBefore);
        Emit("tuple.normReorder.strictTargetDistinct", !ReferenceEquals(
            strictReorderTarget,
            normStrictReorder.GetTupleTargetType(
                [new TupleElementInfo(ElementFlags.Optional), new TupleElementInfo(ElementFlags.Required)],
                false)));
        Emit("tuple.normReorder.strictFlags", string.Join(",", strictReorderTarget.ElementFlags().Select(flag => ((uint)flag).ToString(CultureInfo.InvariantCulture))));
        Emit("tuple.normReorder.strictMin", strictReorderTarget.MinLength);
        Emit("tuple.normReorder.strictFixed", strictReorderTarget.FixedLength());
        Emit("tuple.normReorder.strictArg0Undefined", ReferenceEquals(
            normStrictReorder.GetTypeArguments(strictReorder)![0],
            normStrictReorder.GetUnionType([normStrictReorder.StringType!, normStrictReorder.UndefinedType!])));
        Emit("tuple.normReorder.strictArg1", ReferenceEquals(
            normStrictReorder.GetTypeArguments(strictReorder)![1],
            normStrictReorder.NumberType));

        var normLoose = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normLoose);
        normTypeBefore = normLoose.TypeCount;
        Type looseOptional = normLoose.CreateTupleTypeEx(
            [normLoose.StringType!],
            [new TupleElementInfo(ElementFlags.Optional)],
            false);
        Emit("tuple.normOptional.looseDelta", normLoose.TypeCount - normTypeBefore);
        Emit("tuple.normOptional.looseArgString", ReferenceEquals(
            normLoose.GetTypeArguments(looseOptional)![0],
            normLoose.StringType));
        Emit("tuple.normOptional.looseTargetFlags", (uint)looseOptional.TargetTupleType()!.CombinedFlags);

        var normLooseReorder = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normLooseReorder);
        normTypeBefore = normLooseReorder.TypeCount;
        Type looseReorder = normLooseReorder.CreateTupleTypeEx(
            [normLooseReorder.StringType!, normLooseReorder.NumberType!],
            [new TupleElementInfo(ElementFlags.Optional), new TupleElementInfo(ElementFlags.Required)],
            false);
        TupleType looseReorderTarget = looseReorder.TargetTupleType()!;
        Emit("tuple.normReorder.looseDelta", normLooseReorder.TypeCount - normTypeBefore);
        Emit("tuple.normReorder.looseFlags", string.Join(",", looseReorderTarget.ElementFlags().Select(flag => ((uint)flag).ToString(CultureInfo.InvariantCulture))));
        Emit("tuple.normReorder.looseArg0", ReferenceEquals(
            normLooseReorder.GetTypeArguments(looseReorder)![0],
            normLooseReorder.StringType));
        Emit("tuple.normReorder.looseArg1", ReferenceEquals(
            normLooseReorder.GetTypeArguments(looseReorder)![1],
            normLooseReorder.NumberType));

        var normCollapse = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normCollapse);
        normTypeBefore = normCollapse.TypeCount;
        normSymbolBefore = normCollapse.SymbolCount;
        Type collapsedRest = normCollapse.CreateTupleTypeEx(
            [normCollapse.StringType!, normCollapse.NumberType!, normCollapse.BooleanType!],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Rest),
                new TupleElementInfo(ElementFlags.Optional),
            ],
            false);
        TupleType collapsedTarget = collapsedRest.TargetTupleType()!;
        Emit("tuple.normCollapse.delta", normCollapse.TypeCount - normTypeBefore);
        Emit("tuple.normCollapse.symbolDelta", normCollapse.SymbolCount - normSymbolBefore);
        Emit("tuple.normCollapse.combinedFlags", (uint)collapsedTarget.CombinedFlags);
        Emit("tuple.normCollapse.min", collapsedTarget.MinLength);
        Emit("tuple.normCollapse.fixed", collapsedTarget.FixedLength());
        Emit("tuple.normCollapse.memberKeys", TupleMemberKeys(collapsedTarget.DeclaredMembers!));
        Emit("tuple.normCollapse.argCount", normCollapse.GetTypeArguments(collapsedRest)!.Length);
        Emit("tuple.normCollapse.arg0", ReferenceEquals(
            normCollapse.GetTypeArguments(collapsedRest)![0],
            normCollapse.StringType));
        Emit("tuple.normCollapse.arg1Union", ReferenceEquals(
            normCollapse.GetTypeArguments(collapsedRest)![1],
            normCollapse.GetUnionType([normCollapse.NumberType!, normCollapse.BooleanType!])));
        Emit("tuple.normCollapse.restType", ReferenceEquals(
            normCollapse.GetRestTypeOfTupleType(collapsedRest),
            normCollapse.GetUnionType([normCollapse.NumberType!, normCollapse.BooleanType!])));
        Emit("tuple.normCollapse.totalFixed", Checker.GetTotalFixedElementCount(collapsedTarget));

        var normRestReq = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normRestReq);
        normTypeBefore = normRestReq.TypeCount;
        normSymbolBefore = normRestReq.SymbolCount;
        Type restThenRequired = normRestReq.CreateTupleTypeEx(
            [normRestReq.StringType!, normRestReq.NumberType!, normRestReq.BooleanType!],
            [
                new TupleElementInfo(ElementFlags.Required),
                new TupleElementInfo(ElementFlags.Rest),
                new TupleElementInfo(ElementFlags.Required),
            ],
            false);
        TupleType restThenRequiredTarget = restThenRequired.TargetTupleType()!;
        Emit("tuple.normRestRequired.delta", normRestReq.TypeCount - normTypeBefore);
        Emit("tuple.normRestRequired.symbolDelta", normRestReq.SymbolCount - normSymbolBefore);
        Emit("tuple.normRestRequired.combinedFlags", (uint)restThenRequiredTarget.CombinedFlags);
        Emit("tuple.normRestRequired.min", restThenRequiredTarget.MinLength);
        Emit("tuple.normRestRequired.fixed", restThenRequiredTarget.FixedLength());
        Emit("tuple.normRestRequired.memberKeys", TupleMemberKeys(restThenRequiredTarget.DeclaredMembers!));
        Emit("tuple.normRestRequired.argCount", normRestReq.GetTypeArguments(restThenRequired)!.Length);
        Emit("tuple.normRestRequired.arg2", ReferenceEquals(
            normRestReq.GetTypeArguments(restThenRequired)![2],
            normRestReq.BooleanType));
        Emit("tuple.normRestRequired.restUnion", ReferenceEquals(
            normRestReq.GetRestTypeOfTupleType(restThenRequired),
            normRestReq.GetUnionType([normRestReq.NumberType!, normRestReq.BooleanType!])));

        var normAny = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normAny);
        normTypeBefore = normAny.TypeCount;
        normSymbolBefore = normAny.SymbolCount;
        Type anyRest = normAny.CreateTupleTypeEx(
            [normAny.AnyType!],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Emit("tuple.normAny.delta", normAny.TypeCount - normTypeBefore);
        Emit("tuple.normAny.symbolDelta", normAny.SymbolCount - normSymbolBefore);
        Emit("tuple.normAny.targetGlobalArray", ReferenceEquals(anyRest.Target(), normAny.GlobalArrayType));
        Emit("tuple.normAny.isTuple", Checker.IsTupleType(anyRest));
        Emit("tuple.normAny.isArray", normAny.IsArrayType(anyRest));
        Emit("tuple.normAny.isReadonlyArray", normAny.IsReadonlyArrayType(anyRest));
        Emit("tuple.normAny.isMutableArrayOrTuple", normAny.IsMutableArrayOrTuple(anyRest));
        Emit("tuple.normAny.argAny", ReferenceEquals(
            normAny.GetTypeArguments(anyRest)![0],
            normAny.AnyType));
        Emit("tuple.normAny.arrayElement", ReferenceEquals(
            normAny.GetElementTypeOfArrayType(anyRest),
            normAny.AnyType));
        Emit("tuple.normAny.tupleCount", normAny.TupleTypeCount());

        var normGeneric = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normGeneric);
        Type genericParam = normGeneric.NewTypeParameter(null);
        normTypeBefore = normGeneric.TypeCount;
        normSymbolBefore = normGeneric.SymbolCount;
        Type genericVariadic = normGeneric.CreateTupleTypeEx(
            [genericParam],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        TupleType genericVariadicTarget = genericVariadic.TargetTupleType()!;
        Emit("tuple.normGeneric.delta", normGeneric.TypeCount - normTypeBefore);
        Emit("tuple.normGeneric.symbolDelta", normGeneric.SymbolCount - normSymbolBefore);
        Emit("tuple.normGeneric.isTuple", Checker.IsTupleType(genericVariadic));
        Emit("tuple.normGeneric.isMutableTuple", Checker.IsMutableTupleType(genericVariadic));
        Emit("tuple.normGeneric.isGenericTuple", Checker.IsGenericTupleType(genericVariadic));
        Emit("tuple.normGeneric.isSingleGeneric", Checker.IsSingleElementGenericTupleType(genericVariadic));
        Emit("tuple.normGeneric.combinedFlags", (uint)genericVariadicTarget.CombinedFlags);
        Emit("tuple.normGeneric.min", genericVariadicTarget.MinLength);
        Emit("tuple.normGeneric.fixed", genericVariadicTarget.FixedLength());
        Emit("tuple.normGeneric.memberKeys", TupleMemberKeys(genericVariadicTarget.DeclaredMembers!));
        Emit("tuple.normGeneric.arg", ReferenceEquals(
            normGeneric.GetTypeArguments(genericVariadic)![0],
            genericParam));
        Emit("tuple.normGeneric.targetIdentity", ReferenceEquals(
            genericVariadicTarget,
            normGeneric.GetTupleTargetType(
                [new TupleElementInfo(ElementFlags.Variadic)],
                false)));

        var normSpread = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normSpread);
        Type innerTuple = normSpread.CreateTupleType([normSpread.StringType!, normSpread.NumberType!]);
        int spreadTupleCountBefore = normSpread.TupleTypeCount();
        normTypeBefore = normSpread.TypeCount;
        normSymbolBefore = normSpread.SymbolCount;
        Type spreadTuple = normSpread.CreateTupleTypeEx(
            [normSpread.BooleanType!, innerTuple],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Variadic)],
            false);
        TupleType spreadTarget = spreadTuple.TargetTupleType()!;
        Emit("tuple.normSpread.delta", normSpread.TypeCount - normTypeBefore);
        Emit("tuple.normSpread.symbolDelta", normSpread.SymbolCount - normSymbolBefore);
        Emit("tuple.normSpread.tupleCountDelta", normSpread.TupleTypeCount() - spreadTupleCountBefore);
        Emit("tuple.normSpread.combinedFlags", (uint)spreadTarget.CombinedFlags);
        Emit("tuple.normSpread.min", spreadTarget.MinLength);
        Emit("tuple.normSpread.fixed", spreadTarget.FixedLength());
        Emit("tuple.normSpread.flags", string.Join(",", spreadTarget.ElementFlags().Select(flag => ((uint)flag).ToString(CultureInfo.InvariantCulture))));
        Emit("tuple.normSpread.memberKeys", TupleMemberKeys(spreadTarget.DeclaredMembers!));
        Emit("tuple.normSpread.argCount", normSpread.GetTypeArguments(spreadTuple)!.Length);
        Emit("tuple.normSpread.arg0", ReferenceEquals(
            normSpread.GetTypeArguments(spreadTuple)![0],
            normSpread.BooleanType));
        Emit("tuple.normSpread.arg1", ReferenceEquals(
            normSpread.GetTypeArguments(spreadTuple)![1],
            normSpread.StringType));
        Emit("tuple.normSpread.arg2", ReferenceEquals(
            normSpread.GetTypeArguments(spreadTuple)![2],
            normSpread.NumberType));
        Emit("tuple.normSpread.notGeneric", !Checker.IsGenericTupleType(spreadTuple));
        Emit("tuple.normSpread.variadicTargetDistinct", !ReferenceEquals(
            spreadTarget,
            normSpread.GetTupleTargetType(
                [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Variadic)],
                false)));

        var normArray = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normArray);
        Type arrayString = normArray.CreateTypeReference(
            normArray.GlobalArrayType!,
            [normArray.StringType!]);
        normTypeBefore = normArray.TypeCount;
        Type normalizedArray = normArray.CreateTupleTypeEx(
            [arrayString],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Emit("tuple.normArray.delta", normArray.TypeCount - normTypeBefore);
        Emit("tuple.normArray.sameIdentity", ReferenceEquals(normalizedArray, arrayString));
        Emit("tuple.normArray.isArray", normArray.IsArrayType(normalizedArray));
        Emit("tuple.normArray.isTuple", Checker.IsTupleType(normalizedArray));
        Emit("tuple.normArray.argString", ReferenceEquals(
            normArray.GetTypeArguments(normalizedArray)![0],
            normArray.StringType));
        Emit("tuple.normArray.tupleCount", normArray.TupleTypeCount());

        var normInvalid = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normInvalid);
        normTypeBefore = normInvalid.TypeCount;
        Type normalizedInvalid = normInvalid.CreateTupleTypeEx(
            [normInvalid.UndefinedType!],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Emit("tuple.normInvalid.delta", normInvalid.TypeCount - normTypeBefore);
        Emit("tuple.normInvalid.targetGlobalArray", ReferenceEquals(
            normalizedInvalid.Target(),
            normInvalid.GlobalArrayType));
        Emit("tuple.normInvalid.argError", ReferenceEquals(
            normInvalid.GetTypeArguments(normalizedInvalid)![0],
            normInvalid.ErrorType));

        var normDistribute = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normDistribute);
        Type arrayNumber = normDistribute.CreateTypeReference(
            normDistribute.GlobalArrayType!,
            [normDistribute.NumberType!]);
        Type arrayString2 = normDistribute.CreateTypeReference(
            normDistribute.GlobalArrayType!,
            [normDistribute.StringType!]);
        Type arrayUnion = normDistribute.GetUnionType([arrayString2, arrayNumber]);
        Emit("tuple.normDistribute.arrayOrder", Sign(normDistribute.CompareTypes(arrayNumber, arrayString2)));
        normTypeBefore = normDistribute.TypeCount;
        normSymbolBefore = normDistribute.SymbolCount;
        int distributeTupleCountBefore = normDistribute.TupleTypeCount();
        Type distributedArrays = normDistribute.CreateTupleTypeEx(
            [normDistribute.BooleanType!, arrayUnion],
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Emit("tuple.normDistribute.delta", normDistribute.TypeCount - normTypeBefore);
        Emit("tuple.normDistribute.symbolDelta", normDistribute.SymbolCount - normSymbolBefore);
        Emit("tuple.normDistribute.tupleCountDelta", normDistribute.TupleTypeCount() - distributeTupleCountBefore);
        Emit("tuple.normDistribute.isUnion", distributedArrays.IsUnion());
        Emit("tuple.normDistribute.memberCount", distributedArrays.Types()!.Length);
        Type distributedArrayFirst = distributedArrays.Types()![0];
        Type distributedArraySecond = distributedArrays.Types()![1];
        TupleType distributedTargetFirst = distributedArrayFirst.TargetTupleType()!;
        TupleType distributedTargetSecond = distributedArraySecond.TargetTupleType()!;
        Emit("tuple.normDistribute.sharedTarget", ReferenceEquals(distributedTargetFirst, distributedTargetSecond));
        Emit("tuple.normDistribute.targetFlags", (uint)distributedTargetFirst.CombinedFlags);
        Emit("tuple.normDistribute.targetMin", distributedTargetFirst.MinLength);
        Emit("tuple.normDistribute.targetFixed", distributedTargetFirst.FixedLength());
        Emit("tuple.normDistribute.firstHead", ReferenceEquals(
            normDistribute.GetTypeArguments(distributedArrayFirst)![0],
            normDistribute.BooleanType));
        Emit("tuple.normDistribute.firstRestNumber", ReferenceEquals(
            normDistribute.GetTypeArguments(distributedArrayFirst)![1],
            normDistribute.NumberType));
        Emit("tuple.normDistribute.secondRestString", ReferenceEquals(
            normDistribute.GetTypeArguments(distributedArraySecond)![1],
            normDistribute.StringType));
        Emit("tuple.normDistribute.firstRestType", ReferenceEquals(
            normDistribute.GetRestTypeOfTupleType(distributedArrayFirst),
            normDistribute.NumberType));
        Emit("tuple.normDistribute.secondRestType", ReferenceEquals(
            normDistribute.GetRestTypeOfTupleType(distributedArraySecond),
            normDistribute.StringType));
        Emit("tuple.normDistribute.memberOrder", Sign(normDistribute.CompareTypes(distributedArrayFirst, distributedArraySecond)));

        var normTypeVars = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(normTypeVars);
        Type typeVarA = normTypeVars.NewTypeParameter(null);
        Type typeVarB = normTypeVars.NewTypeParameter(null);
        Type typeVarUnion = normTypeVars.GetUnionType([typeVarB, typeVarA]);
        Emit("tuple.normTypeVars.unionOrder", ReferenceEquals(typeVarUnion.Types()![0], typeVarA));
        normTypeBefore = normTypeVars.TypeCount;
        normSymbolBefore = normTypeVars.SymbolCount;
        Type distributedTypeVars = normTypeVars.CreateTupleTypeEx(
            [typeVarUnion],
            [new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Emit("tuple.normTypeVars.delta", normTypeVars.TypeCount - normTypeBefore);
        Emit("tuple.normTypeVars.symbolDelta", normTypeVars.SymbolCount - normSymbolBefore);
        Emit("tuple.normTypeVars.tupleCount", normTypeVars.TupleTypeCount());
        Emit("tuple.normTypeVars.isUnion", distributedTypeVars.IsUnion());
        Emit("tuple.normTypeVars.memberCount", distributedTypeVars.Types()!.Length);
        Type distributedVarFirst = distributedTypeVars.Types()![0];
        Type distributedVarSecond = distributedTypeVars.Types()![1];
        TupleType distributedVarTarget = distributedVarFirst.TargetTupleType()!;
        Emit("tuple.normTypeVars.sharedTarget", ReferenceEquals(distributedVarTarget, distributedVarSecond.TargetTupleType()));
        Emit("tuple.normTypeVars.targetFlags", (uint)distributedVarTarget.CombinedFlags);
        Emit("tuple.normTypeVars.firstArgA", ReferenceEquals(
            normTypeVars.GetTypeArguments(distributedVarFirst)![0],
            typeVarA));
        Emit("tuple.normTypeVars.secondArgB", ReferenceEquals(
            normTypeVars.GetTypeArguments(distributedVarSecond)![0],
            typeVarB));
        Emit("tuple.normTypeVars.bothGeneric", Checker.IsGenericTupleType(distributedVarFirst) && Checker.IsGenericTupleType(distributedVarSecond));
        Emit("tuple.normTypeVars.memberOrder", Sign(normTypeVars.CompareTypes(distributedVarFirst, distributedVarSecond)));
        Emit("tuple.normTypeVars.reverseOrder", Sign(normTypeVars.CompareTypes(distributedVarSecond, distributedVarFirst)));

        if (!DidPanic(() => _ = crossChecker.CheckCrossProductUnion(
                [crossUnion10, crossUnion10, crossUnion10, crossUnion10, crossUnion10])))
        {
            throw new InvalidDataException("Tuple cross-product limit must fail explicitly.");
        }

        var unsupportedTuple = new Checker { StrictNullChecks = false, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(unsupportedTuple);
        Type unsupportedParam = unsupportedTuple.NewTypeParameter(null);
        if (!DidPanic(() => _ = unsupportedTuple.CreateTupleTypeEx(
                [unsupportedTuple.NumberType!, unsupportedParam, unsupportedTuple.BooleanType!],
                [
                    new TupleElementInfo(ElementFlags.Rest),
                    new TupleElementInfo(ElementFlags.Variadic),
                    new TupleElementInfo(ElementFlags.Optional),
                ],
                false)))
        {
            throw new InvalidDataException("Tuple normalization requiring general indexed access must fail explicitly.");
        }

        var instWorker = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(instWorker);
        Type workerA = instWorker.NewTypeParameter(null);
        Type workerB = instWorker.NewTypeParameter(null);
        Type workerC = instWorker.NewTypeParameter(null);
        TypeMapper workerAB = Checker.NewTypeMapper(
            [workerA, workerB],
            [instWorker.StringType!, instWorker.NumberType!]);

        Type reqOptTarget = instWorker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Optional)],
            false);
        Type rawReqOpt = instWorker.CreateTypeReference(reqOptTarget, [workerA, workerB]);
        uint workerCountBefore = instWorker.TotalInstantiationCount;
        Type instReqOpt = instWorker.InstantiateType(rawReqOpt, workerAB)!;
        Emit("instantiate.tupleOpt.distinct", !ReferenceEquals(instReqOpt, rawReqOpt));
        Emit("instantiate.tupleOpt.target", ReferenceEquals(instReqOpt.Target(), reqOptTarget));
        Emit("instantiate.tupleOpt.delta", instWorker.TotalInstantiationCount - workerCountBefore);
        Emit("instantiate.tupleOpt.argCount", instWorker.GetTypeArguments(instReqOpt)!.Length);
        Emit("instantiate.tupleOpt.arg0", ReferenceEquals(
            instWorker.GetTypeArguments(instReqOpt)![0],
            instWorker.StringType));
        Emit("instantiate.tupleOpt.arg1Union", ReferenceEquals(
            instWorker.GetTypeArguments(instReqOpt)![1],
            instWorker.GetUnionType([instWorker.NumberType!, instWorker.UndefinedType!])));
        Emit("instantiate.tupleOpt.repeatIdentity", ReferenceEquals(
            instWorker.InstantiateType(rawReqOpt, workerAB),
            instReqOpt));
        Emit("instantiate.tupleOpt.unchangedIdentity", ReferenceEquals(
            instWorker.InstantiateType(rawReqOpt, Checker.NewSimpleTypeMapper(workerC, instWorker.BooleanType)),
            rawReqOpt));

        Type singleTarget = instWorker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required)],
            false);
        Type singleParam = singleTarget.AsTupleType().TypeParameters()![0];
        Type singleInst = instWorker.InstantiateType(
            singleTarget,
            Checker.NewSimpleTypeMapper(singleParam, instWorker.StringType))!;
        Emit("instantiate.tupleTarget.distinct", !ReferenceEquals(singleInst, singleTarget));
        Emit("instantiate.tupleTarget.kind", (byte)singleInst.Kind());
        Emit("instantiate.tupleTarget.objectFlags", (uint)singleInst.ObjectFlags());
        Emit("instantiate.tupleTarget.target", ReferenceEquals(singleInst.Target(), singleTarget));
        Emit("instantiate.tupleTarget.arg0", ReferenceEquals(
            instWorker.GetTypeArguments(singleInst)![0],
            instWorker.StringType));

        Type rawExtraTuple = instWorker.CreateTypeReference(singleTarget, [workerA, workerB]);
        Type instExtraTuple = instWorker.InstantiateType(rawExtraTuple, workerAB)!;
        Emit("instantiate.tupleExtra.argCount", instWorker.GetTypeArguments(instExtraTuple)!.Length);
        Emit("instantiate.tupleExtra.arg0", ReferenceEquals(
            instWorker.GetTypeArguments(instExtraTuple)![0],
            instWorker.StringType));
        Emit("instantiate.tupleExtra.arg1", ReferenceEquals(
            instWorker.GetTypeArguments(instExtraTuple)![1],
            instWorker.NumberType));
        Emit("instantiate.tupleExtra.elementsCount", instWorker.GetElementTypes(instExtraTuple)!.Length);
        Emit("instantiate.tupleExtra.element0", ReferenceEquals(
            instWorker.GetElementTypes(instExtraTuple)![0],
            instWorker.StringType));

        Type workerArrayNumber = instWorker.CreateTypeReference(
            instWorker.GlobalArrayType!,
            [instWorker.NumberType!]);
        Type workerArrayString = instWorker.CreateTypeReference(
            instWorker.GlobalArrayType!,
            [instWorker.StringType!]);
        Type workerArrayUnion = instWorker.GetUnionType([workerArrayString, workerArrayNumber]);
        Type reqVariadicTarget = instWorker.GetTupleTargetType(
            [new TupleElementInfo(ElementFlags.Required), new TupleElementInfo(ElementFlags.Variadic)],
            false);
        Type rawVariadicTuple = instWorker.CreateTypeReference(reqVariadicTarget, [workerA, workerB]);
        TypeMapper workerToVariadic = Checker.NewTypeMapper(
            [workerA, workerB],
            [instWorker.BooleanType!, workerArrayUnion]);
        Type instVariadicTuple = instWorker.InstantiateType(rawVariadicTuple, workerToVariadic)!;
        Emit("instantiate.tupleVariadic.isUnion", instVariadicTuple.IsUnion());
        Emit("instantiate.tupleVariadic.memberCount", instVariadicTuple.Types()!.Length);
        Emit("instantiate.tupleVariadic.cachedIdentity", ReferenceEquals(
            instVariadicTuple,
            instWorker.CreateNormalizedTupleTypeEx(
                reqVariadicTarget,
                [instWorker.BooleanType!, workerArrayUnion],
                ObjectFlags.None)));
        Type instVariadicFirst = instVariadicTuple.Types()![0];
        Type instVariadicSecond = instVariadicTuple.Types()![1];
        Emit("instantiate.tupleVariadic.sharedTarget", ReferenceEquals(
            instVariadicFirst.TargetTupleType(),
            instVariadicSecond.TargetTupleType()));
        Emit("instantiate.tupleVariadic.firstHead", ReferenceEquals(
            instWorker.GetTypeArguments(instVariadicFirst)![0],
            instWorker.BooleanType));
        Emit("instantiate.tupleVariadic.firstRest", ReferenceEquals(
            instWorker.GetTypeArguments(instVariadicFirst)![1],
            instWorker.NumberType));
        Emit("instantiate.tupleVariadic.secondRest", ReferenceEquals(
            instWorker.GetTypeArguments(instVariadicSecond)![1],
            instWorker.StringType));

        Type tupleRefA = instWorker.CreateTypeReference(singleTarget, [workerA]);
        Type tupleRefB = instWorker.CreateTypeReference(singleTarget, [workerB]);
        Type tupleUnion = instWorker.GetUnionType([tupleRefA, tupleRefB]);
        Type instTupleUnion = instWorker.InstantiateType(tupleUnion, workerAB)!;
        Type expectedTupleNumber = instWorker.CreateTypeReference(singleTarget, [instWorker.NumberType!]);
        Type expectedTupleString = instWorker.CreateTypeReference(singleTarget, [instWorker.StringType!]);
        Type expectedTupleUnion = instWorker.GetUnionType([expectedTupleString, expectedTupleNumber]);
        Emit("instantiate.tupleUnion.identity", ReferenceEquals(instTupleUnion, expectedTupleUnion));
        Emit("instantiate.tupleUnion.memberCount", instTupleUnion.Types()!.Length);
        Emit("instantiate.tupleUnion.firstNumber", ReferenceEquals(
            instTupleUnion.Types()![0],
            expectedTupleNumber));
        Emit("instantiate.tupleUnion.secondString", ReferenceEquals(
            instTupleUnion.Types()![1],
            expectedTupleString));

        Symbol keyAliasSymbol = Symbol.NewSymbol();
        var keyAliasA = new TypeAlias(keyAliasSymbol, [workerA]);
        var keyAliasB = new TypeAlias(keyAliasSymbol, [workerB]);
        Emit("instantiate.key.same", Checker.GetTypeInstantiationKey([workerA, workerB], keyAliasA, false) ==
            Checker.GetTypeInstantiationKey([workerA, workerB], keyAliasA, false));
        Emit("instantiate.key.argOrder", Checker.GetTypeInstantiationKey([workerA, workerB], keyAliasA, false) !=
            Checker.GetTypeInstantiationKey([workerB, workerA], keyAliasA, false));
        Emit("instantiate.key.alias", Checker.GetTypeInstantiationKey([workerA], keyAliasA, false) !=
            Checker.GetTypeInstantiationKey([workerA], keyAliasB, false));
        Emit("instantiate.key.singleSignature", Checker.GetTypeInstantiationKey([workerA], null, false) !=
            Checker.GetTypeInstantiationKey([workerA], null, true));
        Emit("instantiate.key.nilAlias", Checker.GetTypeInstantiationKey([workerA], null, false) ==
            Checker.GetTypeInstantiationKey([workerA], null, false));

        var instNodeFactory = new NodeFactory();
        Node indexDeclaration = instNodeFactory.NewIdentifier("indexDeclaration");
        Node indexComponent1 = instNodeFactory.NewIdentifier("component1");
        Node indexComponent2 = instNodeFactory.NewIdentifier("component2");
        Node[] indexComponents = [indexComponent1, indexComponent2];
        IndexInfo indexOriginal = instWorker.NewIndexInfo(
            workerA,
            workerB,
            true,
            indexDeclaration,
            indexComponents);
        indexOriginal.IndexSymbol = Symbol.NewSymbol();
        Emit("instantiate.index.sameWhenKeyMapped", ReferenceEquals(
            instWorker.InstantiateIndexInfo(
                indexOriginal,
                Checker.NewSimpleTypeMapper(workerA, instWorker.StringType)),
            indexOriginal));
        IndexInfo indexChanged = instWorker.InstantiateIndexInfo(
            indexOriginal,
            Checker.NewSimpleTypeMapper(workerB, instWorker.NumberType));
        Emit("instantiate.index.changed", !ReferenceEquals(indexChanged, indexOriginal));
        Emit("instantiate.index.keyUnchanged", ReferenceEquals(indexChanged.KeyType(), workerA));
        Emit("instantiate.index.valueMapped", ReferenceEquals(indexChanged.ValueType(), instWorker.NumberType));
        Emit("instantiate.index.readonly", indexChanged.IsReadonly());
        Emit("instantiate.index.declaration", ReferenceEquals(indexChanged.Declaration(), indexDeclaration));
        Emit("instantiate.index.componentsIdentity", ReferenceEquals(indexChanged.Components, indexComponents));
        Emit("instantiate.index.indexSymbolNil", indexChanged.IndexSymbol is null);
        IndexInfo indexOther = instWorker.NewIndexInfo(
            workerA,
            workerC,
            false,
            null,
            null);
        IndexInfo[] indexList = [indexOriginal, indexOther];
        IndexInfo[] changedIndexInfos = instWorker.InstantiateIndexInfos(indexList, workerAB)!;
        Emit("instantiate.indexList.changedSlice", !ReferenceEquals(changedIndexInfos, indexList));
        Emit("instantiate.indexList.firstChanged", !ReferenceEquals(changedIndexInfos[0], indexOriginal));
        Emit("instantiate.indexList.firstValue", ReferenceEquals(changedIndexInfos[0].ValueType(), instWorker.NumberType));
        Emit("instantiate.indexList.secondSame", ReferenceEquals(changedIndexInfos[1], indexOther));
        Emit("instantiate.indexList.originalUnchanged", ReferenceEquals(indexList[0], indexOriginal));
        Emit("instantiate.indexList.unchangedSlice", ReferenceEquals(
            instWorker.InstantiateIndexInfos(
                indexList,
                Checker.NewSimpleTypeMapper(instWorker.StringType, instWorker.NumberType)),
            indexList));
        Emit("instantiate.indexList.nil", instWorker.InstantiateIndexInfos(null, workerAB) is null);
        IndexInfo[] emptyIndexInfos = [];
        IndexInfo[]? emptyIndexInfosResult = instWorker.InstantiateIndexInfos(emptyIndexInfos, workerAB);
        Emit("instantiate.indexList.emptyNonNil",
            emptyIndexInfosResult is not null && emptyIndexInfosResult.Length == 0);

        Node workerDeferredNode = instNodeFactory.NewIdentifier("deferredReference");
        Type workerDeferredTarget = instWorker.NewObjectType(ObjectFlags.Interface, null);
        TypeMapper workerDeferredMapper = Checker.NewSimpleTypeMapper(workerA, instWorker.StringType);
        TypeAlias workerDeferredAlias = new(keyAliasSymbol, [workerB]);
        Type workerDeferredCreated = instWorker.CreateDeferredTypeReference(
            workerDeferredTarget,
            workerDeferredNode,
            workerDeferredMapper,
            workerDeferredAlias);
        TypeReference workerDeferredData = workerDeferredCreated.AsTypeReference()!;
        Emit("instantiate.deferred.kind", (byte)workerDeferredCreated.Kind());
        Emit("instantiate.deferred.objectFlags", (uint)workerDeferredCreated.ObjectFlags());
        Emit("instantiate.deferred.target", ReferenceEquals(workerDeferredData.TargetData, workerDeferredTarget));
        Emit("instantiate.deferred.node", ReferenceEquals(workerDeferredData.Node, workerDeferredNode));
        Emit("instantiate.deferred.mapper", ReferenceEquals(workerDeferredData.Mapper, workerDeferredMapper));
        Emit("instantiate.deferred.alias", ReferenceEquals(workerDeferredCreated.AliasValue, workerDeferredAlias));
        Node workerDeferredPlainNode = instNodeFactory.NewIdentifier("deferredPlain");
        workerDeferredPlainNode.Parent = instNodeFactory.NewIdentifier("deferredParent");
        Type workerDeferredPlain = instWorker.CreateDeferredTypeReference(
            workerDeferredTarget,
            workerDeferredPlainNode,
            workerDeferredMapper,
            null);
        Emit("instantiate.deferred.plainAliasNil", workerDeferredPlain.AliasValue is null);
        Emit("instantiate.deferred.plainNode", ReferenceEquals(
            workerDeferredPlain.AsTypeReference()!.Node,
            workerDeferredPlainNode));

        var instObject = new Checker { StrictNullChecks = true, ExactOptionalPropertyTypes = false };
        InitializeTupleOracle(instObject);
        Type objTpA = instObject.NewTypeParameter(null);
        Type objTpB = instObject.NewTypeParameter(null);
        TypeMapper objMapperAString = Checker.NewSimpleTypeMapper(objTpA, instObject.StringType);
        var objFactory = new NodeFactory();

        Node noOuterDecl = objFactory.NewTypeLiteralNode(null);
        Symbol noOuterSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "noOuterAnon");
        noOuterSymbol.SetDeclarations([noOuterDecl]);
        Type noOuterObject = instObject.NewObjectType(ObjectFlags.Anonymous, noOuterSymbol);
        instObject.TypeNodeLinks.Get(noOuterDecl).SetOuterTypeParameters(instObject, Array.Empty<Type>());
        Emit("instantiate.anonymousNoOuter.identity", ReferenceEquals(
            instObject.InstantiateType(noOuterObject, objMapperAString),
            noOuterObject));
        Emit("instantiate.anonymousNoOuter.computedFlag",
            (noOuterObject.ObjectFlags() & ObjectFlags.CouldContainTypeVariablesComputed) != 0);
        Emit("instantiate.anonymousNoOuter.instantiationsNil",
            noOuterObject.AsObjectType()!.Instantiations is null);

        Node anonDecl = objFactory.NewTypeLiteralNode(null);
        Symbol anonSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "anonObject");
        anonSymbol.SetDeclarations([anonDecl]);
        Type anonObject = instObject.NewObjectType(ObjectFlags.Anonymous, anonSymbol);
        instObject.TypeNodeLinks.Get(anonDecl).SetOuterTypeParameters(instObject, [objTpA]);
        Type anonResult = instObject.InstantiateType(anonObject, objMapperAString)!;
        Emit("instantiate.anonymous.distinct", !ReferenceEquals(anonResult, anonObject));
        Emit("instantiate.anonymous.kind", (byte)anonResult.Kind());
        Emit("instantiate.anonymous.flags", (uint)anonResult.Flags());
        Emit("instantiate.anonymous.objectFlags", (uint)anonResult.ObjectFlags());
        Emit("instantiate.anonymous.symbol", ReferenceEquals(anonResult.Symbol(), anonSymbol));
        Emit("instantiate.anonymous.target", ReferenceEquals(anonResult.Target(), anonObject));
        Emit("instantiate.anonymous.mapperDistinct", !ReferenceEquals(
            anonResult.AsObjectType()!.Mapper,
            objMapperAString));
        Emit("instantiate.anonymous.mapperA", ReferenceEquals(
            anonResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.anonymous.mapperB", ReferenceEquals(
            anonResult.AsObjectType()!.Mapper!.Map(objTpB),
            objTpB));
        Emit("instantiate.anonymous.aliasNil", anonResult.AliasValue is null);
        Emit("instantiate.anonymous.cacheCount", anonObject.AsObjectType()!.Instantiations!.Count);
        Emit("instantiate.anonymous.repeatIdentity", ReferenceEquals(
            instObject.InstantiateType(anonObject, objMapperAString),
            anonResult));
        Emit("instantiate.anonymous.identityCache", ReferenceEquals(
            instObject.InstantiateType(anonObject, Checker.NewSimpleTypeMapper(objTpA, objTpA)),
            anonObject));
        Emit("instantiate.anonymous.identityKeepsCount", anonObject.AsObjectType()!.Instantiations!.Count);
        TypeMapper objMapperANumber = Checker.NewSimpleTypeMapper(objTpA, instObject.NumberType);
        Type anonNumberResult = instObject.InstantiateType(anonObject, objMapperANumber)!;
        Emit("instantiate.anonymous.distinctNumber", !ReferenceEquals(anonNumberResult, anonResult));
        Emit("instantiate.anonymous.numberArg", ReferenceEquals(
            anonNumberResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.NumberType));
        Emit("instantiate.anonymous.countAfterNumber", anonObject.AsObjectType()!.Instantiations!.Count);
        Type anonVariableResult = instObject.InstantiateType(
            anonObject,
            Checker.NewSimpleTypeMapper(objTpA, objTpB))!;
        Emit("instantiate.anonymous.variableFlag",
            (anonVariableResult.ObjectFlags() & ObjectFlags.CouldContainTypeVariablesComputed) != 0 &&
            (anonVariableResult.ObjectFlags() & ObjectFlags.CouldContainTypeVariables) != 0);
        Type anonIndirectResult = instObject.InstantiateType(
            anonVariableResult,
            Checker.NewSimpleTypeMapper(objTpB, instObject.NumberType))!;
        Emit("instantiate.anonymous.instantiatedPath", ReferenceEquals(
            anonIndirectResult,
            anonNumberResult));
        Emit("instantiate.anonymous.countAfterIndirect",
            anonObject.AsObjectType()!.Instantiations!.Count);

        Node aliasDecl = objFactory.NewTypeLiteralNode(null);
        Symbol aliasObjectSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "aliasedObject");
        aliasObjectSymbol.SetDeclarations([aliasDecl]);
        Type aliasObject = instObject.NewObjectType(ObjectFlags.Anonymous, aliasObjectSymbol);
        Symbol inputAliasSymbol = instObject.NewSymbol(SymbolFlags.TypeAlias, "InputAlias");
        aliasObject.AliasValue = new TypeAlias(inputAliasSymbol, [objTpA]);
        instObject.TypeNodeLinks.Get(aliasDecl).SetOuterTypeParameters(instObject, [objTpA]);
        Type aliasInstantiated = instObject.InstantiateType(aliasObject, objMapperAString)!;
        Emit("instantiate.anonymousAlias.distinct", !ReferenceEquals(aliasInstantiated.AliasValue, aliasObject.AliasValue));
        Emit("instantiate.anonymousAlias.symbol", ReferenceEquals(
            aliasInstantiated.AliasValue!.Symbol(),
            inputAliasSymbol));
        Emit("instantiate.anonymousAlias.arg", ReferenceEquals(
            aliasInstantiated.AliasValue!.TypeArguments()![0],
            instObject.StringType));
        Emit("instantiate.anonymousAlias.cacheCount", aliasObject.AsObjectType()!.Instantiations!.Count);

        Node overrideDecl = objFactory.NewTypeLiteralNode(null);
        Symbol overrideSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "overrideObject");
        overrideSymbol.SetDeclarations([overrideDecl]);
        Type overrideObject = instObject.NewObjectType(ObjectFlags.Anonymous, overrideSymbol);
        instObject.TypeNodeLinks.Get(overrideDecl).SetOuterTypeParameters(instObject, [objTpA]);
        Symbol overrideAliasSymbol = instObject.NewSymbol(SymbolFlags.TypeAlias, "OverrideAlias");
        var overrideAlias = new TypeAlias(overrideAliasSymbol, [objTpA]);
        Type overrideResult = instObject.InstantiateTypeWithAlias(
            overrideObject,
            objMapperAString,
            overrideAlias)!;
        Emit("instantiate.anonymousOverride.aliasIdentity", ReferenceEquals(
            overrideResult.AliasValue,
            overrideAlias));
        Emit("instantiate.anonymousOverride.aliasArgUnmapped", ReferenceEquals(
            overrideResult.AliasValue!.TypeArguments()![0],
            objTpA));
        Emit("instantiate.anonymousOverride.cacheCount", overrideObject.AsObjectType()!.Instantiations!.Count);

        Node propagatingDecl = objFactory.NewTypeLiteralNode(null);
        Symbol propagatingSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "propagatingObject");
        propagatingSymbol.SetDeclarations([propagatingDecl]);
        Type propagatingObject = instObject.NewObjectType(ObjectFlags.Anonymous, propagatingSymbol);
        propagatingObject.AliasValue = new TypeAlias(overrideAliasSymbol, [instObject.UndefinedWideningType!]);
        instObject.TypeNodeLinks.Get(propagatingDecl).SetOuterTypeParameters(instObject, [objTpA]);
        Type propagatingResult = instObject.InstantiateType(propagatingObject, objMapperAString)!;
        Emit("instantiate.anonymousAlias.propagatingFlag",
            (propagatingResult.ObjectFlags() & ObjectFlags.ContainsWideningType) != 0);

        Node expressionNode = objFactory.NewIdentifier("instantiationExpression");
        Symbol expressionSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "instantiationExpression");
        expressionSymbol.SetDeclarations([expressionNode]);
        Type expressionObject = instObject.NewObjectType(
            ObjectFlags.Anonymous | ObjectFlags.InstantiationExpressionType,
            expressionSymbol);
        expressionObject.AsInstantiationExpressionType().Node = expressionNode;
        instObject.TypeNodeLinks.Get(expressionNode).SetOuterTypeParameters(instObject, [objTpA]);
        Type expressionResult = instObject.InstantiateType(expressionObject, objMapperAString)!;
        Emit("instantiate.expression.distinct", !ReferenceEquals(expressionResult, expressionObject));
        Emit("instantiate.expression.kind", (byte)expressionResult.Kind());
        Emit("instantiate.expression.objectFlags", (uint)expressionResult.ObjectFlags());
        Emit("instantiate.expression.node", ReferenceEquals(
            expressionResult.AsInstantiationExpressionType().Node,
            expressionNode));
        Emit("instantiate.expression.target", ReferenceEquals(expressionResult.Target(), expressionObject));
        Emit("instantiate.expression.mapperA", ReferenceEquals(
            expressionResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.expression.repeatIdentity", ReferenceEquals(
            instObject.InstantiateType(expressionObject, objMapperAString),
            expressionResult));
        Emit("instantiate.expression.cacheCount", expressionObject.AsObjectType()!.Instantiations!.Count);

        Node workerDeferredInstDecl = objFactory.NewIdentifier("deferredInstantiationNode");
        workerDeferredInstDecl.Parent = objFactory.NewIdentifier("deferredInstantiationParent");
        Type workerDeferredInstTarget = instObject.NewObjectType(ObjectFlags.Interface, null);
        TypeNodeLinks workerDeferredInstLinks = instObject.TypeNodeLinks.Get(workerDeferredInstDecl);
        workerDeferredInstLinks.ResolvedType = workerDeferredInstTarget;
        workerDeferredInstLinks.SetOuterTypeParameters(instObject, [objTpA]);
        Type workerDeferredInstInput = instObject.CreateDeferredTypeReference(
            workerDeferredInstTarget,
            workerDeferredInstDecl,
            null,
            null);
        Type workerDeferredInstResult = instObject.InstantiateType(
            workerDeferredInstInput,
            objMapperAString)!;
        Emit("instantiate.deferredObject.distinct", !ReferenceEquals(
            workerDeferredInstResult,
            workerDeferredInstInput));
        Emit("instantiate.deferredObject.kind", (byte)workerDeferredInstResult.Kind());
        Emit("instantiate.deferredObject.objectFlags", (uint)workerDeferredInstResult.ObjectFlags());
        Emit("instantiate.deferredObject.target", ReferenceEquals(
            workerDeferredInstResult.Target(),
            workerDeferredInstTarget));
        Emit("instantiate.deferredObject.mapperA", ReferenceEquals(
            workerDeferredInstResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.deferredObject.aliasNil", workerDeferredInstResult.AliasValue is null);
        Emit("instantiate.deferredObject.repeatIdentity", ReferenceEquals(
            instObject.InstantiateType(workerDeferredInstInput, objMapperAString),
            workerDeferredInstResult));
        Emit("instantiate.deferredObject.cacheCount",
            workerDeferredInstTarget.AsObjectType()!.Instantiations!.Count);

        Node workerDeferredRefDecl = objFactory.NewIdentifier("deferredReferenceObjectNode");
        workerDeferredRefDecl.Parent = objFactory.NewIdentifier("deferredReferenceObjectParent");
        Type workerDeferredRefOrigin = instObject.NewObjectType(ObjectFlags.Interface, null);
        workerDeferredRefOrigin.AsInterfaceType()!.Instantiations = new Dictionary<CacheHashKey, Type>();
        Type workerDeferredRefTarget = instObject.CreateTypeReference(
            workerDeferredRefOrigin,
            [objTpB]);
        TypeNodeLinks workerDeferredRefLinks = instObject.TypeNodeLinks.Get(workerDeferredRefDecl);
        workerDeferredRefLinks.ResolvedType = workerDeferredRefTarget;
        workerDeferredRefLinks.SetOuterTypeParameters(instObject, [objTpA]);
        Type workerDeferredRefInput = instObject.CreateDeferredTypeReference(
            workerDeferredRefTarget,
            workerDeferredRefDecl,
            null,
            null);
        Type workerDeferredRefResult = instObject.InstantiateType(
            workerDeferredRefInput,
            objMapperAString)!;
        TypeReference workerDeferredRefData = workerDeferredRefResult.AsTypeReference()!;
        Emit("instantiate.deferredReferenceObject.distinct", !ReferenceEquals(
            workerDeferredRefResult,
            workerDeferredRefInput));
        Emit("instantiate.deferredReferenceObject.kind", (byte)workerDeferredRefResult.Kind());
        Emit("instantiate.deferredReferenceObject.objectFlags", (uint)workerDeferredRefResult.ObjectFlags());
        Emit("instantiate.deferredReferenceObject.target", ReferenceEquals(
            workerDeferredRefData.TargetData,
            workerDeferredRefTarget));
        Emit("instantiate.deferredReferenceObject.node", ReferenceEquals(
            workerDeferredRefData.Node,
            workerDeferredRefDecl));
        Emit("instantiate.deferredReferenceObject.mapperA", ReferenceEquals(
            workerDeferredRefData.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.deferredReferenceObject.argsNil",
            workerDeferredRefData.ResolvedTypeArguments is null);
        Emit("instantiate.deferredReferenceObject.aliasNil",
            workerDeferredRefResult.AliasValue is null);
        Emit("instantiate.deferredReferenceObject.repeatIdentity", ReferenceEquals(
            instObject.InstantiateType(workerDeferredRefInput, objMapperAString),
            workerDeferredRefResult));
        Emit("instantiate.deferredReferenceObject.cacheCount",
            workerDeferredRefTarget.AsObjectType()!.Instantiations!.Count);

        MappedTypeNode mappedTypeDeclaration = NodeCasts.AsMappedTypeNode(
            objFactory.NewMappedTypeNode(null, null, null, null, null, null));
        Type mappedOriginalParameter = instObject.NewTypeParameter(
            instObject.NewSymbol(SymbolFlags.TypeParameter, "P"));
        Type mappedSource = instObject.NewObjectType(ObjectFlags.Mapped, null);
        mappedSource.AsMappedType().Declaration = mappedTypeDeclaration;
        mappedSource.AsMappedType().TypeParameterData = mappedOriginalParameter;
        Type mappedInstantiated = instObject.InstantiateAnonymousType(
            mappedSource,
            objMapperAString,
            null);
        Type mappedFreshParameter = mappedInstantiated.AsMappedType().TypeParameterData!;
        Emit("instantiate.anonymousMapped.distinct", !ReferenceEquals(mappedInstantiated, mappedSource));
        Emit("instantiate.anonymousMapped.kind", (byte)mappedInstantiated.Kind());
        Emit("instantiate.anonymousMapped.objectFlags", (uint)mappedInstantiated.ObjectFlags());
        Emit("instantiate.anonymousMapped.declaration", ReferenceEquals(
            mappedInstantiated.AsMappedType().Declaration,
            mappedTypeDeclaration));
        Emit("instantiate.anonymousMapped.target", ReferenceEquals(
            mappedInstantiated.Target(),
            mappedSource));
        Emit("instantiate.anonymousMapped.freshDistinct", !ReferenceEquals(
            mappedFreshParameter,
            mappedOriginalParameter));
        Emit("instantiate.anonymousMapped.freshSymbol", ReferenceEquals(
            mappedFreshParameter.Symbol(),
            mappedOriginalParameter.Symbol()));
        Emit("instantiate.anonymousMapped.freshTarget", ReferenceEquals(
            mappedFreshParameter.AsTypeParameter().TargetData,
            mappedOriginalParameter));
        Emit("instantiate.anonymousMapped.freshMapper", ReferenceEquals(
            mappedFreshParameter.AsTypeParameter().Mapper,
            mappedInstantiated.AsObjectType()!.Mapper));
        Emit("instantiate.anonymousMapped.outerMap", ReferenceEquals(
            mappedInstantiated.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.anonymousMapped.innerMap", ReferenceEquals(
            mappedInstantiated.AsObjectType()!.Mapper!.Map(mappedOriginalParameter),
            mappedFreshParameter));
        Emit("instantiate.anonymousMapped.sourceUnchanged", ReferenceEquals(
            mappedSource.AsMappedType().TypeParameterData,
            mappedOriginalParameter));

        Node mappedFallbackParameterNode = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("P"),
            null,
            null,
            null);
        Symbol mappedFallbackParameterSymbol = instObject.NewSymbol(
            SymbolFlags.TypeParameter,
            "P");
        ((TypeParameterDeclaration)mappedFallbackParameterNode).Symbol = mappedFallbackParameterSymbol;
        MappedTypeNode mappedFallbackDeclaration = NodeCasts.AsMappedTypeNode(
            objFactory.NewMappedTypeNode(
                null,
                mappedFallbackParameterNode,
                null,
                null,
                null,
                null));
        Type mappedFallbackSource = instObject.NewObjectType(ObjectFlags.Mapped, null);
        mappedFallbackSource.AsMappedType().Declaration = mappedFallbackDeclaration;
        Type mappedFallbackResult = instObject.InstantiateAnonymousType(
            mappedFallbackSource,
            objMapperAString,
            null);
        Type mappedFallbackOriginal = mappedFallbackSource.AsMappedType().TypeParameterData!;
        Type mappedFallbackFresh = mappedFallbackResult.AsMappedType().TypeParameterData!;
        Emit("instantiate.anonymousMapped.fallbackCached", mappedFallbackOriginal is not null);
        Emit("instantiate.anonymousMapped.fallbackSymbol", ReferenceEquals(
            mappedFallbackOriginal!.Symbol(),
            mappedFallbackParameterSymbol));
        Emit("instantiate.anonymousMapped.fallbackFreshTarget", ReferenceEquals(
            mappedFallbackFresh.AsTypeParameter().TargetData,
            mappedFallbackOriginal));
        Emit("instantiate.anonymousMapped.fallbackOuterMap", ReferenceEquals(
            mappedFallbackResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));

        Node lazyNoOuterDecl = objFactory.NewTypeLiteralNode(null);
        Symbol lazyNoOuterSymbol = instObject.NewSymbol(SymbolFlags.ObjectLiteral, "lazyNoOuter");
        lazyNoOuterSymbol.SetDeclarations([lazyNoOuterDecl]);
        Type lazyNoOuterObject = instObject.NewObjectType(ObjectFlags.Anonymous, lazyNoOuterSymbol);
        uint lazyNoOuterCount = instObject.TotalInstantiationCount;
        Type lazyNoOuterResult = instObject.InstantiateType(lazyNoOuterObject, objMapperAString)!;
        Type[]? lazyNoOuterLinks = instObject.TypeNodeLinks.Get(lazyNoOuterDecl).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.noParent.identity", ReferenceEquals(lazyNoOuterResult, lazyNoOuterObject));
        Emit("instantiate.lazyOuter.noParent.links", lazyNoOuterLinks is not null);
        Emit("instantiate.lazyOuter.noParent.length", lazyNoOuterLinks?.Length ?? -1);
        Emit("instantiate.lazyOuter.noParent.instantiationsNil",
            lazyNoOuterObject.AsObjectType()!.Instantiations is null);
        Emit("instantiate.lazyOuter.noParent.delta", instObject.TotalInstantiationCount - lazyNoOuterCount);

        Node referencedParamDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol referencedParamSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)referencedParamDecl).Symbol = referencedParamSymbol;
        referencedParamSymbol.SetDeclarations([referencedParamDecl]);
        Type referencedParamType = instObject.GetDeclaredTypeOfTypeParameter(referencedParamSymbol);
        Node referencedTypeNode = objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), null);
        instObject.SymbolNodeLinks.Get(referencedTypeNode).ResolvedSymbol = referencedParamSymbol;
        TypeLiteralNode referencedLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(objFactory.NewNodeList([referencedTypeNode])));
        Symbol referencedLiteralSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "referencedLiteral");
        referencedLiteralSymbol.SetDeclarations([referencedLiteralNode]);
        referencedLiteralNode.Symbol = referencedLiteralSymbol;
        Node referencedAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("ReferencedAlias"),
            objFactory.NewNodeList([referencedParamDecl]),
            referencedLiteralNode);
        referencedLiteralNode.Parent = referencedAliasDecl;
        referencedParamDecl.Parent = referencedAliasDecl;
        Type referencedLiteralObject = instObject.NewObjectType(ObjectFlags.Anonymous, referencedLiteralSymbol);
        Type referencedResult = instObject.InstantiateType(
            referencedLiteralObject,
            Checker.NewSimpleTypeMapper(referencedParamType, instObject.StringType))!;
        Type[]? referencedOuter = instObject.TypeNodeLinks.Get(referencedLiteralNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.alias.distinct", !ReferenceEquals(referencedResult, referencedLiteralObject));
        Emit("instantiate.lazyOuter.alias.links", referencedOuter is not null && referencedOuter.Length == 1);
        Emit("instantiate.lazyOuter.alias.param", referencedOuter is { Length: 1 } &&
            ReferenceEquals(referencedOuter[0], referencedParamType));
        Emit("instantiate.lazyOuter.alias.mapped", ReferenceEquals(
            referencedResult.AsObjectType()!.Mapper!.Map(referencedParamType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.alias.cacheCount",
            referencedLiteralObject.AsObjectType()!.Instantiations!.Count);
        Emit("instantiate.lazyOuter.alias.identity", ReferenceEquals(
            instObject.InstantiateType(
                referencedLiteralObject,
                Checker.NewSimpleTypeMapper(referencedParamType, referencedParamType)),
            referencedLiteralObject));
        Emit("instantiate.lazyOuter.alias.repeat", ReferenceEquals(
            instObject.InstantiateType(
                referencedLiteralObject,
                Checker.NewSimpleTypeMapper(referencedParamType, instObject.StringType)),
            referencedResult));

        Node filteredTDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol filteredTSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)filteredTDecl).Symbol = filteredTSymbol;
        filteredTSymbol.SetDeclarations([filteredTDecl]);
        Type filteredTType = instObject.GetDeclaredTypeOfTypeParameter(filteredTSymbol);
        Node filteredUDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("U"),
            null,
            null,
            null);
        Symbol filteredUSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "U");
        ((TypeParameterDeclaration)filteredUDecl).Symbol = filteredUSymbol;
        filteredUSymbol.SetDeclarations([filteredUDecl]);
        Type filteredUType = instObject.GetDeclaredTypeOfTypeParameter(filteredUSymbol);
        Node filteredTypeNode = objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), null);
        instObject.SymbolNodeLinks.Get(filteredTypeNode).ResolvedSymbol = filteredTSymbol;
        TypeLiteralNode filteredLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(objFactory.NewNodeList([filteredTypeNode])));
        Symbol filteredLiteralSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "filteredLiteral");
        filteredLiteralSymbol.SetDeclarations([filteredLiteralNode]);
        filteredLiteralNode.Symbol = filteredLiteralSymbol;
        Node filteredAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("FilteredAlias"),
            objFactory.NewNodeList([filteredTDecl, filteredUDecl]),
            filteredLiteralNode);
        filteredLiteralNode.Parent = filteredAliasDecl;
        filteredTDecl.Parent = filteredAliasDecl;
        filteredUDecl.Parent = filteredAliasDecl;
        Type filteredLiteralObject = instObject.NewObjectType(ObjectFlags.Anonymous, filteredLiteralSymbol);
        Type filteredResult = instObject.InstantiateType(
            filteredLiteralObject,
            Checker.NewTypeMapper(
                [filteredTType, filteredUType],
                [instObject.StringType!, instObject.NumberType!]))!;
        Type[]? filteredOuter = instObject.TypeNodeLinks.Get(filteredLiteralNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.filtered.links", filteredOuter is not null && filteredOuter.Length == 1);
        Emit("instantiate.lazyOuter.filtered.param", filteredOuter is { Length: 1 } &&
            ReferenceEquals(filteredOuter[0], filteredTType));
        Emit("instantiate.lazyOuter.filtered.mapperT", ReferenceEquals(
            filteredResult.AsObjectType()!.Mapper!.Map(filteredTType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.filtered.mapperU", ReferenceEquals(
            filteredResult.AsObjectType()!.Mapper!.Map(filteredUType),
            filteredUType));

        Node unfilteredTDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol unfilteredTSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)unfilteredTDecl).Symbol = unfilteredTSymbol;
        unfilteredTSymbol.SetDeclarations([unfilteredTDecl]);
        Type unfilteredTType = instObject.GetDeclaredTypeOfTypeParameter(unfilteredTSymbol);
        Node unfilteredUDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("U"),
            null,
            null,
            null);
        Symbol unfilteredUSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "U");
        ((TypeParameterDeclaration)unfilteredUDecl).Symbol = unfilteredUSymbol;
        unfilteredUSymbol.SetDeclarations([unfilteredUDecl]);
        Type unfilteredUType = instObject.GetDeclaredTypeOfTypeParameter(unfilteredUSymbol);
        Node unfilteredTypeNode = objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), null);
        instObject.SymbolNodeLinks.Get(unfilteredTypeNode).ResolvedSymbol = unfilteredTSymbol;
        TypeLiteralNode unfilteredLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(objFactory.NewNodeList([unfilteredTypeNode])));
        Symbol unfilteredLiteralSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "unfilteredLiteral");
        unfilteredLiteralSymbol.SetDeclarations([unfilteredLiteralNode]);
        unfilteredLiteralNode.Symbol = unfilteredLiteralSymbol;
        Node unfilteredAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("UnfilteredAlias"),
            objFactory.NewNodeList([unfilteredTDecl, unfilteredUDecl]),
            unfilteredLiteralNode);
        unfilteredLiteralNode.Parent = unfilteredAliasDecl;
        unfilteredTDecl.Parent = unfilteredAliasDecl;
        unfilteredUDecl.Parent = unfilteredAliasDecl;
        Type unfilteredLiteralObject = instObject.NewObjectType(ObjectFlags.Anonymous, unfilteredLiteralSymbol);
        Symbol unfilteredAliasSymbol = instObject.NewSymbol(SymbolFlags.TypeAlias, "UnfilteredAlias");
        unfilteredLiteralObject.AliasValue = new TypeAlias(
            unfilteredAliasSymbol,
            [unfilteredTType, unfilteredUType]);
        Type unfilteredResult = instObject.InstantiateType(
            unfilteredLiteralObject,
            Checker.NewTypeMapper(
                [unfilteredTType, unfilteredUType],
                [instObject.StringType!, instObject.NumberType!]))!;
        Type[]? unfilteredOuter = instObject.TypeNodeLinks.Get(unfilteredLiteralNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.unfiltered.links", unfilteredOuter is not null && unfilteredOuter.Length == 2);
        Emit("instantiate.lazyOuter.unfiltered.first", unfilteredOuter is { Length: 2 } &&
            ReferenceEquals(unfilteredOuter[0], unfilteredTType));
        Emit("instantiate.lazyOuter.unfiltered.second", unfilteredOuter is { Length: 2 } &&
            ReferenceEquals(unfilteredOuter[1], unfilteredUType));
        Emit("instantiate.lazyOuter.unfiltered.mapperT", ReferenceEquals(
            unfilteredResult.AsObjectType()!.Mapper!.Map(unfilteredTType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.unfiltered.mapperU", ReferenceEquals(
            unfilteredResult.AsObjectType()!.Mapper!.Map(unfilteredUType),
            instObject.NumberType));
        Emit("instantiate.lazyOuter.unfiltered.aliasArgs",
            unfilteredResult.AliasValue?.TypeArguments() is [var firstAliasArg, var secondAliasArg] &&
            ReferenceEquals(firstAliasArg, instObject.StringType) &&
            ReferenceEquals(secondAliasArg, instObject.NumberType));

        Node deferredOuterParamDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol deferredOuterParamSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)deferredOuterParamDecl).Symbol = deferredOuterParamSymbol;
        deferredOuterParamSymbol.SetDeclarations([deferredOuterParamDecl]);
        Type deferredOuterParamType = instObject.GetDeclaredTypeOfTypeParameter(deferredOuterParamSymbol);
        Node deferredOuterRefNode = objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), null);
        instObject.SymbolNodeLinks.Get(deferredOuterRefNode).ResolvedSymbol = deferredOuterParamSymbol;
        Node deferredOuterAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("DeferredAlias"),
            objFactory.NewNodeList([deferredOuterParamDecl]),
            deferredOuterRefNode);
        deferredOuterRefNode.Parent = deferredOuterAliasDecl;
        deferredOuterParamDecl.Parent = deferredOuterAliasDecl;
        Type deferredOuterTarget = instObject.NewObjectType(ObjectFlags.Interface, null);
        instObject.TypeNodeLinks.Get(deferredOuterRefNode).ResolvedType = deferredOuterTarget;
        Type deferredOuterInput = instObject.CreateDeferredTypeReference(
            deferredOuterTarget,
            deferredOuterRefNode,
            null,
            null);
        Type deferredOuterResult = instObject.InstantiateType(
            deferredOuterInput,
            Checker.NewSimpleTypeMapper(deferredOuterParamType, instObject.StringType))!;
        Type[]? deferredOuterParameters =
            instObject.TypeNodeLinks.Get(deferredOuterRefNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.reference.distinct", !ReferenceEquals(deferredOuterResult, deferredOuterInput));
        Emit("instantiate.lazyOuter.reference.links", deferredOuterParameters is not null &&
            deferredOuterParameters.Length == 1);
        Emit("instantiate.lazyOuter.reference.param", deferredOuterParameters is { Length: 1 } &&
            ReferenceEquals(deferredOuterParameters[0], deferredOuterParamType));
        Emit("instantiate.lazyOuter.reference.target",
            ReferenceEquals(deferredOuterResult.Target(), deferredOuterTarget));
        Emit("instantiate.lazyOuter.reference.mapped", ReferenceEquals(
            deferredOuterResult.AsObjectType()!.Mapper!.Map(deferredOuterParamType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.reference.cacheCount",
            deferredOuterTarget.AsObjectType()!.Instantiations!.Count);

        Node expressionOuterParamDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol expressionOuterParamSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)expressionOuterParamDecl).Symbol = expressionOuterParamSymbol;
        expressionOuterParamSymbol.SetDeclarations([expressionOuterParamDecl]);
        Type expressionOuterParamType = instObject.GetDeclaredTypeOfTypeParameter(expressionOuterParamSymbol);
        Node expressionOuterRefNode = objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), null);
        instObject.SymbolNodeLinks.Get(expressionOuterRefNode).ResolvedSymbol = expressionOuterParamSymbol;
        Node expressionOuterAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("ExpressionAlias"),
            objFactory.NewNodeList([expressionOuterParamDecl]),
            expressionOuterRefNode);
        expressionOuterRefNode.Parent = expressionOuterAliasDecl;
        expressionOuterParamDecl.Parent = expressionOuterAliasDecl;
        Symbol expressionOuterSymbol = instObject.NewSymbol(
            SymbolFlags.ObjectLiteral,
            "expressionOuter");
        expressionOuterSymbol.SetDeclarations([expressionOuterRefNode]);
        Type expressionOuterObject = instObject.NewObjectType(
            ObjectFlags.Anonymous | ObjectFlags.InstantiationExpressionType,
            expressionOuterSymbol);
        expressionOuterObject.AsInstantiationExpressionType().Node = expressionOuterRefNode;
        Type expressionOuterResult = instObject.InstantiateType(
            expressionOuterObject,
            Checker.NewSimpleTypeMapper(expressionOuterParamType, instObject.StringType))!;
        Type[]? expressionOuterParameters =
            instObject.TypeNodeLinks.Get(expressionOuterRefNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.expression.distinct",
            !ReferenceEquals(expressionOuterResult, expressionOuterObject));
        Emit("instantiate.lazyOuter.expression.links", expressionOuterParameters is not null &&
            expressionOuterParameters.Length == 1);
        Emit("instantiate.lazyOuter.expression.param", expressionOuterParameters is { Length: 1 } &&
            ReferenceEquals(expressionOuterParameters[0], expressionOuterParamType));
        Emit("instantiate.lazyOuter.expression.node", ReferenceEquals(
            expressionOuterResult.AsInstantiationExpressionType().Node,
            expressionOuterRefNode));
        Emit("instantiate.lazyOuter.expression.mapped", ReferenceEquals(
            expressionOuterResult.AsObjectType()!.Mapper!.Map(expressionOuterParamType),
            instObject.StringType));

        Node mappedOuterDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("Outer"),
            null,
            null,
            null);
        Symbol mappedOuterSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "Outer");
        ((TypeParameterDeclaration)mappedOuterDecl).Symbol = mappedOuterSymbol;
        mappedOuterSymbol.SetDeclarations([mappedOuterDecl]);
        Type mappedOuterType = instObject.GetDeclaredTypeOfTypeParameter(mappedOuterSymbol);
        Node mappedInnerDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("P"),
            null,
            null,
            null);
        Symbol mappedInnerSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "P");
        ((TypeParameterDeclaration)mappedInnerDecl).Symbol = mappedInnerSymbol;
        mappedInnerSymbol.SetDeclarations([mappedInnerDecl]);
        Type mappedInnerType = instObject.GetDeclaredTypeOfTypeParameter(mappedInnerSymbol);
        TypeLiteralNode mappedInnerLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(null));
        Symbol mappedInnerLiteralSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "mappedInnerLiteral");
        mappedInnerLiteralSymbol.SetDeclarations([mappedInnerLiteralNode]);
        mappedInnerLiteralNode.Symbol = mappedInnerLiteralSymbol;
        Node mappedParentNode = objFactory.NewMappedTypeNode(
            null,
            mappedInnerDecl,
            null,
            null,
            mappedInnerLiteralNode,
            null);
        mappedInnerLiteralNode.Parent = mappedParentNode;
        mappedInnerDecl.Parent = mappedParentNode;
        Node mappedOuterAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("MappedOuterAlias"),
            objFactory.NewNodeList([mappedOuterDecl]),
            mappedParentNode);
        mappedParentNode.Parent = mappedOuterAliasDecl;
        mappedOuterDecl.Parent = mappedOuterAliasDecl;
        Type mappedInnerLiteralObject = instObject.NewObjectType(
            ObjectFlags.Anonymous,
            mappedInnerLiteralSymbol);
        mappedInnerLiteralObject.AliasValue = new TypeAlias(
            instObject.NewSymbol(SymbolFlags.TypeAlias, "MappedInnerAlias"),
            [mappedOuterType, mappedInnerType]);
        Type mappedInnerResult = instObject.InstantiateType(
            mappedInnerLiteralObject,
            Checker.NewTypeMapper(
                [mappedOuterType, mappedInnerType],
                [instObject.StringType!, instObject.NumberType!]))!;
        Type[]? mappedInnerOuter =
            instObject.TypeNodeLinks.Get(mappedInnerLiteralNode).GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.mapped.links", mappedInnerOuter is not null &&
            mappedInnerOuter.Length == 2);
        Emit("instantiate.lazyOuter.mapped.outer", mappedInnerOuter is { Length: 2 } &&
            ReferenceEquals(mappedInnerOuter[0], mappedOuterType));
        Emit("instantiate.lazyOuter.mapped.inner", mappedInnerOuter is { Length: 2 } &&
            ReferenceEquals(mappedInnerOuter[1], mappedInnerType));
        Emit("instantiate.lazyOuter.mapped.mapperOuter", ReferenceEquals(
            mappedInnerResult.AsObjectType()!.Mapper!.Map(mappedOuterType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.mapped.mapperInner", ReferenceEquals(
            mappedInnerResult.AsObjectType()!.Mapper!.Map(mappedInnerType),
            instObject.NumberType));

        Node conditionalOuterDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("Outer"),
            null,
            null,
            null);
        Symbol conditionalOuterSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "Outer");
        ((TypeParameterDeclaration)conditionalOuterDecl).Symbol = conditionalOuterSymbol;
        conditionalOuterSymbol.SetDeclarations([conditionalOuterDecl]);
        Type conditionalOuterType = instObject.GetDeclaredTypeOfTypeParameter(conditionalOuterSymbol);
        Symbol conditionalInferSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "Infer");
        Type conditionalInferType = instObject.GetDeclaredTypeOfTypeParameter(conditionalInferSymbol);
        ConditionalTypeNode conditionalParentNode = NodeCasts.AsConditionalTypeNode(
            objFactory.NewConditionalTypeNode(
                objFactory.NewIdentifier("check"),
                null,
                null,
                null));
        conditionalParentNode.Locals = SymbolTable.NewSymbolTable();
        conditionalParentNode.Locals.Set("Infer", conditionalInferSymbol);
        TypeLiteralNode conditionalInnerLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(null));
        Symbol conditionalInnerLiteralSymbol = instObject.NewSymbol(
            SymbolFlags.TypeLiteral,
            "conditionalInnerLiteral");
        conditionalInnerLiteralSymbol.SetDeclarations([conditionalInnerLiteralNode]);
        conditionalInnerLiteralNode.Symbol = conditionalInnerLiteralSymbol;
        conditionalInnerLiteralNode.Parent = conditionalParentNode;
        Node conditionalOuterAliasDecl = objFactory.NewTypeAliasDeclaration(
            null,
            objFactory.NewIdentifier("ConditionalOuterAlias"),
            objFactory.NewNodeList([conditionalOuterDecl]),
            conditionalParentNode);
        conditionalParentNode.Parent = conditionalOuterAliasDecl;
        conditionalOuterDecl.Parent = conditionalOuterAliasDecl;
        Type conditionalInnerLiteralObject = instObject.NewObjectType(
            ObjectFlags.Anonymous,
            conditionalInnerLiteralSymbol);
        conditionalInnerLiteralObject.AliasValue = new TypeAlias(
            instObject.NewSymbol(SymbolFlags.TypeAlias, "ConditionalInnerAlias"),
            [conditionalOuterType, conditionalInferType]);
        Type conditionalInnerResult = instObject.InstantiateType(
            conditionalInnerLiteralObject,
            Checker.NewTypeMapper(
                [conditionalOuterType, conditionalInferType],
                [instObject.StringType!, instObject.NumberType!]))!;
        Type[]? conditionalInnerOuter = instObject.TypeNodeLinks
            .Get(conditionalInnerLiteralNode)
            .GetOuterTypeParameters();
        Emit("instantiate.lazyOuter.conditional.links", conditionalInnerOuter is not null &&
            conditionalInnerOuter.Length == 2);
        Emit("instantiate.lazyOuter.conditional.outer", conditionalInnerOuter is { Length: 2 } &&
            ReferenceEquals(conditionalInnerOuter[0], conditionalOuterType));
        Emit("instantiate.lazyOuter.conditional.infer", conditionalInnerOuter is { Length: 2 } &&
            ReferenceEquals(conditionalInnerOuter[1], conditionalInferType));
        Emit("instantiate.lazyOuter.conditional.mapperOuter", ReferenceEquals(
            conditionalInnerResult.AsObjectType()!.Mapper!.Map(conditionalOuterType),
            instObject.StringType));
        Emit("instantiate.lazyOuter.conditional.mapperInfer", ReferenceEquals(
            conditionalInnerResult.AsObjectType()!.Mapper!.Map(conditionalInferType),
            instObject.NumberType));

        Node thisOwnDecl = objFactory.NewTypeParameterDeclaration(
            null,
            objFactory.NewIdentifier("T"),
            null,
            null,
            null);
        Symbol thisOwnSymbol = instObject.NewSymbol(SymbolFlags.TypeParameter, "T");
        ((TypeParameterDeclaration)thisOwnDecl).Symbol = thisOwnSymbol;
        thisOwnSymbol.SetDeclarations([thisOwnDecl]);
        Type thisOwnType = instObject.GetDeclaredTypeOfTypeParameter(thisOwnSymbol);
        InterfaceDeclaration thisInterfaceNode = NodeCasts.AsInterfaceDeclaration(
            objFactory.NewInterfaceDeclaration(
                null,
                objFactory.NewIdentifier("Container"),
                objFactory.NewNodeList([thisOwnDecl]),
                null,
                null));
        Symbol thisInterfaceSymbol = instObject.NewSymbol(SymbolFlags.Interface, "Container");
        thisInterfaceNode.Symbol = thisInterfaceSymbol;
        thisInterfaceSymbol.SetDeclarations([thisInterfaceNode]);
        thisOwnDecl.Parent = thisInterfaceNode;
        TypeLiteralNode thisLiteralNode = NodeCasts.AsTypeLiteralNode(
            objFactory.NewTypeLiteralNode(null));
        Symbol thisLiteralSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "thisLiteral");
        thisLiteralSymbol.SetDeclarations([thisLiteralNode]);
        thisLiteralNode.Symbol = thisLiteralSymbol;
        thisLiteralNode.Parent = thisInterfaceNode;
        Type thisLiteralObject = instObject.NewObjectType(ObjectFlags.Anonymous, thisLiteralSymbol);
        thisLiteralObject.AliasValue = new TypeAlias(
            instObject.NewSymbol(SymbolFlags.TypeAlias, "ThisAlias"),
            [thisOwnType]);
        Type thisResult = instObject.InstantiateType(
            thisLiteralObject,
            Checker.NewTypeMapper(
                [thisOwnType],
                [instObject.StringType!]))!;
        Type[]? thisOuter = instObject.TypeNodeLinks.Get(thisLiteralNode).GetOuterTypeParameters();
        Type? discoveredThisType = thisOuter is { Length: 2 } ? thisOuter[1] : null;
        Emit("instantiate.lazyOuter.this.links", thisOuter is not null && thisOuter.Length == 2);
        Emit("instantiate.lazyOuter.this.own", thisOuter is { Length: 2 } &&
            ReferenceEquals(thisOuter[0], thisOwnType));
        Emit("instantiate.lazyOuter.this.flag", discoveredThisType is not null &&
            discoveredThisType.AsTypeParameter().IsThisTypeData);
        Emit("instantiate.lazyOuter.this.symbol", discoveredThisType is not null &&
            ReferenceEquals(discoveredThisType.SymbolValue, thisInterfaceSymbol));
        if (discoveredThisType is not null)
        {
            Type thisMappedResult = instObject.InstantiateType(
                thisLiteralObject,
                Checker.NewTypeMapper(
                    [thisOwnType, discoveredThisType],
                    [instObject.NumberType!, instObject.BooleanType!]))!;
            Emit("instantiate.lazyOuter.this.mapped", ReferenceEquals(
                thisMappedResult.AsObjectType()!.Mapper!.Map(discoveredThisType),
                instObject.BooleanType));
        }
        else
        {
            Emit("instantiate.lazyOuter.this.mapped", false);
        }

        Symbol workerMappedSymbol = instObject.NewSymbol(SymbolFlags.TypeLiteral, "workerMapped");
        workerMappedSymbol.SetDeclarations([mappedTypeDeclaration]);
        Type workerMappedSource = instObject.NewObjectType(ObjectFlags.Mapped, workerMappedSymbol);
        workerMappedSource.AsMappedType().Declaration = mappedTypeDeclaration;
        workerMappedSource.AsMappedType().TypeParameterData = mappedOriginalParameter;
        instObject.TypeNodeLinks.Get(mappedTypeDeclaration).SetOuterTypeParameters(instObject, [objTpA]);
        Type workerMappedResult = instObject.InstantiateType(
            workerMappedSource,
            objMapperAString)!;
        Emit("instantiate.workerMapped.distinct", !ReferenceEquals(workerMappedResult, workerMappedSource));
        Emit("instantiate.workerMapped.objectFlags", (uint)workerMappedResult.ObjectFlags());
        Emit("instantiate.workerMapped.target", ReferenceEquals(
            workerMappedResult.Target(),
            workerMappedSource));
        Emit("instantiate.workerMapped.mapperA", ReferenceEquals(
            workerMappedResult.AsObjectType()!.Mapper!.Map(objTpA),
            instObject.StringType));
        Emit("instantiate.workerMapped.freshTarget", ReferenceEquals(
            workerMappedResult.AsMappedType().TypeParameterData!.AsTypeParameter().TargetData,
            mappedOriginalParameter));
        Emit("instantiate.workerMapped.repeat", ReferenceEquals(
            instObject.InstantiateType(workerMappedSource, objMapperAString),
            workerMappedResult));

        var constraintOracleChecker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
        };
        InitializeTupleOracle(constraintOracleChecker);
        constraintOracleChecker.StringNumberSymbolType = constraintOracleChecker.GetUnionType(
            [
                constraintOracleChecker.StringType!,
                constraintOracleChecker.NumberType!,
                constraintOracleChecker.ESSymbolType!,
            ]);
        var constraintFactory = new NodeFactory();
        Node constraintRootStatement = constraintFactory.NewExpressionStatement(
            constraintFactory.NewIdentifier("root"));

        (Node InferNode, Type ParameterType, Symbol Symbol) MakeConstraintInfer(string name)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetFlags(SymbolFlags.TypeParameter);
            Node declaration = constraintFactory.NewTypeParameterDeclaration(
                null,
                constraintFactory.NewIdentifier(name),
                null,
                null,
                null);
            NodeCasts.AsTypeParameterDeclaration(declaration).Symbol = symbol;
            symbol.SetDeclarations([declaration]);
            Node inferNode = constraintFactory.NewInferTypeNode(declaration);
            declaration.Parent = inferNode;
            return (inferNode, constraintOracleChecker.GetDeclaredTypeOfTypeParameter(symbol), symbol);
        }

        Symbol constraintExplicitSymbol = Symbol.NewSymbol();
        constraintExplicitSymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintExplicitConstraintNode = constraintFactory.NewKeywordTypeNode(Kind.StringKeyword);
        Node constraintExplicitDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("T"),
            constraintExplicitConstraintNode,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintExplicitDeclaration).Symbol = constraintExplicitSymbol;
        constraintExplicitSymbol.SetDeclarations([constraintExplicitDeclaration]);
        Node constraintExplicitAliasBody = constraintFactory.NewIdentifier("ExplicitBody");
        Node constraintExplicitAlias = constraintFactory.NewTypeAliasDeclaration(
            null,
            constraintFactory.NewIdentifier("ExplicitAlias"),
            null,
            constraintExplicitAliasBody);
        constraintExplicitAliasBody.Parent = constraintExplicitAlias;
        constraintExplicitDeclaration.Parent = constraintExplicitAlias;
        constraintExplicitConstraintNode.Parent = constraintExplicitDeclaration;
        Type constraintExplicitType = constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintExplicitSymbol);
        Type? constraintExplicitResult = constraintOracleChecker.GetConstraintFromTypeParameter(constraintExplicitType);
        Emit("constraint.explicit.identity", ReferenceEquals(constraintExplicitResult, constraintOracleChecker.StringType));
        Emit("constraint.explicit.cached", ReferenceEquals(
            constraintExplicitType.AsTypeParameter().Constraint,
            constraintExplicitResult));

        Symbol constraintAnySymbol = Symbol.NewSymbol();
        constraintAnySymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintAnyConstraintNode = constraintFactory.NewKeywordTypeNode(Kind.AnyKeyword);
        Node constraintAnyDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("A"),
            constraintAnyConstraintNode,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintAnyDeclaration).Symbol = constraintAnySymbol;
        constraintAnySymbol.SetDeclarations([constraintAnyDeclaration]);
        Node constraintAnyAliasBody = constraintFactory.NewIdentifier("AnyBody");
        Node constraintAnyAlias = constraintFactory.NewTypeAliasDeclaration(
            null,
            constraintFactory.NewIdentifier("AnyAlias"),
            null,
            constraintAnyAliasBody);
        constraintAnyAliasBody.Parent = constraintAnyAlias;
        constraintAnyDeclaration.Parent = constraintAnyAlias;
        constraintAnyConstraintNode.Parent = constraintAnyDeclaration;
        Type constraintAnyType = constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintAnySymbol);
        Emit("constraint.any.regularUnknown", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintAnyType),
            constraintOracleChecker.UnknownType));

        Symbol constraintMappedAnySymbol = Symbol.NewSymbol();
        constraintMappedAnySymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintMappedAnyConstraintNode = constraintFactory.NewKeywordTypeNode(Kind.AnyKeyword);
        Node constraintMappedAnyDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("K"),
            constraintMappedAnyConstraintNode,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintMappedAnyDeclaration).Symbol = constraintMappedAnySymbol;
        constraintMappedAnySymbol.SetDeclarations([constraintMappedAnyDeclaration]);
        Node constraintMappedAnyNode = constraintFactory.NewMappedTypeNode(
            null,
            constraintMappedAnyDeclaration,
            null,
            null,
            null,
            null);
        constraintMappedAnyDeclaration.Parent = constraintMappedAnyNode;
        constraintMappedAnyNode.Parent = constraintRootStatement;
        constraintMappedAnyConstraintNode.Parent = constraintMappedAnyDeclaration;
        Type constraintMappedAnyType = constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintMappedAnySymbol);
        Emit("constraint.any.mappedKey", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintMappedAnyType),
            constraintOracleChecker.StringNumberSymbolType));

        Type constraintTargetSource = constraintOracleChecker.NewTypeParameter(null);
        constraintTargetSource.AsTypeParameter().Constraint = constraintOracleChecker.StringType;
        Type constraintTargetParameter = constraintOracleChecker.NewTypeParameter(null);
        constraintTargetParameter.AsTypeParameter().Constraint = constraintTargetSource;
        Type constraintInstantiatedTarget = constraintOracleChecker.NewTypeParameter(Symbol.NewSymbol());
        constraintInstantiatedTarget.AsTypeParameter().TargetData = constraintTargetParameter;
        constraintInstantiatedTarget.AsTypeParameter().Mapper = Checker.NewSimpleTypeMapper(
            constraintTargetSource,
            constraintOracleChecker.NumberType);
        Emit("constraint.target.mapped", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintInstantiatedTarget),
            constraintOracleChecker.NumberType));

        (Node constraintPlainInfer, Type constraintPlainType, _) = MakeConstraintInfer("Plain");
        Node constraintPlainHolder = constraintFactory.NewTypeLiteralNode(null);
        constraintPlainInfer.Parent = constraintPlainHolder;
        constraintPlainHolder.Parent = constraintRootStatement;
        Emit("constraint.infer.plainNil",
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintPlainType) is null);

        Type constraintExpectedUnknownArray = constraintOracleChecker.CreateArrayType(
            constraintOracleChecker.UnknownType!);
        (Node constraintRestParameterInfer, Type constraintRestParameterType, _) = MakeConstraintInfer("P");
        Node constraintRestParameterNode = constraintFactory.NewParameterDeclaration(
            null,
            constraintFactory.NewToken(Kind.DotDotDotToken),
            constraintFactory.NewIdentifier("args"),
            null,
            constraintRestParameterInfer,
            null);
        constraintRestParameterInfer.Parent = constraintRestParameterNode;
        Emit("constraint.infer.restParameter", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintRestParameterType),
            constraintExpectedUnknownArray));

        (Node constraintRestTypeInfer, Type constraintRestTypeParameter, _) = MakeConstraintInfer("R");
        Node constraintRestTypeNode = constraintFactory.NewRestTypeNode(constraintRestTypeInfer);
        constraintRestTypeInfer.Parent = constraintRestTypeNode;
        Emit("constraint.infer.restType", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintRestTypeParameter),
            constraintExpectedUnknownArray));

        (Node constraintNamedTupleInfer, Type constraintNamedTupleParameter, _) = MakeConstraintInfer("N");
        Node constraintNamedTupleNode = constraintFactory.NewNamedTupleMember(
            constraintFactory.NewToken(Kind.DotDotDotToken),
            constraintFactory.NewIdentifier("rest"),
            null,
            constraintNamedTupleInfer);
        constraintNamedTupleInfer.Parent = constraintNamedTupleNode;
        Emit("constraint.infer.namedTupleRest", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintNamedTupleParameter),
            constraintExpectedUnknownArray));

        (Node constraintTemplateInfer, Type constraintTemplateParameter, _) = MakeConstraintInfer("S");
        Node constraintTemplateLiteralNode = constraintFactory.NewTemplateTail("`", "`", TokenFlags.None);
        Node constraintTemplateSpanNode = constraintFactory.NewTemplateLiteralTypeSpan(
            constraintTemplateInfer,
            constraintTemplateLiteralNode);
        constraintTemplateInfer.Parent = constraintTemplateSpanNode;
        constraintTemplateLiteralNode.Parent = constraintTemplateSpanNode;
        Emit("constraint.infer.templateSpan", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintTemplateParameter),
            constraintOracleChecker.StringType));

        (Node constraintMappedKeyInfer, Type constraintMappedKeyParameter, _) = MakeConstraintInfer("K");
        Node constraintMappedKeyDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("K"),
            constraintMappedKeyInfer,
            null,
            null);
        constraintMappedKeyInfer.Parent = constraintMappedKeyDeclaration;
        Node constraintMappedKeyNode = constraintFactory.NewMappedTypeNode(
            null,
            constraintMappedKeyDeclaration,
            null,
            null,
            null,
            null);
        constraintMappedKeyDeclaration.Parent = constraintMappedKeyNode;
        Emit("constraint.infer.mappedKey", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintMappedKeyParameter),
            constraintOracleChecker.StringNumberSymbolType));

        Type constraintFooStringParameter = constraintOracleChecker.NewTypeParameter(null);
        constraintFooStringParameter.AsTypeParameter().Constraint = constraintOracleChecker.StringType;
        Type constraintFooDependentParameter = constraintOracleChecker.NewTypeParameter(null);
        constraintFooDependentParameter.AsTypeParameter().Constraint = constraintFooStringParameter;
        Symbol constraintSharedSymbol = Symbol.NewSymbol();
        constraintSharedSymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintSharedFirstDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("X"),
            null,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintSharedFirstDeclaration).Symbol = constraintSharedSymbol;
        Node constraintSharedSecondDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("X"),
            null,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintSharedSecondDeclaration).Symbol = constraintSharedSymbol;
        constraintSharedSymbol.SetDeclarations(
            [constraintSharedFirstDeclaration, constraintSharedSecondDeclaration]);
        Node constraintSharedFirstInfer = constraintFactory.NewInferTypeNode(constraintSharedFirstDeclaration);
        constraintSharedFirstDeclaration.Parent = constraintSharedFirstInfer;
        Node constraintSharedSecondInfer = constraintFactory.NewInferTypeNode(constraintSharedSecondDeclaration);
        constraintSharedSecondDeclaration.Parent = constraintSharedSecondInfer;
        Type constraintSharedType = constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintSharedSymbol);
        Node constraintDualReference = constraintFactory.NewTypeReferenceNode(
            constraintFactory.NewIdentifier("Foo"),
            constraintFactory.NewNodeList([constraintSharedFirstInfer, constraintSharedSecondInfer]));
        constraintSharedFirstInfer.Parent = constraintDualReference;
        constraintSharedSecondInfer.Parent = constraintDualReference;
        constraintDualReference.Parent = constraintRootStatement;
        Symbol constraintDualAliasSymbol = Symbol.NewSymbol();
        constraintDualAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        constraintOracleChecker.SymbolNodeLinks.Get(constraintDualReference).ResolvedSymbol = constraintDualAliasSymbol;
        constraintOracleChecker.TypeAliasLinks.Get(constraintDualAliasSymbol).TypeParameters =
            [constraintFooStringParameter, constraintFooDependentParameter];
        constraintOracleChecker.TypeNodeLinks.Get(constraintDualReference).ResolvedType =
            constraintOracleChecker.StringType;
        Emit("constraint.infer.reference", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintSharedType),
            constraintOracleChecker.StringType));
        Emit("constraint.infer.referenceCached", ReferenceEquals(
            constraintSharedType.AsTypeParameter().Constraint,
            constraintOracleChecker.StringType));
        Emit("constraint.infer.omitTypeReferenceNil",
            constraintOracleChecker.GetInferredTypeParameterConstraint(constraintSharedType, true) is null);

        Type constraintBarStringParameter = constraintOracleChecker.NewTypeParameter(null);
        constraintBarStringParameter.AsTypeParameter().Constraint = constraintOracleChecker.StringType;
        Type constraintBarDependentParameter = constraintOracleChecker.NewTypeParameter(null);
        constraintBarDependentParameter.AsTypeParameter().Constraint = constraintBarStringParameter;
        (Node constraintBarInfer, Type constraintBarType, _) = MakeConstraintInfer("Y");
        Node constraintBarParenthesized = constraintFactory.NewParenthesizedTypeNode(constraintBarInfer);
        constraintBarInfer.Parent = constraintBarParenthesized;
        Node constraintBarStringArgument = constraintFactory.NewKeywordTypeNode(Kind.StringKeyword);
        Node constraintBarReference = constraintFactory.NewTypeReferenceNode(
            constraintFactory.NewIdentifier("Bar"),
            constraintFactory.NewNodeList([constraintBarStringArgument, constraintBarParenthesized]));
        constraintBarStringArgument.Parent = constraintBarReference;
        constraintBarParenthesized.Parent = constraintBarReference;
        constraintBarReference.Parent = constraintRootStatement;
        Symbol constraintBarAliasSymbol = Symbol.NewSymbol();
        constraintBarAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        constraintOracleChecker.SymbolNodeLinks.Get(constraintBarReference).ResolvedSymbol = constraintBarAliasSymbol;
        constraintOracleChecker.TypeAliasLinks.Get(constraintBarAliasSymbol).TypeParameters =
            [constraintBarStringParameter, constraintBarDependentParameter];
        constraintOracleChecker.TypeNodeLinks.Get(constraintBarReference).ResolvedType =
            constraintOracleChecker.StringType;
        Emit("constraint.infer.parenthesizedReference", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintBarType),
            constraintOracleChecker.StringType));

        Symbol constraintIntersectionSymbol = Symbol.NewSymbol();
        constraintIntersectionSymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintIntersectionFirstDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("Z"),
            null,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintIntersectionFirstDeclaration).Symbol =
            constraintIntersectionSymbol;
        Node constraintIntersectionSecondDeclaration = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("Z"),
            null,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintIntersectionSecondDeclaration).Symbol =
            constraintIntersectionSymbol;
        constraintIntersectionSymbol.SetDeclarations(
            [constraintIntersectionFirstDeclaration, constraintIntersectionSecondDeclaration]);
        Node constraintIntersectionFirstInfer = constraintFactory.NewInferTypeNode(
            constraintIntersectionFirstDeclaration);
        constraintIntersectionFirstDeclaration.Parent = constraintIntersectionFirstInfer;
        Node constraintIntersectionSecondInfer = constraintFactory.NewInferTypeNode(
            constraintIntersectionSecondDeclaration);
        constraintIntersectionSecondDeclaration.Parent = constraintIntersectionSecondInfer;
        Type constraintIntersectionType = constraintOracleChecker.GetDeclaredTypeOfTypeParameter(
            constraintIntersectionSymbol);
        Type constraintIntersectionParameter = constraintOracleChecker.NewTypeParameter(null);
        Type constraintIntersectionLiteral = constraintOracleChecker.GetStringLiteralType("a");
        constraintIntersectionParameter.AsTypeParameter().Constraint = constraintIntersectionLiteral;
        Node constraintIntersectionReference = constraintFactory.NewTypeReferenceNode(
            constraintFactory.NewIdentifier("Single"),
            constraintFactory.NewNodeList([constraintIntersectionFirstInfer]));
        constraintIntersectionFirstInfer.Parent = constraintIntersectionReference;
        constraintIntersectionReference.Parent = constraintRootStatement;
        Symbol constraintIntersectionAliasSymbol = Symbol.NewSymbol();
        constraintIntersectionAliasSymbol.SetFlags(SymbolFlags.TypeAlias);
        constraintOracleChecker.SymbolNodeLinks.Get(constraintIntersectionReference).ResolvedSymbol =
            constraintIntersectionAliasSymbol;
        constraintOracleChecker.TypeAliasLinks.Get(constraintIntersectionAliasSymbol).TypeParameters =
            [constraintIntersectionParameter];
        constraintOracleChecker.TypeNodeLinks.Get(constraintIntersectionReference).ResolvedType =
            constraintOracleChecker.StringType;
        Node constraintIntersectionRest = constraintFactory.NewRestTypeNode(constraintIntersectionSecondInfer);
        constraintIntersectionSecondInfer.Parent = constraintIntersectionRest;
        constraintIntersectionRest.Parent = constraintRootStatement;
        Type constraintExpectedIntersection = constraintOracleChecker.GetIntersectionType(
            [constraintIntersectionLiteral, constraintExpectedUnknownArray]);
        Emit("constraint.infer.multipleIntersection", ReferenceEquals(
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintIntersectionType),
            constraintExpectedIntersection));

        void RunConstraintMappedConditional(string prefix, Node? constraintNode, Type expected)
        {
            (Node constraintInferNode, Type constraintInferredType, _) = MakeConstraintInfer("U");
            Node constraintMappedParameter = constraintFactory.NewTypeParameterDeclaration(
                null,
                constraintFactory.NewIdentifier("P"),
                null,
                null,
                null);
            Node constraintMappedNode = constraintFactory.NewMappedTypeNode(
                null,
                constraintMappedParameter,
                null,
                null,
                constraintInferNode,
                null);
            constraintMappedParameter.Parent = constraintMappedNode;
            constraintInferNode.Parent = constraintMappedNode;

            Symbol constraintCheckSymbol = Symbol.NewSymbol();
            constraintCheckSymbol.SetFlags(SymbolFlags.TypeParameter);
            Node constraintCheckParameter = constraintFactory.NewTypeParameterDeclaration(
                null,
                constraintFactory.NewIdentifier("Q"),
                constraintNode,
                null,
                null);
            NodeCasts.AsTypeParameterDeclaration(constraintCheckParameter).Symbol = constraintCheckSymbol;
            constraintCheckSymbol.SetDeclarations([constraintCheckParameter]);
            if (constraintNode is not null)
            {
                constraintNode.Parent = constraintCheckParameter;
            }

            Type constraintCheckParameterType =
                constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintCheckSymbol);
            Node constraintCheckTypeNode = constraintFactory.NewTypeReferenceNode(
                constraintFactory.NewIdentifier("CheckMapped"),
                null);
            Node constraintCheckMappedNode = constraintFactory.NewMappedTypeNode(
                null,
                constraintCheckParameter,
                null,
                null,
                constraintCheckTypeNode,
                null);
            constraintCheckParameter.Parent = constraintCheckMappedNode;
            constraintCheckTypeNode.Parent = constraintCheckMappedNode;
            constraintOracleChecker.TypeNodeLinks.Get(constraintCheckTypeNode).ResolvedType =
                constraintCheckParameterType;
            Node constraintTrueNode = constraintFactory.NewKeywordTypeNode(Kind.StringKeyword);
            Node constraintFalseNode = constraintFactory.NewKeywordTypeNode(Kind.NumberKeyword);
            Node constraintConditionalNode = constraintFactory.NewConditionalTypeNode(
                constraintCheckMappedNode,
                constraintMappedNode,
                constraintTrueNode,
                constraintFalseNode);
            constraintCheckMappedNode.Parent = constraintConditionalNode;
            constraintMappedNode.Parent = constraintConditionalNode;
            constraintTrueNode.Parent = constraintConditionalNode;
            constraintFalseNode.Parent = constraintConditionalNode;
            constraintConditionalNode.Parent = constraintRootStatement;
            Emit("constraint.infer." + prefix, ReferenceEquals(
                constraintOracleChecker.GetConstraintFromTypeParameter(constraintInferredType),
                expected));
        }

        RunConstraintMappedConditional(
            "mappedConditionalString",
            constraintFactory.NewKeywordTypeNode(Kind.StringKeyword),
            constraintOracleChecker.StringType!);
        RunConstraintMappedConditional(
            "mappedConditionalConstraint",
            constraintFactory.NewKeywordTypeNode(Kind.NumberKeyword),
            constraintOracleChecker.NumberType!);

        (Node constraintParenthesizedConditionalInfer, Type constraintParenthesizedConditionalType, _) =
            MakeConstraintInfer("V");
        Node constraintParenthesizedTemplate =
            constraintFactory.NewParenthesizedTypeNode(constraintParenthesizedConditionalInfer);
        constraintParenthesizedConditionalInfer.Parent = constraintParenthesizedTemplate;
        Node constraintConditionalMappedParameter = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("P"),
            null,
            null,
            null);
        Node constraintConditionalMapped = constraintFactory.NewMappedTypeNode(
            null,
            constraintConditionalMappedParameter,
            null,
            null,
            constraintParenthesizedTemplate,
            null);
        constraintConditionalMappedParameter.Parent = constraintConditionalMapped;
        constraintParenthesizedTemplate.Parent = constraintConditionalMapped;
        Symbol constraintConditionalCheckSymbol = Symbol.NewSymbol();
        constraintConditionalCheckSymbol.SetFlags(SymbolFlags.TypeParameter);
        Node constraintConditionalCheckParameter = constraintFactory.NewTypeParameterDeclaration(
            null,
            constraintFactory.NewIdentifier("Q"),
            null,
            null,
            null);
        NodeCasts.AsTypeParameterDeclaration(constraintConditionalCheckParameter).Symbol =
            constraintConditionalCheckSymbol;
        constraintConditionalCheckSymbol.SetDeclarations([constraintConditionalCheckParameter]);
        Type constraintConditionalCheckType =
            constraintOracleChecker.GetDeclaredTypeOfTypeParameter(constraintConditionalCheckSymbol);
        Node constraintConditionalCheckNodeType = constraintFactory.NewTypeReferenceNode(
            constraintFactory.NewIdentifier("CheckMapped"),
            null);
        Node constraintConditionalCheckMapped = constraintFactory.NewMappedTypeNode(
            null,
            constraintConditionalCheckParameter,
            null,
            null,
            constraintConditionalCheckNodeType,
            null);
        constraintConditionalCheckParameter.Parent = constraintConditionalCheckMapped;
        constraintConditionalCheckNodeType.Parent = constraintConditionalCheckMapped;
        constraintOracleChecker.TypeNodeLinks.Get(constraintConditionalCheckNodeType).ResolvedType =
            constraintConditionalCheckType;
        Node constraintConditionalTrue = constraintFactory.NewKeywordTypeNode(Kind.StringKeyword);
        Node constraintConditionalFalse = constraintFactory.NewKeywordTypeNode(Kind.NumberKeyword);
        Node constraintParenthesizedConditional = constraintFactory.NewConditionalTypeNode(
            constraintConditionalCheckMapped,
            constraintConditionalMapped,
            constraintConditionalTrue,
            constraintConditionalFalse);
        constraintConditionalCheckMapped.Parent = constraintParenthesizedConditional;
        constraintConditionalMapped.Parent = constraintParenthesizedConditional;
        constraintConditionalTrue.Parent = constraintParenthesizedConditional;
        constraintConditionalFalse.Parent = constraintParenthesizedConditional;
        constraintParenthesizedConditional.Parent = constraintRootStatement;
        Emit("constraint.infer.mappedConditionalParenthesizedNil",
            constraintOracleChecker.GetConstraintFromTypeParameter(constraintParenthesizedConditionalType) is null);

        AppendDeferredTypeArgumentObservations(lines, Emit);
        return lines;
    }

    private static void AppendDeferredTypeArgumentObservations(
        List<string> lines,
        Action<string, object?> emit)
    {
        var factory = new NodeFactory();
        SourceFile oracleFile = ParseDeferredSource();
        Node oracleHost = factory.NewEmptyStatement();
        oracleHost.Parent = oracleFile;

        var bareChecker = new Checker();
        Type bareTargetType = bareChecker.NewObjectType(ObjectFlags.Interface, null);
        Type bareReference = bareChecker.NewObjectType(ObjectFlags.Reference, null);
        TypeReference bareData = bareReference.AsTypeReference()!;
        bareData.TargetData = bareTargetType;
        emit("deferred.bare.argsNil", bareChecker.GetTypeArguments(bareReference) is null);
        emit("deferred.bare.cacheNil", bareData.ResolvedTypeArguments is null);

        var deferredChecker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
        };
        deferredChecker.InitializePrimitiveTypes();
        deferredChecker.EnsureEmptyTypeLiteralType();
        deferredChecker.InitializeIndexedAccessTypes();

        Type outerTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType outerTarget = outerTargetType.AsInterfaceType()!;
        Type outerParam = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type localParam = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type defaultParam = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        defaultParam.AsTypeParameter().ResolvedDefaultType = deferredChecker.NumberType;
        Type outerThis = deferredChecker.NewTypeParameter(null);
        outerTarget.AllTypeParameters = [outerParam, localParam, defaultParam, outerThis];
        outerTarget.OuterTypeParameterCount = 1;
        outerTarget.ThisTypeData = outerThis;
        Node outerArgument = factory.NewKeywordTypeNode(Kind.StringKeyword);
        Node outerNode = factory.NewTypeReferenceNode(
            factory.NewIdentifier("OuterBox"),
            factory.NewNodeList([outerArgument]));
        outerNode.Parent = oracleHost;
        outerArgument.Parent = outerNode;
        Type outerReference = deferredChecker.CreateDeferredTypeReference(
            outerTargetType,
            outerNode,
            null,
            null);
        Type[]? outerArguments = deferredChecker.GetTypeArguments(outerReference);
        emit("deferred.outer.length", outerArguments?.Length ?? -1);
        emit("deferred.outer.arg0", outerArguments is { Length: > 0 } &&
            ReferenceEquals(outerArguments[0], outerParam));
        emit("deferred.outer.arg1", outerArguments is { Length: > 1 } &&
            ReferenceEquals(outerArguments[1], deferredChecker.StringType));
        emit("deferred.outer.arg2Default", outerArguments is { Length: > 2 } &&
            ReferenceEquals(outerArguments[2], deferredChecker.NumberType));
        emit("deferred.outer.cached", outerArguments is not null &&
            ReferenceEquals(outerArguments, outerReference.AsTypeReference()!.ResolvedTypeArguments));
        emit("deferred.outer.repeat", outerArguments is not null &&
            ReferenceEquals(outerArguments, deferredChecker.GetTypeArguments(outerReference)));

        Type mappedTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, Symbol.NewSymbol());
        InterfaceType mappedTarget = mappedTargetType.AsInterfaceType()!;
        Type mappedParameter = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type mappedThis = deferredChecker.NewTypeParameter(null);
        mappedTarget.AllTypeParameters = [mappedParameter, mappedThis];
        mappedTarget.ThisTypeData = mappedThis;
        Node mappedArgument = factory.NewTypeReferenceNode(factory.NewIdentifier("T"), null);
        deferredChecker.TypeNodeLinks.Get(mappedArgument).ResolvedType = mappedParameter;
        Node mappedNode = factory.NewTypeReferenceNode(
            factory.NewIdentifier("MappedBox"),
            factory.NewNodeList([mappedArgument]));
        mappedNode.Parent = oracleHost;
        mappedArgument.Parent = mappedNode;
        TypeMapper mapper = Checker.NewSimpleTypeMapper(mappedParameter, deferredChecker.NumberType);
        Type mappedReference = deferredChecker.CreateDeferredTypeReference(
            mappedTargetType,
            mappedNode,
            mapper,
            null);
        Type[]? mappedArguments = deferredChecker.GetTypeArguments(mappedReference);
        emit("deferred.mapper.length", mappedArguments?.Length ?? -1);
        emit("deferred.mapper.mapped", mappedArguments is { Length: > 0 } &&
            ReferenceEquals(mappedArguments[0], deferredChecker.NumberType));
        emit("deferred.mapper.notRaw", mappedArguments is { Length: > 0 } &&
            !ReferenceEquals(mappedArguments[0], mappedParameter));
        emit("deferred.mapper.cached", mappedArguments is not null &&
            ReferenceEquals(mappedArguments, mappedReference.AsTypeReference()!.ResolvedTypeArguments));
        emit("deferred.mapper.repeat", mappedArguments is not null &&
            ReferenceEquals(mappedArguments, deferredChecker.GetTypeArguments(mappedReference)));

        Type arrayTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType arrayTarget = arrayTargetType.AsInterfaceType()!;
        Type arrayParameter = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type arrayThis = deferredChecker.NewTypeParameter(null);
        arrayTarget.AllTypeParameters = [arrayParameter, arrayThis];
        arrayTarget.ThisTypeData = arrayThis;
        Node arrayElement = factory.NewKeywordTypeNode(Kind.NumberKeyword);
        Node arrayNode = factory.NewArrayTypeNode(arrayElement);
        arrayNode.Parent = oracleHost;
        arrayElement.Parent = arrayNode;
        Type arrayReference = deferredChecker.CreateDeferredTypeReference(
            arrayTargetType,
            arrayNode,
            null,
            null);
        Type[]? arrayArguments = deferredChecker.GetTypeArguments(arrayReference);
        emit("deferred.array.length", arrayArguments?.Length ?? -1);
        emit("deferred.array.element", arrayArguments is { Length: > 0 } &&
            ReferenceEquals(arrayArguments[0], deferredChecker.NumberType));
        emit("deferred.array.cached", arrayArguments is not null &&
            ReferenceEquals(arrayArguments, arrayReference.AsTypeReference()!.ResolvedTypeArguments));

        Type tupleTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType tupleTarget = tupleTargetType.AsInterfaceType()!;
        Type tupleParameter0 = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type tupleParameter1 = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type tupleThis = deferredChecker.NewTypeParameter(null);
        tupleTarget.AllTypeParameters = [tupleParameter0, tupleParameter1, tupleThis];
        tupleTarget.ThisTypeData = tupleThis;
        Node tupleElement0 = factory.NewKeywordTypeNode(Kind.StringKeyword);
        Node tupleElement1 = factory.NewKeywordTypeNode(Kind.BooleanKeyword);
        Node tupleNode = factory.NewTupleTypeNode(factory.NewNodeList([tupleElement0, tupleElement1]));
        tupleNode.Parent = oracleHost;
        tupleElement0.Parent = tupleNode;
        tupleElement1.Parent = tupleNode;
        Type tupleReference = deferredChecker.CreateDeferredTypeReference(
            tupleTargetType,
            tupleNode,
            null,
            null);
        Type[]? tupleArguments = deferredChecker.GetTypeArguments(tupleReference);
        emit("deferred.tuple.length", tupleArguments?.Length ?? -1);
        emit("deferred.tuple.arg0", tupleArguments is { Length: > 0 } &&
            ReferenceEquals(tupleArguments[0], deferredChecker.StringType));
        emit("deferred.tuple.arg1", tupleArguments is { Length: > 1 } &&
            ReferenceEquals(tupleArguments[1], deferredChecker.BooleanType));
        emit("deferred.tuple.cached", tupleArguments is not null &&
            ReferenceEquals(tupleArguments, tupleReference.AsTypeReference()!.ResolvedTypeArguments));

        Type relationTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, null);
        InterfaceType relationTarget = relationTargetType.AsInterfaceType()!;
        Type relationParameter = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type relationThis = deferredChecker.NewTypeParameter(null);
        relationTarget.AllTypeParameters = [relationParameter, relationThis];
        relationTarget.ThisTypeData = relationThis;
        Node relationArgument = factory.NewKeywordTypeNode(Kind.StringKeyword);
        Node relationNode = factory.NewTypeReferenceNode(
            factory.NewIdentifier("RelationBox"),
            factory.NewNodeList([relationArgument]));
        relationNode.Parent = oracleHost;
        relationArgument.Parent = relationNode;
        Type relationReference = deferredChecker.CreateDeferredTypeReference(
            relationTargetType,
            relationNode,
            null,
            null);
        Type[]? relationArguments = deferredChecker.GetTypeArgumentsForRelation(relationReference);
        emit("deferred.relation.length", relationArguments?.Length ?? -1);
        emit("deferred.relation.arg0", relationArguments is { Length: > 0 } &&
            ReferenceEquals(relationArguments[0], deferredChecker.StringType));
        emit("deferred.relation.shared", relationArguments is not null &&
            ReferenceEquals(relationArguments, deferredChecker.GetTypeArguments(relationReference)));
        InterfaceType originOnly = deferredChecker
            .NewObjectType(ObjectFlags.Interface, Symbol.NewSymbol())
            .AsInterfaceType()!;
        if (deferredChecker.GetTypeArgumentsForRelation(originOnly) is not null)
        {
            throw new InvalidDataException(
                "Relation type-argument resolution must preserve null for interface origins.");
        }

        Symbol cycleSymbol = Symbol.NewSymbol();
        cycleSymbol.SetName("CycleBox");
        cycleSymbol.SetFlags(SymbolFlags.Interface);
        Type cycleTargetType = deferredChecker.NewObjectType(ObjectFlags.Interface, cycleSymbol);
        InterfaceType cycleTarget = cycleTargetType.AsInterfaceType()!;
        Type cycleParameter = deferredChecker.NewTypeParameter(Symbol.NewSymbol());
        Type cycleThis = deferredChecker.NewTypeParameter(null);
        cycleTarget.AllTypeParameters = [cycleParameter, cycleThis];
        cycleTarget.ThisTypeData = cycleThis;
        cycleTarget.BaseTypesResolved = true;
        cycleTarget.DeclaredMembersResolved = true;
        cycleTarget.DeclaredMembers = SymbolTable.NewSymbolTable();
        Node cycleOperand = factory.NewTypeReferenceNode(factory.NewIdentifier("CycleRef"), null);
        Node cycleKeyOf = factory.NewTypeOperatorNode(Kind.KeyOfKeyword, cycleOperand);
        Node cycleNode = factory.NewTupleTypeNode(factory.NewNodeList([cycleKeyOf]));
        cycleNode.Parent = oracleHost;
        cycleKeyOf.Parent = cycleNode;
        cycleOperand.Parent = cycleKeyOf;
        Type cycleReference = deferredChecker.CreateDeferredTypeReference(
            cycleTargetType,
            cycleNode,
            null,
            null);
        deferredChecker.TypeNodeLinks.Get(cycleOperand).ResolvedType = cycleReference;
        Type[]? cycleArguments = deferredChecker.GetTypeArguments(cycleReference);
        var cycleDiagnostics = deferredChecker.Diagnostics.GetDiagnostics();
        emit("deferred.cycle.length", cycleArguments?.Length ?? -1);
        emit("deferred.cycle.errorArgument", cycleArguments is { Length: > 0 } &&
            ReferenceEquals(cycleArguments[0], deferredChecker.ErrorType));
        emit("deferred.cycle.cached", cycleArguments is not null &&
            ReferenceEquals(cycleArguments, cycleReference.AsTypeReference()!.ResolvedTypeArguments));
        emit("deferred.cycle.diagnostics", cycleDiagnostics.Length);
        emit("deferred.cycle.code", cycleDiagnostics.Length > 0 ? cycleDiagnostics[0].Code() : 0);
        emit("deferred.cycle.argText", cycleDiagnostics.Length > 0 &&
            cycleDiagnostics[0].MessageArgs() is { Length: > 0 }
                ? cycleDiagnostics[0].MessageArgs()![0]
                : string.Empty);
        Type[]? repeatedCycleArguments = deferredChecker.GetTypeArguments(cycleReference);
        emit("deferred.cycle.repeat", cycleArguments is not null &&
            ReferenceEquals(cycleArguments, repeatedCycleArguments));
        emit("deferred.cycle.repeatDiagnostics",
            deferredChecker.Diagnostics.GetDiagnostics().Length);
        Type[]? relationCycleArguments = deferredChecker.GetTypeArgumentsForRelation(cycleReference);
        emit("deferred.cycle.relation", cycleArguments is not null &&
            ReferenceEquals(cycleArguments, relationCycleArguments) &&
            deferredChecker.Diagnostics.GetDiagnostics().Length == cycleDiagnostics.Length);
    }

    private static SourceFile ParseDeferredSource()
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/deferred.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, "type Dummy = number;", ScriptKind.TS);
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
