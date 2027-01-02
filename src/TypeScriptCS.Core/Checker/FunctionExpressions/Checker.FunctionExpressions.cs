// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkFunctionExpressionOrObjectLiteralMethod,
// contextuallyCheckFunctionExpressionOrObjectLiteralMethod,
// isContextSensitive, isContextSensitiveFunctionLikeDeclaration,
// hasContextSensitiveReturnExpression, hasContextSensitiveYieldExpression).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the function-expression and arrow-function
// contextual signature and return-expression entry path over the existing
// Symbols, Functions, Signatures, Expression, Grammar, and Flow checker slices.
// CheckExpressionWorker dispatches both expression kinds here in its owning slice;
// the general inference context and unsupported async/generator paths remain explicit boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Context-free return-only types cached for skipped context-sensitive functions.</summary>
    private readonly Dictionary<Node, Type> _contextFreeTypes = [];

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
    /// Checks the function-expression signature facts consumed by this slice. Parameter
    /// and return annotations are resolved through TypeNodes; diagnostic traversal of
    /// parameters and type parameters remains an explicit boundary.
    /// </summary>
    private void CheckFunctionExpressionSignatureCore(Node node)
    {
        if (NodeAccessors.TypeParameters(node) is not null)
        {
            throw UnsupportedFunctionExpressionFeature("checkSignatureDeclaration type parameters");
        }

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
    }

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
