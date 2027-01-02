// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getRestType, getSpreadSymbol, isValidSpreadType, getReducedType,
// getIteratedTypeOrElementType, isArrayLikeType, getIndexedAccessTypeOrUndefined,
// getPropertyTypeForIndexType, getLiteralTypeFromPropertyName, getLiteralTypeFromProperty,
// createArrayType, createIterableType, sliceTupleType, and getNonUndefinedType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the ordered type helpers required by variable
// destructuring. Tuple base types, numeric index signatures, anonymous object
// members, and non-generic rest types reuse shared checker models; unsupported
// generic constraints, mapped types, and diagnostics throw explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Type CreateAnonymousTypeForBinding(
        Symbol? symbol,
        SymbolTable? members,
        Signature[]? callSignatures,
        Signature[]? constructSignatures,
        IndexInfo[]? indexInfos)
    {
        Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
        SetStructuredTypeMembers(
            type,
            members,
            callSignatures,
            constructSignatures,
            indexInfos);
        return type;
    }

    private Type CreateIterableTypeForBinding(Type iteratedType)
    {
        Type target = RequireInitializedType(GlobalIterableType, nameof(GlobalIterableType));
        if (ReferenceEquals(target, EmptyGenericType))
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return CreateTypeReference(
            target,
            [
                iteratedType,
                RequireInitializedType(VoidType, nameof(VoidType)),
                RequireInitializedType(UndefinedType, nameof(UndefinedType)),
            ]);
    }

    private Type CreateArrayTypeForBinding(Type elementType) =>
        CreateArrayTypeExForBinding(elementType, isReadonly: false);

    private Type CreateArrayTypeExForBinding(Type elementType, bool isReadonly)
    {
        Type target = RequireInitializedType(
            isReadonly ? GlobalReadonlyArrayType : GlobalArrayType,
            isReadonly ? nameof(GlobalReadonlyArrayType) : nameof(GlobalArrayType));
        if (ReferenceEquals(target, EmptyGenericType))
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return CreateTypeReference(target, [elementType]);
    }

    /// <summary>
    /// Resolves the synthetic Array base of a tuple before member or index lookup,
    /// matching upstream <c>getTupleBaseType</c>.
    /// </summary>
    private void EnsureTupleBaseTypesForBinding(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            foreach (Type constituent in type.Types() ?? [])
            {
                EnsureTupleBaseTypesForBinding(constituent);
            }

            return;
        }

        if (!IsTupleType(type))
        {
            return;
        }

        Type targetType = type.Target()!;
        TupleType target = targetType.AsTupleType();
        if (target.BaseTypesResolved)
        {
            return;
        }

        Type[]? typeParameters = target.TypeParameters();
        TupleElementInfo[] infos = target.ElementInfosData ?? [];
        int length = typeParameters?.Length ?? 0;
        var elementTypes = new Type[length];
        for (int index = 0; index < length; index++)
        {
            if (index < infos.Length &&
                (infos[index].FlagsData & ElementFlags.Variadic) != 0)
            {
                throw UnsupportedBindingFeature(
                    "variadic tuple base-type resolution through indexed access");
            }

            elementTypes[index] = typeParameters![index];
        }

        Type union = GetUnionType(elementTypes);
        Type array = CreateArrayTypeExForBinding(union, target.IsReadonly());
        target.ResolvedBaseTypes = [array];
        target.BaseTypesResolved = true;
        targetType.ObjectFlagsValue &= ~ObjectFlags.MembersResolved;
    }

    private Type SliceTupleTypeForBinding(Type type, int index, int endSkipCount)
    {
        TupleType target = type.TargetTupleType()
            ?? throw new InvalidCastException("Expected a tuple type.");
        int endIndex = GetTypeReferenceArity(type) - Math.Max(endSkipCount, 0);
        if (index > target.FixedLengthData)
        {
            if (GetRestTypeOfTupleType(type) is { } restType)
            {
                return CreateArrayTypeForBinding(restType);
            }

            return CreateTupleType(elementTypes: null);
        }

        if (index >= endIndex)
        {
            return CreateTupleType(elementTypes: null);
        }

        Type[] typeArguments = GetTypeArguments(type) ?? [];
        TupleElementInfo[] infos = target.ElementInfosData
            ?? throw new InvalidOperationException("Tuple target has no element information.");
        return CreateTupleTypeEx(
            typeArguments[index..endIndex],
            infos[index..endIndex],
            isReadonly: false);
    }

    private bool IsArrayLikeTypeForBinding(Type type)
    {
        if (IsArrayType(type) || IsTupleType(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Nullable) != 0)
        {
            return false;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            if (constituents.Length == 0)
            {
                return false;
            }

            foreach (Type constituent in constituents)
            {
                if (!IsArrayLikeTypeForBinding(constituent))
                {
                    return false;
                }
            }

            return true;
        }

        throw UnsupportedBindingFeature(
            "structural array-like or iterator-protocol checks for non-array destructuring parents");
    }

    private static bool EveryTypeForBinding(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[]? types = type.Types();
            if (types is null || types.Length == 0)
            {
                return false;
            }

            foreach (Type constituent in types)
            {
                if (!predicate(constituent))
                {
                    return false;
                }
            }

            return true;
        }

        return predicate(type);
    }

    private Type CheckIteratedTypeOrElementTypeForBinding(
        IterationUse use,
        Type inputType,
        Type sentType,
        Node? errorNode)
    {
        _ = sentType;
        _ = errorNode;
        if ((inputType.Flags() & TypeFlags.Any) != 0)
        {
            return inputType;
        }

        if ((inputType.Flags() & TypeFlags.Never) != 0)
        {
            throw UnsupportedBindingFeature("not-iterable diagnostics for never input");
        }

        if ((inputType.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = inputType.Types() ?? [];
            var results = new Type[types.Length];
            for (int index = 0; index < types.Length; index++)
            {
                results[index] = CheckIteratedTypeOrElementTypeForBinding(
                    use,
                    types[index],
                    sentType,
                    errorNode: null);
            }

            return GetUnionType(results);
        }

        if (!IsArrayLikeTypeForBinding(inputType))
        {
            throw UnsupportedBindingFeature(
                "not-iterable diagnostics and iterator protocol analysis for non-array destructuring parents");
        }

        EnsureTupleBaseTypesForBinding(inputType);
        Type? arrayElementType = GetIndexTypeOfType(
            inputType,
            RequireInitializedType(NumberType, nameof(NumberType)));
        arrayElementType ??= GetElementTypeOfArrayType(inputType);
        if (arrayElementType is null)
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        if ((use & IterationUse.PossiblyOutOfBounds) != 0 &&
            CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue)
        {
            return GetUnionType(
            [
                arrayElementType,
                RequireInitializedType(MissingType, nameof(MissingType)),
            ]);
        }

        return arrayElementType;
    }

    private Type GetIndexedAccessTypeExForBinding(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode,
        TypeAlias? alias)
    {
        _ = alias;
        Type? result = GetIndexedAccessTypeOrUndefinedForBinding(
            objectType,
            indexType,
            accessFlags,
            accessNode);
        if (result is not null)
        {
            return result;
        }

        return accessNode is not null
            ? RequireInitializedType(ErrorType, nameof(ErrorType))
            : RequireInitializedType(UnknownType, nameof(UnknownType));
    }

    private Type? GetIndexedAccessTypeOrUndefinedForBinding(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode)
    {
        if (ReferenceEquals(objectType, WildcardType) ||
            ReferenceEquals(indexType, WildcardType))
        {
            return RequireInitializedType(WildcardType, nameof(WildcardType));
        }

        objectType = GetReducedType(objectType);
        EnsureTupleBaseTypesForBinding(objectType);
        if (CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue &&
            (accessFlags & AccessFlags.ExpressionPosition) != 0)
        {
            accessFlags |= AccessFlags.IncludeUndefined;
        }

        Type apparentObjectType = GetReducedApparentType(objectType);
        if ((indexType.Flags() & TypeFlags.Union) != 0 &&
            (indexType.Flags() & TypeFlags.Boolean) == 0)
        {
            throw UnsupportedBindingFeature(
                "union-indexed access resolution for destructuring properties");
        }

        return GetPropertyTypeForIndexTypeForBinding(
            objectType,
            apparentObjectType,
            indexType,
            accessNode,
            accessFlags);
    }

    private Type? GetPropertyTypeForIndexTypeForBinding(
        Type originalObjectType,
        Type objectType,
        Type indexType,
        Node? accessNode,
        AccessFlags accessFlags)
    {
        _ = accessNode;
        string? propName = TryGetPropertyNameFromIndexForBinding(indexType);
        if (propName is not null)
        {
            Symbol? prop = GetPropertyOfType(objectType, propName);
            if (prop is not null)
            {
                if ((accessFlags & AccessFlags.Writing) != 0)
                {
                    throw UnsupportedBindingFeature(
                        "write-type property resolution in destructuring");
                }

                return GetTypeOfSymbolForBinding(prop);
            }

            if (EveryTypeForBinding(objectType, IsTupleType) &&
                (indexType.Flags() & TypeFlags.NumberLiteral) != 0)
            {
                Number index = GetNumberLiteralValue(indexType);
                if (index.Value < 0)
                {
                    return RequireInitializedType(UndefinedType, nameof(UndefinedType));
                }

                Type? undefinedLike = (accessFlags & AccessFlags.IncludeUndefined) != 0
                    ? RequireInitializedType(MissingType, nameof(MissingType))
                    : null;
                return GetTupleElementTypeOutOfStartCount(objectType, index, undefinedLike);
            }
        }

        if ((indexType.Flags() & TypeFlags.Nullable) == 0 &&
            IsTypeAssignableToKind(
                indexType,
                TypeFlags.StringLike | TypeFlags.NumberLike | TypeFlags.ESSymbolLike))
        {
            if ((objectType.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
            {
                return objectType;
            }

            IndexInfo? indexInfo = GetApplicableIndexInfo(objectType, indexType) ??
                GetIndexInfoOfType(
                    objectType,
                    RequireInitializedType(StringType, nameof(StringType)));
            if (indexInfo is not null)
            {
                if ((accessFlags & AccessFlags.IncludeUndefined) != 0 &&
                    !(objectType.SymbolValue is { } symbol &&
                      (symbol.Flags() & (SymbolFlags.RegularEnum | SymbolFlags.ConstEnum)) != 0 &&
                      (indexType.Flags() & TypeFlags.EnumLiteral) != 0))
                {
                    return GetUnionType(
                    [
                        indexInfo.ValueTypeData!,
                        RequireInitializedType(MissingType, nameof(MissingType)),
                    ]);
                }

                return indexInfo.ValueTypeData;
            }
        }

        if ((indexType.Flags() & TypeFlags.Never) != 0)
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if ((accessFlags & AccessFlags.AllowMissing) != 0 &&
            (originalObjectType.ObjectFlags() & ObjectFlags.ObjectLiteral) != 0)
        {
            return RequireInitializedType(UndefinedType, nameof(UndefinedType));
        }

        return null;
    }

    private Type GetTypeOfSymbolForBinding(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if ((symbol.CheckFlags() & CheckFlags.Instantiated) != 0)
        {
            if (links.ResolvedType is null)
            {
                Symbol target = links.Target
                    ?? throw new InvalidOperationException(
                        "Instantiated symbol has no target symbol.");
                Type? instantiated = InstantiateType(GetTypeOfSymbolForBinding(target), links.Mapper);
                links.ResolvedType = instantiated
                    ?? throw new InvalidOperationException(
                        "Instantiated binding property type resolved to null.");
            }

            return links.ResolvedType;
        }

        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        return GetTypeOfSymbol(symbol);
    }

    private Type GetFlowTypeOfDestructuringForBinding(Node node, Type declaredType)
    {
        Node? reference = GetSyntheticElementAccessForBinding(node);
        if (reference is not null)
        {
            return GetFlowTypeOfReference(reference, declaredType);
        }

        return declaredType;
    }

    private Node? GetSyntheticElementAccessForBinding(Node node)
    {
        Node? parentAccess = GetParentElementAccessForBinding(node);
        if (parentAccess is null ||
            GetFlowNodeOfNode(parentAccess) is null ||
            !GetDestructuringPropertyName(node, out string propertyName))
        {
            return null;
        }

        NodeFactory factory = _bindingFactory ??= new NodeFactory();
        Node literal = factory.NewStringLiteral(propertyName, TokenFlags.None);
        literal.Loc = node.Loc;
        Node lhsExpression = parentAccess;
        if (!AstApi.IsLeftHandSideExpression(parentAccess))
        {
            lhsExpression = factory.NewParenthesizedExpression(parentAccess);
            lhsExpression.Loc = node.Loc;
        }

        Node result = factory.NewElementAccessExpression(
            lhsExpression,
            null,
            literal,
            NodeFlags.None);
        result.Loc = node.Loc;
        literal.Parent = result;
        result.Parent = node;
        if (!ReferenceEquals(lhsExpression, parentAccess))
        {
            lhsExpression.Parent = result;
        }

        BinderApi.SetFlowNode(result, GetFlowNodeOfNode(parentAccess));
        return result;
    }

    private static Node? GetParentElementAccessForBinding(Node node)
    {
        Node? ancestor = node.Parent?.Parent;
        if (ancestor is null)
        {
            return null;
        }

        switch (ancestor.Kind)
        {
            case Kind.BindingElement:
                return GetParentElementAccessForBinding(ancestor);
            case Kind.PropertyAssignment:
            case Kind.ArrayLiteralExpression:
                throw UnsupportedBindingFeature(
                    "control-flow narrowing for nested destructuring assignments");
            case Kind.VariableDeclaration:
                return NodeAccessors.Initializer(ancestor);
            case Kind.BinaryExpression:
                return NodeCasts.AsBinaryExpression(ancestor).Right;
            default:
                return null;
        }
    }

    private Type GetRestTypeForBinding(
        Type source,
        IReadOnlyList<Node> properties,
        Symbol? symbol)
    {
        source = FilterBindingType(
            source,
            static (_, constituent) => (constituent.Flags() & TypeFlags.Nullable) == 0);
        if ((source.Flags() & TypeFlags.Never) != 0)
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            throw UnsupportedBindingFeature(
                "union object rest type construction with anonymous object constituents");
        }

        var omittedTypes = new Type[properties.Count];
        for (int index = 0; index < properties.Count; index++)
        {
            omittedTypes[index] = GetLiteralTypeFromPropertyNameForBinding(properties[index]);
        }

        Type omitKeyType = GetUnionType(omittedTypes);
        var spreadableProperties = new List<Symbol>();
        var unspreadableToRestKeys = new List<Type>();
        EnsureTupleBaseTypesForBinding(source);
        foreach (Symbol prop in GetPropertiesOfType(source) ?? [])
        {
            Type literalTypeFromProperty = GetLiteralTypeFromPropertyForBinding(
                prop,
                TypeFlags.StringOrNumberLiteralOrUnique,
                includeNonPublic: false);
            if (!IsTypeAssignableTo(literalTypeFromProperty, omitKeyType) &&
                (GetDeclarationModifierFlagsFromSymbol(prop) &
                 (ModifierFlags.Private | ModifierFlags.Protected)) == 0 &&
                IsSpreadablePropertyForBinding(prop))
            {
                spreadableProperties.Add(prop);
            }
            else
            {
                unspreadableToRestKeys.Add(literalTypeFromProperty);
            }
        }

        if (IsGenericObjectTypeForBinding(source) ||
            IsGenericIndexTypeForBinding(omitKeyType))
        {
            if (unspreadableToRestKeys.Count != 0)
            {
                omitKeyType = GetUnionType([omitKeyType, .. unspreadableToRestKeys]);
            }

            if ((omitKeyType.Flags() & TypeFlags.Never) != 0)
            {
                return source;
            }

            throw UnsupportedBindingFeature(
                "generic object rest type construction through the global Omit alias");
        }

        SymbolTable members = SymbolTable.NewSymbolTable();
        foreach (Symbol prop in spreadableProperties)
        {
            Symbol spread = GetSpreadSymbolForBinding(prop, isReadonly: false);
            members.Set(spread.Name(), spread);
        }

        Type result = CreateAnonymousTypeForBinding(
            symbol,
            members,
            callSignatures: null,
            constructSignatures: null,
            GetIndexInfosOfType(source));
        result.ObjectFlagsValue |= ObjectFlags.ObjectRestType;
        return result;
    }

    private bool IsGenericObjectTypeForBinding(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.UnionOrIntersection | TypeFlags.Substitution)) != 0)
        {
            if ((flags & TypeFlags.Substitution) != 0)
            {
                return IsGenericObjectTypeForBinding(type.AsSubstitutionType().BaseType()!);
            }

            foreach (Type constituent in type.Types() ?? [])
            {
                if (IsGenericObjectTypeForBinding(constituent))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw UnsupportedBindingFeature("generic mapped object rest analysis");
        }

        return (flags & TypeFlags.InstantiableNonPrimitive) != 0 || IsGenericTupleType(type);
    }

    private static bool IsGenericIndexTypeForBinding(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            foreach (Type constituent in type.Types() ?? [])
            {
                if (IsGenericIndexTypeForBinding(constituent))
                {
                    return true;
                }
            }

            return false;
        }

        return (flags & (TypeFlags.InstantiableNonPrimitive |
                         TypeFlags.Index |
                         TypeFlags.TemplateLiteral |
                         TypeFlags.StringMapping)) != 0;
    }

    private static bool IsSpreadablePropertyForBinding(Symbol prop)
    {
        Node[]? declarations = prop.Declarations();
        bool hasPrivateIdentifier = false;
        bool hasClassDeclaration = false;
        if (declarations is not null)
        {
            foreach (Node declaration in declarations)
            {
                hasPrivateIdentifier |= AstApi.IsPrivateIdentifierClassElementDeclaration(declaration);
                hasClassDeclaration |= declaration.Parent is not null &&
                    AstApi.IsClassLike(declaration.Parent);
            }
        }

        return !hasPrivateIdentifier &&
            (prop.Flags() & (SymbolFlags.Method | SymbolFlags.GetAccessor | SymbolFlags.SetAccessor)) == 0 ||
            !hasClassDeclaration;
    }

    private bool IsReadonlySymbolForBinding(Symbol symbol) =>
        IsReadonlySymbolForRelation(symbol);

    private Symbol GetSpreadSymbolForBinding(Symbol prop, bool isReadonly)
    {
        bool isSetonlyAccessor =
            (prop.Flags() & SymbolFlags.SetAccessor) != 0 &&
            (prop.Flags() & SymbolFlags.GetAccessor) == 0;
        if (!isSetonlyAccessor && isReadonly == IsReadonlySymbolForBinding(prop))
        {
            return prop;
        }

        SymbolFlags flags = SymbolFlags.Property | (prop.Flags() & SymbolFlags.Optional);
        Symbol result = NewSymbolEx(
            flags,
            prop.Name(),
            (prop.CheckFlags() & CheckFlags.Late) |
            (isReadonly ? CheckFlags.Readonly : CheckFlags.None));
        ValueSymbolLinks links = ValueSymbolLinks.Get(result);
        links.ResolvedType = isSetonlyAccessor
            ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
            : GetTypeOfSymbolForBinding(prop);
        result.SetDeclarations(prop.Declarations());
        links.SetNameType(this, ValueSymbolLinks.Get(prop).GetNameType());
        MappedSymbolLinksForBindings.Get(result).SyntheticOrigin = prop;
        return result;
    }

    private bool IsValidSpreadTypeForBinding(Type type)
    {
        Type constrained = MapType(type, constituent =>
            GetBaseConstraintOrType(constituent!)) ?? type;
        Type truthy = FilterBindingType(
            constrained,
            static (checker, constituent) => checker.HasTruthyTypeFactsForBinding(constituent));
        TypeFlags flags = truthy.Flags();
        if ((flags & (TypeFlags.Any |
                      TypeFlags.NonPrimitive |
                      TypeFlags.Object |
                      TypeFlags.InstantiableNonPrimitive)) != 0)
        {
            return true;
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            foreach (Type constituent in truthy.Types() ?? [])
            {
                if (!IsValidSpreadTypeForBinding(constituent))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private bool HasTruthyTypeFactsForBinding(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.Object |
                      TypeFlags.Any |
                      TypeFlags.Unknown |
                      TypeFlags.NonPrimitive |
                      TypeFlags.Instantiable)) != 0)
        {
            return (flags & TypeFlags.Never) == 0;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            foreach (Type constituent in type.Types() ?? [])
            {
                if (HasTruthyTypeFactsForBinding(constituent))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.Never) != 0)
        {
            return false;
        }

        return HasTypeFacts(type, TypeFacts.Truthy);
    }

    private Type GetLiteralTypeFromPropertyForBinding(
        Symbol prop,
        TypeFlags include,
        bool includeNonPublic)
    {
        if (includeNonPublic ||
            (GetDeclarationModifierFlagsFromSymbol(prop) &
             ModifierFlags.NonPublicAccessibilityModifier) == 0)
        {
            Symbol lateBound = GetLateBoundSymbol(prop);
            Type? type = ValueSymbolLinks.Get(lateBound).GetNameType();
            if (type is null)
            {
                if (prop.Name() == AstApi.InternalSymbolNameDefault)
                {
                    type = GetStringLiteralType("default");
                }
                else
                {
                    Node? name = AstApi.GetNameOfDeclaration(prop.ValueDeclaration());
                    if (name is not null)
                    {
                        type = GetLiteralTypeFromPropertyNameForBinding(name);
                    }

                    if (type is null && !IsLateBoundName(prop.Name()))
                    {
                        type = GetStringLiteralType(AstApi.SymbolName(prop));
                    }
                }
            }

            if (type is not null && (type.Flags() & include) != 0)
            {
                return type;
            }
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    private Type GetLiteralTypeFromPropertyNameForBinding(Node name)
    {
        if (AstApi.IsPrivateIdentifier(name))
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (AstApi.IsNumericLiteral(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? throw new InvalidOperationException(
                    "Numeric property name has no regular literal type.");
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            return GetRegularTypeOfLiteralType(CheckComputedPropertyName(name))
                ?? throw new InvalidOperationException(
                    "Computed property name has no regular literal type.");
        }

        string propertyName = AstApi.GetPropertyNameForPropertyNameNode(name);
        if (propertyName != AstApi.InternalSymbolNameMissing)
        {
            return GetStringLiteralType(propertyName);
        }

        if (AstApi.IsExpression(name))
        {
            return GetRegularTypeOfLiteralType(CheckExpression(name))
                ?? throw new InvalidOperationException(
                    "Expression property name has no regular literal type.");
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    private static bool IsTypeUsableAsPropertyNameForBinding(Type type) =>
        (type.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) != 0;

    private static string GetPropertyNameFromTypeForBinding(Type type)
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

        throw new InvalidOperationException("Unhandled case in GetPropertyNameFromTypeForBinding.");
    }

    private static string? TryGetPropertyNameFromIndexForBinding(Type indexType)
    {
        if ((indexType.Flags() & TypeFlags.StringLiteral) != 0)
        {
            return GetStringLiteralValue(indexType);
        }

        if ((indexType.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            return GetNumberLiteralValue(indexType).ToString();
        }

        return null;
    }

    private bool IsNonPublicPropertyForBinding(Symbol property)
    {
        if ((GetDeclarationModifierFlagsFromSymbol(property) &
             ModifierFlags.NonPublicAccessibilityModifier) != 0)
        {
            return true;
        }

        Node? declaration = property.ValueDeclaration();
        Node? name = declaration is null ? null : NodeAccessors.Name(declaration);
        return name is not null && AstApi.IsPrivateIdentifier(name);
    }

    private Type GetNonNullableTypeForBinding(Type type)
    {
        if (!StrictNullChecks)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Unknown) != 0)
        {
            throw UnsupportedBindingFeature(
                "unknown-to-empty-object adjustment in nullable binding analysis");
        }

        return FilterBindingType(
            type,
            static (_, constituent) => (constituent.Flags() & TypeFlags.Nullable) == 0);
    }

    private Type GetNonUndefinedTypeForBinding(Type type)
    {
        if ((type.Flags() & TypeFlags.Instantiable) != 0)
        {
            throw UnsupportedBindingFeature(
                "generic undefined-constraint removal in binding defaults");
        }

        return FilterBindingType(
            type,
            static (_, constituent) => (constituent.Flags() & TypeFlags.Undefined) == 0);
    }

    private Type FilterBindingType(
        Type type,
        Func<Checker, Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            UnionType union = type.AsUnionType();
            if (union.OriginData is not null || type.AliasValue is not null)
            {
                throw UnsupportedBindingFeature(
                    "filtering aliased or originated unions in binding analysis");
            }

            Type[] types = union.TypesData ?? [];
            int firstRemoved = -1;
            for (int index = 0; index < types.Length; index++)
            {
                if (!predicate(this, types[index]))
                {
                    firstRemoved = index;
                    break;
                }
            }

            if (firstRemoved < 0)
            {
                return type;
            }

            var filtered = new List<Type>(types.Length);
            foreach (Type constituent in types)
            {
                if (predicate(this, constituent))
                {
                    filtered.Add(constituent);
                }
            }

            ObjectFlags objectFlags = union.ObjectFlags() &
                (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections);
            return GetUnionTypeFromSortedList([.. filtered], objectFlags, alias: null, origin: null);
        }

        if ((type.Flags() & TypeFlags.Never) != 0 || predicate(this, type))
        {
            return type;
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }
}
