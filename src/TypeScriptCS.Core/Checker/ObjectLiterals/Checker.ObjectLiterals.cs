// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkObjectLiteral, checkPropertyAssignment, checkShorthandPropertyAssignment,
// checkObjectLiteralMethod, checkExpressionForMutableLocation, hasDefaultValue,
// getApparentTypeOfContextualType, discriminateContextualTypeByObjectMembers,
// getMatchingUnionConstituentForObjectLiteral, isPossiblyDiscriminantValue,
// getContextualTypeForObjectLiteralElement, getTypeOfPropertyOrIndexSignatureOfType,
// getTypeOfPropertyOfContextualType, instantiateContextualType), relater.go
// (isDiscriminantProperty, getKeyPropertyName, getConstituentTypeForKeyType,
// discriminateTypeByDiscriminableItems), and grammarchecks.go
// (checkGrammarObjectLiteralExpression).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported object-literal type construction, property,
// shorthand, method, and accessor member checking, contextual property typing,
// freshness flags, spread composition, and literal grammar checks. Object and
// nested expressions use the normal CheckExpressionEx worker dispatch. Union
// contextual types are discriminated by object-literal members in source order.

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
    private readonly Dictionary<DiscriminatedContextualTypeKey, Type> _discriminatedContextualTypes = [];

    private readonly record struct DiscriminatedContextualTypeKey(NodeId NodeId, TypeId TypeId);

    private sealed class ObjectLiteralDiscriminator
    {
        private readonly Checker _checker;
        private readonly Node[] _props;
        private readonly Symbol[] _members;

        internal ObjectLiteralDiscriminator(Checker checker, Node[] props, Symbol[] members)
        {
            _checker = checker;
            _props = props;
            _members = members;
        }

        internal int Len => _props.Length + _members.Length;

        internal string Name(int index) => index < _props.Length
            ? (NodeAccessors.DeclarationData(_props[index])?.Symbol ?? throw new InvalidOperationException(
                "Object-literal discriminant property has no symbol.")).Name()
            : _members[index - _props.Length].Name();

        internal bool Matches(int index, Type type)
        {
            Type propType;
            if (index < _props.Length)
            {
                Node prop = _props[index];
                if (AstApi.IsPropertyAssignment(prop) || AstApi.IsJsxAttribute(prop))
                {
                    Node? initializer = NodeAccessors.Initializer(prop);
                    propType = initializer is not null
                        ? _checker.GetContextFreeTypeOfExpression(initializer)
                        : RequireInitializedType(_checker.TrueType, nameof(TrueType));
                }
                else
                {
                    propType = _checker.GetContextFreeTypeOfExpression(
                        NodeAccessors.Name(prop) ?? throw new InvalidOperationException(
                            "Object-literal discriminant property has no name."));
                }
            }
            else
            {
                propType = RequireInitializedType(_checker.UndefinedType, nameof(UndefinedType));
            }

            Type[] distributed = propType.Distributed() ?? [];
            for (int distributedIndex = 0; distributedIndex < distributed.Length; distributedIndex++)
            {
                if (_checker.IsTypeAssignableTo(distributed[distributedIndex], type))
                {
                    return true;
                }
            }

            return false;
        }
    }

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

            bool inConstContext = IsLiteralConstContext(node);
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
                bool isReadOnly = IsLiteralConstContext(node);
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
                        IsContextSensitiveObjectLiteralMember(memberDeclaration))
                    {
                        InferenceContext inferenceContext = GetInferenceContext(node)
                            ?? throw new NotSupportedException(
                                "Object-literal inference sites without an active inference context are outside Checker/ObjectLiterals.");
                        Node inferenceNode = memberDeclaration.Kind == Kind.PropertyAssignment
                            ? NodeAccessors.Initializer(memberDeclaration)
                                ?? throw new InvalidOperationException("Property assignment has no initializer.")
                            : memberDeclaration;
                        AddIntraExpressionInferenceSite(inferenceContext, inferenceNode, memberType);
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
                        CheckExpressionEx(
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

                if (memberDeclaration.Kind is not (Kind.GetAccessor or Kind.SetAccessor))
                {
                    throw new InvalidOperationException(
                        "Unexpected object-literal element kind '" + memberDeclaration.KindString() + "'.");
                }

                Symbol accessorSymbol = declarationSymbol
                    ?? throw new InvalidOperationException(
                        "Object-literal accessor has no bound declaration symbol.");
                ScheduleObjectLiteralMemberCheck(memberDeclaration);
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
                    propertiesTable.Set(accessorSymbol.Name(), accessorSymbol);
                }

                propertiesArray.Add(accessorSymbol);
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

    /// <summary>Ports upstream <c>checkObjectLiteralMethod</c>.</summary>
    internal Type CheckObjectLiteralMethod(Node node, CheckMode checkMode)
    {
        _ = CheckGrammarMethod(node);
        if (NodeAccessors.Name(node) is { Kind: Kind.ComputedPropertyName } name)
        {
            _ = CheckComputedPropertyName(name);
        }

        Type uninstantiatedType = CheckObjectLiteralMethodWorker(node, checkMode);
        return InstantiateTypeWithSingleGenericCallSignatureForObjectLiteral(
            uninstantiatedType,
            checkMode);
    }

    /// <summary>Ports upstream <c>checkExpressionForMutableLocation</c> for supported expressions.</summary>
    internal Type CheckExpressionForMutableLocation(Node node, CheckMode checkMode)
    {
        Type type = CheckExpressionEx(node, checkMode);
        if (IsLiteralConstContext(node))
        {
            return GetRegularTypeOfLiteralType(type)
                ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
        }

        if (IsTypeAssertionForObjectLiteral(node))
        {
            return type;
        }

        Type? contextualType = InstantiateContextualTypeForObjectLiteral(
            GetContextualTypeForLiteralExpression(node, ContextFlags.None),
            node,
            ContextFlags.None);
        return GetWidenedLiteralLikeTypeForObjectLiteral(type, contextualType);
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

    /// <summary>Returns the apparent contextual type for object-literal element checking.</summary>
    internal Type? GetApparentTypeOfContextualType(Node node, ContextFlags contextFlags)
    {
        Type? contextualType = AstApi.IsObjectLiteralMethod(node)
            ? GetContextualTypeForObjectLiteralMethod(node, contextFlags)
            : GetContextualTypeForLiteralExpression(node, contextFlags);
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
        return (apparentType.Flags() & TypeFlags.Union) != 0 &&
               AstApi.IsObjectLiteralExpression(node)
            ? DiscriminateContextualTypeByObjectMembers(node, apparentType)
            : apparentType;
    }

    /// <summary>Ports upstream <c>getContextualTypeForObjectLiteralMethod</c>.</summary>
    private Type? GetContextualTypeForObjectLiteralMethod(Node node, ContextFlags contextFlags)
    {
        if ((node.Flags & NodeFlags.InWithStatement) != 0)
        {
            return null;
        }

        return GetContextualTypeForObjectLiteralElement(node, contextFlags);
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

    /// <summary>Ports upstream <c>getContextualTypeForObjectLiteralElement</c>.</summary>
    internal Type? GetContextualTypeForObjectLiteralElement(Node element, ContextFlags contextFlags)
    {
        Node? explicitType = NodeAccessors.Type(element);
        if (explicitType is not null && !AstApi.IsObjectLiteralMethod(element))
        {
            return GetTypeFromTypeNode(explicitType);
        }

        Node? objectLiteral = element.Parent;
        Type? contextualType = objectLiteral is null
            ? null
            : GetApparentTypeOfContextualType(objectLiteral, contextFlags);
        if (contextualType is null)
        {
            return null;
        }

        if (HasBindableName(element))
        {
            Symbol symbol = GetSymbolOfDeclaration(element)
                ?? throw new InvalidOperationException(
                    "Bindable object-literal element has no declaration symbol.");
            return GetTypeOfPropertyOfContextualType(
                contextualType,
                symbol.Name(),
                ValueSymbolLinks.Get(symbol).GetNameType());
        }

        if (AstApi.HasDynamicName(element))
        {
            Node? name = AstApi.GetNameOfDeclaration(element);
            if (name is not null && AstApi.IsComputedPropertyName(name))
            {
                Node expression = NodeAccessors.Expression(name)
                    ?? throw new InvalidOperationException("Computed property name has no expression.");
                Type exprType = CheckExpression(expression);
                if (IsTypeUsableAsPropertyNameForObjectLiteral(exprType))
                {
                    Type? propType = GetTypeOfPropertyOfContextualType(
                        contextualType,
                        GetPropertyNameFromType(exprType),
                        nameType: null);
                    if (propType is not null)
                    {
                        return propType;
                    }
                }
            }
        }

        Node? elementName = NodeAccessors.Name(element);
        if (elementName is not null)
        {
            Type nameType = GetLiteralTypeFromPropertyNameForObjectLiteral(elementName);
            return MapTypeEx(
                contextualType,
                type =>
                {
                    IndexInfo? indexInfo = FindApplicableIndexInfo(
                        GetIndexInfosOfStructuredType(type),
                        nameType);
                    return indexInfo?.ValueTypeData;
                },
                noReductions: true);
        }

        return null;
    }

    private Type GetLiteralTypeFromPropertyNameForObjectLiteral(Node name)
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

    /// <summary>
    /// Ports upstream <c>discriminateContextualTypeByObjectMembers</c> and its
    /// object-member discriminator, preserving cache identity and member order.
    /// </summary>
    private Type DiscriminateContextualTypeByObjectMembers(Node node, Type contextualType)
    {
        var key = new DiscriminatedContextualTypeKey(
            AstApi.GetNodeId(node),
            contextualType.Id());
        if (_discriminatedContextualTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type? discriminated = GetMatchingUnionConstituentForObjectLiteral(contextualType, node);
        if (discriminated is null)
        {
            Node[] literalProperties = ((ObjectLiteralExpression)node).Properties?.Nodes ?? [];
            var discriminantProperties = new List<Node>();
            for (int index = 0; index < literalProperties.Length; index++)
            {
                Node property = literalProperties[index];
                Symbol? symbol = NodeAccessors.DeclarationData(property)?.Symbol;
                if (symbol is null)
                {
                    continue;
                }

                if (AstApi.IsPropertyAssignment(property))
                {
                    Node? initializer = NodeAccessors.Initializer(property);
                    if (initializer is not null &&
                        IsPossiblyDiscriminantValue(initializer) &&
                        IsDiscriminantProperty(contextualType, symbol.Name()))
                    {
                        discriminantProperties.Add(property);
                    }
                }
                else if (AstApi.IsShorthandPropertyAssignment(property) &&
                         IsDiscriminantProperty(contextualType, symbol.Name()))
                {
                    discriminantProperties.Add(property);
                }
            }

            SymbolTable? literalMembers = NodeAccessors.DeclarationData(node)?.Symbol?.Members();
            Symbol[] layoutProperties = GetLayoutPropertiesOfType(contextualType) ?? [];
            var discriminantMembers = new List<Symbol>();
            for (int index = 0; index < layoutProperties.Length; index++)
            {
                Symbol member = layoutProperties[index];
                if ((member.Flags() & SymbolFlags.Optional) != 0 &&
                    literalMembers?.Get(member.Name()) is null &&
                    IsDiscriminantProperty(contextualType, member.Name()))
                {
                    discriminantMembers.Add(member);
                }
            }

            var discriminator = new ObjectLiteralDiscriminator(
                this,
                discriminantProperties.ToArray(),
                discriminantMembers.ToArray());
            discriminated = DiscriminateTypeByDiscriminableItems(contextualType, discriminator);
        }

        _discriminatedContextualTypes[key] = discriminated;
        return discriminated;
    }

    private Type? GetMatchingUnionConstituentForObjectLiteral(Type unionType, Node node)
    {
        string keyPropertyName = GetKeyPropertyNameForObjectLiteralDiscrimination(unionType);
        if (keyPropertyName.Length == 0)
        {
            return null;
        }

        Node[] properties = ((ObjectLiteralExpression)node).Properties?.Nodes ?? [];
        for (int index = 0; index < properties.Length; index++)
        {
            Node property = properties[index];
            Symbol? symbol = NodeAccessors.DeclarationData(property)?.Symbol;
            if (symbol is not null &&
                AstApi.IsPropertyAssignment(property) &&
                symbol.Name() == keyPropertyName)
            {
                Node? initializer = NodeAccessors.Initializer(property);
                if (initializer is not null && IsPossiblyDiscriminantValue(initializer))
                {
                    Type propType = GetContextFreeTypeOfExpression(initializer);
                    return GetConstituentTypeForKeyTypeForObjectLiteral(unionType, propType);
                }
            }
        }

        return null;
    }

    private static bool IsPossiblyDiscriminantValue(Node node)
    {
        switch (node.Kind)
        {
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateExpression:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.Identifier:
            case Kind.UndefinedKeyword:
                return true;
            case Kind.PropertyAccessExpression:
            case Kind.ParenthesizedExpression:
                return IsPossiblyDiscriminantValue(
                    NodeAccessors.Expression(node) ?? throw new InvalidOperationException(
                        "Discriminant expression has no operand."));
            case Kind.JsxExpression:
            {
                Node? expression = NodeAccessors.Expression(node);
                return expression is null || IsPossiblyDiscriminantValue(expression);
            }
            default:
                return false;
        }
    }

    private bool IsDiscriminantProperty(Type? type, string name)
    {
        if (type is not null && (type.Flags() & TypeFlags.Union) != 0)
        {
            Symbol? prop = GetUnionOrIntersectionProperty(
                type,
                name,
                skipObjectFunctionPropertyAugment: false);
            if (prop is not null && (prop.CheckFlags() & CheckFlags.SyntheticProperty) != 0)
            {
                if ((prop.CheckFlags() & CheckFlags.IsDiscriminantComputed) == 0)
                {
                    prop.SetCheckFlags(prop.CheckFlags() | CheckFlags.IsDiscriminantComputed);
                    if ((prop.CheckFlags() & CheckFlags.NonUniformAndLiteral) ==
                            CheckFlags.NonUniformAndLiteral &&
                        !IsGenericType(GetTypeOfSymbol(prop)))
                    {
                        prop.SetCheckFlags(prop.CheckFlags() | CheckFlags.IsDiscriminant);
                    }
                }

                return (prop.CheckFlags() & CheckFlags.IsDiscriminant) != 0;
            }
        }

        return false;
    }

    private Type? GetTypeOfPropertyOrIndexSignatureOfType(Type type, string name)
    {
        Type? propType = GetTypeOfPropertyOfType(type, name);
        if (propType is not null)
        {
            return propType;
        }

        IndexInfo? indexInfo = GetApplicableIndexInfoForName(type, name);
        return indexInfo is null
            ? null
            : AddOptionalityEx(
                indexInfo.ValueTypeData ?? throw new InvalidOperationException(
                    "Applicable index info has no value type."),
                isProperty: true,
                isOptional: true);
    }

    private Type DiscriminateTypeByDiscriminableItems(
        Type target,
        ObjectLiteralDiscriminator discriminator)
    {
        Type[] types = target.Types() ?? [];
        var include = new Ternary[types.Length];
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Primitive) == 0 &&
                (GetReducedType(type).Flags() & TypeFlags.Never) == 0)
            {
                include[index] = Ternary.True;
            }
        }

        for (int discriminatorIndex = 0; discriminatorIndex < discriminator.Len; discriminatorIndex++)
        {
            bool matched = false;
            for (int typeIndex = 0; typeIndex < types.Length; typeIndex++)
            {
                if (include[typeIndex] == Ternary.False)
                {
                    continue;
                }

                Type? targetType = GetTypeOfPropertyOrIndexSignatureOfType(
                    types[typeIndex],
                    discriminator.Name(discriminatorIndex));
                if (targetType is null)
                {
                    continue;
                }

                if (discriminator.Matches(discriminatorIndex, targetType))
                {
                    matched = true;
                }
                else
                {
                    include[typeIndex] = Ternary.Maybe;
                }
            }

            for (int typeIndex = 0; typeIndex < types.Length; typeIndex++)
            {
                if (include[typeIndex] == Ternary.Maybe)
                {
                    include[typeIndex] = matched ? Ternary.False : Ternary.True;
                }
            }
        }

        if (include.Contains(Ternary.False))
        {
            var filteredTypes = new List<Type>(types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                if (include[index] == Ternary.True)
                {
                    filteredTypes.Add(types[index]);
                }
            }

            Type filtered = GetUnionTypeEx(
                filteredTypes.ToArray(),
                UnionReduction.None,
                alias: null,
                origin: null);
            if ((filtered.Flags() & TypeFlags.Never) == 0)
            {
                return filtered;
            }
        }

        return target;
    }

    /// <summary>Ports upstream <c>getKeyPropertyName</c> for discriminated object literals.</summary>
    private string GetKeyPropertyNameForObjectLiteralDiscrimination(Type type)
    {
        UnionType union = type.AsUnionType();
        if (union.KeyPropertyName.Length == 0)
        {
            (union.KeyPropertyName, union.ConstituentMap) =
                ComputeKeyPropertyNameAndMapForObjectLiteral(type);
        }

        return union.KeyPropertyName == AstApi.InternalSymbolNameMissing
            ? string.Empty
            : union.KeyPropertyName;
    }

    private Type? GetConstituentTypeForKeyTypeForObjectLiteral(Type type, Type keyType)
    {
        UnionType union = type.AsUnionType();
        _ = GetKeyPropertyNameForObjectLiteralDiscrimination(type);
        Type regularKeyType = GetRegularTypeOfLiteralType(keyType) ?? keyType;
        if (union.ConstituentMap is not null &&
            union.ConstituentMap.TryGetValue(regularKeyType, out Type? result) &&
            !ReferenceEquals(result, UnknownType))
        {
            return result;
        }

        return null;
    }

    private (string Name, Dictionary<Type, Type>? Map) ComputeKeyPropertyNameAndMapForObjectLiteral(Type type)
    {
        Type[] types = type.Types() ?? [];
        int nonPrimitiveCount = 0;
        for (int index = 0; index < types.Length; index++)
        {
            if ((types[index].Flags() & (TypeFlags.Object | TypeFlags.InstantiableNonPrimitive)) != 0)
            {
                nonPrimitiveCount++;
            }
        }

        if (types.Length < 10 ||
            (type.ObjectFlags() & ObjectFlags.PrimitiveUnion) != 0 ||
            nonPrimitiveCount < 10)
        {
            return (AstApi.InternalSymbolNameMissing, null);
        }

        string keyPropertyName = GetKeyPropertyCandidateNameForObjectLiteral(types);
        if (keyPropertyName.Length == 0)
        {
            return (AstApi.InternalSymbolNameMissing, null);
        }

        Dictionary<Type, Type>? mapByKeyProperty = MapTypesByKeyPropertyForObjectLiteral(types, keyPropertyName);
        return mapByKeyProperty is null
            ? (AstApi.InternalSymbolNameMissing, null)
            : (keyPropertyName, mapByKeyProperty);
    }

    private string GetKeyPropertyCandidateNameForObjectLiteral(Type[] types)
    {
        for (int typeIndex = 0; typeIndex < types.Length; typeIndex++)
        {
            Type type = types[typeIndex];
            if ((type.Flags() & (TypeFlags.Object | TypeFlags.InstantiableNonPrimitive)) != 0)
            {
                Symbol[] properties = GetPropertiesOfType(type) ?? [];
                for (int propertyIndex = 0; propertyIndex < properties.Length; propertyIndex++)
                {
                    Symbol property = properties[propertyIndex];
                    if (IsUnitType(GetTypeOfSymbol(property)))
                    {
                        return property.Name();
                    }
                }
            }
        }

        return string.Empty;
    }

    private Dictionary<Type, Type>? MapTypesByKeyPropertyForObjectLiteral(
        Type[] types,
        string keyPropertyName)
    {
        var typesByKey = new Dictionary<Type, Type>();
        int count = 0;
        for (int typeIndex = 0; typeIndex < types.Length; typeIndex++)
        {
            Type type = types[typeIndex];
            if ((type.Flags() &
                 (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive)) == 0)
            {
                continue;
            }

            Type? discriminant = GetTypeOfPropertyOfType(type, keyPropertyName);
            if (discriminant is null || !IsLiteralType(discriminant))
            {
                return null;
            }

            bool duplicate = false;
            Type[] distributed = discriminant.Distributed() ?? [];
            for (int distributedIndex = 0; distributedIndex < distributed.Length; distributedIndex++)
            {
                Type key = GetRegularTypeOfLiteralType(distributed[distributedIndex])
                    ?? distributed[distributedIndex];
                if (!typesByKey.TryGetValue(key, out Type? existing))
                {
                    typesByKey[key] = type;
                }
                else if (!ReferenceEquals(existing, UnknownType))
                {
                    typesByKey[key] = RequireInitializedType(UnknownType, nameof(UnknownType));
                    duplicate = true;
                }
            }

            if (!duplicate)
            {
                count++;
            }
        }

        return count >= 10 && count * 2 >= types.Length ? typesByKey : null;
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
