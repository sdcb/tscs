// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (TypeReference construction,
// instantiation cache, cloning, and type-argument access).
// Apache-2.0 modifications: ported eager and deferred reference creation,
// shared CacheHashKey caching, cloning, and deferred type-argument resolution
// with upstream recursion tracking and circularity diagnostics.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Generic target that erases to unknown when given type arguments.</summary>
    internal Type? EmptyGenericType;

    /// <summary>Creates a reference unless arguments were supplied for the empty generic target.</summary>
    internal Type TryCreateTypeReference(Type target, Type[]? typeArguments)
    {
        if (typeArguments is { Length: > 0 } && ReferenceEquals(target, EmptyGenericType))
        {
            return RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        return CreateTypeReference(target, typeArguments);
    }

    /// <summary>Creates or retrieves a type reference with no extra object flags.</summary>
    internal Type CreateTypeReference(Type target, Type[]? typeArguments)
    {
        return CreateTypeReferenceEx(target, typeArguments, ObjectFlags.None);
    }

    /// <summary>Creates or retrieves the cached eager type reference for a target and argument list.</summary>
    internal Type CreateTypeReferenceEx(
        Type target,
        Type[]? typeArguments,
        ObjectFlags objectFlags)
    {
        CacheHashKey id = GetTypeListKey(typeArguments);
        InterfaceType interfaceType = target.AsInterfaceType()
            ?? throw new InvalidCastException("Invalid type cast");
        interfaceType.Instantiations ??= new Dictionary<CacheHashKey, Type>();
        if (interfaceType.Instantiations.TryGetValue(id, out Type? cached))
        {
            return cached;
        }

        Type type = NewObjectType(
            ObjectFlags.Reference |
            objectFlags |
            GetPropagatingFlagsOfTypes(typeArguments ?? [], TypeFlags.None),
            target.SymbolValue);
        TypeReference reference = type.AsTypeReference()!;
        reference.TargetData = target;
        reference.ResolvedTypeArguments = typeArguments;
        interfaceType.Instantiations[id] = type;
        return type;
    }

    /// <summary>Clones a type reference header and links without adding it to the origin cache.</summary>
    internal Type CloneTypeReference(Type source)
    {
        Type type = NewObjectType(ObjectFlags.Reference, source.SymbolValue);
        type.ObjectFlagsValue = source.ObjectFlagsValue & ~ObjectFlags.MembersResolved;
        TypeReference sourceReference = source.AsTypeReference()!;
        TypeReference reference = type.AsTypeReference()!;
        reference.TargetData = sourceReference.TargetData;
        reference.ResolvedTypeArguments = sourceReference.ResolvedTypeArguments;
        return type;
    }

    /// <summary>Returns type arguments, resolving and caching deferred reference arguments on demand.</summary>
    internal Type[]? GetTypeArguments(Type type)
    {
        TypeReference reference = type.AsTypeReference()!;
        if (reference.ResolvedTypeArguments is not null)
        {
            return reference.ResolvedTypeArguments;
        }

        InterfaceType target = reference.TargetData!.AsInterfaceType()
            ?? throw new InvalidCastException("Invalid type cast");
        Type[]? typeParameters = target.TypeParameters();
        int typeParameterCount = typeParameters?.Length ?? 0;
        if (!PushTypeResolution(type, TypeSystemPropertyName.ResolvedTypeArguments))
        {
            var repeated = new Type[typeParameterCount];
            Array.Fill(repeated, RequireInitializedType(ErrorType, nameof(ErrorType)));
            return repeated;
        }

        Type[]? typeArguments = null;
        Node? node = reference.Node;
        try
        {
            if (node is not null)
            {
                switch (node.Kind)
                {
                    case Kind.TypeReference:
                    {
                        Type[]? outerTypeParameters = target.OuterTypeParameters();
                        Type[] localTypeArguments = GetEffectiveTypeArguments(
                            node,
                            target.LocalTypeParameters());
                        if (outerTypeParameters is { Length: > 0 })
                        {
                            typeArguments = new Type[outerTypeParameters.Length + localTypeArguments.Length];
                            Array.Copy(outerTypeParameters, typeArguments, outerTypeParameters.Length);
                            Array.Copy(
                                localTypeArguments,
                                0,
                                typeArguments,
                                outerTypeParameters.Length,
                                localTypeArguments.Length);
                        }
                        else
                        {
                            typeArguments = localTypeArguments;
                        }

                        break;
                    }
                    case Kind.ArrayType:
                    {
                        Node elementType = NodeCasts.AsArrayTypeNode(node).ElementType
                            ?? throw new InvalidOperationException("ArrayTypeNode has no element type.");
                        typeArguments = [GetTypeFromTypeNode(elementType)];
                        break;
                    }
                    case Kind.TupleType:
                        typeArguments = MapTypeNodes(NodeCasts.AsTupleTypeNode(node).Elements?.Nodes);
                        break;
                    default:
                        throw new InvalidOperationException("Unhandled case in getTypeArguments");
                }
            }
        }
        catch
        {
            PopTypeResolutionAfterFailure(type, TypeSystemPropertyName.ResolvedTypeArguments);
            throw;
        }

        if (PopTypeResolution())
        {
            if (reference.ResolvedTypeArguments is null)
            {
                reference.ResolvedTypeArguments = InstantiateTypes(typeArguments, reference.Mapper);
            }
        }
        else
        {
            if (reference.ResolvedTypeArguments is null)
            {
                var repeated = new Type[typeParameterCount];
                Array.Fill(repeated, RequireInitializedType(ErrorType, nameof(ErrorType)));
                reference.ResolvedTypeArguments = repeated;
            }

            Node? errorNode = node ?? CurrentNode;
            Symbol? targetSymbol = reference.TargetData?.SymbolValue;
            if (targetSymbol is not null)
            {
                _ = Error(
                    errorNode,
                    DiagnosticMessages.TypeArgumentsFor0CircularlyReferenceThemselves,
                    SymbolToString(targetSymbol));
            }
            else
            {
                _ = Error(errorNode, DiagnosticMessages.TupleTypeArgumentsCircularlyReferenceThemselves);
            }
        }

        return reference.ResolvedTypeArguments;
    }
}
