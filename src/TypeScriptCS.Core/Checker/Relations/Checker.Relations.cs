// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (relation entry points,
// isTypeRelatedTo, isSimpleTypeRelatedTo, isSimpleTypeRelatedToWorker)
// and internal/checker/checker.go (getNormalizedType, getReducedType,
// extractTypesOfKind, getKeyPropertyName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported primitive, literal, enum/enum-literal, union,
// intersection, class, interface, generic object, basic object, and tuple relation
// foundations for TypeScriptCS.
// Enum-to-enum relation caching and simple numeric/string enum literal bridges
// follow relater.go; diagnostic elaboration remains owned by the diagnostics slice.
// Unported mapped, conditional, indexed-access, and diagnostic branches fail explicitly.
// Reuses the mainline IsUnknownLikeUnionType and GetGenericObjectFlags implementations.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Relation cache used for subtype checks.</summary>
    internal Relation SubtypeRelation = new();

    /// <summary>Relation cache used for strict subtype checks.</summary>
    internal Relation StrictSubtypeRelation = new();

    /// <summary>Relation cache used for assignability checks.</summary>
    internal Relation AssignableRelation = new();

    /// <summary>Relation cache used for comparability checks.</summary>
    internal Relation ComparableRelation = new();

    /// <summary>Relation cache used for identity checks.</summary>
    internal Relation IdentityRelation = new();

    /// <summary>Reliability flags propagated from completed relation results.</summary>
    internal RelationComparisonResult ReliabilityFlags;

    private Relater? FreeRelater;

    private const TypeFlags UnsupportedRelationFlags =
        TypeFlags.Instantiable & ~TypeFlags.TypeParameter;

    private readonly record struct EnumRelationKey(SymbolId SourceId, SymbolId TargetId);

    private Dictionary<EnumRelationKey, RelationComparisonResult>? _enumRelation;

    /// <summary>Returns whether two types are identical under the identity relation.</summary>
    internal bool IsTypeIdenticalTo(Type source, Type target) =>
        IsTypeRelatedTo(source, target, IdentityRelation);

    /// <summary>Returns the upstream ternary identity result.</summary>
    internal Ternary CompareTypesIdentical(Type source, Type target) =>
        IsTypeRelatedTo(source, target, IdentityRelation) ? Ternary.True : Ternary.False;

    /// <summary>Returns the upstream ternary assignability result.</summary>
    internal Ternary CompareTypesAssignableSimple(Type source, Type target) =>
        IsTypeRelatedTo(source, target, AssignableRelation) ? Ternary.True : Ternary.False;

    /// <summary>Returns the upstream worker ternary assignability result.</summary>
    internal Ternary CompareTypesAssignableWorker(Type source, Type target, bool reportErrors)
    {
        _ = reportErrors;
        return IsTypeRelatedTo(source, target, AssignableRelation) ? Ternary.True : Ternary.False;
    }

    /// <summary>Returns the upstream ternary subtype result.</summary>
    internal Ternary CompareTypesSubtypeOf(Type source, Type target) =>
        IsTypeRelatedTo(source, target, SubtypeRelation) ? Ternary.True : Ternary.False;

    /// <summary>
    /// Full assignability entry point. The primitive-expressions slice already owns the
    /// <c>IsTypeAssignableTo</c> member, so this slice exposes the complete relation under a
    /// distinct name to avoid changing that slice's source file.
    /// </summary>
    internal bool IsTypeAssignableToRelation(Type source, Type target) =>
        IsTypeRelatedTo(source, target, AssignableRelation);

    /// <summary>Returns whether source is a subtype of target.</summary>
    internal bool IsTypeSubtypeOf(Type source, Type target) =>
        IsTypeRelatedTo(source, target, SubtypeRelation);

    /// <summary>Returns whether source is a strict subtype of target.</summary>
    internal bool IsTypeStrictSubtypeOf(Type source, Type target) =>
        IsTypeRelatedTo(source, target, StrictSubtypeRelation);

    /// <summary>Returns whether source is comparable to target.</summary>
    internal bool IsTypeComparableTo(Type source, Type target) =>
        IsTypeRelatedTo(source, target, ComparableRelation);

    /// <summary>Returns whether either comparability direction succeeds.</summary>
    internal bool AreTypesComparable(Type type1, Type type2) =>
        IsTypeComparableTo(type1, type2) || IsTypeComparableTo(type2, type1);

    /// <summary>
    /// Relates two supported types using the supplied checker relation. This preserves the
    /// upstream fresh-literal normalization, identity fast path, simple branches, and the
    /// deferred relation call for unions and intersections.
    /// </summary>
    internal bool IsTypeRelatedTo(Type source, Type target, Relation relation)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(relation);
        RequireSupportedRelationTypes(source, target);

        if (IsFreshLiteralType(source))
        {
            source = source.AsLiteralType().RegularTypeData!;
        }

        if (IsFreshLiteralType(target))
        {
            target = target.AsLiteralType().RegularTypeData!;
        }

        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (!ReferenceEquals(relation, IdentityRelation))
        {
            if ((ReferenceEquals(relation, ComparableRelation) &&
                 (target.Flags() & TypeFlags.Never) == 0 &&
                 IsSimpleTypeRelatedTo(target, source, relation, null)) ||
                IsSimpleTypeRelatedTo(source, target, relation, null))
            {
                return true;
            }
        }
        else if (((source.Flags() | target.Flags()) &
                  (TypeFlags.UnionOrIntersection |
                   TypeFlags.IndexedAccess |
                   TypeFlags.Conditional |
                   TypeFlags.Substitution)) == 0)
        {
            // Types that may simplify are excluded, so all remaining types must have identical flags.
            if (source.Flags() != target.Flags())
            {
                return false;
            }

            if ((source.Flags() & TypeFlags.Singleton) != 0)
            {
                return true;
            }
        }

        if (((source.Flags() | target.Flags()) & TypeFlags.Object) == TypeFlags.Object)
        {
            CacheHashKey key = GetRelationKey(
                source,
                target,
                IntersectionState.None,
                ReferenceEquals(relation, IdentityRelation),
                ignoreConstraints: false).Key;
            RelationComparisonResult related = relation.Get(key);
            if (related != RelationComparisonResult.None)
            {
                ReliabilityFlags |= related & RelationComparisonResult.ReportsMask;
                return (related & RelationComparisonResult.Succeeded) != 0;
            }
        }

        if (((source.Flags() | target.Flags()) & TypeFlags.StructuredOrInstantiable) != 0)
        {
            return CheckTypeRelatedTo(source, target, relation);
        }

        return false;
    }

    /// <summary>
    /// Tests whether the simple relation branch applies. Structured types are handled by the
    /// relater after this fast rejection.
    /// </summary>
    internal bool IsSimpleTypeRelatedTo(
        Type source,
        Type target,
        Relation relation,
        Action? errorReporter)
    {
        TypeFlags sourceFlags = source.Flags();
        TypeFlags targetFlags = target.Flags();
        const TypeFlags targetStructured = TypeFlags.StructuredOrInstantiable & ~TypeFlags.Union;
        if (((sourceFlags & ~TypeFlags.StructuredOrInstantiable) |
             (targetFlags & ~targetStructured)) == 0)
        {
            return false;
        }

        return IsSimpleTypeRelatedToWorker(source, target, relation, errorReporter);
    }

    /// <summary>Ports the ordered primitive, literal, and singleton branches of simple typing.</summary>
    internal bool IsSimpleTypeRelatedToWorker(
        Type source,
        Type target,
        Relation relation,
        Action? errorReporter)
    {
        TypeFlags sourceFlags = source.Flags();
        TypeFlags targetFlags = target.Flags();
        _ = errorReporter;

        if ((sourceFlags & UnsupportedRelationFlags) != 0 ||
            (targetFlags & UnsupportedRelationFlags) != 0)
        {
            throw UnsupportedRelation(source, target, "instantiable simple relation");
        }

        // Two enum members of the same literal kind: only matching value and enum identity apply.
        if (sourceFlags == targetFlags &&
            (sourceFlags == (TypeFlags.NumberLiteral | TypeFlags.EnumLiteral) ||
             sourceFlags == (TypeFlags.StringLiteral | TypeFlags.EnumLiteral)))
        {
            return EnumLiteralValuesEqual(source, target) &&
                IsEnumTypeRelatedTo(
                    source.SymbolValue ?? throw new InvalidOperationException("Enum literal has no symbol."),
                    target.SymbolValue ?? throw new InvalidOperationException("Enum literal has no symbol."),
                    errorReporter);
        }

        // Two structured or instantiable types only take the unknown-like union shortcut here.
        if (((sourceFlags | targetFlags) & ~TypeFlags.StructuredOrInstantiable) == 0)
        {
            return (targetFlags & TypeFlags.Union) != 0 &&
                   (ReferenceEquals(relation, AssignableRelation) ||
                    ReferenceEquals(relation, ComparableRelation)) &&
                   IsUnknownLikeUnionType(target);
        }

        if ((targetFlags & TypeFlags.Any) != 0 ||
            (sourceFlags & TypeFlags.Never) != 0 ||
            ReferenceEquals(source, WildcardType))
        {
            return true;
        }

        if ((targetFlags & TypeFlags.Unknown) != 0 &&
            !(ReferenceEquals(relation, StrictSubtypeRelation) &&
              (sourceFlags & TypeFlags.Any) != 0))
        {
            return true;
        }

        if ((targetFlags & TypeFlags.Never) != 0)
        {
            return false;
        }

        if ((sourceFlags & TypeFlags.StringLike) != 0 &&
            (targetFlags & TypeFlags.String) != 0)
        {
            return true;
        }

        if ((sourceFlags & (TypeFlags.StringLiteral | TypeFlags.EnumLiteral)) ==
                (TypeFlags.StringLiteral | TypeFlags.EnumLiteral) &&
            (targetFlags & TypeFlags.StringLiteral) != 0 &&
            (targetFlags & TypeFlags.EnumLiteral) == 0 &&
            EnumLiteralValuesEqual(source, target))
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.NumberLike) != 0 &&
            (targetFlags & TypeFlags.Number) != 0)
        {
            return true;
        }

        if ((sourceFlags & (TypeFlags.NumberLiteral | TypeFlags.EnumLiteral)) ==
                (TypeFlags.NumberLiteral | TypeFlags.EnumLiteral) &&
            (targetFlags & TypeFlags.NumberLiteral) != 0 &&
            (targetFlags & TypeFlags.EnumLiteral) == 0 &&
            EnumLiteralValuesEqual(source, target))
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.BigIntLike) != 0 &&
            (targetFlags & TypeFlags.BigInt) != 0)
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.BooleanLike) != 0 &&
            (targetFlags & TypeFlags.Boolean) != 0)
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.ESSymbolLike) != 0 &&
            (targetFlags & TypeFlags.ESSymbol) != 0)
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.Enum) != 0 &&
            (targetFlags & TypeFlags.Enum) != 0)
        {
            Symbol sourceSymbol = source.SymbolValue
                ?? throw new InvalidOperationException("Enum type has no symbol.");
            Symbol targetSymbol = target.SymbolValue
                ?? throw new InvalidOperationException("Enum type has no symbol.");
            if (sourceSymbol.Name() == targetSymbol.Name() &&
                IsEnumTypeRelatedTo(sourceSymbol, targetSymbol, errorReporter))
            {
                return true;
            }
        }

        if ((sourceFlags & TypeFlags.EnumLiteral) != 0 &&
            (targetFlags & TypeFlags.EnumLiteral) != 0)
        {
            if ((sourceFlags & TypeFlags.Union) != 0 &&
                (targetFlags & TypeFlags.Union) != 0 &&
                IsEnumTypeRelatedTo(
                    source.SymbolValue ?? throw new InvalidOperationException("Enum union has no symbol."),
                    target.SymbolValue ?? throw new InvalidOperationException("Enum union has no symbol."),
                    errorReporter))
            {
                return true;
            }

            if ((sourceFlags & TypeFlags.Literal) != 0 &&
                (targetFlags & TypeFlags.Literal) != 0 &&
                EnumLiteralValuesEqual(source, target) &&
                IsEnumTypeRelatedTo(
                    source.SymbolValue ?? throw new InvalidOperationException("Enum literal has no symbol."),
                    target.SymbolValue ?? throw new InvalidOperationException("Enum literal has no symbol."),
                    errorReporter))
            {
                return true;
            }
        }

        // In non-strictNullChecks mode, undefined and null are assignable to anything except never.
        if ((sourceFlags & TypeFlags.Undefined) != 0 &&
            ((!StrictNullChecks && (targetFlags & TypeFlags.UnionOrIntersection) == 0) ||
             (targetFlags & (TypeFlags.Undefined | TypeFlags.Void)) != 0))
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.Null) != 0 &&
            ((!StrictNullChecks && (targetFlags & TypeFlags.UnionOrIntersection) == 0) ||
             (targetFlags & TypeFlags.Null) != 0))
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.Object) != 0 &&
            (targetFlags & TypeFlags.NonPrimitive) != 0 &&
            !(ReferenceEquals(relation, StrictSubtypeRelation) &&
              IsEmptyAnonymousObjectTypeForRelation(source) &&
              (source.ObjectFlags() & ObjectFlags.FreshLiteral) == 0))
        {
            return true;
        }

        if (ReferenceEquals(relation, AssignableRelation) ||
            ReferenceEquals(relation, ComparableRelation))
        {
            if ((sourceFlags & TypeFlags.Any) != 0)
            {
                return true;
            }

            if ((sourceFlags & TypeFlags.Number) != 0 &&
                ((targetFlags & TypeFlags.Enum) != 0 ||
                 ((targetFlags & TypeFlags.NumberLiteral) != 0 &&
                  (targetFlags & TypeFlags.EnumLiteral) != 0)))
            {
                return true;
            }

            if ((sourceFlags & TypeFlags.NumberLiteral) != 0 &&
                (sourceFlags & TypeFlags.EnumLiteral) == 0 &&
                ((targetFlags & TypeFlags.Enum) != 0 ||
                 ((targetFlags & TypeFlags.NumberLiteral) != 0 &&
                  (targetFlags & TypeFlags.EnumLiteral) != 0 &&
                  EnumLiteralValuesEqual(source, target))))
            {
                return true;
            }

            if (IsUnknownLikeUnionType(target))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EnumLiteralValuesEqual(Type source, Type target) =>
        Equals(source.AsLiteralType().ValueData, target.AsLiteralType().ValueData);

    /// <summary>
    /// Ports upstream <c>isEnumTypeRelatedTo</c>. Diagnostic callback elaboration is owned by
    /// the Relations diagnostics slice, so the callback only participates in cache reuse and
    /// failure classification here.
    /// </summary>
    internal bool IsEnumTypeRelatedTo(Symbol source, Symbol target, Action? errorReporter)
    {
        Symbol sourceSymbol = (source.Flags() & SymbolFlags.EnumMember) != 0
            ? GetParentOfSymbolForEnumRelation(source)
                ?? throw new InvalidOperationException("Enum member has no parent symbol.")
            : source;
        Symbol targetSymbol = (target.Flags() & SymbolFlags.EnumMember) != 0
            ? GetParentOfSymbolForEnumRelation(target)
                ?? throw new InvalidOperationException("Enum member has no parent symbol.")
            : target;
        if (ReferenceEquals(sourceSymbol, targetSymbol))
        {
            return true;
        }

        if (sourceSymbol.Name() != targetSymbol.Name() ||
            (sourceSymbol.Flags() & SymbolFlags.RegularEnum) == 0 ||
            (targetSymbol.Flags() & SymbolFlags.RegularEnum) == 0)
        {
            return false;
        }

        _enumRelation ??= new Dictionary<EnumRelationKey, RelationComparisonResult>();
        var key = new EnumRelationKey(
            AstTools.GetSymbolId(sourceSymbol),
            AstTools.GetSymbolId(targetSymbol));
        if (_enumRelation.TryGetValue(key, out RelationComparisonResult entry) &&
            entry != RelationComparisonResult.None &&
            !((entry & RelationComparisonResult.Failed) != 0 && errorReporter is not null))
        {
            return (entry & RelationComparisonResult.Succeeded) != 0;
        }

        Type targetEnumType = GetTypeOfSymbol(targetSymbol);
        Symbol[] sourceProperties = GetPropertiesOfType(GetTypeOfSymbol(sourceSymbol)) ?? [];
        for (int index = 0; index < sourceProperties.Length; index++)
        {
            Symbol sourceProperty = sourceProperties[index];
            if ((sourceProperty.Flags() & SymbolFlags.EnumMember) != 0)
            {
                Symbol? targetProperty = GetPropertyOfType(targetEnumType, sourceProperty.Name());
                if (targetProperty is null ||
                    (targetProperty.Flags() & SymbolFlags.EnumMember) == 0)
                {
                    _enumRelation[key] = RelationComparisonResult.Failed;
                    return false;
                }

                Node? sourceDeclaration = AstTools.GetDeclarationOfKind(sourceProperty, Kind.EnumMember);
                Node? targetDeclaration = AstTools.GetDeclarationOfKind(targetProperty, Kind.EnumMember);
                object? sourceValue = sourceDeclaration is null
                    ? null
                    : GetEnumMemberValue(sourceDeclaration).Value;
                object? targetValue = targetDeclaration is null
                    ? null
                    : GetEnumMemberValue(targetDeclaration).Value;
                if (!Equals(sourceValue, targetValue))
                {
                    if (sourceValue is not null && targetValue is not null)
                    {
                        _enumRelation[key] = RelationComparisonResult.Failed;
                        return false;
                    }

                    bool sourceIsString = sourceValue is string;
                    bool targetIsString = targetValue is string;
                    if (sourceIsString || targetIsString)
                    {
                        _enumRelation[key] = RelationComparisonResult.Failed;
                        return false;
                    }
                }
            }
        }

        _enumRelation[key] = RelationComparisonResult.Succeeded;
        return true;
    }

    private Symbol? GetParentOfSymbolForEnumRelation(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null ? null : GetMergedSymbol(GetLateBoundSymbol(parent));
    }

    /// <summary>
    /// Preflights both relation operands without assuming their type-reference
    /// argument graph is acyclic. Exact checker type identity breaks cycles while
    /// the actual comparison still flows through the Go-style recursive relation
    /// cache and active-stack checks in <see cref="Relater"/>.
    /// </summary>
    private void RequireSupportedRelationTypes(Type source, Type target)
    {
        var visited = new HashSet<Type>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<Type>();
        pending.Push(target);
        pending.Push(source);
        while (pending.Count != 0)
        {
            Type type = pending.Pop();
            if (!visited.Add(type))
            {
                continue;
            }

            RequireSupportedRelationType(type, pending);
        }
    }

    private void RequireSupportedRelationType(Type type, Stack<Type> pending)
    {
        TypeFlags unsupported = type.Flags() & UnsupportedRelationFlags;
        if (unsupported != 0)
        {
            throw new NotSupportedException(
                $"Type flags '{unsupported}' require checker relation support outside " +
                "the supported primitive, object, and tuple relation slice.");
        }

        if ((type.Flags() & TypeFlags.TypeParameter) != 0 &&
            type.SymbolValue is null &&
            !IsRelationVarianceInProgress)
        {
            throw UnsupportedRelation(type, type, "unowned synthetic type parameter");
        }

        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            RequireSupportedObjectRelationType(type, pending);
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = types.Length - 1; index >= 0; index--)
            {
                pending.Push(types[index]);
            }

            if ((type.Flags() & TypeFlags.Intersection) != 0)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    if ((types[index].Flags() & TypeFlags.Object) != 0)
                    {
                        throw UnsupportedRelation(type, type, "object intersection");
                    }
                }
            }
        }
    }

    private void RequireSupportedObjectRelationType(Type type, Stack<Type> pending)
    {
        ObjectFlags objectFlags = type.ObjectFlags();
        if ((objectFlags & ObjectFlags.Anonymous) != 0)
        {
            const ObjectFlags unsupportedObjectFlags =
                ObjectFlags.ClassOrInterface |
                ObjectFlags.Reference |
                ObjectFlags.Mapped |
                ObjectFlags.ReverseMapped |
                ObjectFlags.EvolvingArray |
                ObjectFlags.InstantiationExpressionType |
                ObjectFlags.SingleSignatureType |
                ObjectFlags.JsxAttributes |
                ObjectFlags.JSLiteral |
                ObjectFlags.ObjectLiteralPatternWithComputedProperties |
                ObjectFlags.ObjectRestType |
                ObjectFlags.IsClassInstanceClone;
            if ((objectFlags & unsupportedObjectFlags) != 0)
            {
                throw UnsupportedRelation(type, type, "unsupported anonymous object flags");
            }

            return;
        }

        if ((objectFlags & ObjectFlags.Reference) != 0 && IsTupleType(type))
        {
            TupleType target = type.TargetTupleType()!;
            if ((target.CombinedFlags & ElementFlags.Variadic) != 0)
            {
                throw UnsupportedRelation(type, type, "variadic tuple");
            }

            Type[]? typeArguments = GetTypeArgumentsForRelation(type);
            if (typeArguments is not null)
            {
                for (int index = typeArguments.Length - 1; index >= 0; index--)
                {
                    pending.Push(typeArguments[index]);
                }
            }

            PrepareTupleMembersForRelation(type);
            return;
        }

        const ObjectFlags unsupportedClassOrReferenceFlags =
            ObjectFlags.Mapped |
            ObjectFlags.ReverseMapped |
            ObjectFlags.EvolvingArray |
            ObjectFlags.InstantiationExpressionType |
            ObjectFlags.SingleSignatureType |
            ObjectFlags.JsxAttributes |
            ObjectFlags.JSLiteral |
            ObjectFlags.ObjectLiteralPatternWithComputedProperties |
            ObjectFlags.ObjectRestType |
            ObjectFlags.IsClassInstanceClone;

        if ((objectFlags & unsupportedClassOrReferenceFlags) == 0 &&
            (objectFlags & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0 &&
            type.SymbolValue is not null)
        {
            Type target = (objectFlags & ObjectFlags.Reference) != 0 ? type.Target()! : type;
            ObjectFlags targetFlags = target.ObjectFlags();
            if ((targetFlags & ObjectFlags.ClassOrInterface) == 0 ||
                (targetFlags & unsupportedClassOrReferenceFlags) != 0)
            {
                throw UnsupportedRelation(type, type, "non-class reference target");
            }

            Type[]? typeArguments = GetTypeArgumentsForRelation(type);
            if (typeArguments is not null)
            {
                for (int index = typeArguments.Length - 1; index >= 0; index--)
                {
                    pending.Push(typeArguments[index]);
                }
            }

            return;
        }

        throw UnsupportedRelation(type, type, "class, interface, mapped, or generic object");
    }

    private static NotSupportedException UnsupportedRelation(Type source, Type target, string branch) =>
        new($"Relation branch '{branch}' for flags '{source.Flags()}' and '{target.Flags()}' " +
            "is outside the supported primitive, object, and tuple relation slice.");

    /// <summary>Normalizes a supported type using the upstream relation normalization order.</summary>
    internal Type GetNormalizedType(Type type, bool writing)
    {
        while (true)
        {
            Type normalized;
            if (IsFreshLiteralType(type))
            {
                normalized = type.AsLiteralType().RegularTypeData!;
            }
            else if (IsGenericTupleType(type))
            {
                throw UnsupportedRelation(type, type, "generic tuple normalization");
            }
            else if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
            {
                if (type.AsTypeReference()!.Node is not null)
                {
                    normalized = CreateTypeReference(
                        type.Target()!,
                        GetTypeArgumentsForRelation(type));
                }
                else
                {
                    normalized = GetSingleBaseForNonAugmentingSubtypeForRelation(type) ?? type;
                }
            }
            else if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
            {
                normalized = GetNormalizedUnionOrIntersectionType(type, writing);
            }
            else if ((type.Flags() & (TypeFlags.Substitution | TypeFlags.Simplifiable)) != 0)
            {
                throw UnsupportedRelation(type, type, "normalization");
            }
            else
            {
                return type;
            }

            if (ReferenceEquals(normalized, type))
            {
                return normalized;
            }

            type = normalized;
        }
    }

    /// <summary>Applies the supported reduction/normalization path for unions and intersections.</summary>
    private Type GetNormalizedUnionOrIntersectionType(Type type, bool writing)
    {
        Type reduced = GetReducedType(type);
        if (!ReferenceEquals(reduced, type))
        {
            return reduced;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            bool hasInstantiable = false;
            bool hasNullableOrEmpty = false;
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                hasInstantiable |= (constituent.Flags() & TypeFlags.Instantiable) != 0;
                hasNullableOrEmpty |= (constituent.Flags() & TypeFlags.Nullable) != 0 ||
                                      IsEmptyAnonymousObjectTypeForRelation(constituent);
                if (hasInstantiable && hasNullableOrEmpty)
                {
                    throw UnsupportedRelation(type, type, "intersection normalization");
                }
            }
        }

        return type;
    }

    /// <summary>Reduces union/intersection types on the primitive slice without object properties.</summary>
    private Type GetReducedType(Type type)
    {
        if ((type.Flags() & (TypeFlags.Union | TypeFlags.Intersection)) == 0)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            if ((type.ObjectFlags() & ObjectFlags.ContainsIntersections) != 0)
            {
                UnionType union = type.AsUnionType();
                if (union.ResolvedReducedType is not null)
                {
                    return union.ResolvedReducedType;
                }

                Type reduced = GetReducedUnionType(type);
                union.ResolvedReducedType = reduced;
                return reduced;
            }
        }
        else
        {
            if ((type.ObjectFlags() & ObjectFlags.IsNeverIntersectionComputed) == 0)
            {
                type.ObjectFlagsValue |= ObjectFlags.IsNeverIntersectionComputed;
                // Supported constituents are primitive/literal types and carry no object properties.
            }

            if ((type.ObjectFlags() & ObjectFlags.IsNeverIntersection) != 0)
            {
                return NeverType!;
            }
        }

        return type;
    }

    private Type GetReducedUnionType(Type unionType)
    {
        Type[] sourceTypes = unionType.Types() ?? [];
        var reducedTypes = new Type[sourceTypes.Length];
        bool changed = false;
        for (int index = 0; index < sourceTypes.Length; index++)
        {
            reducedTypes[index] = GetReducedType(sourceTypes[index]);
            changed |= !ReferenceEquals(reducedTypes[index], sourceTypes[index]);
        }

        if (!changed)
        {
            return unionType;
        }

        Type reduced = GetUnionType(reducedTypes);
        if ((reduced.Flags() & TypeFlags.Union) != 0)
        {
            reduced.AsUnionType().ResolvedReducedType = reduced;
        }

        return reduced;
    }

    /// <summary>Returns source unchanged unless it is a fresh object literal requiring a regular clone.</summary>
    internal Type GetRegularTypeOfObjectLiteral(Type type)
    {
        if (!IsObjectLiteralTypeForRelation(type) ||
            (type.ObjectFlags() & ObjectFlags.FreshLiteral) == 0)
        {
            return type;
        }

        return GetRegularTypeOfObjectLiteralCore(type);
    }

    /// <summary>
    /// Ports upstream <c>getEffectiveConstraintOfIntersection</c> for type
    /// parameters and intersections whose combined constraint can satisfy a
    /// union or disjoint-domain relation.
    /// </summary>
    internal Type? GetEffectiveConstraintOfIntersectionForRelation(Type[] types, bool targetIsUnion)
    {
        var constraints = new List<Type>();
        bool hasDisjointDomainType = false;
        for (int index = 0; index < types.Length; index++)
        {
            Type constituent = types[index];
            if ((constituent.Flags() & TypeFlags.Instantiable) != 0)
            {
                Type? constraint = GetConstraintOfTypeForRelation(constituent);
                while (constraint is not null &&
                       (constraint.Flags() &
                        (TypeFlags.TypeParameter | TypeFlags.Index | TypeFlags.Conditional)) != 0)
                {
                    constraint = GetConstraintOfTypeForRelation(constraint);
                }

                if (constraint is not null)
                {
                    constraints.Add(constraint);
                    if (targetIsUnion)
                    {
                        constraints.Add(constituent);
                    }
                }
            }
            else if ((constituent.Flags() & TypeFlags.DisjointDomains) != 0 ||
                     IsEmptyAnonymousObjectTypeForRelation(constituent))
            {
                hasDisjointDomainType = true;
            }
        }

        if (constraints.Count != 0 && (targetIsUnion || hasDisjointDomainType))
        {
            if (hasDisjointDomainType)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    Type constituent = types[index];
                    if ((constituent.Flags() & TypeFlags.DisjointDomains) != 0 ||
                        IsEmptyAnonymousObjectTypeForRelation(constituent))
                    {
                        constraints.Add(constituent);
                    }
                }
            }

            return GetNormalizedType(
                GetIntersectionTypeEx(
                    constraints.ToArray(),
                    IntersectionFlags.NoConstraintReduction,
                    null),
                writing: false);
        }

        return null;
    }

    /// <summary>Resolves a type-parameter constraint with declaration-backed support.</summary>
    internal Type? GetConstraintOfTypeParameterForRelation(Type type) =>
        GetConstraintOfTypeParameterForTypeArguments(type);

    /// <summary>Resolves a relation constraint for type parameters and other constrained types.</summary>
    internal Type? GetConstraintOfTypeForRelation(Type type) =>
        (type.Flags() & TypeFlags.TypeParameter) != 0
            ? GetConstraintOfTypeParameterForRelation(type)
            : GetConstraintOfType(type);

    /// <summary>Filters a union (or singleton type) by the supplied type flags.</summary>
    internal Type ExtractTypesOfKind(Type type, TypeFlags kind)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            int firstRemoved = -1;
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & kind) == 0)
                {
                    firstRemoved = index;
                    break;
                }
            }

            if (firstRemoved < 0)
            {
                return type;
            }

            var filtered = new List<Type>(types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & kind) != 0)
                {
                    filtered.Add(types[index]);
                }
            }

            UnionType union = type.AsUnionType();
            Type? origin = union.OriginData;
            Type? newOrigin = null;
            if (origin is not null && (origin.Flags() & TypeFlags.Union) != 0)
            {
                Type[] originTypes = origin.Types() ?? [];
                var originFiltered = new List<Type>(originTypes.Length);
                for (int index = 0; index < originTypes.Length; index++)
                {
                    Type constituent = originTypes[index];
                    if ((constituent.Flags() & TypeFlags.Union) != 0 ||
                        (constituent.Flags() & kind) != 0)
                    {
                        originFiltered.Add(constituent);
                    }
                }

                if (originTypes.Length - originFiltered.Count == types.Length - filtered.Count)
                {
                    if (originFiltered.Count == 1)
                    {
                        return originFiltered[0];
                    }

                    newOrigin = NewUnionType(ObjectFlags.None, originFiltered.ToArray());
                }
            }

            ObjectFlags objectFlags = union.ObjectFlags() &
                (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections);
            return GetUnionTypeFromSortedList(filtered.ToArray(), objectFlags, null, newOrigin);
        }

        if ((type.Flags() & TypeFlags.Never) != 0 || (type.Flags() & kind) != 0)
        {
            return type;
        }

        return NeverType!;
    }

    /// <summary>Returns the empty string when the supplied union cannot have a discriminant map.</summary>
    internal string GetKeyPropertyName(Type type)
    {
        UnionType union = type.AsUnionType();
        if (union.KeyPropertyName.Length == 0)
        {
            Type[] types = union.Types() ?? [];
            int nonPrimitiveCount = 0;
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() &
                     (TypeFlags.Object | TypeFlags.InstantiableNonPrimitive)) != 0)
                {
                    nonPrimitiveCount++;
                }
            }

            if (types.Length < 10 ||
                (union.ObjectFlags() & ObjectFlags.PrimitiveUnion) != 0 ||
                nonPrimitiveCount < 10)
            {
                union.KeyPropertyName = AstTools.InternalSymbolNameMissing;
            }
            else
            {
                throw UnsupportedRelation(type, type, "discriminated union key discovery");
            }
        }

        return union.KeyPropertyName == AstTools.InternalSymbolNameMissing
            ? string.Empty
            : union.KeyPropertyName;
    }

    /// <summary>Returns a discriminant constituent when supported; primitive unions have none.</summary>
    internal Type? GetMatchingUnionConstituentForType(Type unionType, Type type)
    {
        string keyPropertyName = GetKeyPropertyName(unionType);
        if (keyPropertyName.Length == 0)
        {
            return null;
        }

        throw UnsupportedRelation(unionType, type, "discriminated union constituent lookup");
    }

    /// <summary>
    /// Returns whether a supported union/intersection contains a generic object type, using
    /// the mainline shared generic-flag computation for its exact flag side effects.
    /// </summary>
    internal bool IsGenericObjectType(Type type) =>
        (GetGenericObjectFlags(type) & ObjectFlags.IsGenericObjectType) != 0;
}
