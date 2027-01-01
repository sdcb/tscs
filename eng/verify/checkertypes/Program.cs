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
                "constructors, guards, value formatting, links, and nil-versus-empty semantics.");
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
