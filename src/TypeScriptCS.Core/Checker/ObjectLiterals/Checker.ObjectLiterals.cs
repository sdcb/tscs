// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkObjectLiteral, checkPropertyAssignment, checkShorthandPropertyAssignment,
// checkObjectLiteralMethod, checkExpressionForMutableLocation, hasDefaultValue,
// getApparentTypeOfContextualType, getContextualTypeForObjectLiteralElement,
// pushCachedContextualType, instantiateContextualType) and grammarchecks.go
// (checkGrammarObjectLiteralExpression).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported object-literal type construction, property and
// shorthand initialization checking, contextual property typing, freshness flags,
// spread composition, and literal grammar checks. Unported method/accessor,
// inference-site, and union-discriminant branches fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using TypeScriptCS.Scanner;
using AstApi = TypeScriptCS.Ast.Ast;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports upstream <c>checkObjectLiteral</c> over bound object-literal AST nodes.</summary>
    internal Type CheckObjectLiteral(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        ObjectLiteralExpression literal = NodeCasts.AsObjectLiteralExpression(node);
        InitializeObjectLiteralTypes();
        Node[] properties = literal.Properties?.Nodes ?? [];
        Symbol? objectSymbol = GetSymbolOfDeclaration(node);

        // Expando object literals have empty properties but filled exports.
        if (properties.Length == 0 &&
            objectSymbol?.Exports() is { } expandoExports && expandoExports.Len() != 0)
        {
            Type result = NewAnonymousType(objectSymbol, expandoExports, null, null, null);
            if (AstApi.IsInJSFile(node) && !IsJsonFile(node))
            {
                result.ObjectFlagsValue |= ObjectFlags.JSLiteral;
            }

            return result;
        }

        bool inDestructuringPattern = AstApi.IsAssignmentTarget(node);
        _ = CheckGrammarObjectLiteralExpression(literal, inDestructuringPattern);

        SymbolTable? allPropertiesTable = StrictNullChecks ? SymbolTable.NewSymbolTable() : null;
        SymbolTable propertiesTable = SymbolTable.NewSymbolTable();
        var propertiesArray = new List<Symbol>();
        Type spread = RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));

        PushCachedContextualType(node);
        bool poppedContextualType = false;
        try
        {
            Type? contextualType = GetApparentTypeOfContextualType(node, ContextFlags.None);
            bool contextualTypeHasPattern = false;
            if (contextualType is not null &&
                PatternForType is not null &&
                PatternForType.TryGetValue(contextualType, out Node? pattern) &&
                pattern.Kind is Kind.ObjectBindingPattern or Kind.ObjectLiteralExpression)
            {
                contextualTypeHasPattern = true;
            }

            bool inConstContext = IsConstContext(node);
            CheckFlags checkFlags = inConstContext ? CheckFlags.Readonly : CheckFlags.None;
            ObjectFlags objectFlags = ObjectFlags.FreshLiteral;
            bool patternWithComputedProperties = false;
            bool hasComputedStringProperty = false;
            bool hasComputedNumberProperty = false;
            bool hasComputedSymbolProperty = false;

            // Spreads may exit early; computed names are still checked up front.
            for (int index = 0; index < properties.Length; index++)
            {
                Node? name = NodeAccessors.Name(properties[index]);
                if (name is { Kind: Kind.ComputedPropertyName })
                {
                    _ = CheckComputedPropertyName(name);
                }
            }

            int offset = 0;
            Type CreateObjectLiteralType()
            {
                var indexInfos = new List<IndexInfo>();
                bool isReadOnly = IsConstContext(node);
                Symbol[] segment = propertiesArray.GetRange(
                    offset,
                    propertiesArray.Count - offset).ToArray();
                if (hasComputedStringProperty)
                {
                    indexInfos.Add(GetObjectLiteralIndexInfo(
                        isReadOnly,
                        segment,
                        RequireInitializedType(StringType, nameof(StringType))));
                }

                if (hasComputedNumberProperty)
                {
                    indexInfos.Add(GetObjectLiteralIndexInfo(
                        isReadOnly,
                        segment,
                        RequireInitializedType(NumberType, nameof(NumberType))));
                }

                if (hasComputedSymbolProperty)
                {
                    indexInfos.Add(GetObjectLiteralIndexInfo(
                        isReadOnly,
                        segment,
                        RequireInitializedType(ESSymbolType, nameof(ESSymbolType))));
                }

                Type result = NewAnonymousType(
                    objectSymbol,
                    propertiesTable,
                    null,
                    null,
                    indexInfos.Count == 0 ? null : indexInfos.ToArray());
                result.ObjectFlagsValue |= objectFlags |
                                           ObjectFlags.ObjectLiteral |
                                           ObjectFlags.ContainsObjectOrArrayLiteral;
                if (contextualType is null && AstApi.IsInJSFile(node) && !IsJsonFile(node))
                {
                    result.ObjectFlagsValue |= ObjectFlags.JSLiteral;
                }

                if (patternWithComputedProperties)
                {
                    result.ObjectFlagsValue |= ObjectFlags.ObjectLiteralPatternWithComputedProperties;
                }

                if (inDestructuringPattern)
                {
                    PatternForType![result] = node;
                }

                return result;
            }

            for (int memberIndex = 0; memberIndex < properties.Length; memberIndex++)
            {
                Node memberDeclaration = properties[memberIndex];
                Symbol? declarationSymbol = GetSymbolOfDeclaration(memberDeclaration);
                Node? memberNameNode = NodeAccessors.Name(memberDeclaration);
                Type? computedNameType = null;
                if (memberNameNode is { Kind: Kind.ComputedPropertyName })
                {
                    computedNameType = CheckComputedPropertyName(memberNameNode);
                }

                if (AstApi.IsPropertyAssignment(memberDeclaration) ||
                    AstApi.IsShorthandPropertyAssignment(memberDeclaration) ||
                    AstApi.IsObjectLiteralMethod(memberDeclaration))
                {
                    Symbol originalMember = declarationSymbol
                        ?? throw new InvalidOperationException(
                            "Object-literal property has no bound declaration symbol.");
                    Type memberType = memberDeclaration.Kind switch
                    {
                        Kind.PropertyAssignment => CheckPropertyAssignment(memberDeclaration, checkMode),
                        Kind.ShorthandPropertyAssignment => CheckShorthandPropertyAssignment(
                            memberDeclaration,
                            inDestructuringPattern,
                            checkMode),
                        _ => CheckObjectLiteralMethod(memberDeclaration, checkMode),
                    };
                    objectFlags |= memberType.ObjectFlags() & ObjectFlags.PropagatingFlags;

                    Type? nameType = null;
                    if (computedNameType is not null &&
                        IsTypeUsableAsPropertyNameForObjectLiteral(computedNameType))
                    {
                        nameType = computedNameType;
                    }

                    Symbol property = nameType is not null
                        ? NewSymbolEx(
                            SymbolFlags.Property | originalMember.Flags(),
                            GetPropertyNameFromType(nameType),
                            checkFlags | CheckFlags.Late)
                        : NewSymbolEx(
                            SymbolFlags.Property | originalMember.Flags(),
                            originalMember.Name(),
                            checkFlags);
                    ValueSymbolLinks links = ValueSymbolLinks.Get(property);
                    if (nameType is not null)
                    {
                        links.SetNameType(this, nameType);
                    }

                    if (inDestructuringPattern && HasDefaultValue(memberDeclaration))
                    {
                        property.SetFlags(property.Flags() | SymbolFlags.Optional);
                    }
                    else if (contextualType is not null &&
                             contextualTypeHasPattern &&
                             (contextualType.ObjectFlags() &
                              ObjectFlags.ObjectLiteralPatternWithComputedProperties) == 0)
                    {
                        Symbol? impliedProperty = GetPropertyOfType(contextualType, originalMember.Name());
                        if (impliedProperty is not null)
                        {
                            property.SetFlags(
                                property.Flags() |
                                (impliedProperty.Flags() & SymbolFlags.Optional));
                        }
                        else if (GetIndexInfoOfType(
                                     contextualType,
                                     RequireInitializedType(StringType, nameof(StringType))) is null)
                        {
                            _ = Error(
                                memberNameNode,
                                DiagnosticMessages.ObjectLiteralMayOnlySpecifyKnownPropertiesAnd0DoesNotExistInType1,
                                SymbolToString(originalMember),
                                TypeToString(contextualType));
                        }
                    }

                    property.SetDeclarations(originalMember.Declarations());
                    property.SetParent(originalMember.Parent());
                    property.SetValueDeclaration(originalMember.ValueDeclaration());
                    links.ResolvedType = memberType;
                    links.Target = originalMember;
                    originalMember = property;
                    allPropertiesTable?.Set(property.Name(), property);

                    if (contextualType is not null &&
                        (checkMode & CheckMode.Inferential) != 0 &&
                        (checkMode & CheckMode.SkipContextSensitive) == 0 &&
                        (memberDeclaration.Kind is Kind.PropertyAssignment or Kind.MethodDeclaration) &&
                        IsContextSensitive(memberDeclaration))
                    {
                        throw new NotSupportedException(
                            "Object-literal inference sites require the checker inference-context slice.");
                    }

                    if (computedNameType is not null &&
                        (computedNameType.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) == 0)
                    {
                        Type stringNumberSymbolType = GetStringNumberSymbolTypeForObjectLiteral();
                        if (IsTypeAssignableTo(computedNameType, stringNumberSymbolType))
                        {
                            if (IsTypeAssignableTo(
                                    computedNameType,
                                    RequireInitializedType(NumberType, nameof(NumberType))))
                            {
                                hasComputedNumberProperty = true;
                            }
                            else if (IsTypeAssignableTo(
                                         computedNameType,
                                         RequireInitializedType(ESSymbolType, nameof(ESSymbolType))))
                            {
                                hasComputedSymbolProperty = true;
                            }
                            else
                            {
                                hasComputedStringProperty = true;
                            }

                            if (inDestructuringPattern)
                            {
                                patternWithComputedProperties = true;
                            }
                        }
                    }
                    else
                    {
                        propertiesTable.Set(originalMember.Name(), originalMember);
                    }

                    propertiesArray.Add(originalMember);
                    continue;
                }

                if (memberDeclaration.Kind == Kind.SpreadAssignment)
                {
                    if (propertiesArray.Count != 0)
                    {
                        spread = GetSpreadType(
                            spread,
                            CreateObjectLiteralType(),
                            objectSymbol,
                            objectFlags,
                            inConstContext);
                        propertiesArray.Clear();
                        propertiesTable = SymbolTable.NewSymbolTable();
                        hasComputedStringProperty = false;
                        hasComputedNumberProperty = false;
                        hasComputedSymbolProperty = false;
                    }

                    SpreadAssignment spreadAssignment = NodeCasts.AsSpreadAssignment(memberDeclaration);
                    Node spreadExpression = spreadAssignment.Expression
                        ?? throw new InvalidOperationException("Spread assignment has no expression.");
                    Type spreadType = GetReducedType(
                        CheckExpressionForObjectLiteralSlice(
                            spreadExpression,
                            checkMode & CheckMode.Inferential));
                    if (IsValidSpreadType(spreadType))
                    {
                        Type mergedType = TryMergeUnionOfObjectTypeAndEmptyObject(
                            spreadType,
                            inConstContext);
                        if (allPropertiesTable is not null)
                        {
                            CheckSpreadPropOverrides(mergedType, allPropertiesTable, memberDeclaration);
                        }

                        offset = propertiesArray.Count;
                        if (IsErrorType(spread))
                        {
                            continue;
                        }

                        spread = GetSpreadType(
                            spread,
                            mergedType,
                            objectSymbol,
                            objectFlags,
                            inConstContext);
                    }
                    else
                    {
                        _ = Error(
                            memberDeclaration,
                            DiagnosticMessages.SpreadTypesMayOnlyBeCreatedFromObjectTypes);
                        spread = RequireInitializedType(ErrorType, nameof(ErrorType));
                    }

                    continue;
                }

                if (memberDeclaration.Kind is Kind.GetAccessor or Kind.SetAccessor)
                {
                    throw new NotSupportedException(
                        "Object-literal accessor checking requires the deferred accessor checker slice.");
                }

                throw new InvalidOperationException(
                    "Unexpected object-literal element kind '" + memberDeclaration.KindString() + "'.");
            }

            PopContextualType();
            poppedContextualType = true;

            if (IsErrorType(spread))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (!ReferenceEquals(spread, EmptyObjectType))
            {
                if (propertiesArray.Count != 0)
                {
                    spread = GetSpreadType(
                        spread,
                        CreateObjectLiteralType(),
                        objectSymbol,
                        objectFlags,
                        inConstContext);
                    propertiesArray.Clear();
                    propertiesTable = SymbolTable.NewSymbolTable();
                    hasComputedStringProperty = false;
                    hasComputedNumberProperty = false;
                }

                return MapType(spread, type =>
                        ReferenceEquals(type, EmptyObjectType) ? CreateObjectLiteralType() : type)
                    ?? throw new InvalidOperationException("Object-literal spread mapping returned null.");
            }

            return CreateObjectLiteralType();
        }
        finally
        {
            if (!poppedContextualType)
            {
                PopContextualType();
            }
        }
    }

    /// <summary>Ports upstream <c>checkPropertyAssignment</c>.</summary>
    internal Type CheckPropertyAssignment(Node node, CheckMode checkMode)
    {
        PropertyAssignment assignment = NodeCasts.AsPropertyAssignment(node);
        if (assignment.Name is { Kind: Kind.ComputedPropertyName } name)
        {
            _ = CheckComputedPropertyName(name);
        }

        Node initializer = assignment.Initializer
            ?? throw new InvalidOperationException("Property assignment has no initializer.");
        Type initializerType = CheckExpressionForMutableLocation(initializer, checkMode);
        if (assignment.Type is not null)
        {
            Type targetType = GetTypeFromTypeNode(assignment.Type);
            _ = CheckTypeAssignableToAndOptionallyElaborate(
                initializerType,
                targetType,
                node,
                initializer,
                null,
                null);
            return targetType;
        }

        return initializerType;
    }

    /// <summary>Ports upstream <c>checkShorthandPropertyAssignment</c>.</summary>
    internal Type CheckShorthandPropertyAssignment(
        Node node,
        bool inDestructuringPattern,
        CheckMode checkMode)
    {
        ShorthandPropertyAssignment shorthand = NodeCasts.AsShorthandPropertyAssignment(node);
        Node? expression = !inDestructuringPattern ? shorthand.ObjectAssignmentInitializer : null;
        expression ??= shorthand.Name
            ?? throw new InvalidOperationException("Shorthand property assignment has no name.");
        Type expressionType = CheckExpressionForMutableLocation(expression, checkMode);
        if (shorthand.Type is not null)
        {
            Type targetType = GetTypeFromTypeNode(shorthand.Type);
            _ = CheckTypeAssignableToAndOptionallyElaborate(
                expressionType,
                targetType,
                node,
                expression,
                null,
                null);
            return targetType;
        }

        return expressionType;
    }

    /// <summary>Ports the supported prefix of <c>checkObjectLiteralMethod</c> and rejects function checking.</summary>
    internal Type CheckObjectLiteralMethod(Node node, CheckMode checkMode)
    {
        _ = checkMode;
        _ = CheckGrammarMethod(node);
        if (NodeAccessors.Name(node) is { Kind: Kind.ComputedPropertyName } name)
        {
            _ = CheckComputedPropertyName(name);
        }

        throw new NotSupportedException(
            "Object-literal method checking requires the function-expression checker slice.");
    }

    /// <summary>Ports upstream <c>checkExpressionForMutableLocation</c> for supported expressions.</summary>
    internal Type CheckExpressionForMutableLocation(Node node, CheckMode checkMode)
    {
        Type type = CheckExpressionForObjectLiteralSlice(node, checkMode);
        if (IsConstContext(node))
        {
            return GetRegularTypeOfLiteralType(type)
                ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
        }

        if (IsTypeAssertionForObjectLiteral(node))
        {
            return type;
        }

        Type? contextualType = InstantiateContextualTypeForObjectLiteral(
            GetContextualTypeForMutableLocation(node),
            node,
            ContextFlags.None);
        return GetWidenedLiteralLikeTypeForObjectLiteral(type, contextualType);
    }

    private Type CheckExpressionForObjectLiteralSlice(Node node, CheckMode checkMode)
    {
        if (node.Kind == Kind.ObjectLiteralExpression)
        {
            return CheckObjectLiteral(node, checkMode);
        }

        if (node.Kind == Kind.ParenthesizedExpression)
        {
            Node inner = NodeCasts.AsParenthesizedExpression(node).Expression
                ?? throw new InvalidOperationException("Parenthesized expression has no expression.");
            Node unwrapped = inner;
            while (unwrapped.Kind == Kind.ParenthesizedExpression)
            {
                unwrapped = NodeCasts.AsParenthesizedExpression(unwrapped).Expression
                    ?? throw new InvalidOperationException("Parenthesized expression has no expression.");
            }

            if (unwrapped.Kind == Kind.ObjectLiteralExpression)
            {
                return CheckExpressionForObjectLiteralSlice(inner, checkMode);
            }
        }

        return CheckExpressionEx(node, checkMode);
    }

    private static bool IsTypeAssertionForObjectLiteral(Node node) =>
        AstApi.SkipParentheses(node).Kind is Kind.AsExpression or Kind.TypeAssertionExpression;

    /// <summary>
    /// Ports <c>getWidenedLiteralLikeTypeForContextualType</c> for mutable object-literal
    /// positions, mapping union constituents through the available literal-widening slice.
    /// </summary>
    private Type GetWidenedLiteralLikeTypeForObjectLiteral(Type type, Type? contextualType)
    {
        if (!IsLiteralOfContextualType(type, contextualType))
        {
            type = MapType(type, GetWidenedLiteralType)
                ?? throw new InvalidOperationException(
                    "Object-literal literal widening mapping returned null.");
            type = MapType(type, GetWidenedUniqueESSymbolType)
                ?? throw new InvalidOperationException(
                    "Object-literal symbol widening mapping returned null.");
        }

        return GetRegularTypeOfLiteralTypeForContext(type);
    }

    /// <summary>Returns whether an AST node carries a binding, assignment, or initializer default.</summary>
    internal static bool HasDefaultValue(Node node)
    {
        return node.Kind switch
        {
            Kind.BindingElement => NodeAccessors.Initializer(node) is not null,
            Kind.PropertyAssignment => NodeAccessors.Initializer(node) is { } initializer &&
                                       HasDefaultValue(initializer),
            Kind.ShorthandPropertyAssignment =>
                ((ShorthandPropertyAssignment)node).ObjectAssignmentInitializer is not null,
            Kind.BinaryExpression =>
                ((BinaryExpression)node).OperatorToken is { Kind: Kind.EqualsToken },
            _ => false,
        };
    }

    private Type GetStringNumberSymbolTypeForObjectLiteral()
    {
        StringNumberSymbolType ??= GetUnionType(
        [
            RequireInitializedType(StringType, nameof(StringType)),
            RequireInitializedType(NumberType, nameof(NumberType)),
            RequireInitializedType(ESSymbolType, nameof(ESSymbolType)),
        ]);
        return StringNumberSymbolType;
    }

    private void PushCachedContextualType(Node node) =>
        PushContextualType(node, GetContextualTypeForObjectLiteralNode(node), isCache: true);

    /// <summary>Returns the apparent contextual type for object-literal element checking.</summary>
    internal Type? GetApparentTypeOfContextualType(Node node, ContextFlags contextFlags)
    {
        Type? contextualType;
        if (AstApi.IsObjectLiteralMethod(node))
        {
            throw new NotSupportedException(
                "Object-literal method contextual typing requires the function checker slice.");
        }

        contextualType = GetContextualTypeForObjectLiteralNode(node);
        Type? instantiatedType = InstantiateContextualTypeForObjectLiteral(
            contextualType,
            node,
            contextFlags);
        if (instantiatedType is null ||
            ((contextFlags & ContextFlags.NoConstraints) != 0 &&
             (instantiatedType.Flags() & TypeFlags.TypeVariable) != 0))
        {
            return null;
        }

        Type apparentType = MapTypeEx(
                instantiatedType,
                type => (type.ObjectFlags() & ObjectFlags.Mapped) != 0
                    ? type
                    : GetApparentType(type),
                noReductions: true)
            ?? throw new InvalidOperationException("Contextual apparent-type mapping returned null.");
        if ((apparentType.Flags() & TypeFlags.Union) != 0 &&
            node.Kind == Kind.ObjectLiteralExpression)
        {
            throw new NotSupportedException(
                "Discriminated object-literal contextual types require the union-discriminant slice.");
        }

        return apparentType;
    }

    private Type? InstantiateContextualTypeForObjectLiteral(
        Type? contextualType,
        Node node,
        ContextFlags contextFlags)
    {
        _ = node;
        _ = contextFlags;
        if (contextualType is not null &&
            MaybeTypeOfKind(contextualType, TypeFlags.Instantiable))
        {
            // The inference-context slice is not present on this worktree. Upstream returns the
            // original contextual type when no inference context exists for the expression.
            return contextualType;
        }

        return contextualType;
    }

    private Type? GetContextualTypeForObjectLiteralNode(Node node)
    {
        Type? contextualType = GetContextualType(node);
        if (contextualType is not null)
        {
            return contextualType;
        }

        Node outer = node;
        while (outer.Parent is { } parent &&
               parent.Kind is Kind.ParenthesizedExpression or Kind.NonNullExpression)
        {
            outer = parent;
        }

        if (outer.Parent is { } element &&
            AstApi.IsObjectLiteralElement(element) &&
            IsObjectLiteralElementValue(element, outer))
        {
            return GetContextualTypeForObjectLiteralElement(element, ContextFlags.None);
        }

        return null;
    }

    private Type? GetContextualTypeForMutableLocation(Node node)
    {
        Type? contextualType = GetContextualType(node);
        if (contextualType is not null)
        {
            return contextualType;
        }

        Node outer = node;
        while (outer.Parent is { } parent &&
               parent.Kind is Kind.ParenthesizedExpression or Kind.NonNullExpression)
        {
            outer = parent;
        }

        if (outer.Parent is { } element &&
            AstApi.IsObjectLiteralElement(element) &&
            IsObjectLiteralElementValue(element, outer))
        {
            return GetContextualTypeForObjectLiteralElement(element, ContextFlags.None);
        }

        return null;
    }

    private static bool IsObjectLiteralElementValue(Node element, Node value)
    {
        switch (element)
        {
            case PropertyAssignment assignment:
                return ReferenceEquals(assignment.Initializer, value);
            case ShorthandPropertyAssignment shorthand:
                return ReferenceEquals(shorthand.ObjectAssignmentInitializer, value) ||
                       ReferenceEquals(shorthand.Name, value);
            default:
                return false;
        }
    }

    /// <summary>Ports the supported branch of <c>getContextualTypeForObjectLiteralElement</c>.</summary>
    internal Type? GetContextualTypeForObjectLiteralElement(Node element, ContextFlags contextFlags)
    {
        Node? explicitType = NodeAccessors.Type(element);
        if (explicitType is not null && !AstApi.IsObjectLiteralMethod(element))
        {
            return GetTypeFromTypeNode(explicitType);
        }

        Node? objectLiteral = element.Parent;
        if (objectLiteral is null)
        {
            return null;
        }

        Type? contextualType = GetApparentTypeOfContextualType(objectLiteral, contextFlags);
        if (contextualType is null)
        {
            return null;
        }

        Node? name = NodeAccessors.Name(element);
        if (name is null)
        {
            return null;
        }

        string? propertyName;
        Type? nameType = null;
        if (name.Kind == Kind.ComputedPropertyName)
        {
            Type computedType = CheckComputedPropertyName(name);
            if (!IsTypeUsableAsPropertyNameForObjectLiteral(computedType))
            {
                throw new NotSupportedException(
                    "Dynamic computed-property contextual lookup requires the computed-index slice.");
            }

            nameType = computedType;
            propertyName = GetPropertyNameFromType(computedType);
        }
        else
        {
            propertyName = AstApi.GetPropertyNameForPropertyNameNode(name);
        }

        if (propertyName is not null && propertyName != AstApi.InternalSymbolNameMissing)
        {
            Symbol? property = GetPropertyOfType(contextualType, propertyName);
            if (property is not null)
            {
                return RemoveMissingType(
                    GetTypeOfSymbol(property),
                    isOptional: (property.Flags() & SymbolFlags.Optional) != 0);
            }

            IndexInfo[]? indexInfos = GetIndexInfosOfStructuredType(contextualType);
            if (indexInfos is null || indexInfos.Length == 0)
            {
                return null;
            }

            Type? literalNameType = nameType ?? GetLiteralTypeFromPropertyNameForObjectLiteral(name);
            if (literalNameType is not null)
            {
                if ((contextualType.Flags() & TypeFlags.UnionOrIntersection) != 0)
                {
                    throw new NotSupportedException(
                        "Contextual union index lookup requires the discriminator checker slice.");
                }

                IndexInfo? indexInfo = FindApplicableIndexInfo(indexInfos, literalNameType);
                if (indexInfo is not null)
                {
                    return indexInfo.ValueTypeData;
                }
            }
        }

        return null;
    }

    private Type? GetLiteralTypeFromPropertyNameForObjectLiteral(Node name)
    {
        if (name.Kind == Kind.NumericLiteral)
        {
            return GetRegularTypeOfLiteralType(
                GetNumberLiteralType(Number.FromString(NodeAccessors.Text(name))));
        }

        if (name.Kind is Kind.Identifier or Kind.StringLiteral or
            Kind.NoSubstitutionTemplateLiteral or Kind.BigIntLiteral)
        {
            return GetStringLiteralType(AstApi.GetPropertyNameForPropertyNameNode(name));
        }

        return null;
    }

    private static bool IsJsonFile(Node node) =>
        AstApi.GetSourceFileOfNode(node)?.ScriptKind == ScriptKind.JSON;

    /// <summary>Ports upstream <c>checkGrammarObjectLiteralExpression</c> for supported member kinds.</summary>
    internal bool CheckGrammarObjectLiteralExpression(
        ObjectLiteralExpression node,
        bool inDestructuring)
    {
        var seen = new Dictionary<string, DeclarationMeaning>(StringComparer.Ordinal);
        Node[] properties = node.Properties?.Nodes ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Node property = properties[index];
            if (property.Kind == Kind.SpreadAssignment)
            {
                SpreadAssignment spread = NodeCasts.AsSpreadAssignment(property);
                if (inDestructuring)
                {
                    Node spreadExpression = spread.Expression
                        ?? throw new InvalidOperationException("Spread assignment has no expression.");
                    Node expression = AstApi.SkipParentheses(spreadExpression);
                    if (expression.Kind is Kind.ArrayLiteralExpression or Kind.ObjectLiteralExpression)
                    {
                        return GrammarErrorOnNode(
                            spreadExpression,
                            DiagnosticMessages.ARestElementCannotContainABindingPattern);
                    }
                }

                continue;
            }

            Node? name = NodeAccessors.Name(property);
            if (name is null)
            {
                throw new InvalidOperationException("Object-literal element has no name.");
            }

            if (name.Kind == Kind.ComputedPropertyName)
            {
                _ = CheckGrammarComputedPropertyName(name);
            }

            if (property is ShorthandPropertyAssignment shorthand &&
                !inDestructuring &&
                shorthand.ObjectAssignmentInitializer is not null)
            {
                Node? lastNodeBeforeInitializer = null;
                _ = shorthand.ForEachChild(child =>
                {
                    if (!ReferenceEquals(child, shorthand.ObjectAssignmentInitializer))
                    {
                        lastNodeBeforeInitializer = child;
                        return false;
                    }

                    return true;
                });
                if (lastNodeBeforeInitializer is null)
                {
                    throw new InvalidOperationException(
                        "Shorthand initializer has no preceding child node.");
                }

                _ = GrammarErrorOnFirstToken(
                    lastNodeBeforeInitializer,
                    DiagnosticMessages.DidYouMeanToUseAColonAnCanOnlyFollowAPropertyNameWhenTheContainingObjectLiteralIsPartOfADestructuringPattern);
            }

            if (name.Kind == Kind.PrivateIdentifier)
            {
                _ = GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
            }

            Node[]? modifiers = NodeAccessors.ModifierNodes(property);
            if (modifiers is not null)
            {
                for (int modifierIndex = 0; modifierIndex < modifiers.Length; modifierIndex++)
                {
                    Node modifier = modifiers[modifierIndex];
                    if (modifier.Kind != Kind.AsyncKeyword ||
                        property.Kind != Kind.MethodDeclaration)
                    {
                        _ = GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedHere,
                            ScannerApi.TokenToString(modifier.Kind));
                    }
                }
            }

            DeclarationMeaning currentKind;
            switch (property.Kind)
            {
                case Kind.ShorthandPropertyAssignment:
                case Kind.PropertyAssignment:
                {
                    Node? postfixToken = NodeAccessors.PostfixToken(property);
                    _ = CheckGrammarForInvalidExclamationToken(
                        postfixToken,
                        DiagnosticMessages.ADefiniteAssignmentAssertionIsNotPermittedInThisContext);
                    _ = CheckGrammarForInvalidQuestionMark(
                        postfixToken,
                        DiagnosticMessages.AnObjectMemberCannotBeDeclaredOptional);
                    if (name.Kind == Kind.NumericLiteral)
                    {
                        CheckGrammarNumericLiteral((NumericLiteral)name);
                    }

                    if (name.Kind == Kind.BigIntLiteral)
                    {
                        AddErrorOrSuggestion(
                            true,
                            CreateDiagnosticForNode(
                                name,
                                DiagnosticMessages.ABigintLiteralCannotBeUsedAsAPropertyName));
                    }

                    currentKind = DeclarationMeaning.PropertyAssignment;
                    break;
                }
                case Kind.MethodDeclaration:
                    currentKind = DeclarationMeaning.Method;
                    break;
                case Kind.GetAccessor:
                    currentKind = DeclarationMeaning.GetAccessor;
                    break;
                case Kind.SetAccessor:
                    currentKind = DeclarationMeaning.SetAccessor;
                    break;
                default:
                    throw new InvalidOperationException(
                        "Unexpected object-literal member kind '" + property.KindString() + "'.");
            }

            if (inDestructuring)
            {
                continue;
            }

            (string effectiveName, bool ok) = GetEffectivePropertyNameForPropertyNameNode(name);
            if (!ok)
            {
                continue;
            }

            if (!seen.TryGetValue(effectiveName, out DeclarationMeaning existingKind))
            {
                seen[effectiveName] = currentKind;
                continue;
            }

            if ((currentKind & DeclarationMeaning.Method) != 0 &&
                (existingKind & DeclarationMeaning.Method) != 0)
            {
                _ = GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.DuplicateIdentifier0,
                    GetGrammarSourceTextOfNode(name));
            }
            else if ((currentKind & DeclarationMeaning.PropertyAssignment) != 0 &&
                     (existingKind & DeclarationMeaning.PropertyAssignment) != 0)
            {
                _ = GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.AnObjectLiteralCannotHaveMultiplePropertiesWithTheSameName,
                    GetGrammarSourceTextOfNode(name));
            }
            else if ((currentKind & DeclarationMeaning.GetOrSetAccessor) != 0 &&
                     (existingKind & DeclarationMeaning.GetOrSetAccessor) != 0)
            {
                if (existingKind != DeclarationMeaning.GetOrSetAccessor &&
                    currentKind != existingKind)
                {
                    seen[effectiveName] = currentKind | existingKind;
                }
                else
                {
                    return GrammarErrorOnNode(
                        name,
                        DiagnosticMessages.AnObjectLiteralCannotHaveMultipleGetSlashsetAccessorsWithTheSameName);
                }
            }
            else
            {
                return GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.AnObjectLiteralCannotHavePropertyAndAccessorWithTheSameName);
            }
        }

        return false;
    }

    private static string GetGrammarSourceTextOfNode(Node node)
    {
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Grammar node has no source file.");
        int pos = TypeScriptCS.Scanner.Scanner.SkipTrivia(sourceFile.Text, node.Pos());
        return TypeScriptCS.TsPath.PathText.SliceUtf8(sourceFile.Text, pos, node.End());
    }
}
