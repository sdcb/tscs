// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (Checker signature fields,
// newSignature, setStructuredTypeSignatures).
// Apache-2.0 modifications: preserves 32-bit counter wrapping, allocation order,
// flag storage, predicate sentinel normalization, and nil-versus-empty semantics.

using System;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Counts allocated signatures as an upstream unsigned 32-bit counter.</summary>
    internal uint SignatureCount;

    /// <summary>Sentinel predicate encoded in signature flags instead of allocated metadata.</summary>
    internal TypePredicate? NoTypePredicate;

    /// <summary>Signature links cached by node identity.</summary>
    internal NodeLinkStore<SignatureLinks> SignatureLinks;

    /// <summary>Creates a signature, assigns its wrapped 32-bit ID, and initializes lazy state.</summary>
    internal Signature NewSignature(
        SignatureFlags flags,
        Node? declaration,
        Type[]? typeParameters,
        Symbol? thisParameter,
        Symbol[]? parameters,
        Type? resolvedReturnType,
        TypePredicate? resolvedTypePredicate,
        int minArgumentCount)
    {
        unchecked
        {
            SignatureCount++;
        }

        var signature = new Signature
        {
            IdValue = new SignatureId(SignatureCount),
            FlagsValue = flags,
            DeclarationValue = declaration,
        };
        signature.SetTypeParameters(this, typeParameters);
        signature.ParametersData = parameters;
        signature.SetThisParameter(this, thisParameter);
        signature.ResolvedReturnType = resolvedReturnType;
        signature.SetResolvedTypePredicate(this, resolvedTypePredicate);
        signature.MinArgumentCountValue = minArgumentCount;
        signature.ResolvedMinArgumentCountValue = -1;
        return signature;
    }

    /// <summary>Installs call, construct, and index signature slices on structured type metadata.</summary>
    internal void SetStructuredTypeSignatures(
        StructuredType data,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        if (data.Extra is null &&
            callSignatures is null &&
            constructSignatures is null &&
            indexInfos is null)
        {
            return;
        }

        StructuredTypeExtra extra = data.EnsureExtra();
        if (callSignatures is { Length: > 0 })
        {
            if (constructSignatures is { Length: > 0 })
            {
                var combined = new Signature[callSignatures.Length + constructSignatures.Length];
                Array.Copy(callSignatures, 0, combined, 0, callSignatures.Length);
                Array.Copy(constructSignatures, 0, combined, callSignatures.Length, constructSignatures.Length);
                extra.SignaturesData = combined;
            }
            else
            {
                extra.SignaturesData = callSignatures;
            }

            extra.CallSignatureCount = callSignatures.Length;
        }
        else
        {
            extra.SignaturesData = constructSignatures is { Length: > 0 } ? constructSignatures : null;
            extra.CallSignatureCount = 0;
        }

        extra.IndexInfosData = indexInfos;
    }
}
