// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getTypeArguments, getEffectiveTypeArguments, getSingleBaseForNonAugmentingSubtype).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: resolves deferred generic reference arguments and
// single non-augmenting bases for checker relations using shared type-node,
// mapper, tuple, and class/interface services.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<Type> _relationTypeArgumentResolution =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Returns eager or deferred type arguments used by relation normalization.</summary>
    internal Type[]? GetTypeArgumentsForRelation(Type type)
    {
        TypeReference reference = type.AsTypeReference()!;
        if (reference.ResolvedTypeArguments is not null)
        {
            return reference.ResolvedTypeArguments;
        }

        if (reference.Node is null)
        {
            return null;
        }

        if (!_relationTypeArgumentResolution.Add(type))
        {
            Type errorType = RequireInitializedType(ErrorType, nameof(ErrorType));
            int count = reference.TargetData?.AsInterfaceType()?.TypeParameters()?.Length ?? 0;
            var errors = new Type[count];
            Array.Fill(errors, errorType);
            reference.ResolvedTypeArguments = errors;
            return errors;
        }

        try
        {
            Node node = reference.Node;
            InterfaceType? targetInterface = reference.TargetData?.AsInterfaceType();
            Type[] typeArguments;
            if (node.Kind == Kind.TypeReference)
            {
                Type[] outerTypeParameters = targetInterface?.OuterTypeParameters() ?? [];
                Type[] effectiveTypeArguments = GetEffectiveTypeArguments(
                    node,
                    targetInterface?.LocalTypeParameters() ?? []);
                if (outerTypeParameters.Length == 0)
                {
                    typeArguments = effectiveTypeArguments;
                }
                else
                {
                    typeArguments = new Type[outerTypeParameters.Length + effectiveTypeArguments.Length];
                    Array.Copy(outerTypeParameters, typeArguments, outerTypeParameters.Length);
                    Array.Copy(
                        effectiveTypeArguments,
                        0,
                        typeArguments,
                        outerTypeParameters.Length,
                        effectiveTypeArguments.Length);
                }
            }
            else if (node.Kind == Kind.ArrayType)
            {
                Node elementTypeNode = NodeCasts.AsArrayTypeNode(node).ElementType
                    ?? throw new InvalidOperationException("Array type node has no element type.");
                typeArguments = [GetTypeFromTypeNode(elementTypeNode)];
            }
            else if (node.Kind == Kind.TupleType)
            {
                Node[] elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes ?? [];
                typeArguments = new Type[elements.Length];
                for (int index = 0; index < elements.Length; index++)
                {
                    typeArguments[index] = GetTypeFromTypeNode(elements[index]);
                }
            }
            else
            {
                throw new InvalidOperationException(
                    "Unhandled node kind in getTypeArgumentsForRelation.");
            }

            reference.ResolvedTypeArguments = InstantiateTypes(typeArguments, reference.Mapper);
            return reference.ResolvedTypeArguments;
        }
        finally
        {
            _relationTypeArgumentResolution.Remove(type);
        }
    }

    /// <summary>
    /// Ports upstream <c>getSingleBaseForNonAugmentingSubtype</c> for class and
    /// interface references whose target declares exactly one base and no local members.
    /// </summary>
    internal Type? GetSingleBaseForNonAugmentingSubtypeForRelation(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) == 0 ||
            (type.Target()!.ObjectFlags() & ObjectFlags.ClassOrInterface) == 0)
        {
            return null;
        }

        var key = new CachedTypeKey(CachedTypeKind.EquivalentBaseType, type.Id());
        if ((type.ObjectFlags() & ObjectFlags.IdenticalBaseTypeCalculated) != 0)
        {
            return CachedTypes is not null && CachedTypes.TryGetValue(key, out Type? cached)
                ? cached
                : null;
        }

        type.ObjectFlagsValue |= ObjectFlags.IdenticalBaseTypeCalculated;
        Type target = type.Target()!;
        if ((target.ObjectFlags() & ObjectFlags.Class) != 0)
        {
            Node? baseTypeNode = GetBaseTypeNodeOfClass(target);
            Node? baseExpression = baseTypeNode is null ? null : NodeAccessors.Expression(baseTypeNode);
            if (baseTypeNode is not null &&
                (baseExpression is null ||
                 (!AstApi.IsIdentifier(baseExpression) &&
                  !AstApi.IsPropertyAccessExpression(baseExpression))))
            {
                return null;
            }
        }

        PrepareStructuredTypeForRelation(target);
        Type[] bases = GetBaseTypes(target) ?? [];
        if (bases.Length != 1)
        {
            return null;
        }

        Symbol? symbol = type.SymbolValue ?? target.SymbolValue;
        if (symbol is not null && (GetMembersOfSymbol(symbol)?.Len() ?? 0) != 0)
        {
            return null;
        }

        Type[] typeParameters = target.AsInterfaceType()!.TypeParameters() ?? [];
        Type[] typeArguments = GetTypeArgumentsForRelation(type) ?? [];
        Type instantiatedBase;
        if (typeParameters.Length == 0)
        {
            instantiatedBase = bases[0];
        }
        else
        {
            if (typeArguments.Length < typeParameters.Length)
            {
                throw new InvalidOperationException(
                    "Type reference has fewer arguments than target type parameters.");
            }

            var arguments = new Type[typeParameters.Length];
            Array.Copy(typeArguments, arguments, typeParameters.Length);
            instantiatedBase = InstantiateType(
                bases[0],
                NewTypeMapper(typeParameters, arguments))
                ?? throw new InvalidOperationException("Base type instantiation returned null.");
        }

        if (typeArguments.Length > typeParameters.Length)
        {
            instantiatedBase = GetTypeWithThisArgument(
                instantiatedBase,
                typeArguments[^1],
                needApparentType: false);
        }

        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        CachedTypes[key] = instantiatedBase;
        type.ObjectFlagsValue |= ObjectFlags.IdenticalBaseTypeExists;
        return instantiatedBase;
    }
}
