// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkFunctionDeclaration, checkFunctionOrMethodDeclaration,
// checkSignatureDeclaration, checkParameter,
// checkFunctionOrConstructorSymbol, isImplementationCompatibleWithOverload,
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
// Explicit export, default, and declare function modifiers, function overload
// signatures, and explicitly annotated optional/default parameters follow the
// Go declaration and overload checks. Generators, async functions, generics,
// rest/destructured parameters, contextual signatures, inference, and other
// body statements fail explicitly instead of returning partial success.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<SourceFile> _functionSliceCheckedFiles =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<Symbol> _functionSymbolChecked =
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

        if ((sourceFile.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedFunctionFeature("JavaScript function checking");
        }

        bool isExternalModule = AstTools.IsExternalOrCommonJSModule(sourceFile);
        Action<TypeAssignabilityFailure>? previousSink = TypeAssignabilityFailureSink;
        TypeAssignabilityFailureSink = failure =>
        {
            ReportTypeAssignabilityFailureToDiagnostics(failure);
            previousSink?.Invoke(failure);
        };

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
                        _ = CheckSourceElement(statement);
                        continue;
                    }

                    if (statement.Kind != Kind.FunctionDeclaration)
                    {
                        throw UnsupportedFunctionFeature(
                            "top-level " + statement.KindString() + " statements");
                    }

                    _ = CheckSourceElement(statement);
                }
            }

            if (isExternalModule)
            {
                CheckExternalModuleExports(sourceFile);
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
        finally
        {
            TypeAssignabilityFailureSink = previousSink;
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

        if ((node.Flags & NodeFlags.JavaScriptFile) != 0)
        {
            throw UnsupportedFunctionFeature("JavaScript function checking");
        }

        CheckFunctionOrMethodDeclaration(node);
        _ = CheckGrammarForGenerator(node);
        CheckCollisionsForDeclarationName(node, NodeAccessors.Name(node));
    }

    /// <summary>
    /// Ports <c>checkFunctionOrMethodDeclaration</c> for supported exported,
    /// default, ambient, and ordinary function declarations, including overload
    /// signatures and block implementations.
    /// </summary>
    private void CheckFunctionOrMethodDeclaration(Node node)
    {
        FunctionDeclaration declaration = node as FunctionDeclaration
            ?? throw new ArgumentException("Expected a FunctionDeclaration node.", nameof(node));

        CheckSignatureDeclaration(declaration);

        Node? name = declaration.Name;
        if (name is null)
        {
            if (!AstTools.HasSyntacticModifier(declaration, ModifierFlags.Export) ||
                !AstTools.HasSyntacticModifier(declaration, ModifierFlags.Default))
            {
                throw UnsupportedFunctionFeature("anonymous function declarations without export default");
            }
        }
        else if (!AstTools.IsIdentifier(name))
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
        if ((declaration.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            CheckFunctionOrConstructorSymbol(localSymbol);
        }

        if (symbol.Parent() is not null)
        {
            CheckFunctionOrConstructorSymbol(symbol);
        }

        Node? body = declaration.Body;
        if (body is not null)
        {
            if ((declaration.Flags & NodeFlags.Ambient) != 0)
            {
                throw UnsupportedFunctionFeature("ambient function bodies");
            }

            if (!AstTools.IsBlock(body))
            {
                throw UnsupportedFunctionFeature("non-block function bodies");
            }

            _ = CheckSourceElement(body);
        }

        Type? annotationReturnType = GetReturnTypeFromAnnotation(declaration);
        if (annotationReturnType is null && body is not null)
        {
            EnsureFunctionReturnTypeFromBody(declaration);
        }

        CheckAllCodePathsInNonVoidFunctionReturnOrThrow(declaration, annotationReturnType);

        if (declaration.FullSignature is not null)
        {
            throw UnsupportedFunctionFeature("JSDoc full-signature checking");
        }

        if (declaration.Type is null && body is null)
        {
            throw UnsupportedFunctionFeature("ambient or overload signatures without explicit return type annotations");
        }
    }

    /// <summary>
    /// Ports <c>checkSignatureDeclaration</c> by delegating fully annotated ordinary
    /// signatures to Checker/SignatureChecking and sharing its type-parameter,
    /// parameter, and type-node routines for JSDoc and untyped-parameter branches.
    /// </summary>
    internal void CheckSignatureDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        FunctionDeclaration declaration = node as FunctionDeclaration
            ?? throw UnsupportedFunctionFeature(
                "signature checking for " + node.KindString());

        FunctionFlags functionFlags = GetFunctionFlags(declaration);
        if ((functionFlags & FunctionFlags.Generator) != 0)
        {
            throw UnsupportedFunctionFeature("generator functions");
        }

        if ((functionFlags & FunctionFlags.Async) != 0)
        {
            throw UnsupportedFunctionFeature("async functions");
        }

        if (declaration.FullSignature is not null)
        {
            throw UnsupportedFunctionFeature("JSDoc full-signature checking");
        }

        if ((declaration.Flags & NodeFlags.HasJSDoc) == 0 &&
            !HasUntypedParameters(declaration))
        {
            CheckSignatureDeclarationForSignatureChecking(declaration);
            RemoveFunctionTypeParameterDeferredNodes(declaration);
            return;
        }

        CheckFunctionSignatureDeclarationExtended(declaration);
    }

    private static bool HasUntypedParameters(FunctionDeclaration declaration)
    {
        Node[]? parameters = declaration.Parameters?.Nodes;
        if (parameters is null)
        {
            return false;
        }

        for (int index = 0; index < parameters.Length; index++)
        {
            if (NodeAccessors.Type(parameters[index]) is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Runs the shared SignatureChecking phases for signatures that include JSDoc
    /// or an untyped parameter, which the signature verifier rejects explicitly.
    /// </summary>
    private void CheckFunctionSignatureDeclarationExtended(FunctionDeclaration declaration)
    {
        _ = CheckGrammarFunctionLikeDeclaration(declaration);
        CheckTypeParameters(NodeAccessors.TypeParameters(declaration));
        RemoveFunctionTypeParameterDeferredNodes(declaration);

        Node[]? parameters = declaration.Parameters?.Nodes;
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                Node parameter = parameters[index];
                CheckSourceElementJSDoc(parameter);
                if (NodeAccessors.Type(parameter) is not null)
                {
                    CheckSignatureParameterForSignatureChecking(parameter);
                }
                else
                {
                    CheckUntypedFunctionParameter(NodeCasts.AsParameterDeclaration(parameter));
                }
            }
        }

        Node? returnTypeNode = declaration.Type;
        if (returnTypeNode is not null)
        {
            CheckSourceElementJSDoc(returnTypeNode);
            CheckSignatureTypeNode(returnTypeNode);
        }

        RegisterForUnusedIdentifiersCheck(declaration);
    }

    /// <summary>
    /// Removes function type parameters from the deferred set because upstream
    /// <c>checkTypeParameterDeferred</c> performs no work for function declarations.
    /// </summary>
    private void RemoveFunctionTypeParameterDeferredNodes(Node declaration)
    {
        Node[]? typeParameters = NodeAccessors.TypeParameters(declaration);
        SourceFile? sourceFile = AstTools.GetSourceFileOfNode(declaration);
        if (typeParameters is null || sourceFile is null)
        {
            return;
        }

        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        OrderedSet<Node>? deferredNodes = links.DeferredNodes;
        if (deferredNodes is null)
        {
            return;
        }

        for (int index = 0; index < typeParameters.Length; index++)
        {
            deferredNodes.Delete(typeParameters[index]);
        }
    }

    /// <summary>
    /// Ports the unannotated identifier-parameter branches of
    /// <c>checkVariableLikeDeclaration</c>, <c>getTypeForVariableLikeDeclaration</c>,
    /// <c>widenTypeForVariableLikeDeclaration</c>, and <c>reportImplicitAny</c>.
    /// </summary>
    private void CheckUntypedFunctionParameter(ParameterDeclaration parameter)
    {
        _ = CheckGrammarModifiers(parameter);
        if (parameter.Modifiers?.Nodes is { Length: > 0 })
        {
            throw UnsupportedFunctionFeature("untyped parameter modifiers");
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

        Node? initializer = parameter.Initializer;
        if (initializer is not null &&
            parameter.Parent is { } containingFunction &&
            NodeAccessors.Body(containingFunction) is null)
        {
            _ = Error(
                parameter,
                DiagnosticMessages.AParameterInitializerIsOnlyAllowedInAFunctionOrConstructorImplementation);
            return;
        }

        Symbol symbol = GetSymbolOfDeclaration(parameter)
            ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedFunctionFeature("alias parameter symbols");
        }

        if (!ReferenceEquals(parameter, symbol.ValueDeclaration()))
        {
            throw UnsupportedFunctionFeature("secondary parameter declaration checking");
        }

        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
        {
            links.ResolvedType = ReportCircularityError(symbol);
            return;
        }

        Type type;
        try
        {
            if (initializer is not null)
            {
                Type initializerType = CheckExpressionCached(initializer);
                type = AddOptionalityEx(
                    WidenTypeInferredFromInitializer(parameter, initializerType),
                    isProperty: false,
                    isOptional: IsOptionalDeclaration(parameter));
            }
            else
            {
                type = IsRestParameter(parameter)
                    ? RequireInitializedType(AnyArrayType, nameof(AnyArrayType))
                    : RequireInitializedType(AnyType, nameof(AnyType));
            }

            if (!PopTypeResolution())
            {
                type = ReportCircularityError(symbol);
            }
        }
        catch
        {
            PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
            throw;
        }

        links.ResolvedType ??= type;
        if (initializer is not null)
        {
            Type initializerType = CheckExpressionCached(initializer);
            _ = CheckTypeAssignableToAndOptionallyElaborate(
                initializerType,
                type,
                parameter,
                initializer,
                headMessage: null,
                diagnosticOutput: null);
        }
        else
        {
            ReportImplicitAnyForUntypedParameter(parameter, parameterName, type);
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

        CheckExportsOnMergedDeclarations(parameter);
        CheckCollisionsForDeclarationName(parameter, name);
        CheckUntypedRestParameterArrayConstraint(parameter, symbol);
    }

    private void ReportImplicitAnyForUntypedParameter(
        ParameterDeclaration parameter,
        string parameterName,
        Type type)
    {
        bool isRest = IsRestParameter(parameter);
        string typeText = TypeToString(GetWidenedType(type));
        if (NoImplicitAny)
        {
            if (isRest)
            {
                ErrorOrSuggestion(
                    true,
                    parameter,
                    DiagnosticMessages.RestParameter0ImplicitlyHasAnAnyType,
                    parameterName,
                    typeText);
            }
            else
            {
                ErrorOrSuggestion(
                    true,
                    parameter,
                    DiagnosticMessages.Parameter0ImplicitlyHasAn1Type,
                    parameterName,
                    typeText);
            }
        }
        else if (isRest)
        {
            ErrorOrSuggestion(
                false,
                parameter,
                DiagnosticMessages.RestParameter0ImplicitlyHasAnAnyTypeButABetterTypeMayBeInferredFromUsage,
                parameterName,
                typeText);
        }
        else
        {
            ErrorOrSuggestion(
                false,
                parameter,
                DiagnosticMessages.Parameter0ImplicitlyHasAn1TypeButABetterTypeMayBeInferredFromUsage,
                parameterName,
                typeText);
        }
    }

    private void CheckUntypedRestParameterArrayConstraint(ParameterDeclaration parameter, Symbol symbol)
    {
        if (!IsRestParameter(parameter))
        {
            return;
        }

        Type parameterType = GetReducedType(GetTypeOfSymbol(symbol));
        Type readonlyArrayType = RequireInitializedType(AnyReadonlyArrayType, nameof(AnyReadonlyArrayType));
        if (!IsTypeAssignableTo(parameterType, readonlyArrayType))
        {
            _ = Error(parameter, DiagnosticMessages.ARestParameterMustBeOfAnArrayType);
        }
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
            expressionType = CheckFunctionReturnExpression(expression);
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
        if (GetReturnTypeFromAnnotation(container) is null)
        {
            EnsureFunctionReturnTypeFromBody(container);
        }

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

    /// <summary>
    /// Supplies the body-inferred return type expected by the shared signature
    /// return-type path when a function declaration has no explicit annotation.
    /// </summary>
    private void EnsureFunctionReturnTypeFromBody(Node declaration)
    {
        Signature signature = GetSignatureFromDeclaration(declaration);
        if (signature.ResolvedReturnType is null)
        {
            signature.ResolvedReturnType = GetReturnTypeFromBody(declaration, CheckMode.Normal);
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
                    CheckFunctionReturnExpression(whenTrue),
                    inConditionalExpression: true);
                CheckReturnExpression(
                    container,
                    unwrappedReturnType,
                    node,
                    whenFalse,
                    CheckFunctionReturnExpression(whenFalse),
                    inConditionalExpression: true);
                return;
            }
        }

        bool inReturnStatement = node.Kind == Kind.ReturnStatement;
        Node? effectiveExpression = expression is null ? null : GetEffectiveCheckNode(expression);
        Node? errorNode = inReturnStatement && !inConditionalExpression
            ? node
            : effectiveExpression;
        if (TryCheckTypeParameterReturnRelation(
                expressionType,
                unwrappedReturnType,
                errorNode))
        {
            return;
        }

        _ = CheckTypeAssignableToAndOptionallyElaborate(
            expressionType,
            unwrappedReturnType,
            errorNode,
            effectiveExpression,
            headMessage: null,
            diagnosticOutput: null);
    }

    /// <summary>
    /// Handles exact type-parameter identity and simple non-assignability to a
    /// type-parameter return annotation while the shared relation slice cannot
    /// enter its instantiable branches.
    /// </summary>
    private bool TryCheckTypeParameterReturnRelation(Type source, Type target, Node? errorNode)
    {
        if ((target.Flags() & TypeFlags.TypeParameter) == 0 &&
            ((target.Flags() & TypeFlags.Union) == 0 ||
             (source.Flags() & TypeFlags.TypeParameter) == 0))
        {
            return false;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            _ = IsUnknownLikeUnionType(target);
            Type[] constituents = target.Types() ?? [];
            for (int index = 0; index < constituents.Length; index++)
            {
                if (ReferenceEquals(constituents[index], source))
                {
                    return true;
                }
            }

            if ((source.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
            {
                return true;
            }

            throw UnsupportedFunctionFeature("type-parameter union return relation");
        }

        if (ReferenceEquals(source, target) ||
            (source.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0)
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.TypeParameter) != 0)
        {
            throw UnsupportedFunctionFeature("distinct type-parameter return relation");
        }

        if (GetConstraintOfTypeParameter(target) is not null)
        {
            throw UnsupportedFunctionFeature("constrained type-parameter return relation");
        }

        if (errorNode is null)
        {
            return false;
        }

        string sourceType = GetTypeNameForErrorDisplay(source);
        if (IsLiteralType(source))
        {
            sourceType = GetTypeNameForErrorDisplay(GetBaseTypeOfLiteralTypeForDiagnostic(source));
        }

        Diagnostic diagnostic = Error(
            errorNode,
            DiagnosticMessages.Type0IsNotAssignableToType1,
            sourceType,
            GetTypeNameForErrorDisplay(target));
        diagnostic.AddMessageChain(NewDiagnosticForNode(
            errorNode,
            DiagnosticMessages.X0CouldBeInstantiatedWithAnArbitraryTypeWhichCouldBeUnrelatedTo1,
            GetTypeNameForErrorDisplay(target),
            sourceType));
        return true;
    }

    /// <summary>
    /// Checks a return expression while preserving un-narrowed type-parameter
    /// identifiers when the shared flow slice cannot yet construct generic
    /// constraint-substitution state.
    /// </summary>
    private Type CheckFunctionReturnExpression(Node expression)
    {
        if (expression.Kind == Kind.Identifier)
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

        return CheckExpressionCached(expression);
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
                if (!hasExplicitReturn)
                {
                    return;
                }

                Type inferredReturnType = GetReturnTypeOfSignature(GetSignatureFromDeclaration(fn));
                if (IsUnwrappedReturnTypeUndefinedVoidOrAny(fn, inferredReturnType))
                {
                    return;
                }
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

    /// <summary>Ports <c>checkFunctionOrConstructorSymbol</c> once per symbol identity.</summary>
    internal void CheckFunctionOrConstructorSymbol(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (_functionSymbolChecked.Add(symbol))
        {
            CheckFunctionOrConstructorSymbolWorker(symbol);
        }
    }

    /// <summary>
    /// Ports the function-declaration branches of
    /// <c>checkFunctionOrConstructorSymbolWorker</c>: duplicate implementations,
    /// missing implementations, modifier and optional-token agreement, and
    /// overload compatibility with the implementation signature.
    /// </summary>
    private void CheckFunctionOrConstructorSymbolWorker(Symbol symbol)
    {
        const ModifierFlags flagsToCheck =
            ModifierFlags.Export |
            ModifierFlags.Ambient |
            ModifierFlags.Private |
            ModifierFlags.Protected |
            ModifierFlags.Abstract;

        ModifierFlags someNodeFlags = ModifierFlags.None;
        ModifierFlags allNodeFlags = flagsToCheck;
        bool someHaveQuestionToken = false;
        bool allHaveQuestionToken = true;
        bool hasOverloads = false;
        bool duplicateFunctionDeclaration = false;
        Node? bodyDeclaration = null;
        Node? lastSeenNonAmbientDeclaration = null;
        Node? previousDeclaration = null;
        Node[] declarations = symbol.Declarations() ?? [];
        var functionDeclarations = new List<Node>(declarations.Length);

        for (int index = 0; index < declarations.Length; index++)
        {
            if (declarations[index].Kind != Kind.FunctionDeclaration)
            {
                throw UnsupportedFunctionFeature(
                    "merged function and " + declarations[index].KindString() + " declarations");
            }
        }

        Node GetCanonicalOverload(IReadOnlyList<Node> overloads, Node? implementation)
        {
            if (implementation is not null &&
                overloads.Count > 0 &&
                ReferenceEquals(implementation.Parent, overloads[0].Parent))
            {
                return implementation;
            }

            return overloads[0];
        }

        void CheckFlagAgreementBetweenOverloads(
            Node[] overloads,
            Node? implementation,
            ModifierFlags someOverloadFlags,
            ModifierFlags allOverloadFlags)
        {
            ModifierFlags someButNotAllOverloadFlags = someOverloadFlags ^ allOverloadFlags;
            if (someButNotAllOverloadFlags == ModifierFlags.None)
            {
                return;
            }

            ModifierFlags canonicalFlags = GetEffectiveDeclarationFlags(
                GetCanonicalOverload(overloads, implementation),
                flagsToCheck);
            var groups = new Dictionary<SourceFile, List<Node>>(ReferenceEqualityComparer.Instance);
            for (int index = 0; index < overloads.Length; index++)
            {
                SourceFile sourceFile = AstTools.GetSourceFileOfNode(overloads[index])
                    ?? throw new InvalidOperationException("Function overload has no source file.");
                if (!groups.TryGetValue(sourceFile, out List<Node>? group))
                {
                    group = [];
                    groups.Add(sourceFile, group);
                }

                group.Add(overloads[index]);
            }

            foreach (List<Node> overloadsInFile in groups.Values)
            {
                ModifierFlags canonicalFlagsForFile = GetEffectiveDeclarationFlags(
                    GetCanonicalOverload(overloadsInFile, implementation),
                    flagsToCheck);
                for (int index = 0; index < overloadsInFile.Count; index++)
                {
                    Node overload = overloadsInFile[index];
                    ModifierFlags effectiveFlags =
                        GetEffectiveDeclarationFlags(overload, flagsToCheck);
                    ModifierFlags deviation = effectiveFlags ^ canonicalFlags;
                    ModifierFlags deviationInFile = effectiveFlags ^ canonicalFlagsForFile;
                    if ((deviationInFile & ModifierFlags.Export) != 0)
                    {
                        _ = Error(
                            AstTools.GetNameOfDeclaration(overload),
                            DiagnosticMessages.OverloadSignaturesMustAllBeExportedOrNonExported);
                    }
                    else if ((deviationInFile & ModifierFlags.Ambient) != 0)
                    {
                        _ = Error(
                            AstTools.GetNameOfDeclaration(overload),
                            DiagnosticMessages.OverloadSignaturesMustAllBeAmbientOrNonAmbient);
                    }
                    else if ((deviation & (ModifierFlags.Private | ModifierFlags.Protected)) != 0)
                    {
                        _ = Error(
                            AstTools.GetNameOfDeclaration(overload) ?? overload,
                            DiagnosticMessages.OverloadSignaturesMustAllBePublicPrivateOrProtected);
                    }
                    else if ((deviation & ModifierFlags.Abstract) != 0)
                    {
                        _ = Error(
                            AstTools.GetNameOfDeclaration(overload),
                            DiagnosticMessages.OverloadSignaturesMustAllBeAbstractOrNonAbstract);
                    }
                }
            }
        }

        void CheckQuestionTokenAgreementBetweenOverloads(
            Node[] overloads,
            Node? implementation,
            bool someHaveQuestion,
            bool allHaveQuestion)
        {
            if (someHaveQuestion == allHaveQuestion)
            {
                return;
            }

            bool canonicalHasQuestionToken = IsOptionalDeclaration(
                GetCanonicalOverload(overloads, implementation));
            for (int index = 0; index < overloads.Length; index++)
            {
                Node overload = overloads[index];
                if (IsOptionalDeclaration(overload) != canonicalHasQuestionToken)
                {
                    _ = Error(
                        AstTools.GetNameOfDeclaration(overload),
                        DiagnosticMessages.OverloadSignaturesMustAllBeOptionalOrRequired);
                }
            }
        }

        void ReportImplementationExpectedError(Node declaration)
        {
            Node? name = NodeAccessors.Name(declaration);
            if (name is not null && BinderTools.NodeIsMissing(name))
            {
                return;
            }

            bool seen = false;
            Node? subsequentNode = null;
            declaration.Parent?.ForEachChild(child =>
            {
                if (seen)
                {
                    subsequentNode = child;
                    return true;
                }

                seen = ReferenceEquals(child, declaration);
                return false;
            });

            if (subsequentNode is not null &&
                subsequentNode.Pos() == declaration.End() &&
                subsequentNode.Kind == declaration.Kind)
            {
                Node? subsequentName = NodeAccessors.Name(subsequentNode);
                Node errorNode = subsequentName ?? subsequentNode;
                if (name is not null &&
                    subsequentName is not null &&
                    AstTools.IsPropertyNameLiteral(name) &&
                    AstTools.IsPropertyNameLiteral(subsequentName) &&
                    NodeAccessors.Text(name) == NodeAccessors.Text(subsequentName))
                {
                    return;
                }

                if (NodeAccessors.Body(subsequentNode) is not null &&
                    !AstTools.HasSyntacticModifier(declaration, ModifierFlags.Abstract))
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.FunctionImplementationNameMustBe0,
                        BinderTools.DeclarationNameToString(name));
                    return;
                }
            }

            Node implementationNode = name ?? declaration;
            if (AstTools.HasSyntacticModifier(declaration, ModifierFlags.Abstract))
            {
                _ = Error(
                    implementationNode,
                    DiagnosticMessages.AllDeclarationsOfAnAbstractMethodMustBeConsecutive);
            }
            else
            {
                _ = Error(
                    implementationNode,
                    DiagnosticMessages.FunctionImplementationIsMissingOrNotImmediatelyFollowingTheDeclaration);
            }
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            bool inAmbientContext = (declaration.Flags & NodeFlags.Ambient) != 0;
            Node? parent = declaration.Parent;
            bool inAmbientContextOrInterface = inAmbientContext ||
                (parent is not null &&
                 (AstTools.IsInterfaceDeclaration(parent) || AstTools.IsTypeLiteralNode(parent)));
            if (inAmbientContextOrInterface)
            {
                previousDeclaration = null;
            }

            functionDeclarations.Add(declaration);
            ModifierFlags currentNodeFlags = GetEffectiveDeclarationFlags(declaration, flagsToCheck);
            someNodeFlags |= currentNodeFlags;
            allNodeFlags &= currentNodeFlags;
            someHaveQuestionToken = someHaveQuestionToken || IsOptionalDeclaration(declaration);
            allHaveQuestionToken = allHaveQuestionToken && IsOptionalDeclaration(declaration);
            Node? body = NodeAccessors.Body(declaration);
            bool bodyIsPresent = BinderTools.NodeIsPresent(body);
            if (bodyIsPresent && bodyDeclaration is not null)
            {
                duplicateFunctionDeclaration = true;
            }
            else if (previousDeclaration is not null &&
                     ReferenceEquals(previousDeclaration.Parent, declaration.Parent) &&
                     previousDeclaration.End() != declaration.Pos() &&
                     (previousDeclaration.Flags & NodeFlags.Reparsed) == 0)
            {
                ReportImplementationExpectedError(previousDeclaration);
            }

            if (bodyIsPresent)
            {
                bodyDeclaration ??= declaration;
            }
            else
            {
                hasOverloads = true;
            }

            previousDeclaration = declaration;
            if (!inAmbientContextOrInterface)
            {
                lastSeenNonAmbientDeclaration = declaration;
            }
        }

        if (duplicateFunctionDeclaration)
        {
            for (int index = 0; index < functionDeclarations.Count; index++)
            {
                Node declaration = functionDeclarations[index];
                _ = Error(
                    AstTools.GetNameOfDeclaration(declaration) ?? declaration,
                    DiagnosticMessages.DuplicateFunctionImplementation);
            }
        }

        if (lastSeenNonAmbientDeclaration is not null &&
            NodeAccessors.Body(lastSeenNonAmbientDeclaration) is null &&
            !AstTools.HasSyntacticModifier(lastSeenNonAmbientDeclaration, ModifierFlags.Abstract) &&
            !IsOptionalDeclaration(lastSeenNonAmbientDeclaration))
        {
            ReportImplementationExpectedError(lastSeenNonAmbientDeclaration);
        }

        if (!hasOverloads)
        {
            return;
        }

        Node[] functionDeclarationArray = functionDeclarations.ToArray();
        CheckFlagAgreementBetweenOverloads(
            functionDeclarationArray,
            bodyDeclaration,
            someNodeFlags,
            allNodeFlags);
        CheckQuestionTokenAgreementBetweenOverloads(
            functionDeclarationArray,
            bodyDeclaration,
            someHaveQuestionToken,
            allHaveQuestionToken);
        if (bodyDeclaration is null)
        {
            return;
        }

        Signature[]? signatures = GetSignaturesOfSymbol(symbol);
        Signature bodySignature = GetSignatureFromDeclaration(bodyDeclaration);
        if (signatures is not null)
        {
            for (int index = 0; index < signatures.Length; index++)
            {
                Signature signature = signatures[index];
                if (!IsImplementationCompatibleWithOverload(bodySignature, signature))
                {
                    _ = Error(
                        signature.Declaration(),
                        DiagnosticMessages.ThisOverloadSignatureIsNotCompatibleWithItsImplementationSignature)
                        .AddRelatedInfo(CreateDiagnosticForNode(
                            bodyDeclaration,
                            DiagnosticMessages.TheImplementationSignatureIsDeclaredHere));
                    break;
                }
            }
        }
    }

    /// <summary>Ports <c>isImplementationCompatibleWithOverload</c>.</summary>
    private bool IsImplementationCompatibleWithOverload(
        Signature implementation,
        Signature overload)
    {
        Signature erasedSource = GetErasedSignature(implementation);
        Signature erasedTarget = GetErasedSignature(overload);
        Type sourceReturnType = GetReturnTypeOfSignature(erasedSource);
        Type targetReturnType = GetReturnTypeOfSignature(erasedTarget);
        if (ReferenceEquals(targetReturnType, RequireInitializedType(VoidType, nameof(VoidType))) ||
            IsTypeRelatedTo(targetReturnType, sourceReturnType, AssignableRelation) ||
            IsTypeRelatedTo(sourceReturnType, targetReturnType, AssignableRelation))
        {
            return IsSignatureAssignableTo(erasedSource, erasedTarget, ignoreReturnTypes: true);
        }

        return false;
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
