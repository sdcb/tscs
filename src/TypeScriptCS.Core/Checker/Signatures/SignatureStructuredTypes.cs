// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (structuredTypeExtra, StructuredType
// signature accessors, InterfaceType declared signature fields).
// Apache-2.0 modifications: completed the signature-backed partial members on
// the existing checker type models without redeclaring their base storage.

using System;

namespace TypeScriptCS.Checker;

/// <summary>Lazily allocated structured-type metadata including signatures and index infos.</summary>
internal sealed class StructuredTypeExtra
{
    /// <summary>Call signatures followed by construct signatures.</summary>
    internal Signature[]? SignaturesData;

    /// <summary>Number of leading entries in <see cref="SignaturesData"/> that are call signatures.</summary>
    internal int CallSignatureCount;

    /// <summary>Index signature information.</summary>
    internal IndexInfo[]? IndexInfosData;

    /// <summary>Cached object type without abstract construct signatures.</summary>
    internal Type? ObjectTypeWithoutAbstractConstructSignatures;
}

internal partial class StructuredType
{
    /// <summary>Lazily allocated signatures and index information.</summary>
    internal StructuredTypeExtra? Extra;

    /// <summary>Returns call signatures, preserving nil versus allocated empty slices.</summary>
    internal Signature[]? CallSignatures()
    {
        if (Extra is null)
        {
            return null;
        }

        Signature[]? signatures = Extra.SignaturesData;
        if (signatures is null)
        {
            return null;
        }

        int count = Extra.CallSignatureCount;
        if (count < 0 || count > signatures.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (count == 0)
        {
            return [];
        }

        return count == signatures.Length ? signatures : signatures[..count];
    }

    /// <summary>Returns construct signatures, preserving nil versus allocated empty slices.</summary>
    internal Signature[]? ConstructSignatures()
    {
        if (Extra is null)
        {
            return null;
        }

        Signature[]? signatures = Extra.SignaturesData;
        if (signatures is null)
        {
            return null;
        }

        int start = Extra.CallSignatureCount;
        if (start < 0 || start > signatures.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(start));
        }

        if (start == 0)
        {
            return signatures;
        }

        return start == signatures.Length ? [] : signatures[start..];
    }

    /// <summary>Returns the combined signature slice, or null when absent.</summary>
    internal Signature[]? GetSignatures() => Extra?.SignaturesData;

    /// <summary>Returns index signature information, or null when absent.</summary>
    internal IndexInfo[]? GetIndexInfos() => Extra?.IndexInfosData;

    /// <summary>Allocates the optional structured-type metadata on first use.</summary>
    internal StructuredTypeExtra EnsureExtra()
    {
        return Extra ??= new StructuredTypeExtra();
    }
}

internal partial class InterfaceType
{
    /// <summary>Declared call signatures; null preserves a nil Go slice.</summary>
    internal Signature[]? DeclaredCallSignatures;

    /// <summary>Declared construct signatures; null preserves a nil Go slice.</summary>
    internal Signature[]? DeclaredConstructSignatures;
}
