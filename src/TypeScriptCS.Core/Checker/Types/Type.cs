// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/types.go (Type, TypeBase, casts and guards),
// internal/checker/checker.go (isTupleType).
// Apache-2.0 modifications: ported checker type hierarchy and guards; concrete kinds are
// represented by a shared reference object with C# inheritance in place of Go unsafe casts.

using System;
using TypeScriptCS.Ast;
using ObjectFlagsEnum = TypeScriptCS.Checker.ObjectFlags;

namespace TypeScriptCS.Checker;

/// <summary>Common header and shared behavior for all checker types.</summary>
internal partial class Type
{
    /// <summary>Semantic type flags in their upstream field position.</summary>
    internal TypeFlags FlagsValue;

    /// <summary>Object-specific flags cleared by the checker for fresh object types.</summary>
    internal ObjectFlags ObjectFlagsValue;

    /// <summary>Checker-assigned 32-bit identity value.</summary>
    internal TypeId IdValue;

    /// <summary>Concrete type tag used to validate casts.</summary>
    internal TypeKind KindValue;

    /// <summary>Associated AST symbol, when present.</summary>
    internal Symbol? SymbolValue;

    /// <summary>Type alias metadata, when present.</summary>
    internal TypeAlias? AliasValue;

    /// <summary>Owning checker, when this type was allocated by a factory.</summary>
    internal Checker? CheckerValue;

    /// <summary>Returns the checker-assigned type ID.</summary>
    internal TypeId Id() => IdValue;

    /// <summary>Returns the semantic type flags.</summary>
    internal TypeFlags Flags() => FlagsValue;

    /// <summary>Returns the object flags.</summary>
    internal ObjectFlags ObjectFlags() => ObjectFlagsValue;

    /// <summary>Returns the concrete type kind.</summary>
    internal TypeKind Kind() => KindValue;

    /// <summary>Returns the owning checker, or null for an unowned zero-value type.</summary>
    internal Checker? Owner() => CheckerValue;

    private T CastType<T>(TypeKind kind)
        where T : Type
    {
        if (KindValue != kind)
        {
            throw new InvalidCastException("Invalid type cast");
        }

        return this as T
            ?? throw new InvalidCastException("Invalid type cast");
    }

    // Casts for concrete struct types.

    internal IntrinsicType AsIntrinsicType() => CastType<IntrinsicType>(TypeKind.Intrinsic);

    internal LiteralType AsLiteralType() => CastType<LiteralType>(TypeKind.Literal);

    internal UniqueESSymbolType AsUniqueESSymbolType() =>
        CastType<UniqueESSymbolType>(TypeKind.UniqueESSymbol);

    internal TupleType AsTupleType() => CastType<TupleType>(TypeKind.Tuple);

    internal InstantiationExpressionType AsInstantiationExpressionType() =>
        CastType<InstantiationExpressionType>(TypeKind.InstantiationExpression);

    internal MappedType AsMappedType() => CastType<MappedType>(TypeKind.Mapped);

    internal ReverseMappedType AsReverseMappedType() =>
        CastType<ReverseMappedType>(TypeKind.ReverseMapped);

    internal EvolvingArrayType AsEvolvingArrayType() =>
        CastType<EvolvingArrayType>(TypeKind.EvolvingArray);

    internal TypeParameter AsTypeParameter() =>
        CastType<TypeParameter>(TypeKind.TypeParameter);

    internal UnionType AsUnionType() => CastType<UnionType>(TypeKind.Union);

    internal IntersectionType AsIntersectionType() =>
        CastType<IntersectionType>(TypeKind.Intersection);

    internal IndexType AsIndexType() => CastType<IndexType>(TypeKind.Index);

    internal IndexedAccessType AsIndexedAccessType() =>
        CastType<IndexedAccessType>(TypeKind.IndexedAccess);

    internal TemplateLiteralType AsTemplateLiteralType() =>
        CastType<TemplateLiteralType>(TypeKind.TemplateLiteral);

    internal StringMappingType AsStringMappingType() =>
        CastType<StringMappingType>(TypeKind.StringMapping);

    internal SubstitutionType AsSubstitutionType() =>
        CastType<SubstitutionType>(TypeKind.Substitution);

    internal ConditionalType AsConditionalType() =>
        CastType<ConditionalType>(TypeKind.Conditional);

    // Casts for embedded struct types.

    internal virtual ConstrainedType? AsConstrainedType()
    {
        if ((byte)KindValue >= (byte)TypeKind.TypeParameter &&
            (byte)KindValue <= (byte)TypeKind.Intersection)
        {
            return this as ConstrainedType;
        }

        return null;
    }

    internal virtual StructuredType? AsStructuredType()
    {
        if ((byte)KindValue >= (byte)TypeKind.Object &&
            (byte)KindValue <= (byte)TypeKind.Intersection)
        {
            return this as StructuredType;
        }

        return null;
    }

    internal virtual ObjectType? AsObjectType()
    {
        if ((byte)KindValue >= (byte)TypeKind.Object &&
            (byte)KindValue <= (byte)TypeKind.EvolvingArray)
        {
            return this as ObjectType;
        }

        return null;
    }

