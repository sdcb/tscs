// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkObjectLiteralMethod, checkFunctionExpressionOrObjectLiteralMethod,
// contextuallyCheckFunctionExpressionOrObjectLiteralMethod,
// checkFunctionExpressionOrObjectLiteralMethodDeferred, checkAccessorDeclaration,
// getTypeOfAccessors, getAnnotatedAccessorType, getAnnotatedAccessorTypeNode,
// instantiateTypeWithSingleGenericCallSignature, checkReturnStatement, and
// checkSourceElement for object-literal member bodies).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports object-literal method and accessor checking
// over the shared FunctionExpressions, Signatures, Grammar, Flow, and Relations
// slices. Methods and accessors are deferred through the shared diagnostics
// callback queue because the owning SourceChecking dispatch is outside this
// slice. Accessor read types are cached on the real accessor symbol and resolved
// inside this slice until Checker/Symbols owns the native getTypeOfAccessors
// dispatch. Method and accessor bodies support return-aware
// block and if traversal; other return-bearing control-flow bodies remain an
// explicit boundary.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<Node> _scheduledObjectLiteralMemberChecks =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Ports the object-literal-method wrapper around <c>checkFunctionExpressionOrObjectLiteralMethod</c>.</summary>
    private Type CheckObjectLiteralMethodWorker(Node node, CheckMode checkMode)
    {
        ScheduleObjectLiteralMemberCheck(node);
        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is { } fullSignature)
        {
            _ = CheckSourceElement(fullSignature);
        }

        if ((checkMode & CheckMode.SkipContextSensitive) != 0 &&
            IsContextSensitiveObjectLiteralMethod(node))
        {
            if (NodeAccessors.Type(node) is null &&
                !HasContextSensitiveParameters(node) &&
                GetContextualSignature(node) is { } contextualSignature &&
                CouldContainTypeVariables(GetFunctionExpressionReturnTypeOfSignature(contextualSignature)))
            {
                if (_contextFreeTypes.TryGetValue(node, out Type? cached))
                {
                    return cached;
                }

                Type returnType = GetObjectLiteralMemberReturnTypeFromBody(node, checkMode);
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
                    GetSymbolOfDeclaration(node)
                    ?? throw new InvalidOperationException("Object-literal method has no bound symbol."));
                SetStructuredTypeMembers(returnOnlyType, null, [returnOnlySignature], null, null);
                returnOnlyType.ObjectFlagsValue |= ObjectFlags.NonInferrableType;
                _contextFreeTypes[node] = returnOnlyType;
                return returnOnlyType;
            }

            return AnyFunctionType ?? throw new NotSupportedException(
                "AnyFunctionType initialization is outside Checker/ObjectLiterals.");
        }

        _ = CheckGrammarFunctionLikeDeclaration(node);
        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is { } checkedFullSignature)
        {
            if (GetContextualCallSignature(GetTypeFromTypeNode(checkedFullSignature), node) is null)
            {
                _ = Error(
                    checkedFullSignature,
                    DiagnosticMessages.AJSDocTypeTagOnAFunctionMustHaveASignatureWithTheCorrectNumberOfArguments);
            }
        }

        ContextuallyCheckObjectLiteralMethod(node, checkMode);
        // Program-backed call resolution cannot reach the Symbols body-inference stub,
        // so resolve an unannotated method's return type before later expressions query it.
        if (Program is not null &&
            GetObjectLiteralMemberReturnTypeAnnotation(node) is null)
        {
            Signature signature = GetSignatureFromDeclaration(node);
            if (signature.ResolvedReturnType is null)
            {
                signature.ResolvedReturnType = GetObjectLiteralMemberReturnTypeFromBody(node, CheckMode.Normal);
            }
        }

        return GetTypeOfSymbol(
            GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Object-literal method has no bound symbol."));
    }

    /// <summary>Ports <c>contextuallyCheckFunctionExpressionOrObjectLiteralMethod</c> for object methods.</summary>
    private void ContextuallyCheckObjectLiteralMethod(Node node, CheckMode checkMode)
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
        Symbol declarationSymbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Object-literal method has no bound symbol.");
        Signature[]? callSignatures = GetSignaturesOfType(
            GetTypeOfSymbol(declarationSymbol),
            SignatureKind.Call);
        Signature? signature = callSignatures is { Length: > 0 } ? callSignatures[0] : null;
        if (signature is null)
        {
            return;
        }

        bool contextSensitive = IsContextSensitiveObjectLiteralMethod(node);
        if (contextSensitive)
        {
            if (contextualSignature is not null)
            {
                if ((checkMode & CheckMode.Inferential) != 0)
                {
                    throw new NotSupportedException(
                        "Inferential contextual parameter inference for object-literal methods is outside Checker/ObjectLiterals.");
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
            throw new NotSupportedException(
                "Inferential annotated-parameter inference for object-literal methods is outside Checker/ObjectLiterals.");
        }

        if (contextualSignature is not null &&
            GetObjectLiteralMemberReturnTypeAnnotation(node) is null &&
            signature.ResolvedReturnType is null)
        {
            Type returnType = GetObjectLiteralMemberReturnTypeFromBody(
                node,
                checkMode & ~CheckMode.SkipContextSensitive);
            if (signature.ResolvedReturnType is null)
            {
                signature.ResolvedReturnType = returnType;
            }
        }

        CheckObjectLiteralMemberSignatureCore(node, contextSensitive);
    }

    /// <summary>Checks method or accessor signature facts without entering the declaration-only parameters guard.</summary>
    private void CheckObjectLiteralMemberSignatureCore(Node node, bool contextSensitive)
    {
        CheckFunctionExpressionTypeParameters(NodeAccessors.TypeParameters(node));
        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                Node parameter = parameters[index];
                Node? name = NodeAccessors.Name(parameter);
                if (name is not null && AstTools.IsBindingPattern(name))
                {
                    throw new NotSupportedException(
                        "Binding-pattern parameter types on object-literal members are outside Checker/ObjectLiterals.");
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
                else if (!contextSensitive &&
                         GetSymbolOfDeclaration(parameter) is { } untypedSymbol &&
                         ValueSymbolLinks.Get(untypedSymbol).ResolvedType is null)
                {
                    AssignParameterType(untypedSymbol, null);
                }
            }
        }

        if (NodeAccessors.Type(node) is { } returnType)
        {
            _ = GetTypeFromTypeNode(returnType);
        }

        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>Ports the supported normal-mode prefix of <c>instantiateTypeWithSingleGenericCallSignature</c>.</summary>
    private static Type InstantiateTypeWithSingleGenericCallSignatureForObjectLiteral(
        Type type,
        CheckMode checkMode)
    {
        if ((checkMode & (CheckMode.Inferential | CheckMode.SkipGenericFunctions)) == 0)
        {
            return type;
        }

        throw new NotSupportedException(
            "Generic single-call-signature instantiation during inferential object-literal method checking is outside Checker/ObjectLiterals.");
    }

    /// <summary>Ports <c>checkFunctionExpressionOrObjectLiteralMethodDeferred</c> for object methods.</summary>
    private void CheckObjectLiteralMethodDeferred(Node node)
    {
        FunctionFlags functionFlags = GetFunctionFlags(node);
        Type? returnType = GetObjectLiteralMemberReturnTypeAnnotation(node);
        CheckAllCodePathsInNonVoidFunctionReturnOrThrow(node, returnType);
        Node? body = NodeAccessors.Body(node);
        if (body is null)
        {
            return;
        }

        if (GetObjectLiteralMemberReturnTypeAnnotation(node) is null)
        {
            Signature signature = GetSignatureFromDeclaration(node);
            Type returnTypeFromBody = GetObjectLiteralMemberReturnTypeFromBody(node, CheckMode.Normal);
            if (signature.ResolvedReturnType is null)
            {
                signature.ResolvedReturnType = returnTypeFromBody;
            }
        }

        if (AstTools.IsBlock(body))
        {
            CheckObjectLiteralMemberBody(node, body);
            return;
        }

        Type expressionType = CheckExpressionEx(body, CheckMode.Normal);
        if (returnType is not null)
        {
            Type unwrappedReturnType = UnwrapReturnType(returnType, functionFlags);
            CheckReturnExpression(
                node,
                unwrappedReturnType,
                body,
                body,
                expressionType,
                inConditionalExpression: false);
        }
    }

    /// <summary>Ports <c>checkAccessorDeclaration</c> for object-literal get and set accessors.</summary>
    private void CheckObjectLiteralAccessor(Node node)
    {
        if (!CheckGrammarFunctionLikeDeclaration(node) && !CheckGrammarAccessor(node) &&
            NodeAccessors.Name(node) is { } grammarName)
        {
            _ = CheckGrammarComputedPropertyName(grammarName);
        }

        if (NodeAccessors.Decorators(node) is { Length: > 0 })
        {
            throw new NotSupportedException(
                "Decorators on object-literal accessors are outside Checker/ObjectLiterals.");
        }

        CheckObjectLiteralMemberSignatureCore(node, contextSensitive: false);

        Node? name = NodeAccessors.Name(node);
        Node? body = NodeAccessors.Body(node);
        if (AstTools.IsGetAccessorDeclaration(node) &&
            (node.Flags & NodeFlags.Ambient) == 0 &&
            body is not null &&
            BinderTools.NodeIsPresent(body) &&
            (node.Flags & NodeFlags.HasImplicitReturn) != 0 &&
            (node.Flags & NodeFlags.HasExplicitReturn) == 0)
        {
            _ = Error(name, DiagnosticMessages.AGetAccessorMustReturnAValue);
        }

        if (name is { Kind: Kind.ComputedPropertyName } computedName)
        {
            _ = CheckComputedPropertyName(computedName);
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Object-literal accessor has no bound symbol.");
        if (HasBindableName(node))
        {
            Node? getter = AstTools.GetDeclarationOfKind(symbol, Kind.GetAccessor);
            Node? setter = AstTools.GetDeclarationOfKind(symbol, Kind.SetAccessor);
            if (getter is not null && setter is not null &&
                (NodeLinks.Get(getter).Flags & NodeCheckFlags.TypeChecked) == 0)
            {
                NodeLinks.Get(getter).Flags |= NodeCheckFlags.TypeChecked;
                ModifierFlags getterFlags = AstTools.GetCombinedModifierFlags(getter);
                ModifierFlags setterFlags = AstTools.GetCombinedModifierFlags(setter);
                if ((getterFlags & ModifierFlags.Abstract) != (setterFlags & ModifierFlags.Abstract))
                {
                    _ = Error(
                        NodeAccessors.Name(getter),
                        DiagnosticMessages.AccessorsMustBothBeAbstractOrNonAbstract);
                    _ = Error(
                        NodeAccessors.Name(setter),
                        DiagnosticMessages.AccessorsMustBothBeAbstractOrNonAbstract);
                }

                if (((getterFlags & ModifierFlags.Protected) != 0 &&
                     (setterFlags & (ModifierFlags.Protected | ModifierFlags.Private)) == 0) ||
                    ((getterFlags & ModifierFlags.Private) != 0 &&
                     (setterFlags & ModifierFlags.Private) == 0))
                {
                    _ = Error(
                        NodeAccessors.Name(getter),
                        DiagnosticMessages.AGetAccessorMustBeAtLeastAsAccessibleAsTheSetter);
                    _ = Error(
                        NodeAccessors.Name(setter),
                        DiagnosticMessages.AGetAccessorMustBeAtLeastAsAccessibleAsTheSetter);
                }
            }
        }

        Type returnType = GetTypeOfAccessorsForObjectLiteral(symbol);
        if (node.Kind == Kind.GetAccessor)
        {
            CheckAllCodePathsInNonVoidFunctionReturnOrThrow(node, returnType);
        }

        if (body is not null)
        {
            CheckObjectLiteralMemberBody(node, body);
        }
    }

    /// <summary>Ports <c>getTypeOfAccessors</c> for object-literal accessor symbols.</summary>
    private Type GetTypeOfAccessorsForObjectLiteral(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        Type type;
        try
        {
            Node? getter = AstTools.GetDeclarationOfKind(symbol, Kind.GetAccessor);
            Node? setter = AstTools.GetDeclarationOfKind(symbol, Kind.SetAccessor);
            Type? accessorType = GetAnnotatedAccessorTypeForObjectLiteral(getter);
            accessorType ??= GetAnnotatedAccessorTypeForObjectLiteral(setter);
            if (accessorType is null && getter is not null)
            {
                if (NodeAccessors.Body(getter) is not null)
                {
                    accessorType = GetObjectLiteralMemberReturnTypeFromBody(getter, CheckMode.Normal);
                }
            }

            if (accessorType is null)
            {
                if (setter is not null && !IsPrivateWithinAmbientForObjectLiteral(setter))
                {
                    ErrorOrSuggestion(
                        NoImplicitAny,
                        setter,
                        DiagnosticMessages.Property0ImplicitlyHasTypeAnyBecauseItsSetAccessorLacksAParameterTypeAnnotation,
                        SymbolToString(symbol));
                }
                else if (getter is not null && !IsPrivateWithinAmbientForObjectLiteral(getter))
                {
                    ErrorOrSuggestion(
                        NoImplicitAny,
                        getter,
                        DiagnosticMessages.Property0ImplicitlyHasTypeAnyBecauseItsGetAccessorLacksAReturnTypeAnnotation,
                        SymbolToString(symbol));
                }

                accessorType = RequireInitializedType(AnyType, nameof(AnyType));
            }

            if (!PopTypeResolution())
            {
                if (GetAnnotatedAccessorTypeNodeForObjectLiteral(getter) is not null)
                {
                    _ = Error(
                        getter,
                        DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnTypeAnnotation,
                        SymbolToString(symbol));
                }
                else if (GetAnnotatedAccessorTypeNodeForObjectLiteral(setter) is not null)
                {
                    _ = Error(
                        setter,
                        DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnTypeAnnotation,
                        SymbolToString(symbol));
                }
                else if (getter is not null && NoImplicitAny)
                {
                    _ = Error(
                        getter,
                        DiagnosticMessages.X0ImplicitlyHasReturnTypeAnyBecauseItDoesNotHaveAReturnTypeAnnotationAndIsReferencedDirectlyOrIndirectlyInOneOfItsReturnExpressions,
                        SymbolToString(symbol));
                }

                type = RequireInitializedType(AnyType, nameof(AnyType));
            }
            else
            {
                type = accessorType;
            }
        }
        catch
        {
            PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
            throw;
        }

        links.ResolvedType ??= type;
        return links.ResolvedType;
    }

    private Type? GetAnnotatedAccessorTypeForObjectLiteral(Node? accessor)
    {
        Node? typeNode = GetAnnotatedAccessorTypeNodeForObjectLiteral(accessor);
        return typeNode is null ? null : GetTypeFromTypeNode(typeNode);
    }

    private static Node? GetAnnotatedAccessorTypeNodeForObjectLiteral(Node? accessor)
    {
        if (accessor is null)
        {
            return null;
        }

        if (AstTools.IsGetAccessorDeclaration(accessor))
        {
            return NodeAccessors.Type(accessor);
        }

        if (AstTools.IsSetAccessorDeclaration(accessor))
        {
            Node? parameter = GetSetAccessorValueParameter(accessor);
            return parameter is null ? null : NodeAccessors.Type(parameter);
        }

        return null;
    }

    private static bool IsPrivateWithinAmbientForObjectLiteral(Node node)
    {
        bool isPrivate = AstTools.HasSyntacticModifier(node, ModifierFlags.Private) ||
            NodeAccessors.Name(node) is { Kind: Kind.PrivateIdentifier };
        return isPrivate && (node.Flags & NodeFlags.Ambient) != 0;
    }

    /// <summary>Resolves object-literal property and accessor types through the owning slice.</summary>
    internal Type GetTypeOfSymbolForObjectLiteral(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.Accessor) != 0)
        {
            return GetTypeOfAccessorsForObjectLiteral(symbol);
        }

        return GetTypeOfSymbol(symbol);
    }

    /// <summary>Ports the deferred method/accessor return and body traversal reachable without SourceChecking edits.</summary>
    private void CheckObjectLiteralMemberBody(Node container, Node body)
    {
        if (AstTools.IsBlock(body))
        {
            CheckObjectLiteralBodyStatement(container, body);
            return;
        }

        Type expressionType = CheckExpressionEx(body, CheckMode.Normal);
        Type? returnType = GetObjectLiteralMemberReturnTypeAnnotation(container);
        if (returnType is not null)
        {
            CheckReturnExpression(
                container,
                UnwrapReturnType(returnType, GetFunctionFlags(container)),
                body,
                body,
                expressionType,
                inConditionalExpression: false);
        }
    }

    private void CheckObjectLiteralBodyStatement(Node container, Node node)
    {
        switch (node.Kind)
        {
            case Kind.Block:
            {
                if (Program is not null && !ContainsObjectLiteralMemberReturn(node))
                {
                    _ = CheckSourceElement(node);
                    return;
                }

                _ = CheckGrammarStatementInAmbientContextForSlice(node);
                Block block = NodeCasts.AsBlock(node);
                Node[] statements = block.Statements?.Nodes ?? [];
                for (int index = 0; index < statements.Length; index++)
                {
                    CheckObjectLiteralBodyStatement(container, statements[index]);
                }

                return;
            }

            case Kind.ReturnStatement:
                CheckObjectLiteralReturnStatement(container, node);
                return;

            case Kind.IfStatement:
            {
                if (Program is not null && !ContainsObjectLiteralMemberReturn(node))
                {
                    _ = CheckSourceElement(node);
                    return;
                }

                IfStatement statement = NodeCasts.AsIfStatement(node);
                _ = CheckGrammarStatementInAmbientContextForSlice(statement);
                Node condition = statement.Expression
                    ?? throw new InvalidOperationException("IfStatement has no condition expression.");
                Type conditionType = CheckTruthinessExpression(condition, CheckMode.Normal);
                CheckTestingKnownTruthyCallableOrAwaitableOrEnumMemberTypeForSlice(
                    condition,
                    conditionType,
                    statement.ThenStatement);
                Node thenStatement = statement.ThenStatement
                    ?? throw new InvalidOperationException("IfStatement has no then statement.");
                CheckObjectLiteralBodyStatement(container, thenStatement);
                if (AstTools.IsEmptyStatement(thenStatement))
                {
                    _ = Error(
                        thenStatement,
                        DiagnosticMessages.TheBodyOfAnIfStatementCannotBeTheEmptyStatement);
                }

                if (statement.ElseStatement is not null)
                {
                    CheckObjectLiteralBodyStatement(container, statement.ElseStatement);
                }

                return;
            }

            default:
            {
                if (ContainsObjectLiteralMemberReturn(node))
                {
                    throw new NotSupportedException(
                        "Return statements nested in control-flow statements inside object-literal members require the SourceChecking deferred-node slice.");
                }

                _ = CheckSourceElement(node);
                return;
            }
        }
    }

    private static bool ContainsObjectLiteralMemberReturn(Node node)
    {
        bool hasReturn = false;
        _ = ForEachReturnStatementForFunctionExpressions(node, _ =>
        {
            hasReturn = true;
            return true;
        });
        return hasReturn;
    }

    /// <summary>Ports the object-method/accessor branch of <c>checkReturnStatement</c>.</summary>
    private void CheckObjectLiteralReturnStatement(Node container, Node node)
    {
        ReturnStatement statement = node as ReturnStatement
            ?? throw new ArgumentException("Expected a ReturnStatement node.", nameof(node));
        Node? expression = statement.Expression;
        Type expressionType = expression is null
            ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
            : CheckExpressionCached(expression);
        _ = CheckGrammarStatementInAmbientContextForSlice(statement);

        Signature signature = GetSignatureFromDeclaration(container);
        Type returnType;
        if (container.Kind == Kind.SetAccessor)
        {
            returnType = RequireInitializedType(VoidType, nameof(VoidType));
        }
        else if (GetObjectLiteralMemberReturnTypeAnnotation(container) is null)
        {
            returnType = GetObjectLiteralMemberReturnTypeFromBody(container, CheckMode.Normal);
        }
        else
        {
            returnType = GetReturnTypeOfSignature(signature);
        }

        FunctionFlags functionFlags = GetFunctionFlags(container);
        if (StrictNullChecks || expression is not null || (returnType.Flags() & TypeFlags.Never) != 0)
        {
            if (GetObjectLiteralMemberReturnTypeAnnotation(container) is not null)
            {
                Type unwrappedReturnType = UnwrapReturnType(returnType, functionFlags);
                CheckReturnExpression(
                    container,
                    unwrappedReturnType,
                    statement,
                    expression,
                    expressionType,
                    inConditionalExpression: false);
            }
        }
        else if (RequireSourceCheckingOptions().NoImplicitReturns.IsTrue() &&
                 !IsUnwrappedReturnTypeUndefinedVoidOrAny(container, returnType))
        {
            _ = Error(statement, DiagnosticMessages.NotAllCodePathsReturnAValue);
        }
    }

    /// <summary>Returns a method/accessor return annotation without entering the Symbols accessor stub.</summary>
    private Type? GetObjectLiteralMemberReturnTypeAnnotation(Node node)
    {
        if (node.Kind is Kind.GetAccessor or Kind.SetAccessor)
        {
            Node? accessorType = NodeAccessors.Type(node);
            return accessorType is null ? null : GetTypeFromTypeNode(accessorType);
        }

        return GetReturnTypeFromAnnotation(node);
    }

    /// <summary>
    /// Ports <c>getReturnTypeFromBody</c> for object-literal methods and accessors while
    /// replacing the owning function-only contextual-signature dispatch with
    /// <c>getContextualSignature</c>.
    /// </summary>
    private Type GetObjectLiteralMemberReturnTypeFromBody(Node fn, CheckMode checkMode)
    {
        Node body = NodeAccessors.Body(fn)
            ?? throw new InvalidOperationException("Object-literal member has no body.");
        FunctionFlags functionFlags = GetFunctionFlags(fn);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw new NotSupportedException(
                "Generator return type inference on object-literal members is outside Checker/ObjectLiterals.");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw new NotSupportedException(
                "Async return type inference on object-literal members is outside Checker/ObjectLiterals.");
        }

        Type? returnType;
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
                Type? contextualReturnType = GetObjectLiteralMemberContextualReturnType(fn);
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
                Signature? contextualSignature = GetContextualSignature(fn);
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

            returnType = GetWidenedTypeForObjectLiteral(returnType, null);
        }

        return returnType ?? RequireInitializedType(VoidType, nameof(VoidType));
    }

    private Type? GetObjectLiteralMemberContextualReturnType(Node fn)
    {
        Type? annotation = GetObjectLiteralMemberReturnTypeAnnotation(fn);
        if (annotation is not null)
        {
            return annotation;
        }

        Signature? signature = GetContextualSignature(fn);
        if (signature is not null && !IsResolvingReturnTypeOfSignature(signature))
        {
            FunctionFlags functionFlags = GetFunctionFlags(fn);
            if ((functionFlags & FunctionFlags.Generator) != 0)
            {
                throw new NotSupportedException(
                    "Generator contextual return types on object-literal members are outside Checker/ObjectLiterals.");
            }

            if ((functionFlags & FunctionFlags.Async) != 0)
            {
                throw new NotSupportedException(
                    "Async contextual return types on object-literal members are outside Checker/ObjectLiterals.");
            }

            return GetFunctionExpressionReturnTypeOfSignature(signature);
        }

        return null;
    }

    private void ScheduleObjectLiteralMemberCheck(Node node)
    {
        SourceFile? enclosingFile = AstTools.GetSourceFileOfNode(node);
        if (enclosingFile is null)
        {
            return;
        }

        SourceFileLinks links = GetSourceFileLinks(enclosingFile);
        if (links.TypeChecked || !_scheduledObjectLiteralMemberChecks.Add(node))
        {
            return;
        }

        AddDeferredDiagnostic(() => CheckDeferredObjectLiteralMember(node));
    }

    private void CheckDeferredObjectLiteralMember(Node node)
    {
        _ = _scheduledObjectLiteralMemberChecks.Remove(node);
        Node? saveCurrentNode = CurrentNode;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            if (node.Kind == Kind.MethodDeclaration)
            {
                CheckObjectLiteralMethodDeferred(node);
            }
            else
            {
                CheckObjectLiteralAccessor(node);
            }
        }
        finally
        {
            CurrentNode = saveCurrentNode;
        }
    }

    internal bool IsContextSensitiveObjectLiteralMember(Node node)
    {
        if (node.Kind == Kind.MethodDeclaration)
        {
            return IsContextSensitiveObjectLiteralMethod(node);
        }

        if (node.Kind == Kind.PropertyAssignment &&
            NodeAccessors.Initializer(node) is { } initializer)
        {
            return IsContextSensitiveExpressionForFunctionExpressions(initializer);
        }

        return false;
    }

    private bool IsContextSensitiveObjectLiteralMethod(Node node) =>
        IsContextSensitiveFunctionLikeDeclarationForFunctionExpressions(node);
}
