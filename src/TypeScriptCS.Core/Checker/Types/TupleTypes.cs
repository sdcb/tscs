// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (tuple construction, target cache,
// tuple normalization, tuple and array guards, and slice helpers) and
// internal/checker/utilities.go (tuple type ordering).
// Apache-2.0 modifications: ported tuple targets, references, element layout,
// normalization, cache identities, and supported guards to TypeScriptCS. Branches
// that require structured member resolution, indexed-access interning, relation
// checks, or diagnostic reporting fail explicitly.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Counts checker-created transient symbols using the upstream 32-bit width.</summary>
    internal uint SymbolCount;

    /// <summary>Synthetic Array generic target, when initialized by the checker.</summary>
    internal Type? GlobalArrayType;

    /// <summary>Synthetic ReadonlyArray generic target, when initialized by the checker.</summary>
    internal Type? GlobalReadonlyArrayType;

    /// <summary>Reference to the global mutable Array instantiated with any.</summary>
    internal Type? AnyArrayType;

    /// <summary>Reference to the global ReadonlyArray instantiated with any.</summary>
    internal Type? AnyReadonlyArrayType;

    /// <summary>Anonymous empty object returned when a tuple target erases.</summary>
    internal Type? EmptyObjectType;

    private Arena<SymbolWithData> SymbolWithDataArena;
    private Dictionary<CacheHashKey, Type>? TupleTypes;

    /// <summary>Returns the number of cached synthesized tuple targets.</summary>
    internal int TupleTypeCount() => TupleTypes?.Count ?? 0;

    /// <summary>Creates a transient symbol with freshly allocated symbol data.</summary>
    internal Symbol NewSymbol(SymbolFlags flags, string name)
    {
        unchecked
        {
            SymbolCount++;
        }

        ref SymbolWithData symbolWithData = ref SymbolWithDataArena.New();
        symbolWithData = new SymbolWithData();
        Symbol result = symbolWithData.Initialize();
        result.SetFlags(flags | SymbolFlags.Transient);
        result.SetName(name);
        return result;
    }

    /// <summary>Creates a transient symbol and assigns checker-only check flags.</summary>
    internal Symbol NewSymbolEx(SymbolFlags flags, string name, CheckFlags checkFlags)
    {
        Symbol result = NewSymbol(flags, name);
        result.SetCheckFlags(checkFlags);
        return result;
    }

    /// <summary>Builds the upstream tuple-target cache key from element flags, labels, and readonly.</summary>
    internal static CacheHashKey GetTupleKey(TupleElementInfo[]? elementInfos, bool isReadonly)
    {
        var builder = new KeyBuilder();
        if (elementInfos is not null)
        {
            for (int index = 0; index < elementInfos.Length; index++)
            {
                TupleElementInfo element = elementInfos[index];
                if ((element.FlagsData & ElementFlags.Required) != 0)
                {
                    builder.WriteByte((byte)'#');
                }
                else if ((element.FlagsData & ElementFlags.Optional) != 0)
                {
                    builder.WriteByte((byte)'?');
                }
                else if ((element.FlagsData & ElementFlags.Rest) != 0)
                {
                    builder.WriteByte((byte)'.');
                }
                else
                {
                    builder.WriteByte((byte)'*');
                }

                if (element.LabeledDeclarationData is not null)
                {
                    builder.WriteNode(element.LabeledDeclarationData);
                }
            }
        }

        if (isReadonly)
        {
            builder.WriteByte((byte)'!');
        }

        return builder.Hash();
    }

    /// <summary>Creates a tuple whose elements are all required.</summary>
    internal Type CreateTupleType(Type[]? elementTypes)
    {
        TupleElementInfo[]? elementInfos = null;
        if (elementTypes is not null)
        {
            elementInfos = new TupleElementInfo[elementTypes.Length];
            for (int index = 0; index < elementInfos.Length; index++)
            {
                elementInfos[index] = new TupleElementInfo(ElementFlags.Required);
            }
        }

        return CreateTupleTypeEx(elementTypes, elementInfos, false);
    }

    /// <summary>Creates or retrieves the normalized tuple target and tuple reference.</summary>
    internal Type CreateTupleTypeEx(
        Type[]? elementTypes,
        TupleElementInfo[]? elementInfos,
        bool isReadonly)
    {
        Type tupleTarget = GetTupleTargetType(elementInfos, isReadonly);
        if (ReferenceEquals(tupleTarget, EmptyGenericType))
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        if (elementTypes is { Length: > 0 })
        {
            return CreateNormalizedTypeReference(tupleTarget, elementTypes);
        }

        return tupleTarget;
    }

    /// <summary>Returns a cached tuple target, the global array target, or a newly synthesized target.</summary>
    internal Type GetTupleTargetType(TupleElementInfo[]? elementInfos, bool isReadonly)
    {
        if (elementInfos is { Length: 1 } &&
            (elementInfos[0].FlagsData & ElementFlags.Rest) != 0)
        {
            return RequireInitializedType(
                isReadonly ? GlobalReadonlyArrayType : GlobalArrayType,
                isReadonly ? nameof(GlobalReadonlyArrayType) : nameof(GlobalArrayType));
        }

        CacheHashKey key = GetTupleKey(elementInfos, isReadonly);
        TupleTypes ??= new Dictionary<CacheHashKey, Type>();
        if (!TupleTypes.TryGetValue(key, out Type? type))
        {
            type = CreateTupleTargetType(elementInfos, isReadonly);
            TupleTypes[key] = type;
        }

        return type;
    }

    /// <summary>Synthesizes the generic tuple interface target from element layout metadata.</summary>
    internal Type CreateTupleTargetType(TupleElementInfo[]? elementInfos, bool isReadonly)
    {
        int arity = elementInfos?.Length ?? 0;
        int minLength = 0;
        if (elementInfos is not null)
        {
            for (int index = 0; index < elementInfos.Length; index++)
            {
                if ((elementInfos[index].FlagsData & (ElementFlags.Required | ElementFlags.Variadic)) != 0)
                {
                    minLength++;
                }
            }
        }

        Type[]? typeParameters = null;
        SymbolTable members = SymbolTable.NewSymbolTable();
        ElementFlags combinedFlags = ElementFlags.None;
        if (arity != 0)
        {
            typeParameters = new Type[arity];
            for (int index = 0; index < arity; index++)
            {
                Type typeParameter = NewTypeParameter(null);
                typeParameters[index] = typeParameter;
                ElementFlags flags = elementInfos![index].FlagsData;
                combinedFlags |= flags;
                if ((combinedFlags & ElementFlags.Variable) == 0)
                {
                    Symbol property = NewSymbolEx(
                        SymbolFlags.Property |
                        ((flags & ElementFlags.Optional) != 0 ? SymbolFlags.Optional : SymbolFlags.None),
                        index.ToString(CultureInfo.InvariantCulture),
                        isReadonly ? CheckFlags.Readonly : CheckFlags.None);
                    ValueSymbolLinks.Get(property).ResolvedType = typeParameter;
                    members.Set(property.Name(), property);
                }
            }
        }

        int fixedLength = members.Len();
        Symbol lengthSymbol = NewSymbolEx(
            SymbolFlags.Property,
            "length",
            isReadonly ? CheckFlags.Readonly : CheckFlags.None);
        if ((combinedFlags & ElementFlags.Variable) != 0)
        {
            ValueSymbolLinks.Get(lengthSymbol).ResolvedType =
                RequireInitializedType(NumberType, nameof(NumberType));
        }
        else
        {
            var literalTypes = new Type[arity - minLength + 1];
            for (int length = minLength; length <= arity; length++)
            {
                literalTypes[length - minLength] = GetNumberLiteralType(new Number(length));
            }

            ValueSymbolLinks.Get(lengthSymbol).ResolvedType = GetUnionType(literalTypes);
        }

        members.Set(lengthSymbol.Name(), lengthSymbol);
        Type type = NewObjectType(ObjectFlags.Tuple | ObjectFlags.Reference, null);
        TupleType data = type.AsTupleType();
        Type thisType = NewTypeParameter(null);
        data.ThisTypeData = thisType;
        thisType.AsTypeParameter().IsThisTypeData = true;
        thisType.AsTypeParameter().Constraint = type;

        int parameterCount = typeParameters?.Length ?? 0;
        data.AllTypeParameters = new Type[parameterCount + 1];
        if (parameterCount != 0)
        {
            Array.Copy(typeParameters!, data.AllTypeParameters, parameterCount);
        }

        data.AllTypeParameters[parameterCount] = thisType;
        data.Instantiations = new Dictionary<CacheHashKey, Type>();
        data.Instantiations[GetTypeListKey(data.TypeParameters())] = type;
        data.TargetData = type;
        data.ResolvedTypeArguments = data.TypeParameters();
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = members;
        data.ElementInfosData = elementInfos;
        data.MinLength = minLength;
        data.FixedLengthData = fixedLength;
        data.CombinedFlags = combinedFlags;
        data.Readonly = isReadonly;
        return type;
    }

    /// <summary>Normalizes a tuple reference, distributing variadic unions and compacting element layout.</summary>
    internal Type CreateNormalizedTupleTypeEx(
        Type target,
        Type[]? elementTypes,
        ObjectFlags objectFlags)
    {
        TupleType data = target.AsTupleType();
        if ((data.CombinedFlags & ElementFlags.NonRequired) == 0)
        {
            return CreateTypeReferenceEx(target, elementTypes, objectFlags);
        }

        Type[] types = elementTypes ?? [];
        TupleElementInfo[] infos = data.ElementInfosData ?? [];
        if ((data.CombinedFlags & ElementFlags.Variadic) != 0)
        {
            for (int index = 0; index < types.Length; index++)
            {
                Type element = types[index];
                if (index < infos.Length &&
                    (infos[index].FlagsData & ElementFlags.Variadic) != 0 &&
                    (element.Flags() & (TypeFlags.Never | TypeFlags.Union)) != 0)
                {
                    var checkTypes = new Type[types.Length];
                    for (int checkIndex = 0; checkIndex < types.Length; checkIndex++)
                    {
                        checkTypes[checkIndex] =
                            checkIndex < infos.Length &&
                            (infos[checkIndex].FlagsData & ElementFlags.Variadic) != 0
                                ? types[checkIndex]
                                : RequireInitializedType(UnknownType, nameof(UnknownType));
                    }

                    if (CheckCrossProductUnion(checkTypes))
                    {
                        int elementIndex = index;
                        return MapType(element, mapped =>
                            CreateNormalizedTupleTypeEx(
                                target,
                                ReplaceElement(types, elementIndex, mapped!),
                                objectFlags))!;
                    }
                }
            }
        }

        var normalizer = new TupleNormalizer();
        if (!normalizer.Normalize(this, types[..infos.Length], infos))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (types.Length > infos.Length)
        {
            normalizer.Types.Add(types[infos.Length]);
        }

        Type tupleTarget = GetTupleTargetType(normalizer.Infos.ToArray(), data.Readonly);
        if (ReferenceEquals(tupleTarget, EmptyGenericType))
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return normalizer.Types.Count != 0
            ? CreateTypeReferenceEx(tupleTarget, normalizer.Types.ToArray(), objectFlags)
            : tupleTarget;
    }

    /// <summary>Normalizes a tuple reference with no additional object flags.</summary>
    internal Type CreateNormalizedTupleType(Type target, Type[]? elementTypes) =>
        CreateNormalizedTupleTypeEx(target, elementTypes, ObjectFlags.None);

    private static Type[] ReplaceElement(Type[] source, int index, Type value)
    {
        var result = (Type[])source.Clone();
        result[index] = value;
        return result;
    }

    private static bool SomeContainedType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (predicate(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return predicate(type);
    }

    /// <summary>Checks the finite cross-product size of variadic tuple unions.</summary>
    internal bool CheckCrossProductUnion(Type[] types)
    {
        long size = GetCrossProductUnionSize(types);
        if (size >= MaxCrossProductUnionSize)
        {
            throw new InvalidOperationException(
                "Expression produces a union type that is too complex to represent.");
        }

        return true;
    }

    /// <summary>Computes the capped cross-product cardinality of union constituents.</summary>
    internal static long GetCrossProductUnionSize(Type[] types)
    {
        long size = 1;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                long count = type.Types()?.Length ?? 0;
                if (count > 0 && size > long.MaxValue / count)
                {
                    return long.MaxValue;
                }

                size *= count;
            }
            else if ((type.Flags() & TypeFlags.Never) != 0)
            {
                return 0;
            }
        }

        return size;
    }

    private bool IsArrayLikeTypeForTupleNormalization(Type type)
    {
        if (IsArrayType(type))
        {
            return true;
        }

        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Nullable) != 0)
        {
            return false;
        }

        if ((flags & (TypeFlags.Primitive | TypeFlags.NonPrimitive | TypeFlags.Unknown)) != 0)
        {
            return false;
        }

        throw new InvalidOperationException(
            "Variadic tuple normalization requires array assignability checks for structured types.");
    }

    private Type GetIndexedAccessTypeForTupleNormalization(Type objectType, Type indexType)
    {
        if (ReferenceEquals(indexType, NumberType) && IsArrayType(objectType))
        {
            Type[]? arguments = GetTypeArguments(objectType);
            if (arguments is { Length: > 0 })
            {
                return arguments[0];
            }
        }

        throw new InvalidOperationException(
            "Tuple normalization requires general indexed-access type resolution.");
    }

    /// <summary>Stateful normalizer matching the upstream tuple element workflow.</summary>
    internal sealed class TupleNormalizer
    {
        private Checker? _checker;
        internal List<Type> Types = new();
        internal List<TupleElementInfo> Infos = new();
        private int _lastRequiredIndex;
        private int _firstRestIndex;
        private int _lastOptionalOrRestIndex;

        /// <summary>Normalizes element types and metadata in declaration order.</summary>
        internal bool Normalize(Checker checker, Type[] elementTypes, TupleElementInfo[] elementInfos)
        {
            _checker = checker;
            _lastRequiredIndex = -1;
            _firstRestIndex = -1;
            _lastOptionalOrRestIndex = -1;
            for (int index = 0; index < elementTypes.Length; index++)
            {
                Type type = elementTypes[index];
                TupleElementInfo info = elementInfos[index];
                if ((info.FlagsData & ElementFlags.Variadic) != 0)
                {
                    if ((type.Flags() & TypeFlags.Any) != 0)
                    {
                        Add(type, new TupleElementInfo(ElementFlags.Rest, info.LabeledDeclarationData));
                    }
                    else if (SomeContainedType(type, contained =>
                        (contained.Flags() & TypeFlags.InstantiableNonPrimitive) != 0 ||
                        IsGenericMappedType(contained)))
                    {
                        Add(type, info);
                    }
                    else if (IsTupleType(type))
                    {
                        Type[] spreadTypes = checker.GetElementTypes(type) ?? [];
                        if (spreadTypes.Length + Types.Count >= 10_000)
                        {
                            throw new InvalidOperationException(
                                "Tuple type expansion reached the upstream 10,000 element diagnostic limit.");
                        }

                        TupleElementInfo[] spreadInfos =
                            type.TargetTupleType()!.ElementInfosData ?? [];
                        for (int spreadIndex = 0; spreadIndex < spreadTypes.Length; spreadIndex++)
                        {
                            Add(spreadTypes[spreadIndex], spreadInfos[spreadIndex]);
                        }
                    }
                    else
                    {
                        Type? spreadType = null;
                        if (checker.IsArrayLikeTypeForTupleNormalization(type))
                        {
                            spreadType = checker.GetIndexedAccessTypeForTupleNormalization(
                                type,
                                checker.NumberType!);
                        }

                        spreadType ??= checker.ErrorType!;
                        Add(spreadType, new TupleElementInfo(ElementFlags.Rest, info.LabeledDeclarationData));
                    }
                }
                else
                {
                    Add(type, info);
                }
            }

            for (int index = 0; index < _lastRequiredIndex; index++)
            {
                if ((Infos[index].FlagsData & ElementFlags.Optional) != 0)
                {
                    Infos[index] = new TupleElementInfo(
                        ElementFlags.Required,
                        Infos[index].LabeledDeclarationData);
                }
            }

            if (_firstRestIndex >= 0 && _firstRestIndex < _lastOptionalOrRestIndex)
            {
                var collapsedTypes = new List<Type>();
                for (int index = _firstRestIndex; index <= _lastOptionalOrRestIndex; index++)
                {
                    Type type = Types[index];
                    if ((Infos[index].FlagsData & ElementFlags.Variadic) != 0)
                    {
                        type = checker.GetIndexedAccessTypeForTupleNormalization(
                            type,
                            checker.NumberType!);
                    }

                    collapsedTypes.Add(type);
                }

                Types[_firstRestIndex] = checker.GetUnionType(collapsedTypes.ToArray());
                Types.RemoveRange(
                    _firstRestIndex + 1,
                    _lastOptionalOrRestIndex - _firstRestIndex);
                Infos.RemoveRange(
                    _firstRestIndex + 1,
                    _lastOptionalOrRestIndex - _firstRestIndex);
            }

            return true;
        }

        private void Add(Type type, TupleElementInfo info)
        {
            if ((info.FlagsData & ElementFlags.Required) != 0)
            {
                _lastRequiredIndex = Types.Count;
            }

            if ((info.FlagsData & ElementFlags.Rest) != 0 && _firstRestIndex < 0)
            {
                _firstRestIndex = Types.Count;
            }

            if ((info.FlagsData & (ElementFlags.Optional | ElementFlags.Rest)) != 0)
            {
                _lastOptionalOrRestIndex = Types.Count;
            }

            Types.Add(_checker!.AddOptionalityEx(
                type,
                isProperty: true,
                isOptional: (info.FlagsData & ElementFlags.Optional) != 0));
            Infos.Add(info);
        }
    }

    /// <summary>Returns the count of consecutive initial tuple elements carrying any supplied flag.</summary>
    internal static int GetStartElementCount(TupleType type, ElementFlags flags)
    {
        TupleElementInfo[] infos = type.ElementInfosData ?? [];
        for (int index = 0; index < infos.Length; index++)
        {
            if ((infos[index].FlagsData & flags) == 0)
            {
                return index;
            }
        }

        return infos.Length;
    }

    /// <summary>Returns the count of consecutive trailing tuple elements carrying any supplied flag.</summary>
    internal static int GetEndElementCount(TupleType type, ElementFlags flags)
    {
        TupleElementInfo[] infos = type.ElementInfosData ?? [];
        for (int index = infos.Length; index > 0; index--)
        {
            if ((infos[index - 1].FlagsData & flags) == 0)
            {
                return infos.Length - index;
            }
        }

        return infos.Length;
    }

    /// <summary>Returns the fixed prefix plus trailing fixed elements of a tuple layout.</summary>
    internal static int GetTotalFixedElementCount(TupleType type) =>
        type.FixedLengthData + GetEndElementCount(type, ElementFlags.Fixed);

    /// <summary>Returns the tuple element types, excluding an optional trailing this argument.</summary>
    internal Type[]? GetElementTypes(Type type)
    {
        Type[]? typeArguments = GetTypeArguments(type);
        int arity = GetTypeReferenceArity(type);
        if (typeArguments is null || typeArguments.Length == arity)
        {
            return typeArguments;
        }

        return typeArguments[..arity];
    }

    /// <summary>Returns the number of declared type parameters on a reference target.</summary>
    internal static int GetTypeReferenceArity(Type type) =>
        type.TargetInterfaceType()?.TypeParameters()?.Length ?? 0;

    /// <summary>Returns whether a type references the global Array or ReadonlyArray target.</summary>
    internal bool IsArrayType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
        (ReferenceEquals(type.Target(), GlobalArrayType) ||
         ReferenceEquals(type.Target(), GlobalReadonlyArrayType));

    /// <summary>Returns whether a type references the global ReadonlyArray target.</summary>
    internal bool IsReadonlyArrayType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
        ReferenceEquals(type.Target(), GlobalReadonlyArrayType);

    /// <summary>Returns whether a type is a reference to a tuple target.</summary>
    internal static bool IsTupleType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
        (type.Target()!.ObjectFlags() & ObjectFlags.Tuple) != 0;

    /// <summary>Returns whether a type is a reference to a mutable tuple target.</summary>
    internal static bool IsMutableTupleType(Type type) =>
        IsTupleType(type) && !type.TargetTupleType()!.Readonly;

    /// <summary>Returns whether a tuple contains a variadic element.</summary>
    internal static bool IsGenericTupleType(Type type)
    {
        TupleType? target = IsTupleType(type) ? type.TargetTupleType() : null;
        return target is not null && (target.CombinedFlags & ElementFlags.Variadic) != 0;
    }

    /// <summary>Returns whether a tuple is generic and contains exactly one element.</summary>
    internal static bool IsSingleElementGenericTupleType(Type type) =>
        IsGenericTupleType(type) && type.TargetTupleType()!.ElementInfosData?.Length == 1;

    /// <summary>Returns whether a type is an array or tuple reference.</summary>
    internal bool IsArrayOrTupleType(Type type) => IsArrayType(type) || IsTupleType(type);

    /// <summary>Returns whether a type is a mutable array or tuple reference.</summary>
    internal bool IsMutableArrayOrTuple(Type type) =>
        (IsArrayType(type) && !IsReadonlyArrayType(type)) ||
        (IsTupleType(type) && !type.TargetTupleType()!.Readonly);

    /// <summary>Returns the element type of a global array reference, or null otherwise.</summary>
    internal Type? GetElementTypeOfArrayType(Type type)
    {
        if (IsArrayType(type))
        {
            return GetTypeArguments(type)![0];
        }

        return null;
    }

    /// <summary>Returns the union or intersection of a tuple element slice.</summary>
    internal Type? GetElementTypeOfSliceOfTupleType(
        Type type,
        int index,
        int endSkipCount,
        bool writing,
        bool noReductions)
    {
        int length = GetTypeReferenceArity(type) - endSkipCount;
        TupleElementInfo[] elementInfos = type.TargetTupleType()!.ElementInfosData ?? [];
        if (index < length)
        {
            Type[] typeArguments = GetTypeArguments(type) ?? [];
            var elementTypes = new List<Type>();
            for (int elementIndex = index; elementIndex < length; elementIndex++)
            {
                Type element = typeArguments[elementIndex];
                if ((elementInfos[elementIndex].FlagsData & ElementFlags.Variadic) != 0)
                {
                    element = GetIndexedAccessTypeForTupleNormalization(element, NumberType!);
                }

                elementTypes.Add(element);
            }

            if (writing)
            {
                return GetIntersectionType(elementTypes.ToArray());
            }

            return GetUnionTypeEx(
                elementTypes.ToArray(),
                noReductions ? UnionReduction.None : UnionReduction.Literal,
                null,
                null);
        }

        return null;
    }

    /// <summary>Returns the combined rest element type of a tuple, or null when none remains.</summary>
    internal Type? GetRestTypeOfTupleType(Type type) =>
        GetElementTypeOfSliceOfTupleType(
            type,
            type.TargetTupleType()!.FixedLengthData,
            0,
            false,
            false);

    /// <summary>Resolves an index at or beyond the fixed tuple prefix, mapping over unions.</summary>
    internal Type? GetTupleElementTypeOutOfStartCount(
        Type type,
        Number index,
        Type? undefinedLikeType)
    {
        return MapType(type, current =>
        {
            Type? restType = GetRestTypeOfTupleType(current);
            if (restType is null)
            {
                return RequireInitializedType(UndefinedType, nameof(UndefinedType));
            }

            if (undefinedLikeType is not null &&
                index.Value >= GetTotalFixedElementCount(current.TargetTupleType()!))
            {
                return GetUnionType([restType, undefinedLikeType]);
            }

            return restType;
        });
    }

    /// <summary>Compares tuple targets using readonly state, flags, and labeled declaration names.</summary>
    private static int CompareTupleTypes(TupleType t1, TupleType t2)
    {
        if (ReferenceEquals(t1, t2))
        {
            return 0;
        }

        if (t1.Readonly != t2.Readonly)
        {
            return t1.Readonly ? 1 : -1;
        }

        TupleElementInfo[] infos1 = t1.ElementInfosData ?? [];
        TupleElementInfo[] infos2 = t2.ElementInfosData ?? [];
        if (infos1.Length != infos2.Length)
        {
            return infos1.Length - infos2.Length;
        }

        for (int index = 0; index < infos1.Length; index++)
        {
            int comparison = (int)infos1[index].FlagsData - (int)infos2[index].FlagsData;
            if (comparison != 0)
            {
                return comparison;
            }
        }

        for (int index = 0; index < infos1.Length; index++)
        {
            int comparison = CompareElementLabels(
                infos1[index].LabeledDeclarationData,
                infos2[index].LabeledDeclarationData);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return 0;
    }

    /// <summary>Compares tuple label names with upstream null ordering and ordinal text comparison.</summary>
    private static int CompareElementLabels(Node? n1, Node? n2)
    {
        if (ReferenceEquals(n1, n2))
        {
            return 0;
        }

        if (n1 is null)
        {
            return -1;
        }

        if (n2 is null)
        {
            return 1;
        }

        Node? name1 = NodeAccessors.Name(n1);
        Node? name2 = NodeAccessors.Name(n2);
        if (name1 is null || name2 is null)
        {
            throw new InvalidOperationException("Tuple element label declaration has no name.");
        }

        return string.CompareOrdinal(NodeAccessors.Text(name1), NodeAccessors.Text(name2));
    }
}
