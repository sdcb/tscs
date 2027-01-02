// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkSpreadPropOverrides, getSpreadType, getIndexInfoWithReadonly,
// isValidSpreadType, isNonGenericObjectType,
// tryMergeUnionOfObjectTypeAndEmptyObject, isSpreadableProperty,
// getSpreadSymbol, isEmptyObjectTypeOrSpreadsIntoEmptyObject, and
// removeMissingOrUndefinedType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported object-literal spread folding, optional-property
// union merging, spread member identity/readonly handling, and spread index info
// over the existing ObjectTypes and relation helpers.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Maps property symbols of object types to their pattern AST node.</summary>
    internal Dictionary<Type, Node>? PatternForType;

    /// <summary>Links for cached effective computed property names.</summary>
    internal NodeLinkStore<ComputedNameNodeLinks> ComputedNameLinks;

    /// <summary>Links for mapped-type synthetic property origins.</summary>
    internal SymbolLinkStore<MappedSymbolLinks> MappedSymbolLinks;

    /// <summary>Links for optional spread property constituent symbols.</summary>
    internal SymbolLinkStore<SpreadLinks> SpreadLinks;

    /// <summary>Reports properties in a preceding literal that a later spread overwrites.</summary>
    internal void CheckSpreadPropOverrides(Type type, SymbolTable props, Node spread)
    {
        Symbol[]? properties = GetPropertiesOfType(type);
        if (properties is null)
        {
            return;
        }

        for (int index = 0; index < properties.Length; index++)
        {
            Symbol right = properties[index];
            if ((right.Flags() & SymbolFlags.Optional) == 0 &&
                (right.CheckFlags() & CheckFlags.Partial) == 0)
            {
                Symbol? left = props.Get(right.Name());
                if (left is not null)
                {
                    Diagnostic diagnostic = Error(
                        left.ValueDeclaration(),
                        DiagnosticMessages.X0IsSpecifiedMoreThanOnceSoThisUsageWillBeOverwritten,
                        left.Name());
                    diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                        spread,
                        DiagnosticMessages.ThisSpreadAlwaysOverwritesThisProperty));
                }
            }
        }
    }

    /// <summary>Left-folds one object type into an object-literal spread type.</summary>
    internal Type GetSpreadType(
        Type left,
        Type right,
        Symbol? symbol,
        ObjectFlags objectFlags,
        bool readOnly)
    {
        if ((left.Flags() & TypeFlags.Any) != 0 || (right.Flags() & TypeFlags.Any) != 0)
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        if ((left.Flags() & TypeFlags.Unknown) != 0 || (right.Flags() & TypeFlags.Unknown) != 0)
        {
            return RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        if ((left.Flags() & TypeFlags.Never) != 0)
        {
            return right;
        }

        if ((right.Flags() & TypeFlags.Never) != 0)
        {
            return left;
        }

        left = TryMergeUnionOfObjectTypeAndEmptyObject(left, readOnly);
        if ((left.Flags() & TypeFlags.Union) != 0)
        {
            if (CheckCrossProductUnion([left, right]))
            {
                return MapType(left, constituent => GetSpreadType(constituent, right, symbol, objectFlags, readOnly))
                    ?? throw new InvalidOperationException("Spread union mapping returned null.");
            }

            return ErrorType!;
        }

        right = TryMergeUnionOfObjectTypeAndEmptyObject(right, readOnly);
        if ((right.Flags() & TypeFlags.Union) != 0)
        {
            if (CheckCrossProductUnion([left, right]))
            {
                return MapType(right, constituent => GetSpreadType(left, constituent, symbol, objectFlags, readOnly))
                    ?? throw new InvalidOperationException("Spread union mapping returned null.");
            }

            return ErrorType!;
        }

        if ((right.Flags() & (TypeFlags.BooleanLike | TypeFlags.NumberLike |
                              TypeFlags.BigIntLike | TypeFlags.StringLike |
                              TypeFlags.EnumLike | TypeFlags.NonPrimitive | TypeFlags.Index)) != 0)
        {
            return left;
        }

        if (IsGenericObjectType(left) || IsGenericObjectType(right))
        {
            if (IsEmptyObjectTypeForObjectLiteral(left))
            {
                return right;
            }

            if ((left.Flags() & TypeFlags.Intersection) != 0)
            {
                Type[] types = left.Types() ?? [];
                if (types.Length == 0)
                {
                    throw new InvalidOperationException("Intersection type has no constituents.");
                }

                Type lastLeft = types[^1];
                if (IsNonGenericObjectType(lastLeft) && IsNonGenericObjectType(right))
                {
                    var newTypes = (Type[])types.Clone();
                    newTypes[^1] = GetSpreadType(lastLeft, right, symbol, objectFlags, readOnly);
                    return GetIntersectionType(newTypes);
                }
            }

            return GetIntersectionType([left, right]);
        }

        SymbolTable members = SymbolTable.NewSymbolTable();
        var skippedPrivateMembers = new HashSet<string>(StringComparer.Ordinal);
        IndexInfo[]? indexInfos = ReferenceEquals(left, EmptyObjectType)
            ? GetIndexInfosOfType(right)
            : GetUnionIndexInfos([left, right]);

        Symbol[]? rightProperties = GetPropertiesOfType(right);
        if (rightProperties is not null)
        {
            for (int index = 0; index < rightProperties.Length; index++)
            {
                Symbol rightProp = rightProperties[index];
                if ((GetDeclarationModifierFlagsFromSymbol(rightProp) &
                     (ModifierFlags.Private | ModifierFlags.Protected)) != 0)
                {
                    skippedPrivateMembers.Add(rightProp.Name());
                }
                else if (IsSpreadableProperty(rightProp))
                {
                    members.Set(rightProp.Name(), GetSpreadSymbol(rightProp, readOnly));
                }
            }
        }

        Symbol[]? leftProperties = GetPropertiesOfType(left);
        if (leftProperties is not null)
        {
            for (int index = 0; index < leftProperties.Length; index++)
            {
                Symbol leftProp = leftProperties[index];
                if (skippedPrivateMembers.Contains(leftProp.Name()) || !IsSpreadableProperty(leftProp))
                {
                    continue;
                }

                Symbol? rightProp = members.Get(leftProp.Name());
                if (rightProp is not null)
                {
                    Type rightType = GetTypeOfSymbolForObjectLiteral(rightProp);
                    if ((rightProp.Flags() & SymbolFlags.Optional) != 0)
                    {
                        Node[]? declarations = ConcatenateNodes(
                            leftProp.Declarations(),
                            rightProp.Declarations());
                        SymbolFlags flags = SymbolFlags.Property | (leftProp.Flags() & SymbolFlags.Optional);
                        Symbol result = NewSymbol(flags, leftProp.Name());
                        ValueSymbolLinks resultLinks = ValueSymbolLinks.Get(result);
                        Type leftType = GetTypeOfSymbolForObjectLiteral(leftProp);
                        Type leftTypeWithoutUndefined = RemoveMissingOrUndefinedTypeForObjectLiteral(leftType);
                        Type rightTypeWithoutUndefined = RemoveMissingOrUndefinedTypeForObjectLiteral(rightType);
                        if (ReferenceEquals(leftTypeWithoutUndefined, rightTypeWithoutUndefined))
                        {
                            resultLinks.ResolvedType = leftType;
                        }
                        else
                        {
                            resultLinks.ResolvedType = GetSubtypeReducedUnionForObjectLiteral(
                                [leftType, rightTypeWithoutUndefined]);
                        }

                        SpreadLinks.Get(result).LeftSpread = leftProp;
                        SpreadLinks.Get(result).RightSpread = rightProp;
                        result.SetDeclarations(declarations);
                        resultLinks.SetNameType(this, ValueSymbolLinks.Get(leftProp).GetNameType());
                        members.Set(leftProp.Name(), result);
                    }
                }
                else
                {
                    members.Set(leftProp.Name(), GetSpreadSymbol(leftProp, readOnly));
                }
            }
        }

        IndexInfo[]? spreadIndexInfos = MapIndexInfos(indexInfos, info => GetIndexInfoWithReadonly(info, readOnly));
        Type spread = NewAnonymousType(symbol, members, null, null, spreadIndexInfos);
        spread.ObjectFlagsValue |= ObjectFlags.ObjectLiteral |
                                   ObjectFlags.ContainsObjectOrArrayLiteral |
                                   ObjectFlags.ContainsSpread |
                                   objectFlags;
        return spread;
    }

    /// <summary>Returns index information with the requested readonly bit, preserving identity when unchanged.</summary>
    internal IndexInfo GetIndexInfoWithReadonly(IndexInfo info, bool readOnly)
    {
        if (info.IsReadonlyData != readOnly)
        {
            return NewIndexInfo(
                info.KeyTypeData!,
                info.ValueTypeData!,
                readOnly,
                info.DeclarationData,
                info.Components);
        }

        return info;
    }

    /// <summary>Returns whether a spread expression's reduced type is valid for object spread.</summary>
    internal bool IsValidSpreadType(Type type)
    {
        Type mapped = MapType(type, GetBaseConstraintOrType)
            ?? throw new InvalidOperationException("Spread validity mapping returned null.");
        Type reduced = MapType(mapped, constituent =>
                (constituent.Flags() & (TypeFlags.Object | TypeFlags.InstantiableNonPrimitive)) != 0
                    ? constituent
                    : RemoveDefinitelyFalsyTypes(constituent))
            ?? throw new InvalidOperationException("Spread truthiness mapping returned null.");
        if ((reduced.Flags() & (TypeFlags.Any | TypeFlags.NonPrimitive |
                                TypeFlags.Object | TypeFlags.InstantiableNonPrimitive)) != 0)
        {
            return true;
        }

        if ((reduced.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] constituents = reduced.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                if (!IsValidSpreadType(constituents[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool IsNonGenericObjectType(Type type) =>
        (type.Flags() & TypeFlags.Object) != 0 && !IsGenericMappedType(type);

    /// <summary>
    /// Merges a union with at most one nonempty object type into an object type with
    /// optional properties, mirroring spread of a possibly-empty union.
    /// </summary>
    internal Type TryMergeUnionOfObjectTypeAndEmptyObject(Type type, bool readOnly)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return type;
        }

        Type[] types = type.Types() ?? [];
        bool allEmpty = true;
        Type? empty = null;
        for (int index = 0; index < types.Length; index++)
        {
            if (!IsEmptyObjectTypeOrSpreadsIntoEmptyObject(types[index]))
            {
                allEmpty = false;
                break;
            }

            if (empty is null && IsEmptyObjectTypeForObjectLiteral(types[index]))
            {
                empty = types[index];
            }
        }

        if (allEmpty)
        {
            return empty ?? RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        Type? firstType = null;
        for (int index = 0; index < types.Length; index++)
        {
            if (!IsEmptyObjectTypeOrSpreadsIntoEmptyObject(types[index]))
            {
                firstType = types[index];
                break;
            }
        }

        if (firstType is null)
        {
            return type;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (!ReferenceEquals(types[index], firstType) &&
                !IsEmptyObjectTypeOrSpreadsIntoEmptyObject(types[index]))
            {
                return type;
            }
        }

        SymbolTable members = SymbolTable.NewSymbolTable();
        Symbol[]? properties = GetPropertiesOfType(firstType);
        if (properties is not null)
        {
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol prop = properties[index];
                if ((GetDeclarationModifierFlagsFromSymbol(prop) &
                     (ModifierFlags.Private | ModifierFlags.Protected)) != 0)
                {
                    continue;
                }

                if (!IsSpreadableProperty(prop))
                {
                    continue;
                }

                bool isSetOnlyAccessor =
                    (prop.Flags() & SymbolFlags.SetAccessor) != 0 &&
                    (prop.Flags() & SymbolFlags.GetAccessor) == 0;
                SymbolFlags flags = SymbolFlags.Property | SymbolFlags.Optional;
                Symbol result = NewSymbolEx(
                    flags,
                    prop.Name(),
                    (prop.CheckFlags() & CheckFlags.Late) |
                    (readOnly ? CheckFlags.Readonly : CheckFlags.None));
                ValueSymbolLinks links = ValueSymbolLinks.Get(result);
                links.ResolvedType = isSetOnlyAccessor
                    ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
                    : AddOptionalityEx(GetTypeOfSymbolForObjectLiteral(prop), isProperty: true, isOptional: true);
                result.SetDeclarations(prop.Declarations());
                links.SetNameType(this, ValueSymbolLinks.Get(prop).GetNameType());
                MappedSymbolLinks.Get(result).SyntheticOrigin = prop;
                members.Set(prop.Name(), result);
            }
        }

        Type spread = NewAnonymousType(
            firstType.SymbolValue,
            members,
            null,
            null,
            GetIndexInfosOfType(firstType));
        spread.ObjectFlagsValue |= ObjectFlags.ObjectLiteral |
                                   ObjectFlags.ContainsObjectOrArrayLiteral;
        return spread;
    }

    /// <summary>Returns whether an object member participates in spread result construction.</summary>
    internal static bool IsSpreadableProperty(Symbol property)
    {
        Node[]? declarations = property.Declarations();
        bool privateElement = false;
        bool classMember = false;
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                privateElement |= IsPrivateIdentifierClassElement(declaration);
                classMember |= declaration.Parent is not null &&
                               AstApi.IsClassLike(declaration.Parent);
            }
        }

        return (!privateElement &&
                (property.Flags() & (SymbolFlags.Method | SymbolFlags.GetAccessor | SymbolFlags.SetAccessor)) == 0) ||
               !classMember;
    }

    private static bool IsPrivateIdentifierClassElement(Node declaration)
    {
        if (declaration.Kind is not (Kind.PropertyDeclaration or Kind.MethodDeclaration or
                                    Kind.GetAccessor or Kind.SetAccessor))
        {
            return false;
        }

        Node? name = NodeAccessors.Name(declaration);
        return name is { Kind: Kind.PrivateIdentifier };
    }

    /// <summary>Clones a spread property when writability or set-only accessor semantics change.</summary>
    internal Symbol GetSpreadSymbol(Symbol property, bool readOnly)
    {
        bool isSetOnlyAccessor =
            (property.Flags() & SymbolFlags.SetAccessor) != 0 &&
            (property.Flags() & SymbolFlags.GetAccessor) == 0;
        if (!isSetOnlyAccessor &&
            readOnly == IsReadonlySymbolForRelation(property))
        {
            return property;
        }

        SymbolFlags flags = SymbolFlags.Property | (property.Flags() & SymbolFlags.Optional);
        Symbol result = NewSymbolEx(
            flags,
            property.Name(),
            (property.CheckFlags() & CheckFlags.Late) |
            (readOnly ? CheckFlags.Readonly : CheckFlags.None));
        ValueSymbolLinks links = ValueSymbolLinks.Get(result);
        links.ResolvedType = isSetOnlyAccessor
            ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
            : GetTypeOfSymbolForObjectLiteral(property);
        result.SetDeclarations(property.Declarations());
        links.SetNameType(this, ValueSymbolLinks.Get(property).GetNameType());
        MappedSymbolLinks.Get(result).SyntheticOrigin = property;
        return result;
    }

    private bool IsEmptyObjectTypeOrSpreadsIntoEmptyObject(Type type) =>
        IsEmptyObjectTypeForObjectLiteral(type) ||
        (type.Flags() & (TypeFlags.Null | TypeFlags.Undefined | TypeFlags.BooleanLike |
                         TypeFlags.NumberLike | TypeFlags.BigIntLike | TypeFlags.StringLike |
                         TypeFlags.EnumLike | TypeFlags.NonPrimitive | TypeFlags.Index)) != 0;

    private bool IsEmptyObjectTypeForObjectLiteral(Type type) =>
        IsEmptyObjectTypeForRelation(type);

    private Type RemoveMissingOrUndefinedTypeForObjectLiteral(Type type)
    {
        if (ExactOptionalPropertyTypes)
        {
            return RemoveType(type, RequireInitializedType(MissingType, nameof(MissingType)));
        }

        return GetTypeWithFacts(type, TypeFacts.NEUndefined);
    }

    private static Node[]? ConcatenateNodes(Node[]? first, Node[]? second)
    {
        if (second is null || second.Length == 0)
        {
            return first;
        }

        if (first is null || first.Length == 0)
        {
            return (Node[])second.Clone();
        }

        var result = new Node[first.Length + second.Length];
        Array.Copy(first, result, first.Length);
        Array.Copy(second, 0, result, first.Length, second.Length);
        return result;
    }

    private static IndexInfo[]? MapIndexInfos(IndexInfo[]? infos, Func<IndexInfo, IndexInfo> mapper)
    {
        if (infos is null)
        {
            return null;
        }

        var mapped = new IndexInfo[infos.Length];
        bool changed = false;
        for (int index = 0; index < infos.Length; index++)
        {
            mapped[index] = mapper(infos[index]);
            changed |= !ReferenceEquals(mapped[index], infos[index]);
        }

        return changed ? mapped : infos;
    }
}
