// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkArrayLiteral,
// createArrayLiteralType, isSpreadIntoCallOrNew, checkExpressionForMutableLocation,
// checkIteratedTypeOrElementType, getIteratedTypeOrElementType, isArrayLikeType,
// isMutableArrayLikeType, isTupleLikeType, createArrayType, createArrayTypeEx,
// getContextualTypeForElementExpression, getSpreadIndices,
// getTypeOfPropertyOfContextualType, getTypeOfConcretePropertyOfContextualType,
// getTypeFromIndexInfosOfContextualType, getApparentTypeOfContextualType,
// instantiateContextualType, pushCachedContextualType, isValidConstAssertionArgument,
// isConstContext, isConstTypeVariable, and getIndexedAccessTypeOrUndefined) and
// internal/checker/utilities.go (isTypeAssertion).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports array literal checking, spread and tuple inference,
// const-assertion context propagation, array-literal type caching, and focused indexed
// access/context helpers to TypeScriptCS. Reuses the shared contextual-type stack,
// mutable-location checker, array constructors, and ObjectLiterals helpers.
// Global Array and ReadonlyArray targets are resolved from real bound library
// declarations; unsupported iterable, mapped-type, inference-context, and
// structured indexed-access paths fail explicitly.

using System;
using System.Collections.Generic;
using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstHelpers = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private NodeLinkStore<ArrayLiteralLinks> _arrayLiteralLinks;

    /// <summary>
    /// Ports upstream <c>checkArrayLiteral</c>. Array elements are checked in source order,
    /// including spread and omitted elements, and the resulting tuple or array reference is
    /// wrapped with the upstream array-literal object flags.
    /// </summary>
    internal Type CheckArrayLiteral(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.ArrayLiteralExpression)
        {
            throw new ArgumentException("Expected an ArrayLiteralExpression node.", nameof(node));
        }

        EnsureArrayLiteralGlobalTypes();
        Node[] elements = NodeCasts.AsArrayLiteralExpression(node).Elements?.Nodes ?? [];
        var elementTypes = new Type[elements.Length];
        var elementInfos = new TupleElementInfo[elements.Length];
        // The shared PushCachedContextualType only derives object-literal element
        // contexts. Seed the shared contextual stack with Go array-element semantics
        // before invoking the unified apparent-type helper.
        Type? cachedContextualType = GetArrayLiteralContextualType(node, ContextFlags.None);
        PushContextualType(node, cachedContextualType, isCache: true);
        bool inDestructuringPattern = AstHelpers.IsAssignmentTarget(node);
        bool inConstContext = IsArrayLiteralConstContext(node);
        Type? contextualType = GetApparentTypeOfContextualType(node, ContextFlags.None);
        bool inTupleContext = IsSpreadIntoCallOrNew(node) ||
            (contextualType is not null && SomeType(contextualType, type =>
                IsTupleLikeType(type) ||
                (IsArrayLiteralGenericMappedType(type) &&
                 type.AsMappedType().NameType() is null &&
                 GetArrayLiteralHomomorphicTypeVariable(type.AsMappedType().Target() ?? type) is not null)));
        bool hasOmittedExpression = false;
        for (int index = 0; index < elements.Length; index++)
        {
            Node element = elements[index];
            if (AstHelpers.IsSpreadElement(element))
            {
                Node? spreadExpressionNode = NodeCasts.AsSpreadElement(element).Expression;
                if (spreadExpressionNode is null)
                {
                    throw new InvalidOperationException("Spread element has no expression.");
                }

                Type spreadType = CheckArrayLiteralChildExpression(spreadExpressionNode, checkMode);
                if (IsArrayLikeType(spreadType))
                {
                    elementTypes[index] = spreadType;
                    elementInfos[index] = new TupleElementInfo(ElementFlags.Variadic);
                }
                else if (inDestructuringPattern)
                {
                    // A non-array spread in an assignment target acts as a rest element and
                    // only supplies the contextual element type for the assignment source.
                    Type? restElementType = GetIndexTypeOfType(
                        spreadType,
                        RequireInitializedType(NumberType, nameof(NumberType)));
                    if (restElementType is null)
                    {
                        restElementType = GetIteratedTypeOrElementType(
                            IterationUse.Destructuring,
                            spreadType,
                            RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                            errorNode: null,
                            checkAssignability: false);
                        restElementType ??= RequireInitializedType(UnknownType, nameof(UnknownType));
                    }

                    elementTypes[index] = restElementType;
                    elementInfos[index] = new TupleElementInfo(ElementFlags.Rest);
                }
                else
                {
                    elementTypes[index] = CheckIteratedTypeOrElementType(
                        IterationUse.Spread,
                        spreadType,
                        RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                        spreadExpressionNode);
                    elementInfos[index] = new TupleElementInfo(ElementFlags.Rest);
                }
            }
            else if (ExactOptionalPropertyTypes && AstHelpers.IsOmittedExpression(element))
            {
                hasOmittedExpression = true;
                elementTypes[index] = RequireInitializedType(
                    UndefinedOrMissingType,
                    nameof(UndefinedOrMissingType));
                elementInfos[index] = new TupleElementInfo(ElementFlags.Optional);
            }
            else
            {
                Type type = CheckArrayLiteralElementForMutableLocation(element, checkMode);
                elementTypes[index] = AddOptionalityEx(type, isProperty: true, hasOmittedExpression);
                elementInfos[index] = new TupleElementInfo(
                    hasOmittedExpression ? ElementFlags.Optional : ElementFlags.Required);
                if (inTupleContext &&
                    (checkMode & CheckMode.Inferential) != 0 &&
                    (checkMode & CheckMode.SkipContextSensitive) == 0 &&
                    IsContextSensitive(element))
                {
                    throw new NotSupportedException(
                        "Array literal intra-expression inference sites require the checker inference-context slice.");
                }
            }
        }

        PopContextualType();
        if (inDestructuringPattern)
        {
            return CreateTupleTypeEx(elementTypes, elementInfos, isReadonly: false);
        }

        if ((checkMode & CheckMode.ForceTuple) != 0 || inConstContext || inTupleContext)
        {
            bool isReadonly = inConstContext &&
                !(contextualType is not null && SomeType(contextualType, IsMutableArrayLikeType));
            return CreateArrayLiteralType(
                CreateTupleTypeEx(elementTypes, elementInfos, isReadonly));
        }

        Type elementType;
        if (elementTypes.Length != 0)
        {
            for (int index = 0; index < elementTypes.Length; index++)
            {
                if ((elementInfos[index].FlagsData & ElementFlags.Variadic) != 0)
                {
                    elementTypes[index] = GetIndexedAccessTypeOrUndefined(
                        elementTypes[index],
                        RequireInitializedType(NumberType, nameof(NumberType)),
                        AccessFlags.None,
                        accessNode: null,
                        alias: null) ?? RequireInitializedType(AnyType, nameof(AnyType));
                }
            }

            elementType = GetArrayLiteralSubtypeReducedUnion(elementTypes);
        }
        else
        {
            elementType = StrictNullChecks
                ? RequireInitializedType(ImplicitNeverType, nameof(ImplicitNeverType))
                : RequireInitializedType(UndefinedWideningType, nameof(UndefinedWideningType));
        }

        return CreateArrayLiteralType(CreateArrayTypeEx(elementType, inConstContext));
    }

    /// <summary>
    /// Performs the primitive-only portion of upstream <c>getUnionTypeEx</c> with
    /// <c>UnionReductionSubtype</c>. Upstream subtypes are only examined for object
    /// constituents; that structured path remains an explicit boundary in this slice.
    /// </summary>
    private Type GetArrayLiteralSubtypeReducedUnion(Type[] types)
    {
        if (types.Length < 2)
        {
            return GetUnionTypeEx(types, UnionReduction.Literal, alias: null, origin: null);
        }

        if (ContainsStructuredArrayLiteralElement(types))
        {
            throw new NotSupportedException(
                "Array literal subtype reduction with object element types requires the structured subtype-relation slice.");
        }

        bool includesVoid = false;
        for (int index = 0; index < types.Length; index++)
        {
            includesVoid |= (types[index].Flags() & TypeFlags.Void) != 0;
        }

        Type[] reduced = types;
        if (includesVoid)
        {
            var withoutUndefined = new List<Type>(types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & TypeFlags.Undefined) == 0)
                {
                    withoutUndefined.Add(types[index]);
                }
            }

            reduced = withoutUndefined.ToArray();
        }

        return GetUnionTypeEx(reduced, UnionReduction.Literal, alias: null, origin: null);
    }

    private static bool ContainsStructuredArrayLiteralElement(Type[] types)
    {
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                if (ContainsStructuredArrayLiteralElement(type.Types() ?? []))
                {
                    return true;
                }
            }
            else if ((type.Flags() & (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive)) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>createArrayLiteralType</c> with cached reference identity.</summary>
    internal Type CreateArrayLiteralType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) == 0)
        {
            return type;
        }

        var key = new CachedTypeKey(CachedTypeKind.ArrayLiteralType, type.Id());
        CachedTypes ??= new Dictionary<CachedTypeKey, Type>();
        if (CachedTypes.TryGetValue(key, out Type? cached))
        {
            return cached;
        }

        Type literalType = CloneTypeReference(type);
        literalType.ObjectFlagsValue |=
            ObjectFlags.ArrayLiteral | ObjectFlags.ContainsObjectOrArrayLiteral;
        CachedTypes[key] = literalType;
        return literalType;
    }

    /// <summary>Returns whether the array literal is directly in a spread argument of a call or new expression.</summary>
    internal static bool IsSpreadIntoCallOrNew(Node node)
    {
        Node? parent = WalkUpParenthesizedExpressions(node.Parent);
        return parent is not null &&
               parent.Kind == Kind.SpreadElement &&
               parent.Parent is not null &&
               parent.Parent.Kind is Kind.CallExpression or Kind.NewExpression;
    }

    /// <summary>Returns a narrowed element, spread, or literal type in array context.</summary>
    private Type CheckArrayLiteralChildExpression(Node node, CheckMode checkMode)
    {
        Node unwrapped = node;
        while (unwrapped.Kind == Kind.ParenthesizedExpression)
        {
            unwrapped = NodeCasts.AsParenthesizedExpression(unwrapped).Expression
                ?? throw new InvalidOperationException("Parenthesized expression has no inner expression.");
        }

        if (unwrapped.Kind == Kind.ArrayLiteralExpression)
        {
            return CheckArrayLiteral(unwrapped, checkMode);
        }

        if (IsConstAssertionExpression(unwrapped))
        {
            return CheckConstAssertionExpression(unwrapped, checkMode);
        }

        if (unwrapped.Kind == Kind.OmittedExpression)
        {
            return RequireInitializedType(UndefinedWideningType, nameof(UndefinedWideningType));
        }

        return CheckExpressionEx(node, checkMode);
    }

    /// <summary>
    /// Ports the const-assertion branch used by expressions nested inside an array literal.
    /// The array checker already provides the const-context propagation and literal freshness.
    /// </summary>
    internal Type CheckConstAssertionExpression(Node node, CheckMode checkMode)
    {
        if (!IsConstAssertionExpression(node))
        {
            throw new ArgumentException("Expected an assertion expression with a const type reference.", nameof(node));
        }

        Node expression = NodeAccessors.Expression(node)
            ?? throw new InvalidOperationException("Assertion expression has no inner expression.");
        Type expressionType = CheckArrayLiteralChildExpression(expression, checkMode);
        if (!IsValidConstAssertionArgument(expression))
        {
            _ = Error(
                expression,
                DiagnosticMessages.AConstAssertionCanOnlyBeAppliedToReferencesToEnumMembersOrStringNumberBooleanArrayOrObjectLiterals);
        }

        return GetRegularTypeOfLiteralType(expressionType)
            ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
    }

    /// <summary>Returns whether an assertion expression is the upstream <c>as const</c> or <c>&lt;const&gt;</c> form.</summary>
    private static bool IsConstAssertionExpression(Node node) =>
        node.Kind is Kind.AsExpression or Kind.TypeAssertionExpression &&
        IsConstAssertion(node);

    /// <summary>
    /// Ports upstream <c>isValidConstAssertionArgument</c> for literal and array arguments.
    /// Property/element enum-member cases require entity-name resolution and fail explicitly.
    /// </summary>
    private bool IsValidConstAssertionArgument(Node node)
    {
        switch (node.Kind)
        {
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.ArrayLiteralExpression:
            case Kind.ObjectLiteralExpression:
            case Kind.TemplateExpression:
                return true;
            case Kind.ParenthesizedExpression:
                return IsValidConstAssertionArgument(
                    NodeCasts.AsParenthesizedExpression(node).Expression
                    ?? throw new InvalidOperationException("Parenthesized expression has no inner expression."));
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression prefix = NodeCasts.AsPrefixUnaryExpression(node);
                Node operand = prefix.Operand
                    ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
                return (prefix.Operator == Kind.MinusToken &&
                        operand.Kind is Kind.NumericLiteral or Kind.BigIntLiteral) ||
                       (prefix.Operator == Kind.PlusToken && operand.Kind == Kind.NumericLiteral);
            }
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                throw new NotSupportedException(
                    "Const assertions on enum references require entity-name resolution outside Checker/ArrayLiterals.");
            default:
                return false;
        }
    }

    /// <summary>
    /// Ports the array-relevant branches of upstream <c>isConstContext</c>, including
    /// propagation through nested arrays, spreads, parentheses, and property assignments.
    /// </summary>
    internal bool IsArrayLiteralConstContext(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        if (IsConstAssertion(parent))
        {
            return true;
        }

        if (IsValidConstAssertionArgument(node) &&
            IsConstTypeVariable(GetArrayLiteralContextualType(node, ContextFlags.None), depth: 0))
        {
            return true;
        }

        if (parent.Kind is Kind.ParenthesizedExpression or Kind.ArrayLiteralExpression or Kind.SpreadElement &&
            IsArrayLiteralConstContext(parent))
        {
            return true;
        }

        return parent.Kind is Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment or Kind.TemplateSpan &&
               parent.Parent is not null &&
               IsArrayLiteralConstContext(parent.Parent);
    }

    /// <summary>Ports upstream <c>isConstTypeVariable</c> for the supported constrained type kinds.</summary>
    private bool IsConstTypeVariable(Type? type, int depth)
    {
        if (depth >= 5 || type is null)
        {
            return false;
        }

        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            Symbol? symbol = type.SymbolValue;
            Node[]? declarations = symbol?.Declarations();
            if (declarations is null)
            {
                return false;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstHelpers.HasSyntacticModifier(declarations[index], ModifierFlags.Const))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsConstTypeVariable(types[index], depth))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.IndexedAccess) != 0)
        {
            return IsConstTypeVariable(type.AsIndexedAccessType().ObjectTypeData, depth + 1);
        }

        if ((flags & TypeFlags.Conditional) != 0)
        {
            throw new NotSupportedException(
                "Conditional const type variables require conditional-type constraint resolution.");
        }

        if ((flags & TypeFlags.Substitution) != 0)
        {
            return IsConstTypeVariable(type.AsSubstitutionType().BaseTypeData, depth);
        }

        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            Type? typeVariable = GetArrayLiteralHomomorphicTypeVariable(type);
            return typeVariable is not null && IsConstTypeVariable(typeVariable, depth);
        }

        if (IsGenericTupleType(type))
        {
            Type[] elements = GetElementTypes(type) ?? [];
            TupleElementInfo[] infos = type.TargetTupleType()!.ElementInfosData ?? [];
            for (int index = 0; index < elements.Length; index++)
            {
                if (index < infos.Length &&
                    (infos[index].FlagsData & ElementFlags.Variadic) != 0 &&
                    IsConstTypeVariable(elements[index], depth))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Adapts the shared mutable-location checker to array elements. Ordinary elements
    /// delegate to the unified <c>CheckExpressionForMutableLocation</c>; array literals,
    /// const assertions, omitted elements, and const contexts remain array-specific so
    /// Go parent-array contextual propagation is preserved.
    /// </summary>
    private Type CheckArrayLiteralElementForMutableLocation(Node node, CheckMode checkMode)
    {
        bool inConstContext = IsArrayLiteralConstContext(node);
        bool requiresArrayDispatch = RequiresArrayLiteralDispatch(node);
        Type? contextualType = GetArrayLiteralContextualType(node, ContextFlags.None);
        PushContextualType(node, contextualType, isCache: false);
        try
        {
            if (!inConstContext && !requiresArrayDispatch)
            {
                return CheckExpressionForMutableLocation(node, checkMode);
            }

            Type type = requiresArrayDispatch
                ? CheckArrayLiteralChildExpression(node, checkMode)
                : CheckExpressionForObjectLiteralSlice(node, checkMode);
            if (inConstContext)
            {
                return GetRegularTypeOfLiteralType(type)
                    ?? throw new InvalidOperationException("Regular literal type resolution returned null.");
            }

            if (IsTypeAssertionForObjectLiteral(node))
            {
                return type;
            }

            Type? instantiatedContextualType = InstantiateContextualTypeForObjectLiteral(
                contextualType,
                node,
                ContextFlags.None);
            return GetWidenedLiteralLikeTypeForObjectLiteral(type, instantiatedContextualType);
        }
        finally
        {
            PopContextualType();
        }
    }

    private static bool RequiresArrayLiteralDispatch(Node node)
    {
        Node unwrapped = node;
        while (unwrapped.Kind == Kind.ParenthesizedExpression)
        {
            unwrapped = NodeCasts.AsParenthesizedExpression(unwrapped).Expression
                ?? throw new InvalidOperationException("Parenthesized expression has no inner expression.");
        }

        return unwrapped.Kind is Kind.ArrayLiteralExpression or Kind.OmittedExpression ||
               IsConstAssertionExpression(unwrapped);
    }

    /// <summary>Resolves contextual types for array elements using the shared contextual stack.</summary>
    private Type? GetArrayLiteralContextualType(Node node, ContextFlags contextFlags)
    {
        if ((node.Flags & NodeFlags.InWithStatement) != 0)
        {
            return null;
        }

        int cachedIndex = FindContextualNode(node, includeCaches: contextFlags == ContextFlags.None);
        if (cachedIndex >= 0)
        {
            return _contextualInfos[cachedIndex].Type;
        }

        Node? parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        switch (parent.Kind)
        {
            case Kind.ArrayLiteralExpression:
            {
                // The parent array literal seeded its contextual cache before checking
                // elements, so the shared apparent-type helper sees the Go parent type.
                Type? contextualType = GetApparentTypeOfContextualType(parent, contextFlags);
                Node[] elements = NodeCasts.AsArrayLiteralExpression(parent).Elements?.Nodes ?? [];
                int elementIndex = Array.IndexOf(elements, node);
                if (elementIndex < 0)
                {
                    return null;
                }

                (int firstSpreadIndex, int lastSpreadIndex) = GetSpreadIndices(parent);
                return GetContextualTypeForElementExpression(
                    contextualType,
                    elementIndex,
                    elements.Length,
                    firstSpreadIndex,
                    lastSpreadIndex);
            }
            case Kind.TypeAssertionExpression:
            case Kind.AsExpression:
                if (IsConstAssertion(parent))
                {
                    return GetArrayLiteralContextualType(parent, contextFlags);
                }

                return NodeAccessors.Type(parent) is { } typeNode
                    ? GetTypeFromTypeNode(typeNode)
                    : null;
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return GetArrayLiteralContextualType(parent, contextFlags);
            default:
                if (contextFlags == ContextFlags.None)
                {
                    return GetContextualType(node);
                }

                throw new NotSupportedException(
                    "Context flags other than ContextFlags.None require the full contextual-type slice.");
        }
    }

    /// <summary>Returns first and last spread element indices, cached on the array-literal node links.</summary>
    private (int First, int Last) GetSpreadIndices(Node node)
    {
        ArrayLiteralLinks links = _arrayLiteralLinks.Get(node);
        if (!links.IndicesComputed)
        {
            int first = -1;
            int last = -1;
            Node[] elements = NodeCasts.AsArrayLiteralExpression(node).Elements?.Nodes ?? [];
            for (int index = 0; index < elements.Length; index++)
            {
                if (AstHelpers.IsSpreadElement(elements[index]))
                {
                    if (first < 0)
                    {
                        first = index;
                    }

                    last = index;
                }
            }

            links.FirstSpreadIndex = first;
            links.LastSpreadIndex = last;
            links.IndicesComputed = true;
        }

        return (links.FirstSpreadIndex, links.LastSpreadIndex);
    }

    /// <summary>Ports upstream <c>getContextualTypeForElementExpression</c> for tuples and arrays.</summary>
    private Type? GetContextualTypeForElementExpression(
        Type? type,
        int index,
        int length,
        int firstSpreadIndex,
        int lastSpreadIndex)
    {
        if (type is null)
        {
            return null;
        }

        return MapTypeEx(type, current =>
        {
            if (IsTupleType(current))
            {
                TupleType tuple = current.TargetTupleType()!;
                Type[] typeArguments = GetTypeArguments(current) ?? [];
                if ((firstSpreadIndex < 0 || index < firstSpreadIndex) && index < tuple.FixedLengthData)
                {
                    bool isOptional = (tuple.ElementInfosData![index].FlagsData & ElementFlags.Optional) != 0;
                    return RemoveMissingType(typeArguments[index], isOptional);
                }

                int offset = 0;
                if (length >= 0 && (lastSpreadIndex < 0 || index > lastSpreadIndex))
                {
                    offset = length - index;
                }

                int fixedEndLength = 0;
                if (offset > 0 && (tuple.CombinedFlags & ElementFlags.Variable) != 0)
                {
                    fixedEndLength = GetEndElementCount(tuple, ElementFlags.Fixed);
                }

                if (offset > 0 && offset <= fixedEndLength)
                {
                    return typeArguments[GetTypeReferenceArity(current) - offset];
                }

                int tupleIndex = tuple.FixedLengthData;
                if (firstSpreadIndex >= 0)
                {
                    tupleIndex = Math.Min(tupleIndex, firstSpreadIndex);
                }

                int endSkipCount = fixedEndLength;
                if (length >= 0 && lastSpreadIndex >= 0)
                {
                    endSkipCount = Math.Min(fixedEndLength, length - lastSpreadIndex);
                }

                return GetElementTypeOfSliceOfTupleType(
                    current,
                    tupleIndex,
                    endSkipCount,
                    writing: false,
                    noReductions: true);
            }

            if (firstSpreadIndex < 0 || index < firstSpreadIndex)
            {
                Type? propertyType = GetTypeOfPropertyOfContextualType(
                    current,
                    index.ToString(CultureInfo.InvariantCulture),
                    nameType: null);
                if (propertyType is not null)
                {
                    return propertyType;
                }
            }

            return GetIteratedTypeOrElementType(
                IterationUse.Element,
                current,
                RequireInitializedType(UndefinedType, nameof(UndefinedType)),
                errorNode: null,
                checkAssignability: false);
        }, noReductions: true);
    }

    /// <summary>Ports upstream <c>getTypeOfPropertyOfContextualType</c> for concrete and union types.</summary>
    private Type? GetTypeOfPropertyOfContextualType(Type type, string name, Type? nameType)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            if ((type.Flags() & TypeFlags.Never) != 0)
            {
                return type;
            }

            return GetTypeOfPropertyOfContextualTypeWorker(type, name, nameType);
        }

        return MapTypeEx(
            type,
            current => GetTypeOfPropertyOfContextualTypeWorker(current, name, nameType),
            noReductions: true);
    }

    private Type? GetTypeOfPropertyOfContextualTypeWorker(Type type, string name, Type? nameType)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            var types = new List<Type>();
            List<Type>? indexInfoCandidates = null;
            bool ignoreIndexInfos = false;
            Type[] constituents = type.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                Type constituent = constituents[index];
                if ((constituent.Flags() & TypeFlags.Object) == 0)
                {
                    continue;
                }

                if (IsArrayLiteralGenericMappedType(constituent))
                {
                    throw new NotSupportedException(
                        "Contextual properties of generic mapped types require mapped-type instantiation.");
                }

                Type? propertyType = GetTypeOfConcretePropertyOfContextualType(constituent, name);
                if (propertyType is null)
                {
                    if (!ignoreIndexInfos)
                    {
                        indexInfoCandidates ??= [];
                        indexInfoCandidates.Add(constituent);
                    }

                    continue;
                }

                ignoreIndexInfos = true;
                indexInfoCandidates = null;
                AppendContextualPropertyTypeConstituent(types, propertyType);
            }

            if (indexInfoCandidates is not null)
            {
                for (int index = 0; index < indexInfoCandidates.Count; index++)
                {
                    AppendContextualPropertyTypeConstituent(
                        types,
                        GetTypeFromIndexInfosOfContextualType(indexInfoCandidates[index], name, nameType));
                }
            }

            if (types.Count == 0)
            {
                return null;
            }

            return types.Count == 1 ? types[0] : GetIntersectionType(types.ToArray());
        }

        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return null;
        }

        if (IsArrayLiteralGenericMappedType(type))
        {
            throw new NotSupportedException(
                "Generic mapped contextual properties require mapped-type instantiation.");
        }

        Type? result = GetTypeOfConcretePropertyOfContextualType(type, name);
        return result ?? GetTypeFromIndexInfosOfContextualType(type, name, nameType);
    }

    private void AppendContextualPropertyTypeConstituent(List<Type> types, Type? type)
    {
        if (type is null)
        {
            return;
        }

        if ((type.Flags() & TypeFlags.Any) != 0)
        {
            types.Add(RequireInitializedType(UnknownType, nameof(UnknownType)));
            return;
        }

        types.Add(type);
    }

    private Type? GetTypeOfConcretePropertyOfContextualType(Type type, string name)
    {
        Symbol? property = GetPropertyOfTypeEx(
            type,
            name,
            skipObjectFunctionPropertyAugment: true,
            includeTypeOnlyMembers: false);
        if (property is null || IsCircularMappedProperty(property))
        {
            return null;
        }

        return RemoveMissingType(
            GetTypeOfSymbol(property),
            (property.Flags() & SymbolFlags.Optional) != 0);
    }

    private Type? GetTypeFromIndexInfosOfContextualType(Type type, string name, Type? nameType)
    {
        if (IsTupleType(type) &&
            JsNumber.IsNumericLiteralName(name) &&
            JsNumber.FromString(name).Value >= 0)
        {
            Type? restType = GetElementTypeOfSliceOfTupleType(
                type,
                type.TargetTupleType()!.FixedLengthData,
                endSkipCount: 0,
                writing: false,
                noReductions: true);
            if (restType is not null)
            {
                return restType;
            }
        }

        IndexInfo[]? indexInfos = GetIndexInfosOfStructuredType(type);
        if (indexInfos is null || indexInfos.Length == 0)
        {
            return null;
        }

        nameType ??= GetStringLiteralType(name);
        return FindApplicableIndexInfo(indexInfos, nameType)?.ValueTypeData;
    }

    private bool IsCircularMappedProperty(Symbol symbol)
    {
        if ((symbol.CheckFlags() & CheckFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Circular mapped-property detection requires the mapped-type resolution stack.");
        }

        return false;
    }

    private static bool IsArrayLiteralGenericMappedType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) != 0)
        {
            throw new NotSupportedException(
                "Generic mapped-type detection for array literals requires the mapped-type constraint slice.");
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkIteratedTypeOrElementType</c> for array-like values.</summary>
    internal Type CheckIteratedTypeOrElementType(
        IterationUse use,
        Type inputType,
        Type sentType,
        Node? errorNode)
    {
        if (IsTypeAny(inputType))
        {
            return inputType;
        }

        return GetIteratedTypeOrElementType(use, inputType, sentType, errorNode, checkAssignability: true)
            ?? RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Ports upstream <c>getIteratedTypeOrElementType</c> for arrays, tuples, and strings.</summary>
    internal Type? GetIteratedTypeOrElementType(
        IterationUse use,
        Type inputType,
        Type sentType,
        Node? errorNode,
        bool checkAssignability)
    {
        _ = sentType;
        if ((use & IterationUse.AllowsAsyncIterablesFlag) != 0)
        {
            throw new NotSupportedException(
                "Async iteration requires Checker/IterationTypes global resolvers.");
        }

        if (ReferenceEquals(inputType, NeverType))
        {
            if (errorNode is not null)
            {
                throw new NotSupportedException(
                    "Type-not-iterable diagnostics require the Checker/IterationTypes slice.");
            }

            return null;
        }

        Type arrayType = inputType;
        bool hasStringConstituent = false;
        if ((use & IterationUse.AllowsStringInputFlag) != 0)
        {
            if ((arrayType.Flags() & TypeFlags.Union) != 0)
            {
                Type[] inputTypes = inputType.Types() ?? [];
                var filteredTypes = new List<Type>(inputTypes.Length);
                bool changed = false;
                for (int index = 0; index < inputTypes.Length; index++)
                {
                    if ((inputTypes[index].Flags() & TypeFlags.StringLike) == 0)
                    {
                        filteredTypes.Add(inputTypes[index]);
                    }
                    else
                    {
                        changed = true;
                    }
                }

                if (changed)
                {
                    arrayType = GetUnionTypeEx(
                        filteredTypes.ToArray(),
                        UnionReduction.Subtype,
                        alias: null,
                        origin: null);
                }
            }
            else if ((arrayType.Flags() & TypeFlags.StringLike) != 0)
            {
                arrayType = RequireInitializedType(NeverType, nameof(NeverType));
            }

            hasStringConstituent = !ReferenceEquals(arrayType, inputType);
            if (hasStringConstituent && (arrayType.Flags() & TypeFlags.Never) != 0)
            {
                return RequireInitializedType(StringType, nameof(StringType));
            }
        }

        if (!IsArrayLikeType(arrayType))
        {
            if (ResolveName(
                    location: null,
                    "Iterable",
                    SymbolFlags.Type,
                    nameNotFoundMessage: null,
                    isUse: false,
                    excludeGlobals: false) is not null)
            {
                throw new NotSupportedException(
                    "Iterable protocol resolution requires the Checker/IterationTypes slice.");
            }

            if (hasStringConstituent)
            {
                return RequireInitializedType(StringType, nameof(StringType));
            }

            if (errorNode is not null)
            {
                throw new NotSupportedException(
                    "Type-not-iterable diagnostics require the Checker/IterationTypes slice.");
            }

            return null;
        }

        Type? arrayElementType = GetIndexTypeOfType(
            arrayType,
            RequireInitializedType(NumberType, nameof(NumberType)));
        if (arrayElementType is null && IsTupleType(arrayType))
        {
            arrayElementType = GetElementTypeOfSliceOfTupleType(
                arrayType,
                index: 0,
                endSkipCount: 0,
                writing: false,
                noReductions: false);
        }

        if (hasStringConstituent && arrayElementType is not null)
        {
            if ((arrayElementType.Flags() & TypeFlags.StringLike) != 0 &&
                CompilerOptions?.NoUncheckedIndexedAccess != Tristate.TSTrue)
            {
                return RequireInitializedType(StringType, nameof(StringType));
            }

            Type[] union = CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue
                ? [arrayElementType, RequireInitializedType(StringType, nameof(StringType)), RequireInitializedType(UndefinedType, nameof(UndefinedType))]
                : [arrayElementType, RequireInitializedType(StringType, nameof(StringType))];
            return GetUnionTypeEx(union, UnionReduction.Subtype, alias: null, origin: null);
        }

        if ((use & IterationUse.PossiblyOutOfBounds) != 0)
        {
            return arrayElementType is null
                ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
                : GetUnionTypeEx(
                    [arrayElementType, RequireInitializedType(UndefinedType, nameof(UndefinedType))],
                    UnionReduction.Subtype,
                    alias: null,
                    origin: null);
        }

        return arrayElementType;
    }

    /// <summary>Returns whether a type is assignable to ReadonlyArray&lt;any&gt; or is an array/tuple reference.</summary>
    internal bool IsArrayLikeType(Type type)
    {
        if (IsArrayType(type))
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Nullable) != 0)
        {
            return false;
        }

        if (IsTupleType(type))
        {
            // Every tuple is assignable to ReadonlyArray<any>. Upstream obtains this through
            // the relation checker, which resolves the tuple's declared members; preserve that
            // observable MembersResolved state while the full interface-target relation slice
            // remains outside this module.
            PrepareTupleMembersForRelation(type);
            return true;
        }

        EnsureArrayLiteralGlobalTypes();
        return IsTypeAssignableTo(
            type,
            RequireInitializedType(AnyReadonlyArrayType, nameof(AnyReadonlyArrayType)));
    }

    /// <summary>Returns whether a type is assignable to mutable Array&lt;any&gt; or is a mutable array/tuple.</summary>
    internal bool IsMutableArrayLikeType(Type type)
    {
        if (IsMutableArrayOrTuple(type))
        {
            return true;
        }

        if ((type.Flags() & (TypeFlags.Any | TypeFlags.Nullable | TypeFlags.Never)) != 0)
        {
            return false;
        }

        if (IsTupleType(type) || IsReadonlyArrayType(type))
        {
            // Mutable tuples already returned above; readonly tuples and ReadonlyArray are
            // not assignable to Array<any>. The upstream relation still resolves tuple members.
            if (IsTupleType(type))
            {
                PrepareTupleMembersForRelation(type);
            }

            return false;
        }

        EnsureArrayLiteralGlobalTypes();
        return IsTypeAssignableTo(
            type,
            RequireInitializedType(AnyArrayType, nameof(AnyArrayType)));
    }

    /// <summary>Ports upstream <c>isTupleLikeType</c> for tuples, numeric properties, and fixed-length arrays.</summary>
    internal bool IsTupleLikeType(Type type)
    {
        if (IsTupleType(type) ||
            ((type.Flags() & TypeFlags.Object) != 0 && GetPropertyOfObjectType(type, "0") is not null))
        {
            return true;
        }

        if (IsArrayLikeType(type))
        {
            Symbol? lengthSymbol = (type.Flags() & TypeFlags.Object) != 0
                ? GetPropertyOfObjectType(type, "length")
                : null;
            Type? lengthType = lengthSymbol is null ? null : GetTypeOfSymbol(lengthSymbol);
            if (lengthType is not null)
            {
                return EveryType(
                    lengthType,
                    current => (current.Flags() & TypeFlags.NumberLiteral) != 0);
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves the real global Array and ReadonlyArray declared types from bound library
    /// symbols. Program.NewChecker currently stops before global built-in type loading, so
    /// this slice performs the same symbol-to-declared-type step on first array use.
    /// </summary>
    internal void EnsureArrayLiteralGlobalTypes()
    {
        if (GlobalArrayType is not null &&
            GlobalReadonlyArrayType is not null &&
            AnyArrayType is not null &&
            AnyReadonlyArrayType is not null)
        {
            return;
        }

        if (GlobalArrayType is null)
        {
            Symbol? arraySymbol = ResolveName(
                location: null,
                "Array",
                SymbolFlags.Type,
                nameNotFoundMessage: null,
                isUse: false,
                excludeGlobals: false);
            if (arraySymbol is null ||
                (arraySymbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) == 0)
            {
                throw new NotSupportedException(
                    "Array literal checking requires the real global Array interface from bound library files.");
            }

            Type declared = GetDeclaredTypeOfSymbol(arraySymbol);
            int arrayTypeParameterCount = declared.AsInterfaceType()?.TypeParameters()?.Length ?? -1;
            if (arrayTypeParameterCount != 1)
            {
                throw new InvalidOperationException(
                    $"Global type 'Array' must have 1 type parameter (resolved {arrayTypeParameterCount.ToString(CultureInfo.InvariantCulture)}).");
            }

            GlobalArrayType = declared;
        }

        AnyType ??= RequireInitializedType(AnyType, nameof(AnyType));
        AnyArrayType ??= CreateTypeReference(GlobalArrayType, [AnyType!]);

        if (GlobalReadonlyArrayType is null)
        {
            Symbol? readonlyArraySymbol = ResolveName(
                location: null,
                "ReadonlyArray",
                SymbolFlags.Type,
                nameNotFoundMessage: null,
                isUse: false,
                excludeGlobals: false);
            Type? readonlyArrayType = null;
            if (readonlyArraySymbol is not null &&
                (readonlyArraySymbol.Flags() & (SymbolFlags.Class | SymbolFlags.Interface)) != 0)
            {
                Type candidate = GetDeclaredTypeOfSymbol(readonlyArraySymbol);
                if (candidate.AsInterfaceType()?.TypeParameters()?.Length == 1)
                {
                    readonlyArrayType = candidate;
                }
            }

            GlobalReadonlyArrayType = readonlyArrayType ?? GlobalArrayType;
        }

        AnyReadonlyArrayType ??= CreateTypeReference(GlobalReadonlyArrayType, [AnyType!]);
    }

    /// <summary>
    /// Ports upstream <c>getIndexedAccessTypeOrUndefined</c> for arrays, tuples, unions,
    /// and concrete string/number literal properties used by array literal spread typing.
    /// </summary>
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
        if (CompilerOptions?.NoUncheckedIndexedAccess == Tristate.TSTrue &&
            (accessFlags & AccessFlags.ExpressionPosition) != 0)
        {
            accessFlags |= AccessFlags.IncludeUndefined;
        }

        if ((objectType.Flags() & TypeFlags.AnyOrUnknown) != 0)
        {
            if ((objectType.Flags() & TypeFlags.Union) != 0)
            {
                return MapTypeEx(
                    objectType,
                    current => GetIndexedAccessTypeOrUndefined(
                        current,
                        indexType,
                        accessFlags,
                        accessNode,
                        alias),
                    noReductions: false);
            }

            return objectType;
        }

        if ((objectType.Flags() & TypeFlags.Union) != 0)
        {
            return MapTypeEx(
                objectType,
                current => GetIndexedAccessTypeOrUndefined(
                    current,
                    indexType,
                    accessFlags,
                    accessNode,
                    alias),
                noReductions: false);
        }

        if (IsArrayType(objectType) || IsTupleType(objectType))
        {
            return GetArrayLiteralElementTypeForIndex(objectType, indexType, accessFlags, accessNode);
        }

        if ((indexType.Flags() & (TypeFlags.Instantiable | TypeFlags.Index)) != 0)
        {
            throw new NotSupportedException(
                "Generic indexed-access type construction requires Checker/IndexedAccess.");
        }

        if ((indexType.Flags() & TypeFlags.Union) != 0)
        {
            var propertyTypes = new List<Type>();
            Type[] indexTypes = indexType.Types() ?? [];
            for (int index = 0; index < indexTypes.Length; index++)
            {
                Type? propertyType = GetIndexedAccessTypeOrUndefined(
                    objectType,
                    indexTypes[index],
                    accessFlags,
                    accessNode,
                    alias);
                if (propertyType is null)
                {
                    return null;
                }

                propertyTypes.Add(propertyType);
            }

            return GetUnionTypeEx(
                propertyTypes.ToArray(),
                UnionReduction.Literal,
                alias,
                origin: null);
        }

        string? propertyName = GetArrayLiteralIndexPropertyName(indexType);
        if (propertyName is not null)
        {
            Symbol? property = GetPropertyOfType(objectType, propertyName);
            if (property is not null)
            {
                Type propertyType = GetTypeOfSymbol(property);
                return IncludeUndefinedInIndexedAccess(propertyType, accessFlags);
            }
        }

        if ((indexType.Flags() & TypeFlags.Nullable) == 0 &&
            IsTypeAssignableToKind(
                indexType,
                TypeFlags.StringLike | TypeFlags.NumberLike | TypeFlags.ESSymbolLike))
        {
            IndexInfo? indexInfo = GetApplicableIndexInfo(objectType, indexType);
            indexInfo ??= GetIndexInfoOfType(
                objectType,
                RequireInitializedType(StringType, nameof(StringType)));
            if (indexInfo is not null)
            {
                return IncludeUndefinedInIndexedAccess(indexInfo.ValueTypeData!, accessFlags);
            }
        }

        return null;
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
                    return IncludeUndefinedInIndexedAccess(typeArguments[tupleIndex], accessFlags);
                }

                if (value == tupleIndex && tupleIndex >= 0)
                {
                    Type? restType = GetTupleElementTypeOutOfStartCount(
                        objectType,
                        numericIndex.Value,
                        (accessFlags & AccessFlags.IncludeUndefined) != 0
                            ? RequireInitializedType(MissingType, nameof(MissingType))
                            : null);
                    return restType is null
                        ? null
                        : IncludeUndefinedInIndexedAccess(restType, accessFlags);
                }

                return null;
            }

            if (ReferenceEquals(indexType, NumberType) ||
                ((indexType.Flags() & TypeFlags.NumberLike) != 0 &&
                 (indexType.Flags() & TypeFlags.NumberLiteral) == 0))
            {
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

    private Type? GetArrayLiteralHomomorphicTypeVariable(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Mapped) == 0 || type.AsMappedType().ConstraintType() is null)
        {
            return null;
        }

        Type? constraintType = GetActualTypeVariable(type.AsMappedType().ConstraintType()!);
        if (constraintType is null)
        {
            return null;
        }

        if ((constraintType.Flags() & TypeFlags.Index) != 0)
        {
            Type? typeVariable = GetActualTypeVariable(constraintType.AsIndexType().TargetData!);
            if (typeVariable is not null && (typeVariable.Flags() & TypeFlags.TypeParameter) != 0)
            {
                return typeVariable;
            }
        }

        return null;
    }

    private static Node? WalkUpParenthesizedExpressions(Node? node)
    {
        while (node is not null && node.Kind == Kind.ParenthesizedExpression)
        {
            node = node.Parent;
        }

        return node;
    }
}
