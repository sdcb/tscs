// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (structured and object type models).
// Apache-2.0 modifications: ported the type hierarchy, reference relationships, and
// nil-versus-empty slice behavior. Members owned by deferred Signature, Mapper, and
// cache-key slices remain extension points in partial classes rather than substitute types.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Base for types with members and properties.</summary>
internal partial class StructuredType : ConstrainedType
{
    /// <summary>Resolved member table, when available.</summary>
    internal SymbolTable? Members;

    /// <summary>Ordered property symbols; a null array matches a nil Go slice.</summary>
    internal Symbol[]? PropertiesData;

    // structuredTypeExtra is deferred until the Signature and IndexInfo slice lands.

    internal override StructuredType? AsStructuredType() => this;
}

/// <summary>Base for instantiated and origin object types.</summary>
internal partial class ObjectType : StructuredType
{
    /// <summary>Target of an instantiated type.</summary>
    internal Type? TargetData;

    /// <summary>Instantiation mapper for this object type.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Per-origin instantiation cache keyed by serialized type argument IDs.</summary>
    internal Dictionary<CacheHashKey, Type>? Instantiations;

    internal override ObjectType? AsObjectType() => this;
}

/// <summary>An instantiation of an interface, tuple, or generic object type.</summary>
internal partial class TypeReference : ObjectType
{
    /// <summary>Deferred reference node, or null for an eager reference.</summary>
    internal Node? Node;

    /// <summary>Resolved type arguments; null preserves a nil Go slice.</summary>
    internal Type[]? ResolvedTypeArguments;

    /// <summary>Lazy member layout and instantiation state.</summary>
    internal LazyState? Lazy;

    internal override TypeReference? AsTypeReference() => this;
}

/// <summary>Lazy member resolution state for a type reference.</summary>
internal partial class LazyState
{
    /// <summary>Resolved member layout.</summary>
    internal MemberLayout? Layout;

    /// <summary>Instantiation mapper used for lazy members.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Base types used while resolving lazy members.</summary>
    internal Type[]? BaseTypes;

    /// <summary>Whether lazy property symbols have been materialized.</summary>
    internal bool PropertiesResolved;
}

/// <summary>Layout metadata for lazily instantiated member properties.</summary>
internal partial class MemberLayout
{
    /// <summary>Unique identifier for the member layout.</summary>
    internal uint Id;

    /// <summary>Member infos keyed by property name.</summary>
    internal SymbolTable? Members;

    /// <summary>Base index for each member, or -1 when locally declared.</summary>
    internal int[]? BaseIndices;

    /// <summary>Lazily created symbols in member order.</summary>
    internal Symbol?[]? LayoutProperties;
}

/// <summary>Origin or instantiation of a class, interface, or tuple type.</summary>
internal partial class InterfaceType : TypeReference
{
    /// <summary>Outer, local, and this type parameters in upstream order.</summary>
    internal Type[]? AllTypeParameters;

    /// <summary>Number of leading outer type parameters.</summary>
    internal int OuterTypeParameterCount;

    /// <summary>The this type, when present.</summary>
    internal Type? ThisTypeData;

    /// <summary>Whether base types have been resolved.</summary>
    internal bool BaseTypesResolved;

    /// <summary>Whether declared members have been resolved.</summary>
    internal bool DeclaredMembersResolved;

    /// <summary>Resolved base constructor type.</summary>
    internal Type? ResolvedBaseConstructorType;

    /// <summary>Resolved base types.</summary>
    internal Type[]? ResolvedBaseTypes;

    /// <summary>Declared member table.</summary>
    internal SymbolTable? DeclaredMembers;

    // Declared call and construct signatures are added by the Signature slice.

    /// <summary>Declared index signature information.</summary>
    internal IndexInfo[]? DeclaredIndexInfos;

    internal override InterfaceType? AsInterfaceType() => this;

    /// <summary>Returns the outer type parameter slice, preserving nil for an empty list.</summary>
    internal Type[]? OuterTypeParameters()
    {
        if (AllTypeParameters is null || AllTypeParameters.Length == 0)
        {
            return null;
        }

        return AllTypeParameters[..OuterTypeParameterCount];
    }

