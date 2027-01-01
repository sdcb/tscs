// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (IntrinsicType, LiteralType,
// UniqueESSymbolType, ConstrainedType).
// Apache-2.0 modifications: ported with reference identity, lazy extra-field
// semantics, and English source documentation for TypeScriptCS.

using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

/// <summary>A named intrinsic type such as any, unknown, string, or never.</summary>
internal partial class IntrinsicType : TypeBase
{
    /// <summary>Stores the intrinsic name; the Go zero value is the empty string.</summary>
    internal string IntrinsicNameData = string.Empty;

    /// <summary>Returns the intrinsic name.</summary>
    internal string IntrinsicName() => IntrinsicNameData;
}

/// <summary>A string, number, boolean, bigint, or computed enum literal type.</summary>
internal partial class LiteralType : TypeBase
{
    /// <summary>
    /// Stores the literal value: string, <see cref="Number"/>, bool,
    /// <see cref="PseudoBigInt"/>, or null for a computed enum.
    /// </summary>
    internal object? ValueData;

    /// <summary>Fresh version of this literal type, when one has been assigned.</summary>
    internal Type? FreshTypeData;

    /// <summary>Regular non-fresh version; defaults to the literal type itself.</summary>
    internal Type? RegularTypeData;

    /// <summary>Returns the underlying literal value.</summary>
    internal object? Value() => ValueData;

    /// <summary>Returns the fresh literal version.</summary>
    internal Type? FreshType() => FreshTypeData;

    /// <summary>Returns the regular literal version.</summary>
    internal Type? RegularType() => RegularTypeData;

    /// <summary>Formats the literal value using the upstream value-to-string contract.</summary>
    public override string ToString() => Checker.ValueToString(ValueData);
}

/// <summary>A unique symbol type associated with an AST symbol.</summary>
internal partial class UniqueESSymbolType : TypeBase
{
    /// <summary>Stores the unique symbol name.</summary>
    internal string NameData = string.Empty;

    /// <summary>Returns the unique symbol name.</summary>
    internal string Name() => NameData;
}

/// <summary>Base for types with a lazily computed base constraint.</summary>
internal partial class ConstrainedType : TypeBase
{
    /// <summary>Stores the resolved base constraint, or null when unresolved.</summary>
    internal Type? ResolvedBaseConstraint;

    internal override ConstrainedType? AsConstrainedType() => this;
}
