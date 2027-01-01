// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (signature cache keys, cloneSignature, signature instantiation and erasure,
// type-parameter mapper preparation, base signatures, instantiateSymbol, and
// this-less declaration checks) and mapper.go (mapper composition reuse).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported signature instantiation, erasure, caching,
// generic type-parameter remapping, symbol instantiation, and base-signature
// construction to C# for TypeScriptCS, preserving order, identity, and flags.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Cache key pairing a signature with type-list or special cache keys.</summary>
internal readonly record struct CachedSignatureKey(Signature Sig, CacheHashKey Key);

internal partial class Checker
{
    internal static readonly CacheHashKey SignatureKeyErased = HashSignatureKey("-");
    internal static readonly CacheHashKey SignatureKeyCanonical = HashSignatureKey("*");
    internal static readonly CacheHashKey SignatureKeyBase = HashSignatureKey("#");
    internal static readonly CacheHashKey SignatureKeyInner = HashSignatureKey("<");
    internal static readonly CacheHashKey SignatureKeyOuter = HashSignatureKey(">");

    /// <summary>Checker-wide signature instantiation and erasure cache.</summary>
    internal Dictionary<CachedSignatureKey, Signature>? CachedSignatures;

    private static CacheHashKey HashSignatureKey(string value)
    {
        var builder = new KeyBuilder();
        builder.WriteString(value);
        return builder.Hash();
    }

    /// <summary>Clones a signature header and metadata while clearing resolved return, predicate, and minimum state.</summary>
    internal Signature CloneSignature(Signature sig)
    {
        Signature result = NewSignature(
            sig.FlagsValue & SignatureFlags.PropagatingFlags,
            sig.DeclarationValue,
            sig.TypeParameters(),
            sig.ThisParameter(),
            sig.ParametersData,
            null,
            null,
            sig.MinArgumentCountValue);
        result.TargetData = sig.TargetData;
        result.Mapper = sig.Mapper;
        result.SetComposite(this, sig.GetComposite());
        return result;
    }

    /// <summary>Clones a signature and replaces its composite metadata with a union signature.</summary>
    internal Signature CreateUnionSignature(Signature sig, Signature[] unionSignatures)
    {
        Signature result = CloneSignature(sig);
        result.SetComposite(this, new CompositeSignature
        {
            IsUnionData = true,
            SignaturesData = unionSignatures,
        });
        result.TargetData = null;
        result.Mapper = null;
        return result;
    }

    /// <summary>Instantiates a generic signature, returning a cached signature for exact type arguments.</summary>
    internal Signature GetSignatureInstantiationWithoutFillingInTypeArguments(
        Signature sig,
        Type[]? typeArguments)
    {
        var key = new CachedSignatureKey(sig, GetTypeListKey(typeArguments));
        CachedSignatures ??= new Dictionary<CachedSignatureKey, Signature>();
        if (!CachedSignatures.TryGetValue(key, out Signature? instantiation))
        {
            instantiation = CreateSignatureInstantiation(sig, typeArguments);
            CachedSignatures[key] = instantiation;
        }

        return instantiation;
    }

    /// <summary>Erases type parameters and instantiates a signature with the supplied type arguments.</summary>
    internal Signature CreateSignatureInstantiation(Signature sig, Type[]? typeArguments)
    {
        return InstantiateSignatureEx(sig, CreateSignatureTypeMapper(sig, typeArguments), eraseTypeParameters: true);
    }

    /// <summary>Creates the mapper from a signature's effective type parameters to the supplied arguments.</summary>
    internal TypeMapper CreateSignatureTypeMapper(Signature sig, Type[]? typeArguments)
    {
        return NewTypeMapper(GetTypeParametersForMapper(sig), typeArguments);
    }