    internal virtual TypeReference? AsTypeReference()
    {
        if ((byte)KindValue >= (byte)TypeKind.TypeReference &&
            (byte)KindValue <= (byte)TypeKind.Tuple)
        {
            return this as TypeReference;
        }

        return null;
    }

    internal virtual InterfaceType? AsInterfaceType()
    {
        if ((byte)KindValue >= (byte)TypeKind.Interface &&
            (byte)KindValue <= (byte)TypeKind.Tuple)
        {
            return this as InterfaceType;
        }

        return null;
    }

    internal virtual UnionOrIntersectionType? AsUnionOrIntersectionType()
    {
        if ((byte)KindValue >= (byte)TypeKind.Union &&
            (byte)KindValue <= (byte)TypeKind.Intersection)
        {
            return this as UnionOrIntersectionType;
        }

        return null;
    }

    /// <summary>Returns the distributed union constituents, no items for never, or this type.</summary>
    internal Type[]? Distributed()
    {
        if ((FlagsValue & TypeFlags.Union) != 0)
        {
            return AsUnionType().TypesData;
        }

        if ((FlagsValue & TypeFlags.Never) != 0)
        {
            return null;
        }

        return [this];
    }

    /// <summary>Returns the target of an instantiated or constrained type.</summary>
    internal virtual Type? Target()
    {
        if ((FlagsValue & TypeFlags.Object) != 0)
        {
            return AsObjectType()!.TargetData;
        }

        if ((FlagsValue & TypeFlags.TypeParameter) != 0)
        {
            return AsTypeParameter().TargetData;
        }

        if ((FlagsValue & TypeFlags.Index) != 0)
        {
            return AsIndexType().TargetData;
        }

        if ((FlagsValue & TypeFlags.StringMapping) != 0)
        {
            return AsStringMappingType().TargetData;
        }

        if ((FlagsValue & TypeFlags.Object) != 0 && (ObjectFlagsValue & ObjectFlagsEnum.Mapped) != 0)
        {
            return AsMappedType().TargetData;
        }

        throw new InvalidOperationException("Unhandled case in Type.Target");
    }

    /// <summary>Returns union/intersection or template literal constituent types.</summary>
    internal virtual Type[]? Types()
    {
        if ((FlagsValue & TypeFlags.UnionOrIntersection) != 0)
        {
            return AsUnionOrIntersectionType()!.TypesData;
        }

        if ((FlagsValue & TypeFlags.TemplateLiteral) != 0)
        {
            return AsTemplateLiteralType().TypesData;
        }

        throw new InvalidOperationException("Unhandled case in Type.Types");
    }

    /// <summary>Returns the interface targeted by a type reference.</summary>
    internal InterfaceType? TargetInterfaceType() => AsTypeReference()!.TargetData!.AsInterfaceType();

    /// <summary>Returns the tuple interface targeted by a type reference.</summary>
    internal TupleType? TargetTupleType() => AsTypeReference()!.TargetData!.AsTupleType();

    /// <summary>Returns the associated symbol.</summary>
    internal Symbol? Symbol() => SymbolValue;

    /// <summary>Returns the alias metadata.</summary>
    internal TypeAlias? Alias() => AliasValue;

    internal bool IsUnion() => (FlagsValue & TypeFlags.Union) != 0;

    internal bool IsString() => (FlagsValue & TypeFlags.String) != 0;

    internal bool IsIntersection() => (FlagsValue & TypeFlags.Intersection) != 0;

    internal bool IsStringLiteral() => (FlagsValue & TypeFlags.StringLiteral) != 0;

    internal bool IsNumberLiteral() => (FlagsValue & TypeFlags.NumberLiteral) != 0;

    internal bool IsBigIntLiteral() => (FlagsValue & TypeFlags.BigIntLiteral) != 0;

    internal bool IsEnumLiteral() => (FlagsValue & TypeFlags.EnumLiteral) != 0;

    internal bool IsBooleanLike() => (FlagsValue & TypeFlags.BooleanLike) != 0;

    internal bool IsStringLike() => (FlagsValue & TypeFlags.StringLike) != 0;

    internal bool IsClass() => (ObjectFlagsValue & ObjectFlagsEnum.Class) != 0;

    internal bool IsTypeParameter() => (FlagsValue & TypeFlags.TypeParameter) != 0;

    internal bool IsIndex() => (FlagsValue & TypeFlags.Index) != 0;

    internal bool IsTupleType()
    {
        return (ObjectFlagsValue & ObjectFlagsEnum.Reference) != 0 &&
               (Target()!.ObjectFlags() & ObjectFlagsEnum.Tuple) != 0;
    }
}

/// <summary>Base for concrete types that do not add constrained or structured behavior.</summary>
internal partial class TypeBase : Type
{
    /// <summary>Returns this concrete type as its shared <see cref="Type"/> reference.</summary>
    internal Type AsType() => this;

    internal override ConstrainedType? AsConstrainedType() => null;

    internal override StructuredType? AsStructuredType() => null;

    internal override ObjectType? AsObjectType() => null;

    internal override TypeReference? AsTypeReference() => null;

    internal override InterfaceType? AsInterfaceType() => null;

    internal override UnionOrIntersectionType? AsUnionOrIntersectionType() => null;
}
