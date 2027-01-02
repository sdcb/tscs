// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkBindingElement, getTypeForBindingElement, getTypeForBindingElementParent,
// getBindingElementTypeFromParentType, getRestType, getTypeFromBindingPattern,
// getTypeFromObjectBindingPattern, getTypeFromArrayBindingPattern,
// getTypeFromBindingElement, assignBindingElementTypes, and the binding-pattern
// branches of checkVariableLikeDeclaration).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports variable destructuring and binding-element type
// analysis to C# over the shared Checker/ObjectTypes, TypeNodes, Types, and
// Declarations slices. Binding-pattern variable declarations enter through the
// shared declaration path; array/tuple and object destructuring reuse supported
// expression checking and synthetic destructuring flow references, with assignment
// failures delivered through the declaration sink. Parameter binding patterns,
// implicit-any diagnostics, generic Omit-based rest types, and other unported
// checker services fail explicitly.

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
    /// <summary>
    /// Optional synthetic global Iterable target used when constructing iterable
    /// types for empty or rest-only array binding patterns.
    /// </summary>
    internal Type? GlobalIterableType;

    private readonly List<Node> _contextualBindingPatterns = new();
    private readonly Dictionary<Type, Node> _patternForType = new();
    private NodeFactory? _bindingFactory;
    private SymbolLinkStore<MappedSymbolLinks> MappedSymbolLinksForBindings;

    /// <summary>Gets the active contextual binding-pattern depth after a completed call.</summary>
    internal int ContextualBindingPatternDepth => _contextualBindingPatterns.Count;

    /// <summary>Gets the number of pattern-annotated types recorded by this checker.</summary>
    internal int BindingPatternTypeCount => _patternForType.Count;

    /// <summary>Returns the binding pattern associated with a contextual pattern type, when present.</summary>
    internal Node? GetBindingPatternForType(Type type) =>
        _patternForType.TryGetValue(type, out Node? pattern) ? pattern : null;

    /// <summary>
    /// Independent integration entry for a destructuring variable declaration or
    /// a binding element. It performs the supported binding-element checks and
    /// returns the checked type without routing identifier declarations through
    /// this slice.
    /// </summary>
    internal Type CheckVariableBinding(Node declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        if (AstApi.IsBindingElement(declaration))
        {
            CheckBindingElement(declaration);
            return GetTypeOfBindingElementSymbol(declaration);
        }

        if (AstApi.IsVariableDeclaration(declaration) &&
            NodeAccessors.Name(declaration) is { } name &&
            AstApi.IsBindingPattern(name))
        {
            CheckGrammarVariableDeclaration(NodeCasts.AsVariableDeclaration(declaration));
            CheckVariableLikeDeclarationForBindings(declaration);
            Type? checkedType = GetTypeForBindingElementParent(declaration, CheckMode.Normal);
            if (checkedType is null)
            {
                throw UnsupportedBindingFeature("binding-pattern declaration without a resolvable type");
            }

            return WidenTypeForVariableLikeDeclaration(
                checkedType,
                declaration,
                reportErrors: false);
        }

        throw UnsupportedBindingFeature(
            "CheckVariableBinding requires a variable declaration with a binding pattern or a binding element");
    }

    /// <summary>Ports upstream <c>checkBindingElement</c>.</summary>
    internal void CheckBindingElement(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!AstApi.IsBindingElement(node))
        {
            throw new ArgumentException("Expected a BindingElement node.", nameof(node));
        }

        _ = CheckGrammarBindingElement(NodeCasts.AsBindingElement(node));
        CheckVariableLikeDeclarationForBindings(node);
    }

    /// <summary>
    /// Ports the supported binding-pattern and binding-element branches of upstream
    /// <c>checkVariableLikeDeclaration</c>.
    /// </summary>
    private void CheckVariableLikeDeclarationForBindings(Node node)
    {
        CheckVariableLikeDecorators(node);
        Node? name = NodeAccessors.Name(node);
        if (name is null)
        {
            return;
        }

        Node? typeNode = NodeAccessors.Type(node);
        Node? initializer = NodeAccessors.Initializer(node);
        if (!AstApi.IsBindingElement(node) && typeNode is not null)
        {
            CheckSourceElementForBindingTypeNode(typeNode);
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            _ = CheckComputedPropertyName(name);
            if (initializer is not null)
            {
                _ = CheckExpressionCached(initializer);
            }
        }

        if (AstApi.IsBindingElement(node))
        {
            BindingElement binding = NodeCasts.AsBindingElement(node);
            Node? propName = binding.PropertyName;
            if (propName is not null && AstApi.IsPrivateIdentifier(propName))
            {
                throw UnsupportedBindingFeature(
                    "private-identifier grammar diagnostics in destructuring patterns");
            }

            if (BinderApi.IsPartOfParameterDeclaration(node))
            {
                throw UnsupportedBindingFeature("binding elements in parameter declarations");
            }

            if (AstApi.IsObjectBindingPattern(node.Parent!) &&
                binding.DotDotDotToken is not null &&
                LanguageVersion < ScriptTarget.ES2018)
            {
                throw UnsupportedBindingFeature(
                    "downlevel object-rest external emit helpers");
            }

            if (propName is not null && AstApi.IsComputedPropertyName(propName))
            {
                _ = CheckComputedPropertyName(propName);
            }

            Node parent = node.Parent?.Parent
                ?? throw new InvalidOperationException("Binding element has no parent declaration.");
            CheckMode parentCheckMode = binding.DotDotDotToken is not null
                ? CheckMode.RestBindingElement
                : CheckMode.Normal;
            Type? parentType = GetTypeForBindingElementParent(parent, parentCheckMode);
            Node? propNameName = NodeAccessors.PropertyNameOrName(node);
            if (parentType is not null &&
                propNameName is not null &&
                !AstApi.IsBindingPattern(propNameName))
            {
                Type exprType = GetLiteralTypeFromPropertyNameForBinding(propNameName);
                if (IsTypeUsableAsPropertyNameForBinding(exprType))
                {
                    string nameText = GetPropertyNameFromTypeForBinding(exprType);
                    EnsureTupleBaseTypesForBinding(parentType);
                    Symbol? property = GetPropertyOfType(parentType, nameText);
                    if (property is not null && IsNonPublicPropertyForBinding(property))
                    {
                        throw UnsupportedBindingFeature(
                            "property-accessibility diagnostics for non-public destructured properties");
                    }
                }
            }
        }

        if (AstApi.IsBindingPattern(name))
        {
            foreach (Node element in NodeAccessors.Elements(name) ?? [])
            {
                CheckBindingElement(element);
            }
        }

        if (initializer is not null && BinderApi.IsPartOfParameterDeclaration(node))
        {
            throw UnsupportedBindingFeature("parameter initializer validation");
        }

        if (AstApi.IsBindingPattern(name))
        {
            if (IsInAmbientOrTypeNodeForBinding(node))
            {
                return;
            }

            bool needCheckInitializer = initializer is not null &&
                node.Parent?.Parent?.Kind != Kind.ForInStatement;
            bool needCheckWidenedType = true;
            foreach (Node element in NodeAccessors.Elements(name) ?? [])
            {
                if (NodeAccessors.Name(element) is not null)
                {
                    needCheckWidenedType = false;
                    break;
                }
            }

            if (needCheckInitializer || needCheckWidenedType)
            {
                Type widenedType = GetWidenedTypeForVariableLikeDeclarationForBinding(
                    node,
                    reportErrors: false);
                if (needCheckInitializer)
                {
                    Type initializerType = CheckExpressionCached(initializer!);
                    if (StrictNullChecks && needCheckWidenedType)
                    {
                        _ = CheckNonNullNonVoidTypeForBinding(initializerType, node);
                    }
                    else
                    {
                        _ = CheckTypeAssignableToForVariableInitializer(
                            initializerType,
                            widenedType,
                            node,
                            initializer!);
                    }
                }

                if (needCheckWidenedType)
                {
                    if (AstApi.IsArrayBindingPattern(name))
                    {
                        _ = CheckIteratedTypeOrElementTypeForBinding(
                            IterationUse.Destructuring,
                            widenedType,
                            RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                            node);
                    }
                    else if (StrictNullChecks)
                    {
                        _ = CheckNonNullNonVoidTypeForBinding(widenedType, node);
                    }
                }
            }

            return;
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound binding declaration has no symbol.");
        if ((symbol.Flags() & SymbolFlags.Alias) != 0 &&
            AstApi.IsVariableDeclarationInitializedToRequire(node))
        {
            throw UnsupportedBindingFeature("CommonJS require alias checking");
        }

        if (AstApi.IsBigIntLiteral(name))
        {
            throw UnsupportedBindingFeature("bigint literal property-name grammar diagnostic");
        }

        Type type = ConvertAutoToAny(GetTypeOfBindingElementSymbol(node));
        if (!ReferenceEquals(node, symbol.ValueDeclaration()))
        {
            throw UnsupportedBindingFeature("secondary binding declaration checking");
        }

        if (initializer is not null && node.Parent?.Parent?.Kind != Kind.ForInStatement)
        {
            Type initializerType = CheckExpressionCached(initializer);
            _ = CheckTypeAssignableToForVariableInitializer(
                initializerType,
                type,
                node,
                initializer);

            NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped;
            if (blockScopeKind == NodeFlags.AwaitUsing || blockScopeKind == NodeFlags.Using)
            {
                throw UnsupportedBindingFeature(
                    "using declaration external-emit-helper and disposable relation checking");
            }
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null && declarations.Length > 1)
        {
            throw UnsupportedBindingFeature("merged binding declaration modifier comparison");
        }

        CheckExportsOnMergedDeclarationsForBinding(node);
        if (AstApi.IsVariableDeclaration(node))
        {
            CheckVarDeclaredNamesNotShadowedForVariable(node);
        }
        else if ((GetCombinedNodeFlagsCached(node) & NodeFlags.BlockScoped) == 0)
        {
            throw UnsupportedBindingFeature("var-declared name shadow checking");
        }

        CheckCollisionsForVariableDeclarationName(node, name);
    }

    /// <summary>Ports upstream <c>getTypeForBindingElement</c>.</summary>
    internal Type? GetTypeForBindingElement(Node declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        if (!AstApi.IsBindingElement(declaration))
        {
            throw new ArgumentException("Expected a BindingElement node.", nameof(declaration));
        }

        CheckMode checkMode = HasDotDotDotTokenForBinding(declaration)
            ? CheckMode.RestBindingElement
            : CheckMode.Normal;
        Node parent = declaration.Parent?.Parent
            ?? throw new InvalidOperationException("Binding element has no parent declaration.");
        Type? parentType = GetTypeForBindingElementParent(parent, checkMode);
        if (parentType is not null)
        {
            return GetBindingElementTypeFromParentType(
                declaration,
                parentType,
                noTupleBoundsCheck: false);
        }

        return null;
    }

    /// <summary>Ports upstream <c>getTypeForBindingElementParent</c>.</summary>
    internal Type? GetTypeForBindingElementParent(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (checkMode == CheckMode.Normal)
        {
            Symbol? symbol = GetSymbolOfDeclaration(node);
            if (symbol is not null)
            {
                Type? resolvedType = ValueSymbolLinks.Get(symbol).ResolvedType;
                if (resolvedType is not null &&
                    !(StrictNullChecks && IsOptionalDeclaration(node)))
                {
                    return resolvedType;
                }
            }
        }

        return GetTypeForVariableLikeDeclarationForBinding(
            node,
            includeOptionality: false,
            checkMode);
    }

    /// <summary>Ports upstream <c>getBindingElementTypeFromParentType</c>.</summary>
    internal Type GetBindingElementTypeFromParentType(
        Node declaration,
        Type parentType,
        bool noTupleBoundsCheck)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(parentType);
        if (!AstApi.IsBindingElement(declaration))
        {
            throw new ArgumentException("Expected a BindingElement node.", nameof(declaration));
        }

        if ((parentType.Flags() & TypeFlags.Any) != 0)
        {
            return parentType;
        }

        Node pattern = declaration.Parent
            ?? throw new InvalidOperationException("Binding element has no parent pattern.");
        Node patternParent = pattern.Parent
            ?? throw new InvalidOperationException("Binding pattern has no parent declaration.");
        if (StrictNullChecks &&
            (declaration.Flags & NodeFlags.Ambient) != 0 &&
            BinderApi.IsPartOfParameterDeclaration(declaration))
        {
            parentType = GetNonNullableTypeForBinding(parentType);
        }
        else if (StrictNullChecks &&
                 NodeAccessors.Initializer(patternParent) is { } patternInitializer &&
                 !HasTypeFactsForBinding(
                     GetTypeOfInitializer(patternInitializer),
                     TypeFacts.EQUndefined))
        {
            parentType = FilterBindingType(
                parentType,
                static (_, constituent) => (constituent.Flags() & TypeFlags.Undefined) == 0);
        }

        AccessFlags accessFlags = AccessFlags.ExpressionPosition |
            ((noTupleBoundsCheck || HasDefaultValueForBinding(declaration))
                ? AccessFlags.AllowMissing
                : AccessFlags.None);
        Type t;
        switch (pattern.Kind)
        {
            case Kind.ObjectBindingPattern:
                if (HasDotDotDotTokenForBinding(declaration))
                {
                    parentType = GetReducedType(parentType);
                    if ((parentType.Flags() & TypeFlags.Unknown) != 0 ||
                        !IsValidSpreadTypeForBinding(parentType))
                    {
                        throw UnsupportedBindingFeature(
                            "rest-type diagnostic for non-object destructuring parents");
                    }

                    Node[] elements = NodeAccessors.Elements(pattern) ?? [];
                    var literalMembers = new List<Node>(elements.Length);
                    foreach (Node element in elements)
                    {
                        if (!HasDotDotDotTokenForBinding(element))
                        {
                            literalMembers.Add(NodeAccessors.PropertyNameOrName(element)
                                ?? throw new InvalidOperationException(
                                    "Object binding element has no property name."));
                        }
                    }

                    t = GetRestTypeForBinding(
                        parentType,
                        literalMembers,
                        GetSymbolOfDeclaration(declaration));
                }
                else
                {
                    Node propertyName = NodeAccessors.PropertyNameOrName(declaration)
                        ?? throw new InvalidOperationException(
                            "Object binding element has no property name.");
                    Type indexType = GetLiteralTypeFromPropertyNameForBinding(propertyName);
                    Type declaredType = GetIndexedAccessTypeExForBinding(
                        parentType,
                        indexType,
                        accessFlags,
                        propertyName,
                        alias: null);
                    t = GetFlowTypeOfDestructuringForBinding(declaration, declaredType);
                }

                break;

            case Kind.ArrayBindingPattern:
            {
                bool isRest = HasDotDotDotTokenForBinding(declaration);
                IterationUse use = isRest
                    ? IterationUse.Destructuring
                    : IterationUse.Destructuring | IterationUse.PossiblyOutOfBounds;
                Type elementType = CheckIteratedTypeOrElementTypeForBinding(
                    use,
                    parentType,
                    RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                    pattern);
                Node[] elements = NodeAccessors.Elements(pattern) ?? [];
                int index = Array.IndexOf(elements, declaration);
                if (index < 0)
                {
                    throw new InvalidOperationException(
                        "Binding element is not present in its parent array pattern.");
                }

                if (isRest)
                {
                    Type baseConstraint = MapType(parentType, current =>
                    {
                        Type value = current!;
                        return (value.Flags() & TypeFlags.InstantiableNonPrimitive) != 0
                            ? GetBaseConstraintOrType(value)
                            : value;
                    }) ?? parentType;
                    if (EveryTypeForBinding(baseConstraint, IsTupleType))
                    {
                        t = MapType(baseConstraint, current => SliceTupleTypeForBinding(current!, index, 0))
                            ?? RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
                    }
                    else
                    {
                        t = CreateArrayTypeForBinding(elementType);
                    }
                }
                else if (IsArrayLikeTypeForBinding(parentType))
                {
                    Type indexType = GetNumberLiteralType(new Number(index));
                    Type? declaredType = GetIndexedAccessTypeOrUndefinedForBinding(
                        parentType,
                        indexType,
                        accessFlags,
                        NodeAccessors.Name(declaration));
                    t = GetFlowTypeOfDestructuringForBinding(
                        declaration,
                        declaredType ?? RequireInitializedType(ErrorType, nameof(ErrorType)));
                }
                else
                {
                    t = elementType;
                }

                break;
            }

            default:
                throw new InvalidOperationException(
                    "Unhandled case in GetBindingElementTypeFromParentType: " + pattern.KindString());
        }

        if (NodeAccessors.Initializer(declaration) is null)
        {
            return t;
        }

        if (NodeAccessors.Type(AstApi.WalkUpBindingElementsAndPatterns(declaration)) is not null)
        {
            if (StrictNullChecks &&
                !HasTypeFactsForBinding(
                    CheckDeclarationInitializer(declaration, CheckMode.Normal),
                    TypeFacts.IsUndefined))
            {
                return GetNonUndefinedTypeForBinding(t);
            }

            return t;
        }

        Type initializerType = CheckDeclarationInitializer(declaration, CheckMode.Normal);
        // For the supported primitive initializer domain, literal reduction removes
        // the same fresh literals as upstream's subtype reduction.
        return WidenTypeInferredFromInitializer(
            declaration,
            GetUnionTypeEx(
                [GetNonUndefinedTypeForBinding(t), initializerType],
                UnionReduction.Literal,
                alias: null,
                origin: null));
    }

    /// <summary>Ports upstream <c>assignBindingElementTypes</c>.</summary>
    internal void AssignBindingElementTypes(Node pattern, Type parentType)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(parentType);
        foreach (Node element in NodeAccessors.Elements(pattern) ?? [])
        {
            Node? name = NodeAccessors.Name(element);
            if (name is null)
            {
                continue;
            }

            Type t = GetBindingElementTypeFromParentType(
                element,
                parentType,
                noTupleBoundsCheck: false);
            if (AstApi.IsIdentifier(name))
            {
                Symbol symbol = GetSymbolOfDeclaration(element)
                    ?? throw new InvalidOperationException(
                        "Bound binding element has no symbol.");
                ValueSymbolLinks.Get(symbol).ResolvedType = t;
            }
            else
            {
                AssignBindingElementTypes(name, t);
            }
        }
    }

    /// <summary>Ports upstream <c>getTypeFromBindingPattern</c>.</summary>
    internal Type GetTypeFromBindingPattern(
        Node pattern,
        bool includePatternInType,
        bool reportErrors)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (includePatternInType)
        {
            _contextualBindingPatterns.Add(pattern);
        }

        try
        {
            if (AstApi.IsObjectBindingPattern(pattern))
            {
                return GetTypeFromObjectBindingPattern(pattern, includePatternInType, reportErrors);
            }

            if (AstApi.IsArrayBindingPattern(pattern))
            {
                return GetTypeFromArrayBindingPattern(pattern, includePatternInType, reportErrors);
            }

            throw new ArgumentException("Expected a binding pattern node.", nameof(pattern));
        }
        finally
        {
            if (includePatternInType)
            {
                _contextualBindingPatterns.RemoveAt(_contextualBindingPatterns.Count - 1);
            }
        }
    }

    /// <summary>Ports upstream <c>getTypeFromObjectBindingPattern</c>.</summary>
    internal Type GetTypeFromObjectBindingPattern(
        Node pattern,
        bool includePatternInType,
        bool reportErrors)
    {
        SymbolTable members = SymbolTable.NewSymbolTable();
        IndexInfo? stringIndexInfo = null;
        ObjectFlags objectFlags =
            ObjectFlags.ObjectLiteral | ObjectFlags.ContainsObjectOrArrayLiteral;
        foreach (Node element in NodeAccessors.Elements(pattern) ?? [])
        {
            Node name = NodeAccessors.PropertyNameOrName(element)
                ?? throw new InvalidOperationException(
                    "Object binding element has no property name.");
            if (HasDotDotDotTokenForBinding(element))
            {
                stringIndexInfo = NewIndexInfo(
                    RequireInitializedType(StringType, nameof(StringType)),
                    RequireInitializedType(AnyType, nameof(AnyType)),
                    isReadonly: false,
                    declaration: null,
                    components: null);
                continue;
            }

            Type exprType = GetLiteralTypeFromPropertyNameForBinding(name);
            if (!IsTypeUsableAsPropertyNameForBinding(exprType))
            {
                objectFlags |= ObjectFlags.ObjectLiteralPatternWithComputedProperties;
                continue;
            }

            string text = GetPropertyNameFromTypeForBinding(exprType);
            SymbolFlags flags = SymbolFlags.Property |
                (NodeAccessors.Initializer(element) is not null
                    ? SymbolFlags.Optional
                    : SymbolFlags.None);
            Symbol symbol = NewSymbol(flags, text);
            ValueSymbolLinks.Get(symbol).ResolvedType = GetTypeFromBindingElement(
                element,
                includePatternInType,
                reportErrors);
            members.Set(symbol.Name(), symbol);
        }

        IndexInfo[]? indexInfos = stringIndexInfo is null ? null : [stringIndexInfo];
        Type result = CreateAnonymousTypeForBinding(
            symbol: null,
            members,
            callSignatures: null,
            constructSignatures: null,
            indexInfos);
        result.ObjectFlagsValue |= objectFlags;
        if (includePatternInType)
        {
            _patternForType[result] = pattern;
            result.ObjectFlagsValue |= ObjectFlags.ContainsObjectOrArrayLiteral;
        }

        return result;
    }

    /// <summary>Ports upstream <c>getTypeFromArrayBindingPattern</c>.</summary>
    internal Type GetTypeFromArrayBindingPattern(
        Node pattern,
        bool includePatternInType,
        bool reportErrors)
    {
        Node[] elements = NodeAccessors.Elements(pattern) ?? [];
        Node? lastElement = elements.Length == 0 ? null : elements[^1];
        Node? restElement = lastElement is not null &&
            AstApi.IsBindingElement(lastElement) &&
            HasDotDotDotTokenForBinding(lastElement)
                ? lastElement
                : null;
        if (elements.Length == 0 || elements.Length == 1 && restElement is not null)
        {
            if (LanguageVersion >= ScriptTarget.ES2015)
            {
                return CreateIterableTypeForBinding(
                    RequireInitializedType(AnyType, nameof(AnyType)));
            }

            return RequireInitializedType(AnyArrayType, nameof(AnyArrayType));
        }

        int minLength = 0;
        for (int index = elements.Length - 1; index >= 0; index--)
        {
            Node element = elements[index];
            if (!(ReferenceEquals(element, restElement) ||
                  NodeAccessors.Name(element) is null ||
                  HasDefaultValueForBinding(element)))
            {
                minLength = index + 1;
                break;
            }
        }

        var elementTypes = new Type[elements.Length];
        var elementInfos = new TupleElementInfo[elements.Length];
        for (int index = 0; index < elements.Length; index++)
        {
            Node element = elements[index];
            Type t = NodeAccessors.Name(element) is null
                ? RequireInitializedType(AnyType, nameof(AnyType))
                : GetTypeFromBindingElement(element, includePatternInType, reportErrors);
            ElementFlags flags = ReferenceEquals(element, restElement)
                ? ElementFlags.Rest
                : index >= minLength
                    ? ElementFlags.Optional
                    : ElementFlags.Required;
            elementTypes[index] = t;
            elementInfos[index] = new TupleElementInfo(flags);
        }

        Type result = CreateTupleTypeEx(elementTypes, elementInfos, isReadonly: false);
        if (includePatternInType)
        {
            result = CloneTypeReference(result);
            _patternForType[result] = pattern;
            result.ObjectFlagsValue |= ObjectFlags.ContainsObjectOrArrayLiteral;
        }

        return result;
    }

    /// <summary>Ports upstream <c>getTypeFromBindingElement</c>.</summary>
    internal Type GetTypeFromBindingElement(
        Node element,
        bool includePatternInType,
        bool reportErrors)
    {
        Node? name = NodeAccessors.Name(element);
        if (NodeAccessors.Initializer(element) is not null)
        {
            if (name is not null && AstApi.IsBindingPattern(name))
            {
                throw UnsupportedBindingFeature(
                    "contextual checking of nested binding-pattern default initializers");
            }

            Type initializerType = CheckDeclarationInitializer(element, CheckMode.Normal);
            return AddOptionality(
                GetWidenedLiteralTypeForInitializer(element, initializerType));
        }

        if (name is not null && AstApi.IsBindingPattern(name))
        {
            return GetTypeFromBindingPattern(name, includePatternInType, reportErrors);
        }

        if (reportErrors && !DeclarationBelongsToPrivateAmbientMemberForBinding(element))
        {
            throw UnsupportedBindingFeature(
                "implicit-any diagnostics for binding elements");
        }

        return includePatternInType
            ? RequireInitializedType(NonInferrableAnyType, nameof(NonInferrableAnyType))
            : RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Resolves and caches a binding element symbol through its upstream type path.</summary>
    private Type GetTypeOfBindingElementSymbol(Node declaration)
    {
        Symbol symbol = GetSymbolOfDeclaration(declaration)
            ?? throw new InvalidOperationException("Bound binding element has no symbol.");
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            return ReportCircularityError(symbol);
        }

        Type result;
        bool resolutionSucceeded;
        try
        {
            result = WidenTypeForVariableLikeDeclaration(
                GetTypeForVariableLikeDeclarationForBinding(
                    declaration,
                    includeOptionality: true,
                    CheckMode.Normal),
                declaration,
                reportErrors: true);
            resolutionSucceeded = PopTypeResolution();
        }
        catch
        {
            PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
            throw;
        }

        if (!resolutionSucceeded)
        {
            return ReportCircularityError(symbol);
        }

        if (links.ResolvedType is null)
        {
            links.ResolvedType = result;
        }

        return links.ResolvedType;
    }

    /// <summary>Ports the binding-element-aware branches of <c>getTypeForVariableLikeDeclaration</c>.</summary>
    private Type? GetTypeForVariableLikeDeclarationForBinding(
        Node declaration,
        bool includeOptionality,
        CheckMode checkMode)
    {
        if (AstApi.IsVariableDeclaration(declaration))
        {
            switch (declaration.Parent?.Parent?.Kind)
            {
                case Kind.ForInStatement:
                    throw UnsupportedBindingFeature("for-in variable declaration checking");
                case Kind.ForOfStatement:
                    throw UnsupportedBindingFeature("for-of variable declaration checking");
            }
        }
        else if (AstApi.IsBindingElement(declaration))
        {
            return GetTypeForBindingElement(declaration);
        }

        bool isProperty =
            AstApi.IsPropertyDeclaration(declaration) &&
            !AstApi.HasSyntacticModifier(declaration, ModifierFlags.Accessor) ||
            AstApi.IsPropertySignatureDeclaration(declaration);
        bool isOptional = includeOptionality && IsOptionalDeclaration(declaration);
        Type? declaredType = TryGetTypeFromTypeNode(declaration);
        if (AstApi.IsCatchClauseVariableDeclarationOrBindingElement(declaration))
        {
            if (declaredType is not null)
            {
                return (declaredType.Flags() & TypeFlags.AnyOrUnknown) != 0
                    ? declaredType
                    : RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            return UseUnknownInCatchVariables
                ? RequireInitializedType(UnknownType, nameof(UnknownType))
                : RequireInitializedType(AnyType, nameof(AnyType));
        }

        if (declaredType is not null)
        {
            return AddOptionalityEx(declaredType, isProperty, isOptional);
        }

        if (AstApi.IsParameterDeclaration(declaration))
        {
            throw UnsupportedBindingFeature("contextual parameter type resolution");
        }

        Node? initializer = NodeAccessors.Initializer(declaration);
        if (initializer is not null)
        {
            Type inferred = WidenTypeInferredFromInitializer(
                declaration,
                CheckDeclarationInitializer(declaration, checkMode));
            return AddOptionalityEx(inferred, isProperty, isOptional);
        }

        Node? name = NodeAccessors.Name(declaration);
        if (name is not null && AstApi.IsBindingPattern(name))
        {
            throw UnsupportedBindingFeature(
                "unannotated binding-pattern inference without an initializer");
        }

        throw UnsupportedBindingFeature("unannotated declaration type inference");
    }

    /// <summary>Widens a binding or parent declaration with the shared variable-like widening path.</summary>
    private Type GetWidenedTypeForVariableLikeDeclarationForBinding(
        Node declaration,
        bool reportErrors)
    {
        return WidenTypeForVariableLikeDeclaration(
            GetTypeForVariableLikeDeclarationForBinding(
                declaration,
                includeOptionality: true,
                CheckMode.Normal),
            declaration,
            reportErrors);
    }

    private void CheckExportsOnMergedDeclarationsForBinding(Node node)
    {
        if (AstApi.IsVariableDeclaration(node))
        {
            CheckExportsOnMergedDeclarationsForVariable(node);
            return;
        }

        Symbol? symbol = GetSymbolOfDeclaration(node);
        if (symbol?.ExportSymbol() is null)
        {
            return;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null && declarations.Length >= 2)
        {
            throw UnsupportedBindingFeature("exported binding declaration merge checking");
        }
    }

    private static bool DeclarationBelongsToPrivateAmbientMemberForBinding(Node declaration)
    {
        Node memberDeclaration = AstApi.GetRootDeclaration(declaration);
        if (AstApi.IsParameterDeclaration(memberDeclaration))
        {
            memberDeclaration = memberDeclaration.Parent!;
        }

        return ((AstApi.GetCombinedModifierFlags(memberDeclaration) & ModifierFlags.Private) != 0 ||
                AstApi.IsPrivateIdentifierClassElementDeclaration(memberDeclaration)) &&
            (memberDeclaration.Flags & NodeFlags.Ambient) != 0;
    }

    private static bool IsInAmbientOrTypeNodeForBinding(Node node)
    {
        if ((node.Flags & NodeFlags.Ambient) != 0)
        {
            return true;
        }

        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstApi.IsInterfaceDeclaration(current) ||
                AstApi.IsTypeAliasDeclaration(current) ||
                AstApi.IsTypeLiteralNode(current))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasDotDotDotTokenForBinding(Node node) => node switch
    {
        BindingElement bindingElement => bindingElement.DotDotDotToken is not null,
        ParameterDeclaration parameter => parameter.DotDotDotToken is not null,
        _ => false,
    };

    private static bool HasDefaultValueForBinding(Node node)
    {
        if (AstApi.IsBindingElement(node))
        {
            return NodeAccessors.Initializer(node) is not null;
        }

        if (AstApi.IsPropertyAssignment(node))
        {
            Node? initializer = NodeAccessors.Initializer(node);
            return initializer is not null && HasDefaultValueForBinding(initializer);
        }

        if (AstApi.IsShorthandPropertyAssignment(node))
        {
            return NodeCasts.AsShorthandPropertyAssignment(node).ObjectAssignmentInitializer is not null;
        }

        return AstApi.IsBinaryExpression(node) &&
            NodeCasts.AsBinaryExpression(node).OperatorToken!.Kind == Kind.EqualsToken;
    }

    private Type CheckNonNullNonVoidTypeForBinding(Type type, Node node)
    {
        Type nonNullType = CheckNonNullType(type, node);
        if ((nonNullType.Flags() & TypeFlags.Void) != 0)
        {
            throw UnsupportedBindingFeature("void-specific destructuring diagnostic");
        }

        return nonNullType;
    }

    /// <summary>
    /// Evaluates the object and union branches of upstream <c>getTypeFactsWorker</c>
    /// that can be reached while checking binding initializers. Primitive and other
    /// non-object cases retain the shared Checker/Expressions implementation.
    /// </summary>
    private bool HasTypeFactsForBinding(Type type, TypeFacts mask) =>
        GetTypeFactsForBinding(type, mask) != 0;

    private TypeFacts GetTypeFactsForBinding(Type type, TypeFacts mask)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Union) != 0)
        {
            TypeFacts facts = TypeFacts.None;
            foreach (Type constituent in type.Types() ?? [])
            {
                facts |= GetTypeFactsForBinding(constituent, mask);
            }

            return facts & mask;
        }

        if ((flags & TypeFlags.Object) == 0)
        {
            return GetTypeFacts(type, mask);
        }

        TypeFacts possibleFacts = StrictNullChecks
            ? TypeFacts.EmptyObjectStrictFacts |
              TypeFacts.FunctionStrictFacts |
              TypeFacts.ObjectStrictFacts
            : TypeFacts.EmptyObjectFacts |
              TypeFacts.FunctionFacts |
              TypeFacts.ObjectFacts;
        if ((mask & possibleFacts) == 0)
        {
            return TypeFacts.None;
        }

        if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
            IsEmptyObjectTypeForRelation(type))
        {
            return (StrictNullChecks
                ? TypeFacts.EmptyObjectStrictFacts
                : TypeFacts.EmptyObjectFacts) & mask;
        }

        if (IsFunctionObjectTypeForBinding(type))
        {
            return (StrictNullChecks
                ? TypeFacts.FunctionStrictFacts
                : TypeFacts.FunctionFacts) & mask;
        }

        return (StrictNullChecks
            ? TypeFacts.ObjectStrictFacts
            : TypeFacts.ObjectFacts) & mask;
    }

    /// <summary>Ports upstream <c>isFunctionObjectType</c> for binding facts.</summary>
    private bool IsFunctionObjectTypeForBinding(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
        {
            return false;
        }

        if ((GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0)
        {
            return true;
        }

        return GetPropertyOfType(type, "bind") is not null &&
            GlobalFunctionType is not null &&
            IsTypeSubtypeOf(type, GlobalFunctionType);
    }

    /// <summary>
    /// Traverses type-node children and simple type-literal members in upstream
    /// checking order before resolving a parent type. This preserves
    /// union-before-tuple allocation order for annotations containing union elements.
    /// </summary>
    private void CheckSourceElementForBindingTypeNode(Node node)
    {
        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NullKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            case Kind.IntrinsicKeyword:
            case Kind.LiteralType:
                return;

            case Kind.ArrayType:
                CheckSourceElementForBindingTypeNode(
                    NodeCasts.AsArrayTypeNode(node).ElementType!);
                return;

            case Kind.TupleType:
            {
                bool seenOptionalElement = false;
                bool seenRestElement = false;
                Node[] elements = NodeCasts.AsTupleTypeNode(node).Elements?.Nodes ?? [];
                foreach (Node element in elements)
                {
                    ElementFlags flags = GetTupleElementFlags(element);
                    if ((flags & ElementFlags.Variadic) != 0)
                    {
                        throw UnsupportedBindingFeature(
                            "variadic tuple element validation in binding annotations");
                    }

                    if ((flags & ElementFlags.Rest) != 0)
                    {
                        if (seenRestElement)
                        {
                            throw UnsupportedBindingFeature(
                                "multiple-rest tuple-element grammar diagnostics");
                        }

                        seenRestElement = true;
                    }
                    else if ((flags & ElementFlags.Optional) != 0)
                    {
                        if (seenRestElement)
                        {
                            throw UnsupportedBindingFeature(
                                "optional-after-rest tuple-element grammar diagnostics");
                        }

                        seenOptionalElement = true;
                    }
                    else if ((flags & ElementFlags.Required) != 0 && seenOptionalElement)
                    {
                        throw UnsupportedBindingFeature(
                            "required-after-optional tuple-element grammar diagnostics");
                    }

                    CheckSourceElementForBindingTypeNode(element);
                }

                _ = GetTypeFromTypeNode(node);
                return;
            }

            case Kind.UnionType:
            case Kind.IntersectionType:
                _ = node.ForEachChild(child =>
                {
                    CheckSourceElementForBindingTypeNode(child);
                    return false;
                });
                _ = GetTypeFromTypeNode(node);
                return;

            case Kind.TypeLiteral:
            {
                Node[] members = NodeAccessors.Members(node) ?? [];
                var propertyNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (Node member in members)
                {
                    if (member.Kind != Kind.PropertySignature)
                    {
                        throw UnsupportedBindingFeature(
                            "non-property members in destructuring type-literal annotations");
                    }

                    Node name = NodeAccessors.Name(member)
                        ?? throw new InvalidOperationException(
                            "PropertySignatureDeclaration has no name.");
                    string propertyName = AstApi.GetPropertyNameForPropertyNameNode(name);
                    if (propertyName == AstApi.InternalSymbolNameMissing ||
                        !propertyNames.Add(propertyName))
                    {
                        throw UnsupportedBindingFeature(
                            "computed or duplicate property diagnostics in destructuring type-literal annotations");
                    }
                }

                CheckInterfaceSourceElements(members);
                _ = GetTypeFromTypeNode(node);
                return;
            }

            case Kind.ParenthesizedType:
            case Kind.OptionalType:
            case Kind.RestType:
            case Kind.NamedTupleMember:
                _ = node.ForEachChild(child =>
                {
                    CheckSourceElementForBindingTypeNode(child);
                    return false;
                });
                return;

            case Kind.TypeOperator:
                throw UnsupportedBindingFeature(
                    "type operator annotations (readonly/unique symbol)");

            default:
                CheckSourceElementForVariableTypeNode(node);
                return;
        }
    }

    private static NotSupportedException UnsupportedBindingFeature(string feature) =>
        new(feature + " is outside the Checker/VariableBindings slice.");
}
