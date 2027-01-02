// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getReturnTypeFromBody, checkAndAggregateReturnExpressionTypes,
// functionHasImplicitReturn, mayReturnNever) and
// .reference/TypeScript/tsc/internal/checker/flow.go (isConstantReference,
// ensureAssignmentsMarked, markNodeAssignmentsWorker, isSymbolAssigned;
// identifier and assignment-scan subset).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds the Functions-facing synchronous return-inference
// entry over the existing FunctionExpressions, Signatures, Functions, Expressions,
// Symbols, Flow, and Types checker slices. It preserves return traversal
// order, aggregation identity, subtype-reduced union construction, strict-null
// implicit-return augmentation, contextual literal widening, ordinary call returns,
// and upstream bare self-call never inference. Async, generator, promise, await,
// and yield inference remain explicit unsupported boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Production entry used by <c>Checker/Functions</c>, corresponding to upstream
    /// <c>getReturnTypeFromBody</c>.
    /// </summary>
    internal Type GetReturnTypeFromBodyForFunctions(Node fn, CheckMode checkMode)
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
            throw UnsupportedReturnInferenceFeature("generator return type inference");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedReturnInferenceFeature("async return type inference");
        }

        Type? returnType = null;
        if (!AstTools.IsBlock(body))
        {
            returnType = CheckReturnExpressionForInference(
                body,
                checkMode & ~CheckMode.SkipGenericFunctions);
            if (IsConstContext(body))
            {
                returnType = GetRegularTypeOfLiteralType(returnType)
                    ?? throw new InvalidOperationException("Regular const-context return type resolved to null.");
            }
        }
        else
        {
            AggregatedReturnExpressionTypes aggregated =
                CheckAndAggregateReturnExpressionTypesForReturnInference(fn, checkMode);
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
                return contextualReturnType is not null &&
                    MaybeTypeOfKind(candidateForUndefined, TypeFlags.Undefined)
                    ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
                    : RequireInitializedType(VoidType, nameof(VoidType));
            }

            // Upstream getUnionTypeEx returns a single type unchanged before subtype
            // reduction; the shared primitive reducer handles the remaining primitive
            // unions while structured subtype reduction remains in the relation slice.
            returnType = types.Length == 1
                ? types[0]
                : GetSubtypeReducedPrimitiveUnion(types);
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

                returnType = GetWidenedLiteralLikeTypeForContextualReturnTypeIfNeededForReturnInference(
                    returnType,
                    contextualType);
            }

            returnType = GetWidenedType(returnType);
        }

        return returnType ?? RequireInitializedType(VoidType, nameof(VoidType));
    }

    /// <summary>
    /// Ports upstream <c>checkAndAggregateReturnExpressionTypes</c>. Returns are visited
    /// in source order through <c>ForEachReturnStatement</c>, and types are appended only
    /// when no reference-identical type is already present.
    /// </summary>
    private AggregatedReturnExpressionTypes CheckAndAggregateReturnExpressionTypesForReturnInference(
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
            if (IsBareRecursiveCallReturnForReturnInference(fn, expression))
            {
                hasReturnOfTypeNever = true;
                return false;
            }

            Type type = CheckReturnExpressionForInference(
                expression,
                checkMode & ~CheckMode.SkipGenericFunctions);
            if ((functionFlags & FunctionFlags.Async) != 0)
            {
                throw UnsupportedReturnInferenceFeature("async return awaited-type inference");
            }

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

    /// <summary>
    /// Recognizes a bare call to the currently inferred function. Direct declaration and
    /// self-initialized variable forms publish the allocated function type into the shared
    /// expression cache, avoiding the unported initializer and outer-flow adapters.
    /// </summary>
    private bool IsBareRecursiveCallReturnForReturnInference(Node fn, Node expression)
    {
        if (expression.Kind != Kind.CallExpression)
        {
            return false;
        }

        CallExpression call = NodeCasts.AsCallExpression(expression);
        Node? callee = call.Expression;
        if (callee is null || callee.Kind != Kind.Identifier)
        {
            return false;
        }

        Symbol? functionSymbol = GetSymbolOfDeclaration(fn);
        if (functionSymbol is null)
        {
            return false;
        }

        Symbol resolvedCallee = GetResolvedSymbol(callee);
        bool resolvesDirectlyToFunction = ReferenceEquals(
            GetMergedSymbol(resolvedCallee),
            GetMergedSymbol(functionSymbol));
        bool isSelfInitializedVariable = false;
        if (resolvedCallee.ValueDeclaration() is { Kind: Kind.VariableDeclaration } variableDeclaration &&
            NodeAccessors.Type(variableDeclaration) is null &&
            NodeAccessors.Initializer(variableDeclaration) is { } initializer)
        {
            isSelfInitializedVariable = ReferenceEquals(AstTools.SkipParentheses(initializer), fn);
        }

        Node? valueDeclaration = functionSymbol.ValueDeclaration();
        bool isFunctionExpressionOrArrow = valueDeclaration is not null &&
            valueDeclaration.Kind is Kind.FunctionExpression or Kind.ArrowFunction;
        bool canPublishFunctionType = resolvesDirectlyToFunction ||
            (isSelfInitializedVariable &&
             (!isFunctionExpressionOrArrow || IsConstantReferenceForReturnInference(callee)));

        Type calleeType;
        if (canPublishFunctionType)
        {
            calleeType = GetTypeOfSymbol(resolvedCallee);
            TypeNodeLinks calleeLinks = TypeNodeLinks.Get(callee);
            calleeLinks.ResolvedType ??= calleeType;
        }
        else
        {
            calleeType = CheckExpressionCached(callee);
        }

        if (!ReferenceEquals(
                GetMergedSymbol(calleeType.Symbol()),
                GetMergedSymbol(functionSymbol)))
        {
            return false;
        }

        return !isFunctionExpressionOrArrow ||
            IsConstantReferenceForReturnInference(callee);
    }

    /// <summary>
    /// Shared return-expression checking entry for ordinary functions and body
    /// inference. Normal mode uses the expression cache; type-parameter identifiers keep
    /// their un-narrowed symbol type while the shared flow slice cannot construct generic
    /// constraint-substitution state.
    /// </summary>
    internal Type CheckReturnExpressionForInference(Node expression, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(expression);
        Node? containingFunction = GetContainingFunctionForFunctionExpressions(expression);
        if (containingFunction is null || containingFunction.Kind != Kind.FunctionDeclaration)
        {
            return CheckReturnExpressionCachedEx(expression, checkMode);
        }

        if (checkMode == CheckMode.Normal && expression.Kind == Kind.Identifier)
        {
            Symbol symbol = GetResolvedSymbol(expression);
            if (!ReferenceEquals(symbol, UnknownSymbol) &&
                (symbol.Flags() & SymbolFlags.Alias) == 0)
            {
                Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol) ?? symbol;
                Type symbolType = GetTypeOfSymbol(localOrExportSymbol);
                if ((symbolType.Flags() & TypeFlags.TypeParameter) != 0)
                {
                    TypeNodeLinks links = TypeNodeLinks.Get(expression);
                    links.ResolvedType ??= symbolType;
                    return links.ResolvedType;
                }
            }
        }

        return checkMode == CheckMode.Normal
            ? CheckExpressionCached(expression)
            : CheckExpressionEx(expression, checkMode);
    }

    /// <summary>
    /// Ports the identifier/reference portion of upstream <c>isConstantReference</c>
    /// needed to decide whether a self-call through a function expression or arrow is stable.
    /// </summary>
    private bool IsConstantReferenceForReturnInference(Node node)
    {
        if (node.Kind == Kind.ThisKeyword)
        {
            return true;
        }

        if (node.Kind != Kind.Identifier || IsThisInTypeQuery(node))
        {
            return false;
        }

        Symbol symbol = GetResolvedSymbol(node);
        if (IsConstantVariableForReturnInference(symbol))
        {
            return true;
        }

        if (IsParameterOrMutableLocalVariableForReturnInference(symbol) &&
            !IsSymbolAssignedForReturnInference(symbol))
        {
            return true;
        }

        return symbol.ValueDeclaration() is { Kind: Kind.FunctionExpression };
    }

    private bool IsConstantVariableForReturnInference(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        return (symbol.Flags() & SymbolFlags.Variable) != 0 &&
            declaration is not null &&
            (GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) != 0;
    }

    private bool IsParameterOrMutableLocalVariableForReturnInference(Symbol symbol)
    {
        Node? valueDeclaration = symbol.ValueDeclaration();
        if (valueDeclaration is null)
        {
            return false;
        }

        Node declaration = AstTools.GetRootDeclaration(valueDeclaration);
        if (declaration.Kind == Kind.Parameter)
        {
            return true;
        }

        if (declaration.Kind != Kind.VariableDeclaration)
        {
            return false;
        }

        if (declaration.Parent?.Kind == Kind.CatchClause)
        {
            return true;
        }

        Node? declarationList = declaration.Parent;
        if (declarationList is null ||
            (declarationList.Flags & NodeFlags.Let) == 0 ||
            (AstTools.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) != 0)
        {
            return false;
        }

        Node? variableStatement = declarationList.Parent;
        return !(variableStatement?.Kind == Kind.VariableStatement &&
            variableStatement.Parent is not null &&
            AstTools.IsGlobalSourceFile(variableStatement.Parent));
    }

    /// <summary>
    /// Ports the conservative assignment scan in upstream <c>ensureAssignmentsMarked</c>
    /// for the identifier case needed by <c>isConstantReference</c>.
    /// </summary>
    private bool IsSymbolAssignedForReturnInference(Symbol symbol)
    {
        Node? declaration = symbol.ValueDeclaration();
        if (declaration is null)
        {
            return false;
        }

        Node? root = declaration;
        while (root is not null &&
               root.Kind is not (Kind.SourceFile or Kind.FunctionDeclaration or Kind.FunctionExpression or
                   Kind.ArrowFunction or Kind.MethodDeclaration or Kind.Constructor or Kind.GetAccessor or
                   Kind.SetAccessor))
        {
            root = root.Parent;
        }

        if (root is null)
        {
            return false;
        }

        Symbol mergedSymbol = GetMergedSymbol(symbol) ?? symbol;
        bool assigned = false;
        bool Visit(Node current)
        {
            if (assigned)
            {
                return true;
            }

            switch (current.Kind)
            {
                case Kind.InterfaceDeclaration:
                case Kind.TypeAliasDeclaration:
                case Kind.JSTypeAliasDeclaration:
                case Kind.EnumDeclaration:
                    return false;
            }

            if (AstTools.IsTypeNodeKind(current.Kind))
            {
                return false;
            }

            if (current.Kind == Kind.Identifier &&
                GetAssignmentTargetKind(current) != AssignmentKind.None &&
                ReferenceEquals(
                    GetMergedSymbol(GetResolvedSymbol(current)),
                    mergedSymbol))
            {
                assigned = true;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        _ = Visit(root);
        return assigned;
    }

    /// <summary>
    /// Ports <c>getWidenedLiteralLikeTypeForContextualReturnTypeIfNeeded</c> for the
    /// synchronous path. Boolean primitive widening yields the two-constituent union,
    /// so the unique-symbol map is applied through the shared union mapper as upstream does.
    /// </summary>
    private Type GetWidenedLiteralLikeTypeForContextualReturnTypeIfNeededForReturnInference(
        Type type,
        Type? contextualReturnType)
    {
        if (!IsUnitType(type))
        {
            return type;
        }

        if (!IsLiteralOfContextualType(type, contextualReturnType))
        {
            type = GetWidenedLiteralType(type);
            type = (type.Flags() & TypeFlags.Union) != 0
                ? MapType(type, GetWidenedUniqueESSymbolType)
                    ?? throw new InvalidOperationException("Widened return union mapping resolved to null.")
                : GetWidenedUniqueESSymbolType(type);
        }

        return GetRegularTypeOfLiteralTypeForContext(type);
    }

    private static NotSupportedException UnsupportedReturnInferenceFeature(string feature) =>
        new($"Return-inference checker feature '{feature}' is outside Checker/ReturnInference.");
}
