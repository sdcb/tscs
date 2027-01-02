// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (getEffectiveTypeArguments, getMinTypeArgumentCount,
// hasTypeParameterDefault, fillMissingTypeArguments, getDefaultTypeArgumentType,
// getDefaultFromTypeParameter, getResolvedTypeParameterDefault,
// getDefaultOrUnknownFromTypeParameter, getConstraintDeclaration,
// getConstraintFromTypeParameter, getTypeParametersForTypeReferenceOrImport,
// getTypeParametersForTypeAndSymbol, and getEffectiveTypeArgumentAtIndex).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports omitted and defaulted generic type-argument
// filling, declaration-backed constraint and default resolution, reference
// parameter lookup, and effective argument selection to TypeScriptCS using the
// shared type factory, mapper, instantiator, and checker diagnostics.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private enum TypeArgumentDefaultState
    {
        Resolving,
        NoConstraint,
        Circular,
        Resolved,
    }

    private readonly Dictionary<Type, TypeArgumentDefaultState> _typeArgumentDefaultStates =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<Type> _typeArgumentConstraintResolutionStack = new();
    private readonly HashSet<Type> _reportedCircularTypeParameterConstraints = new();

    /// <summary>Returns the effective type arguments represented by a type-reference node.</summary>
    internal Type[] GetEffectiveTypeArguments(Node node, Type[]? typeParameters)
    {
        return FillMissingTypeArguments(
            GetTypeArgumentsFromNode(node),
            typeParameters,
            GetMinTypeArgumentCount(typeParameters),
            AstApi.IsInJSFile(node));
    }

    /// <summary>
    /// Ports upstream <c>fillMissingTypeArguments</c>: copies explicit arguments,
    /// seeds omitted slots with the error type to block forward references, then
    /// instantiates declaration defaults or fills unknown/any.
    /// </summary>
    internal Type[] FillMissingTypeArguments(
        Type[]? typeArguments,
        Type[]? typeParameters,
        int minTypeArgumentCount,
        bool isJavaScriptImplicitAny)
    {
        _ = minTypeArgumentCount;
        int numTypeParameters = typeParameters?.Length ?? 0;
        if (numTypeParameters == 0)
        {
            return [];
        }

        int numTypeArguments = typeArguments?.Length ?? 0;
        if (isJavaScriptImplicitAny || numTypeArguments < numTypeParameters)
        {
            var result = new Type[numTypeParameters];
            if (typeArguments is not null && numTypeArguments > 0)
            {
                Array.Copy(typeArguments, result, Math.Min(numTypeArguments, numTypeParameters));
            }

            // Map invalid forward references in default types to the error type.
            for (int index = numTypeArguments; index < numTypeParameters; index++)
            {
                result[index] = RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Type baseDefaultType = GetDefaultTypeArgumentType(isJavaScriptImplicitAny);
            for (int index = numTypeArguments; index < numTypeParameters; index++)
            {
                Type? defaultType = GetDefaultFromTypeParameterForTypeArguments(typeParameters![index]);
                if (isJavaScriptImplicitAny &&
                    defaultType is not null &&
                    IsUnknownOrEmptyObjectDefault(defaultType))
                {
                    defaultType = RequireInitializedType(AnyType, nameof(AnyType));
                }

                if (defaultType is not null)
                {
                    TypeMapper mapper = NewTypeMapper(typeParameters, result);
                    result[index] = InstantiateType(defaultType, mapper)
                        ?? throw new InvalidOperationException(
                            "Type-parameter default instantiation returned null.");
                }
                else
                {
                    result[index] = baseDefaultType;
                }
            }

            return result;
        }

        return typeArguments ?? [];
    }

    /// <summary>
    /// Resolves a declaration-backed type-parameter default, preserving the
    /// upstream recursion markers and instantiated-target default propagation.
    /// </summary>
    internal Type? ResolveTypeParameterDefaultForTypeArguments(Type type)
    {
        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.ResolvedDefaultType is not null)
        {
            if (IsCircularTypeParameterDefaultMarker(typeParameter.ResolvedDefaultType))
            {
                _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Circular;
                return null;
            }

            _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Resolved;
            return typeParameter.ResolvedDefaultType;
        }

        if (_typeArgumentDefaultStates.TryGetValue(type, out TypeArgumentDefaultState existingState))
        {
            if (existingState == TypeArgumentDefaultState.Resolving)
            {
                // A recursive resolution marks the default as circular.
                _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Circular;
                return null;
            }

            return existingState == TypeArgumentDefaultState.Resolved
                ? typeParameter.ResolvedDefaultType
                : null;
        }

        _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Resolving;
        if (typeParameter.TargetData is not null)
        {
            Type? targetDefault = ResolveTypeParameterDefaultForTypeArguments(typeParameter.TargetData);
            if (targetDefault is not null)
            {
                Type instantiatedDefault = InstantiateType(targetDefault, typeParameter.Mapper) ?? targetDefault;
                typeParameter.ResolvedDefaultType = instantiatedDefault;
                _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Resolved;
                return instantiatedDefault;
            }

            _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.NoConstraint;
            return null;
        }

        Type? defaultType = null;
        if (type.SymbolValue is { } symbol)
        {
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (AstApi.IsTypeParameterDeclaration(declarations[index]) &&
                        ((TypeParameterDeclaration)declarations[index]).DefaultType is { } defaultNode)
                    {
                        defaultType = GetTypeFromTypeNode(defaultNode);
                        break;
                    }
                }
            }
        }

        if (_typeArgumentDefaultStates[type] != TypeArgumentDefaultState.Resolving)
        {
            return null;
        }

        if (defaultType is not null)
        {
            typeParameter.ResolvedDefaultType = defaultType;
            _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.Resolved;
            return defaultType;
        }

        _typeArgumentDefaultStates[type] = TypeArgumentDefaultState.NoConstraint;
        return null;
    }

    /// <summary>Returns a resolved default type, or null when absent or circular.</summary>
    internal Type? GetDefaultFromTypeParameterForTypeArguments(Type? type)
    {
        if (type is null || (type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        Type? resolvedDefault = ResolveTypeParameterDefaultForTypeArguments(type);
        if (resolvedDefault is not null)
        {
            // Reuse the shared getter consulted by Checker/Inference after priming
            // the real resolved default into the shared type-parameter cache.
            return GetDefaultFromTypeParameter(type);
        }

        return null;
    }

    /// <summary>Returns a type parameter's default, substituting unknown when absent.</summary>
    internal Type GetDefaultOrUnknownFromTypeParameter(Type type)
    {
        Type? result = GetDefaultFromTypeParameterForTypeArguments(type);
        return result ?? RequireInitializedType(UnknownType, nameof(UnknownType));
    }

    /// <summary>
    /// Ports declaration-backed type-parameter constraint resolution and reuses
    /// the shared constraint/base-constraint routines after populating the field.
    /// </summary>
    internal Type? GetConstraintOfTypeParameterForTypeArguments(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return GetBaseConstraintOfType(type);
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        int resolvingIndex = _typeArgumentConstraintResolutionStack.IndexOf(type);
        if (resolvingIndex >= 0)
        {
            for (int index = resolvingIndex; index < _typeArgumentConstraintResolutionStack.Count; index++)
            {
                ReportCircularTypeParameterConstraint(_typeArgumentConstraintResolutionStack[index]);
            }

            return null;
        }

        _typeArgumentConstraintResolutionStack.Add(type);
        try
        {
            if (typeParameter.Constraint is null)
            {
                if (typeParameter.TargetData is not null)
                {
                    Type? targetConstraint = GetConstraintOfTypeParameterForTypeArguments(typeParameter.TargetData);
                    if (targetConstraint is null)
                    {
                        return null;
                    }

                    typeParameter.Constraint = InstantiateType(targetConstraint, typeParameter.Mapper)
                        ?? throw new InvalidOperationException(
                            "Instantiated type-parameter constraint resolution returned null.");
                }
                else
                {
                    Node? constraintDeclaration = GetTypeArgumentConstraintDeclaration(type);
                    if (constraintDeclaration is not null)
                    {
                        Type constraint = GetTypeFromTypeNode(constraintDeclaration);
                        if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
                        {
                            // Use string|number|symbol for mapped-type key constraints
                            // and unknown otherwise, matching upstream.
                            constraint = constraintDeclaration.Parent?.Parent?.Kind == Kind.MappedType
                                ? GetStringNumberSymbolTypeForTypeArguments()
                                : RequireInitializedType(UnknownType, nameof(UnknownType));
                        }

                        typeParameter.Constraint = constraint;
                    }
                }
            }

            if (typeParameter.Constraint is not null)
            {
                PrimeTypeArgumentConstraintDependencies(typeParameter.Constraint);
            }

            return GetConstraintOfTypeParameter(type);
        }
        finally
        {
            _typeArgumentConstraintResolutionStack.RemoveAt(_typeArgumentConstraintResolutionStack.Count - 1);
        }
    }

    /// <summary>Returns the effective argument at an index, filling omitted trailing arguments.</summary>
    internal Type GetEffectiveTypeArgumentAtIndex(Node node, Type[] typeParameters, int index)
    {
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not null && index < typeArguments.Length)
        {
            return GetTypeFromTypeNode(typeArguments[index]);
        }

        return GetEffectiveTypeArguments(node, typeParameters)[index];
    }

    /// <summary>Returns type parameters for a resolved type reference or import.</summary>
    internal Type[]? GetTypeParametersForTypeReferenceOrImport(Node node)
    {
        Type type = GetTypeFromTypeNode(node);
        if (IsErrorType(type))
        {
            return null;
        }

        Symbol? symbol = GetResolvedSymbolOrNil(node);
        return symbol is null ? null : GetTypeParametersForTypeAndSymbol(type, symbol);
    }

    /// <summary>Returns alias or reference-target type parameters for a resolved type.</summary>
    internal Type[]? GetTypeParametersForTypeAndSymbol(Type type, Symbol symbol)
    {
        if (IsErrorType(type))
        {
            return null;
        }

        if ((symbol.Flags() & SymbolFlags.TypeAlias) != 0)
        {
            Type[]? typeParameters = TypeAliasLinks.Get(symbol).TypeParameters;
            if (typeParameters is { Length: > 0 })
            {
                return typeParameters;
            }
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0)
        {
            return type.Target()?.AsInterfaceType()?.LocalTypeParameters();
        }

        return null;
    }

    private static Node? GetTypeArgumentConstraintDeclaration(Type type)
    {
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return null;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstApi.IsTypeParameterDeclaration(declarations[index]) &&
                ((TypeParameterDeclaration)declarations[index]).Constraint is { } constraint)
            {
                return constraint;
            }
        }

        return null;
    }

    private void PrimeTypeArgumentConstraintDependencies(Type constraint)
    {
        if ((constraint.Flags() & TypeFlags.TypeParameter) != 0)
        {
            _ = GetConstraintOfTypeParameterForTypeArguments(constraint);
            return;
        }

        if ((constraint.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = constraint.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                PrimeTypeArgumentConstraintDependencies(types[index]);
            }
        }
    }

    private void ReportCircularTypeParameterConstraint(Type type)
    {
        if (!_reportedCircularTypeParameterConstraints.Add(type))
        {
            return;
        }

        Node? errorNode = GetTypeArgumentConstraintDeclaration(type);
        if (errorNode is not null)
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.TypeParameter0HasACircularConstraint,
                TypeToString(type));
        }
    }

    private Type GetStringNumberSymbolTypeForTypeArguments()
    {
        return StringNumberSymbolType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
        ]);
    }

    private bool IsUnknownOrEmptyObjectDefault(Type defaultType)
    {
        if (ReferenceEquals(defaultType, RequireInitializedType(UnknownType, nameof(UnknownType))))
        {
            return true;
        }

        if (EmptyObjectType is null)
        {
            return false;
        }

        if (ReferenceEquals(defaultType, EmptyObjectType))
        {
            return true;
        }

        if ((defaultType.Flags() & TypeFlags.Object) == 0 ||
            (defaultType.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return false;
        }

        return (GetPropertiesOfObjectType(defaultType)?.Length ?? 0) == 0 &&
            (GetSignaturesOfType(defaultType, SignatureKind.Call)?.Length ?? 0) == 0 &&
            (GetSignaturesOfType(defaultType, SignatureKind.Construct)?.Length ?? 0) == 0 &&
            (GetIndexInfosOfType(defaultType)?.Length ?? 0) == 0;
    }

    private static bool IsCircularTypeParameterDefaultMarker(Type type) =>
        type.Kind() == TypeKind.Intrinsic &&
        (type.Flags() & TypeFlags.Never) != 0 &&
        type.AsIntrinsicType().IntrinsicName() == "circular";
}
