// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (newAnonymousType, getRegularTypeOfObjectLiteral, transformTypeOfMembers,
// getObjectLiteralIndexInfo, effective property-name helpers) and utilities.go
// (getPropertyNameFromType, isTypeUsableAsPropertyName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported anonymous object allocation, fresh-to-regular
// object-literal cloning/caching, member-type transformation, and object-literal
// index-info construction over the existing checker type models.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using AstApi = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Creates an anonymous object type and resolves its members immediately.</summary>
    internal Type NewAnonymousType(
        Symbol? symbol,
        SymbolTable? members,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
        SetStructuredTypeMembers(type, members, callSignatures, constructSignatures, indexInfos);
        return type;
    }

    /// <summary>
    /// Initializes the shared empty object and pattern map before checking a literal.
    /// The upstream checker allocates the empty object during checker initialization;
    /// standalone TypeScriptCS callers initialize it lazily at the same allocation boundary.
    /// </summary>
    internal void InitializeObjectLiteralTypes()
    {
        PatternForType ??= new Dictionary<Type, Node>(ReferenceEqualityComparer.Instance);
        if (StringNumberSymbolType is null)
        {
            StringNumberSymbolType = GetUnionType(
            [
                RequireInitializedType(StringType, nameof(StringType)),
                RequireInitializedType(NumberType, nameof(NumberType)),
                RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
            ]);
        }

        if (EmptyObjectType is null)
        {
            EmptyObjectType = NewAnonymousType(null, null, null, null, null);
        }
    }

    /// <summary>Maps fresh object-literal types and their nested property types to regular types.</summary>
    internal Type GetRegularTypeOfObjectLiteralCore(Type type)
    {
        if (!IsObjectLiteralType(type) ||
            (type.ObjectFlags() & ObjectFlags.FreshLiteral) == 0)
        {
            return type;
        }

        var key = new CachedTypeKey(CachedTypeKind.RegularObjectLiteral, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        StructuredType resolved = ResolveStructuredTypeMembers(type);
        SymbolTable? members = TransformTypeOfMembers(type, GetRegularTypeOfObjectLiteralCore);
        Type regular = NewAnonymousType(
            type.SymbolValue,
            members,
            resolved.CallSignatures(),
            resolved.ConstructSignatures(),
            resolved.GetIndexInfos());
        regular.FlagsValue = resolved.Flags();
        regular.ObjectFlagsValue |= resolved.ObjectFlags() & ~ObjectFlags.FreshLiteral;
        CachedTypes[key] = regular;
        return regular;
    }

    /// <summary>Transforms each object member's type while preserving unchanged symbol identity.</summary>
    internal SymbolTable? TransformTypeOfMembers(Type type, Func<Type, Type> transform)
    {
        Symbol[]? properties = GetPropertiesOfObjectType(type);
        if (properties is null || properties.Length == 0)
        {
            return null;
        }

        SymbolTable members = SymbolTable.NewSymbolTableWithCapacity(properties.Length);
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            Type original = GetTypeOfSymbol(property);
            Type updated = transform(original);
            if (!ReferenceEquals(updated, original))
            {
                property = CreateSymbolWithType(property, updated);
            }

            members.Set(property.Name(), property);
        }

        return members;
    }

    /// <summary>Returns whether the supplied type is an object-literal type.</summary>
    internal static bool IsObjectLiteralType(Type type) =>
        (type.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0;

    /// <summary>Builds the string, number, or symbol index signature for a literal segment.</summary>
    internal IndexInfo GetObjectLiteralIndexInfo(bool isReadonly, Symbol[] properties, Type keyType)
    {
        var propTypes = new List<Type>();
        var components = new List<Node>();
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol prop = properties[index];
            if ((ReferenceEquals(keyType, StringType) && !IsSymbolWithSymbolName(prop)) ||
                (ReferenceEquals(keyType, NumberType) && IsSymbolWithNumericName(prop)) ||
                (ReferenceEquals(keyType, ESSymbolType) && IsSymbolWithSymbolName(prop)))
            {
                propTypes.Add(GetTypeOfSymbol(prop));
                if (IsSymbolWithComputedName(prop))
                {
                    Node[]? declarations = prop.Declarations();
                    if (declarations is null || declarations.Length == 0)
                    {
                        throw new InvalidOperationException(
                            "Computed object-literal property has no declaration.");
                    }

                    components.Add(declarations[0]);
                }
            }
        }

        Type unionType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        if (propTypes.Count != 0)
        {
            unionType = GetSubtypeReducedUnionForObjectLiteral(propTypes.ToArray());
        }

        return NewIndexInfo(
            keyType,
            unionType,
            isReadonly,
            declaration: null,
            components: components.Count == 0 ? null : components.ToArray());
    }

    private bool IsSymbolWithSymbolName(Symbol symbol)
    {
        if (IsLateBoundName(symbol.Name()))
        {
            return true;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        Node? name = NodeAccessors.Name(declarations[0]);
        return name is { Kind: Kind.ComputedPropertyName } &&
               IsTypeAssignableToKind(CheckComputedPropertyName(name), TypeFlags.ESSymbol);
    }

    private bool IsSymbolWithNumericName(Symbol symbol)
    {
        if (JsNumber.IsNumericLiteralName(symbol.Name()))
        {
            return true;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        Node? name = NodeAccessors.Name(declarations[0]);
        return name is not null && IsNumericName(name);
    }

    private static bool IsSymbolWithComputedName(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length == 0)
        {
            return false;
        }

        Node? name = NodeAccessors.Name(declarations[0]);
        return name is { Kind: Kind.ComputedPropertyName };
    }

    private bool IsNumericName(Node name)
    {
        switch (name.Kind)
        {
            case Kind.ComputedPropertyName:
                return IsTypeAssignableToKind(
                    CheckComputedPropertyName(name),
                    TypeFlags.NumberLike);
            case Kind.Identifier:
            case Kind.NumericLiteral:
            case Kind.StringLiteral:
                return JsNumber.IsNumericLiteralName(NodeAccessors.Text(name));
            default:
                return false;
        }
    }

    /// <summary>Returns whether a computed-name type can supply a concrete property name.</summary>
    internal static bool IsTypeUsableAsPropertyNameForObjectLiteral(Type type) =>
        (type.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) != 0;

    /// <summary>Gets the symbol name represented by a literal string, number, or unique symbol type.</summary>
    internal static string GetPropertyNameFromType(Type type)
    {
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            return GetStringLiteralValue(type);
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            return GetNumberLiteralValue(type).ToString();
        }

        if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            return type.AsUniqueESSymbolType().Name();
        }

        throw new InvalidOperationException("Unhandled case in getPropertyNameFromType");
    }

    /// <summary>Returns the static name text and whether the supplied property name has one.</summary>
    private (string Name, bool Ok) GetEffectivePropertyNameForPropertyNameNode(Node node)
    {
        string name = AstApi.GetPropertyNameForPropertyNameNode(node);
        if (name != AstApi.InternalSymbolNameMissing)
        {
            return (name, true);
        }

        if (node.Kind == Kind.ComputedPropertyName)
        {
            ComputedNameNodeLinks links = ComputedNameLinks.Get(node);
            if (links.HasName != Tristate.TSUnknown)
            {
                return (links.Name, links.HasName == Tristate.TSTrue);
            }

            Node expression = NodeCasts.AsComputedPropertyName(node).Expression
                ?? throw new InvalidOperationException("Computed property name has no expression.");
            Type expressionType = GetTypeOfExpressionForObjectLiteral(expression);
            (string resolvedName, bool exists) = TryGetNameFromType(expressionType);
            links.Name = resolvedName;
            links.HasName = exists ? Tristate.TSTrue : Tristate.TSFalse;
            return (resolvedName, exists);
        }

        return (string.Empty, false);
    }

    private static (string Name, bool Ok) TryGetNameFromType(Type type)
    {
        if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            return (type.AsUniqueESSymbolType().Name(), true);
        }

        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            return (GetStringLiteralValue(type), true);
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            return (GetNumberLiteralValue(type).ToString(), true);
        }

        return (string.Empty, false);
    }

    /// <summary>
    /// Applies the upstream <c>UnionReductionSubtype</c> step to the literal-reduced union
    /// over the supported primitive and structured relation domain. The shared union
    /// builder currently stops before subtype reduction when it is asked for subtype mode.
    /// </summary>
    internal Type GetSubtypeReducedUnionForObjectLiteral(Type[] types)
    {
        Type union = GetUnionType(types);
        if ((union.Flags() & TypeFlags.Union) == 0)
        {
            return union;
        }

        var remaining = new List<Type>(union.Types() ?? []);
        if (remaining.Count < 2)
        {
            return union;
        }

        bool hasObjectTypes = (union.Flags() & TypeFlags.Object) != 0;
        bool hasEmptyObject = hasObjectTypes && remaining.Exists(type =>
            (type.Flags() & TypeFlags.Object) != 0 &&
            !IsGenericMappedType(type) &&
            IsEmptyObjectTypeForRelation(type));

        for (int index = remaining.Count - 1; index >= 0; index--)
        {
            Type source = remaining[index];
            if (!hasEmptyObject &&
                (source.Flags() & TypeFlags.StructuredOrInstantiable) == 0)
            {
                continue;
            }

            if ((source.Flags() & TypeFlags.TypeParameter) != 0 &&
                (GetBaseConstraintOrType(source).Flags() & TypeFlags.Union) != 0)
            {
                throw new NotSupportedException(
                    "Subtype reduction of union-constrained type parameters requires the constraint slice.");
            }

            for (int targetIndex = 0; targetIndex < remaining.Count; targetIndex++)
            {
                Type target = remaining[targetIndex];
                if (ReferenceEquals(source, target))
                {
                    continue;
                }

                if (ReferenceEquals(source, EmptyObjectType) &&
                    target.SymbolValue is not null &&
                    IsEmptyAnonymousObjectTypeForRelation(target))
                {
                    continue;
                }

                if (!IsTypeStrictSubtypeOf(source, target))
                {
                    continue;
                }

                if ((source.ObjectFlags() & ObjectFlags.Class) != 0 &&
                    (target.ObjectFlags() & ObjectFlags.Class) != 0)
                {
                    throw new NotSupportedException(
                        "Subtype reduction of derived class types requires class inheritance checking.");
                }

                remaining.RemoveAt(index);
                break;
            }
        }

        return remaining.Count == 0
            ? RequireInitializedType(ErrorType, nameof(ErrorType))
            : GetUnionType([.. remaining]);
    }

    /// <summary>
    /// Dispatches through the real expression checker and connects direct nested
    /// object literals to this slice because the expression worker dispatch is owned
    /// by Checker/Expressions.
    /// </summary>
    private Type GetTypeOfExpressionForObjectLiteral(Node node)
    {
        if (node.Kind == Kind.ObjectLiteralExpression)
        {
            return CheckObjectLiteral(node, CheckMode.Normal);
        }

        return GetTypeOfExpression(node);
    }
}
