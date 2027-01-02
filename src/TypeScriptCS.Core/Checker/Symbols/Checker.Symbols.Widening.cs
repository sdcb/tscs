// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getWidenedType, getWidenedTypeWithContext, getWidenedTypeOfObjectLiteral,
// getWidenedProperty, getPropertiesOfContext, getSiblingsOfContext,
// getUndefinedProperty, and isEmptyObjectType) and types.go (WideningContext).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the object-literal widening pipeline to C#.
// Preserves Go branch order, context-cache scope, property and index-info order,
// optional omitted properties, retained object flags, and root/child identity caching.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Carries sibling object-literal types while widening nested properties.</summary>
internal sealed class WideningContext
{
    /// <summary>Parent context, or null for the root union-widening context.</summary>
    internal WideningContext? Parent { get; set; }

    /// <summary>Property name in the parent object type.</summary>
    internal string PropertyName { get; set; } = string.Empty;

    /// <summary>Types whose corresponding properties provide sibling widening candidates.</summary>
    internal Type[]? Siblings { get; set; }

    /// <summary>Properties shared by sibling object literals, resolved once when non-empty.</summary>
    internal Symbol[]? ResolvedProperties { get; set; }

    /// <summary>Child contexts keyed by property name in insertion-independent map order.</summary>
    internal Dictionary<string, WideningContext>? ChildContexts { get; set; }

    /// <summary>Widened object literal types cached only for non-root contexts.</summary>
    internal Dictionary<Type, Type>? WidenedTypes { get; set; }

    /// <summary>Returns the cached child context for a property, creating it on first use.</summary>
    internal WideningContext GetChildContext(string propertyName)
    {
        if (ChildContexts is not null &&
            ChildContexts.TryGetValue(propertyName, out WideningContext? cached))
        {
            return cached;
        }

        var result = new WideningContext
        {
            Parent = this,
            PropertyName = propertyName,
        };
        ChildContexts ??= new Dictionary<string, WideningContext>(StringComparer.Ordinal);
        ChildContexts[propertyName] = result;
        return result;
    }
}

internal partial class Checker
{
    private readonly Dictionary<Symbol, Symbol> _undefinedProperties =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Returns the widened form of a type using the root widening cache.</summary>
    internal Type GetWidenedType(Type type) => GetWidenedTypeWithContext(type, null);