    /// <summary>Returns local type parameters, excluding outer parameters and thisType.</summary>
    internal Type[]? LocalTypeParameters()
    {
        if (AllTypeParameters is null || AllTypeParameters.Length == 0)
        {
            return null;
        }

        return AllTypeParameters[OuterTypeParameterCount..^1];
    }

    /// <summary>Returns all parameters except thisType, preserving nil for an empty list.</summary>
    internal Type[]? TypeParameters()
    {
        if (AllTypeParameters is null || AllTypeParameters.Length == 0)
        {
            return null;
        }

        return AllTypeParameters[..^1];
    }

    /// <summary>Returns the this type, when present.</summary>
    internal Type? ThisType() => ThisTypeData;
}

/// <summary>Flags and labeled declaration metadata for one tuple element.</summary>
internal struct TupleElementInfo
{
    /// <summary>Element flags for this tuple position.</summary>
    internal ElementFlags FlagsData;

    /// <summary>Named tuple member, parameter declaration, or null.</summary>
    internal Node? LabeledDeclarationData;

    /// <summary>Creates tuple element information with optional labeled declaration.</summary>
    internal TupleElementInfo(ElementFlags flags, Node? labeledDeclaration = null)
    {
        FlagsData = flags;
        LabeledDeclarationData = labeledDeclaration;
    }

    /// <summary>Returns the element flags.</summary>
    internal ElementFlags TupleElementFlags() => FlagsData;

    /// <summary>Returns the optional labeled declaration.</summary>
    internal Node? LabeledDeclaration() => LabeledDeclarationData;
}

/// <summary>A synthesized tuple type.</summary>
internal partial class TupleType : InterfaceType
{
    /// <summary>Tuple element metadata in declaration order.</summary>
    internal TupleElementInfo[]? ElementInfosData;

    /// <summary>Number of required or variadic elements.</summary>
    internal int MinLength;

    /// <summary>Number of initial required or optional elements.</summary>
    internal int FixedLengthData;

    /// <summary>Combined flags of all tuple elements.</summary>
    internal ElementFlags CombinedFlags;

    /// <summary>Whether the tuple is readonly.</summary>
    internal bool Readonly;

    /// <summary>Returns the fixed-length prefix count.</summary>
    internal int FixedLength() => FixedLengthData;

    /// <summary>Returns whether the tuple is readonly.</summary>
    internal bool IsReadonly() => Readonly;

    /// <summary>Returns a newly allocated array of per-element flags.</summary>
    internal ElementFlags[] ElementFlags()
    {
        TupleElementInfo[] infos = ElementInfosData ?? [];
        if (infos.Length == 0)
        {
            return [];
        }

        var result = new ElementFlags[infos.Length];
        for (int index = 0; index < infos.Length; index++)
        {
            result[index] = infos[index].FlagsData;
        }

        return result;
    }

    /// <summary>Returns the tuple element metadata array.</summary>
    internal TupleElementInfo[]? ElementInfos() => ElementInfosData;
}

/// <summary>An object type originating in an instantiation expression.</summary>
internal partial class InstantiationExpressionType : ObjectType
{
    /// <summary>Instantiation expression node.</summary>
    internal Node? Node;
}

/// <summary>A mapped object type.</summary>
internal partial class MappedType : ObjectType
{
    /// <summary>Mapped type declaration node.</summary>
    internal MappedTypeNode? Declaration;

    /// <summary>Mapped type parameter.</summary>
    internal Type? TypeParameterData;

    /// <summary>Constraint type.</summary>
    internal Type? ConstraintTypeData;

    /// <summary>Name type.</summary>
    internal Type? NameTypeData;

    /// <summary>Template type.</summary>
    internal Type? TemplateTypeData;

    /// <summary>Modifiers type.</summary>
    internal Type? ModifiersType;

    /// <summary>Resolved apparent type.</summary>
    internal Type? ResolvedApparentType;

    /// <summary>Whether resolution encountered an error.</summary>
    internal bool ContainsError;

    internal Type? TypeParameter() => TypeParameterData;

