// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (property matching, excess-property,
// inferable-index and weak-type helpers) and internal/checker/checker.go (symbol
// modifier/readonly helpers and unmatched property discovery).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports relation-only structured helpers for TypeScriptCS and
// delegates member, property, signature, and index queries to the mainline ObjectTypes
// slice. Tuple declared-member preparation covers the shared slice's deferred tuple bases.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns whether the type carries the object-literal flag.</summary>
    internal static bool IsObjectLiteralTypeForRelation(Type type) =>
        (type.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0;

    /// <summary>Returns whether a name uses the reserved internal-symbol encoding.</summary>
    internal static bool IsReservedMemberNameForRelation(string name) =>
        name.Length >= 2 &&
        name[0] == AstTools.InternalSymbolNamePrefix[0] &&
        name[1] != '@' &&
        name[1] != '#';

    /// <summary>
    /// Resolves class or interface base types through their owning checker slices
    /// before shared object-member resolution runs for a relation.
    /// </summary>
    internal void PrepareStructuredTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0 ||
            (type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            return;
        }

        Type target = GetTargetType(type);
        if ((target.ObjectFlags() & ObjectFlags.ClassOrInterface) == 0 ||
            target.AsInterfaceType()!.BaseTypesResolved)
        {
            return;
        }

        Symbol? symbol = target.SymbolValue;
        if (symbol is null)
        {
            return;
        }

        if ((symbol.Flags() & SymbolFlags.Class) != 0)
        {
            _ = GetBaseTypesForClassChecking(target);
        }
        else if ((symbol.Flags() & SymbolFlags.Interface) != 0)
        {
            _ = GetBaseTypesForInterfaceChecking(target);
        }
    }

    /// <summary>Tests upstream <c>isNonGenericObjectType</c> for relation post-checks.</summary>
    internal static bool IsNonGenericObjectTypeForRelation(Type type) =>
        (type.Flags() & TypeFlags.Object) != 0 && !IsGenericMappedType(type);

    /// <summary>
    /// Prepares declared members of a tuple reference without inherited lib Array members.
    /// Mainline ObjectTypes owns anonymous/union/intersection resolution; tuple base-type
    /// resolution is not yet available there.
    /// </summary>
    internal void PrepareTupleMembersForRelation(Type type)
    {
        if (!IsTupleType(type) || (type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            return;
        }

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

        SetStructuredTypeMembers(type, members, null, null, null);
    }

    /// <summary>Returns whether a supported structured type has call or construct signatures.</summary>
    internal bool TypeHasCallOrConstructSignaturesForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return false;
        }

        PrepareTupleMembersForRelation(type);
        return (GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0 ||
               (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) != 0;
    }

    /// <summary>Returns whether a type has no apparent properties, signatures, or index infos.</summary>
    internal bool IsEmptyObjectTypeForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            PrepareTupleMembersForRelation(type);
            return IsEmptyResolvedTypeForRelation(type);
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

    private bool IsEmptyResolvedTypeForRelation(Type type) =>
        (GetPropertiesOfObjectType(type)?.Length ?? 0) == 0 &&
        (GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) == 0 &&
        (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) == 0 &&
        (GetIndexInfosOfType(type)?.Length ?? 0) == 0;

    /// <summary>Returns whether an anonymous type has no members under upstream's dual test.</summary>
    internal bool IsEmptyAnonymousObjectTypeForRelation(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0 &&
            IsEmptyResolvedTypeForRelation(type))
        {
            return true;
        }

        Symbol? symbol = type.SymbolValue;
        return symbol is not null &&
               (symbol.Flags() & SymbolFlags.TypeLiteral) != 0 &&
               GetMembersOfSymbol(symbol).Len() == 0;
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

    /// <summary>Ports weak-type detection using mainline member/signature/index queries.</summary>
    internal bool IsWeakTypeForRelation(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Object) != 0)
        {
            PrepareTupleMembersForRelation(type);
            Symbol[] properties = GetPropertiesOfObjectType(type) ?? [];
            if ((GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0 ||
                (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) != 0 ||
                (GetIndexInfosOfType(type)?.Length ?? 0) != 0 ||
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
        if (IsTupleType(source))
        {
            PrepareTupleMembersForRelation(source);
        }

        Symbol[] sourceProperties = GetPropertiesOfType(source) ?? [];
        for (int index = 0; index < sourceProperties.Length; index++)
        {
            if (GetPropertyOfObjectType(target, sourceProperties[index].Name()) is not null)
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
        bool matchDiscriminantProperties) =>
        GetUnmatchedPropertiesWorkerForRelation(
            source,
            target,
            requireOptionalProperties,
            matchDiscriminantProperties,
            propertiesOut: null);

    /// <summary>Returns every target property missing from source in upstream layout order.</summary>
    internal Symbol[] GetUnmatchedPropertiesForRelation(
        Type source,
        Type target,
        bool requireOptionalProperties,
        bool matchDiscriminantProperties)
    {
        var properties = new List<Symbol>();
        _ = GetUnmatchedPropertiesWorkerForRelation(
            source,
            target,
            requireOptionalProperties,
            matchDiscriminantProperties,
            properties);
        return properties.ToArray();
    }

    /// <summary>Finds one or collects every unmatched target property using the upstream worker shape.</summary>
    private Symbol? GetUnmatchedPropertiesWorkerForRelation(
        Type source,
        Type target,
        bool requireOptionalProperties,
        bool matchDiscriminantProperties,
        List<Symbol>? propertiesOut)
    {
        PrepareTupleMembersForRelation(target);
        Symbol[] targetProperties = GetLayoutPropertiesOfType(target) ?? [];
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
                Symbol? sourceProp = GetPropertyOfType(source, targetProp.Name());
                if (sourceProp is null || matchDiscriminantProperties)
                {
                    targetProp = GetPropertyOfType(target, targetProp.Name()) ?? targetProp;
                }

                if (sourceProp is null)
                {
                    if (propertiesOut is null)
                    {
                        return targetProp;
                    }

                    propertiesOut.Add(targetProp);
                    continue;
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
                            if (propertiesOut is null)
                            {
                                return targetProp;
                            }

                            propertiesOut.Add(targetProp);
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
            if (GetPropertyOfObjectType(targetType, name) is not null)
            {
                return true;
            }

            if (GetApplicableIndexInfoForName(targetType, name) is not null)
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

    /// <summary>Ports excess-property checks for fresh object literals against supported targets.</summary>
    internal bool HasExcessPropertiesForRelation(
        Type source,
        Type target,
        Relation relation,
        bool reportErrors)
    {
        _ = reportErrors;
        return FindExcessPropertyForRelation(source, target, relation) is not null;
    }

    /// <summary>
    /// Returns the first excess property in source declaration order, preserving the
    /// upstream eligibility and empty-target exclusions for precise diagnostic locations.
    /// </summary>
    internal Symbol? FindExcessPropertyForRelation(
        Type source,
        Type target,
        Relation relation)
    {
        if (!IsExcessPropertyCheckTargetForRelation(target) ||
            (!NoImplicitAny && (target.ObjectFlags() & ObjectFlags.JSLiteral) != 0))
        {
            return null;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            throw UnsupportedStructured(target, "union excess-property target selection");
        }

        if ((ReferenceEquals(relation, AssignableRelation) ||
             ReferenceEquals(relation, ComparableRelation)) &&
            IsEmptyObjectTypeForRelation(target))
        {
            return null;
        }

        Symbol[] properties = GetPropertiesOfType(source) ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Symbol property = properties[index];
            if (ShouldCheckAsExcessProperty(property, source.SymbolValue) &&
                !IsKnownPropertyForRelation(target, property.Name()))
            {
                return property;
            }
        }

        return null;
    }

    /// <summary>Returns the literal key type of a supported property symbol.</summary>
    internal Type GetLiteralTypeFromPropertyForRelation(Symbol property, TypeFlags include)
    {
        if ((GetDeclarationModifierFlagsFromSymbol(property) &
             ModifierFlags.NonPublicAccessibilityModifier) != 0)
        {
            return NeverType!;
        }

        ValueSymbolLinks? links = ValueSymbolLinks.TryGet(property);
        Type? type = links?.GetNameType();
        if (type is null)
        {
            if (property.Name() == AstTools.InternalSymbolNameDefault)
            {
                type = GetStringLiteralType("default");
            }
            else
            {
                Node? declaration = property.ValueDeclaration();
                Node? name = declaration is null ? null : NodeAccessors.Name(declaration);
                if (name is not null)
                {
                    if (AstTools.IsPrivateIdentifier(name))
                    {
                        return NeverType!;
                    }

                    if (AstTools.IsNumericLiteral(name))
                    {
                        JsNumber value = JsNumber.FromString(NodeAccessors.Text(name));
                        type = GetRegularTypeOfLiteralType(GetNumberLiteralType(value));
                    }
                    else if (AstTools.IsComputedPropertyName(name))
                    {
                        throw new NotSupportedException(
                            "Structured relation branch 'computed property key literal' is outside the current checker relations slice.");
                    }
                    else
                    {
                        string propertyName = AstTools.GetPropertyNameForPropertyNameNode(name);
                        if (propertyName != AstTools.InternalSymbolNameMissing)
                        {
                            type = GetStringLiteralType(propertyName);
                        }
                    }
                }

                if (type is null)
                {
                    string symbolName = property.Name();
                    if (symbolName.Length >= 2 &&
                        symbolName[0] == AstTools.InternalSymbolNamePrefix[0] &&
                        symbolName[1] == '@')
                    {
                        return NeverType!;
                    }

                    type = GetStringLiteralType(symbolName);
                }
            }
        }

        return type is not null && (type.Flags() & include) != 0 ? type : NeverType!;
    }

    /// <summary>Returns whether source object members can provide an inferred index signature.</summary>
    internal bool IsObjectTypeWithInferableIndexForRelation(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsObjectTypeWithInferableIndexForRelation(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        Symbol? symbol = type.SymbolValue;
        if (symbol is not null &&
            (symbol.Flags() & (SymbolFlags.ObjectLiteral |
                              SymbolFlags.TypeLiteral |
                              SymbolFlags.Enum |
                              SymbolFlags.ValueModule)) != 0 &&
            (symbol.Flags() & SymbolFlags.Class) == 0 &&
            !TypeHasCallOrConstructSignaturesForRelation(type))
        {
            return true;
        }

        if ((type.ObjectFlags() & (ObjectFlags.JSLiteral | ObjectFlags.ObjectRestType)) != 0)
        {
            return true;
        }

        if ((type.ObjectFlags() & ObjectFlags.ReverseMapped) != 0)
        {
            throw UnsupportedStructured(type, "reverse-mapped inferable index");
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