    /// <summary>
    /// Widens types carrying <see cref="ObjectFlags.RequiresWidening"/> and caches only
    /// root results, matching the upstream context-sensitive widening contract.
    /// </summary>
    internal Type GetWidenedTypeWithContext(Type type, WideningContext? context)
    {
        if ((type.ObjectFlags() & ObjectFlags.RequiresWidening) == 0)
        {
            return type;
        }

        var cacheKey = new CachedTypeKey(CachedTypeKind.Widened, type.Id());
        if (context is null &&
            CachedTypes is not null &&
            CachedTypes.TryGetValue(cacheKey, out Type? cached))
        {
            return cached;
        }

        Type? result;
        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Nullable)) != 0)
        {
            result = RequireInitializedType(AnyType, nameof(AnyType));
        }
        else if (IsObjectLiteralType(type))
        {
            result = GetWidenedTypeOfObjectLiteral(type, context);
        }
        else if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] unionTypes = type.Types()!;
            WideningContext unionContext = context ?? new WideningContext { Siblings = unionTypes };
            var widenedTypes = new Type[unionTypes.Length];
            for (int index = 0; index < unionTypes.Length; index++)
            {
                Type constituent = unionTypes[index];
                widenedTypes[index] = (constituent.Flags() & TypeFlags.Nullable) != 0
                    ? constituent
                    : GetWidenedTypeWithContext(constituent, unionContext);
            }

            bool containsEmptyObject = false;
            for (int index = 0; index < widenedTypes.Length; index++)
            {
                if (IsEmptyObjectType(widenedTypes[index]))
                {
                    containsEmptyObject = true;
                    break;
                }
            }

            result = containsEmptyObject
                ? GetSubtypeReducedUnionForWidening(widenedTypes)
                : GetUnionTypeEx(widenedTypes, UnionReduction.Literal, alias: null, origin: null);
        }
        else if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            result = GetIntersectionType(SameMap(type.Types(), GetWidenedType));
        }
        else if (IsArrayOrTupleType(type))
        {
            result = CreateTypeReference(
                type.Target()!,
                SameMap(GetTypeArguments(type), GetWidenedType));
        }
        else
        {
            result = null;
        }

        if (result is not null && context is null)
        {
            CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
            CachedTypes[cacheKey] = result;
        }

        return result ?? type;
    }

    /// <summary>Widens object-literal property and index types while retaining required flags.</summary>
    private Type GetWidenedTypeOfObjectLiteral(Type type, WideningContext? context)
    {
        if (context?.WidenedTypes is not null &&
            context.WidenedTypes.TryGetValue(type, out Type? cached))
        {
            return cached;
        }

        SymbolTable members = SymbolTable.NewSymbolTable();
        foreach (Symbol prop in GetPropertiesOfObjectType(type) ?? [])
        {
            members.Set(prop.Name(), GetWidenedProperty(prop, context));
        }

        if (context is not null)
        {
            foreach (Symbol prop in GetPropertiesOfContext(context))
            {
                if (!members.Lookup(prop.Name()).Ok)
                {
                    members.Set(prop.Name(), GetUndefinedProperty(prop));
                }
            }
        }

        IndexInfo[]? indexInfos = SameMap(GetIndexInfosOfType(type), info =>
            NewIndexInfo(
                info.KeyTypeData!,
                GetWidenedType(info.ValueTypeData!),
                info.IsReadonlyData,
                info.DeclarationData,
                info.Components));
        Type result = NewAnonymousType(type.SymbolValue, members, null, null, indexInfos);
        result.ObjectFlagsValue |=
            type.ObjectFlags() & (ObjectFlags.JSLiteral | ObjectFlags.NonInferrableType);

        if (context is not null && context.Parent is not null)
        {
            context.WidenedTypes ??= new Dictionary<Type, Type>(ReferenceEqualityComparer.Instance);
            context.WidenedTypes[type] = result;
        }

        return result;
    }

    /// <summary>Widens one object-literal property, preserving unchanged symbol identity.</summary>
    private Symbol GetWidenedProperty(Symbol prop, WideningContext? context)
    {
        if ((prop.Flags() & SymbolFlags.Property) == 0)
        {
            return prop;
        }

        // Object-literal accessor symbols are resolved by the object-literal
        // accessor path until Checker/Symbols owns getTypeOfAccessors natively.
        Type original = GetTypeOfSymbolForObjectLiteral(prop);
        WideningContext? propContext = context?.GetChildContext(prop.Name());
        Type widened = GetWidenedTypeWithContext(original, propContext);
        return ReferenceEquals(widened, original) ? prop : CreateSymbolWithType(prop, widened);
    }

    /// <summary>Returns properties occurring in sibling object literals without spreads.</summary>
    private Symbol[] GetPropertiesOfContext(WideningContext context)
    {
        if (context.ResolvedProperties is null)
        {
            SymbolTable names = SymbolTable.NewSymbolTable();
            foreach (Type type in GetSiblingsOfContext(context))
            {
                if (!IsObjectLiteralType(type) ||
                    (type.ObjectFlags() & ObjectFlags.ContainsSpread) != 0)
                {
                    continue;
                }

                foreach (Symbol prop in GetPropertiesOfType(type) ?? [])
                {
                    names.Set(prop.Name(), prop);
                }
            }

            var resolved = new List<Symbol>(names.Len());
            foreach ((string _, Symbol? prop) in names.All())
            {
                if (prop is not null)
                {
                    resolved.Add(prop);
                }
            }

            // A nil Go slice remains nil, so an empty result is recomputed on later lookups.
            if (resolved.Count != 0)
            {
                context.ResolvedProperties = [.. resolved];
            }
        }

        return context.ResolvedProperties ?? [];
    }

    /// <summary>Returns the sibling types supplying a context property or union constituent.</summary>
    private Type[] GetSiblingsOfContext(WideningContext context)
    {
        if (context.Siblings is null)
        {
            var siblings = new List<Type>();
            foreach (Type type in GetSiblingsOfContext(context.Parent!))
            {
                if (!IsObjectLiteralType(type))
                {
                    continue;
                }

                Symbol? prop = GetPropertyOfObjectType(type, context.PropertyName);
                if (prop is not null)
                {
                    Type[]? distributed = GetTypeOfSymbolForObjectLiteral(prop).Distributed();
                    if (distributed is not null)
                    {
                        siblings.AddRange(distributed);
                    }
                }
            }

            context.Siblings = [.. siblings];
        }

        return context.Siblings;
    }

    /// <summary>Returns the cached optional property representing an omitted sibling name.</summary>
    private Symbol GetUndefinedProperty(Symbol prop)
    {
        if (_undefinedProperties.TryGetValue(prop, out Symbol? cached))
        {
            return cached;
        }

        Symbol result = CreateSymbolWithType(
            prop,
            RequireInitializedType(UndefinedOrMissingType, nameof(UndefinedOrMissingType)));
        result.SetFlags(result.Flags() | SymbolFlags.Optional);
        _undefinedProperties[prop] = result;
        return result;
    }

    /// <summary>Returns whether a type has no members and acts as an empty object type.</summary>
    private bool IsEmptyObjectType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return IsResolvedEmptyObjectType(type);
        }

        if ((type.Flags() & TypeFlags.NonPrimitive) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            foreach (Type constituent in type.Types() ?? [])
            {
                if (IsEmptyObjectType(constituent))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            foreach (Type constituent in type.Types() ?? [])
            {
                if (!IsEmptyObjectType(constituent))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Returns whether an object type has no resolved properties, signatures, or index infos.</summary>
    private bool IsResolvedEmptyObjectType(Type type)
    {
        if (IsGenericMappedType(type))
        {
            return false;
        }

        StructuredType resolved = ResolveStructuredTypeMembers(type);
        return !ReferenceEquals(type, AnyFunctionType) &&
               !resolved.HasProperties() &&
               (resolved.GetSignatures()?.Length ?? 0) == 0 &&
               (resolved.GetIndexInfos()?.Length ?? 0) == 0;
    }

    /// <summary>
    /// Applies the upstream subtype-reduction pass used when a widened union contains an
    /// empty object. The existing object-literal helper assumes the empty-object flag was
    /// already rejected; this path mirrors Go's reverse-order removal and empty-object
    /// supertype shortcut while reusing the shared relation predicates.
    /// </summary>
    private Type GetSubtypeReducedUnionForWidening(Type[] types)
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

        bool hasEmptyObject = false;
        for (int index = 0; index < remaining.Count; index++)
        {
            Type candidate = remaining[index];
            if ((candidate.Flags() & TypeFlags.Object) != 0 &&
                IsResolvedEmptyObjectType(candidate))
            {
                hasEmptyObject = true;
                break;
            }
        }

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

    /// <summary>Maps an array only after the first changed element, preserving identity otherwise.</summary>
    private static T[]? SameMap<T>(T[]? source, Func<T, T> map)
        where T : class
    {
        if (source is null)
        {
            return null;
        }

        for (int index = 0; index < source.Length; index++)
        {
            T value = source[index];
            T mapped = map(value);
            if (ReferenceEquals(mapped, value))
            {
                continue;
            }

            var result = new T[source.Length];
            Array.Copy(source, result, index);
            result[index] = mapped;
            for (int next = index + 1; next < source.Length; next++)
            {
                result[next] = map(source[next]);
            }

            return result;
        }

        return source;
    }
}
