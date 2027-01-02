// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkFunctionDeclaration, checkFunctionOrMethodDeclaration,
// checkSignatureDeclaration, checkParameter,
// checkAllCodePathsInNonVoidFunctionReturnOrThrow, checkReturnStatement,
// checkReturnExpression, and functionHasImplicitReturn),
// and ast/functionflags.go (GetFunctionFlags).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds an independent, Program-bound entry for the
// ordinary annotated-function slice over the real Signatures, Declarations,
// TypeNodes, Expressions, Relations, Flow, and Diagnostics implementations.
// It preserves signature and expression cache placement, parameter checking,
// conditional-return branch order, reachability, and TS2322/TS2355/TS2366/
// TS2534/TS7030 reporting while reusing the shared Checker/Grammar and
// Checker/Symbols.ReturnTypes implementations, plus Calls.GetEffectiveCheckNode.
// Generators, async functions,
// overloads, modifiers, generics, contextual signatures, inference, and other
// body statements fail explicitly instead of returning partial success.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<SourceFile> _functionSliceCheckedFiles =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Runs the independent ordinary-function entry and returns the diagnostics
    /// stored in the shared checker collection for the source file.
    /// </summary>
    internal Diagnostic[]? CheckFunctionDeclarationsAndGetDiagnostics(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        CheckFunctionDeclarations(sourceFile);
        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>
    /// Ports the top-level function-declaration portion of <c>checkSourceFile</c>.
    /// The file-level checked flag is local to this entry until SourceChecking
    /// dispatches into <see cref="CheckFunctionDeclaration"/>.
    /// </summary>
    internal void CheckFunctionDeclarations(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        CompilerOptions options = RequireFunctionCheckingOptions();
        if (!sourceFile.IsBound())
        {
            throw new InvalidOperationException(
                "CheckFunctionDeclarations requires a SourceFile bound through Checker.NewChecker(Program).");
        }

        if (_functionSliceCheckedFiles.Contains(sourceFile))
        {
            return;
        }

        if (options.NoUnusedLocals.IsTrue() || options.NoUnusedParameters.IsTrue())
        {
            throw UnsupportedFunctionFeature("checkUnusedIdentifiers");
        }

        if (HasParseDiagnostics(sourceFile))
        {
            throw UnsupportedFunctionFeature("source-file parse diagnostics");
        }

        if ((sourceFile.Flags & NodeFlags.Ambient) != 0)
        {
            throw UnsupportedFunctionFeature("checkGrammarTopLevelElementsForRequiredDeclareModifier");
        }

        if (AstTools.IsExternalOrCommonJSModule(sourceFile))
        {
            throw UnsupportedFunctionFeature(
                "checkExternalModuleExports for external or CommonJS modules");
        }

        try
        {
            Node[]? statements = sourceFile.Statements?.Nodes;
            if (statements is not null)
            {
                for (int index = 0; index < statements.Length; index++)
                {
                    Node statement = statements[index];
                    if (statement.Kind == Kind.EmptyStatement)
                    {
                        CheckFunctionSliceSourceElement(statement);
                        continue;
                    }

                    if (statement.Kind != Kind.FunctionDeclaration)
                    {
                        throw UnsupportedFunctionFeature(
                            "top-level " + statement.KindString() + " statements");
                    }

                    CheckFunctionSliceSourceElement(statement);
                }
            }

            ProduceDeferredDiagnostics();
            _reportedUnreachableNodes.Clear();
            _functionSliceCheckedFiles.Add(sourceFile);
        }
        catch
        {
            _reportedUnreachableNodes.Clear();
            throw;
        }
    }

    /// <summary>Ports the supported <c>checkSourceElement</c> state save and restore contract.</summary>
    private void CheckFunctionSliceSourceElement(Node? node)
    {
        if (node is null)
        {
            return;
        }

        Node? saveCurrentNode = CurrentNode;
        bool saveWithinUnreachableCode = _withinUnreachableCode;
        int saveResolutionCount = _typeResolutions?.Count ?? 0;
        int saveResolutionStart = _resolutionStart;
        CurrentNode = node;
        InstantiationCount = 0;
        try
        {
            CheckFunctionSliceSourceElementWorker(node);
        }
        catch
        {
            if (_typeResolutions is { } resolutions && resolutions.Count > saveResolutionCount)
            {
                resolutions.RemoveRange(saveResolutionCount, resolutions.Count - saveResolutionCount);
            }

            _resolutionStart = saveResolutionStart;
            throw;
        }
        finally
        {
            CurrentNode = saveCurrentNode;
            _withinUnreachableCode = saveWithinUnreachableCode;
        }
    }

    /// <summary>Dispatches the AST kinds supported by the ordinary-function slice.</summary>
    private void CheckFunctionSliceSourceElementWorker(Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            throw UnsupportedFunctionFeature("checkJSDocComments");
        }

        if ((node.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedFunctionFeature("JavaScript function checking");
        }

        CompilerOptions options = RequireFunctionCheckingOptions();
        if (!_withinUnreachableCode &&
            options.AllowUnreachableCode != Tristate.TSTrue &&
            CheckSourceElementUnreachable(node))
        {
            _withinUnreachableCode = true;
        }

        if (AstTools.IsTypeNodeKind(node.Kind))
        {
            CheckSourceElementForVariableTypeNode(node);
            return;
        }

        switch (node.Kind)
        {
            case Kind.FunctionDeclaration:
                CheckFunctionDeclaration(node);
                return;
            case Kind.Parameter:
                CheckParameter(node);
                return;
            case Kind.Block:
                CheckFunctionSliceBlock(node);
                return;
            case Kind.ReturnStatement:
                CheckReturnStatement(node);
                return;
            case Kind.EmptyStatement:
                _ = CheckGrammarStatementInAmbientContextForSlice(node);
                return;
            case Kind.ExpressionStatement:
                _ = CheckGrammarStatementInAmbientContextForSlice(node);
                _ = CheckExpression(
                    NodeCasts.AsExpressionStatement(node).Expression
                    ?? throw new InvalidOperationException("ExpressionStatement has no expression."));
                return;
            default:
                throw UnsupportedFunctionFeature(
                    "function body element " + node.KindString());
        }
    }

    /// <summary>Ports the supported <c>checkBlock</c> traversal for function bodies.</summary>
    private void CheckFunctionSliceBlock(Node node)
    {
        Block block = node as Block
            ?? throw new InvalidOperationException("Expected a Block node.");
        _ = CheckGrammarStatementInAmbientContextForSlice(block);
        Node[]? statements = block.Statements?.Nodes;
        if (statements is null)
        {
            return;
        }

        for (int index = 0; index < statements.Length; index++)
        {
            CheckFunctionSliceSourceElement(statements[index]);
        }
    }

    /// <summary>Ports <c>checkFunctionDeclaration</c> for supported ordinary declarations.</summary>
    internal void CheckFunctionDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.FunctionDeclaration)
        {
            throw new ArgumentException("Expected a FunctionDeclaration node.", nameof(node));
        }

        CheckFunctionOrMethodDeclaration(node);
        _ = CheckGrammarForGenerator(node);
        CheckFunctionDeclarationNameCollisions(node);
    }

    /// <summary>
    /// Ports <c>checkFunctionOrMethodDeclaration</c> for a single unmodified,
    /// non-ambient function declaration with a block body.
    /// </summary>
    private void CheckFunctionOrMethodDeclaration(Node node)
    {
        FunctionDeclaration declaration = node as FunctionDeclaration
            ?? throw new ArgumentException("Expected a FunctionDeclaration node.", nameof(node));

        CheckFunctionDecoratorsAndModifiers(declaration);
        FunctionFlags preFlags = GetFunctionFlags(declaration);
        if ((preFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionFeature("generator functions");
        }

        if ((preFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionFeature("async functions");
        }

        if ((preFlags & FunctionFlags.Invalid) != 0 || declaration.Body is null)
        {
            throw UnsupportedFunctionFeature("function declarations without implementation bodies");
        }

        CheckSignatureDeclaration(declaration);

        Node? name = declaration.Name;
        if (name is null || !AstTools.IsIdentifier(name))
        {
            throw UnsupportedFunctionFeature("non-identifier function names");
        }

        if (!HasBindableName(declaration))
        {
            throw UnsupportedFunctionFeature("late-bound function names");
        }

        Symbol symbol = GetSymbolOfDeclaration(declaration)
            ?? throw new InvalidOperationException("Bound function declaration has no symbol.");
        Symbol localSymbol = declaration.LocalSymbol ?? symbol;
        CheckFunctionOrConstructorSymbol(localSymbol);
        if (symbol.Parent() is not null)
        {
            throw UnsupportedFunctionFeature("exported function symbol checking");
        }

        Node body = declaration.Body
            ?? throw new InvalidOperationException("Supported function declaration has no body.");
        if (!AstTools.IsBlock(body))
        {
            throw UnsupportedFunctionFeature("non-block function bodies");
        }

        CheckFunctionSliceSourceElement(body);
        Type? annotationReturnType = GetReturnTypeFromAnnotation(declaration);
        CheckAllCodePathsInNonVoidFunctionReturnOrThrow(declaration, annotationReturnType);

        if (declaration.FullSignature is not null)
        {
            throw UnsupportedFunctionFeature("JSDoc full-signature checking");
        }

        if (declaration.Type is null)
        {
            throw UnsupportedFunctionFeature("function declarations without explicit return type annotations");
        }
    }

    /// <summary>Ports the supported non-diagnostic prefix of <c>checkSignatureDeclaration</c>.</summary>
    internal void CheckSignatureDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        FunctionDeclaration declaration = node as FunctionDeclaration
            ?? throw UnsupportedFunctionFeature(
                "signature checking for " + node.KindString());

        CheckFunctionDecoratorsAndModifiers(declaration);
        FunctionFlags functionFlags = GetFunctionFlags(declaration);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionFeature("generator functions");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionFeature("async functions");
        }

        if ((functionFlags & FunctionFlags.Invalid) != 0)
        {
            throw UnsupportedFunctionFeature("function declarations without implementation bodies");
        }

        if (declaration.TypeParameters is not null)
        {
            throw UnsupportedFunctionFeature("generic function declarations");
        }

        if (declaration.FullSignature is not null)
        {
            throw UnsupportedFunctionFeature("JSDoc full-signature checking");
        }

        Node[]? parameters = declaration.Parameters?.Nodes;
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                CheckFunctionSliceSourceElement(parameters[index]);
            }
        }

        Node? returnTypeNode = declaration.Type;
        if (returnTypeNode is null)
        {
            throw UnsupportedFunctionFeature("function declarations without explicit return type annotations");
        }

        CheckFunctionSliceSourceElement(returnTypeNode);
    }

    /// <summary>Ports <c>checkParameter</c> for unmodified, explicitly annotated identifier parameters.</summary>
    internal void CheckParameter(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ParameterDeclaration parameter = node as ParameterDeclaration
            ?? throw new ArgumentException("Expected a ParameterDeclaration node.", nameof(node));

        if (parameter.Modifiers?.Nodes is { Length: > 0 })
        {
            throw UnsupportedFunctionFeature("parameter modifiers");
        }

        if (parameter.DotDotDotToken is not null)
        {
            throw UnsupportedFunctionFeature("rest parameters");
        }

        if (parameter.QuestionToken is not null)
        {
            throw UnsupportedFunctionFeature("optional parameters");
        }

        if (parameter.Initializer is not null)
        {
            throw UnsupportedFunctionFeature("default parameter initializers");
        }

        Node name = parameter.Name
            ?? throw new InvalidOperationException("ParameterDeclaration has no name.");
        if (AstTools.IsBindingPattern(name))
        {
            throw UnsupportedFunctionFeature("binding-pattern parameters");
        }

        if (!AstTools.IsIdentifier(name))
        {
            throw UnsupportedFunctionFeature("non-identifier parameter names");
        }

        string parameterName = NodeAccessors.Text(name);
        if (parameterName is "this" or "new")
        {
            throw UnsupportedFunctionFeature("this and new parameters");
        }

        Node? typeNode = parameter.Type;
        if (typeNode is null)
        {
            throw UnsupportedFunctionFeature("parameters without explicit type annotations");
        }

        CheckFunctionSliceSourceElement(typeNode);

        Symbol symbol = GetSymbolOfDeclaration(parameter)
            ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedFunctionFeature("alias parameter symbols");
        }

        _ = ConvertAutoToAny(GetTypeOfSymbol(symbol));
        if (!ReferenceEquals(parameter, symbol.ValueDeclaration()))
        {
            throw UnsupportedFunctionFeature("secondary parameter declaration checking");
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length != 1)
        {
            throw UnsupportedFunctionFeature("merged parameter declarations");
        }

        if (symbol.ExportSymbol() is not null)
        {
            throw UnsupportedFunctionFeature("exported parameter symbol checking");
        }

        CheckFunctionIdentifierCollision(parameterName);
    }

    /// <summary>Ports <c>unwrapReturnType</c> for ordinary functions.</summary>
    internal Type UnwrapReturnType(Type returnType, FunctionFlags functionFlags)
    {
        ArgumentNullException.ThrowIfNull(returnType);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionFeature("generator return-type unwrapping");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionFeature("async return-type unwrapping");
        }

        return returnType;
    }

    /// <summary>Ports <c>checkReturnStatement</c> through existing expression and relation slices.</summary>
    internal void CheckReturnStatement(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ReturnStatement statement = node as ReturnStatement
            ?? throw new ArgumentException("Expected a ReturnStatement node.", nameof(node));

        Node? expression = statement.Expression;
        Type expressionType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        if (expression is not null)
        {
            expressionType = CheckExpressionCached(expression);
        }

        _ = CheckGrammarStatementInAmbientContextForSlice(statement);
        Node? container = GetContainingFunctionForReturn(statement);
        if (container is not null && AstTools.IsClassStaticBlockDeclaration(container))
        {
            _ = Error(statement, DiagnosticMessages.AReturnStatementCannotBeUsedInsideAClassStaticBlock);
            return;
        }

        if (container is null)
        {
            _ = Error(statement, DiagnosticMessages.AReturnStatementCanOnlyBeUsedWithinAFunctionBody);
            return;
        }

        if (container.Kind != Kind.FunctionDeclaration)
        {
            throw UnsupportedFunctionFeature("return statements in " + container.KindString());
        }

        Signature signature = GetSignatureFromDeclaration(container);
        Type returnType = GetReturnTypeOfSignature(signature);
        FunctionFlags functionFlags = GetFunctionFlags(container);
        if (StrictNullChecks || expression is not null || (returnType.Flags() & TypeFlags.Never) != 0)
        {
            if (GetReturnTypeFromAnnotation(container) is not null)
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
        else if (RequireFunctionCheckingOptions().NoImplicitReturns.IsTrue() &&
                 !IsUnwrappedReturnTypeUndefinedVoidOrAny(container, returnType))
        {
            _ = Error(statement, DiagnosticMessages.NotAllCodePathsReturnAValue);
        }
    }

    /// <summary>Ports <c>checkReturnExpression</c> for ordinary return expressions.</summary>
    internal void CheckReturnExpression(
        Node container,
        Type unwrappedReturnType,
        Node node,
        Node? expression,
        Type expressionType,
        bool inConditionalExpression)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(unwrappedReturnType);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(expressionType);

        if ((GetFunctionFlags(container) & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionFeature("async return expression awaited-type checking");
        }

        if (expression is not null)
        {
            Node unwrapped = AstTools.SkipParentheses(expression);
            if (AstTools.IsConditionalExpression(unwrapped))
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(unwrapped);
                Node whenTrue = conditional.WhenTrue
                    ?? throw new InvalidOperationException("ConditionalExpression has no true branch.");
                Node whenFalse = conditional.WhenFalse
                    ?? throw new InvalidOperationException("ConditionalExpression has no false branch.");
                CheckReturnExpression(
                    container,
                    unwrappedReturnType,
                    node,
                    whenTrue,
                    CheckExpression(whenTrue),
                    inConditionalExpression: true);
                CheckReturnExpression(
                    container,
                    unwrappedReturnType,
                    node,
                    whenFalse,
                    CheckExpression(whenFalse),
                    inConditionalExpression: true);
                return;
            }
        }

        bool inReturnStatement = node.Kind == Kind.ReturnStatement;
        Node? effectiveExpression = expression is null ? null : GetEffectiveCheckNode(expression);
        Node? errorNode = inReturnStatement && !inConditionalExpression
            ? node
            : effectiveExpression;
        _ = CheckTypeAssignableToAndOptionallyElaborate(
            expressionType,
            unwrappedReturnType,
            errorNode,
            effectiveExpression,
            headMessage: null,
            diagnosticOutput: null);
    }

    /// <summary>Ports <c>checkAllCodePathsInNonVoidFunctionReturnOrThrow</c> for block functions.</summary>
    internal void CheckAllCodePathsInNonVoidFunctionReturnOrThrow(Node fn, Type? returnType)
    {
        ArgumentNullException.ThrowIfNull(fn);
        FunctionFlags functionFlags = GetFunctionFlags(fn);
        Type? type = returnType is null ? null : UnwrapReturnType(returnType, functionFlags);
        if (type is not null &&
            (MaybeTypeOfKind(type, TypeFlags.Void) ||
             (type.Flags() & (TypeFlags.Any | TypeFlags.Undefined)) != 0))
        {
            return;
        }

        Node? body = NodeAccessors.Body(fn);
        if (AstTools.IsMethodSignatureDeclaration(fn) ||
            body is null ||
            !AstTools.IsBlock(body) ||
            !FunctionHasImplicitReturn(fn))
        {
            return;
        }

        bool hasExplicitReturn = (fn.Flags & NodeFlags.HasExplicitReturn) != 0;
        Node? errorNode = NodeAccessors.Type(fn);
        if (errorNode is null && NodeAccessors.FunctionLikeData(fn)?.FullSignature is { } fullSignature)
        {
            errorNode = fullSignature;
        }

        errorNode ??= fn;
        if (type is not null && (type.Flags() & TypeFlags.Never) != 0)
        {
            _ = Error(errorNode, DiagnosticMessages.AFunctionReturningNeverCannotHaveAReachableEndPoint);
        }
        else if (type is not null && !hasExplicitReturn)
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.AFunctionWhoseDeclaredTypeIsNeitherUndefinedVoidNorAnyMustReturnAValue);
        }
        else if (type is not null &&
                 StrictNullChecks &&
                 !IsTypeAssignableTo(RequireInitializedType(UndefinedType, nameof(UndefinedType)), type))
        {
            _ = Error(
                errorNode,
                DiagnosticMessages.FunctionLacksEndingReturnStatementAndReturnTypeDoesNotIncludeUndefined);
        }
        else if (RequireFunctionCheckingOptions().NoImplicitReturns.IsTrue())
        {
            if (type is null)
            {
                throw UnsupportedFunctionFeature("noImplicitReturns inferred return-type checking");
            }

            _ = Error(errorNode, DiagnosticMessages.NotAllCodePathsReturnAValue);
        }
    }

    /// <summary>Ports <c>functionHasImplicitReturn</c> over the binder's end-flow node.</summary>
    private bool FunctionHasImplicitReturn(Node fn)
    {
        FlowNode? endFlowNode = NodeAccessors.BodyData(fn)?.EndFlowNode;
        return endFlowNode is not null && IsReachableFlowNode(endFlowNode, null);
    }

    /// <summary>Ports <c>isUnwrappedReturnTypeUndefinedVoidOrAny</c>.</summary>
    private bool IsUnwrappedReturnTypeUndefinedVoidOrAny(Node function, Type returnType)
    {
        Type type = UnwrapReturnType(returnType, GetFunctionFlags(function));
        return MaybeTypeOfKind(type, TypeFlags.Void) ||
               (type.Flags() & (TypeFlags.Any | TypeFlags.Undefined)) != 0;
    }

    /// <summary>Ports upstream <c>GetFunctionFlags</c>.</summary>
    internal static FunctionFlags GetFunctionFlags(Node? node)
    {
        if (node is null)
        {
            return FunctionFlags.Invalid;
        }

        IBodyBase? data = NodeAccessors.BodyData(node);
        if (data is null)
        {
            return FunctionFlags.Invalid;
        }

        FunctionFlags flags = FunctionFlags.Normal;
        switch (node.Kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.MethodDeclaration:
                if (data.AsteriskToken is not null)
                {
                    flags |= FunctionFlags.Generator;
                }

                goto case Kind.ArrowFunction;
            case Kind.ArrowFunction:
                if (AstTools.HasSyntacticModifier(node, ModifierFlags.Async))
                {
                    flags |= FunctionFlags.Async;
                }

                break;
        }

        if (data.Body is null)
        {
            flags |= FunctionFlags.Invalid;
        }

        return flags;
    }

    /// <summary>Ports <c>getContainingFunctionOrClassStaticBlock</c>.</summary>
    private static Node? GetContainingFunctionForReturn(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstTools.IsClassStaticBlockDeclaration(current) ||
                AstTools.IsFunctionLikeDeclarationKind(current.Kind))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// Ports the no-error outcome of <c>checkFunctionOrConstructorSymbolWorker</c>
    /// for a single non-merged implementation.
    /// </summary>
    internal void CheckFunctionOrConstructorSymbol(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length != 1)
        {
            throw UnsupportedFunctionFeature("merged function declarations and overload checking");
        }

        Node declaration = declarations[0];
        if (declaration.Kind != Kind.FunctionDeclaration ||
            NodeAccessors.Body(declaration) is null ||
            (declaration.Flags & NodeFlags.Ambient) != 0 ||
            IsOptionalDeclaration(declaration))
        {
            throw UnsupportedFunctionFeature("ambient, optional, or overload function symbols");
        }
    }

    /// <summary>Rejects decorators and modifiers before signature checking.</summary>
    private static void CheckFunctionDecoratorsAndModifiers(FunctionDeclaration declaration)
    {
        Node[]? modifiers = declaration.Modifiers?.Nodes;
        if (modifiers is null || modifiers.Length == 0)
        {
            return;
        }

        for (int index = 0; index < modifiers.Length; index++)
        {
            if (modifiers[index].Kind == Kind.Decorator)
            {
                throw UnsupportedFunctionFeature("function decorators");
            }

            if (modifiers[index].Kind != Kind.AsyncKeyword)
            {
                throw UnsupportedFunctionFeature("function modifiers");
            }
        }
    }

    /// <summary>Ports collision checks only to their explicit unsupported boundary.</summary>
    private static void CheckFunctionDeclarationNameCollisions(Node node)
    {
        Node? name = NodeAccessors.Name(node);
        if (name is not null && AstTools.IsIdentifier(name))
        {
            CheckFunctionIdentifierCollision(NodeAccessors.Text(name));
        }
    }

    private static void CheckFunctionIdentifierCollision(string text)
    {
        if (text is "require" or "exports" or "Object" or "Promise" or
            "WeakMap" or "WeakSet" or "Reflect")
        {
            throw UnsupportedFunctionFeature(
                "code-generation collision check for '" + text + "'");
        }
    }

    private CompilerOptions RequireFunctionCheckingOptions()
    {
        if (Program is null || CompilerOptions is null)
        {
            throw new InvalidOperationException(
                "Function checking requires a Checker created by Checker.NewChecker(Program).");
        }

        return CompilerOptions;
    }

    private static NotSupportedException UnsupportedFunctionFeature(string feature) =>
        new(feature + " is outside the Checker/Functions slice.");
}