    internal Type? ConstraintType() => ConstraintTypeData;

    internal Type? NameType() => NameTypeData;

    internal Type? TemplateType() => TemplateTypeData;

    // ResolveComponents is deferred until its Checker methods are ported.
}

/// <summary>A reverse-mapped object type.</summary>
internal partial class ReverseMappedType : ObjectType
{
    /// <summary>Source type.</summary>
    internal Type? Source;

    /// <summary>Mapped type reference.</summary>
    internal Type? MappedType;

    /// <summary>Constraint type reference.</summary>
    internal Type? ConstraintType;
}

/// <summary>An evolving array object type.</summary>
internal partial class EvolvingArrayType : ObjectType
{
    /// <summary>Array element type.</summary>
    internal Type? ElementType;

    /// <summary>Final array type, when fixed.</summary>
    internal Type? FinalArrayType;
}

/// <summary>Base for union and intersection types.</summary>
internal partial class UnionOrIntersectionType : StructuredType
{
    /// <summary>Constituent types in upstream order.</summary>
    internal Type[]? TypesData;

    /// <summary>Augmented property cache.</summary>
    internal SymbolTable? PropertyCache;

    /// <summary>Property cache without function-property augmentation.</summary>
    internal SymbolTable? PropertyCacheWithoutFunctionPropertyAugment;

    /// <summary>Resolved property symbols.</summary>
    internal Symbol[]? ResolvedProperties;

    internal override UnionOrIntersectionType? AsUnionOrIntersectionType() => this;

    /// <summary>Returns constituent types.</summary>
    internal override Type[]? Types() => TypesData;
}

/// <summary>A union type.</summary>
internal partial class UnionType : UnionOrIntersectionType
{
    /// <summary>Resolved reduced union type.</summary>
    internal Type? ResolvedReducedType;

    /// <summary>Regular non-fresh union type.</summary>
    internal Type? RegularType;

    /// <summary>Denormalized origin type.</summary>
    internal Type? OriginData;

    /// <summary>Property with a unique unit type shared by all object constituents.</summary>
    internal string KeyPropertyName = string.Empty;

    /// <summary>Constituent map keyed by unit type discriminants.</summary>
    internal Dictionary<Type, Type>? ConstituentMap;

    /// <summary>Returns the denormalized origin type.</summary>
    internal Type? Origin() => OriginData;
}

/// <summary>An intersection type.</summary>
internal partial class IntersectionType : UnionOrIntersectionType
{
    /// <summary>Resolved apparent type.</summary>
    internal Type? ResolvedApparentType;

    /// <summary>Instantiation with type parameters mapped to never.</summary>
    internal Type? UniqueLiteralFilledInstantiation;
}

/// <summary>A type parameter.</summary>
internal partial class TypeParameter : ConstrainedType
{
    /// <summary>Declared constraint type.</summary>
    internal Type? Constraint;

    /// <summary>Target type for an instantiated type parameter.</summary>
    internal Type? TargetData;

    /// <summary>Mapper for an instantiated type parameter.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Whether this parameter is the special this type.</summary>
    internal bool IsThisTypeData;

    /// <summary>Whether this parameter is distributed by a conditional type.</summary>
    internal bool IsDistributed;

    /// <summary>Resolved default type.</summary>
    internal Type? ResolvedDefaultType;

    /// <summary>Distributed type, when computed.</summary>
    internal Type? DistributedType;

    /// <summary>Returns whether this parameter is the special this type.</summary>
    internal bool IsThisType() => IsThisTypeData;
}

/// <summary>A keyof index type.</summary>
internal partial class IndexType : ConstrainedType
{
    /// <summary>Target type.</summary>
    internal Type? TargetData;

    /// <summary>Index computation flags.</summary>
    internal IndexFlags IndexFlags;

    /// <summary>Returns the index target.</summary>
    internal override Type? Target() => TargetData;
}

/// <summary>An indexed-access type T[K].</summary>
internal partial class IndexedAccessType : ConstrainedType
{
    /// <summary>Object type being indexed.</summary>
    internal Type? ObjectTypeData;

