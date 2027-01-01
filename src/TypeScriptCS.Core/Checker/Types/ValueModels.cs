// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (TypePredicate and IndexInfo).
// Apache-2.0 modifications: ported constructors, field order, and accessors for TypeScriptCS.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Describes a type predicate attached to a signature.</summary>
internal partial class TypePredicate
{
    /// <summary>Predicate kind.</summary>
    internal TypePredicateKind KindData;

    /// <summary>Parameter index in the signature, using the upstream 32-bit integer width.</summary>
    internal int ParameterIndexData;

    /// <summary>Parameter name.</summary>
    internal string ParameterNameData = string.Empty;

    /// <summary>Predicate type, when present.</summary>
    internal Type? TypeData;

    /// <summary>Creates a predicate in the same keyed-field initialization order as upstream.</summary>
    internal static TypePredicate NewTypePredicate(
        TypePredicateKind kind,
        string parameterName,
        int parameterIndex,
        Type? type)
    {
        var predicate = new TypePredicate
        {
            KindData = kind,
            ParameterNameData = parameterName,
            ParameterIndexData = parameterIndex,
            TypeData = type,
        };
        return predicate;
    }

    /// <summary>Returns the predicate type.</summary>
    internal Type? Type() => TypeData;

    /// <summary>Returns the predicate kind.</summary>
    internal TypePredicateKind Kind() => KindData;

    /// <summary>Returns the parameter index.</summary>
    internal int ParameterIndex() => ParameterIndexData;

    /// <summary>Returns the parameter name.</summary>
    internal string ParameterName() => ParameterNameData;
}

/// <summary>Information about an index signature on a structured type.</summary>
internal partial class IndexInfo
{
    /// <summary>Index key type.</summary>
    internal Type? KeyTypeData;

    /// <summary>Indexed value type.</summary>
    internal Type? ValueTypeData;

    /// <summary>Whether the index signature is readonly.</summary>
    internal bool IsReadonlyData;

    /// <summary>Index signature declaration node.</summary>
    internal Node? DeclarationData;

    /// <summary>Synthetic property symbol for the index signature.</summary>
    internal Symbol? IndexSymbol;

    /// <summary>Computed-property elements contributing to the key type.</summary>
    internal Node[]? Components;

    /// <summary>Creates index information with the four upstream constructor fields.</summary>
    internal static IndexInfo NewIndexInfo(
        Type keyType,
        Type valueType,
        bool isReadonly,
        Node? declaration)
    {
        var info = new IndexInfo
        {
            KeyTypeData = keyType,
            ValueTypeData = valueType,
            IsReadonlyData = isReadonly,
            DeclarationData = declaration,
        };
        return info;
    }

    /// <summary>Returns the index key type.</summary>
    internal Type? KeyType() => KeyTypeData;

    /// <summary>Returns the indexed value type.</summary>
    internal Type? ValueType() => ValueTypeData;

    /// <summary>Returns whether the index signature is readonly.</summary>
    internal bool IsReadonly() => IsReadonlyData;

    /// <summary>Returns the index signature declaration.</summary>
    internal Node? Declaration() => DeclarationData;
}
