// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkSuperExpression, checkThisExpression, tryGetThisTypeAt,
// TryGetThisTypeAtEx, tryGetThisTypeAtEx, isInParameterInitializerBeforeContainingFunction,
// checkThisInStaticClassFieldInitializerInDecoratedClass, checkThisBeforeSuper,
// classDeclarationExtendsNull, getContextualThisParameterType,
// getThisTypeOfObjectLiteralFromContextualType, getThisTypeFromContextualType,
// getThisTypeArgument, isInConstructorArgumentInitializer) and
// .reference/TypeScript/tsc/internal/checker/utilities.go (getSuperContainer,
// getContainingObjectLiteral), and internal/checker/flow.go (isPostSuperFlowNode,
// isPostSuperFlowNodeWorker).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports this and super expression checking to C# over
// the shared AST, binder containers, parsed diagnostics, symbols, class types,
// contextual signatures, flow state, and type instantiation. Existing class
// checking owns class types and base-type resolution; this slice only consumes them.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Caches post-super reachability for shared flow nodes.</summary>
    private readonly Dictionary<FlowNode, bool> _flowNodePostSuper =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Tracks active contextual this queries for object-literal methods.</summary>
    private readonly HashSet<Node> _resolvingContextualThisObjectLiterals =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Ports upstream <c>checkSuperExpression</c>.</summary>
    internal Type CheckSuperExpression(Node node)
    {
        bool isCallExpression =
            node.Parent is { Kind: Kind.CallExpression } parentCall &&
            ReferenceEquals(NodeAccessors.Expression(parentCall), node);
        Node? immediateContainer = GetSuperContainer(node, stopOnFunctions: true);
        Node? container = immediateContainer;

        // Adjust the container reference when super is used inside arbitrarily nested arrows.
        if (!isCallExpression)
        {
            while (container is not null && AstApi.IsArrowFunction(container))
            {
                container = GetSuperContainer(container, stopOnFunctions: true);
            }
        }

        bool IsLegalUsageOfSuperExpression()
        {
            if (isCallExpression)
            {
                // Super calls are only permitted in constructors of derived classes.
                return container is not null && AstApi.IsConstructorDeclaration(container);
            }

            if (container?.Parent is null ||
                (!AstApi.IsClassLike(container.Parent) &&
                 !AstApi.IsObjectLiteralExpression(container.Parent)))
            {
                return false;
            }

            if (BinderApi.IsStatic(container))
            {
                return container.Kind is Kind.MethodDeclaration or Kind.MethodSignature or
                    Kind.GetAccessor or Kind.SetAccessor or Kind.PropertyDeclaration or
                    Kind.ClassStaticBlockDeclaration;
            }

            return container.Kind is Kind.MethodDeclaration or Kind.MethodSignature or
                Kind.GetAccessor or Kind.SetAccessor or Kind.PropertyDeclaration or
                Kind.PropertySignature or Kind.Constructor;
        }

        if (container is null || !IsLegalUsageOfSuperExpression())
        {
            // Report a more specific error when super occurs in a computed property name.
            Node? current = node;
            while (current is not null && !ReferenceEquals(current, container))
            {
                if (AstApi.IsComputedPropertyName(current))
                {
                    break;
                }

                current = current.Parent;
            }

            if (current is not null && AstApi.IsComputedPropertyName(current))
            {
                _ = Error(node, DiagnosticMessages.XSuperCannotBeReferencedInAComputedPropertyName);
            }
            else if (isCallExpression)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.SuperCallsAreNotPermittedOutsideConstructorsOrInNestedFunctionsInsideConstructors);
            }
            else if (container?.Parent is null ||
                     (!AstApi.IsClassLike(container.Parent) &&
                      !AstApi.IsObjectLiteralExpression(container.Parent)))
            {
                _ = Error(
                    node,
                    DiagnosticMessages.XSuperCanOnlyBeReferencedInMembersOfDerivedClassesOrObjectLiteralExpressions);
            }
            else
            {
                _ = Error(
                    node,
                    DiagnosticMessages.XSuperPropertyAccessIsPermittedOnlyInAConstructorMemberFunctionOrMemberAccessorOfADerivedClass);
            }

            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (!isCallExpression && AstApi.IsConstructorDeclaration(immediateContainer!))
        {
            CheckThisBeforeSuper(
                node,
                container,
                DiagnosticMessages.XSuperMustBeCalledBeforeAccessingAPropertyOfSuperInTheConstructorOfADerivedClass);
        }

        if (container.Parent!.Kind == Kind.ObjectLiteralExpression)
        {
            // Object-literal super is unconditionally any.
            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        Node classLikeDeclaration = container.Parent;
        if (GetClassExtendsHeritageElement(classLikeDeclaration) is null)
        {
            _ = Error(node, DiagnosticMessages.XSuperCanOnlyBeReferencedInADerivedClass);
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (ClassDeclarationExtendsNullForClassChecking(classLikeDeclaration))
        {
            return isCallExpression
                ? RequireInitializedType(ErrorType, nameof(ErrorType))
                : RequireInitializedType(NullWideningType, nameof(NullWideningType));
        }

        Symbol? classSymbol = GetSymbolOfDeclaration(classLikeDeclaration);
        if (classSymbol is null)
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        Type classType = GetDeclaredTypeOfSymbol(classSymbol);
        Type[]? baseTypes = GetBaseTypesForClassChecking(classType);
        Type? baseClassType = baseTypes is { Length: > 0 } ? baseTypes[0] : null;
        if (baseClassType is null)
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (AstApi.IsConstructorDeclaration(container) &&
            IsInConstructorArgumentInitializer(node, container))
        {
            _ = Error(node, DiagnosticMessages.XSuperCannotBeReferencedInConstructorArguments);
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (BinderApi.IsStatic(container) || isCallExpression)
        {
            if (!isCallExpression &&
                LanguageVersion <= ScriptTarget.ES2021 &&
                (AstApi.IsPropertyDeclaration(container) ||
                 AstApi.IsClassStaticBlockDeclaration(container)))
            {
                for (Node? current = GetEnclosingBlockScopeContainer(node.Parent!);
                     current is not null;
                     current = GetEnclosingBlockScopeContainer(current))
                {
                    if (!AstApi.IsSourceFile(current) ||
                        AstApi.IsExternalOrCommonJSModule(current.AsSourceFile()))
                    {
                        NodeLinks.Get(current).Flags |=
                            NodeCheckFlags.ContainsSuperPropertyInStaticInitializer;
                    }
                }
            }

            return GetBaseConstructorTypeOfClass(classType);
        }

        InterfaceType classInterface = classType.AsInterfaceType()
            ?? throw new InvalidOperationException("Class declaration did not resolve to an interface type.");
        return GetTypeWithThisArgument(baseClassType, classInterface.ThisTypeData, needApparentType: false);
    }

    /// <summary>Ports upstream <c>checkThisExpression</c>.</summary>
    internal Type CheckThisExpression(Node node)
    {
        // Stop at the first arrow so its capture of this can be diagnosed.
        Node container = BinderApi.GetThisContainer(
            node,
            includeArrowFunctions: true,
            includeClassComputedPropertyName: true);
        bool capturedByArrowFunction = false;
        bool thisInComputedPropertyName = false;
        if (AstApi.IsConstructorDeclaration(container))
        {
            CheckThisBeforeSuper(
                node,
                container,
                DiagnosticMessages.XSuperMustBeCalledBeforeAccessingThisInTheConstructorOfADerivedClass);
        }

        while (true)
        {
            // Skip arrows to get the real owner of this.
            if (AstApi.IsArrowFunction(container))
            {
                container = BinderApi.GetThisContainer(
                    container,
                    includeArrowFunctions: false,
                    includeClassComputedPropertyName: !thisInComputedPropertyName);
                capturedByArrowFunction = true;
            }

            if (AstApi.IsComputedPropertyName(container))
            {
                container = BinderApi.GetThisContainer(
                    container,
                    includeArrowFunctions: !capturedByArrowFunction,
                    includeClassComputedPropertyName: false);
                thisInComputedPropertyName = true;
                continue;
            }

            break;
        }

        CheckThisInStaticClassFieldInitializerInDecoratedClass(node, container);
        if (thisInComputedPropertyName)
        {
            _ = Error(node, DiagnosticMessages.XThisCannotBeReferencedInAComputedPropertyName);
        }
        else
        {
            switch (container.Kind)
            {
                case Kind.ModuleDeclaration:
                    _ = Error(node, DiagnosticMessages.XThisCannotBeReferencedInAModuleOrNamespaceBody);
                    // Keep resolving so lexical capture is recorded consistently.
                    break;
                case Kind.EnumDeclaration:
                    _ = Error(node, DiagnosticMessages.XThisCannotBeReferencedInCurrentLocation);
                    // Keep resolving so lexical capture is recorded consistently.
                    break;
            }
        }

        Type? type = TryGetThisTypeAtExWorker(node, includeGlobalThis: true, container);
        if (NoImplicitThis)
        {
            Type? globalThisType = GlobalThisSymbol is null
                ? null
                : GetTypeOfSymbol(GlobalThisSymbol);
            if (globalThisType is not null &&
                ReferenceEquals(type, globalThisType) &&
                capturedByArrowFunction)
            {
                _ = Error(node, DiagnosticMessages.TheContainingArrowFunctionCapturesTheGlobalValueOfThis);
            }
            else if (type is null)
            {
                Diagnostic diagnostic = Error(
                    node,
                    DiagnosticMessages.XThisImplicitlyHasTypeAnyBecauseItDoesNotHaveATypeAnnotation);
                if (!AstApi.IsSourceFile(container))
                {
                    Type? outsideThis = TryGetThisTypeAt(container);
                    if (outsideThis is not null &&
                        (globalThisType is null || !ReferenceEquals(outsideThis, globalThisType)))
                    {
                        diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                            container,
                            DiagnosticMessages.AnOuterValueOfThisIsShadowedByThisContainer));
                    }
                }
            }
        }

        return type ?? RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Ports upstream <c>tryGetThisTypeAt</c>.</summary>
    private Type? TryGetThisTypeAt(Node node) =>
        TryGetThisTypeAtExWorker(node, includeGlobalThis: true, container: null);

    /// <summary>Ports the exported upstream entry point <c>TryGetThisTypeAtEx</c>.</summary>
    internal Type? TryGetThisTypeAtEx(Node node, bool includeGlobalThis, Node? container)
    {
        Node? reparsed = GetReparsedNodeForNode(node);
        if (reparsed is null)
        {
            return null;
        }

        if ((reparsed.Flags & NodeFlags.JSDoc) != 0 &&
            (reparsed.Flags & NodeFlags.Reparsed) == 0)
        {
            return null;
        }

        return TryGetThisTypeAtExWorker(
            reparsed,
            includeGlobalThis,
            GetReparsedNodeForNode(container));
    }

    /// <summary>Ports upstream <c>tryGetThisTypeAtEx</c>.</summary>
    private Type? TryGetThisTypeAtExWorker(Node node, bool includeGlobalThis, Node? container)
    {
        container ??= BinderApi.GetThisContainer(
            node,
            includeArrowFunctions: false,
            includeClassComputedPropertyName: false);
        if (AstApi.IsFunctionLikeKind(container.Kind) &&
            (!IsInParameterInitializerBeforeContainingFunction(node) ||
             GetThisParameterNode(container) is not null))
        {
            Signature? signature = GetSignatureOfFullSignatureType(container) ??
                GetSignatureFromDeclaration(container);
            Type? thisType = GetThisTypeOfSignature(signature);
            if (thisType is null)
            {
                thisType = GetContextualThisParameterType(container);
            }

            if (thisType is not null)
            {
                return GetThisFlowTypeOfReference(node, thisType);
            }
        }

        if (container.Parent is not null && AstApi.IsClassLike(container.Parent))
        {
            Symbol symbol = GetSymbolOfDeclaration(container.Parent)
                ?? throw new InvalidOperationException("Class declaration has no symbol.");
            Type type;
            if (BinderApi.IsStatic(container))
            {
                type = GetTypeOfSymbol(symbol);
            }
            else
            {
                InterfaceType classInterface = GetDeclaredTypeOfSymbol(symbol).AsInterfaceType()
                    ?? throw new InvalidOperationException("Class declaration did not resolve to an interface type.");
                type = classInterface.ThisTypeData
                    ?? throw new InvalidOperationException("Class declaration has no this type.");
            }

            return GetThisFlowTypeOfReference(node, type);
        }

        if (AstApi.IsSourceFile(container))
        {
            if (container.AsSourceFile().ExternalModuleIndicator is not null)
            {
                return RequireInitializedType(UndefinedType, nameof(UndefinedType));
            }

            if (includeGlobalThis)
            {
                return GlobalThisSymbol is null ? null : GetTypeOfSymbol(GlobalThisSymbol);
            }
        }

        return null;
    }

    /// <summary>
    /// Queries flow data for a this expression. Flow nodes that cannot inspect or
    /// narrow this (plain calls, unrelated conditions, and array mutations) leave the
    /// declared type unchanged and are bypassed before invoking the shared evaluator.
    /// </summary>
    private Type GetThisFlowTypeOfReference(Node reference, Type declaredType)
    {
        FlowNode? flowNode = GetFlowNodeOfNode(reference);
        if (flowNode is null)
        {
            return declaredType;
        }

        if (!FlowMayNarrowThis(
                flowNode,
                new HashSet<FlowNode>(ReferenceEqualityComparer.Instance)))
        {
            return declaredType;
        }

        return GetFlowTypeOfReferenceEx(reference, declaredType, declaredType, flowContainer: null, flowNode);
    }

    /// <summary>Returns whether any reachable flow node can narrow or inspect this.</summary>
    private static bool FlowMayNarrowThis(FlowNode flow, HashSet<FlowNode> visited)
    {
        if (!visited.Add(flow))
        {
            return false;
        }

        FlowFlags flags = flow.Flags;
        if ((flags & FlowFlags.Condition) != 0 &&
            ConditionMayNarrowThis(flow.Node))
        {
            return true;
        }

        if ((flags & FlowFlags.Assignment) != 0 &&
            AssignmentMayNarrowThis(flow.Node))
        {
            return true;
        }

        if ((flags & FlowFlags.SwitchClause) != 0 &&
            flow.Node is FlowSwitchClauseData switchData &&
            switchData.SwitchStatement is { } switchStatement &&
            NodeAccessors.Expression(switchStatement) is { } switchExpression &&
            IsDirectThisReference(switchExpression))
        {
            return true;
        }

        if (flow.Antecedent is not null && FlowMayNarrowThis(flow.Antecedent, visited))
        {
            return true;
        }

        for (FlowList? list = flow.Antecedents; list is not null; list = list.Next)
        {
            if (list.Flow is not null && FlowMayNarrowThis(list.Flow, visited))
            {
                return true;
            }
        }

        if ((flags & FlowFlags.ReduceLabel) != 0 &&
            flow.Node is FlowReduceLabelData reduceData)
        {
            for (FlowList? list = reduceData.Antecedents; list is not null; list = list.Next)
            {
                if (list.Flow is not null && FlowMayNarrowThis(list.Flow, visited))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Returns whether an assignment target can reduce the root this reference.</summary>
    private static bool AssignmentMayNarrowThis(Node? node)
    {
        if (node is not BinaryExpression binary)
        {
            return false;
        }

        return binary.Left is not null && IsDirectThisReference(binary.Left);
    }

    /// <summary>Returns whether a condition can narrow the root this reference.</summary>
    private static bool ConditionMayNarrowThis(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        while (node.Kind is Kind.ParenthesizedExpression or Kind.NonNullExpression or Kind.SatisfiesExpression)
        {
            node = NodeAccessors.Expression(node)
                ?? throw new InvalidOperationException("Wrapped condition has no inner expression.");
        }

        switch (node.Kind)
        {
            case Kind.ThisKeyword:
                return true;
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression unary = NodeCasts.AsPrefixUnaryExpression(node);
                return unary.Operator == Kind.ExclamationToken &&
                    ConditionMayNarrowThis(unary.Operand);
            }
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Kind op = binary.OperatorToken?.Kind ?? Kind.Unknown;
                if (op is Kind.AmpersandAmpersandToken or Kind.BarBarToken or Kind.QuestionQuestionToken)
                {
                    return ConditionMayNarrowThis(binary.Left) || ConditionMayNarrowThis(binary.Right);
                }

                if (op == Kind.CommaToken)
                {
                    return ConditionMayNarrowThis(binary.Right);
                }

                return (binary.Left is not null && IsDirectThisReference(binary.Left)) ||
                    (binary.Right is not null && IsDirectThisReference(binary.Right));
            }
            case Kind.CallExpression:
                // Calls may carry predicates for this; defer those to the shared narrowing slice.
                return ContainsThisKeywordForFlow(node);
            default:
                return false;
        }
    }

    /// <summary>Returns whether an expression is this after unwrapping type-neutral wrappers.</summary>
    private static bool IsDirectThisReference(Node node)
    {
        while (node.Kind is Kind.ParenthesizedExpression or Kind.NonNullExpression or Kind.SatisfiesExpression)
        {
            node = NodeAccessors.Expression(node)
                ?? throw new InvalidOperationException("Wrapped expression has no inner expression.");
        }

        if (node.Kind == Kind.ThisKeyword)
        {
            return true;
        }

        return node.Kind == Kind.TypeOfExpression &&
            NodeAccessors.Expression(node) is { } operand &&
            IsDirectThisReference(operand);
    }

    /// <summary>Returns whether a node subtree contains a this expression.</summary>
    private static bool ContainsThisKeywordForFlow(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        if (node.Kind == Kind.ThisKeyword)
        {
            return true;
        }

        bool found = false;
        _ = node.ForEachChild(child =>
        {
            if (ContainsThisKeywordForFlow(child))
            {
                found = true;
                return true;
            }

            return false;
        });
        return found;
    }

    /// <summary>Ports upstream <c>getContextualThisParameterType</c>.</summary>
    private Type? GetContextualThisParameterType(Node fn)
    {
        if (AstApi.IsArrowFunction(fn))
        {
            return null;
        }

        bool isContextSensitive = fn.Kind switch
        {
            Kind.FunctionExpression => IsContextSensitiveFunctionExpression(fn),
            Kind.MethodDeclaration when AstApi.IsObjectLiteralMethod(fn) =>
                IsContextSensitiveObjectLiteralMethod(fn),
            _ => false,
        };
        if (isContextSensitive)
        {
            Signature? contextualSignature = GetContextualThisSignature(fn);
            Symbol? thisParameter = contextualSignature?.ThisParameter();
            if (thisParameter is not null)
            {
                return GetTypeOfSymbol(thisParameter);
            }
        }

        bool inJs = AstApi.IsInJSFile(fn);
        if (NoImplicitThis || inJs)
        {
            Node? containingLiteral = GetContainingObjectLiteral(fn);
            if (containingLiteral is not null)
            {
                if (!_resolvingContextualThisObjectLiterals.Add(containingLiteral))
                {
                    throw new NotSupportedException(
                        "Recursive contextual this resolution for an object literal method requires deferred return inference outside Checker/ThisExpressions.");
                }

                try
                {
                    Type? contextualType = GetApparentTypeOfContextualType(
                        containingLiteral,
                        ContextFlags.None);
                    Type? thisType = GetThisTypeOfObjectLiteralFromContextualType(
                        containingLiteral,
                        contextualType);
                    if (thisType is not null)
                    {
                        return InstantiateType(
                            thisType,
                            GetMapperFromContext(GetInferenceContext(containingLiteral)));
                    }

                    thisType = contextualType is not null
                        ? GetNonNullableType(contextualType)
                        : CheckExpressionCached(containingLiteral);
                    return GetWidenedType(thisType);
                }
                finally
                {
                    _resolvingContextualThisObjectLiterals.Remove(containingLiteral);
                }
            }

            Node? parent = WalkUpParenthesizedExpressions(fn.Parent);
            if (parent is not null && AstApi.IsAssignmentExpression(parent, excludeCompoundAssignment: false))
            {
                Node? target = NodeCasts.AsBinaryExpression(parent).Left;
                if (target is not null && AstApi.IsAccessExpression(target))
                {
                    Node expression = NodeAccessors.Expression(target)
                        ?? throw new InvalidOperationException("Access expression has no object expression.");
                    if (inJs && AstApi.IsIdentifier(expression))
                    {
                        SourceFile? sourceFile = AstApi.GetSourceFileOfNode(parent);
                        if (sourceFile?.CommonJSModuleIndicator is not null &&
                            (GetResolvedSymbol(expression).Flags() & SymbolFlags.ModuleExports) != 0)
                        {
                            return null;
                        }
                    }

                    return GetWidenedType(CheckExpressionCached(expression));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Ports the contextual-signature lookup needed by <c>getContextualThisParameterType</c>,
    /// resolving the target property type directly when an assignment access is the context.
    /// </summary>
    private Signature? GetContextualThisSignature(Node fn)
    {
        try
        {
            return GetContextualSignature(fn);
        }
        catch (NotSupportedException exception) when (
            exception.Message == "Contextual typing for assignment access expressions requires resolved symbols.")
        {
            Node? parent = WalkUpParenthesizedExpressions(fn.Parent);
            if (parent is null ||
                !AstApi.IsAssignmentExpression(parent, excludeCompoundAssignment: false))
            {
                throw;
            }

            BinaryExpression binary = NodeCasts.AsBinaryExpression(parent);
            Kind op = binary.OperatorToken?.Kind ?? Kind.Unknown;
            Node? target = binary.Left;
            if (op is not (Kind.EqualsToken or Kind.AmpersandAmpersandEqualsToken or
                           Kind.BarBarEqualsToken or Kind.QuestionQuestionEqualsToken) ||
                target is null ||
                !AstApi.IsAccessExpression(target))
            {
                throw;
            }

            Type targetType = GetTypeOfExpression(target);
            if ((targetType.Flags() & TypeFlags.Union) != 0)
            {
                throw new NotSupportedException(
                    "Contextual this signatures for union assignment access types are outside Checker/ThisExpressions.");
            }

            return GetContextualCallSignature(targetType, fn);
        }
    }

    /// <summary>Ports upstream <c>getThisTypeOfObjectLiteralFromContextualType</c>.</summary>
    private Type? GetThisTypeOfObjectLiteralFromContextualType(
        Node containingLiteral,
        Type? contextualType)
    {
        Node literal = containingLiteral;
        Type? type = contextualType;
        while (type is not null)
        {
            Type? thisType = GetThisTypeFromContextualType(type);
            if (thisType is not null)
            {
                return thisType;
            }

            if (literal.Parent?.Kind != Kind.PropertyAssignment)
            {
                break;
            }

            literal = literal.Parent.Parent
                ?? throw new InvalidOperationException("Property assignment has no containing object literal.");
            type = GetApparentTypeOfContextualType(literal, ContextFlags.None);
        }

        return null;
    }

    /// <summary>Ports upstream <c>getThisTypeFromContextualType</c>.</summary>
    private Type? GetThisTypeFromContextualType(Type type) =>
        MapType(type, current =>
        {
            if ((current.Flags() & TypeFlags.Intersection) != 0)
            {
                Type[] constituents = current.Types() ?? [];
                for (int index = 0; index < constituents.Length; index++)
                {
                    Type? typeArgument = GetThisTypeArgument(constituents[index]);
                    if (typeArgument is not null)
                    {
                        return typeArgument;
                    }
                }

                return null;
            }

            return GetThisTypeArgument(current);
        });

    /// <summary>Ports upstream <c>getThisTypeArgument</c>.</summary>
    private Type? GetThisTypeArgument(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            type.AsTypeReference() is { } reference &&
            ReferenceEquals(reference.Target(), GlobalThisType))
        {
            Type[] typeArguments = GetTypeArguments(type) ?? [];
            if (typeArguments.Length == 0)
            {
                throw new InvalidOperationException("Global ThisType reference has no type argument.");
            }

            return typeArguments[0];
        }

        return null;
    }

    /// <summary>Ports upstream <c>getContainingObjectLiteral</c>.</summary>
    private static Node? GetContainingObjectLiteral(Node function)
    {
        if (function.Kind is Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor &&
            function.Parent?.Kind == Kind.ObjectLiteralExpression)
        {
            return function.Parent;
        }

        if (function.Kind == Kind.FunctionExpression &&
            function.Parent?.Kind == Kind.PropertyAssignment)
        {
            return function.Parent.Parent;
        }

        return null;
    }

    /// <summary>Ports upstream <c>getSuperContainer</c>.</summary>
    private static Node? GetSuperContainer(Node node, bool stopOnFunctions)
    {
        Node? current = node.Parent;
        while (current is not null)
        {
            switch (current.Kind)
            {
                case Kind.ComputedPropertyName:
                    current = current.Parent;
                    break;

                case Kind.FunctionDeclaration:
                case Kind.FunctionExpression:
                case Kind.ArrowFunction:
                    if (!stopOnFunctions)
                    {
                        current = current.Parent;
                        continue;
                    }

                    return current;

                case Kind.PropertyDeclaration:
                case Kind.PropertySignature:
                case Kind.MethodDeclaration:
                case Kind.MethodSignature:
                case Kind.Constructor:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                case Kind.ClassStaticBlockDeclaration:
                    return current;

                case Kind.Decorator:
                    if (current.Parent?.Kind == Kind.Parameter &&
                        current.Parent.Parent is { } parameterClassElement &&
                        BinderApi.IsClassElement(parameterClassElement))
                    {
                        current = current.Parent.Parent;
                    }
                    else if (current.Parent is not null && BinderApi.IsClassElement(current.Parent))
                    {
                        current = current.Parent;
                    }

                    break;
            }

            current = current?.Parent;
        }

        return null;
    }

    /// <summary>Ports upstream <c>checkThisInStaticClassFieldInitializerInDecoratedClass</c>.</summary>
    private void CheckThisInStaticClassFieldInitializerInDecoratedClass(
        Node thisExpression,
        Node container)
    {
        if (AstApi.IsPropertyDeclaration(container) &&
            AstApi.HasSyntacticModifier(container, ModifierFlags.Static) &&
            LegacyDecorators)
        {
            Node? initializer = NodeAccessors.Initializer(container);
            if (initializer is not null &&
                initializer.Loc.ContainsInclusive(thisExpression.Pos()) &&
                HasDecorators(container.Parent))
            {
                _ = Error(
                    thisExpression,
                    DiagnosticMessages.CannotUseThisInAStaticPropertyInitializerOfADecoratedClass);
            }
        }
    }

    /// <summary>Ports upstream <c>checkThisBeforeSuper</c>.</summary>
    private void CheckThisBeforeSuper(Node node, Node container, Message diagnosticMessage)
    {
        Node? containingClassDecl = container.Parent;
        Node? baseTypeNode = containingClassDecl is null
            ? null
            : GetClassExtendsHeritageElement(containingClassDecl);

        // Classes without extends, and classes extending null, do not require super first.
        if (baseTypeNode is not null &&
            !ClassDeclarationExtendsNullForClassChecking(containingClassDecl!))
        {
            IFlowNodeBase? flowNodeData = NodeAccessors.FlowNodeData(node);
            if (flowNodeData is not null)
            {
                FlowNode flowNode = flowNodeData.FlowNode
                    ?? throw new InvalidOperationException("Flow-bearing this or super node has no flow node.");
                if (!IsPostSuperFlowNode(flowNode, noCacheCheck: false))
                {
                    _ = Error(node, diagnosticMessage);
                }
            }
        }
    }

    /// <summary>Ports upstream <c>isInConstructorArgumentInitializer</c>.</summary>
    private static bool IsInConstructorArgumentInitializer(Node node, Node constructorDecl)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeDeclarationKind(current.Kind))
            {
                return false;
            }

            if (AstApi.IsParameterDeclaration(current) &&
                ReferenceEquals(current.Parent, constructorDecl))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isPostSuperFlowNode</c>.</summary>
    private bool IsPostSuperFlowNode(FlowNode flow, bool noCacheCheck)
    {
        FlowState state = GetFlowState();
        try
        {
            return IsPostSuperFlowNodeWorker(state, flow, noCacheCheck);
        }
        finally
        {
            PutFlowState(state);
        }
    }

    /// <summary>Ports upstream <c>isPostSuperFlowNodeWorker</c>.</summary>
    private bool IsPostSuperFlowNodeWorker(FlowState state, FlowNode flow, bool noCacheCheck)
    {
        while (true)
        {
            FlowFlags flags = flow.Flags;
            if ((flags & FlowFlags.Shared) != 0)
            {
                if (!noCacheCheck)
                {
                    if (_flowNodePostSuper.TryGetValue(flow, out bool cached))
                    {
                        return cached;
                    }

                    bool postSuper = IsPostSuperFlowNodeWorker(state, flow, noCacheCheck: true);
                    _flowNodePostSuper[flow] = postSuper;
                    return postSuper;
                }

                noCacheCheck = false;
            }

            if ((flags & (FlowFlags.Assignment | FlowFlags.Condition |
                          FlowFlags.ArrayMutation | FlowFlags.SwitchClause)) != 0)
            {
                flow = flow.Antecedent
                    ?? throw new InvalidOperationException("Flow node has no antecedent.");
                continue;
            }

            if ((flags & FlowFlags.Call) != 0)
            {
                Node? call = flow.Node;
                if (call is not null &&
                    NodeAccessors.Expression(call)?.Kind == Kind.SuperKeyword)
                {
                    return true;
                }

                flow = flow.Antecedent
                    ?? throw new InvalidOperationException("Call flow node has no antecedent.");
                continue;
            }

            if ((flags & FlowFlags.BranchLabel) != 0)
            {
                for (FlowList? list = GetBranchLabelAntecedents(flow, state.ReduceLabels);
                     list is not null;
                     list = list.Next)
                {
                    FlowNode antecedent = list.Flow
                        ?? throw new InvalidOperationException("Branch label contains a null antecedent.");
                    if (!IsPostSuperFlowNodeWorker(state, antecedent, noCacheCheck: false))
                    {
                        return false;
                    }
                }

                return true;
            }

            if ((flags & FlowFlags.LoopLabel) != 0)
            {
                FlowNode? antecedent = flow.Antecedents?.Flow;
                if (antecedent is null)
                {
                    throw new InvalidOperationException("Loop label contains no antecedent.");
                }

                flow = antecedent;
                continue;
            }

            if ((flags & FlowFlags.ReduceLabel) != 0)
            {
                FlowReduceLabelData data = flow.Node?.AsFlowReduceLabelData()
                    ?? throw new InvalidOperationException("Reduce-label flow node has no flow data.");
                FlowNode antecedent = flow.Antecedent
                    ?? throw new InvalidOperationException("Reduce-label flow node has no antecedent.");
                state.ReduceLabels.Add(data);
                try
                {
                    return IsPostSuperFlowNodeWorker(state, antecedent, noCacheCheck: false);
                }
                finally
                {
                    state.ReduceLabels.RemoveAt(state.ReduceLabels.Count - 1);
                }
            }

            // Unreachable nodes are considered post-super to silence follow-on errors.
            return (flags & FlowFlags.Unreachable) != 0;
        }
    }

    /// <summary>Ports upstream <c>GetReparsedNodeForNode</c>.</summary>
    private static Node? GetReparsedNodeForNode(Node? node)
    {
        if (node is not null &&
            (node.Flags & NodeFlags.JSDoc) != 0 &&
            (node.Flags & NodeFlags.Reparsed) == 0)
        {
            SourceFile? file = AstApi.GetSourceFileOfNode(node);
            if (file?.ReparsedClones is { Length: > 0 } clones)
            {
                int low = 0;
                int high = clones.Length;
                bool found = false;
                while (low < high)
                {
                    int middle = low + ((high - low) >> 1);
                    int comparison = TextRange.CompareTextRanges(clones[middle].Loc, node.Loc);
                    if (comparison < 0)
                    {
                        low = middle + 1;
                    }
                    else if (comparison > 0)
                    {
                        high = middle;
                    }
                    else
                    {
                        low = middle;
                        found = true;
                        break;
                    }
                }

                int position = low;
                if (!found && position > 0)
                {
                    position--;
                }

                if (position < clones.Length)
                {
                    Node candidate = clones[position];
                    if (node.Loc.ContainedBy(candidate.Loc))
                    {
                        Node? reparsed = FindCloneInNode(candidate, node);
                        if (reparsed is not null)
                        {
                            return reparsed;
                        }
                    }
                }
            }
        }

        return node;
    }

    /// <summary>Finds the reparsed clone matching a JSDoc node by kind and UTF-8 range.</summary>
    private static Node? FindCloneInNode(Node node, Node original)
    {
        while (true)
        {
            if (node.Kind == original.Kind && node.Loc == original.Loc)
            {
                return node;
            }

            Node? containingChild = null;
            _ = node.ForEachChild(child =>
            {
                if (original.Loc.ContainedBy(child.Loc))
                {
                    containingChild = child;
                    return true;
                }

                return false;
            });
            if (containingChild is null)
            {
                return null;
            }

            node = containingChild;
        }
    }
}