    /// <summary>Index type.</summary>
    internal Type? IndexTypeData;

    /// <summary>Access flags, including persistent access behavior.</summary>
    internal AccessFlags AccessFlags;

    /// <summary>Resolved constraint, when computed.</summary>
    internal Type? ResolvedConstraint;

    internal Type? ObjectType() => ObjectTypeData;

    internal Type? IndexType() => IndexTypeData;
}

/// <summary>A template literal type.</summary>
internal partial class TemplateLiteralType : ConstrainedType
{
    /// <summary>Literal text segments; always one longer than <see cref="TypesData"/>.</summary>
    internal string[]? TextsData;

    /// <summary>Placeholder types; always at least one element for a valid type.</summary>
    internal Type[]? TypesData;

    internal string[]? Texts() => TextsData;

    internal override Type[]? Types() => TypesData;
}

/// <summary>An uppercase, lowercase, capitalize, or uncapitalize string mapping type.</summary>
internal partial class StringMappingType : ConstrainedType
{
    /// <summary>Target string-like type.</summary>
    internal Type? TargetData;

    internal override Type? Target() => TargetData;
}

/// <summary>A type parameter substitution type.</summary>
internal partial class SubstitutionType : ConstrainedType
{
    /// <summary>Target base type.</summary>
    internal Type? BaseTypeData;

    /// <summary>Constraint the target is known to satisfy.</summary>
    internal Type? Constraint;

    internal Type? BaseType() => BaseTypeData;

    internal Type? SubstConstraint() => Constraint;
}

/// <summary>Shared root for instantiations of a conditional type.</summary>
internal partial class ConditionalRoot
{
    /// <summary>Conditional type declaration node.</summary>
    internal ConditionalTypeNode? NodeData;

    /// <summary>Checked type.</summary>
    internal Type? CheckTypeData;

    /// <summary>Extends type.</summary>
    internal Type? ExtendsTypeData;

    /// <summary>Whether the conditional distributes over unions.</summary>
    internal bool IsDistributiveData;

    /// <summary>Inferred type parameters.</summary>
    internal Type[]? InferTypeParametersData;

    /// <summary>Outer type parameters.</summary>
    internal Type[]? OuterTypeParametersData;

    // CacheHashKey-backed instantiations are added by the mapper/cache slice.

    /// <summary>Alias metadata, when present.</summary>
    internal TypeAlias? AliasData;

    internal Node? Node() => NodeData?.AsNode();

    internal Type? CheckType() => CheckTypeData;

    internal Type? ExtendsType() => ExtendsTypeData;

    internal bool IsDistributive() => IsDistributiveData;

    internal Type[]? InferTypeParameters() => InferTypeParametersData;

    internal Type[]? OuterTypeParameters() => OuterTypeParametersData;

    internal TypeAlias? Alias() => AliasData;
}

/// <summary>An instantiation of a conditional type.</summary>
internal partial class ConditionalType : ConstrainedType
{
    /// <summary>Conditional root metadata.</summary>
    internal ConditionalRoot? RootData;

    /// <summary>Instantiated checked type.</summary>
    internal Type? CheckTypeData;

    /// <summary>Instantiated extends type.</summary>
    internal Type? ExtendsTypeData;

    /// <summary>Resolved true branch.</summary>
    internal Type? ResolvedTrueType;

    /// <summary>Resolved false branch.</summary>
    internal Type? ResolvedFalseType;

    /// <summary>True branch instantiated with the combined mapper.</summary>
    internal Type? ResolvedInferredTrueType;

    /// <summary>Resolved default constraint.</summary>
    internal Type? ResolvedDefaultConstraint;

    /// <summary>Resolved constraint of a distributive conditional type.</summary>
    internal Type? ResolvedConstraintOfDistributive;

    /// <summary>Instantiation mapper.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Combined mapper used for inferred true-branch checks.</summary>
    internal TypeMapper? CombinedMapper;

    internal ConditionalRoot? Root() => RootData;

    internal Type? CheckType() => CheckTypeData;

    internal Type? ExtendsType() => ExtendsTypeData;
}
