// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getWidenedTypeWithContext, getWidenedTypeOfObjectLiteral, getWidenedProperty,
// getPropertiesOfContext, getSiblingsOfContext, getUndefinedProperty, and
// WideningContext).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports object-literal widening and its child-property
// context into Checker/ObjectLiterals. The shared widened-type cache is filled
// for unannotated variable initializers from real Program checkers because the
// Symbols-owned dispatcher currently rejects the object-literal branch.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private sealed class ObjectLiteralWideningContext
    {
        internal ObjectLiteralWideningContext(string propertyName, ObjectLiteralWideningContext? parent)
        {
            PropertyName = propertyName;
            Parent = parent;
        }

        internal string PropertyName;
        internal ObjectLiteralWideningContext? Parent;
        internal Type[]? Siblings;
        internal Symbol[]? ResolvedProperties;
        internal Dictionary<Type, Type>? WidenedTypes;
        internal Dictionary<string, ObjectLiteralWideningContext>? ChildContexts;

        internal ObjectLiteralWideningContext GetChildContext(string propertyName)
        {
            ChildContexts ??= new Dictionary<string, ObjectLiteralWideningContext>(StringComparer.Ordinal);
            if (!ChildContexts.TryGetValue(propertyName, out ObjectLiteralWideningContext? result))
            {
                result = new ObjectLiteralWideningContext(propertyName, this);
                ChildContexts[propertyName] = result;
            }

            return result;
        }
    }

    private readonly Dictionary<Symbol, Symbol> _objectLiteralUndefinedProperties =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Pre-populates the shared widened-type cache at the point an unannotated variable
    /// declaration will immediately request it. Standalone object-literal differential
    /// checkers do not perform declaration widening and therefore do not take this path.
    /// </summary>
    private Type PrepareObjectLiteralWideningForVariableInitializer(Node node, Type type)
    {
        if (Program is null || (type.ObjectFlags() & ObjectFlags.RequiresWidening) == 0)
        {
            return type;
        }

        Node current = node;
        while (current.Parent is ParenthesizedExpression parenthesized &&
               ReferenceEquals(parenthesized.Expression, current))
        {
            current = parenthesized;
        }

        if (current.Parent is not VariableDeclaration declaration ||
            NodeAccessors.Type(declaration) is not null ||
            !ReferenceEquals(NodeAccessors.Initializer(declaration), current))
        {
            return type;
        }

        if (_widenedTypes is null || !_widenedTypes.ContainsKey(type.Id()))
        {
            Type widened = GetWidenedTypeForObjectLiteral(type, null);
            (_widenedTypes ??= new Dictionary<TypeId, Type>())[type.Id()] = widened;
        }

        return type;
    }

    /// <summary>Ports the object-literal-capable branches of <c>getWidenedTypeWithContext</c>.</summary>
    private Type GetWidenedTypeForObjectLiteral(Type type, ObjectLiteralWideningContext? context)
    {
        if ((type.ObjectFlags() & ObjectFlags.RequiresWidening) == 0)
        {
            return type;
        }

        if (context is null &&
            _widenedTypes is not null &&
            _widenedTypes.TryGetValue(type.Id(), out Type? cached))
        {
            return cached;
        }

        Type? result;
        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Nullable)) != 0)
        {
            result = RequireInitializedType(AnyType, nameof(AnyType));
        }
        else if ((type.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0)
        {
            result = GetWidenedTypeOfObjectLiteralForObjectLiteral(type, context);
        }
        else if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            ObjectLiteralWideningContext unionContext = context ?? new ObjectLiteralWideningContext(string.Empty, null)
            {
                Siblings = types,
            };
            var widened = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                widened[index] = (constituent.Flags() & TypeFlags.Nullable) != 0
                    ? constituent
                    : GetWidenedTypeForObjectLiteral(constituent, unionContext);
            }

            bool hasEmptyObject = false;
            for (int index = 0; index < widened.Length; index++)
            {
                if (IsEmptyObjectTypeForObjectLiteral(widened[index]))
                {
                    hasEmptyObject = true;
                    break;
                }
            }

            result = GetUnionTypeEx(
                widened,
                hasEmptyObject ? UnionReduction.Subtype : UnionReduction.Literal,
                alias: null,
                origin: null);
        }
        else if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            var widened = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                widened[index] = GetWidenedTypeForObjectLiteral(types[index], null);
            }

            result = GetIntersectionType(widened);
        }
        else if ((type.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.Tuple)) != 0)
        {
            throw new NotSupportedException(
                "Array or tuple widening containing object literals is outside Checker/ObjectLiterals.");
        }
        else
        {
            result = null;
        }

        if (result is not null && context is null)
        {
            (_widenedTypes ??= new Dictionary<TypeId, Type>())[type.Id()] = result;
        }

        return result ?? type;
    }

    /// <summary>Ports upstream <c>getWidenedTypeOfObjectLiteral</c>.</summary>
    private Type GetWidenedTypeOfObjectLiteralForObjectLiteral(
        Type type,
        ObjectLiteralWideningContext? context)
    {
        if (context?.WidenedTypes is not null &&
            context.WidenedTypes.TryGetValue(type, out Type? contextCached))
        {
            return contextCached;
        }

        SymbolTable members = SymbolTable.NewSymbolTable();
        Symbol[] properties = GetPropertiesOfObjectType(type) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = GetWidenedPropertyForObjectLiteral(properties[index], context);
            members.Set(property.Name(), property);
        }

        if (context is not null)
        {
            Symbol[] contextProperties = GetPropertiesOfContextForObjectLiteral(context);
            for (int index = 0; index < contextProperties.Length; index++)
            {
                Symbol property = contextProperties[index];
                if (members.Get(property.Name()) is null)
                {
                    members.Set(property.Name(), GetUndefinedPropertyForObjectLiteral(property));
                }
            }
        }

        IndexInfo[]? indexInfos = MapIndexInfos(
            GetIndexInfosOfType(type),
            info => NewIndexInfo(
                info.KeyTypeData!,
                GetWidenedTypeForObjectLiteral(info.ValueTypeData!, null),
                info.IsReadonlyData,
                info.DeclarationData,
                info.Components));
        Type result = NewAnonymousType(type.SymbolValue, members, null, null, indexInfos);
        result.ObjectFlagsValue |= type.ObjectFlags() &
            (ObjectFlags.JSLiteral | ObjectFlags.NonInferrableType);

        if (context is not null && context.Parent is not null)
        {
            (context.WidenedTypes ??= new Dictionary<Type, Type>(ReferenceEqualityComparer.Instance))[type] = result;
        }

        return result;
    }

    /// <summary>Ports upstream <c>getWidenedProperty</c>.</summary>
    private Symbol GetWidenedPropertyForObjectLiteral(
        Symbol property,
        ObjectLiteralWideningContext? context)
    {
        if ((property.Flags() & SymbolFlags.Property) == 0)
        {
            return property;
        }

        Type original = GetTypeOfSymbolForObjectLiteral(property);
        ObjectLiteralWideningContext? propertyContext =
            context?.GetChildContext(property.Name());
        Type widened = GetWidenedTypeForObjectLiteral(original, propertyContext);
        return ReferenceEquals(widened, original)
            ? property
            : CreateSymbolWithType(property, widened);
    }

    /// <summary>Ports upstream <c>getPropertiesOfContext</c>.</summary>
    private Symbol[] GetPropertiesOfContextForObjectLiteral(ObjectLiteralWideningContext context)
    {
        if (context.ResolvedProperties is not null)
        {
            return context.ResolvedProperties;
        }

        SymbolTable names = SymbolTable.NewSymbolTable();
        Type[] siblings = GetSiblingsOfContextForObjectLiteral(context);
        for (int index = 0; index < siblings.Length; index++)
        {
            Type sibling = siblings[index];
            if (IsObjectLiteralType(sibling) &&
                (sibling.ObjectFlags() & ObjectFlags.ContainsSpread) == 0)
            {
                Symbol[] properties = GetPropertiesOfType(sibling) ?? [];
                for (int propertyIndex = 0; propertyIndex < properties.Length; propertyIndex++)
                {
                    Symbol property = properties[propertyIndex];
                    names.Set(property.Name(), property);
                }
            }
        }

        var result = new List<Symbol>();
        foreach (Symbol? symbol in names.Values())
        {
            if (symbol is not null)
            {
                result.Add(symbol);
            }
        }

        context.ResolvedProperties = result.ToArray();
        return context.ResolvedProperties;
    }

    /// <summary>Ports upstream <c>getSiblingsOfContext</c>.</summary>
    private Type[] GetSiblingsOfContextForObjectLiteral(ObjectLiteralWideningContext context)
    {
        if (context.Siblings is not null)
        {
            return context.Siblings;
        }

        if (context.Parent is null)
        {
            context.Siblings = [];
            return context.Siblings;
        }

        var siblings = new List<Type>();
        Type[] parentSiblings = GetSiblingsOfContextForObjectLiteral(context.Parent);
        for (int index = 0; index < parentSiblings.Length; index++)
        {
            Type parentSibling = parentSiblings[index];
            if (!IsObjectLiteralType(parentSibling))
            {
                continue;
            }

            Symbol? property = GetPropertyOfObjectType(parentSibling, context.PropertyName);
            if (property is null)
            {
                continue;
            }

            Type[] distributed = GetTypeOfSymbolForObjectLiteral(property).Distributed() ?? [];
            siblings.AddRange(distributed);
        }

        context.Siblings = siblings.ToArray();
        return context.Siblings;
    }

    /// <summary>Ports upstream <c>getUndefinedProperty</c>.</summary>
    private Symbol GetUndefinedPropertyForObjectLiteral(Symbol property)
    {
        if (_objectLiteralUndefinedProperties.TryGetValue(property, out Symbol? cached))
        {
            return cached;
        }

        Symbol result = CreateSymbolWithType(
            property,
            RequireInitializedType(UndefinedOrMissingType, nameof(UndefinedOrMissingType)));
        result.SetFlags(result.Flags() | SymbolFlags.Optional);
        _objectLiteralUndefinedProperties[property] = result;
        return result;
    }
}
