// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/types.go (Signature, signatureExtra,
// CompositeSignature, SignatureLinks).
// Apache-2.0 modifications: ported signature storage, lazy extra metadata,
// predicate flag encoding, identity, and 32-bit argument-count width to C#.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Links cached for a signature node or call-like expression.</summary>
internal partial class SignatureLinks
{
    /// <summary>Cached signature of a signature node or call expression.</summary>
    internal Signature? ResolvedSignature;

    /// <summary>Signature with possible control-flow effects.</summary>
    internal Signature? EffectsSignature;

    /// <summary>Signature for a decorator as if invoked by the runtime.</summary>
    internal Signature? DecoratorSignature;
}

/// <summary>Optional metadata allocated for a signature only when needed.</summary>
internal sealed class SignatureExtra
{
    /// <summary>Type parameters; null and non-null empty arrays remain distinct.</summary>
    internal Type[]? TypeParametersData;

    /// <summary>Explicit this parameter symbol, when present.</summary>
    internal Symbol? ThisParameterData;

    /// <summary>Resolved type predicate, when present.</summary>
    internal TypePredicate? ResolvedTypePredicateData;

    /// <summary>Isolated signature object type, when computed.</summary>
    internal Type? IsolatedSignatureType;

    /// <summary>Composite signature metadata for union or intersection signatures.</summary>
    internal CompositeSignature? CompositeData;
}

/// <summary>Represents one call or construct signature.</summary>
internal partial class Signature
{
    /// <summary>Checker-assigned 32-bit signature identity.</summary>
    internal SignatureId IdValue;

    /// <summary>Raw signature flags, including the internal no-predicate bit.</summary>
    internal SignatureFlags FlagsValue;

    /// <summary>Minimum argument count stored as an upstream 32-bit integer.</summary>
    internal int MinArgumentCountValue;

    /// <summary>Cached minimum argument count; -1 means not yet resolved.</summary>
    internal int ResolvedMinArgumentCountValue;

    /// <summary>Signature declaration node, when present.</summary>
    internal Node? DeclarationValue;

    /// <summary>Parameter symbols in declaration order; null preserves a nil Go slice.</summary>
    internal Symbol[]? ParametersData;

    /// <summary>Cached return type, when resolved or supplied synthetically.</summary>
    internal Type? ResolvedReturnType;

    /// <summary>Target signature for a cloned or instantiated signature.</summary>
    internal Signature? TargetData;

    /// <summary>Instantiation mapper for this signature, when present.</summary>
    internal TypeMapper? Mapper;

    /// <summary>Lazily allocated optional signature metadata.</summary>
    internal SignatureExtra? Extra;

    /// <summary>Allocates optional metadata when absent and returns the existing record otherwise.</summary>
    internal SignatureExtra EnsureExtra(Checker checker)
    {
        return Extra ??= new SignatureExtra();
    }

    /// <summary>Stores type parameters, allocating optional metadata for non-null empty arrays.</summary>
    internal void SetTypeParameters(Checker checker, Type[]? types)
    {
        if (types is not null || Extra is not null)
        {
            EnsureExtra(checker).TypeParametersData = types;
        }
    }

    /// <summary>Stores the this parameter, allocating optional metadata only for a non-null symbol or existing extra.</summary>
    internal void SetThisParameter(Checker checker, Symbol? parameter)
    {
        if (parameter is not null || Extra is not null)
        {
            EnsureExtra(checker).ThisParameterData = parameter;
        }
    }

    /// <summary>Returns the resolved type predicate, encoding the no-predicate sentinel in flags.</summary>
    internal TypePredicate? GetResolvedTypePredicate(Checker checker)
    {
        if ((FlagsValue & SignatureFlags.NoTypePredicate) != 0)
        {
            return checker.NoTypePredicate;
        }

        if (Extra is null)
        {
            return null;
        }

        return Extra.ResolvedTypePredicateData;
    }

    /// <summary>Stores a resolved type predicate and normalizes the checker's no-predicate sentinel into flags.</summary>
    internal void SetResolvedTypePredicate(Checker checker, TypePredicate? predicate)
    {
        FlagsValue &= ~SignatureFlags.NoTypePredicate;
        if (predicate is not null && ReferenceEquals(predicate, checker.NoTypePredicate))
        {
            FlagsValue |= SignatureFlags.NoTypePredicate;
            predicate = null;
        }

        if (predicate is not null || Extra is not null)
        {
            EnsureExtra(checker).ResolvedTypePredicateData = predicate;
        }
    }

    /// <summary>Returns composite signature metadata, or null when none was allocated.</summary>
    internal CompositeSignature? GetComposite() => Extra?.CompositeData;

    /// <summary>Stores composite signature metadata without clearing an allocated optional record for null.</summary>
    internal void SetComposite(Checker checker, CompositeSignature? composite)
    {
        if (composite is not null || Extra is not null)
        {
            EnsureExtra(checker).CompositeData = composite;
        }
    }

    /// <summary>Returns the isolated signature type, or null when none was computed.</summary>
    internal Type? GetIsolatedSignatureType() => Extra?.IsolatedSignatureType;

    /// <summary>Returns the checker-assigned signature identity.</summary>
    internal SignatureId Id() => IdValue;

    /// <summary>Returns signature flags with the internal no-predicate encoding removed.</summary>
    internal SignatureFlags Flags() => FlagsValue & ~SignatureFlags.NoTypePredicate;

    /// <summary>Returns type parameters, preserving null versus an allocated empty array.</summary>
    internal Type[]? TypeParameters() => Extra?.TypeParametersData;

    /// <summary>Returns the signature declaration node.</summary>
    internal Node? Declaration() => DeclarationValue;

    /// <summary>Returns the target signature of a clone or instantiation.</summary>
    internal Signature? Target() => TargetData;

    /// <summary>Returns the explicit this parameter symbol.</summary>
    internal Symbol? ThisParameter() => Extra?.ThisParameterData;

    /// <summary>Returns parameter symbols in declaration order.</summary>
    internal Symbol[]? Parameters() => ParametersData;

    /// <summary>Returns whether the last parameter was recorded as a rest parameter.</summary>
    internal bool HasRestParameter() => (FlagsValue & SignatureFlags.HasRestParameter) != 0;

    /// <summary>Returns the stored minimum argument count.</summary>
    internal int MinArgumentCount() => MinArgumentCountValue;
}

/// <summary>Identifies constituent signatures of a union or intersection signature.</summary>
internal partial class CompositeSignature
{
    /// <summary>True for a union signature and false for an intersection signature.</summary>
    internal bool IsUnionData;

    /// <summary>Constituent signatures.</summary>
    internal Signature[]? SignaturesData;
}
