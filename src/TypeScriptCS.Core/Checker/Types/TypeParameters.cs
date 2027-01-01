// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (type-parameter constraints,
// defaults, base constraints, distributed parameters, and actual type variables).
// Apache-2.0 modifications: ported constraint and default paths supported by the
// existing primitive/union/intersection types. AST/mapper-dependent resolution fails explicitly.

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

    /// <summary>Returns the constraint declared or cached on a type parameter.</summary>
    internal Type? GetConstraintFromTypeParameter(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.Constraint is not null)
        {
            return typeParameter.Constraint;
        }

        if (typeParameter.TargetData is not null)
        {
            throw new InvalidOperationException(
                "Instantiated type-parameter constraint resolution requires TypeMapper.");
        }

        Symbol? symbol = type.SymbolValue;
        Node[]? declarations = symbol?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (!AstApi.IsTypeParameterDeclaration(declaration))
                {
                    continue;
                }

                TypeParameterDeclaration typeParameterDeclaration = (TypeParameterDeclaration)declaration;
                if (typeParameterDeclaration.Constraint is not null)
                {
                    throw new InvalidOperationException(
                        "Type-parameter constraint declaration resolution requires symbol and type-node services.");
                }

                if (declaration.Parent?.Kind == Kind.InferType)
                {
                    throw new InvalidOperationException(
                        "Inferred type-parameter constraint resolution requires type-node and mapper services.");
                }
            }
        }

        return null;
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

            StringNumberSymbolType ??= GetUnionType(
            [
                RequireInitializedType(StringType, nameof(StringType)),
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
            ]);
            return StringNumberSymbolType;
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

    private static bool IsGenericTupleType(Type type)
    {
        TupleType? target = type.IsTupleType() ? type.TargetTupleType() : null;
        return target is not null && (target.CombinedFlags & ElementFlags.Variadic) != 0;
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
