// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getReturnTypeOfSignature, getReturnTypeFromAnnotation, and
// getReturnTypeOfFullSignature) and checker/exports.go (GetReturnTypeOfSignature).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates cached explicit return-type annotation
// resolution, target and composite signature instantiation, call-chain
// optionality, circular annotation diagnostics, and the shared type-resolution
// stack hooks to C#. Body inference, constructors, accessors, and JavaScript
// full signatures fail explicitly until their owning checker slices are available.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Resolves and caches a signature's return type through the upstream path.</summary>
    internal Type GetReturnTypeOfSignature(Signature sig)
    {
        ArgumentNullException.ThrowIfNull(sig);
        if (sig.ResolvedReturnType is not null)
        {
            return sig.ResolvedReturnType;
        }

        if (!PushTypeResolution(sig, TypeSystemPropertyName.ResolvedReturnType))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        Type type;
        try
        {
            if (sig.Target() is { } target)
            {
                type = InstantiateType(GetReturnTypeOfSignature(target), sig.Mapper)
                    ?? throw new InvalidOperationException("Instantiated signature return type resolved to null.");
            }
            else if (sig.GetComposite() is { } composite)
            {
                Signature[] signatures = composite.SignaturesData ?? [];
                var returnTypes = new Type[signatures.Length];
                for (int index = 0; index < signatures.Length; index++)
                {
                    returnTypes[index] = GetReturnTypeOfSignature(signatures[index]);
                }

                Type combined = composite.IsUnionData
                    ? GetUnionTypeEx(returnTypes, UnionReduction.Subtype, null, null)
                    : GetIntersectionType(returnTypes);
                type = InstantiateType(combined, sig.Mapper) ?? combined;
            }
            else
            {
                Node declaration = sig.Declaration()
                    ?? throw new InvalidOperationException("Signature has no declaration node.");
                Type? annotated = GetReturnTypeFromAnnotation(declaration);
                if (annotated is not null)
                {
                    type = annotated;
                }
                else if (NodeAccessors.Body(declaration) is { } body && !BinderTools.NodeIsMissing(body))
                {
                    throw UnsupportedSymbolFeature("getReturnTypeFromBody");
                }
                else
                {
                    type = RequireInitializedType(AnyType, nameof(AnyType));
                }
            }

            if ((sig.FlagsValue & SignatureFlags.IsInnerCallChain) != 0)
            {
                if (StrictNullChecks)
                {
                    type = GetUnionType(
                    [
                        type,
                        RequireInitializedType(OptionalType, nameof(OptionalType)),
                    ]);
                }
            }
            else if ((sig.FlagsValue & SignatureFlags.IsOuterCallChain) != 0)
            {
                type = GetOptionalType(type, isProperty: false);
            }

            if (!PopTypeResolution())
            {
                if (sig.Declaration() is { } circularDeclaration)
                {
                    Node? typeNode = NodeAccessors.Type(circularDeclaration);
                    if (typeNode is not null)
                    {
                        Error(typeNode, DiagnosticMessages.ReturnTypeAnnotationCircularlyReferencesItself);
                    }
                    else if (NoImplicitAny)
                    {
                        Node? name = AstTools.GetNameOfDeclaration(circularDeclaration);
                        if (name is not null)
                        {
                            Error(
                                name,
                                DiagnosticMessages.X0ImplicitlyHasReturnTypeAnyBecauseItDoesNotHaveAReturnTypeAnnotationAndIsReferencedDirectlyOrIndirectlyInOneOfItsReturnExpressions,
                                BinderTools.DeclarationNameToString(name));
                        }
                        else
                        {
                            Error(
                                circularDeclaration,
                                DiagnosticMessages.FunctionImplicitlyHasReturnTypeAnyBecauseItDoesNotHaveAReturnTypeAnnotationAndIsReferencedDirectlyOrIndirectlyInOneOfItsReturnExpressions);
                        }
                    }
                }

                type = RequireInitializedType(AnyType, nameof(AnyType));
            }
        }
        catch
        {
            PopTypeResolutionAfterFailure(sig, TypeSystemPropertyName.ResolvedReturnType);
            throw;
        }

        if (sig.ResolvedReturnType is null)
        {
            sig.ResolvedReturnType = type;
        }

        return sig.ResolvedReturnType;
    }

    /// <summary>Returns any while a signature return type is resolving, otherwise resolves and caches it.</summary>
    internal Type GetNonCircularReturnTypeOfSignature(Signature sig)
    {
        ArgumentNullException.ThrowIfNull(sig);
        return IsResolvingReturnTypeOfSignature(sig)
            ? RequireInitializedType(AnyType, nameof(AnyType))
            : GetReturnTypeOfSignature(sig);
    }

    /// <summary>Returns whether a signature or one of its composite constituents is resolving its return type.</summary>
    internal bool IsResolvingReturnTypeOfSignature(Signature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        if (signature.GetComposite()?.SignaturesData is { } signatures)
        {
            for (int index = 0; index < signatures.Length; index++)
            {
                if (IsResolvingReturnTypeOfSignature(signatures[index]))
                {
                    return true;
                }
            }
        }

        return signature.ResolvedReturnType is null &&
            FindResolutionCycleStartIndex(signature, TypeSystemPropertyName.ResolvedReturnType) >= 0;
    }

    /// <summary>Returns the explicit return-type annotation of a signature declaration when present.</summary>
    private Type? GetReturnTypeFromAnnotation(Node declaration)
    {
        if (AstTools.IsConstructorDeclaration(declaration))
        {
            throw UnsupportedSymbolFeature("constructor return type resolution");
        }

        Node? returnType = NodeAccessors.Type(declaration);
        if (returnType is not null)
        {
            return GetTypeFromTypeNode(returnType);
        }

        if (AstTools.IsGetAccessorDeclaration(declaration) && HasBindableName(declaration))
        {
            throw UnsupportedSymbolFeature("accessor return type resolution");
        }

        Signature? fullSignature = GetSignatureOfFullSignatureType(declaration);
        return fullSignature is not null ? GetReturnTypeOfSignature(fullSignature) : null;
    }
}
