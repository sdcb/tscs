// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkIndexedAccess, checkElementAccessChain, checkElementAccessExpression,
// isForInVariableForNumericPropertyNames, getForInVariableSymbol,
// hasNumericPropertyNames, checkIndexedAccessIndexType, getConstituentProperty,
// getIndexedAccessType, getIndexedAccessTypeEx, getIndexedAccessTypeOrUndefined,
// getPropertyTypeForIndexType, getPropertyNameFromIndex, shouldDeferIndexedAccessType,
// isStringIndexSignatureOnlyType, indexTypeLessThan, isJSLiteralType,
// errorIfWritingToReadonlyIndex) and utilities.go (isTypeUsableAsPropertyName).
// getPropertyNameFromType is reused from Checker/ObjectLiterals, and keyof /
// deferred-type cache models are reused from Checker/IndexedAccess.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: owns the single shared indexed-access implementation
// used by Checker/PropertyAccess, Checker/ArrayLiterals, and Checker/IndexedAccess.
// Preserves Go lookup order, access flags, deferred generic cache identity, tuple and
// array handling, readonly diagnostics, optional-chain propagation, UTF-8 spans, and
// explicit unsupported boundaries.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports <c>checkIndexedAccess</c>.</summary>
    internal Type CheckIndexedAccess(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return CheckElementAccessChain(node, checkMode);
        }

        ElementAccessExpression access = NodeCasts.AsElementAccessExpression(node);
        Node expression = access.Expression
            ?? throw new InvalidOperationException("Element access expression has no expression.");
        return CheckElementAccessExpression(node, CheckNonNullExpression(expression), checkMode);
    }

    /// <summary>Ports <c>checkElementAccessChain</c>.</summary>
    internal Type CheckElementAccessChain(Node node, CheckMode checkMode)
    {
        ElementAccessExpression access = NodeCasts.AsElementAccessExpression(node);
        Node expression = access.Expression
            ?? throw new InvalidOperationException("Optional element access expression has no expression.");
        Type exprType = CheckExpression(expression);
        Type nonOptionalType = GetOptionalExpressionType(exprType, expression);
        Type result = CheckElementAccessExpression(
            node,
            CheckNonNullAccessType(nonOptionalType, expression),
            checkMode);
        return PropagateOptionalTypeMarker(result, node, !ReferenceEquals(nonOptionalType, exprType));
    }

    /// <summary>Ports <c>checkElementAccessExpression</c> for supported index types.</summary>
    internal Type CheckElementAccessExpression(Node node, Type exprType, CheckMode checkMode)
    {
        Type objectType = exprType;
        if (GetAssignmentTargetKind(node) != AssignmentKind.None || IsMethodAccessForCall(node))
        {
            objectType = GetWidenedType(objectType);
        }

        ElementAccessExpression access = NodeCasts.AsElementAccessExpression(node);
        Node indexExpression = access.ArgumentExpression
            ?? throw new InvalidOperationException("Element access expression has no argument.");
        Type indexType = CheckExpression(indexExpression);
        if (IsErrorType(objectType) || ReferenceEquals(objectType, SilentNeverType))
        {
            return objectType;
        }

        if (IsConstEnumObjectType(objectType) && !AstTools.IsStringLiteralLike(indexExpression))
        {
            _ = Error(indexExpression, DiagnosticMessages.AConstEnumMemberCanOnlyBeAccessedUsingAStringLiteral);
            return ErrorType!;
        }

        Type effectiveIndexType = indexType;
        if (IsForInVariableForNumericPropertyNames(indexExpression))
        {
            effectiveIndexType = RequireInitializedType(NumberType, nameof(NumberType));
        }

        AssignmentKind assignmentTargetKind = GetAssignmentTargetKind(node);
        AccessFlags accessFlags;
        if (assignmentTargetKind == AssignmentKind.None)
        {
            accessFlags = AccessFlags.ExpressionPosition;
        }
        else
        {
            accessFlags = AccessFlags.Writing |
                (assignmentTargetKind == AssignmentKind.Compound ? AccessFlags.ExpressionPosition : AccessFlags.None) |
                (IsGenericObjectType(objectType) && !IsThisTypeParameter(objectType)
                    ? AccessFlags.NoIndexSignatures
                    : AccessFlags.None);
        }

        Type indexedAccessType = GetIndexedAccessTypeOrUndefined(
                objectType,
                effectiveIndexType,
                accessFlags,
                node,
                alias: null)
            ?? ErrorType!;
        return CheckIndexedAccessIndexType(
            GetFlowTypeOfAccessExpression(
                node,
                GetResolvedSymbolOrNil(node),
                indexedAccessType,
                indexExpression,
                checkMode),
            node);
    }

    /// <summary>
    /// Returns true when the expression is a parenthesized identifier denoting a
    /// for-in variable over an object with numeric property names.
    /// </summary>
    private bool IsForInVariableForNumericPropertyNames(Node expr)
    {
        Node e = AstTools.SkipParentheses(expr) ?? expr;
        if (e.Kind != Kind.Identifier)
        {
            return false;
        }

        Symbol symbol = GetResolvedSymbol(e);
        if ((symbol.Flags() & SymbolFlags.Variable) == 0)
        {
            return false;
        }

        Node? child = expr;
        for (Node? node = expr.Parent; node is not null; node = node.Parent)
        {
            if (node.Kind == Kind.ForInStatement)
            {
                ForInOrOfStatement statement = NodeCasts.AsForInOrOfStatement(node);
                if (ReferenceEquals(child, statement.Statement) &&
                    ReferenceEquals(GetForInVariableSymbol(statement), symbol) &&
                    statement.Expression is { } expression &&
                    HasNumericPropertyNames(GetTypeOfExpression(expression)))
                {
                    return true;
                }
            }

            child = node;
        }

        return false;
    }

    private Symbol? GetForInVariableSymbol(Node node)
    {
        Node? initializer = node.Kind is Kind.ForInStatement or Kind.ForOfStatement
            ? NodeCasts.AsForInOrOfStatement(node).Initializer
            : NodeAccessors.Initializer(node);
        if (initializer is not null && initializer.Kind == Kind.VariableDeclarationList)
        {
            Node[] declarations = NodeCasts.AsVariableDeclarationList(initializer).Declarations?.Nodes ?? [];
            if (declarations.Length != 0)
            {
                Node variable = declarations[0];
                Node? name = NodeAccessors.Name(variable);
                if (name is not null && !AstTools.IsBindingPattern(name))
                {
                    return NodeAccessors.DeclarationData(variable)?.Symbol;
                }
            }
        }
        else if (initializer is not null && initializer.Kind == Kind.Identifier)
        {
            return GetResolvedSymbol(initializer);
        }

        return null;
    }

    private bool HasNumericPropertyNames(Type type) =>
        (GetIndexInfosOfType(type)?.Length ?? 0) == 1 &&
        GetIndexInfoOfType(type, RequireInitializedType(NumberType, nameof(NumberType))) is not null;

    /// <summary>Ports <c>checkIndexedAccessIndexType</c> for already-resolved access types.</summary>
    internal Type CheckIndexedAccessIndexType(Type type, Node accessNode)
    {
        if ((type.Flags() & TypeFlags.IndexedAccess) == 0)
        {
            return type;
        }

        ArgumentNullException.ThrowIfNull(accessNode);
        IndexedAccessType data = type.AsIndexedAccessType();
        Type objectType = RequireInitializedType(data.ObjectTypeData, nameof(IndexedAccessType.ObjectTypeData));
        Type indexType = RequireInitializedType(data.IndexTypeData, nameof(IndexedAccessType.IndexTypeData));
        bool hasNumberIndexInfo = GetIndexInfoOfType(
            objectType,
            RequireInitializedType(NumberType, nameof(NumberType))) is not null;
        Type keyType = GetIndexTypeEx(objectType, IndexFlags.None);
        if (EveryType(indexType, current =>
                IsTypeAssignableTo(current, keyType) ||
                (hasNumberIndexInfo && IsApplicableIndexType(
                    current,
                    RequireInitializedType(NumberType, nameof(NumberType))))))
        {
            if (AstTools.IsElementAccessExpression(accessNode) &&
                AstTools.IsAssignmentTarget(accessNode) &&
                (objectType.ObjectFlags() & ObjectFlags.Mapped) != 0)
            {
                throw UnsupportedElementAccessFeature("readonly mapped-type assignment checks");
            }

            return type;
        }

        if (IsGenericObjectType(objectType))
        {
            string propertyName = GetPropertyNameFromIndex(indexType, accessNode);
            if (propertyName != AstTools.InternalSymbolNameMissing)
            {
                Symbol? property = GetConstituentProperty(objectType, propertyName);
                if (property is not null &&
                    (GetDeclarationModifierFlagsFromSymbol(property) &
                     ModifierFlags.NonPublicAccessibilityModifier) != 0)
                {
                    _ = Error(
                        accessNode,
                        DiagnosticMessages.PrivateOrProtectedMember0CannotBeAccessedOnATypeParameter,
                        propertyName);
                    return ErrorType!;
                }
            }
        }

        _ = Error(
            accessNode,
            DiagnosticMessages.Type0CannotBeUsedToIndexType1,
            TypeToStringForAccess(indexType),
            TypeToStringForAccess(objectType));
        return ErrorType!;
    }

    /// <summary>Returns the first property with the supplied name across distributed apparent constituents.</summary>
    private Symbol? GetConstituentProperty(Type objectType, string propertyName)
    {
        Type[] types = GetApparentType(objectType).Distributed() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            Symbol? prop = GetPropertyOfType(types[index], propertyName);
            if (prop is not null)
            {
                return prop;
            }
        }

        return null;
    }

    /// <summary>Ports <c>getIndexedAccessType</c>.</summary>
    internal Type GetIndexedAccessType(Type objectType, Type indexType) =>
        GetIndexedAccessTypeEx(objectType, indexType, AccessFlags.None, accessNode: null, alias: null);

    /// <summary>Ports <c>getIndexedAccessTypeEx</c>.</summary>
    internal Type GetIndexedAccessTypeEx(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode,
        TypeAlias? alias)
    {
        Type? result = GetIndexedAccessTypeOrUndefined(objectType, indexType, accessFlags, accessNode, alias);
        return result ?? (accessNode is not null
            ? RequireInitializedType(ErrorType, nameof(ErrorType))
            : RequireInitializedType(UnknownType, nameof(UnknownType)));
    }

    /// <summary>Builds the upstream cache key for a deferred indexed-access type.</summary>
    private static CacheHashKey GetIndexedAccessKey(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        builder.WriteType(objectType);
        builder.WriteType(indexType);
        builder.WriteUInt32((uint)accessFlags);
        builder.WriteAlias(alias);
        return builder.Hash();
    }

    /// <summary>Ports <c>getIndexedAccessTypeOrUndefined</c> with deferred interning and array/tuple support.</summary>
    internal Type? GetIndexedAccessTypeOrUndefined(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode,
        TypeAlias? alias)
    {
        if (ReferenceEquals(objectType, WildcardType) || ReferenceEquals(indexType, WildcardType))
        {
            return WildcardType;
        }

        objectType = GetReducedType(objectType);
        if (IsStringIndexSignatureOnlyType(objectType) &&
            (indexType.Flags() & TypeFlags.Nullable) == 0 &&
            IsTypeAssignableToKind(indexType, TypeFlags.String | TypeFlags.Number))
        {
            indexType = RequireInitializedType(StringType, nameof(StringType));
        }

        if (CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue &&
            (accessFlags & AccessFlags.ExpressionPosition) != 0)
        {
            accessFlags |= AccessFlags.IncludeUndefined;
        }

        if (ShouldDeferIndexedAccessType(objectType, indexType, accessNode))
        {
            if ((objectType.Flags() & TypeFlags.AnyOrUnknown) != 0)
            {
                return objectType;
            }

            AccessFlags persistentAccessFlags = accessFlags & AccessFlags.Persistent;
            CacheHashKey key = GetIndexedAccessKey(
                objectType,
                indexType,
                persistentAccessFlags,
                alias);
            _indexedAccessTypes ??= new Dictionary<CacheHashKey, Type>();
            if (!_indexedAccessTypes.TryGetValue(key, out Type? type))
            {
                type = NewIndexedAccessType(objectType, indexType, persistentAccessFlags);
                type.AliasValue = alias;
                _indexedAccessTypes[key] = type;
            }

            return type;
        }

        if (accessNode is null && (IsArrayType(objectType) || IsTupleType(objectType)))
        {
            return GetArrayLiteralElementTypeForIndex(objectType, indexType, accessFlags, accessNode);
        }

        if (IsTupleType(objectType))
        {
            Type? tupleResult = GetArrayLiteralElementTypeForIndex(objectType, indexType, accessFlags, accessNode);
            if (tupleResult is not null)
            {
                return tupleResult;
            }
        }

        Type apparentObjectType = GetReducedApparentType(objectType);
        if ((indexType.Flags() & TypeFlags.Union) != 0 &&
            (indexType.Flags() & TypeFlags.Boolean) == 0)
        {
            var propTypes = new List<Type>();
            bool wasMissingProp = false;
            Type[] constituents = indexType.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                Type? propType = GetPropertyTypeForIndexType(
                    objectType,
                    apparentObjectType,
                    constituents[index],
                    indexType,
                    accessNode,
                    accessFlags | (wasMissingProp ? AccessFlags.SuppressNoImplicitAnyError : AccessFlags.None));
                if (propType is not null)
                {
                    propTypes.Add(propType);
                }
                else if (accessNode is null)
                {
                    return null;
                }
                else
                {
                    wasMissingProp = true;
                }
            }

            if (wasMissingProp)
            {
                return null;
            }

            if ((accessFlags & AccessFlags.Writing) != 0)
            {
                return GetIntersectionTypeEx(propTypes.ToArray(), IntersectionFlags.None, alias);
            }

            return GetUnionTypeEx(propTypes.ToArray(), UnionReduction.Literal, alias, origin: null);
        }

        return GetPropertyTypeForIndexType(
            objectType,
            apparentObjectType,
            indexType,
            indexType,
            accessNode,
            accessFlags | AccessFlags.CacheSymbol | AccessFlags.ReportDeprecated);
    }

    /// <summary>Ports <c>getPropertyTypeForIndexType</c> for literal keys and index signatures.</summary>
    private Type? GetPropertyTypeForIndexType(
        Type originalObjectType,
        Type objectType,
        Type indexType,
        Type fullIndexType,
        Node? accessNode,
        AccessFlags accessFlags)
    {
        Node? accessExpression = accessNode is not null && accessNode.Kind == Kind.ElementAccessExpression
            ? accessNode
            : null;
        string propName = string.Empty;
        bool hasPropName = false;
        if (!(accessNode is not null && AstTools.IsPrivateIdentifier(accessNode)))
        {
            propName = GetPropertyNameFromIndex(indexType, accessNode);
            hasPropName = propName != AstTools.InternalSymbolNameMissing;
        }

        if (hasPropName)
        {
            if ((accessFlags & AccessFlags.Contextual) != 0)
            {
                throw UnsupportedElementAccessFeature("contextual indexed-access type lookup");
            }

            Symbol? prop = GetPropertyOfType(objectType, propName);
            if (prop is not null)
            {
                if ((accessFlags & AccessFlags.ReportDeprecated) != 0 &&
                    accessNode is not null &&
                    (prop.Declarations()?.Length ?? 0) != 0 &&
                    IsPossiblyDeprecated(prop))
                {
                    throw UnsupportedElementAccessFeature("deprecated indexed-access property suggestions");
                }

                if (accessExpression is not null)
                {
                    Node receiver = NodeAccessors.Expression(accessExpression)
                        ?? throw new InvalidOperationException("Element access expression has no receiver.");
                    MarkPropertyAsReferenced(
                        prop,
                        accessExpression,
                        IsSelfTypeAccess(receiver, objectType.SymbolValue));
                    if (IsAssignmentToReadonlyEntity(accessExpression, prop, GetAssignmentTargetKind(accessExpression)))
                    {
                        Node argument = NodeCasts.AsElementAccessExpression(accessExpression).ArgumentExpression
                            ?? throw new InvalidOperationException("Element access expression has no argument.");
                        _ = Error(
                            argument,
                            DiagnosticMessages.CannotAssignTo0BecauseItIsAReadOnlyProperty,
                            SymbolToString(prop));
                        return null;
                    }

                    if ((accessFlags & AccessFlags.CacheSymbol) != 0)
                    {
                        SymbolNodeLinks.Get(accessNode!).ResolvedSymbol = prop;
                    }

                    if (IsThisPropertyAccessInConstructor(accessExpression, prop))
                    {
                        return AutoType;
                    }
                }

                Type propType = (accessFlags & AccessFlags.Writing) != 0
                    ? GetWriteTypeOfSymbol(prop)
                    : GetTypeOfSymbol(prop);
                if (accessExpression is not null && GetAssignmentTargetKind(accessExpression) != AssignmentKind.Definite)
                {
                    return GetFlowTypeOfReference(accessExpression, propType);
                }

                if (accessNode is not null &&
                    accessNode.Kind == Kind.IndexedAccessType &&
                    ContainsMissingType(propType))
                {
                    return GetUnionType([propType, RequireInitializedType(UndefinedType, nameof(UndefinedType))]);
                }

                return propType;
            }

            if (EveryType(objectType, IsTupleType) && JsNumber.IsNumericLiteralName(propName))
            {
                Number index = JsNumber.FromString(propName);
                if (accessNode is not null &&
                    EveryType(objectType, type =>
                        (type.TargetTupleType()!.CombinedFlags & ElementFlags.Variable) == 0) &&
                    (accessFlags & AccessFlags.AllowMissing) == 0)
                {
                    Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                    if (IsTupleType(objectType))
                    {
                        if (index.Value < 0)
                        {
                            _ = Error(indexNode, DiagnosticMessages.ATupleTypeCannotBeIndexedWithANegativeValue);
                            return UndefinedType;
                        }

                        _ = Error(
                            indexNode,
                            DiagnosticMessages.TupleType0OfLength1HasNoElementAtIndex2,
                            TypeToStringForAccess(objectType),
                            GetTypeReferenceArity(objectType),
                            propName);
                    }
                    else
                    {
                        _ = Error(
                            indexNode,
                            DiagnosticMessages.Property0DoesNotExistOnType1,
                            propName,
                            TypeToStringForAccess(objectType));
                    }
                }

                if (index.Value >= 0)
                {
                    ErrorIfWritingToReadonlyIndex(
                        GetIndexInfoOfType(objectType, RequireInitializedType(NumberType, nameof(NumberType))),
                        objectType,
                        accessExpression);
                    return GetTupleElementTypeOutOfStartCount(
                        objectType,
                        index,
                        (accessFlags & AccessFlags.IncludeUndefined) != 0
                            ? RequireInitializedType(MissingType, nameof(MissingType))
                            : null);
                }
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

            IndexInfo? indexInfo = IsTupleType(objectType)
                ? null
                : GetApplicableIndexInfo(objectType, indexType) ??
                  GetIndexInfoOfType(objectType, RequireInitializedType(StringType, nameof(StringType)));
            if (indexInfo is not null)
            {
                if ((accessFlags & AccessFlags.NoIndexSignatures) != 0 &&
                    !ReferenceEquals(indexInfo.KeyTypeData, NumberType))
                {
                    if (accessExpression is not null)
                    {
                        if ((accessFlags & AccessFlags.Writing) != 0)
                        {
                            _ = Error(
                                accessExpression,
                                DiagnosticMessages.Type0IsGenericAndCanOnlyBeIndexedForReading,
                                TypeToStringForAccess(originalObjectType));
                        }
                        else
                        {
                            _ = Error(
                                accessExpression,
                                DiagnosticMessages.Type0CannotBeUsedToIndexType1,
                                TypeToStringForAccess(indexType),
                                TypeToStringForAccess(originalObjectType));
                        }
                    }

                    return null;
                }

                if (accessNode is not null &&
                    ReferenceEquals(indexInfo.KeyTypeData, StringType) &&
                    !IsTypeAssignableToKind(indexType, TypeFlags.String | TypeFlags.Number))
                {
                    Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                    _ = Error(
                        indexNode,
                        DiagnosticMessages.Type0CannotBeUsedAsAnIndexType,
                        TypeToStringForAccess(indexType));
                    Type valueType = indexInfo.ValueTypeData
                        ?? throw new InvalidOperationException("Index signature has no value type.");
                    return (accessFlags & AccessFlags.IncludeUndefined) != 0
                        ? GetUnionType([valueType, RequireInitializedType(MissingType, nameof(MissingType))])
                        : valueType;
                }

                ErrorIfWritingToReadonlyIndex(indexInfo, objectType, accessExpression);
                Type indexValueType = indexInfo.ValueTypeData
                    ?? throw new InvalidOperationException("Index signature has no value type.");
                if ((accessFlags & AccessFlags.IncludeUndefined) != 0 &&
                    !IsEnumIndexAccessExempt(objectType, indexType))
                {
                    return GetUnionType([
                        indexValueType,
                        RequireInitializedType(MissingType, nameof(MissingType)),
                    ]);
                }

                return indexValueType;
            }

            if ((indexType.Flags() & TypeFlags.Never) != 0)
            {
                return NeverType;
            }

            if (IsJSLiteralType(objectType))
            {
                return RequireInitializedType(AnyType, nameof(AnyType));
            }

            if (accessExpression is not null && !IsConstEnumObjectType(objectType))
            {
                if (IsObjectLiteralTypeForRelation(objectType))
                {
                    throw UnsupportedElementAccessFeature("object-literal indexed-access diagnostics");
                }

                if (ReferenceEquals(objectType.SymbolValue, GlobalThisSymbol) &&
                    hasPropName &&
                    GlobalThisSymbol!.Exports()?.Get(propName) is { } globalSymbol &&
                    (globalSymbol.Flags() & SymbolFlags.BlockScoped) != 0)
                {
                    _ = Error(
                        accessExpression,
                        DiagnosticMessages.Property0DoesNotExistOnType1,
                        propName,
                        TypeToStringForAccess(objectType));
                }
                else if (NoImplicitAny && (accessFlags & AccessFlags.SuppressNoImplicitAnyError) == 0)
                {
                    if (hasPropName && TypeHasStaticProperty(propName, objectType))
                    {
                        string typeName = TypeToStringForAccess(objectType);
                        Node argument = NodeCasts.AsElementAccessExpression(accessExpression).ArgumentExpression
                            ?? throw new InvalidOperationException("Element access expression has no argument.");
                        _ = Error(
                            accessExpression,
                            DiagnosticMessages.Property0DoesNotExistOnType1DidYouMeanToAccessTheStaticMember2Instead,
                            propName,
                            typeName,
                            typeName + "[" + SourceTextOfNode(argument) + "]");
                    }
                    else if (!IsTupleType(objectType) &&
                             GetIndexTypeOfType(
                                 objectType,
                                 RequireInitializedType(NumberType, nameof(NumberType))) is not null)
                    {
                        Node argument = NodeCasts.AsElementAccessExpression(accessExpression).ArgumentExpression
                            ?? throw new InvalidOperationException("Element access expression has no argument.");
                        _ = Error(
                            argument,
                            DiagnosticMessages.ElementImplicitlyHasAnAnyTypeBecauseIndexExpressionIsNotOfTypeNumber);
                    }
                    else
                    {
                        string suggestion = hasPropName
                            ? GetSuggestionForNonexistentProperty(propName, objectType)
                            : string.Empty;
                        if (suggestion.Length != 0)
                        {
                            Node argument = NodeCasts.AsElementAccessExpression(accessExpression).ArgumentExpression
                                ?? throw new InvalidOperationException("Element access expression has no argument.");
                            _ = Error(
                                argument,
                                DiagnosticMessages.Property0DoesNotExistOnType1DidYouMean2,
                                propName,
                                TypeToStringForAccess(objectType),
                                suggestion);
                        }
                        else
                        {
                            suggestion = GetSuggestionForNonexistentIndexSignature(objectType, accessExpression, indexType);
                            if (suggestion.Length != 0)
                            {
                                _ = Error(
                                    accessExpression,
                                    DiagnosticMessages.ElementImplicitlyHasAnAnyTypeBecauseType0HasNoIndexSignatureDidYouMeanToCall1,
                                    TypeToStringForAccess(objectType),
                                    suggestion);
                            }
                            else
                            {
                                Diagnostic? diagnostic;
                                if ((indexType.Flags() & TypeFlags.EnumLiteral) != 0)
                                {
                                    throw UnsupportedElementAccessFeature("enum-literal indexed-access diagnostics");
                                }

                                if ((indexType.Flags() & TypeFlags.UniqueESSymbol) != 0)
                                {
                                    throw UnsupportedElementAccessFeature("unique-symbol indexed-access diagnostics");
                                }

                                if ((indexType.Flags() & TypeFlags.StringLiteral) != 0)
                                {
                                    diagnostic = NewDiagnosticForNode(
                                        accessExpression,
                                        DiagnosticMessages.Property0DoesNotExistOnType1,
                                        GetStringLiteralValue(indexType),
                                        TypeToStringForAccess(objectType));
                                }
                                else if ((indexType.Flags() & TypeFlags.NumberLiteral) != 0)
                                {
                                    diagnostic = NewDiagnosticForNode(
                                        accessExpression,
                                        DiagnosticMessages.Property0DoesNotExistOnType1,
                                        GetNumberLiteralValue(indexType).ToString(),
                                        TypeToStringForAccess(objectType));
                                }
                                else if ((indexType.Flags() & (TypeFlags.Number | TypeFlags.String)) != 0)
                                {
                                    diagnostic = NewDiagnosticForNode(
                                        accessExpression,
                                        DiagnosticMessages.NoIndexSignatureWithAParameterOfType0WasFoundOnType1,
                                        TypeToStringForAccess(indexType),
                                        TypeToStringForAccess(objectType));
                                }
                                else
                                {
                                    throw UnsupportedElementAccessFeature("index-type diagnostic formatting");
                                }

                                _ = AddDiagnostic(NewDiagnosticChainForNode(
                                    diagnostic,
                                    accessExpression,
                                    DiagnosticMessages.ElementImplicitlyHasAnAnyTypeBecauseExpressionOfType0CanTBeUsedToIndexType1,
                                    TypeToStringForAccess(fullIndexType),
                                    TypeToStringForAccess(objectType)));
                            }
                        }
                    }
                }

                return null;
            }
        }

        if ((accessFlags & AccessFlags.AllowMissing) != 0 && IsObjectLiteralTypeForRelation(objectType))
        {
            return UndefinedType;
        }

        if (IsJSLiteralType(objectType))
        {
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        if (accessNode is not null)
        {
            Node indexNode = GetIndexNodeForAccessExpression(accessNode);
            if (indexNode.Kind != Kind.BigIntLiteral &&
                (indexType.Flags() & (TypeFlags.StringLiteral | TypeFlags.NumberLiteral)) != 0)
            {
                string literalValue = (indexType.Flags() & TypeFlags.StringLiteral) != 0
                    ? GetStringLiteralValue(indexType)
                    : GetNumberLiteralValue(indexType).ToString();
                _ = Error(
                    indexNode,
                    DiagnosticMessages.Property0DoesNotExistOnType1,
                    literalValue,
                    TypeToStringForAccess(objectType));
            }
            else if ((indexType.Flags() & (TypeFlags.String | TypeFlags.Number)) != 0)
            {
                _ = Error(
                    indexNode,
                    DiagnosticMessages.Type0HasNoMatchingIndexSignatureForType1,
                    TypeToStringForAccess(objectType),
                    TypeToStringForAccess(indexType));
            }
            else
            {
                string typeString = indexNode.Kind == Kind.BigIntLiteral
                    ? "bigint"
                    : TypeToStringForAccess(indexType);
                _ = Error(indexNode, DiagnosticMessages.Type0CannotBeUsedAsAnIndexType, typeString);
            }
        }

        if (IsTypeAny(indexType))
        {
            return indexType;
        }

        return null;
    }

    private string GetPropertyNameFromIndex(Type indexType, Node? accessNode)
    {
        if (IsTypeUsableAsPropertyName(indexType))
        {
            return GetPropertyNameFromType(indexType);
        }

        if (accessNode is not null && AstTools.IsPropertyName(accessNode))
        {
            return AstTools.GetPropertyNameForPropertyNameNode(accessNode);
        }

        return AstTools.InternalSymbolNameMissing;
    }

    private bool IsStringIndexSignatureOnlyType(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0 &&
            (type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) == 0 &&
            !IsGenericMappedTypeForIndexedAccess(type) &&
            GetPropertyCountOfType(type) == 0 &&
            (GetIndexInfosOfType(type)?.Length ?? 0) == 1 &&
            GetIndexInfoOfType(type, RequireInitializedType(StringType, nameof(StringType))) is not null)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsStringIndexSignatureOnlyType(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private bool ShouldDeferIndexedAccessType(Type objectType, Type indexType, Node? accessNode)
    {
        if (IsGenericIndexTypeForIndexedAccess(indexType))
        {
            return true;
        }

        if (accessNode is not null && accessNode.Kind != Kind.IndexedAccessType)
        {
            return IsGenericTupleType(objectType) &&
                   !IndexTypeLessThan(indexType, GetTotalFixedElementCount(objectType.TargetTupleType()!));
        }

        return (IsGenericObjectType(objectType) &&
                !(IsTupleType(objectType) &&
                  IndexTypeLessThan(indexType, GetTotalFixedElementCount(objectType.TargetTupleType()!)))) ||
               IsGenericReducibleType(objectType);
    }

    private static bool IndexTypeLessThan(Type indexType, int limit)
    {
        static bool LessThan(Type type, int fixedLimit)
        {
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                Type[] types = type.Types() ?? [];
                for (int index = 0; index < types.Length; index++)
                {
                    if (!LessThan(types[index], fixedLimit))
                    {
                        return false;
                    }
                }

                return true;
            }

            if ((type.Flags() & TypeFlags.StringOrNumberLiteral) != 0)
            {
                string propertyName = GetPropertyNameFromType(type);
                if (JsNumber.IsNumericLiteralName(propertyName))
                {
                    double index = JsNumber.FromString(propertyName).Value;
                    return index >= 0 && index < fixedLimit;
                }
            }

            return false;
        }

        return LessThan(indexType, limit);
    }

    private string GetSuggestionForNonexistentProperty(string name, Type containingType)
    {
        Symbol? symbol = GetSpellingSuggestionForName(
            name,
            GetPropertiesOfType(containingType) ?? [],
            SymbolFlags.Value);
        return symbol?.Name() ?? string.Empty;
    }

    private bool IsJSLiteralType(Type type)
    {
        if (NoImplicitAny)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.JSLiteral) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            return EveryType(type, IsJSLiteralType);
        }

        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsJSLiteralType(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((type.Flags() & TypeFlags.Instantiable) != 0)
        {
            Type? constraint = GetResolvedBaseConstraint(type, null);
            return constraint is not null &&
                   !ReferenceEquals(constraint, type) &&
                   IsJSLiteralType(constraint);
        }

        return false;
    }

    private string GetSuggestionForNonexistentIndexSignature(Type objectType, Node expr, Type keyedType)
    {
        _ = expr;
        _ = keyedType;
        if (IsTupleType(objectType))
        {
            return string.Empty;
        }

        if (GetPropertyOfObjectType(objectType, "get") is not null ||
            GetPropertyOfObjectType(objectType, "set") is not null)
        {
            throw UnsupportedElementAccessFeature("get/set index-signature suggestions");
        }

        return string.Empty;
    }

    private static Node GetIndexNodeForAccessExpression(Node accessNode)
    {
        return accessNode.Kind switch
        {
            Kind.ElementAccessExpression => NodeCasts.AsElementAccessExpression(accessNode).ArgumentExpression
                ?? throw new InvalidOperationException("Element access expression has no argument."),
            Kind.IndexedAccessType => NodeCasts.AsIndexedAccessTypeNode(accessNode).IndexType
                ?? throw new InvalidOperationException("Indexed access type has no index type."),
            Kind.ComputedPropertyName => NodeCasts.AsComputedPropertyName(accessNode).Expression
                ?? throw new InvalidOperationException("Computed property name has no expression."),
            _ => accessNode,
        };
    }

    private Type? GetArrayLiteralElementTypeForIndex(
        Type objectType,
        Type indexType,
        AccessFlags accessFlags,
        Node? accessNode)
    {
        if ((indexType.Flags() & TypeFlags.Union) != 0 &&
            (indexType.Flags() & TypeFlags.Boolean) == 0)
        {
            Type[] indexTypes = indexType.Types() ?? [];
            var propertyTypes = new Type[indexTypes.Length];
            for (int index = 0; index < indexTypes.Length; index++)
            {
                Type? propertyType = GetArrayLiteralElementTypeForIndex(
                    objectType,
                    indexTypes[index],
                    accessFlags,
                    accessNode);
                if (propertyType is null)
                {
                    return null;
                }

                propertyTypes[index] = propertyType;
            }

            return GetUnionTypeEx(propertyTypes, UnionReduction.Literal, alias: null, origin: null);
        }

        if (IsTupleType(objectType))
        {
            TupleType tuple = objectType.TargetTupleType()!;
            if (TryGetArrayLiteralIndexValue(indexType, out JsNumber? numericIndex))
            {
                if (numericIndex is null)
                {
                    return null;
                }

                double value = numericIndex.Value;
                int tupleIndex = (int)value;
                Type[] typeArguments = GetTypeArguments(objectType) ?? [];
                if (value == tupleIndex && tupleIndex >= 0 && tupleIndex < typeArguments.Length)
                {
                    if (accessNode is not null &&
                        tuple.Readonly &&
                        (AstTools.IsAssignmentTarget(accessNode) || IsDeleteTarget(accessNode)))
                    {
                        Node argument = NodeCasts.AsElementAccessExpression(accessNode).ArgumentExpression
                            ?? throw new InvalidOperationException("Element access expression has no argument.");
                        _ = Error(
                            argument,
                            DiagnosticMessages.CannotAssignTo0BecauseItIsAReadOnlyProperty,
                            GetArrayLiteralIndexPropertyName(indexType) ?? numericIndex.ToString());
                        return ErrorType!;
                    }

                    return typeArguments[tupleIndex];
                }

                bool isFixedTuple = (tuple.CombinedFlags & ElementFlags.Variable) == 0;
                if (value < 0)
                {
                    if (accessNode is not null && isFixedTuple && (accessFlags & AccessFlags.AllowMissing) == 0)
                    {
                        Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                        _ = Error(indexNode, DiagnosticMessages.ATupleTypeCannotBeIndexedWithANegativeValue);
                        return UndefinedType;
                    }

                    return null;
                }

                if (accessNode is not null && isFixedTuple && (accessFlags & AccessFlags.AllowMissing) == 0)
                {
                    Node indexNode = GetIndexNodeForAccessExpression(accessNode);
                    _ = Error(
                        indexNode,
                        DiagnosticMessages.TupleType0OfLength1HasNoElementAtIndex2,
                        TypeToStringForAccess(objectType),
                        GetTypeReferenceArity(objectType),
                        GetArrayLiteralIndexPropertyName(indexType) ?? numericIndex.ToString());
                }

                if (value == tupleIndex && tupleIndex >= 0)
                {
                    return GetTupleElementTypeOutOfStartCount(
                        objectType,
                        numericIndex.Value,
                        (accessFlags & AccessFlags.IncludeUndefined) != 0
                            ? RequireInitializedType(MissingType, nameof(MissingType))
                            : null);
                }

                return null;
            }

            string? indexPropertyName = GetArrayLiteralIndexPropertyName(indexType);
            if (indexPropertyName == "length")
            {
                Symbol? lengthSymbol = tuple.DeclaredMembers?.Get("length");
                if (lengthSymbol is not null)
                {
                    return GetTypeOfSymbol(lengthSymbol);
                }
            }

            if (ReferenceEquals(indexType, NumberType) ||
                ((indexType.Flags() & TypeFlags.NumberLike) != 0 &&
                 (indexType.Flags() & TypeFlags.NumberLiteral) == 0))
            {
                if (accessNode is not null &&
                    tuple.Readonly &&
                    (AstTools.IsAssignmentTarget(accessNode) || IsDeleteTarget(accessNode)))
                {
                    _ = Error(
                        accessNode,
                        DiagnosticMessages.IndexSignatureInType0OnlyPermitsReading,
                        TypeToStringForAccess(objectType));
                    return ErrorType!;
                }

                Type? elementType = GetElementTypeOfSliceOfTupleType(
                    objectType,
                    index: 0,
                    endSkipCount: 0,
                    writing: false,
                    noReductions: false);
                return elementType is null
                    ? null
                    : IncludeUndefinedInIndexedAccess(elementType, accessFlags);
            }
        }
        else if (IsArrayType(objectType))
        {
            if (ReferenceEquals(indexType, NumberType) ||
                (indexType.Flags() & TypeFlags.NumberLike) != 0 ||
                (TryGetArrayLiteralIndexValue(indexType, out JsNumber? _) &&
                 (indexType.Flags() & (TypeFlags.NumberLiteral | TypeFlags.StringLiteral)) != 0 &&
                 GetArrayLiteralIndexPropertyName(indexType) is not null))
            {
                Type[] typeArguments = GetTypeArguments(objectType) ?? [];
                if (typeArguments.Length != 0)
                {
                    return IncludeUndefinedInIndexedAccess(typeArguments[0], accessFlags);
                }
            }
        }

        string? propertyName = GetArrayLiteralIndexPropertyName(indexType);
        if (propertyName is not null)
        {
            Symbol? property = GetPropertyOfType(objectType, propertyName);
            if (property is not null)
            {
                return IncludeUndefinedInIndexedAccess(GetTypeOfSymbol(property), accessFlags);
            }
        }

        if (IsTupleType(objectType))
        {
            return null;
        }

        IndexInfo? indexInfo = GetApplicableIndexInfo(objectType, indexType);
        return indexInfo is null
            ? null
            : IncludeUndefinedInIndexedAccess(indexInfo.ValueTypeData!, accessFlags);
    }

    private Type IncludeUndefinedInIndexedAccess(Type type, AccessFlags accessFlags)
    {
        if ((accessFlags & AccessFlags.IncludeUndefined) == 0)
        {
            return type;
        }

        return GetUnionTypeEx(
            [type, RequireInitializedType(MissingType, nameof(MissingType))],
            UnionReduction.Subtype,
            alias: null,
            origin: null);
    }

    private static bool TryGetArrayLiteralIndexValue(Type indexType, out JsNumber? value)
    {
        value = null;
        if ((indexType.Flags() & TypeFlags.NumberLiteral) != 0 &&
            indexType.AsLiteralType().ValueData is JsNumber number)
        {
            value = number;
            return true;
        }

        if ((indexType.Flags() & TypeFlags.StringLiteral) != 0 &&
            indexType.AsLiteralType().ValueData is string text &&
            JsNumber.IsNumericLiteralName(text))
        {
            value = JsNumber.FromString(text);
            return true;
        }

        return false;
    }

    private static string? GetArrayLiteralIndexPropertyName(Type indexType)
    {
        if ((indexType.Flags() & TypeFlags.StringLiteral) != 0 &&
            indexType.AsLiteralType().ValueData is string text)
        {
            return text;
        }

        if ((indexType.Flags() & TypeFlags.NumberLiteral) != 0 &&
            indexType.AsLiteralType().ValueData is JsNumber number)
        {
            return number.ToString();
        }

        return null;
    }

    /// <summary>Exempts enum-object self-indexing from unchecked indexed-access undefined insertion.</summary>
    private bool IsEnumIndexAccessExempt(Type objectType, Type indexType)
    {
        Symbol? objectSymbol = objectType.SymbolValue;
        Symbol? indexSymbol = indexType.SymbolValue;
        return objectSymbol is not null &&
               (objectSymbol.Flags() & (SymbolFlags.RegularEnum | SymbolFlags.ConstEnum)) != 0 &&
               indexSymbol is not null &&
               (indexType.Flags() & TypeFlags.EnumLiteral) != 0 &&
               ReferenceEquals(GetParentOfSymbolForIndexedAccess(indexSymbol), objectSymbol);
    }

    /// <summary>Returns the merged late-bound parent symbol used by enum self-index checks.</summary>
    private Symbol? GetParentOfSymbolForIndexedAccess(Symbol symbol)
    {
        Symbol? parent = symbol.Parent();
        return parent is null ? null : GetMergedSymbol(GetLateBoundSymbol(parent));
    }

    private void ErrorIfWritingToReadonlyIndex(IndexInfo? indexInfo, Type objectType, Node? accessExpression)
    {
        if (indexInfo is not null &&
            indexInfo.IsReadonlyData &&
            accessExpression is not null &&
            (AstTools.IsAssignmentTarget(accessExpression) || IsDeleteTarget(accessExpression)))
        {
            _ = Error(
                accessExpression,
                DiagnosticMessages.IndexSignatureInType0OnlyPermitsReading,
                TypeToStringForAccess(objectType));
        }
    }

    private static string SourceTextOfNode(Node node)
    {
        SourceFile file = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Node is not parented to a source file.");
        byte[] utf8 = Encoding.UTF8.GetBytes(file.Text);
        return Encoding.UTF8.GetString(utf8, node.Pos(), node.End() - node.Pos());
    }

    private static NotSupportedException UnsupportedElementAccessFeature(string feature) =>
        new($"Checker/PropertyAccess feature '{feature}' is outside the ported slice.");
}
