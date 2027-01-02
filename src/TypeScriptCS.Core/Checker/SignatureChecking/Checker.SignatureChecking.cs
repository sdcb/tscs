// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkSignatureDeclaration, checkParameter, the parameter branches of
// checkVariableLikeDeclaration, checkAsyncFunctionReturnType, and
// checkGeneratorInstantiationAssignabilityToReturnType) and
// .reference/TypeScript/tsc/internal/ast/utilities.go (GetContainingFunction).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the independent signature-declaration and
// parameter-checking slice over the shared Checker Grammar, Symbols, TypeNodes,
// Signatures, Relations, Diagnostics, Declarations, and InterfaceChecking
// implementations. The existing CheckTypeParameters, CheckTypeParameter,
// CheckTypeParametersNotReferenced, CheckInterfaceTypeNode,
// CheckTypeLiteralForVariable, CheckCollisionsForDeclarationName, and
// CheckExportsOnMergedDeclarations routines are reused directly.
// Type-literal index signatures enter through CheckTypeLiteralForVariable and
// reuse CheckSignatureDeclarationForSignatureChecking before the enclosing type
// runs upstream index-constraint and duplicate-index-signature checks. Unported
// parameter shapes, JSDoc checks, and async or non-void generator return-type
// checks fail explicitly with NotSupportedException.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Runs the signature-declaration slice for one parsed and bound function-like
    /// node and returns the diagnostics stored for its source file.
    /// </summary>
    internal Diagnostic[]? CheckSignatureDeclarationAndGetDiagnostics(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        CheckSignatureDeclarationForSignatureChecking(node);
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Signature declaration has no source file.");
        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>
    /// Runs the supported type-literal member checks for one parsed and bound type
    /// literal and returns the diagnostics stored for its source file.
    /// </summary>
    internal Diagnostic[]? CheckTypeLiteralForSignatureCheckingAndGetDiagnostics(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.TypeLiteral)
        {
            throw new ArgumentException(
                $"Expected a TypeLiteral node, got {node.KindString()}.",
                nameof(node));
        }

        CheckTypeLiteralForVariable(node);
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Type literal has no source file.");
        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>
    /// Ports upstream <c>checkSignatureDeclaration</c> over the shared checker
    /// state. Grammar is owned by the callers for method and accessor
    /// declarations, matching the upstream switch in this function.
    /// </summary>
    internal void CheckSignatureDeclarationForSignatureChecking(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!AstApi.IsFunctionLikeKind(node.Kind))
        {
            throw new ArgumentException(
                $"Expected a function-like or signature node, got {node.KindString()}.",
                nameof(node));
        }

        _ = RequireSignatureCheckingContext();

        switch (node.Kind)
        {
            case Kind.IndexSignature:
                _ = CheckGrammarIndexSignature(NodeCasts.AsIndexSignatureDeclaration(node));
                break;

            case Kind.FunctionType:
            case Kind.FunctionDeclaration:
            case Kind.ConstructorType:
            case Kind.CallSignature:
            case Kind.Constructor:
            case Kind.ConstructSignature:
                _ = CheckGrammarFunctionLikeDeclaration(node);
                break;
        }

        FunctionFlags functionFlags = GetFunctionFlags(node);
        if ((functionFlags & FunctionFlags.Invalid) == 0)
        {
            if ((functionFlags & FunctionFlags.AsyncGenerator) == FunctionFlags.AsyncGenerator &&
                LanguageVersion < ScriptTarget.ES2018)
            {
                CheckExternalEmitHelpers(node, ExternalEmitHelpers.AsyncGeneratorIncludes);
            }

            if ((functionFlags & FunctionFlags.AsyncGenerator) == FunctionFlags.Async &&
                LanguageVersion < ScriptTarget.ES2017)
            {
                CheckExternalEmitHelpers(node, ExternalEmitHelpers.Awaiter);
            }
        }

        CheckTypeParameters(NodeAccessors.TypeParameters(node));

        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is not null ||
            (node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            throw UnsupportedSignatureChecking("checkUnmatchedJSDocParameters");
        }

        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                CheckSignatureParameterForSignatureChecking(parameters[index]);
            }
        }

        Node? returnTypeNode = NodeAccessors.Type(node);
        if (returnTypeNode is not null)
        {
            CheckSignatureTypeNode(returnTypeNode);
        }

        if (NoImplicitAny && returnTypeNode is null)
        {
            switch (node.Kind)
            {
                case Kind.ConstructSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.ConstructSignatureWhichLacksReturnTypeAnnotationImplicitlyHasAnAnyReturnType);
                    break;

                case Kind.CallSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.CallSignatureWhichLacksReturnTypeAnnotationImplicitlyHasAnAnyReturnType);
                    break;

                case Kind.IndexSignature:
                    _ = Error(
                        node,
                        DiagnosticMessages.IndexSignatureWhichLacksTypeAnnotationImplicitlyHasAnAnyType);
                    break;
            }
        }

        if (returnTypeNode is not null)
        {
            if ((functionFlags & (FunctionFlags.Invalid | FunctionFlags.Generator)) ==
                FunctionFlags.Generator)
            {
                Type returnType = GetTypeFromTypeNode(returnTypeNode);
                if (ReferenceEquals(returnType, VoidType))
                {
                    _ = Error(
                        returnTypeNode,
                        DiagnosticMessages.AGeneratorCannotHaveAVoidTypeAnnotation);
                }
                else
                {
                    throw UnsupportedSignatureChecking(
                        "checkGeneratorInstantiationAssignabilityToReturnType");
                }
            }
            else if ((functionFlags & FunctionFlags.AsyncGenerator) == FunctionFlags.Async)
            {
                throw UnsupportedSignatureChecking("checkAsyncFunctionReturnType");
            }
        }

        if (!AstApi.IsIndexSignatureDeclaration(node))
        {
            RegisterForUnusedIdentifiersCheck(node);
        }
    }

    /// <summary>
    /// Ports upstream <c>checkParameter</c> for explicitly annotated identifier
    /// parameters, including rest, this/new, optional, initialized, and parameter
    /// property diagnostics. Binding patterns and missing annotations fail
    /// explicitly through the shared declaration and symbol check paths.
    /// </summary>
    internal void CheckSignatureParameterForSignatureChecking(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.Parameter)
        {
            throw new ArgumentException("Expected a ParameterDeclaration node.", nameof(node));
        }

        ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(node);
        _ = CheckGrammarModifiers(parameter);
        CheckSignatureParameterLikeDeclaration(parameter);

        Node fn = GetContainingSignatureFunction(parameter)
            ?? throw new InvalidOperationException("Parameter declaration has no containing function-like node.");

        string? paramName = null;
        if (parameter.Name is not null && AstApi.IsIdentifier(parameter.Name))
        {
            paramName = NodeAccessors.Text(parameter.Name);
        }

        if (AstApi.HasSyntacticModifier(parameter, ModifierFlags.ParameterPropertyModifier))
        {
            if (ShouldCheckSignatureErasableSyntax(parameter))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.ThisSyntaxIsNotAllowedWhenErasableSyntaxOnlyIsEnabled);
            }

            if (!(AstApi.IsConstructorDeclaration(fn) &&
                  BinderApi.NodeIsPresent(NodeAccessors.Body(fn))))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.AParameterPropertyIsOnlyAllowedInAConstructorImplementation);
            }

            if (AstApi.IsConstructorDeclaration(fn) && paramName == "constructor")
            {
                _ = Error(
                    parameter.Name,
                    DiagnosticMessages.XConstructorCannotBeUsedAsAParameterPropertyName);
            }
        }

        if (parameter.Initializer is null &&
            IsOptionalDeclaration(parameter) &&
            parameter.Name is not null &&
            AstApi.IsBindingPattern(parameter.Name) &&
            NodeAccessors.Body(fn) is not null)
        {
            _ = Error(
                parameter,
                DiagnosticMessages.ABindingPatternParameterCannotBeOptionalInAnImplementationSignature);
        }

        if (paramName is "this" or "new")
        {
            Node[]? fnParameters = NodeAccessors.Parameters(fn);
            if (!IsFirstSignatureParameter(fnParameters, parameter))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.A0ParameterMustBeTheFirstParameter,
                    paramName);
            }

            if (AstApi.IsConstructorDeclaration(fn) ||
                AstApi.IsConstructSignatureDeclaration(fn) ||
                AstApi.IsConstructorTypeNode(fn))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.AConstructorCannotHaveAThisParameter);
            }

            if (AstApi.IsArrowFunction(fn))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.AnArrowFunctionCannotHaveAThisParameter);
            }

            if (fn.Kind is Kind.GetAccessor or Kind.SetAccessor)
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.XGetAndSetAccessorsCannotDeclareThisParameters);
            }
        }

        if (IsRestParameter(parameter) &&
            parameter.Name is not null &&
            !AstApi.IsBindingPattern(parameter.Name))
        {
            Symbol parameterSymbol = GetSymbolOfDeclaration(parameter)
                ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
            Type parameterType = GetReducedType(GetTypeOfSymbol(parameterSymbol));
            Type readonlyArrayType = RequireInitializedType(
                AnyReadonlyArrayType,
                nameof(AnyReadonlyArrayType));
            if (!IsTypeAssignableTo(parameterType, readonlyArrayType))
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.ARestParameterMustBeOfAnArrayType);
            }
        }
    }

    /// <summary>
    /// Ports the non-binding branches of upstream <c>checkVariableLikeDeclaration</c>
    /// needed by parameters, while delegating type-node traversal and collision
    /// checks to the shared checker slices.
    /// </summary>
    private void CheckSignatureParameterLikeDeclaration(ParameterDeclaration parameter)
    {
        if ((parameter.ModifierFlags() & ModifierFlags.Decorator) != 0)
        {
            throw UnsupportedSignatureChecking("parameter decorators");
        }

        Node? name = parameter.Name;
        if (name is null)
        {
            return;
        }

        if (AstApi.IsComputedPropertyName(name))
        {
            throw UnsupportedSignatureChecking("computed parameter names");
        }

        if (AstApi.IsBindingPattern(name))
        {
            throw UnsupportedSignatureChecking("binding-pattern parameters");
        }

        if (!AstApi.IsIdentifier(name))
        {
            throw UnsupportedSignatureChecking("non-identifier parameter names");
        }

        Node? typeNode = parameter.Type;
        if (typeNode is null)
        {
            throw UnsupportedSignatureChecking("parameters without explicit type annotations");
        }

        CheckSignatureTypeNode(typeNode);

        Node? initializer = parameter.Initializer;
        Node? containingFunction = GetContainingSignatureFunction(parameter);
        if (initializer is not null &&
            containingFunction is not null &&
            !BinderApi.NodeIsPresent(NodeAccessors.Body(containingFunction)))
        {
            _ = Error(
                parameter,
                DiagnosticMessages.AParameterInitializerIsOnlyAllowedInAFunctionOrConstructorImplementation);
            return;
        }

        Symbol symbol = GetSymbolOfDeclaration(parameter)
            ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
        Node? firstDeclaration = symbol.ValueDeclaration();
        Type type = ConvertAutoToAny(GetTypeOfSymbol(symbol));
        if (ReferenceEquals(parameter, firstDeclaration))
        {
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

            Node[]? declarations = symbol.Declarations();
            if (declarations is not null && declarations.Length > 1)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node declaration = declarations[index];
                    if (!ReferenceEquals(declaration, parameter) &&
                        IsInterfaceVariableLikeDeclaration(declaration) &&
                        !AreInterfaceDeclarationFlagsIdentical(declaration, parameter))
                    {
                        _ = Error(
                            name,
                            DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                            BinderApi.DeclarationNameToString(name));
                        break;
                    }
                }
            }
        }
        else
        {
            Type declarationType = ConvertAutoToAny(
                GetWidenedTypeForVariableLikeDeclaration(parameter, reportErrors: false));
            if (!IsErrorType(type) &&
                !IsErrorType(declarationType) &&
                !IsTypeIdenticalTo(type, declarationType) &&
                (symbol.Flags() & SymbolFlags.Assignment) == 0)
            {
                ReportSignatureParameterDeclarationTypeMismatch(
                    firstDeclaration,
                    type,
                    parameter,
                    declarationType);
            }

            if (initializer is not null)
            {
                Type initializerType = CheckExpressionCached(initializer);
                _ = CheckTypeAssignableToAndOptionallyElaborate(
                    initializerType,
                    declarationType,
                    parameter,
                    initializer,
                    headMessage: null,
                    diagnosticOutput: null);
            }

            if (firstDeclaration is not null &&
                !AreInterfaceDeclarationFlagsIdentical(parameter, firstDeclaration))
            {
                _ = Error(
                    name,
                    DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalModifiers,
                    BinderApi.DeclarationNameToString(name));
            }
        }

        CheckExportsOnMergedDeclarations(parameter);
        CheckCollisionsForDeclarationName(parameter, name);
    }

    /// <summary>
    /// Ports the parameter-relevant type-node traversal of <c>checkSourceElement</c>.
    /// Nested function and constructor types recurse into this slice while the
    /// remaining supported type-node families use the shared interface traversal.
    /// </summary>
    private void CheckSignatureTypeNode(Node node)
    {
        switch (node.Kind)
        {
            case Kind.FunctionType:
            case Kind.ConstructorType:
                CheckSignatureDeclarationForSignatureChecking(node);
                return;

            case Kind.TypeLiteral:
                CheckTypeLiteralForVariable(node);
                return;

            default:
                CheckInterfaceTypeNode(node);
                return;
        }
    }

    private void ReportSignatureParameterDeclarationTypeMismatch(
        Node? firstDeclaration,
        Type firstType,
        ParameterDeclaration nextDeclaration,
        Type nextType)
    {
        Node? nextDeclarationName = AstApi.GetNameOfDeclaration(nextDeclaration);
        string declarationName = BinderApi.DeclarationNameToString(nextDeclarationName);
        Diagnostic diagnostic = Error(
            nextDeclarationName,
            AstApi.IsPropertyDeclaration(nextDeclaration) ||
            AstApi.IsPropertySignatureDeclaration(nextDeclaration)
                ? DiagnosticMessages.SubsequentPropertyDeclarationsMustHaveTheSameTypeProperty0MustBeOfType1ButHereHasType2
                : DiagnosticMessages.SubsequentVariableDeclarationsMustHaveTheSameTypeVariable0MustBeOfType1ButHereHasType2,
            declarationName,
            TypeToString(firstType),
            TypeToString(nextType));
        if (firstDeclaration is not null)
        {
            diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                firstDeclaration,
                DiagnosticMessages.X0WasAlsoDeclaredHere,
                declarationName));
        }
    }

    private static Node? GetContainingSignatureFunction(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeKind(current.Kind))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsFirstSignatureParameter(Node[]? parameters, Node parameter)
    {
        return parameters is { Length: > 0 } && ReferenceEquals(parameters[0], parameter);
    }

    private bool ShouldCheckSignatureErasableSyntax(Node node)
    {
        CompilerOptions options = RequireSignatureCheckingContext();
        return options.ErasableSyntaxOnly.IsTrue() && !AstApi.IsInJSFile(node);
    }

    private CompilerOptions RequireSignatureCheckingContext()
    {
        if (Program is null || CompilerOptions is null)
        {
            throw new InvalidOperationException(
                "Signature checking requires a Checker initialized from a Program.");
        }

        return CompilerOptions;
    }

    private static NotSupportedException UnsupportedSignatureChecking(string feature) =>
        new($"Checker/SignatureChecking does not yet support {feature}.");
}
