// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (instantiateType, active mapper
// caches, substitutions, permissive/restrictive instantiations) and
// internal/checker/mapper.go (composite mapping helpers).
// Apache-2.0 modifications: ported eager reference, primitive/literal, union,
// intersection, substitution, and cache paths. Deferred/object-node branches fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Identifies a cached substitution type by base and constraint IDs.</summary>
internal readonly record struct SubstitutionTypeKey(TypeId BaseId, TypeId ConstraintId);

/// <summary>Identifies a checker-wide cached type result by cache kind and type ID.</summary>
internal readonly record struct CachedTypeKey(CachedTypeKind Kind, TypeId TypeId);

internal partial class Checker
{
    /// <summary>Total number of type instantiations performed by this checker.</summary>
    internal uint TotalInstantiationCount;

    private uint InstantiationCount;
    private readonly List<Type?> InstantiationStack = new();
    private readonly List<TypeMapper> ActiveMappers = new();
    private readonly List<ClearableMap<Type>> ActiveTypeMapperCaches = new();
    private Dictionary<SubstitutionTypeKey, Type>? SubstitutionTypes;
    private Dictionary<CachedTypeKey, Type>? CachedTypes;
    private TypeMapper? RestrictiveMapper;
    private TypeMapper? PermissiveMapper;

    /// <summary>Returns the number of interned substitution types.</summary>
    internal int SubstitutionTypeCount() => SubstitutionTypes?.Count ?? 0;

    /// <summary>Instantiates a type through a mapper without an explicit alias.</summary>
    internal Type? InstantiateType(Type? type, TypeMapper? mapper) =>
        InstantiateTypeWithAlias(type, mapper, null);

    /// <summary>Instantiates a type through a mapper with an optional alias override.</summary>
    internal Type? InstantiateTypeWithAlias(Type? type, TypeMapper? mapper, TypeAlias? alias)
    {
        if (type is null || mapper is null)
        {
            return type;
        }

        TypeAlias? typeAlias = type.AliasValue;
        bool aliasCouldContain =
            typeAlias is not null &&
            typeAlias.TypeArguments() is { Length: > 0 } aliasArguments &&
            AnyTypeMatches(aliasArguments, CouldContainTypeVariables);
        if (!CouldContainTypeVariables(type) && !aliasCouldContain)
        {
            return type;
        }

        if (InstantiationStack.Count == 100 || InstantiationCount >= 5_000_000)
        {
            throw new InvalidOperationException(
                "Type instantiation depth limit requires diagnostic reporting support.");
        }

        int activeIndex = FindActiveMapper(mapper);
        CacheHashKey key = default;
        if (activeIndex < 0)
        {
            PushActiveMapper(mapper);
        }
        else
        {
            key = GetActiveMapperCacheKey(type, alias);
            if (ActiveTypeMapperCaches[activeIndex].Get(key, out Type? cached))
            {
                return cached!;
            }
        }

        unchecked
        {
            TotalInstantiationCount++;
            InstantiationCount++;
        }

        InstantiationStack.Add(type);
        Type? result;
        try
        {
            result = InstantiateTypeWorker(type, mapper, alias);
        }
        finally
        {
            InstantiationStack.RemoveAt(InstantiationStack.Count - 1);
            if (activeIndex < 0)
            {
                PopActiveMapper();
            }
        }

        if (activeIndex >= 0)
        {
            ClearableMap<Type> cache = ActiveTypeMapperCaches[activeIndex];
            cache.Set(key, result!);
            ActiveTypeMapperCaches[activeIndex] = cache;
        }

        return result;
    }

