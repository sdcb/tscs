// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (property matching, excess-property and
// weak-type helpers) and internal/checker/checker.go (structured member access,
// symbol modifier/readonly helpers, and unmatched property discovery).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported basic anonymous-object and tuple member resolution
// and property helpers for TypeScriptCS. Unported signature, index-signature, class,
// interface, mapped, and generic-reference branches fail explicitly.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns whether the type carries the object-literal flag.</summary>
    internal static bool IsObjectLiteralTypeForRelation(Type type) =>
        (type.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0;

    /// <summary>Resolves members for supported anonymous objects and tuple references.</summary>
    internal StructuredType ResolveStructuredTypeMembersForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            throw UnsupportedStructured(type, "structured member resolution on a non-object type");
        }

        StructuredType data = type.AsStructuredType()!;
        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            return data;
        }

        if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0)
        {
            ResolveAnonymousTypeMembersForRelation(type, data);
            return data;
        }

        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 && IsTupleType(type))
        {
            ResolveTupleReferenceMembersForRelation(type, data);
            return data;
        }

        throw UnsupportedStructured(type, "anonymous-object or tuple member resolution");
    }

    private void ResolveAnonymousTypeMembersForRelation(Type type, StructuredType data)
    {
        SymbolTable? members = data.Members;
        Symbol? symbol = type.SymbolValue;
        if (members is null && symbol is not null && (symbol.Flags() & SymbolFlags.TypeLiteral) != 0)
        {
            members = symbol.Members();
        }

        if (members is null)
        {
            throw UnsupportedStructured(type, "anonymous object without a type-literal member table");
        }

        if (members.Get(AstTools.InternalSymbolNameCall) is not null ||
            members.Get(AstTools.InternalSymbolNameNew) is not null ||
            members.Get(AstTools.InternalSymbolNameIndex) is not null)
        {
            throw UnsupportedStructured(type, "anonymous object call, construct, or index signature resolution");
        }

        data.Members = members;
        data.PropertiesData = GetNamedPropertiesForRelation(members);
        type.ObjectFlagsValue |= ObjectFlags.MembersResolved;
    }

    private void ResolveTupleReferenceMembersForRelation(Type type, StructuredType data)
    {
        Type targetType = type.Target()!;
        InterfaceType target = targetType.AsInterfaceType()!;
        SymbolTable declaredMembers = target.DeclaredMembers ?? SymbolTable.NewSymbolTable();
        Type[]? typeArguments = GetTypeArguments(type);
        SymbolTable members = SymbolTable.NewSymbolTable();

        foreach ((string key, Symbol? symbol) in declaredMembers.All())
        {
            if (symbol is null)
            {
                continue;
            }

            Type? resolvedType = null;
            if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int elementIndex) &&
                typeArguments is not null &&
                elementIndex >= 0 &&
                elementIndex < typeArguments.Length)
            {
                resolvedType = typeArguments[elementIndex];
            }
            else
            {
                resolvedType = ValueSymbolLinks.TryGet(symbol)?.ResolvedType;
            }

            if (resolvedType is null)
            {
                throw UnsupportedStructured(type, "tuple member type instantiation for '" + key + "'");
            }

            Symbol instantiated = NewSymbolEx(symbol.Flags(), symbol.Name(), symbol.CheckFlags());
            ValueSymbolLinks.Get(instantiated).ResolvedType = resolvedType;
            members.Set(key, instantiated);
        }

        data.Members = members;
        data.PropertiesData = GetNamedPropertiesForRelation(members);
        type.ObjectFlagsValue |= ObjectFlags.MembersResolved;
    }

    private static bool IsReservedMemberNameForRelation(string name) =>
        name.Length >= 2 &&
        name[0] == AstTools.InternalSymbolNamePrefix[0] &&
        name[1] != '@' &&
        name[1] != '#';

    /// <summary>Filters value members, then sorts them with the upstream symbol comparator.</summary>
    private Symbol[] GetNamedPropertiesForRelation(SymbolTable? members)
    {
        if (members is null || members.Len() == 0)
        {
            return [];
        }

        var result = new List<Symbol>(members.Len());
        foreach ((string key, Symbol? symbol) in members.All())
        {
            if (symbol is not null &&
                !IsReservedMemberNameForRelation(key) &&
                (symbol.Flags() & SymbolFlags.Value) != 0)
            {
                result.Add(symbol);
            }
        }

        result.Sort(CompareSymbols);
        return [.. result];
    }

    /// <summary>Returns the sorted properties of a supported object or primitive empty list.</summary>
    internal Symbol[] GetPropertiesOfTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return ResolveStructuredTypeMembersForRelation(type).PropertiesData ?? [];
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            throw UnsupportedStructured(type, "union/intersection member resolution");
        }

        return [];
    }

    /// <summary>Returns object properties without apparent-type or union fallback.</summary>
    internal Symbol[] GetPropertiesOfObjectTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return ResolveStructuredTypeMembersForRelation(type).PropertiesData ?? [];
        }

        return [];
    }

    /// <summary>Returns layout properties; supported objects expose their resolved properties.</summary>
    internal Symbol[] GetLayoutPropertiesOfTypeForRelation(Type type) =>
        GetPropertiesOfTypeForRelation(type);

    /// <summary>Looks up a property on a resolved object or tuple type.</summary>
    internal Symbol? GetPropertyOfObjectTypeForRelation(Type type, string name)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return null;
        }

        StructuredType data = ResolveStructuredTypeMembersForRelation(type);
        Symbol? symbol = data.Members?.Get(name);
        if (symbol is not null)
        {
            return symbol;
        }

        Symbol[] properties = data.PropertiesData ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            if (properties[index].Name() == name)
            {
                return properties[index];
            }
        }

        return null;
    }

    /// <summary>Looks up a property on a supported type; unions and index signatures fail explicitly.</summary>
    internal Symbol? GetPropertyOfTypeForRelation(Type type, string name)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            StructuredType data = ResolveStructuredTypeMembersForRelation(type);
            if (data.GetIndexInfos() is { Length: > 0 })
            {
                throw UnsupportedStructured(type, "property lookup through an index signature");
            }

            return GetPropertyOfObjectTypeForRelation(type, name);
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            throw UnsupportedStructured(type, "union/intersection property lookup");
        }

        return null;
    }

    /// <summary>Returns the type of a property on a supported object, or null when absent.</summary>
    internal Type? GetTypeOfPropertyOfTypeForRelation(Type type, string name)
    {
        Symbol? property = GetPropertyOfTypeForRelation(type, name);
        return property is null ? null : GetTypeOfSymbol(property);
    }

    /// <summary>Returns call or construct signatures for a supported object.</summary>
    internal Signature[] GetSignaturesOfTypeForRelation(Type type, SignatureKind kind)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            StructuredType data = ResolveStructuredTypeMembersForRelation(type);
            Signature[]? signatures = kind == SignatureKind.Call
                ? data.CallSignatures()
                : data.ConstructSignatures();
            return signatures ?? [];
        }

        if ((type.Flags() & TypeFlags.StructuredOrInstantiable) != 0)
        {
            throw UnsupportedStructured(type, "signature lookup on a union/intersection/instantiable type");
        }

        return [];
    }

    /// <summary>Returns index signatures for a supported object.</summary>
    internal IndexInfo[] GetIndexInfosOfTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return ResolveStructuredTypeMembersForRelation(type).GetIndexInfos() ?? [];
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            throw UnsupportedStructured(type, "index-signature lookup on a union/intersection type");
        }

        return [];
    }

    /// <summary>Returns whether the supported object has call or construct signatures.</summary>
    internal bool TypeHasCallOrConstructSignaturesForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return false;
        }

        Signature[]? signatures = ResolveStructuredTypeMembersForRelation(type).GetSignatures();
        return signatures is { Length: > 0 };
    }

    /// <summary>Returns whether a supported object has no properties, signatures, or index infos.</summary>
    internal bool IsEmptyObjectTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return IsEmptyResolvedTypeForRelation(ResolveStructuredTypeMembersForRelation(type));
        }

        if ((type.Flags() & TypeFlags.NonPrimitive) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsEmptyObjectTypeForRelation(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsEmptyObjectTypeForRelation(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool IsEmptyResolvedTypeForRelation(StructuredType data) =>
        (data.PropertiesData?.Length ?? 0) == 0 &&
        (data.GetSignatures()?.Length ?? 0) == 0 &&
        (data.GetIndexInfos()?.Length ?? 0) == 0;

    /// <summary>Returns whether an anonymous object is resolved empty or has an empty type literal.</summary>
    internal bool IsEmptyAnonymousObjectTypeForRelation(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            return IsEmptyResolvedTypeForRelation(type.AsStructuredType()!);
        }

        Symbol? symbol = type.SymbolValue;
        return symbol is not null &&
               (symbol.Flags() & SymbolFlags.TypeLiteral) != 0 &&
               symbol.Members().Len() == 0;
    }

    /// <summary>Returns whether an array reference has an empty-array-literal element type.</summary>
    internal bool IsEmptyArrayLiteralTypeForRelation(Type type)
    {
        Type? elementType = GetElementTypeOfArrayType(type);
        if (elementType is null)
        {
            return false;
        }

        return StrictNullChecks
            ? ReferenceEquals(elementType, ImplicitNeverType)
            : ReferenceEquals(elementType, UndefinedWideningType);
    }

    /// <summary>Ports weak-type detection for supported objects and intersections.</summary>
    internal bool IsWeakTypeForRelation(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Object) != 0)
        {
            StructuredType data = ResolveStructuredTypeMembersForRelation(type);
            Symbol[] properties = data.PropertiesData ?? [];
            if ((data.GetSignatures()?.Length ?? 0) != 0 ||
                (data.GetIndexInfos()?.Length ?? 0) != 0 ||
                properties.Length == 0)
            {
                return false;
            }

            for (int index = 0; index < properties.Length; index++)
            {
                if ((properties[index].Flags() & SymbolFlags.Optional) == 0)
                {
                    return false;
                }
            }

            return true;
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            throw UnsupportedStructured(type, "weak-type analysis for substitution");
        }

        if ((flags & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsWeakTypeForRelation(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Returns whether source and target share at least one property name.</summary>
    internal bool HasCommonPropertiesForRelation(Type source, Type target)
    {
        Symbol[] sourceProperties = GetPropertiesOfTypeForRelation(source);
        for (int index = 0; index < sourceProperties.Length; index++)
        {
            if (GetPropertyOfObjectTypeForRelation(target, sourceProperties[index].Name()) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns the first target property missing from source under upstream matching rules.</summary>
    internal Symbol? GetUnmatchedPropertyForRelation(
        Type source,
        Type target,
        bool requireOptionalProperties,
        bool matchDiscriminantProperties)
    {
        Symbol[] targetProperties = GetLayoutPropertiesOfTypeForRelation(target);
        for (int index = 0; index < targetProperties.Length; index++)
        {
            Symbol targetProp = targetProperties[index];
            if (IsStaticPrivateIdentifierProperty(targetProp))
            {
                continue;
            }

            if (requireOptionalProperties ||
                ((targetProp.Flags() & SymbolFlags.Optional) == 0 &&
                 (targetProp.CheckFlags() & CheckFlags.Partial) == 0))
            {
                Symbol? sourceProp = GetPropertyOfTypeForRelation(source, targetProp.Name());
                if (sourceProp is null || matchDiscriminantProperties)
                {
                    targetProp = GetPropertyOfTypeForRelation(target, targetProp.Name()) ?? targetProp;
                }

                if (sourceProp is null)
                {
                    return targetProp;
                }

                if (matchDiscriminantProperties)
                {
                    Type targetType = GetTypeOfSymbol(targetProp);
                    if ((targetType.Flags() & TypeFlags.Unit) != 0)
                    {
                        Type sourceType = GetTypeOfSymbol(sourceProp);
                        if ((sourceType.Flags() & TypeFlags.Any) == 0 &&
                            !ReferenceEquals(
                                GetRegularTypeOfLiteralType(sourceType),
                                GetRegularTypeOfLiteralType(targetType)))
                        {
                            return targetProp;
                        }
                    }
                }
            }
        }

        return null;
    }

    private static bool IsStaticPrivateIdentifierProperty(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null || (declaration.ModifierFlags() & ModifierFlags.Static) == 0)
        {
            return false;
        }

        Node? name = NodeAccessors.Name(declaration);
        return name is not null && AstTools.IsPrivateIdentifier(name);
    }

    /// <summary>Ports modifier extraction from declarations and synthetic symbol check flags.</summary>
    internal ModifierFlags GetDeclarationModifierFlagsFromSymbol(Symbol symbol) =>
        GetDeclarationModifierFlagsFromSymbolEx(symbol, isWrite: false);

    private ModifierFlags GetDeclarationModifierFlagsFromSymbolEx(Symbol symbol, bool isWrite)
    {
        if ((symbol.CheckFlags() & CheckFlags.Synthetic) != 0)
        {
            ModifierFlags accessModifier = ModifierFlags.None;
            if ((!isWrite && (symbol.CheckFlags() & CheckFlags.ContainsPublic) != 0) ||
                (isWrite && (symbol.CheckFlags() & CheckFlags.ContainsWritePublic) != 0))
            {
                accessModifier = ModifierFlags.Public;
            }
            else if ((!isWrite && (symbol.CheckFlags() & CheckFlags.ContainsProtected) != 0) ||
                     (isWrite && (symbol.CheckFlags() & CheckFlags.ContainsWriteProtected) != 0))
            {
                accessModifier = ModifierFlags.Protected;
            }
            else if ((!isWrite && (symbol.CheckFlags() & CheckFlags.ContainsPrivate) != 0) ||
                     (isWrite && (symbol.CheckFlags() & CheckFlags.ContainsWritePrivate) != 0))
            {
                accessModifier = ModifierFlags.Private;
            }

            if ((symbol.CheckFlags() & CheckFlags.ContainsStatic) != 0)
            {
                return accessModifier | ModifierFlags.Static;
            }

            return accessModifier;
        }

        if (symbol.ValueDeclaration() is not null)
        {
            Node? declaration = null;
            Node[]? declarations = symbol.Declarations();
            if (isWrite && declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (AstTools.IsSetAccessorDeclaration(declarations[index]))
                    {
                        declaration = declarations[index];
                        break;
                    }
                }
            }

            if (declaration is null &&
                (symbol.Flags() & SymbolFlags.GetAccessor) != 0 &&
                declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (AstTools.IsGetAccessorDeclaration(declarations[index]))
                    {
                        declaration = declarations[index];
                        break;
                    }
                }
            }

            declaration ??= symbol.ValueDeclaration();
            ModifierFlags flags = AstTools.GetCombinedModifierFlags(declaration!);
            if (symbol.Parent() is not null &&
                (symbol.Parent()!.Flags() & SymbolFlags.Class) != 0)
            {
                return flags;
            }

            return flags & ~ModifierFlags.AccessibilityModifier;
        }

        if ((symbol.Flags() & SymbolFlags.Prototype) != 0)
        {
            return ModifierFlags.Public | ModifierFlags.Static;
        }

        return ModifierFlags.None;
    }

    /// <summary>Returns whether a property symbol is readonly under upstream rules.</summary>
    internal bool IsReadonlySymbolForRelation(Symbol symbol)
    {
        if ((symbol.CheckFlags() & CheckFlags.Readonly) != 0 ||
            ((symbol.Flags() & SymbolFlags.Property) != 0 &&
             (GetDeclarationModifierFlagsFromSymbol(symbol) & ModifierFlags.Readonly) != 0) ||
            ((symbol.Flags() & SymbolFlags.Variable) != 0 &&
             (GetDeclarationNodeFlagsFromSymbol(symbol) & NodeFlags.Constant) != 0) ||
            ((symbol.Flags() & SymbolFlags.Accessor) != 0 &&
             (symbol.Flags() & SymbolFlags.SetAccessor) == 0) ||
            (symbol.Flags() & SymbolFlags.EnumMember) != 0)
        {
            return true;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstTools.IsCallExpression(declarations[index]))
                {
                    throw new NotSupportedException(
                        "Readonly Object.defineProperty assignment analysis is outside the checker relations slice.");
                }
            }
        }

        return false;
    }

    private static NodeFlags GetDeclarationNodeFlagsFromSymbol(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        return declaration is null ? NodeFlags.None : AstTools.GetCombinedNodeFlags(declaration);
    }

    /// <summary>Follows instantiated-symbol target links for property identity checks.</summary>
    private Symbol GetTargetSymbolForRelation(Symbol symbol)
    {
        while ((symbol.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            Symbol? target = ValueSymbolLinks.TryGet(symbol)?.Target;
            if (target is null)
            {
                break;
            }

            symbol = target;
        }

        return symbol;
    }

    /// <summary>Compares property symbols for the identity relation.</summary>
    internal Ternary ComparePropertiesForRelation(
        Symbol sourceProp,
        Symbol targetProp,
        Func<Type, Type, Ternary> compareTypes)
    {
        if (ReferenceEquals(sourceProp, targetProp))
        {
            return Ternary.True;
        }

        ModifierFlags sourcePropAccessibility =
            GetDeclarationModifierFlagsFromSymbol(sourceProp) &
            ModifierFlags.NonPublicAccessibilityModifier;
        ModifierFlags targetPropAccessibility =
            GetDeclarationModifierFlagsFromSymbol(targetProp) &
            ModifierFlags.NonPublicAccessibilityModifier;
        if (sourcePropAccessibility != targetPropAccessibility)
        {
            return Ternary.False;
        }

        if (sourcePropAccessibility != ModifierFlags.None)
        {
            if (!ReferenceEquals(
                    GetTargetSymbolForRelation(sourceProp),
                    GetTargetSymbolForRelation(targetProp)))
            {
                return Ternary.False;
            }
        }
        else if ((sourceProp.Flags() & SymbolFlags.Optional) !=
                 (targetProp.Flags() & SymbolFlags.Optional))
        {
            return Ternary.False;
        }

        if (IsReadonlySymbolForRelation(sourceProp) !=
            IsReadonlySymbolForRelation(targetProp))
        {
            return Ternary.False;
        }

        return compareTypes(
            GetNonMissingTypeOfSymbol(sourceProp),
            GetNonMissingTypeOfSymbol(targetProp));
    }

    /// <summary>Returns whether a symbol can participate in an excess-property check.</summary>
    internal static bool ShouldCheckAsExcessProperty(Symbol prop, Symbol? container) =>
        prop.ValueDeclaration() is not null &&
        container?.ValueDeclaration() is not null &&
        ReferenceEquals(prop.ValueDeclaration()!.Parent, container!.ValueDeclaration());

    /// <summary>Returns whether a type is a target of excess-property checks.</summary>
    internal bool IsExcessPropertyCheckTargetForRelation(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Object) != 0)
        {
            return (type.ObjectFlags() & ObjectFlags.ObjectLiteralPatternWithComputedProperties) == 0;
        }

        if ((flags & TypeFlags.NonPrimitive) != 0)
        {
            return true;
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            throw UnsupportedStructured(type, "excess-property target substitution");
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsExcessPropertyCheckTargetForRelation(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsExcessPropertyCheckTargetForRelation(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Returns whether the property name is known on a supported target object.</summary>
    internal bool IsKnownPropertyForRelation(Type targetType, string name)
    {
        if ((targetType.Flags() & TypeFlags.Object) != 0)
        {
            StructuredType data = ResolveStructuredTypeMembersForRelation(targetType);
            if ((data.GetIndexInfos()?.Length ?? 0) != 0)
            {
                throw UnsupportedStructured(targetType, "index-signature excess-property lookup");
            }

            if (GetPropertyOfObjectTypeForRelation(targetType, name) is not null)
            {
                return true;
            }
        }

        if ((targetType.Flags() & (TypeFlags.UnionOrIntersection)) != 0 &&
            IsExcessPropertyCheckTargetForRelation(targetType))
        {
            Type[] types = targetType.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsKnownPropertyForRelation(types[index], name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Ports excess-property checks for fresh object literals against basic objects.</summary>
    internal bool HasExcessPropertiesForRelation(
        Type source,
        Type target,
        Relation relation,
        bool reportErrors)
    {
        _ = reportErrors;
        if (!IsExcessPropertyCheckTargetForRelation(target) ||
            (!NoImplicitAny && (target.ObjectFlags() & ObjectFlags.JSLiteral) != 0))
        {
            return false;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            throw UnsupportedStructured(target, "union excess-property target selection");
        }

        if ((ReferenceEquals(relation, AssignableRelation) ||
             ReferenceEquals(relation, ComparableRelation)) &&
            IsEmptyObjectTypeForRelation(target))
        {
            return false;
        }

        Symbol[] properties = GetPropertiesOfTypeForRelation(source);
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            if (ShouldCheckAsExcessProperty(property, source.SymbolValue) &&
                !IsKnownPropertyForRelation(target, property.Name()))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes the exact optional-property missing marker when enabled.</summary>
    internal Type RemoveMissingTypeForRelation(Type type, bool isOptional)
    {
        if (ExactOptionalPropertyTypes && isOptional)
        {
            return RemoveMissingType(type, isOptional: true);
        }

        return type;
    }

    /// <summary>Adds property optionality for partial synthetic target properties.</summary>
    internal Type AddOptionalityExForRelation(Type type, bool isOptional) =>
        AddOptionalityEx(type, isProperty: false, isOptional);

    private static NotSupportedException UnsupportedStructured(Type type, string branch) =>
        new($"Structured relation branch '{branch}' for type flags '{type.Flags()}' and " +
            $"object flags '{type.ObjectFlags()}' is outside the current checker relations slice.");
}
