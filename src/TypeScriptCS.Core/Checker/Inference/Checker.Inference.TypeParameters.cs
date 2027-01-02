// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (getConstraintDeclaration,
// getConstraintFromTypeParameter, getResolvedTypeParameterDefault,
// fillMissingTypeArguments, pushInferenceContext, popInferenceContext, and
// getInferenceContext).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: primes declaration-backed constraints and defaults
// for inference over real bound type parameters without changing the shared
// Types slice. Unsupported constraint type-node families fail through TypeNodes.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly List<InferenceContextInfo> _inferenceContextInfos = new();
    private readonly HashSet<TypeId> _resolvingInferenceDefaults = new();

    /// <summary>Resolves declaration-backed constraint metadata for a type parameter before inference queries it.</summary>
    internal void PrepareInferenceTypeParameterMetadata(Type? type)
    {
        if (type is null || (type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return;
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        PrepareInferenceTypeParameterConstraint(type, typeParameter);
        _ = GetDefaultFromTypeParameterForInference(type);
    }

    /// <summary>Prepares all type parameters declared by a signature for inference.</summary>
    internal void PrepareInferenceSignatureMetadata(Signature? signature)
    {
        Type[]? typeParameters = signature?.TypeParameters();
        if (typeParameters is null)
        {
            return;
        }

        for (int index = 0; index < typeParameters.Length; index++)
        {
            PrepareInferenceTypeParameterMetadata(typeParameters[index]);
        }
    }

    private void PrepareInferenceTypeParameterConstraint(Type type, TypeParameter typeParameter)
    {
        if (typeParameter.Constraint is not null)
        {
            return;
        }

        if (typeParameter.TargetData is not null)
        {
            Type? targetConstraint = GetConstraintOfTypeParameterForInference(typeParameter.TargetData);
            if (targetConstraint is not null)
            {
                typeParameter.Constraint = typeParameter.Mapper is null
                    ? targetConstraint
                    : InstantiateType(targetConstraint, typeParameter.Mapper) ?? targetConstraint;
            }

            return;
        }

        Node? constraintNode = GetInferenceConstraintDeclaration(type);
        if (constraintNode is null)
        {
            return;
        }

        Type constraint = GetTypeFromTypeNode(constraintNode);
        if ((constraint.Flags() & TypeFlags.Any) != 0 && !ReferenceEquals(constraint, ErrorType))
        {
            constraint = constraintNode.Parent?.Parent?.Kind == Kind.MappedType
                ? RequireInitializedType(StringNumberSymbolType, nameof(StringNumberSymbolType))
                : RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        typeParameter.Constraint = constraint;
    }

    private static Node? GetInferenceConstraintDeclaration(Type type)
    {
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return null;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (AstApi.IsTypeParameterDeclaration(declaration) &&
                ((TypeParameterDeclaration)declaration).Constraint is { } constraint)
            {
                return constraint;
            }
        }

        return null;
    }

    /// <summary>Returns a type parameter's declaration constraint after preparing it for inference.</summary>
    internal Type? GetConstraintOfTypeParameterForInference(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return GetBaseConstraintOfTypeForInference(type);
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.TargetData is not null)
        {
            PrepareInferenceTypeParameterConstraint(type, typeParameter);
            return typeParameter.Constraint;
        }

        PrepareInferenceTypeParameterConstraint(type, typeParameter);
        return GetConstraintOfTypeParameter(type);
    }

    /// <summary>Returns a base constraint while priming constrained type parameters in the queried type.</summary>
    internal Type? GetBaseConstraintOfTypeForInference(Type type)
    {
        PrepareInferenceConstraintTree(type);
        return GetBaseConstraintOfType(type);
    }

    private void PrepareInferenceConstraintTree(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            PrepareInferenceTypeParameterMetadata(type);
            return;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                PrepareInferenceConstraintTree(types[index]);
            }
        }
    }

    /// <summary>Resolves and caches a declaration-backed default type for inference.</summary>
    internal Type? GetDefaultFromTypeParameterForInference(Type? type)
    {
        if (type is null || (type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.ResolvedDefaultType is not null)
        {
            return typeParameter.ResolvedDefaultType;
        }

        if (!_resolvingInferenceDefaults.Add(type.Id()))
        {
            return null;
        }

        try
        {
            if (typeParameter.TargetData is not null)
            {
                Type? targetDefault = GetDefaultFromTypeParameterForInference(typeParameter.TargetData);
                Type? instantiatedDefault = targetDefault is null
                    ? null
                    : typeParameter.Mapper is null
                        ? targetDefault
                        : InstantiateType(targetDefault, typeParameter.Mapper);
                typeParameter.ResolvedDefaultType = instantiatedDefault;
                return instantiatedDefault;
            }

            Node[]? declarations = type.SymbolValue?.Declarations();
            if (declarations is null)
            {
                return null;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (AstApi.IsTypeParameterDeclaration(declaration) &&
                    ((TypeParameterDeclaration)declaration).DefaultType is { } defaultNode)
                {
                    typeParameter.ResolvedDefaultType = GetTypeFromTypeNode(defaultNode);
                    return typeParameter.ResolvedDefaultType;
                }
            }

            return null;
        }
        finally
        {
            _resolvingInferenceDefaults.Remove(type.Id());
        }
    }

    /// <summary>Ports upstream <c>fillMissingTypeArguments</c> for inference and signature instantiation.</summary>
    internal Type[] FillMissingInferenceTypeArguments(
        Type[]? typeArguments,
        Type[]? typeParameters,
        int minTypeArgumentCount,
        bool isJavaScriptImplicitAny)
    {
        _ = minTypeArgumentCount;
        int typeParameterCount = typeParameters?.Length ?? 0;
        if (typeParameterCount == 0)
        {
            return [];
        }

        int typeArgumentCount = typeArguments?.Length ?? 0;
        if (isJavaScriptImplicitAny || typeArgumentCount < typeParameterCount)
        {
            var result = new Type[typeParameterCount];
            if (typeArguments is not null && typeArgumentCount > 0)
            {
                Array.Copy(typeArguments, result, Math.Min(typeArgumentCount, typeParameterCount));
            }

            for (int index = typeArgumentCount; index < typeParameterCount; index++)
            {
                result[index] = RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Type baseDefaultType = GetDefaultTypeArgumentType(isJavaScriptImplicitAny);
            for (int index = typeArgumentCount; index < typeParameterCount; index++)
            {
                Type? defaultType = GetDefaultFromTypeParameterForInference(typeParameters![index]);
                if (isJavaScriptImplicitAny &&
                    defaultType is not null &&
                    (ReferenceEquals(defaultType, UnknownType) ||
                     (EmptyObjectType is not null && ReferenceEquals(defaultType, EmptyObjectType))))
                {
                    defaultType = RequireInitializedType(AnyType, nameof(AnyType));
                }

                result[index] = defaultType is not null
                    ? InstantiateType(defaultType, NewTypeMapper(typeParameters, result)) ?? defaultType
                    : baseDefaultType;
            }

            return result;
        }

        return typeArguments ?? [];
    }

    /// <summary>Pushes a call argument's active inference context.</summary>
    internal void PushInferenceContext(Node node, InferenceContext? context)
    {
        _inferenceContextInfos.Add(new InferenceContextInfo
        {
            Node = node,
            Context = context,
        });
    }

    /// <summary>Removes the most recently pushed inference context.</summary>
    internal void PopInferenceContext()
    {
        if (_inferenceContextInfos.Count == 0)
        {
            throw new InvalidOperationException("No active inference context.");
        }

        _inferenceContextInfos.RemoveAt(_inferenceContextInfos.Count - 1);
    }

    /// <summary>Finds the innermost inference context whose call node contains the supplied node.</summary>
    internal InferenceContext? GetInferenceContext(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        for (int index = _inferenceContextInfos.Count - 1; index >= 0; index--)
        {
            InferenceContextInfo info = _inferenceContextInfos[index];
            if (info.Node is not null && IsInferenceNodeDescendantOf(node, info.Node))
            {
                return info.Context;
            }
        }

        return null;
    }

    private static bool IsInferenceNodeDescendantOf(Node node, Node ancestor)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