    /// <summary>Maps each signature type parameter through its own instantiation mapper.</summary>
    internal Type[]? GetTypeParametersForMapper(Signature sig)
    {
        Type[]? typeParameters = sig.TypeParameters();
        if (typeParameters is null)
        {
            return null;
        }

        for (int index = 0; index < typeParameters.Length; index++)
        {
            Type original = typeParameters[index];
            Type mapped = InstantiateType(original, GetTypeMapper(original))
                ?? throw new InvalidOperationException("Type parameter instantiation returned null.");
            if (!ReferenceEquals(mapped, original))
            {
                var result = new Type[typeParameters.Length];
                Array.Copy(typeParameters, 0, result, 0, index);
                result[index] = mapped;
                for (int rest = index + 1; rest < typeParameters.Length; rest++)
                {
                    Type restOriginal = typeParameters[rest];
                    result[rest] = InstantiateType(restOriginal, GetTypeMapper(restOriginal))
                        ?? throw new InvalidOperationException("Type parameter instantiation returned null.");
                }

                return result;
            }
        }

        return typeParameters;
    }

    /// <summary>Instantiates a signature, erasing type parameters only for the checker's permissive mapper.</summary>
    internal Signature InstantiateSignature(Signature sig, TypeMapper? mapper)
    {
        return InstantiateSignatureEx(sig, mapper, ReferenceEquals(mapper, PermissiveMapper));
    }

    /// <summary>Instantiates a signature, optionally retaining fresh mapped type parameters.</summary>
    internal Signature InstantiateSignatureEx(
        Signature sig,
        TypeMapper? mapper,
        bool eraseTypeParameters)
    {
        Type[]? freshTypeParameters = null;
        TypeMapper? effectiveMapper = mapper;
        Type[]? typeParameters = sig.TypeParameters();
        if (typeParameters is { Length: > 0 } && !eraseTypeParameters)
        {
            freshTypeParameters = new Type[typeParameters.Length];
            for (int index = 0; index < typeParameters.Length; index++)
            {
                freshTypeParameters[index] = CloneTypeParameter(typeParameters[index]);
            }

            effectiveMapper = CombineTypeMappers(
                NewTypeMapper(typeParameters, freshTypeParameters),
                effectiveMapper);
            for (int index = 0; index < freshTypeParameters.Length; index++)
            {
                freshTypeParameters[index].AsTypeParameter().Mapper = effectiveMapper;
            }
        }

        Signature result = NewSignature(
            sig.FlagsValue & SignatureFlags.PropagatingFlags,
            sig.DeclarationValue,
            freshTypeParameters,
            InstantiateSymbol(sig.ThisParameter(), effectiveMapper),
            InstantiateSymbols(sig.ParametersData, effectiveMapper),
            null,
            null,
            sig.MinArgumentCountValue);
        result.TargetData = sig;
        result.Mapper = effectiveMapper;
        return result;
    }

    /// <summary>Instantiates a list of signatures, preserving slice identity when every element is unchanged.</summary>
    internal Signature[]? InstantiateSignatures(Signature[]? signatures, TypeMapper? mapper)
    {
        return InstantiateList(
            signatures,
            mapper,
            (signature, currentMapper) => InstantiateSignature(signature, currentMapper));
    }

    /// <summary>Instantiates a list of symbols, preserving slice identity when every element is unchanged.</summary>
    internal Symbol[]? InstantiateSymbols(Symbol[]? symbols, TypeMapper? mapper)
    {
        return InstantiateList(
            symbols,
            mapper,
            (symbol, currentMapper) => InstantiateSymbol(symbol, currentMapper));
    }

    private T[]? InstantiateList<T>(
        T[]? values,
        TypeMapper? mapper,
        Func<T, TypeMapper?, T?> instantiator)
        where T : class
    {
        if (values is null)
        {
            return null;
        }

        for (int index = 0; index < values.Length; index++)
        {
            T value = values[index];
            T? mapped = instantiator(value, mapper);
            if (!ReferenceEquals(mapped, value))
            {
                var result = new T[values.Length];
                Array.Copy(values, 0, result, 0, index);
                result[index] = mapped!;
                for (int rest = index + 1; rest < values.Length; rest++)
                {
                    result[rest] = instantiator(values[rest], mapper)!;
                }

                return result;
            }
        }

        return values;
    }

