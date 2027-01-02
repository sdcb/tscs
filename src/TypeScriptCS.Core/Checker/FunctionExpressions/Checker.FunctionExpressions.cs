// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkFunctionExpressionOrObjectLiteralMethod,
// contextuallyCheckFunctionExpressionOrObjectLiteralMethod,
// checkTypeParameters, checkTypeParameter, checkTypeParametersNotReferenced,
// getConstraintFromTypeParameter, getResolvedTypeParameterDefault,
// isContextSensitive, isContextSensitiveFunctionLikeDeclaration,
// hasContextSensitiveReturnExpression, hasContextSensitiveYieldExpression).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the function-expression and arrow-function
// contextual signature, generic type-parameter checking, and return-expression
// entry path over the existing Symbols, Functions, Signatures, TypeNodes,
// Expression, Grammar, Flow, Relations, and Diagnostics checker slices.
// CheckExpressionWorker dispatches both expression kinds here in its owning slice;
// the general inference context and unsupported async/generator paths remain explicit boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Context-free return-only types cached for skipped context-sensitive functions.</summary>
    private readonly Dictionary<Node, Type> _contextFreeTypes = [];

    /// <summary>Recursion sentinel used while resolving a type parameter default.</summary>
    private Type? _functionExpressionResolvingDefaultType;

    /// <summary>Sentinel cached when resolving a type parameter default is recursive.</summary>
    private Type? _functionExpressionCircularDefaultType;

    /// <summary>
    /// Ports <c>isContextSensitive</c> for the function-expression and arrow-function
    /// families, including the nested expression forms that make a return expression
    /// depend on a contextual type.
    /// </summary>
    internal bool IsContextSensitiveFunctionExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.FunctionExpression or Kind.ArrowFunction))
        {
            throw new NotSupportedException(
                "Context sensitivity for object-literal methods belongs to the object-method checker slice.");
        }

        return IsContextSensitiveFunctionLikeDeclarationForFunctionExpressions(node);
    }

    private bool IsContextSensitiveFunctionLikeDeclarationForFunctionExpressions(Node node)
    {
        return HasContextSensitiveParameters(node) ||
            HasContextSensitiveReturnExpressionForFunctionExpressions(node) ||
            HasContextSensitiveYieldExpressionForFunctionExpressions(node);
    }

    private bool HasContextSensitiveReturnExpressionForFunctionExpressions(Node node)
    {
        if (NodeAccessors.TypeParameters(node) is not null || NodeAccessors.Type(node) is not null)
        {
            return false;
        }

        Node? body = NodeAccessors.Body(node);
        if (body is null)
        {
            return false;
        }

        if (!AstTools.IsBlock(body))
        {
            return IsContextSensitiveExpressionForFunctionExpressions(body);
        }

        bool result = false;
        _ = ForEachReturnStatementForFunctionExpressions(body, statement =>
        {
            Node? expression = NodeAccessors.Expression(statement);
            if (expression is not null && IsContextSensitiveExpressionForFunctionExpressions(expression))
            {
                result = true;
                return true;
            }

            return false;
        });
        return result;
    }

    private bool HasContextSensitiveYieldExpressionForFunctionExpressions(Node node)
    {
        if ((GetFunctionFlags(node) & FunctionFlags.Generator) == 0 ||
            NodeAccessors.Body(node) is not { } body)
        {
            return false;
        }

        bool result = false;
        bool Visit(Node current)
        {
            if (!ReferenceEquals(current, body) && AstTools.IsFunctionLikeKind(current.Kind))
            {
                return false;
            }

            if (current.Kind == Kind.YieldExpression)
            {
                Node? expression = NodeAccessors.Expression(current);
                if (expression is not null && IsContextSensitiveExpressionForFunctionExpressions(expression))
                {
                    result = true;
                    return true;
                }
            }

            return current.ForEachChild(Visit);
        }

        _ = Visit(body);
        return result;
    }

    private bool IsContextSensitiveExpressionForFunctionExpressions(Node node)
    {
        switch (node.Kind)
        {
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                return IsContextSensitiveFunctionLikeDeclarationForFunctionExpressions(node);

            case Kind.ObjectLiteralExpression:
            {
                Node[]? properties = NodeAccessors.Properties(node);
                if (properties is not null)
                {
                    for (int index = 0; index < properties.Length; index++)
                    {
                        if (IsContextSensitiveExpressionForFunctionExpressions(properties[index]))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            case Kind.ArrayLiteralExpression:
            {
                Node[]? elements = NodeCasts.AsArrayLiteralExpression(node).Elements?.Nodes;
                if (elements is not null)
                {
                    for (int index = 0; index < elements.Length; index++)
                    {
                        if (IsContextSensitiveExpressionForFunctionExpressions(elements[index]))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                return conditional.WhenTrue is not null &&
                           IsContextSensitiveExpressionForFunctionExpressions(conditional.WhenTrue) ||
                       conditional.WhenFalse is not null &&
                           IsContextSensitiveExpressionForFunctionExpressions(conditional.WhenFalse);
            }

            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                bool logical = binary.OperatorToken is { Kind: Kind.BarBarToken or Kind.QuestionQuestionToken };
                return logical &&
                       (binary.Left is not null && IsContextSensitiveExpressionForFunctionExpressions(binary.Left) ||
                        binary.Right is not null && IsContextSensitiveExpressionForFunctionExpressions(binary.Right));
            }

            case Kind.PropertyAssignment:
            {
                Node? initializer = NodeAccessors.Initializer(node);
                return initializer is not null && IsContextSensitiveExpressionForFunctionExpressions(initializer);
            }

            case Kind.ParenthesizedExpression:
            {
                Node? expression = NodeCasts.AsParenthesizedExpression(node).Expression;
                return expression is not null && IsContextSensitiveExpressionForFunctionExpressions(expression);
            }

            case Kind.JsxAttributes:
            {
                Node[]? properties = NodeAccessors.Properties(node);
                if (properties is not null)
                {
                    for (int index = 0; index < properties.Length; index++)
                    {
                        if (IsContextSensitiveExpressionForFunctionExpressions(properties[index]))
                        {
                            return true;
                        }
                    }
                }

                if (node.Parent is { Kind: Kind.JsxOpeningElement } opening &&
                    opening.Parent is { } element)
                {
                    Node[]? children = NodeAccessors.Children(element)?.Nodes;
                    if (children is not null)
                    {
                        for (int index = 0; index < children.Length; index++)
                        {
                            if (IsContextSensitiveExpressionForFunctionExpressions(children[index]))
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }

            case Kind.JsxAttribute:
            {
                Node? initializer = NodeAccessors.Initializer(node);
                return initializer is not null && IsContextSensitiveExpressionForFunctionExpressions(initializer);
            }

            case Kind.JsxExpression:
            case Kind.YieldExpression:
            {
                Node? expression = NodeAccessors.Expression(node);
                return expression is not null && IsContextSensitiveExpressionForFunctionExpressions(expression);
            }

            default:
                return false;
        }
    }

    /// <summary>Ports upstream <c>checkFunctionExpressionOrObjectLiteralMethod</c> for arrows and function expressions.</summary>
    internal Type CheckFunctionExpressionOrObjectLiteralMethod(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.FunctionExpression or Kind.ArrowFunction))
        {
            throw new NotSupportedException(
                "Object-literal method checking is outside Checker/FunctionExpressions; only function expressions and arrow functions are supported.");
        }

        CheckNodeDeferredForFunctionExpression(node);
        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is not null)
        {
            throw UnsupportedFunctionExpressionFeature("JSDoc full-signature checking");
        }

        if (node.Kind == Kind.FunctionExpression && NodeAccessors.Name(node) is not null)
        {
            throw UnsupportedFunctionExpressionFeature("checkCollisionsForDeclarationName");
        }

        if ((checkMode & CheckMode.SkipContextSensitive) != 0 &&
            IsContextSensitiveFunctionExpression(node))
        {
            if (NodeAccessors.Type(node) is null && !HasContextSensitiveParameters(node))
            {
                Signature? contextualSignature = GetContextualSignature(node);
                if (contextualSignature is not null &&
                    CouldContainTypeVariables(GetFunctionExpressionReturnTypeOfSignature(contextualSignature)))
                {
                    if (_contextFreeTypes.TryGetValue(node, out Type? cached))
                    {
                        return cached;
                    }

                    Type returnType = GetReturnTypeFromBody(node, checkMode);
                    Signature returnOnlySignature = NewSignature(
                        SignatureFlags.IsNonInferrable,
                        null,
                        null,
                        null,
                        null,
                        returnType,
                        null,
                        0);
                    Type returnOnlyType = NewObjectType(
                        ObjectFlags.Anonymous,
                        GetSymbolOfDeclarationForFunctionExpression(node));
                    SetStructuredTypeMembers(
                        returnOnlyType,
                        null,
                        [returnOnlySignature],
                        null,
                        null);
                    returnOnlyType.ObjectFlagsValue |= ObjectFlags.NonInferrableType;
                    _contextFreeTypes[node] = returnOnlyType;
                    return returnOnlyType;
                }
            }

            return AnyFunctionType ??
                throw UnsupportedFunctionExpressionFeature("AnyFunctionType initialization");
        }

        bool hasGrammarError = CheckGrammarFunctionLikeDeclaration(node);
        if (!hasGrammarError && node.Kind == Kind.FunctionExpression)
        {
            _ = CheckGrammarForGenerator(node);
        }

        ContextuallyCheckFunctionExpressionOrObjectLiteralMethod(node, checkMode);
        return GetTypeOfSymbol(GetSymbolOfDeclarationForFunctionExpression(node));
    }

    /// <summary>Ports upstream <c>contextuallyCheckFunctionExpressionOrObjectLiteralMethod</c>.</summary>
    private void ContextuallyCheckFunctionExpressionOrObjectLiteralMethod(Node node, CheckMode checkMode)
    {
        NodeLinks links = NodeLinks.Get(node);
        if ((links.Flags & NodeCheckFlags.ContextChecked) != 0)
        {
            return;
        }

        Signature? contextualSignature = GetContextualSignature(node);
        if ((links.Flags & NodeCheckFlags.ContextChecked) != 0)
        {
            return;
        }

        links.Flags |= NodeCheckFlags.ContextChecked;
        Symbol declarationSymbol = GetSymbolOfDeclarationForFunctionExpression(node);
        Signature[]? callSignatures = GetSignaturesOfType(
            GetTypeOfSymbol(declarationSymbol),
            SignatureKind.Call);
        Signature? signature = callSignatures is { Length: > 0 } ? callSignatures[0] : null;
        if (signature is null)
        {
            return;
        }

        if (IsContextSensitiveFunctionExpression(node))
        {
            if (contextualSignature is not null)
            {
                if ((checkMode & CheckMode.Inferential) != 0)
                {
                    throw UnsupportedFunctionExpressionFeature("inferential contextual parameter inference");
                }

                AssignContextualParameterTypes(signature, contextualSignature);
            }
            else
            {
                AssignNonContextualParameterTypes(signature);
            }
        }
        else if (contextualSignature is not null &&
                 NodeAccessors.TypeParameters(node) is null &&
                 (contextualSignature.Parameters()?.Length ?? 0) >
                 (NodeAccessors.Parameters(node)?.Length ?? 0) &&
                 (checkMode & CheckMode.Inferential) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("inferential annotated-parameter inference");
        }

        if (contextualSignature is not null &&
            GetReturnTypeFromAnnotation(node) is null &&
            signature.ResolvedReturnType is null)
        {
            Type returnType = GetReturnTypeFromBody(
                node,
                checkMode & ~CheckMode.SkipContextSensitive);
            if (signature.ResolvedReturnType is null)
            {
                signature.ResolvedReturnType = returnType;
            }
        }

        CheckFunctionExpressionSignatureCore(node);
    }

    /// <summary>
    /// Checks the function-expression signature facts consumed by this slice. Type
    /// parameters, parameter annotations, and return annotations are checked through
    /// TypeNodes; binding-pattern parameter diagnostics remain an explicit boundary.
    /// </summary>
    private void CheckFunctionExpressionSignatureCore(Node node)
    {
        CheckFunctionExpressionTypeParameters(NodeAccessors.TypeParameters(node));

        Node[]? parameters = NodeAccessors.Parameters(node);
        bool contextSensitive = IsContextSensitiveFunctionExpression(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                Node parameter = parameters[index];
                Node? name = NodeAccessors.Name(parameter);
                if (name is not null && AstTools.IsBindingPattern(name))
                {
                    throw UnsupportedFunctionExpressionFeature("binding-pattern parameter types");
                }

                if (NodeAccessors.Type(parameter) is { } parameterType)
                {
                    _ = GetTypeFromTypeNode(parameterType);
                    if (GetSymbolOfDeclaration(parameter) is { } parameterSymbol)
                    {
                        ValueSymbolLinks links = ValueSymbolLinks.Get(parameterSymbol);
                        if (links.ResolvedType is null)
                        {
                            links.ResolvedType = GetWidenedTypeForVariableLikeDeclaration(
                                parameter,
                                reportErrors: !contextSensitive);
                        }
                    }
                }
            }
        }

        if (NodeAccessors.Type(node) is { } returnType)
        {
            _ = GetTypeFromTypeNode(returnType);
        }

        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>Ports upstream <c>checkTypeParameters</c> for arrow and function expressions.</summary>
    private void CheckFunctionExpressionTypeParameters(Node[]? typeParameterDeclarations)
    {
        if (typeParameterDeclarations is null)
        {
            return;
        }

        bool seenDefault = false;
        for (int index = 0; index < typeParameterDeclarations.Length; index++)
        {
            Node node = typeParameterDeclarations[index];
            CheckFunctionExpressionTypeParameter(node);
            TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
            Node? defaultTypeNode = declaration.DefaultType;
            if (defaultTypeNode is not null)
            {
                seenDefault = true;
                CheckFunctionExpressionTypeParametersNotReferenced(
                    defaultTypeNode,
                    typeParameterDeclarations,
                    index);
            }
            else if (seenDefault)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.RequiredTypeParametersMayNotFollowOptionalTypeParameters);
            }

            Symbol nodeSymbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Bound type parameter has no symbol.");
            for (int previous = 0; previous < index; previous++)
            {
                if (ReferenceEquals(GetSymbolOfDeclaration(typeParameterDeclarations[previous]), nodeSymbol))
                {
                    Node name = declaration.Name
                        ?? throw new InvalidOperationException("TypeParameterDeclaration has no name.");
                    _ = Error(
                        name,
                        DiagnosticMessages.DuplicateIdentifier0,
                        BinderTools.DeclarationNameToString(name));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkTypeParameter</c> for this slice's supported type nodes.</summary>
    private void CheckFunctionExpressionTypeParameter(Node node)
    {
        _ = CheckGrammarModifiers(node);
        TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
        if (declaration.Expression is not null)
        {
            _ = GrammarErrorOnFirstToken(declaration.Expression, DiagnosticMessages.TypeExpected);
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound type parameter has no symbol.");
        Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);

        // Resolve the declared constraint through TypeNodes and store it on the real
        // TypeParameter so shared constraint consumers observe the same identity.
        _ = GetFunctionExpressionConstraintFromTypeParameter(typeParameter);
        _ = GetBaseConstraintOfType(typeParameter);
        bool circularConstraint = HasCircularFunctionExpressionConstraint(typeParameter);
        if (circularConstraint && declaration.Constraint is not null)
        {
            _ = Error(
                declaration.Constraint,
                DiagnosticMessages.TypeParameter0HasACircularConstraint,
                TypeToString(typeParameter));
        }

        Type? resolvedDefault = GetFunctionExpressionResolvedTypeParameterDefault(typeParameter);
        if (resolvedDefault is not null &&
            ReferenceEquals(resolvedDefault, GetFunctionExpressionCircularDefaultType()))
        {
            _ = Error(
                declaration.DefaultType,
                DiagnosticMessages.TypeParameter0HasACircularDefault,
                TypeToString(typeParameter));
        }

        Type? constraintType = circularConstraint
            ? null
            : GetFunctionExpressionConstraintFromTypeParameter(typeParameter);
        Type? defaultType = GetFunctionExpressionDefaultFromTypeParameter(typeParameter);
        if (constraintType is not null && defaultType is not null)
        {
            Type? instantiated = InstantiateType(
                constraintType,
                NewSimpleTypeMapper(typeParameter, defaultType));
            _ = CheckTypeAssignableTo(
                defaultType,
                GetTypeWithThisArgument(
                    instantiated ?? throw new InvalidOperationException("Constraint instantiation returned null."),
                    defaultType,
                    needApparentType: false),
                declaration.DefaultType,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1);
        }

        Node name = declaration.Name
            ?? throw new InvalidOperationException("TypeParameterDeclaration has no name.");
        CheckTypeNameIsReserved(name, DiagnosticMessages.TypeParameterNameCannotBe0);
    }

    /// <summary>Ports the supported checks in upstream <c>checkTypeParametersNotReferenced</c>.</summary>
    private void CheckFunctionExpressionTypeParametersNotReferenced(
        Node root,
        Node[] typeParameters,
        int index)
    {
        bool Visit(Node node)
        {
            if (AstTools.IsTypeReferenceNode(node))
            {
                Type type = GetTypeFromTypeReference(node);
                if ((type.Flags() & TypeFlags.TypeParameter) != 0)
                {
                    for (int current = index; current < typeParameters.Length; current++)
                    {
                        Symbol? parameterSymbol = GetSymbolOfDeclaration(typeParameters[current]);
                        if (ReferenceEquals(type.SymbolValue, parameterSymbol))
                        {
                            _ = Error(
                                node,
                                DiagnosticMessages.TypeParameterDefaultsCanOnlyReferencePreviouslyDeclaredTypeParameters);
                        }
                    }
                }
            }

            _ = node.ForEachChild(child => Visit(child));
            return false;
        }

        _ = Visit(root);
    }

    /// <summary>Returns the first declaration-backed type node selected from a type parameter symbol.</summary>
    private static Node? GetFunctionExpressionTypeParameterNode(
        Type type,
        Func<TypeParameterDeclaration, Node?> selector)
    {
        Node[]? declarations = type.SymbolValue?.Declarations();
        if (declarations is null)
        {
            return null;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (declarations[index] is TypeParameterDeclaration declaration &&
                selector(declaration) is { } selected)
            {
                return selected;
            }
        }

        return null;
    }

    /// <summary>
    /// Ports the declaration-backed branches of upstream <c>getConstraintFromTypeParameter</c>.
    /// Existing shared TypeParameters only consumes a pre-resolved <c>Constraint</c> field.
    /// </summary>
    private Type? GetFunctionExpressionConstraintFromTypeParameter(Type type)
    {
        if ((type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.Constraint is not null)
        {
            return typeParameter.Constraint;
        }

        if (typeParameter.TargetData is { } target)
        {
            Type? targetConstraint = GetFunctionExpressionConstraintOfTypeParameter(target);
            if (targetConstraint is null)
            {
                return null;
            }

            Type? instantiated = InstantiateType(targetConstraint, typeParameter.Mapper);
            if (instantiated is not null)
            {
                typeParameter.Constraint = instantiated;
            }

            return instantiated;
        }

        Node? constraintDeclaration = GetFunctionExpressionTypeParameterNode(
            type,
            declaration => declaration.Constraint);
        if (constraintDeclaration is null)
        {
            return null;
        }

        Type constraint = GetTypeFromTypeNode(constraintDeclaration);
        if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
        {
            constraint = RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        typeParameter.Constraint = constraint;
        return constraint;
    }

    /// <summary>Returns the non-circular declared constraint of a type parameter, or null.</summary>
    internal Type? GetFunctionExpressionConstraintOfTypeParameter(Type typeParameter)
    {
        if ((typeParameter.Flags() & TypeFlags.TypeParameter) == 0 ||
            HasCircularFunctionExpressionConstraint(typeParameter))
        {
            return null;
        }

        return GetFunctionExpressionConstraintFromTypeParameter(typeParameter);
    }

    /// <summary>Returns the type-parameter constraint or unknown, matching upstream helper semantics.</summary>
    private Type GetFunctionExpressionConstraintOrUnknown(Type typeParameter) =>
        GetFunctionExpressionConstraintOfTypeParameter(typeParameter) ??
        RequireInitializedType(UnknownType, nameof(UnknownType));

    /// <summary>Detects cycles in the supported type-parameter constraint graph.</summary>
    private bool HasCircularFunctionExpressionConstraint(Type typeParameter) =>
        HasCircularFunctionExpressionConstraint(typeParameter, []);

    private bool HasCircularFunctionExpressionConstraint(
        Type typeParameter,
        HashSet<Type> stack)
    {
        if (!stack.Add(typeParameter))
        {
            return true;
        }

        try
        {
            Type? constraint = GetFunctionExpressionConstraintFromTypeParameter(typeParameter);
            return constraint is not null &&
                   FunctionExpressionConstraintContainsCycle(constraint, stack);
        }
        finally
        {
            _ = stack.Remove(typeParameter);
        }
    }

    private bool FunctionExpressionConstraintContainsCycle(Type type, HashSet<Type> stack)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.TypeParameter) != 0)
        {
            return HasCircularFunctionExpressionConstraint(type, stack);
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] constituents = type.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                if (FunctionExpressionConstraintContainsCycle(constituents[index], stack))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Ports the declaration-backed branches of upstream <c>getResolvedTypeParameterDefault</c>.
    /// The shared implementation rejects declaration defaults before resolving them.
    /// </summary>
    internal Type? GetFunctionExpressionResolvedTypeParameterDefault(Type type)
    {
        TypeParameter typeParameter = type.AsTypeParameter();
        if (typeParameter.ResolvedDefaultType is not null)
        {
            if (ReferenceEquals(typeParameter.ResolvedDefaultType, GetFunctionExpressionResolvingDefaultType()))
            {
                typeParameter.ResolvedDefaultType = GetFunctionExpressionCircularDefaultType();
            }

            return typeParameter.ResolvedDefaultType;
        }

        if (typeParameter.TargetData is { } target)
        {
            Type? targetDefault = GetFunctionExpressionResolvedTypeParameterDefault(target);
            if (targetDefault is not null &&
                !ReferenceEquals(targetDefault, GetFunctionExpressionCircularDefaultType()))
            {
                typeParameter.ResolvedDefaultType = InstantiateType(targetDefault, typeParameter.Mapper);
            }

            return typeParameter.ResolvedDefaultType;
        }

        Node? defaultDeclaration = GetFunctionExpressionTypeParameterNode(
            type,
            declaration => declaration.DefaultType);
        if (defaultDeclaration is null)
        {
            return null;
        }

        Type resolving = GetFunctionExpressionResolvingDefaultType();
        typeParameter.ResolvedDefaultType = resolving;
        Type defaultType;
        try
        {
            defaultType = GetTypeFromTypeNode(defaultDeclaration);
        }
        catch
        {
            if (ReferenceEquals(typeParameter.ResolvedDefaultType, resolving))
            {
                typeParameter.ResolvedDefaultType = null;
            }

            throw;
        }

        if (ReferenceEquals(typeParameter.ResolvedDefaultType, resolving))
        {
            typeParameter.ResolvedDefaultType = defaultType;
        }

        return typeParameter.ResolvedDefaultType;
    }

    /// <summary>Returns the resolved default type, filtering circular defaults as upstream does.</summary>
    internal Type? GetFunctionExpressionDefaultFromTypeParameter(Type? type)
    {
        if (type is null || (type.Flags() & TypeFlags.TypeParameter) == 0)
        {
            return null;
        }

        Type? resolved = GetFunctionExpressionResolvedTypeParameterDefault(type);
        return resolved is null ||
               ReferenceEquals(resolved, GetFunctionExpressionCircularDefaultType()) ||
               ReferenceEquals(resolved, GetFunctionExpressionResolvingDefaultType())
            ? null
            : resolved;
    }

    private Type GetFunctionExpressionDefaultOrUnknown(Type typeParameter) =>
        GetFunctionExpressionDefaultFromTypeParameter(typeParameter) ??
        RequireInitializedType(UnknownType, nameof(UnknownType));

    private Type GetFunctionExpressionResolvingDefaultType() =>
        _functionExpressionResolvingDefaultType ??=
            NewIntrinsicType(TypeFlags.Any, "resolving");

    private Type GetFunctionExpressionCircularDefaultType() =>
        _functionExpressionCircularDefaultType ??=
            NewIntrinsicType(TypeFlags.Any, "circular");

    /// <summary>
    /// Adapter used by the verifier and later Expression wiring because the existing
    /// Expression worker switch has not yet added the ArrowFunction/FunctionExpression cases.
    /// It preserves the upstream contextual-type stack and contextual check-mode bit.
    /// </summary>
    internal Type CheckFunctionExpressionWithContextualType(
        Node node,
        Type? contextualType,
        CheckMode checkMode)
    {
        PushContextualType(node, contextualType, isCache: false);
        try
        {
            return CheckFunctionExpressionOrObjectLiteralMethod(node, checkMode | CheckMode.Contextual);
        }
        finally
        {
            PopContextualType();
        }
    }

    private void CheckNodeDeferredForFunctionExpression(Node node)
    {
        SourceFile enclosingFile = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Function expression is not parented to a source file.");
        SourceFileLinks links = GetSourceFileLinks(enclosingFile);
        if (!links.TypeChecked)
        {
            links.DeferredNodes ??= new OrderedSet<Node>();
            links.DeferredNodes.Add(node);
        }
    }

    private static Symbol GetSymbolOfDeclarationForFunctionExpression(Node node)
    {
        return GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Function expression must be bound before checking.");
    }

    private static NotSupportedException UnsupportedFunctionExpressionFeature(string feature) =>
        new($"Function-expression checker feature '{feature}' is outside Checker/FunctionExpressions.");
}
