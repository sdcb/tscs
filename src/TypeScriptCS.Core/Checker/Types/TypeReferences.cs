// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (TypeReference construction,
// instantiation cache, cloning, and type-argument access).
// Apache-2.0 modifications: ported eager reference creation and caching on the
// shared CacheHashKey; deferred mapper/node resolution fails explicitly.

using System;
using System.Collections.Generic;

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

    /// <summary>Returns eagerly resolved type arguments, or null for an empty eager list.</summary>
    internal Type[]? GetTypeArguments(Type type)
    {
        TypeReference reference = type.AsTypeReference()!;
        if (reference.ResolvedTypeArguments is null)
        {
            if (reference.Node is not null)
            {
                throw new InvalidOperationException(
                    "Deferred type argument resolution requires TypeMapper and type-node resolution.");
            }

            return null;
        }

        return reference.ResolvedTypeArguments;
    }
}