    /// <summary>Instantiates a parameter or member symbol by sharing its data and recording the mapper.</summary>
    internal Symbol? InstantiateSymbol(Symbol? symbol, TypeMapper? mapper)
    {
        if (symbol is null || mapper is null)
        {
            return symbol;
        }

        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (mapper.MapsThisOnly() && IsThisless(symbol))
        {
            return symbol;
        }

        if (links.ResolvedType is not null && !CouldContainTypeVariables(links.ResolvedType))
        {
            if ((symbol.Flags() & SymbolFlags.SetAccessor) == 0)
            {
                return symbol;
            }

            Type? writeType = links.GetWriteType();
            if (writeType is not null && !CouldContainTypeVariables(writeType))
            {
                return symbol;
            }
        }

        if ((symbol.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            symbol = links.Target ??
                throw new InvalidOperationException("Instantiated symbol has no target symbol.");
            mapper = CombineTypeMappers(links.Mapper, mapper);
        }

        Symbol result = NewSharedDataSymbol(symbol);
        result.SetCheckFlags(
            CheckFlags.Instantiated |
            (symbol.CheckFlags() &
             (CheckFlags.Readonly |
              CheckFlags.Late |
              CheckFlags.OptionalParameter |
              CheckFlags.RestParameter)));
        ValueSymbolLinks resultLinks = ValueSymbolLinks.Get(result);
        resultLinks.Target = symbol;
        resultLinks.Mapper = mapper;
        resultLinks.SetNameType(this, links.GetNameType());
        return result;
    }

    /// <summary>Allocates a transient symbol that shares the declaration data of the source symbol.</summary>
    internal Symbol NewSharedDataSymbol(Symbol symbol)
    {
        unchecked
        {
            SymbolCount++;
        }

        var result = new Symbol();
        result.SetFlags(symbol.Flags() | SymbolFlags.Transient);
        result.SetSymbolData(symbol);
        return result;
    }

    /// <summary>Returns whether a single-declaration parameter or member is free of this references.</summary>
    internal static bool IsThisless(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null && declarations.Length == 1)
        {
            Node? declaration = declarations[0];
            if (declaration is not null)
            {
                switch (declaration.Kind)
                {
                    case Kind.Parameter:
                    case Kind.PropertyDeclaration:
                    case Kind.PropertySignature:
                        return IsThislessVariableLikeDeclaration(declaration);
                    case Kind.MethodDeclaration:
                    case Kind.MethodSignature:
                    case Kind.Constructor:
                    case Kind.GetAccessor:
                    case Kind.SetAccessor:
                        return IsThislessFunctionLikeDeclaration(declaration);
                }
            }
        }

        return false;
    }

    /// <summary>Returns whether a variable-like declaration has a this-less annotation or no initializer.</summary>
    internal static bool IsThislessVariableLikeDeclaration(Node node)
    {
        Node? typeNode = NodeAccessors.Type(node);
        if (typeNode is not null)
        {
            return IsThislessType(typeNode);
        }

        return NodeAccessors.Initializer(node) is null;
    }

