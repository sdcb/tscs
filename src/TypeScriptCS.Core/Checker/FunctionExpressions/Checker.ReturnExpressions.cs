// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getReturnTypeFromBody, checkAndAggregateReturnExpressionTypes,
// mayReturnNever, and checkFunctionExpressionOrObjectLiteralMethodDeferred).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports return-expression aggregation, single-member
// subtype-union preservation, literal return widening, contextual return
// preservation, and deferred arrow/function-expression checking over
// Functions.CheckReturnExpression, UnwrapReturnType,
// CheckAllCodePathsInNonVoidFunctionReturnOrThrow, and FunctionHasImplicitReturn.
// Async, generator, promise, and recursive call-return inference branches fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly record struct AggregatedReturnExpressionTypes(Type[]? Types, bool IsNeverReturning);

    /// <summary>Ports upstream <c>getReturnTypeFromBody</c> for synchronous, non-generator arrows and functions.</summary>
    internal Type GetReturnTypeFromBody(Node fn, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(fn);
        Node? body = NodeAccessors.Body(fn);
        if (body is null)
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        FunctionFlags functionFlags = GetFunctionFlags(fn);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("generator return type inference");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("async return type inference");
        }

        Type? returnType = null;
        if (!AstTools.IsBlock(body))
        {
            returnType = CheckReturnExpressionCachedEx(
                body,
                checkMode & ~CheckMode.SkipGenericFunctions);
            if (IsConstContext(body))
            {
                returnType = GetRegularTypeOfLiteralType(returnType)
                    ?? throw new InvalidOperationException("Regular const-context type resolved to null.");
            }
        }
        else
        {
            AggregatedReturnExpressionTypes aggregated =
                CheckAndAggregateReturnExpressionTypes(fn, checkMode);
            if (aggregated.IsNeverReturning)
            {
                return RequireInitializedType(NeverType, nameof(NeverType));
            }

            Type[] types = aggregated.Types ?? [];
            if (types.Length == 0)
            {
                Type? contextualReturnType = GetContextualReturnType(fn, ContextFlags.None);
                Type candidateForUndefined = contextualReturnType is null
                    ? RequireInitializedType(VoidType, nameof(VoidType))
                    : UnwrapReturnType(contextualReturnType, functionFlags);
                returnType = contextualReturnType is not null &&
                    MaybeTypeOfKind(candidateForUndefined, TypeFlags.Undefined)
                    ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
                    : RequireInitializedType(VoidType, nameof(VoidType));
            }
            else
            {
                returnType = types.Length == 1
                    ? types[0]
                    : GetSubtypeReducedPrimitiveUnion(types);
            }
        }

        if (returnType is not null)
        {
            ReportErrorsFromWidening(fn, returnType, WideningKind.FunctionReturn);
            if (IsUnitType(returnType))
            {
                Signature? contextualSignature = GetContextualSignatureForFunctionLikeDeclaration(fn);
                Type? contextualType = null;
                if (contextualSignature is not null)
                {
                    if (ReferenceEquals(contextualSignature, GetSignatureFromDeclaration(fn)))
                    {
                        contextualType = returnType;
                    }
                    else
                    {
                        contextualType = InstantiateContextualTypeForObjectLiteral(
                            GetFunctionExpressionReturnTypeOfSignature(contextualSignature),
                            fn,
                            ContextFlags.None);
                    }
                }

                returnType = GetWidenedLiteralLikeTypeForContextualReturnTypeIfNeeded(
                    returnType,
                    contextualType,
                    isAsync: false);
            }

            returnType = GetWidenedType(returnType);
        }

        return returnType ?? RequireInitializedType(VoidType, nameof(VoidType));
    }

    /// <summary>Ports <c>checkAndAggregateReturnExpressionTypes</c> for supported synchronous return expressions.</summary>
    private AggregatedReturnExpressionTypes CheckAndAggregateReturnExpressionTypes(
        Node fn,
        CheckMode checkMode)
    {
        FunctionFlags functionFlags = GetFunctionFlags(fn);
        List<Type>? aggregatedTypes = null;
        bool hasReturnWithNoExpression = FunctionHasImplicitReturn(fn);
        bool hasReturnOfTypeNever = false;
        Node body = NodeAccessors.Body(fn)
            ?? throw new InvalidOperationException("Function has no body.");

        _ = ForEachReturnStatementForFunctionExpressions(body, returnStatement =>
        {
            Node? expression = NodeAccessors.Expression(returnStatement);
            if (expression is null)
            {
                hasReturnWithNoExpression = true;
                return false;
            }

            expression = AstTools.SkipParentheses(expression);
            if ((functionFlags & FunctionFlags.Async) != 0 &&
                expression.Kind == Kind.AwaitExpression)
            {
                throw UnsupportedFunctionExpressionFeature("async return await unwrapping");
            }

            if (expression.Kind == Kind.CallExpression)
            {
                throw UnsupportedFunctionExpressionFeature(
                    "call-expression return inference including bare recursive calls");
            }

            Type type = CheckReturnExpressionCachedEx(
                expression,
                checkMode & ~CheckMode.SkipGenericFunctions);
            if ((type.Flags() & TypeFlags.Never) != 0)
            {
                hasReturnOfTypeNever = true;
            }

            if (IsConstContext(expression))
            {
                type = GetRegularTypeOfLiteralType(type)
                    ?? throw new InvalidOperationException("Regular return-expression type resolved to null.");
            }

            if (aggregatedTypes is null || !ContainsReference(aggregatedTypes, type))
            {
                (aggregatedTypes ??= []).Add(type);
            }

            return false;
        });

        if ((aggregatedTypes?.Count ?? 0) == 0 &&
            !hasReturnWithNoExpression &&
            (hasReturnOfTypeNever || MayReturnNever(fn)))
        {
            return new AggregatedReturnExpressionTypes(null, IsNeverReturning: true);
        }

        if (StrictNullChecks &&
            aggregatedTypes is { Count: > 0 } &&
            hasReturnWithNoExpression &&
            !ContainsReference(aggregatedTypes, RequireInitializedType(UndefinedType, nameof(UndefinedType))))
        {
            aggregatedTypes.Add(RequireInitializedType(UndefinedType, nameof(UndefinedType)));
        }

        return new AggregatedReturnExpressionTypes(
            aggregatedTypes?.ToArray(),
            IsNeverReturning: false);
    }

    /// <summary>Ports upstream <c>mayReturnNever</c> for function expressions and arrow functions.</summary>
    private static bool MayReturnNever(Node fn)
    {
        return fn.Kind switch
        {
            Kind.FunctionExpression or Kind.ArrowFunction => true,
            Kind.MethodDeclaration => fn.Parent?.Kind == Kind.ObjectLiteralExpression,
            _ => false,
        };
    }

    /// <summary>Traverses only control-flow-bearing statements, matching upstream <c>ForEachReturnStatement</c>.</summary>
    private static bool ForEachReturnStatementForFunctionExpressions(Node body, Func<Node, bool> visitor)
    {
        switch (body.Kind)
        {
            case Kind.ReturnStatement:
                return visitor(body);

            case Kind.CaseBlock:
            case Kind.Block:
            case Kind.IfStatement:
            case Kind.DoStatement:
            case Kind.WhileStatement:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.WithStatement:
            case Kind.SwitchStatement:
            case Kind.CaseClause:
            case Kind.DefaultClause:
            case Kind.LabeledStatement:
            case Kind.TryStatement:
            case Kind.CatchClause:
                return body.ForEachChild(child => ForEachReturnStatementForFunctionExpressions(child, visitor));

            default:
                return false;
        }
    }

    /// <summary>
    /// Matches <c>checkExpressionCachedEx</c> for return expressions while routing the
    /// Identifier and nested-function cases that the existing Expression worker has not yet wired.
    /// </summary>
    private Type CheckReturnExpressionCachedEx(Node node, CheckMode checkMode)
    {
        if (checkMode != CheckMode.Normal)
        {
            return CheckReturnExpressionEx(node, checkMode);
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            links.ResolvedType = CheckReturnExpressionEx(node, checkMode);
        }

        return links.ResolvedType;
    }

    /// <summary>Checks a return expression through Expression, with narrow adapters for identifiers and arrows.</summary>
    private Type CheckReturnExpressionEx(Node node, CheckMode checkMode)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                return CheckReturnIdentifier(node);

            case Kind.ParenthesizedExpression:
            {
                Node expression = NodeCasts.AsParenthesizedExpression(node).Expression
                    ?? throw new InvalidOperationException("Parenthesized return expression has no expression.");
                return CheckReturnExpressionEx(expression, checkMode);
            }

            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
                return CheckFunctionExpressionOrObjectLiteralMethod(node, checkMode);

            default:
                return CheckExpressionEx(node, checkMode);
        }
    }

    /// <summary>
    /// Resolves an identifier return expression through Symbols and Flow without duplicating the
    /// general identifier checker. Unsupported alias and structured-reference branches fail explicitly.
    /// </summary>
    private Type CheckReturnIdentifier(Node node)
    {
        Symbol symbol = GetResolvedSymbol(node);
        if (ReferenceEquals(symbol, UnknownSymbol))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        if (ReferenceEquals(symbol, ArgumentsSymbol))
        {
            return GetTypeOfSymbol(symbol);
        }

        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedFunctionExpressionFeature("alias identifier return expression");
        }

        Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol) ?? symbol;
        Node? declaration = localOrExportSymbol.ValueDeclaration();
        Type type = declaration is { Kind: Kind.Parameter } parameterDeclaration &&
            parameterDeclaration.Parent is { Kind: Kind.FunctionExpression or Kind.ArrowFunction }
                ? GetParameterSymbolTypeForFunctionExpressions(localOrExportSymbol)
                : GetTypeOfSymbol(localOrExportSymbol);
        if ((localOrExportSymbol.Flags() & SymbolFlags.Variable) == 0)
        {
            return type;
        }

        if (declaration is null)
        {
            return type;
        }

        Node? flowContainer = GetContainingFunctionForFunctionExpressions(node);
        return GetFlowTypeOfReferenceEx(
            node,
            type,
            type,
            flowContainer,
            flowNode: null);
    }

    /// <summary>Ports upstream <c>checkFunctionExpressionOrObjectLiteralMethodDeferred</c> for arrows and function expressions.</summary>
    internal void CheckFunctionExpressionOrObjectLiteralMethodDeferred(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.FunctionExpression or Kind.ArrowFunction))
        {
            throw new NotSupportedException(
                "Deferred object-literal method checking belongs to the object-method checker slice.");
        }

        FunctionFlags functionFlags = GetFunctionFlags(node);
        Type? returnType = GetReturnTypeFromAnnotation(node);
        CheckAllCodePathsInNonVoidFunctionReturnOrThrow(node, returnType);
        Node? body = NodeAccessors.Body(node);
        if (body is null)
        {
            return;
        }

        if (NodeAccessors.Type(node) is null)
        {
            _ = GetFunctionExpressionReturnTypeOfSignature(GetSignatureFromDeclaration(node));
        }

        if (AstTools.IsBlock(body))
        {
            _ = CheckSourceElement(body);
            return;
        }

        Type exprType = CheckReturnExpressionEx(body, CheckMode.Normal);
        if (returnType is not null)
        {
            Type returnOrPromisedType = UnwrapReturnType(returnType, functionFlags);
            CheckReturnExpression(
                node,
                returnOrPromisedType,
                body,
                body,
                exprType,
                inConditionalExpression: false);
        }
    }
}