    private Type? InstantiateTypeWorker(Type type, TypeMapper mapper, TypeAlias? alias)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            return GetMappedType(type, mapper);
        }

        if ((flags & TypeFlags.Object) != 0)
        {
            ObjectFlags objectFlags = type.ObjectFlags();
            if ((objectFlags & (ObjectFlags.Reference | ObjectFlags.Anonymous | ObjectFlags.Mapped)) != 0)
            {
                if ((objectFlags & ObjectFlags.Reference) != 0)
                {
                    TypeReference reference = type.AsTypeReference()!;
                    if (reference.Node is null)
                    {
                        Type[]? resolvedTypeArguments = reference.ResolvedTypeArguments;
                        Type[]? newTypeArguments = InstantiateTypes(resolvedTypeArguments, mapper);
                        if (SameTypeLists(newTypeArguments, resolvedTypeArguments))
                        {
                            return type;
                        }

                        return CreateNormalizedTypeReference(reference.TargetData!, newTypeArguments);
                    }
                }

                if ((objectFlags & ObjectFlags.ReverseMapped) != 0)
                {
                    throw new InvalidOperationException(
                        "Reverse mapped type instantiation requires inference and mapper context.");
                }

                throw new InvalidOperationException(
                    "Deferred, mapped, anonymous, or instantiation-expression object instantiation requires TypeNodes services.");
            }

            return type;
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type source = type;
            if ((flags & TypeFlags.Union) != 0)
            {
                Type? origin = type.AsUnionType().OriginData;
                if (origin is not null && (origin.Flags() & TypeFlags.UnionOrIntersection) != 0)
                {
                    source = origin;
                }
            }

            Type[] types = source.Types() ?? [];
            Type[]? newTypes = InstantiateTypes(types, mapper);
            if (SameTypeLists(newTypes, types) &&
                ReferenceEquals(alias.Symbol(), type.AliasValue.Symbol()))
            {
                return type;
            }

            alias ??= InstantiateTypeAlias(type.AliasValue, mapper);
            if ((source.Flags() & TypeFlags.Intersection) != 0)
            {
                return GetIntersectionTypeEx(newTypes, IntersectionFlags.None, alias);
            }

            return GetUnionTypeEx(newTypes, UnionReduction.Literal, alias, null);
        }

        if ((flags & TypeFlags.Index) != 0)
        {
            throw new InvalidOperationException(
                "Index type instantiation requires index-type normalization and caching.");
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            throw new InvalidOperationException(
                "Indexed-access type instantiation requires indexed-access interning.");
        }

        if ((flags & TypeFlags.TemplateLiteral) != 0)
        {
            throw new InvalidOperationException(
                "Template literal type instantiation requires template literal interning.");
        }

        if ((flags & TypeFlags.StringMapping) != 0)
        {
            throw new InvalidOperationException(
                "String mapping type instantiation requires string mapping interning.");
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new InvalidOperationException(
                "Conditional type instantiation requires conditional type resolution.");
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            SubstitutionType substitution = type.AsSubstitutionType();
            Type? newBaseType = InstantiateType(substitution.BaseTypeData, mapper);
            if (IsNoInferType(type))
            {
                return GetNoInferType(RequireInitializedType(newBaseType, "SubstitutionType.BaseTypeData"));
            }

            Type? newConstraint = InstantiateType(substitution.Constraint, mapper);
            Type baseType = RequireInitializedType(newBaseType, "SubstitutionType.BaseTypeData");
            Type constraint = RequireInitializedType(newConstraint, "SubstitutionType.Constraint");
            if ((baseType.Flags() & TypeFlags.TypeVariable) != 0 && IsGenericType(constraint))
            {
                return GetSubstitutionType(baseType, constraint);
            }

            if ((constraint.Flags() & TypeFlags.AnyOrUnknown) != 0)
            {
                return baseType;
            }

            throw new InvalidOperationException(
                "Substitution assignability reduction requires the checker relation slice.");
        }

        return type;
    }

    /// <summary>Creates a normalized tuple-aware type reference for instantiated arguments.</summary>
    internal Type CreateNormalizedTypeReference(Type target, Type[]? typeArguments)
    {
        if ((target.ObjectFlags() & ObjectFlags.Tuple) != 0)
        {
            TupleType tuple = target.AsTupleType();
            if ((tuple.CombinedFlags & ElementFlags.NonRequired) == 0)
            {
                return CreateTypeReferenceEx(target, typeArguments, ObjectFlags.None);
            }

            throw new InvalidOperationException(
                "Normalized tuple instantiation requires tuple element normalization.");
        }

        return CreateTypeReference(target, typeArguments);
    }

    /// <summary>Instantiates a list, returning the original slice when no element changes.</summary>
    internal Type[]? InstantiateTypes(Type[]? types, TypeMapper? mapper)
    {
        if (types is null)
        {
            return null;
        }

        for (int index = 0; index < types.Length; index++)
        {
            Type value = types[index];
            Type? mapped = InstantiateType(value, mapper);
            if (!ReferenceEquals(mapped, value))
            {
                var result = new Type[types.Length];
                Array.Copy(types, 0, result, 0, index);
                result[index] = mapped!;
                for (int rest = index + 1; rest < types.Length; rest++)
                {
                    result[rest] = InstantiateType(types[rest], mapper)!;
                }

                return result;
            }
        }

        return types;
    }

    /// <summary>Instantiates alias type arguments, preserving symbol identity and nil aliases.</summary>
    internal TypeAlias? InstantiateTypeAlias(TypeAlias? alias, TypeMapper? mapper)
    {
        if (alias is null)
        {
            return null;
        }

        return new TypeAlias(alias.Symbol(), InstantiateTypes(alias.TypeArguments(), mapper));
    }

    /// <summary>Returns whether a type could contain a type variable, caching structured results.</summary>
    internal bool CouldContainTypeVariables(Type type)
    {
        if ((type.Flags() & TypeFlags.StructuredOrInstantiable) == 0)
        {
            return false;
        }

        ObjectFlags objectFlags = type.ObjectFlags();
        if ((objectFlags & ObjectFlags.CouldContainTypeVariablesComputed) != 0)
        {
            return (objectFlags & ObjectFlags.CouldContainTypeVariables) != 0;
        }

        bool result = (type.Flags() & TypeFlags.Instantiable) != 0;
        if (!result && (type.Flags() & TypeFlags.Object) != 0 && !IsNonGenericTopLevelType(type))
        {
            result = ObjectCouldContainTypeVariables(type, objectFlags);
        }

        if (!result &&
            (type.Flags() & TypeFlags.UnionOrIntersection) != 0 &&
            (type.Flags() & TypeFlags.EnumLiteral) == 0 &&
            !IsNonGenericTopLevelType(type))
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (CouldContainTypeVariables(types[index]))
                {
                    result = true;
                    break;
                }
            }
        }

        type.ObjectFlagsValue = objectFlags |
            ObjectFlags.CouldContainTypeVariablesComputed |
            (result ? ObjectFlags.CouldContainTypeVariables : ObjectFlags.None);
        return result;
    }

    private bool ObjectCouldContainTypeVariables(Type type, ObjectFlags objectFlags)
    {
        if ((objectFlags & ObjectFlags.Reference) != 0)
        {
            if (type.AsTypeReference()!.Node is not null)
            {
                return true;
            }

            Type[]? typeArguments = GetTypeArguments(type);
            return typeArguments is not null && AnyTypeMatches(typeArguments, CouldContainTypeVariables);
        }

        if ((objectFlags & ObjectFlags.Anonymous) != 0)
        {
            Symbol? symbol = type.SymbolValue;
            Node[]? declarations = symbol?.Declarations();
            return symbol is not null && declarations is not null &&
                   (symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method | SymbolFlags.Class |
                                      SymbolFlags.TypeLiteral | SymbolFlags.ObjectLiteral)) != 0 &&
                   !IsModuleWrapperSymbol(symbol, declarations);
        }

        return (objectFlags & (ObjectFlags.Mapped | ObjectFlags.ReverseMapped |
                               ObjectFlags.ObjectRestType | ObjectFlags.InstantiationExpressionType)) != 0;
    }

    private static bool IsModuleWrapperSymbol(Symbol symbol, Node[] declarations)
    {
        Node declaration = declarations[0];
        return declaration.Kind is Kind.SourceFile or Kind.ModuleDeclaration;
    }

    private static bool IsNonGenericTopLevelType(Type type)
    {
        TypeAlias? alias = type.AliasValue;
        if (alias is null || (alias.TypeArguments()?.Length ?? 0) != 0)
        {
            return false;
        }

        Node[]? declarations = alias.Symbol()?.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (declaration.Kind is not (Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration))
            {
                continue;
            }

            Node? ancestor = declaration.Parent;
            while (ancestor is not null)
            {
                if (ancestor.Kind == Kind.SourceFile)
                {
                    return true;
                }

                if (ancestor.Kind == Kind.ModuleDeclaration)
                {
                    return false;
                }

                ancestor = ancestor.Parent;
            }
        }

        return false;
    }

    private static bool SameTypeLists(Type[]? left, Type[]? right)
    {
        int length = left?.Length ?? 0;
        if (length != (right?.Length ?? 0))
        {
            return false;
        }

        for (int index = 0; index < length; index++)
        {
            if (!ReferenceEquals(left![index], right![index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AnyTypeMatches(Type[] types, Func<Type, bool> predicate)
    {
        for (int index = 0; index < types.Length; index++)
        {
            if (predicate(types[index]))
            {
                return true;
            }
        }

        return false;
    }

    private CacheHashKey GetActiveMapperCacheKey(Type type, TypeAlias? alias)
    {
        if (alias is null)
        {
            return new CacheHashKey(type.Id().Value, 0);
        }

        var builder = new KeyBuilder();
        builder.WriteType(type);
        builder.WriteAlias(alias);
        return builder.Hash();
    }

    private void PushActiveMapper(TypeMapper mapper)
    {
        ActiveMappers.Add(mapper);
        ActiveTypeMapperCaches.Add(default);
    }

    private void PopActiveMapper()
    {
        int index = ActiveMappers.Count - 1;
        ClearableMap<Type> cache = ActiveTypeMapperCaches[index];
        cache.Clear();
        ActiveTypeMapperCaches[index] = cache;
        ActiveMappers.RemoveAt(index);
        ActiveTypeMapperCaches.RemoveAt(index);
    }

    private int FindActiveMapper(TypeMapper mapper)
    {
        for (int index = ActiveMappers.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(ActiveMappers[index], mapper))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Clears all active mapper caches while preserving the mapper stack.</summary>
    internal void ClearActiveMapperCaches()
    {
        for (int index = 0; index < ActiveTypeMapperCaches.Count; index++)
        {
            ClearableMap<Type> cache = ActiveTypeMapperCaches[index];
            cache.Clear();
            ActiveTypeMapperCaches[index] = cache;
        }
    }

    /// <summary>Returns whether a type is a NoInfer substitution.</summary>
    internal static bool IsNoInferType(Type type) =>
        (type.Flags() & TypeFlags.Substitution) != 0 &&
        type.AsSubstitutionType().Constraint is { } constraint &&
        (constraint.Flags() & TypeFlags.Unknown) != 0;

    /// <summary>Wraps eligible base types as NoInfer substitutions.</summary>
    internal Type GetNoInferType(Type type)
    {
        return IsNoInferTargetType(type)
            ? GetOrCreateSubstitutionType(type, RequireInitializedType(UnknownType, nameof(UnknownType)))
            : type;
    }

    private bool IsNoInferTargetType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsNoInferTargetType(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.Substitution) != 0 &&
            !IsNoInferType(type) &&
            type.AsSubstitutionType().BaseTypeData is { } baseType &&
            IsNoInferTargetType(baseType))
        {
            return true;
        }

        if ((flags & TypeFlags.Object) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0)
            {
                throw new InvalidOperationException(
                    "NoInfer object eligibility requires structured member resolution.");
            }

            return true;
        }

        if ((flags & (TypeFlags.Instantiable & ~TypeFlags.Substitution)) != 0)
        {
            if ((flags & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
            {
                throw new InvalidOperationException(
                    "NoInfer template/string-mapping eligibility requires pattern-literal resolution.");
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns the base type directly when a substitution is vacuous, otherwise interns it.
    /// Shared by the type-node and instantiation slices through the checker-level substitution cache.
    /// </summary>
    internal Type GetSubstitutionType(Type baseType, Type constraint)
    {
        if ((constraint.Flags() & TypeFlags.AnyOrUnknown) != 0 ||
            ReferenceEquals(constraint, baseType) ||
            (baseType.Flags() & TypeFlags.Any) != 0)
        {
            return baseType;
        }

        return GetOrCreateSubstitutionType(baseType, constraint);
    }

    /// <summary>Interns a substitution by base and constraint type IDs.</summary>
    internal Type GetOrCreateSubstitutionType(Type baseType, Type constraint)
    {
        SubstitutionTypes ??= new Dictionary<SubstitutionTypeKey, Type>();
        var key = new SubstitutionTypeKey(baseType.Id(), constraint.Id());
        if (!SubstitutionTypes.TryGetValue(key, out Type? cached))
        {
            cached = NewSubstitutionType(baseType, constraint);
            SubstitutionTypes[key] = cached;
        }

        return cached;
    }

    /// <summary>Returns the permissive instantiation, using the wildcard mapper for type parameters.</summary>
    internal Type GetPermissiveInstantiation(Type type)
    {
        if ((type.Flags() & (TypeFlags.Primitive | TypeFlags.AnyOrUnknown | TypeFlags.Never)) != 0)
        {
            return type;
        }

        var key = new CachedTypeKey(CachedTypeKind.PermissiveInstantiation, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type result = InstantiateType(type, GetPermissiveMapper())!;
        CachedTypes[key] = result;
        return result;
    }

    /// <summary>Returns the restrictive instantiation, caching both original and result IDs.</summary>
    internal Type GetRestrictiveInstantiation(Type type)
    {
        if ((type.Flags() & (TypeFlags.Primitive | TypeFlags.AnyOrUnknown | TypeFlags.Never)) != 0)
        {
            return type;
        }

        var key = new CachedTypeKey(CachedTypeKind.RestrictiveInstantiation, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type result = InstantiateType(type, GetRestrictiveMapper())!;
        CachedTypes[key] = result;
        CachedTypes[new CachedTypeKey(CachedTypeKind.RestrictiveInstantiation, result.Id())] = result;
        return result;
    }

    private TypeMapper GetPermissiveMapper()
    {
        PermissiveMapper ??= NewFunctionTypeMapper(type =>
            type is not null && (type.Flags() & TypeFlags.TypeParameter) != 0
                ? RequireInitializedType(WildcardType, nameof(WildcardType))
                : type);
        return PermissiveMapper;
    }

    private TypeMapper GetRestrictiveMapper()
    {
        RestrictiveMapper ??= NewFunctionTypeMapper(type =>
            type is not null && (type.Flags() & TypeFlags.TypeParameter) != 0
                ? GetRestrictiveTypeParameter(type)
                : type);
        return RestrictiveMapper;
    }

    private Type GetRestrictiveTypeParameter(Type type)
    {
        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.Constraint is null)
        {
            if (HasConstraintDeclaration(type))
            {
                throw new InvalidOperationException(
                    "Resolving a declared restrictive type parameter constraint requires type-node services.");
            }

            return type;
        }

        var key = new CachedTypeKey(CachedTypeKind.RestrictiveTypeParameter, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type result = NewTypeParameter(type.SymbolValue);
        CachedTypes[key] = result;
        return result;
    }

    private static bool HasConstraintDeclaration(Type type)
    {
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return false;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstApi.IsTypeParameterDeclaration(declarations[index]) &&
                ((TypeParameterDeclaration)declarations[index]).Constraint is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether a type is generic according to checker object flags.</summary>
    internal bool IsGenericType(Type type) => GetGenericObjectFlags(type) != ObjectFlags.None;

    private ObjectFlags GetGenericObjectFlags(Type type)
    {
        ObjectFlags combinedFlags = ObjectFlags.None;
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.UnionOrIntersection | TypeFlags.Substitution)) != 0)
        {
            ObjectFlags objectFlags = type.ObjectFlags();
            if ((objectFlags & ObjectFlags.IsGenericTypeComputed) == 0)
            {
                if ((flags & TypeFlags.UnionOrIntersection) != 0)
                {
                    Type[] types = type.Types() ?? [];
                    for (int index = 0; index < types.Length; index++)
                    {
                        combinedFlags |= GetGenericObjectFlags(types[index]);
                    }
                }
                else
                {
                    SubstitutionType substitution = type.AsSubstitutionType();
                    if (substitution.BaseTypeData is not null)
                    {
                        combinedFlags |= GetGenericObjectFlags(substitution.BaseTypeData);
                    }

                    if (substitution.Constraint is not null)
                    {
                        combinedFlags |= GetGenericObjectFlags(substitution.Constraint);
                    }
                }

                type.ObjectFlagsValue = objectFlags | ObjectFlags.IsGenericTypeComputed | combinedFlags;
            }

            return type.ObjectFlags() & ObjectFlags.IsGenericType;
        }

        if ((flags & TypeFlags.InstantiableNonPrimitive) != 0 ||
            IsGenericMappedType(type) ||
            IsGenericTupleType(type))
        {
            combinedFlags |= ObjectFlags.IsGenericObjectType;
        }

        if ((flags & (TypeFlags.InstantiableNonPrimitive | TypeFlags.Index)) != 0 ||
            IsGenericStringLikeType(type))
        {
            combinedFlags |= ObjectFlags.IsGenericIndexType;
        }

        return combinedFlags;
    }

    private static bool IsGenericMappedType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new InvalidOperationException(
                "Generic mapped type detection requires mapped constraint resolution.");
        }

        return false;
    }

    private static bool IsGenericStringLikeType(Type type)
    {
        if ((type.Flags() & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            throw new InvalidOperationException(
                "Generic string-like detection requires pattern-literal resolution.");
        }

        return false;
    }
}