    /// <summary>Returns whether a type node is free of this references under the upstream syntactic rules.</summary>
    internal static bool IsThislessType(Node node)
    {
        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.SymbolKeyword:
            case Kind.ObjectKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            case Kind.LiteralType:
                return true;
            case Kind.ArrayType:
                return IsThislessType(((ArrayTypeNode)node).ElementType!);
            case Kind.TypeReference:
                return EveryNode(NodeAccessors.TypeArguments(node), static typeArgument => IsThislessType(typeArgument));
            default:
                return false;
        }
    }

    /// <summary>Returns whether a function-like declaration has this-less return, parameters, and type parameters.</summary>
    internal static bool IsThislessFunctionLikeDeclaration(Node node)
    {
        Node? returnType = NodeAccessors.Type(node);
        return (AstTools.IsConstructorDeclaration(node) ||
                (returnType is not null && IsThislessType(returnType))) &&
            EveryNode(NodeAccessors.Parameters(node), static parameter => IsThislessVariableLikeDeclaration(parameter)) &&
            EveryNode(NodeAccessors.TypeParameters(node), static typeParameter => IsThislessTypeParameter(typeParameter));
    }

    /// <summary>Returns whether a type parameter has no constraint or a this-less constraint.</summary>
    internal static bool IsThislessTypeParameter(Node node)
    {
        Node? constraint = ((TypeParameterDeclaration)node).Constraint;
        return constraint is null || IsThislessType(constraint);
    }

    private static bool EveryNode(Node[]? nodes, Func<Node, bool> predicate)
    {
        if (nodes is null)
        {
            return true;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            if (!predicate(nodes[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns a generic signature with its type parameters erased to any.</summary>
    internal Signature GetErasedSignature(Signature signature)
    {
        Type[]? typeParameters = signature.TypeParameters();
        if (typeParameters is null || typeParameters.Length == 0)
        {
            return signature;
        }

        var key = new CachedSignatureKey(signature, SignatureKeyErased);
        CachedSignatures ??= new Dictionary<CachedSignatureKey, Signature>();
        if (!CachedSignatures.TryGetValue(key, out Signature? erased))
        {
            erased = InstantiateSignatureEx(
                signature,
                NewArrayToSingleTypeMapper(
                    typeParameters,
                    RequireInitializedType(AnyType, nameof(AnyType))),
                eraseTypeParameters: true);
            CachedSignatures[key] = erased;
        }

        return erased;
    }

    /// <summary>Returns a signature instantiated with each type parameter's base constraint or unknown.</summary>
    internal Signature GetBaseSignature(Signature signature)
    {
        Type[]? typeParameters = signature.TypeParameters();
        if (typeParameters is null || typeParameters.Length == 0)
        {
            return signature;
        }

        var key = new CachedSignatureKey(signature, SignatureKeyBase);
        CachedSignatures ??= new Dictionary<CachedSignatureKey, Signature>();
        if (CachedSignatures.TryGetValue(key, out Signature? cached))
        {
            return cached;
        }

        var constraintTargets = new Type[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            constraintTargets[index] = GetConstraintOfTypeParameter(typeParameters[index]) ??
                RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        TypeMapper baseConstraintMapper = NewTypeMapper(typeParameters, constraintTargets);
        var baseConstraints = new Type[typeParameters.Length];
        for (int index = 0; index < typeParameters.Length; index++)
        {
            baseConstraints[index] = InstantiateType(typeParameters[index], baseConstraintMapper) ??
                throw new InvalidOperationException("Base constraint instantiation returned null.");
        }

        for (int pass = 0; pass < typeParameters.Length - 1; pass++)
        {
            baseConstraints = InstantiateTypes(baseConstraints, baseConstraintMapper) ??
                throw new InvalidOperationException("Base constraint mapping returned null.");
        }

        baseConstraints = InstantiateTypes(
            baseConstraints,
            NewArrayToSingleTypeMapper(
                typeParameters,
                RequireInitializedType(AnyType, nameof(AnyType)))) ??
            throw new InvalidOperationException("Base constraint erasure returned null.");

        Signature result = InstantiateSignatureEx(
            signature,
            NewTypeMapper(typeParameters, baseConstraints),
            eraseTypeParameters: true);
        CachedSignatures[key] = result;
        return result;
    }

    private Type CloneTypeParameter(Type typeParameter)
    {
        Type result = NewTypeParameter(typeParameter.SymbolValue);
        result.AsTypeParameter().TargetData = typeParameter;
        return result;
    }

    private static TypeMapper? GetTypeMapper(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Object) != 0)
        {
            return type.AsObjectType()!.Mapper;
        }

        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            return type.AsTypeParameter().Mapper;
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            return type.AsConditionalType().Mapper;
        }

        throw new InvalidOperationException("Unhandled case in Type.Mapper");
    }
}
