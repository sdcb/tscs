// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (getSignatureInstantiation,
// getSingleCallOrConstructSignature, getSingleSignature, getOrCreateTypeFromSignature,
// getCanonicalSignature, createCanonicalSignature, getUniqueTypeParameters,
// and instantiateSignatureInContextOf).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports signature instantiation, contextual-signature
// instantiation, signature object types, canonical signatures, and unique inferred
// type parameters for inference wiring. Generic rest and contextual JSX coercion
// remain outside this slice.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Instantiates a signature, filling omitted type arguments with defaults or unknown/any.</summary>
    internal Signature GetSignatureInstantiation(
        Signature sig,
        Type[]? typeArguments,
        bool isJavaScript,
        Type[]? inferredTypeParameters)
    {
        Type[]? typeParameters = sig.TypeParameters();
        Type[] filledTypeArguments = FillMissingInferenceTypeArguments(
            typeArguments,
            typeParameters,
            GetMinTypeArgumentCount(typeParameters),
            isJavaScript);
        Signature instantiatedSignature = GetSignatureInstantiationWithoutFillingInTypeArguments(
            sig,
            filledTypeArguments);
        if (inferredTypeParameters is { Length: > 0 })
        {
            Signature? returnSignature = GetSingleCallOrConstructSignature(
                GetReturnTypeOfSignature(instantiatedSignature));
            if (returnSignature is not null)
            {
                Signature newReturnSignature = CloneSignature(returnSignature);
                newReturnSignature.SetTypeParameters(this, inferredTypeParameters);
                Type newReturnType = GetOrCreateTypeFromSignature(newReturnSignature);
                newReturnType.AsObjectType()!.Mapper = instantiatedSignature.Mapper;
                Signature newInstantiatedSignature = CloneSignature(instantiatedSignature);
                newInstantiatedSignature.ResolvedReturnType = newReturnType;
                return newInstantiatedSignature;
            }
        }

        return instantiatedSignature;
    }

    /// <summary>Returns a single call or construct signature when the object has no members and no other signature kind.</summary>
    internal Signature? GetSingleCallOrConstructSignature(Type type)
    {
        Signature? callSignature = GetSingleCallSignature(type);
        if (callSignature is not null)
        {
            return callSignature;
        }

        return GetSingleSignatureForInference(type, SignatureKind.Construct, allowMembers: false);
    }

    private Signature? GetSingleSignatureForInference(Type type, SignatureKind kind, bool allowMembers)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return null;
        }

        StructuredType resolved = ResolveStructuredTypeMembers(type);
        if (allowMembers ||
            (!resolved.HasProperties() && (resolved.GetIndexInfos()?.Length ?? 0) == 0))
        {
            Signature[] callSignatures = resolved.CallSignatures() ?? [];
            Signature[] constructSignatures = resolved.ConstructSignatures() ?? [];
            if (kind == SignatureKind.Call &&
                callSignatures.Length == 1 && constructSignatures.Length == 0)
            {
                return callSignatures[0];
            }

            if (kind == SignatureKind.Construct &&
                constructSignatures.Length == 1 && callSignatures.Length == 0)
            {
                return constructSignatures[0];
            }
        }

        return null;
    }

    /// <summary>Returns the cached anonymous object type representing one isolated signature.</summary>
    internal Type GetOrCreateTypeFromSignature(Signature signature)
    {
        if (signature.GetIsolatedSignatureType() is null)
        {
            Kind kind = signature.DeclarationValue?.Kind ?? Kind.Unknown;
            bool isConstructor = kind is Kind.Unknown
                or Kind.Constructor
                or Kind.ConstructSignature
                or Kind.ConstructorType;
            Symbol? symbol = signature.DeclarationValue is { } declaration
                ? GetSymbolOfDeclaration(declaration)
                : null;
            Type type = NewObjectType(
                ObjectFlags.Anonymous | ObjectFlags.SingleSignatureType,
                symbol);
            if (isConstructor)
            {
                SetStructuredTypeMembers(type, null, null, [signature], null);
            }
            else
            {
                SetStructuredTypeMembers(type, null, [signature], null, null);
            }

            signature.EnsureExtra(this).IsolatedSignatureType = type;
        }

        return signature.GetIsolatedSignatureType()!;
    }

    /// <summary>Returns a cached canonical instantiation of a generic signature.</summary>
    internal Signature GetCanonicalSignature(Signature signature)
    {
        Type[]? typeParameters = signature.TypeParameters();
        if (typeParameters is null || typeParameters.Length == 0)
        {
            return signature;
        }

        var key = new CachedSignatureKey(signature, SignatureKeyCanonical);
        CachedSignatures ??= new Dictionary<CachedSignatureKey, Signature>();
        if (!CachedSignatures.TryGetValue(key, out Signature? canonical))
        {
            canonical = CreateCanonicalSignature(signature);
            CachedSignatures[key] = canonical;
        }

        return canonical;
    }

    private Signature CreateCanonicalSignature(Signature signature)
    {
        Type[] typeParameters = signature.TypeParameters()!;
        var typeArguments = new Type[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type typeParameter = typeParameters[index];
            Type? target = typeParameter.Target();
            typeArguments[index] = target is not null &&
                GetConstraintOfTypeParameterForInference(target) is null
                    ? target
                    : typeParameter;
        }

        return GetSignatureInstantiation(
            signature,
            typeArguments,
            signature.DeclarationValue is { } declaration && AstTools.IsInJSFile(declaration),
            inferredTypeParameters: null);
    }

    /// <summary>
    /// Ports upstream <c>instantiateSignatureInContextOf</c>: infers a generic
    /// signature from a contextual signature and instantiates it through
    /// <see cref="GetSignatureInstantiation"/>.
    /// </summary>
    internal Signature InstantiateSignatureInContextOf(
        Signature signature,
        Signature contextualSignature,
        InferenceContext? inferenceContext,
        TypeComparer? compareTypes = null)
    {
        InferenceContext context = NewInferenceContext(
            GetTypeParametersForMapper(signature) ?? [],
            signature,
            InferenceFlags.None,
            compareTypes);
        Type? restType = GetEffectiveRestType(contextualSignature);
        TypeMapper? mapper = null;
        if (inferenceContext is not null)
        {
            mapper = restType is not null && (restType.Flags() & TypeFlags.TypeParameter) != 0
                ? inferenceContext.NonFixingMapper
                : inferenceContext.Mapper;
        }

        Signature sourceSignature = mapper is not null
            ? InstantiateSignature(contextualSignature, mapper)
            : contextualSignature;
        ApplyToParameterTypes(
            sourceSignature,
            signature,
            (source, target) => InferTypes(
                context.Inferences,
                source,
                target,
                InferencePriority.None,
                contravariant: false));
        if (inferenceContext is null)
        {
            ApplyToReturnTypes(
                contextualSignature,
                signature,
                (source, target) => InferTypes(
                    context.Inferences,
                    source,
                    target,
                    InferencePriority.ReturnType,
                    contravariant: false));
        }

        return GetSignatureInstantiation(
            signature,
            GetInferredTypes(context),
            contextualSignature.DeclarationValue is { } declaration && AstTools.IsInJSFile(declaration),
            inferredTypeParameters: null);
    }

    /// <summary>Renames type parameters that collide with already inferred type parameters.</summary>
    internal Type[] GetUniqueTypeParameters(InferenceContext context, Type[] typeParameters)
    {
        var oldTypeParameters = new List<Type>();
        var newTypeParameters = new List<Type>();
        var result = new List<Type>(typeParameters.Length);
        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type typeParameter = typeParameters[index];
            string name = typeParameter.SymbolValue?.Name()
                ?? throw new InvalidOperationException("Type parameter has no symbol.");
            if (HasTypeParameterByName(context.InferredTypeParameters, name) ||
                HasTypeParameterByName(result, name))
            {
                string newName = GetUniqueTypeParameterName(
                    ConcatenateTypeParameters(context.InferredTypeParameters, result),
                    name);
                Symbol symbol = NewSymbol(SymbolFlags.TypeParameter, newName);
                Type newTypeParameter = NewTypeParameter(symbol);
                newTypeParameter.AsTypeParameter().TargetData = typeParameter;
                oldTypeParameters.Add(typeParameter);
                newTypeParameters.Add(newTypeParameter);
                result.Add(newTypeParameter);
            }
            else
            {
                result.Add(typeParameter);
            }
        }

        if (newTypeParameters.Count != 0)
        {
            TypeMapper mapper = NewTypeMapper(oldTypeParameters.ToArray(), newTypeParameters.ToArray());
            for (int index = 0; index < newTypeParameters.Count; index++)
            {
                newTypeParameters[index].AsTypeParameter().Mapper = mapper;
            }
        }

        return result.ToArray();
    }

    private static bool HasTypeParameterByName(Type[]? typeParameters, string name)
        => HasTypeParameterByName(typeParameters is null ? null : (IReadOnlyList<Type>)typeParameters, name);

    private static bool HasTypeParameterByName(IReadOnlyList<Type>? typeParameters, string name)
    {
        if (typeParameters is null)
        {
            return false;
        }

        for (int index = 0; index < typeParameters.Count; index++)
        {
            if (typeParameters[index].SymbolValue?.Name() == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string GetUniqueTypeParameterName(
        IReadOnlyList<Type>? typeParameters,
        string baseName)
    {
        while (baseName.Length > 1 && baseName[^1] is >= '0' and <= '9')
        {
            baseName = baseName[..^1];
        }

        int index = 1;
        while (true)
        {
            string augmentedName = baseName + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!HasTypeParameterByName(typeParameters, augmentedName))
            {
                return augmentedName;
            }

            index++;
        }
    }

    private static IReadOnlyList<Type>? ConcatenateTypeParameters(
        Type[]? first,
        IReadOnlyList<Type> second)
    {
        if (first is null || first.Length == 0)
        {
            return second;
        }

        var result = new List<Type>(first.Length + second.Count);
        result.AddRange(first);
        for (int index = 0; index < second.Count; index++)
        {
            result.Add(second[index]);
        }

        return result;
    }
}
