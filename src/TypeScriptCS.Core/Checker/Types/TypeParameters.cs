// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (getConstraintDeclaration, getConstraintFromTypeParameter,
// getInferredTypeParameterConstraint, type-parameter constraints, defaults,
// base constraints, distributed parameters, and actual type variables).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported declaration-backed and inferred type-parameter
// constraint resolution using the shared type-node, type-argument, mapper, and
// instantiation services. AST/mapper-dependent base constraints outside this slice
// continue to fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns whether a type is the special this type parameter.</summary>
    internal static bool IsThisTypeParameter(Type type) =>
        (type.Flags() & TypeFlags.TypeParameter) != 0 && type.AsTypeParameter().IsThisTypeData;

    /// <summary>Returns the declared, inferred, or cached constraint on a type parameter.</summary>
    internal Type? GetConstraintFromTypeParameter(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.Constraint is null)
        {
            Type? constraint;
            if (typeParameter.TargetData is not null)
            {
                constraint = InstantiateType(
                    GetConstraintOfTypeParameter(typeParameter.TargetData),
                    typeParameter.Mapper);
            }
            else
            {
                Node? constraintDeclaration = GetConstraintDeclaration(type);
                if (constraintDeclaration is not null)
                {
                    constraint = GetTypeFromTypeNode(constraintDeclaration);
                    if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
                    {
                        // Use string | number | symbol as the base constraint for mapped-type
                        // key constraints and unknown otherwise, matching upstream.
                        constraint = constraintDeclaration.Parent?.Parent?.Kind == Kind.MappedType
                            ? GetStringNumberSymbolTypeForTypeParameterConstraint()
                            : RequireInitializedType(UnknownType, nameof(UnknownType));
                    }
                }
                else
                {
                    constraint = GetInferredTypeParameterConstraint(
                        type,
                        omitTypeReferences: false);
                }
            }

            if (constraint is not null)
            {
                typeParameter.Constraint = constraint;
            }
        }

        return typeParameter.Constraint;
    }

    /// <summary>
    /// Ports upstream <c>getConstraintDeclaration</c>: returns the first
    /// constraint node from a type parameter symbol's declarations.
    /// </summary>
    private static Node? GetConstraintDeclaration(Type type)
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

    /// <summary>
    /// Ports upstream <c>getInferredTypeParameterConstraint</c>: derives a
    /// constraint for an <c>infer</c> type parameter from its immediate containing
    /// type-reference, variadic, template-literal, mapped-key, or mapped-type
    /// conditional context, intersecting constraints from multiple declarations.
    /// </summary>
    internal Type? GetInferredTypeParameterConstraint(Type type, bool omitTypeReferences)
    {
        var inferences = new List<Type>();
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is { Length: > 0 })
        {
            for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
            {
                Node declaration = declarations[declarationIndex];
                Node? inferType = declaration.Parent;
                if (inferType is null || !AstApi.IsInferTypeNode(inferType))
                {
                    continue;
                }

                // When an 'infer T' declaration is immediately contained in a type
                // reference node (such as 'Foo<infer T>'), T's constraint is inferred
                // from the constraint of the corresponding type parameter in 'Foo'.
                // Multiple 'infer T' declarations form an intersection of constraints.
                Node child = inferType;
                Node? parent = child.Parent;
                while (parent is not null && AstApi.IsParenthesizedTypeNode(parent))
                {
                    child = parent;
                    parent = child.Parent;
                }

                if (parent is null)
                {
                    continue;
                }

                if (AstApi.IsTypeReferenceNode(parent) && !omitTypeReferences)
                {
                    Type[]? typeParameters = GetTypeParametersForTypeReferenceOrImport(parent);
                    if (typeParameters is not null)
                    {
                        Node[]? typeArguments = NodeAccessors.TypeArguments(parent);
                        int index = -1;
                        if (typeArguments is not null)
                        {
                            for (int argumentIndex = 0; argumentIndex < typeArguments.Length; argumentIndex++)
                            {
                                if (ReferenceEquals(typeArguments[argumentIndex], child))
                                {
                                    index = argumentIndex;
                                    break;
                                }
                            }
                        }

                        if (index >= 0 && index < typeParameters.Length)
                        {
                            Type? declaredConstraint = GetConstraintOfTypeParameter(typeParameters[index]);
                            if (declaredConstraint is not null)
                            {
                                // Type parameter constraints can reference other type parameters,
                                // so instantiate through the inferred type arguments. Discard a
                                // constraint that instantiates to the inferred parameter itself.
                                var targets = new Func<Type?>?[typeParameters.Length];
                                for (int targetIndex = 0; targetIndex < typeParameters.Length; targetIndex++)
                                {
                                    int capturedIndex = targetIndex;
                                    targets[targetIndex] = () => GetEffectiveTypeArgumentAtIndex(
                                        parent,
                                        typeParameters,
                                        capturedIndex);
                                }

                                TypeMapper mapper = NewDeferredTypeMapper(typeParameters, targets);
                                Type? constraint = InstantiateType(declaredConstraint, mapper);
                                if (constraint is not null && !ReferenceEquals(constraint, type))
                                {
                                    inferences.Add(constraint);
                                }
                            }
                        }
                    }
                }
                else if ((AstApi.IsParameterDeclaration(parent) &&
                          NodeCasts.AsParameterDeclaration(parent).DotDotDotToken is not null) ||
                         AstApi.IsRestTypeNode(parent) ||
                         (AstApi.IsNamedTupleMember(parent) &&
                          NodeCasts.AsNamedTupleMember(parent).DotDotDotToken is not null))
                {
                    inferences.Add(CreateArrayType(
                        RequireInitializedType(UnknownType, nameof(UnknownType))));
                }
                else if (AstApi.IsTemplateLiteralTypeSpan(parent))
                {
                    inferences.Add(RequireInitializedType(StringType, nameof(StringType)));
                }
                else if (AstApi.IsTypeParameterDeclaration(parent) &&
                         parent.Parent is { } mappedTypeDeclaration &&
                         AstApi.IsMappedTypeNode(mappedTypeDeclaration))
                {
                    inferences.Add(GetStringNumberSymbolTypeForTypeParameterConstraint());
                }
                else if (AstApi.IsMappedTypeNode(parent) &&
                         NodeAccessors.Type(parent) is { } mappedTypeNode &&
                         ReferenceEquals(AstApi.SkipParentheses(mappedTypeNode), inferType) &&
                         parent.Parent is { } conditionalNode &&
                         AstApi.IsConditionalTypeNode(conditionalNode) &&
                         ReferenceEquals(
                             NodeCasts.AsConditionalTypeNode(conditionalNode).ExtendsType,
                             parent) &&
                         NodeCasts.AsConditionalTypeNode(conditionalNode).CheckType is { } checkMappedType &&
                         AstApi.IsMappedTypeNode(checkMappedType) &&
                         NodeAccessors.Type(checkMappedType) is { } checkMappedTypeNode)
                {
                    Type nodeType = GetTypeFromTypeNode(checkMappedTypeNode);
                    Node? checkMappedTypeParameter = NodeCasts.AsMappedTypeNode(checkMappedType).TypeParameter;
                    if (checkMappedTypeParameter is null)
                    {
                        throw new InvalidOperationException(
                            "Mapped type has no iteration type parameter.");
                    }

                    TypeParameterDeclaration checkMappedParameterDeclaration =
                        NodeCasts.AsTypeParameterDeclaration(checkMappedTypeParameter);
                    Symbol checkMappedParameterSymbol = GetSymbolOfDeclaration(checkMappedTypeParameter)
                        ?? throw new InvalidOperationException(
                            "Mapped type iteration parameter is not bound to a symbol.");
                    TypeMapper mapper = NewSimpleTypeMapper(
                        GetDeclaredTypeOfTypeParameter(checkMappedParameterSymbol),
                        checkMappedParameterDeclaration.Constraint is { } checkConstraint
                            ? GetTypeFromTypeNode(checkConstraint)
                            : GetStringNumberSymbolTypeForTypeParameterConstraint());
                    Type? instantiatedConstraint = InstantiateType(nodeType, mapper);
                    if (instantiatedConstraint is null)
                    {
                        throw new InvalidOperationException(
                            "Instantiating an inferred constraint returned null.");
                    }

                    inferences.Add(instantiatedConstraint);
                }
            }
        }

        return inferences.Count != 0 ? GetIntersectionType(inferences.ToArray()) : null;
    }

    private Type GetStringNumberSymbolTypeForTypeParameterConstraint()
    {
        return StringNumberSymbolType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
        ]);
    }

    /// <summary>Returns the type-parameter constraint, substituting unknown when absent.</summary>
    internal Type GetConstraintOrUnknownFromTypeParameter(Type type) =>
        GetConstraintFromTypeParameter(type) ?? RequireInitializedType(UnknownType, nameof(UnknownType));

    /// <summary>Returns the constraint for a type parameter, indexed access, conditional, or constrained type.</summary>
    internal Type? GetConstraintOfType(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0)
        {
            return GetConstraintOfTypeParameter(type);
        }

        if ((type.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            throw new InvalidOperationException(
                "Indexed-access constraint resolution requires indexed-access type interning.");
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            throw new InvalidOperationException(
                "Conditional type constraint resolution requires conditional and mapper services.");
        }

        return GetBaseConstraintOfType(type);
    }

    /// <summary>Returns a non-circular base constraint for a type parameter.</summary>
    internal Type? GetConstraintOfTypeParameter(Type typeParameter)
    {
        if ((typeParameter.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        Type? baseConstraint = GetResolvedBaseConstraint(typeParameter, null);
        Type? directConstraint = GetConstraintFromTypeParameter(typeParameter);
        if (baseConstraint is null && directConstraint is not null)
        {
            // In the supported constraint domain, a non-null direct constraint with
            // no resolved base is a circular constraint walk.
            return null;
        }

        return directConstraint;
    }

    /// <summary>Returns the resolved base constraint, or the input type when it cannot constrain further.</summary>
    internal Type GetBaseConstraintOrType(Type type)
    {
        return GetBaseConstraintOfType(type) ?? type;
    }

    /// <summary>Returns a base constraint for instantiable, union, intersection, template, mapping, or index types.</summary>
    internal Type? GetBaseConstraintOfType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.InstantiableNonPrimitive |
                      TypeFlags.UnionOrIntersection |
                      TypeFlags.TemplateLiteral |
                      TypeFlags.StringMapping |
                      TypeFlags.Index)) != 0 || IsGenericTupleType(type))
        {
            return GetResolvedBaseConstraint(type, null);
        }

        return null;
    }

    /// <summary>Computes and caches the base constraint for supported constrained types.</summary>
    internal Type? GetResolvedBaseConstraint(Type type, HashSet<Type>? stack)
    {
        ConstrainedType? constrained = type.AsConstrainedType();
        if (constrained is null)
        {
            return type;
        }

        if (constrained.ResolvedBaseConstraint is not null)
        {
            return constrained.ResolvedBaseConstraint;
        }

        stack ??= new HashSet<Type>();
        if (!stack.Add(type))
        {
            return null;
        }

        try
        {
            Type? constraint = ComputeBaseConstraint(type, stack);
            if (constraint is not null && constrained.ResolvedBaseConstraint is null)
            {
                constrained.ResolvedBaseConstraint = constraint;
            }

            return constraint;
        }
        finally
        {
            stack.Remove(type);
        }
    }

    private Type? ComputeBaseConstraint(Type type, HashSet<Type> stack)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            Type? constraint = GetConstraintFromTypeParameter(type);
            if (type.AsTypeParameter().IsThisTypeData)
            {
                return constraint;
            }

            return GetNextBaseConstraint(constraint, stack);
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var constraints = new List<Type>(types.Length);
            bool different = false;
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                Type? constraint = GetNextBaseConstraint(constituent, stack);
                if (constraint is not null)
                {
                    if (!ReferenceEquals(constraint, constituent))
                    {
                        different = true;
                    }

                    constraints.Add(constraint);
                }
                else
                {
                    different = true;
                }
            }

            if (!different)
            {
                return type;
            }

            if ((flags & TypeFlags.Union) != 0 && constraints.Count == types.Length)
            {
                return GetUnionType(constraints.ToArray());
            }

            if ((flags & TypeFlags.Intersection) != 0 && constraints.Count != 0)
            {
                return GetIntersectionType(constraints.ToArray());
            }

            return null;
        }

        if ((flags & TypeFlags.Index) != 0)
        {
            Type? target = type.AsIndexType().TargetData;
            if (target is not null && (target.ObjectFlags() & ObjectFlags.Mapped) != 0)
            {
                throw new InvalidOperationException(
                    "Index constraints over mapped types require mapped-type key resolution.");
            }

            return GetStringNumberSymbolTypeForTypeParameterConstraint();
        }

        if ((flags & TypeFlags.TemplateLiteral) != 0)
        {
            throw new InvalidOperationException(
                "Template literal base constraints require template literal interning.");
        }

        if ((flags & TypeFlags.StringMapping) != 0)
        {
            throw new InvalidOperationException(
                "String mapping base constraints require string mapping interning.");
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            throw new InvalidOperationException(
                "Indexed-access base constraints require indexed-access resolution.");
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new InvalidOperationException(
                "Conditional type base constraints require conditional resolution.");
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            SubstitutionType substitution = type.AsSubstitutionType();
            Type baseType = RequireInitializedType(substitution.BaseTypeData, nameof(substitution.BaseTypeData));
            Type substitutionConstraint = RequireInitializedType(substitution.Constraint, nameof(substitution.Constraint));
            Type intersection = (substitutionConstraint.Flags() & TypeFlags.Unknown) != 0
                ? baseType
                : GetIntersectionType([substitutionConstraint, baseType]);
            return GetNextBaseConstraint(intersection, stack);
        }

        if (IsGenericTupleType(type))
        {
            throw new InvalidOperationException(
                "Generic tuple base constraints require tuple element instantiation.");
        }

        return type;
    }

    private Type? GetNextBaseConstraint(Type? type, HashSet<Type> stack)
    {
        return type is null ? null : GetResolvedBaseConstraint(type, stack);
    }

    /// <summary>Returns the default type for a type parameter, or null when none is resolved.</summary>
    internal Type? GetDefaultFromTypeParameter(Type? type)
    {
        if (type is null || (type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        return GetResolvedTypeParameterDefault(type);
    }

    /// <summary>Returns or resolves a type parameter's default type for supported states.</summary>
    internal Type? GetResolvedTypeParameterDefault(Type type)
    {
        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.ResolvedDefaultType is not null)
        {
            return typeParameter.ResolvedDefaultType;
        }

        if (typeParameter.TargetData is not null)
        {
            throw new InvalidOperationException(
                "Instantiated type-parameter default resolution requires TypeMapper.");
        }

        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsTypeParameterDeclaration(declarations[index]) &&
                    ((TypeParameterDeclaration)declarations[index]).DefaultType is not null)
                {
                    throw new InvalidOperationException(
                        "Type-parameter default declaration resolution requires symbol and type-node services.");
                }
            }
        }

        return null;
    }

    /// <summary>Returns the default type used for omitted arguments in JS or TS files.</summary>
    internal Type GetDefaultTypeArgumentType(bool isInJavaScriptFile) => isInJavaScriptFile
        ? RequireInitializedType(AnyType, nameof(AnyType))
        : RequireInitializedType(UnknownType, nameof(UnknownType));

    /// <summary>Returns the non-distributed constraint for a distributed type parameter.</summary>
    internal static Type? GetNonDistributedTypeParameter(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) != 0 && type.AsTypeParameter().IsDistributed)
        {
            return type.AsTypeParameter().Constraint;
        }

        return type;
    }

    /// <summary>Resolves substitutions and distributed parameters to the underlying type variable.</summary>
    internal Type? GetActualTypeVariable(Type type)
    {
        if ((type.Flags() & TypeFlags.Substitution) != 0)
        {
            return GetActualTypeVariable(
                RequireInitializedType(type.AsSubstitutionType().BaseTypeData, "SubstitutionType.BaseTypeData"));
        }

        if ((type.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            IndexedAccessType indexed = type.AsIndexedAccessType();
            Type? objectType = GetActualTypeVariable(RequireInitializedType(indexed.ObjectTypeData, nameof(indexed.ObjectTypeData)))!;
            Type? indexType = GetActualTypeVariable(RequireInitializedType(indexed.IndexTypeData, nameof(indexed.IndexTypeData)))!;
            if (!ReferenceEquals(objectType, indexed.ObjectTypeData) ||
                !ReferenceEquals(indexType, indexed.IndexTypeData))
            {
                throw new InvalidOperationException(
                    "Reconstructed indexed-access type variables require indexed-access interning.");
            }
        }

        return GetNonDistributedTypeParameter(type);
    }
}
