// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkMethodDeclaration, checkConstructorDeclaration, checkAccessorDeclaration,
// checkFunctionOrMethodDeclaration, checkSignatureDeclaration, checkParameter,
// checkFunctionOrConstructorSymbol, checkReturnStatement, checkBlock,
// checkIfStatement, findFirstSuperCall, isSuperCall,
// isInstancePropertyWithInitializerOrPrivateIdentifierProperty,
// superCallIsRootLevelInConstructor, nodeImmediatelyReferencesSuperOrThis,
// classDeclarationExtendsNull, getTypeOfAccessors, getAnnotatedAccessorType,
// getAnnotatedAccessorTypeNode, getEffectiveSetAccessorTypeAnnotationNode,
// getReturnTypeFromAnnotation, reportImplicitAny, isPrivateWithinAmbient,
// getSignatureFromDeclaration), and
// .reference/TypeScript/tsc/internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports class method, constructor, and accessor
// declaration checking over the shared Checker/Grammar, SignatureChecking,
// Signatures, Symbols, Functions, Relations, and Expressions entries. Class-local
// return-statement and source-element traversal reuses the shared return
// expression, control-flow, and statement checking helpers while permitting
// method, constructor, and accessor containers. Parameter-property signatures
// are prepared through real name resolution before shared signature lookup.
// Unported shapes (decorators, JSDoc, binding patterns, async/generators, and
// complex body statements or expressions) fail explicitly instead of returning
// partial success.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private readonly HashSet<Symbol> _classFunctionOrConstructorChecked =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Ports upstream <c>checkMethodDeclaration</c>.</summary>
    internal void CheckMethodDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.MethodDeclaration)
        {
            throw new ArgumentException("Expected a MethodDeclaration node.", nameof(node));
        }

        Node? name = NodeAccessors.Name(node);
        if (!CheckGrammarMethod(node))
        {
            if (name is not null)
            {
                _ = CheckGrammarComputedPropertyName(name);
            }

            if (AstApi.IsMethodDeclaration(node) &&
                NodeAccessors.BodyData(node)?.AsteriskToken is not null &&
                name is not null &&
                AstApi.IsIdentifier(name) &&
                NodeAccessors.Text(name) == "constructor")
            {
                _ = Error(name, DiagnosticMessages.ClassConstructorMayNotBeAGenerator);
            }
        }

        CheckFunctionOrMethodDeclarationForClassChecking(node);

        // Method signatures already report "implementation not allowed in ambient context" elsewhere.
        if (AstApi.HasSyntacticModifier(node, ModifierFlags.Abstract) &&
            AstApi.IsMethodDeclaration(node) &&
            NodeAccessors.Body(node) is not null)
        {
            _ = Error(
                node,
                DiagnosticMessages.Method0CannotHaveAnImplementationBecauseItIsMarkedAbstract,
                BinderApi.DeclarationNameToString(NodeAccessors.Name(node)));
        }

        // Private named methods are only allowed in class declarations.
        if (name is not null &&
            AstApi.IsPrivateIdentifier(name) &&
            AstApi.GetContainingClass(node) is null)
        {
            _ = Error(name, DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
        }

        // setNodeLinksForPrivateIdentifierScope belongs to the later private-name flow slice.
    }

    /// <summary>Ports upstream <c>checkConstructorDeclaration</c>.</summary>
    internal void CheckConstructorDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.Constructor)
        {
            throw new ArgumentException("Expected a ConstructorDeclaration node.", nameof(node));
        }

        EnsureClassSignatureForClassChecking(node);
        CheckClassSignatureDeclarationForClassChecking(node);
        ConstructorDeclaration ctor = NodeCasts.AsConstructorDeclaration(node);
        if (!CheckGrammarConstructorTypeParameters(ctor))
        {
            _ = CheckGrammarConstructorTypeAnnotation(ctor);
        }

        Node? body = NodeAccessors.Body(node);
        CheckClassMemberSourceElement(body);
        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound constructor declaration has no symbol.");
        CheckClassFunctionOrConstructorSymbolForClassChecking(symbol);

        // Exit early in the case of a signature; super checks are not relevant to them.
        if (BinderApi.NodeIsMissing(body))
        {
            return;
        }

        Node? containingClassDecl = node.Parent;
        if (containingClassDecl is null ||
            GetClassExtendsHeritageElement(containingClassDecl) is null)
        {
            return;
        }

        bool classExtendsNull = ClassDeclarationExtendsNullForClassChecking(containingClassDecl);
        Node? superCall = FindFirstSuperCallForClassChecking(body!);
        if (superCall is not null)
        {
            if (classExtendsNull)
            {
                _ = Error(
                    superCall,
                    DiagnosticMessages.AConstructorCannotContainASuperCallWhenItsClassExtendsNull);
            }

            // A super call must be root-level in a constructor if the containing class is
            // derived and declares initialized instance members, parameter properties, or
            // private identifiers.
            bool superCallShouldBeRootLevel =
                !EmitStandardClassFields &&
                (Array.Exists(
                     NodeAccessors.Members(containingClassDecl) ?? [],
                     IsInstancePropertyWithInitializerOrPrivateIdentifierProperty) ||
                 Array.Exists(
                     NodeAccessors.Parameters(node) ?? [],
                     parameter => AstApi.HasSyntacticModifier(parameter, ModifierFlags.ParameterPropertyModifier)));
            if (superCallShouldBeRootLevel)
            {
                if (!SuperCallIsRootLevelInConstructorForClassChecking(superCall, body!))
                {
                    _ = Error(
                        superCall,
                        DiagnosticMessages.ASuperCallMustBeARootLevelStatementWithinAConstructorOfADerivedClassThatContainsInitializedPropertiesParameterPropertiesOrPrivateIdentifiers);
                }
                else
                {
                    Node? superCallStatement = null;
                    Node[] statements = NodeAccessors.Statements(body!) ?? [];
                    for (int index = 0; index < statements.Length; index++)
                    {
                        Node statement = statements[index];
                        if (AstApi.IsExpressionStatement(statement) &&
                            NodeAccessors.Expression(statement) is { } statementExpression &&
                            IsSuperCallForClassChecking(
                                AstApi.SkipOuterExpressions(statementExpression, OuterExpressionKinds.All)))
                        {
                            superCallStatement = statement;
                            break;
                        }

                        if (NodeImmediatelyReferencesSuperOrThisForClassChecking(statement))
                        {
                            break;
                        }
                    }

                    if (superCallStatement is null)
                    {
                        _ = Error(
                            node,
                            DiagnosticMessages.ASuperCallMustBeTheFirstStatementInTheConstructorToReferToSuperOrThisWhenADerivedClassContainsInitializedPropertiesParameterPropertiesOrPrivateIdentifiers);
                    }
                }
            }
        }
        else if (!classExtendsNull)
        {
            _ = Error(node, DiagnosticMessages.ConstructorsForDerivedClassesMustContainASuperCall);
        }
    }

    /// <summary>Ports upstream <c>checkAccessorDeclaration</c>.</summary>
    internal void CheckAccessorDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.GetAccessor or Kind.SetAccessor))
        {
            throw new ArgumentException("Expected a get or set accessor node.", nameof(node));
        }

        Node? name = NodeAccessors.Name(node);
        if (!CheckGrammarFunctionLikeDeclaration(node) && !CheckGrammarAccessor(node))
        {
            if (name is not null)
            {
                _ = CheckGrammarComputedPropertyName(name);
            }
        }

        if (name is not null &&
            AstApi.IsIdentifier(name) &&
            NodeAccessors.Text(name) == "constructor" &&
            node.Parent is not null &&
            AstApi.IsClassLike(node.Parent))
        {
            _ = Error(name, DiagnosticMessages.ClassConstructorMayNotBeAnAccessor);
        }

        if (NodeAccessors.Decorators(node) is { Length: > 0 })
        {
            throw UnsupportedClassCheckingFeature("checkDecorators for class accessors");
        }

        CheckClassSignatureDeclarationForClassChecking(node);
        if (node.Kind == Kind.GetAccessor)
        {
            if ((node.Flags & NodeFlags.Ambient) == 0 &&
                BinderApi.NodeIsPresent(NodeAccessors.Body(node)) &&
                (node.Flags & NodeFlags.HasImplicitReturn) != 0 &&
                (node.Flags & NodeFlags.HasExplicitReturn) == 0)
            {
                _ = Error(name, DiagnosticMessages.AGetAccessorMustReturnAValue);
            }
        }

        // Do not use hasDynamicName here, because that returns false for well known symbols.
        if (name is not null && AstApi.IsComputedPropertyName(name))
        {
            _ = CheckComputedPropertyName(name);
        }

        if (HasBindableName(node))
        {
            Symbol symbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Bound accessor declaration has no symbol.");
            Node? getter = AstApi.GetDeclarationOfKind(symbol, Kind.GetAccessor);
            Node? setter = AstApi.GetDeclarationOfKind(symbol, Kind.SetAccessor);
            if (getter is not null &&
                setter is not null &&
                (NodeLinks.Get(getter).Flags & NodeCheckFlags.TypeChecked) == 0)
            {
                NodeLinks.Get(getter).Flags |= NodeCheckFlags.TypeChecked;
                ModifierFlags getterFlags = getter.ModifierFlags();
                ModifierFlags setterFlags = setter.ModifierFlags();
                if ((getterFlags & ModifierFlags.Abstract) != (setterFlags & ModifierFlags.Abstract))
                {
                    _ = Error(NodeAccessors.Name(getter), DiagnosticMessages.AccessorsMustBothBeAbstractOrNonAbstract);
                    _ = Error(NodeAccessors.Name(setter), DiagnosticMessages.AccessorsMustBothBeAbstractOrNonAbstract);
                }

                if (((getterFlags & ModifierFlags.Protected) != 0 &&
                     (setterFlags & (ModifierFlags.Protected | ModifierFlags.Private)) == 0) ||
                    ((getterFlags & ModifierFlags.Private) != 0 &&
                     (setterFlags & ModifierFlags.Private) == 0))
                {
                    _ = Error(NodeAccessors.Name(getter), DiagnosticMessages.AGetAccessorMustBeAtLeastAsAccessibleAsTheSetter);
                    _ = Error(NodeAccessors.Name(setter), DiagnosticMessages.AGetAccessorMustBeAtLeastAsAccessibleAsTheSetter);
                }
            }
        }

        Symbol accessorSymbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound accessor declaration has no symbol.");
        Type returnType = GetTypeOfAccessorsForClassChecking(accessorSymbol);
        if (node.Kind == Kind.GetAccessor)
        {
            CheckAllCodePathsInNonVoidFunctionReturnOrThrow(node, returnType);
        }

        CheckClassMemberSourceElement(NodeAccessors.Body(node));
        // setNodeLinksForPrivateIdentifierScope belongs to the later private-name flow slice.
    }

    /// <summary>Ports upstream <c>checkFunctionOrMethodDeclaration</c> for class methods.</summary>
    private void CheckFunctionOrMethodDeclarationForClassChecking(Node node)
    {
        if (NodeAccessors.Decorators(node) is { Length: > 0 })
        {
            throw UnsupportedClassCheckingFeature("checkDecorators for class methods");
        }

        CheckClassSignatureDeclarationForClassChecking(node);
        FunctionFlags functionFlags = GetFunctionFlags(node);
        if ((functionFlags & (FunctionFlags.Generator | FunctionFlags.Async)) != 0)
        {
            throw UnsupportedClassCheckingFeature("async and generator class methods");
        }

        Node? name = NodeAccessors.Name(node);
        if (name is not null && AstApi.IsComputedPropertyName(name))
        {
            _ = CheckComputedPropertyName(name);
        }

        if (HasBindableName(node))
        {
            Symbol symbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Bound method declaration has no symbol.");
            Symbol localSymbol = NodeAccessors.ExportableData(node)?.LocalSymbol ?? symbol;
            if ((node.Flags & NodeFlags.JavaScriptFile) == 0)
            {
                CheckClassFunctionOrConstructorSymbolForClassChecking(localSymbol);
            }

            if (symbol.Parent() is not null)
            {
                CheckClassFunctionOrConstructorSymbolForClassChecking(symbol);
            }
        }

        Node? body = NodeAccessors.Body(node);
        CheckClassMemberSourceElement(body);
        CheckAllCodePathsInNonVoidFunctionReturnOrThrow(node, GetReturnTypeFromAnnotationForClassChecking(node));

        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is not null)
        {
            throw UnsupportedClassCheckingFeature("JSDoc full-signature method checking");
        }

        if (NodeAccessors.Type(node) is null)
        {
            // Report an implicit any error if there is no body, no explicit return type, and
            // the node is not a private method in an ambient context.
            if (BinderApi.NodeIsMissing(body) && !IsPrivateWithinAmbient(node))
            {
                ReportImplicitAnyForClassChecking(
                    node,
                    RequireInitializedType(AnyType, nameof(AnyType)),
                    WideningKind.Normal);
            }

            if ((functionFlags & FunctionFlags.Generator) != 0 && BinderApi.NodeIsPresent(body))
            {
                throw UnsupportedClassCheckingFeature("generator return-type body inference");
            }
        }
    }

    /// <summary>
    /// Ports upstream <c>checkSignatureDeclaration</c> for class members while
    /// preparing class references and supporting untyped identifier parameters.
    /// </summary>
    private void CheckClassSignatureDeclarationForClassChecking(Node node)
    {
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
                if (Program is null)
                {
                    throw UnsupportedClassCheckingFeature("async generator emit-helper checking");
                }

                CheckExternalEmitHelpers(node, ExternalEmitHelpers.AsyncGeneratorIncludes);
            }

            if ((functionFlags & FunctionFlags.AsyncGenerator) == FunctionFlags.Async &&
                LanguageVersion < ScriptTarget.ES2017)
            {
                if (Program is null)
                {
                    throw UnsupportedClassCheckingFeature("async function emit-helper checking");
                }

                CheckExternalEmitHelpers(node, ExternalEmitHelpers.Awaiter);
            }
        }

        CheckTypeParameters(NodeAccessors.TypeParameters(node));

        if (NodeAccessors.FunctionLikeData(node)?.FullSignature is not null ||
            (node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            throw UnsupportedClassCheckingFeature("JSDoc method, constructor, or accessor checks");
        }

        Node[]? parameters = NodeAccessors.Parameters(node);
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                CheckClassSignatureParameterForClassChecking(parameters[index]);
            }
        }

        Node? returnTypeNode = NodeAccessors.Type(node);
        if (returnTypeNode is not null)
        {
            PrepareClassCheckingTypeNode(returnTypeNode);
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
                Type returnType = GetTypeFromTypeNodeForClassChecking(returnTypeNode);
                if (ReferenceEquals(returnType, RequireInitializedType(VoidType, nameof(VoidType))))
                {
                    _ = Error(returnTypeNode, DiagnosticMessages.AGeneratorCannotHaveAVoidTypeAnnotation);
                }
                else
                {
                    throw UnsupportedClassCheckingFeature(
                        "generator return-type instantiation assignability");
                }
            }
            else if ((functionFlags & FunctionFlags.AsyncGenerator) == FunctionFlags.Async)
            {
                throw UnsupportedClassCheckingFeature("async function return-type checking");
            }
        }

        if (!AstApi.IsIndexSignatureDeclaration(node))
        {
            RegisterForUnusedIdentifiersCheck(node);
        }
    }

    /// <summary>
    /// Ports upstream <c>checkParameter</c> for class-member parameters, reusing
    /// the shared variable-like parameter check and class-aware type preparation.
    /// </summary>
    private void CheckClassSignatureParameterForClassChecking(Node node)
    {
        if (node.Kind != Kind.Parameter)
        {
            throw new ArgumentException("Expected a ParameterDeclaration node.", nameof(node));
        }

        ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(node);
        _ = CheckGrammarModifiers(parameter);
        Node fn = GetContainingSignatureFunction(parameter)
            ?? throw new InvalidOperationException("Parameter declaration has no containing function-like node.");

        Node? name = parameter.Name;
        if (name is not null && AstApi.IsBindingPattern(name))
        {
            throw UnsupportedClassCheckingFeature("binding-pattern parameters");
        }

        if (name is not null && !AstApi.IsIdentifier(name))
        {
            throw UnsupportedClassCheckingFeature("non-identifier parameter names");
        }

        string? paramName = name is null ? null : NodeAccessors.Text(name);
        Node? typeNode = parameter.Type;
        if (typeNode is not null)
        {
            PrepareClassCheckingTypeNode(typeNode);
            CheckSignatureParameterLikeDeclaration(parameter);
        }
        else
        {
            CheckUntypedClassSignatureParameterForClassChecking(parameter, fn, name);
        }

        if (AstApi.HasSyntacticModifier(parameter, ModifierFlags.ParameterPropertyModifier))
        {
            if (CompilerOptions?.ErasableSyntaxOnly.IsTrue() == true &&
                !AstApi.IsInJSFile(parameter))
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

        if (paramName is "this" or "new")
        {
            Node[]? fnParameters = NodeAccessors.Parameters(fn);
            if (fnParameters is not { Length: > 0 } || !ReferenceEquals(fnParameters[0], parameter))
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
                _ = Error(parameter, DiagnosticMessages.AConstructorCannotHaveAThisParameter);
            }

            if (AstApi.IsArrowFunction(fn))
            {
                _ = Error(parameter, DiagnosticMessages.AnArrowFunctionCannotHaveAThisParameter);
            }

            if (fn.Kind is Kind.GetAccessor or Kind.SetAccessor)
            {
                _ = Error(
                    parameter,
                    DiagnosticMessages.XGetAndSetAccessorsCannotDeclareThisParameters);
            }
        }

        if (IsRestParameter(parameter) && name is not null)
        {
            Symbol parameterSymbol = GetSymbolOfDeclaration(parameter)
                ?? throw new InvalidOperationException("Bound rest parameter declaration has no symbol.");
            Type parameterType = GetReducedType(GetTypeOfSymbol(parameterSymbol));
            Type readonlyArrayType = RequireInitializedType(
                AnyReadonlyArrayType,
                nameof(AnyReadonlyArrayType));
            if (!IsTypeAssignableTo(parameterType, readonlyArrayType))
            {
                _ = Error(parameter, DiagnosticMessages.ARestParameterMustBeOfAnArrayType);
            }
        }
    }

    /// <summary>Ports the implicit-any untyped-parameter route of <c>checkVariableLikeDeclaration</c>.</summary>
    private void CheckUntypedClassSignatureParameterForClassChecking(
        ParameterDeclaration parameter,
        Node containingFunction,
        Node? name)
    {
        if ((parameter.ModifierFlags() & ModifierFlags.Decorator) != 0)
        {
            throw UnsupportedClassCheckingFeature("parameter decorators");
        }

        if (name is null)
        {
            return;
        }

        if (parameter.Initializer is not null &&
            !BinderApi.NodeIsPresent(NodeAccessors.Body(containingFunction)))
        {
            _ = Error(
                parameter,
                DiagnosticMessages.AParameterInitializerIsOnlyAllowedInAFunctionOrConstructorImplementation);
            return;
        }

        string parameterName = BinderApi.DeclarationNameToString(name);
        if (IsRestParameter(parameter))
        {
            ErrorOrSuggestion(
                NoImplicitAny,
                parameter,
                NoImplicitAny
                    ? DiagnosticMessages.RestParameter0ImplicitlyHasAnAnyType
                    : DiagnosticMessages.RestParameter0ImplicitlyHasAnAnyTypeButABetterTypeMayBeInferredFromUsage,
                parameterName);
        }
        else
        {
            ErrorOrSuggestion(
                NoImplicitAny,
                parameter,
                NoImplicitAny
                    ? DiagnosticMessages.Parameter0ImplicitlyHasAn1Type
                    : DiagnosticMessages.Parameter0ImplicitlyHasAn1TypeButABetterTypeMayBeInferredFromUsage,
                parameterName,
                "any");
        }

        Symbol symbol = GetSymbolOfDeclaration(parameter)
            ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
        Type anyType = RequireInitializedType(AnyType, nameof(AnyType));
        ValueSymbolLinks.Get(symbol).ResolvedType = anyType;
        Node? firstDeclaration = symbol.ValueDeclaration();
        if (ReferenceEquals(parameter, firstDeclaration))
        {
            if (parameter.Initializer is not null)
            {
                Type initializerType = CheckExpressionCached(parameter.Initializer);
                _ = CheckTypeAssignableToAndOptionallyElaborate(
                    initializerType,
                    anyType,
                    parameter,
                    parameter.Initializer,
                    headMessage: null,
                    diagnosticOutput: null);
            }
        }
        else
        {
            throw UnsupportedClassCheckingFeature("secondary untyped parameter declaration checking");
        }

        CheckExportsOnMergedDeclarations(parameter);
        CheckCollisionsForDeclarationName(parameter, name);
    }

    private static bool IsNonBindingPatternNameForClassChecking(Node node) =>
        NodeAccessors.Name(node) is not { } name || !AstApi.IsBindingPattern(name);

    /// <summary>Ports upstream <c>getSignatureFromDeclaration</c> for property-flavored parameters.</summary>
    private void EnsureClassSignatureForClassChecking(Node declaration)
    {
        SignatureLinks links = SignatureLinks.Get(declaration);
        if (links.ResolvedSignature is not null)
        {
            return;
        }

        Node[]? parameterDeclarations = NodeAccessors.Parameters(declaration);
        if (parameterDeclarations is null)
        {
            return;
        }

        bool hasPropertyFlavoredParameter = false;
        for (int index = 0; index < parameterDeclarations.Length; index++)
        {
            Node param = parameterDeclarations[index];
            Symbol? paramSymbol = GetSymbolOfDeclaration(param);
            if (paramSymbol is not null &&
                (paramSymbol.Flags() & SymbolFlags.Property) != 0 &&
                IsNonBindingPatternNameForClassChecking(param))
            {
                hasPropertyFlavoredParameter = true;
                break;
            }
        }

        if (!hasPropertyFlavoredParameter)
        {
            return;
        }

        if (AstApi.IsInJSFile(declaration))
        {
            throw UnsupportedClassCheckingFeature("JavaScript parameter-property signatures");
        }

        List<Symbol>? parameters = null;
        SignatureFlags flags = SignatureFlags.None;
        Symbol? thisParameter = null;
        int minArgumentCount = 0;
        bool hasThisParameter = false;
        Node? iife = BinderApi.GetImmediatelyInvokedFunctionExpression(declaration);
        for (int index = 0; index < parameterDeclarations.Length; index++)
        {
            Node param = parameterDeclarations[index];
            Symbol paramSymbol = GetSymbolOfDeclaration(param)
                ?? throw new InvalidOperationException("Bound parameter declaration has no symbol.");
            Node? typeNode = NodeAccessors.Type(param);

            // Include the parameter symbol instead of the property symbol in the signature.
            if ((paramSymbol.Flags() & SymbolFlags.Property) != 0 &&
                IsNonBindingPatternNameForClassChecking(param))
            {
                Symbol? resolvedSymbol = ResolveName(
                    param,
                    paramSymbol.Name(),
                    SymbolFlags.Value,
                    nameNotFoundMessage: null,
                    isUse: false,
                    excludeGlobals: false);
                if (resolvedSymbol is not null)
                {
                    paramSymbol = resolvedSymbol;
                }
            }

            if (index == 0 && paramSymbol.Name() == AstApi.InternalSymbolNameThis)
            {
                hasThisParameter = true;
                thisParameter = GetSymbolOfDeclaration(param);
            }
            else
            {
                (parameters ??= []).Add(paramSymbol);
            }

            if (typeNode is not null && typeNode.Kind == Kind.LiteralType)
            {
                flags |= SignatureFlags.HasLiteralTypes;
            }

            int parameterCount = parameters?.Count ?? 0;
            bool isOptionalParameter =
                IsOptionalDeclaration(param) ||
                NodeAccessors.Initializer(param) is not null ||
                IsRestParameter(param) ||
                (iife is not null &&
                 parameterCount > (NodeAccessors.Arguments(iife)?.Length ?? 0) &&
                 typeNode is null);
            if (!isOptionalParameter)
            {
                minArgumentCount = parameterCount;
            }
        }

        if ((AstApi.IsGetAccessorDeclaration(declaration) ||
             AstApi.IsSetAccessorDeclaration(declaration)) &&
            HasBindableName(declaration) &&
            (!hasThisParameter || thisParameter is null))
        {
            Kind otherKind = AstApi.IsGetAccessorDeclaration(declaration)
                ? Kind.SetAccessor
                : Kind.GetAccessor;
            Symbol? declarationSymbol = GetSymbolOfDeclaration(declaration);
            Node? other = declarationSymbol is null
                ? null
                : AstApi.GetDeclarationOfKind(declarationSymbol, otherKind);
            if (other is not null)
            {
                thisParameter = GetAnnotatedAccessorThisParameter(other);
            }
        }

        Type[]? typeParameters;
        if (AstApi.IsConstructorDeclaration(declaration))
        {
            typeParameters = GetConstructorClassLocalTypeParameters(declaration);
        }
        else
        {
            typeParameters = GetTypeParametersFromDeclaration(declaration);
        }

        if (HasRestParameter(declaration))
        {
            flags |= SignatureFlags.HasRestParameter;
        }

        if (AstApi.IsConstructorTypeNode(declaration) ||
            AstApi.IsConstructorDeclaration(declaration) ||
            AstApi.IsConstructSignatureDeclaration(declaration))
        {
            flags |= SignatureFlags.Construct;
        }

        if ((AstApi.IsConstructorTypeNode(declaration) &&
             AstApi.HasSyntacticModifier(declaration, ModifierFlags.Abstract)) ||
            (AstApi.IsConstructorDeclaration(declaration) &&
             declaration.Parent is not null &&
             AstApi.HasSyntacticModifier(declaration.Parent, ModifierFlags.Abstract)))
        {
            flags |= SignatureFlags.Abstract;
        }

        links.ResolvedSignature = NewSignature(
            flags,
            declaration,
            typeParameters,
            thisParameter,
            parameters?.ToArray(),
            null,
            null,
            minArgumentCount);
    }

    /// <summary>Wraps shared signature lookup after parameter-property signature preparation.</summary>
    private Signature GetClassSignatureForClassChecking(Node declaration)
    {
        EnsureClassSignatureForClassChecking(declaration);
        Signature signature = GetSignatureFromDeclaration(declaration);
        if (signature.ResolvedReturnType is null && AstApi.IsConstructorDeclaration(declaration))
        {
            signature.ResolvedReturnType = GetReturnTypeFromAnnotationForClassChecking(declaration);
        }

        return signature;
    }

    /// <summary>Returns declarations for a class member symbol after signature preparation.</summary>
    private Signature[]? GetClassSignaturesOfSymbolForClassChecking(Symbol? symbol)
    {
        if (symbol is not null && symbol.Declarations() is { } declarations)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsFunctionLikeKind(declarations[index].Kind))
                {
                    EnsureClassSignatureForClassChecking(declarations[index]);
                }
            }
        }

        Signature[]? signatures = GetSignaturesOfSymbol(symbol);
        if (signatures is not null)
        {
            for (int index = 0; index < signatures.Length; index++)
            {
                Signature signature = signatures[index];
                if (signature.ResolvedReturnType is null &&
                    signature.Declaration() is { } declaration &&
                    AstApi.IsConstructorDeclaration(declaration))
                {
                    signature.ResolvedReturnType = GetReturnTypeFromAnnotationForClassChecking(declaration);
                }
            }
        }

        return signatures;
    }

    /// <summary>
    /// Ports upstream <c>checkFunctionOrConstructorSymbol</c> for method and
    /// constructor declarations, preserving overload agreement and implementation
    /// compatibility checks.
    /// </summary>
    private void CheckClassFunctionOrConstructorSymbolForClassChecking(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        if (_classFunctionOrConstructorChecked.Add(symbol))
        {
            CheckClassFunctionOrConstructorSymbolWorkerForClassChecking(symbol);
        }
    }

    /// <summary>Ports upstream <c>checkFunctionOrConstructorSymbolWorker</c> for class members.</summary>
    private void CheckClassFunctionOrConstructorSymbolWorkerForClassChecking(Symbol symbol)
    {
        const ModifierFlags FlagsToCheck =
            ModifierFlags.Export |
            ModifierFlags.Ambient |
            ModifierFlags.Private |
            ModifierFlags.Protected |
            ModifierFlags.Abstract;

        ModifierFlags someNodeFlags = ModifierFlags.None;
        ModifierFlags allNodeFlags = FlagsToCheck;
        bool someHaveQuestionToken = false;
        bool allHaveQuestionToken = true;
        bool hasOverloads = false;
        Node? bodyDeclaration = null;
        Node? lastSeenNonAmbientDeclaration = null;
        Node? previousDeclaration = null;
        Node[] declarations = symbol.Declarations() ?? [];
        bool isConstructor = (symbol.Flags() & SymbolFlags.Constructor) != 0;
        bool duplicateFunctionDeclaration = false;
        bool multipleConstructorImplementation = false;
        bool hasNonAmbientClass = false;
        var functionDeclarations = new List<Node>(declarations.Length);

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
                FlagsToCheck);
            var groups = new Dictionary<SourceFile, List<Node>>(ReferenceEqualityComparer.Instance);
            for (int index = 0; index < overloads.Length; index++)
            {
                SourceFile sourceFile = AstApi.GetSourceFileOfNode(overloads[index])
                    ?? throw new InvalidOperationException("Class overload has no source file.");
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
                    FlagsToCheck);
                for (int index = 0; index < overloadsInFile.Count; index++)
                {
                    Node overload = overloadsInFile[index];
                    ModifierFlags effectiveFlags = GetEffectiveDeclarationFlags(overload, FlagsToCheck);
                    ModifierFlags deviation = effectiveFlags ^ canonicalFlags;
                    ModifierFlags deviationInFile = effectiveFlags ^ canonicalFlagsForFile;
                    if ((deviationInFile & ModifierFlags.Export) != 0)
                    {
                        _ = Error(
                            AstApi.GetNameOfDeclaration(overload),
                            DiagnosticMessages.OverloadSignaturesMustAllBeExportedOrNonExported);
                    }
                    else if ((deviationInFile & ModifierFlags.Ambient) != 0)
                    {
                        _ = Error(
                            AstApi.GetNameOfDeclaration(overload),
                            DiagnosticMessages.OverloadSignaturesMustAllBeAmbientOrNonAmbient);
                    }
                    else if ((deviation & (ModifierFlags.Private | ModifierFlags.Protected)) != 0)
                    {
                        _ = Error(
                            AstApi.GetNameOfDeclaration(overload) ?? overload,
                            DiagnosticMessages.OverloadSignaturesMustAllBePublicPrivateOrProtected);
                    }
                    else if ((deviation & ModifierFlags.Abstract) != 0)
                    {
                        _ = Error(
                            AstApi.GetNameOfDeclaration(overload),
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
                        AstApi.GetNameOfDeclaration(overload),
                        DiagnosticMessages.OverloadSignaturesMustAllBeOptionalOrRequired);
                }
            }
        }

        void ReportImplementationExpectedError(Node declaration)
        {
            Node? name = NodeAccessors.Name(declaration);
            if (name is not null && BinderApi.NodeIsMissing(name))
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
                bool sameName =
                    name is not null &&
                    subsequentName is not null &&
                    ((AstApi.IsPrivateIdentifier(name) &&
                      AstApi.IsPrivateIdentifier(subsequentName) &&
                      NodeAccessors.Text(name) == NodeAccessors.Text(subsequentName)) ||
                     (AstApi.IsComputedPropertyName(name) &&
                      AstApi.IsComputedPropertyName(subsequentName) &&
                      IsTypeIdenticalTo(
                          CheckComputedPropertyName(name),
                          CheckComputedPropertyName(subsequentName))) ||
                     (AstApi.IsPropertyNameLiteral(name) &&
                      AstApi.IsPropertyNameLiteral(subsequentName) &&
                      NodeAccessors.Text(name) == NodeAccessors.Text(subsequentName)));
                if (sameName)
                {
                    bool reportError =
                        (AstApi.IsMethodDeclaration(declaration) ||
                         AstApi.IsMethodSignatureDeclaration(declaration)) &&
                        BinderApi.IsStatic(declaration) != BinderApi.IsStatic(subsequentNode);
                    if (reportError)
                    {
                        Message message = BinderApi.IsStatic(declaration)
                            ? DiagnosticMessages.FunctionOverloadMustBeStatic
                            : DiagnosticMessages.FunctionOverloadMustNotBeStatic;
                        _ = Error(errorNode, message);
                    }

                    return;
                }

                if (BinderApi.NodeIsPresent(NodeAccessors.Body(subsequentNode)) &&
                    !AstApi.HasSyntacticModifier(declaration, ModifierFlags.Abstract))
                {
                    _ = Error(
                        errorNode,
                        DiagnosticMessages.FunctionImplementationNameMustBe0,
                        BinderApi.DeclarationNameToString(name));
                    return;
                }
            }

            Node implementationNode = name ?? declaration;
            if (isConstructor)
            {
                _ = Error(implementationNode, DiagnosticMessages.ConstructorImplementationIsMissing);
            }
            else if (AstApi.HasSyntacticModifier(declaration, ModifierFlags.Abstract))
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
                 (AstApi.IsInterfaceDeclaration(parent) || AstApi.IsTypeLiteralNode(parent)));
            if (inAmbientContextOrInterface)
            {
                previousDeclaration = null;
            }

            if (AstApi.IsClassLike(declaration) && !inAmbientContext)
            {
                hasNonAmbientClass = true;
            }

            if (AstApi.IsFunctionDeclaration(declaration) ||
                AstApi.IsMethodDeclaration(declaration) ||
                AstApi.IsMethodSignatureDeclaration(declaration) ||
                AstApi.IsConstructorDeclaration(declaration))
            {
                functionDeclarations.Add(declaration);
                ModifierFlags currentNodeFlags = GetEffectiveDeclarationFlags(declaration, FlagsToCheck);
                someNodeFlags |= currentNodeFlags;
                allNodeFlags &= currentNodeFlags;
                someHaveQuestionToken = someHaveQuestionToken || IsOptionalDeclaration(declaration);
                allHaveQuestionToken = allHaveQuestionToken && IsOptionalDeclaration(declaration);
                Node? body = NodeAccessors.Body(declaration);
                bool bodyIsPresent = BinderApi.NodeIsPresent(body);
                if (bodyIsPresent && bodyDeclaration is not null)
                {
                    if (isConstructor)
                    {
                        multipleConstructorImplementation = true;
                    }
                    else
                    {
                        duplicateFunctionDeclaration = true;
                    }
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
        }

        if (multipleConstructorImplementation)
        {
            for (int index = 0; index < functionDeclarations.Count; index++)
            {
                _ = Error(
                    functionDeclarations[index],
                    DiagnosticMessages.MultipleConstructorImplementationsAreNotAllowed);
            }
        }

        if (duplicateFunctionDeclaration)
        {
            for (int index = 0; index < functionDeclarations.Count; index++)
            {
                Node declaration = functionDeclarations[index];
                _ = Error(
                    AstApi.GetNameOfDeclaration(declaration) ?? declaration,
                    DiagnosticMessages.DuplicateFunctionImplementation);
            }
        }

        if (hasNonAmbientClass &&
            !isConstructor &&
            (symbol.Flags() & SymbolFlags.Function) != 0 &&
            declarations.Length != 0)
        {
            var relatedDiagnostics = new List<Diagnostic>();
            for (int index = 0; index < declarations.Length; index++)
            {
                if (AstApi.IsClassDeclaration(declarations[index]))
                {
                    relatedDiagnostics.Add(CreateDiagnosticForNode(
                        declarations[index],
                        DiagnosticMessages.ConsiderAddingADeclareModifierToThisClass));
                }
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                Message? diagnostic = null;
                switch (declaration.Kind)
                {
                    case Kind.ClassDeclaration:
                        diagnostic = DiagnosticMessages.ClassDeclarationCannotImplementOverloadListFor0;
                        break;
                    case Kind.FunctionDeclaration:
                        diagnostic = DiagnosticMessages.FunctionWithBodiesCanOnlyMergeWithClassesThatAreAmbient;
                        break;
                }

                if (diagnostic is not null)
                {
                    Diagnostic error = Error(
                        AstApi.GetNameOfDeclaration(declaration) ?? declaration,
                        diagnostic,
                        symbol.Name());
                    for (int relatedIndex = 0; relatedIndex < relatedDiagnostics.Count; relatedIndex++)
                    {
                        error.AddRelatedInfo(relatedDiagnostics[relatedIndex]);
                    }
                }
            }
        }

        if (lastSeenNonAmbientDeclaration is not null &&
            NodeAccessors.Body(lastSeenNonAmbientDeclaration) is null &&
            !AstApi.HasSyntacticModifier(lastSeenNonAmbientDeclaration, ModifierFlags.Abstract) &&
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

        Signature[]? signatures = GetClassSignaturesOfSymbolForClassChecking(symbol);
        Signature bodySignature = GetClassSignatureForClassChecking(bodyDeclaration);
        if (signatures is not null)
        {
            for (int index = 0; index < signatures.Length; index++)
            {
                Signature signature = signatures[index];
                if (!IsImplementationCompatibleWithOverloadForClassChecking(bodySignature, signature))
                {
                    Node? declaration = signature.Declaration();
                    Diagnostic diagnostic = Error(
                        declaration,
                        DiagnosticMessages.ThisOverloadSignatureIsNotCompatibleWithItsImplementationSignature);
                    _ = diagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                        bodyDeclaration,
                        DiagnosticMessages.TheImplementationSignatureIsDeclaredHere));
                    break;
                }
            }
        }
    }

    /// <summary>Ports upstream <c>isImplementationCompatibleWithOverload</c> with class-aware relations.</summary>
    private bool IsImplementationCompatibleWithOverloadForClassChecking(
        Signature implementation,
        Signature overload)
    {
        Signature erasedSource = GetErasedSignature(implementation);
        Signature erasedTarget = GetErasedSignature(overload);
        Type sourceReturnType = GetReturnTypeOfSignature(erasedSource);
        Type targetReturnType = GetReturnTypeOfSignature(erasedTarget);
        if (ReferenceEquals(targetReturnType, RequireInitializedType(VoidType, nameof(VoidType))) ||
            IsTypeAssignableToForClassChecking(targetReturnType, sourceReturnType) ||
            IsTypeAssignableToForClassChecking(sourceReturnType, targetReturnType))
        {
            return CompareSignaturesRelated(
                erasedSource,
                erasedTarget,
                SignatureCheckMode.IgnoreReturnTypes,
                reportErrors: false,
                errorReporter: null,
                compareTypes: (source, target, _) =>
                    IsTypeAssignableToForClassChecking(source, target)
                        ? Ternary.True
                        : Ternary.False,
                reportUnreliableMarkers: null) != Ternary.False;
        }

        return false;
    }

    /// <summary>Ports upstream <c>getTypeOfAccessors</c> for class accessor symbols.</summary>
    private Type GetTypeOfAccessorsForClassChecking(Symbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            try
            {
                Node? getter = AstApi.GetDeclarationOfKind(symbol, Kind.GetAccessor);
                Node? setter = AstApi.GetDeclarationOfKind(symbol, Kind.SetAccessor);
                Node? accessor = FindAutoAccessorDeclarationForClassChecking(symbol);
                Type? type = GetAnnotatedAccessorTypeForClassChecking(getter);
                if (type is null)
                {
                    type = GetAnnotatedAccessorTypeForClassChecking(setter);
                }

                if (type is null && accessor is not null)
                {
                    throw UnsupportedClassCheckingFeature("auto-accessor property type resolution");
                }

                if (type is null && getter is not null && NodeAccessors.Body(getter) is not null)
                {
                    type = GetReturnTypeFromBody(getter, CheckMode.Normal);
                }

                if (type is null && accessor is not null)
                {
                    throw UnsupportedClassCheckingFeature("auto-accessor property type resolution");
                }

                if (type is null)
                {
                    if (setter is not null && !IsPrivateWithinAmbient(setter))
                    {
                        ErrorOrSuggestion(
                            NoImplicitAny,
                            setter,
                            DiagnosticMessages.Property0ImplicitlyHasTypeAnyBecauseItsSetAccessorLacksAParameterTypeAnnotation,
                            SymbolToString(symbol));
                    }
                    else if (getter is not null && !IsPrivateWithinAmbient(getter))
                    {
                        ErrorOrSuggestion(
                            NoImplicitAny,
                            getter,
                            DiagnosticMessages.Property0ImplicitlyHasTypeAnyBecauseItsGetAccessorLacksAReturnTypeAnnotation,
                            SymbolToString(symbol));
                    }
                    else if (accessor is not null && !IsPrivateWithinAmbient(accessor))
                    {
                        ErrorOrSuggestion(
                            NoImplicitAny,
                            accessor,
                            DiagnosticMessages.Member0ImplicitlyHasAn1Type,
                            SymbolToString(symbol),
                            "any");
                    }

                    type = RequireInitializedType(AnyType, nameof(AnyType));
                }

                if (!PopTypeResolution())
                {
                    if (GetAnnotatedAccessorTypeNodeForClassChecking(getter) is not null)
                    {
                        _ = Error(
                            getter,
                            DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnTypeAnnotation,
                            SymbolToString(symbol));
                    }
                    else if (GetAnnotatedAccessorTypeNodeForClassChecking(setter) is not null)
                    {
                        _ = Error(
                            setter,
                            DiagnosticMessages.X0IsReferencedDirectlyOrIndirectlyInItsOwnTypeAnnotation,
                            SymbolToString(symbol));
                    }
                    else if (GetAnnotatedAccessorTypeNodeForClassChecking(accessor) is not null)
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

                links.ResolvedType ??= type;
            }
            catch
            {
                PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
                throw;
            }
        }

        return links.ResolvedType
            ?? throw new InvalidOperationException("Accessor symbol type resolved to null.");
    }

    private static Node? FindAutoAccessorDeclarationForClassChecking(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (BinderApi.IsAutoAccessorPropertyDeclaration(declarations[index]))
                {
                    return declarations[index];
                }
            }
        }

        return null;
    }

    private Type? GetAnnotatedAccessorTypeForClassChecking(Node? accessor)
    {
        Node? typeNode = GetAnnotatedAccessorTypeNodeForClassChecking(accessor);
        if (typeNode is null)
        {
            return null;
        }

        PrepareClassCheckingTypeNode(typeNode);
        return GetTypeFromTypeNode(typeNode);
    }

    private static Node? GetAnnotatedAccessorTypeNodeForClassChecking(Node? accessor)
    {
        if (accessor is null)
        {
            return null;
        }

        return accessor.Kind switch
        {
            Kind.GetAccessor or Kind.PropertyDeclaration => NodeAccessors.Type(accessor),
            Kind.SetAccessor => GetEffectiveSetAccessorTypeAnnotationNodeForClassChecking(accessor),
            _ => null,
        };
    }

    private static Node? GetEffectiveSetAccessorTypeAnnotationNodeForClassChecking(Node node)
    {
        Node? parameter = GetSetAccessorValueParameter(node);
        return parameter is null ? null : NodeAccessors.Type(parameter);
    }

    /// <summary>Converts <c>getReturnTypeFromAnnotation</c> for constructors, accessors, and methods.</summary>
    private Type? GetReturnTypeFromAnnotationForClassChecking(Node declaration)
    {
        if (AstApi.IsConstructorDeclaration(declaration))
        {
            Node? containingClass = declaration.Parent
                ?? throw new InvalidOperationException("Constructor declaration has no containing class.");
            Symbol classSymbol = GetSymbolOfDeclaration(containingClass)
                ?? throw new InvalidOperationException("Containing class declaration has no symbol.");
            return GetDeclaredTypeOfClass(classSymbol);
        }

        Node? returnTypeNode = NodeAccessors.Type(declaration);
        if (returnTypeNode is not null)
        {
            PrepareClassCheckingTypeNode(returnTypeNode);
            return GetTypeFromTypeNodeForClassChecking(returnTypeNode);
        }

        if (AstApi.IsGetAccessorDeclaration(declaration) && HasBindableName(declaration))
        {
            Symbol? symbol = GetSymbolOfDeclaration(declaration);
            Node? setter = symbol is null ? null : AstApi.GetDeclarationOfKind(symbol, Kind.SetAccessor);
            return GetAnnotatedAccessorTypeForClassChecking(setter);
        }

        if (NodeAccessors.FunctionLikeData(declaration)?.FullSignature is not null)
        {
            throw UnsupportedClassCheckingFeature("JSDoc full-signature return type resolution");
        }

        return null;
    }

    /// <summary>Resolves the return type used by class-member return statements.</summary>
    private Type GetReturnTypeOfSignatureForClassChecking(Node container)
    {
        if (AstApi.IsConstructorDeclaration(container))
        {
            return GetReturnTypeFromAnnotationForClassChecking(container)!;
        }

        if (AstApi.IsGetAccessorDeclaration(container) || AstApi.IsSetAccessorDeclaration(container))
        {
            if (AstApi.IsSetAccessorDeclaration(container))
            {
                return RequireInitializedType(VoidType, nameof(VoidType));
            }

            Symbol symbol = GetSymbolOfDeclaration(container)
                ?? throw new InvalidOperationException("Bound accessor declaration has no symbol.");
            return GetTypeOfAccessorsForClassChecking(symbol);
        }

        Type? annotated = GetReturnTypeFromAnnotationForClassChecking(container);
        if (annotated is not null)
        {
            return annotated;
        }

        Signature signature = GetClassSignatureForClassChecking(container);
        if (signature.ResolvedReturnType is not null)
        {
            return signature.ResolvedReturnType;
        }

        Node? body = NodeAccessors.Body(container);
        if (body is not null && BinderApi.NodeIsPresent(body))
        {
            Type inferred = GetReturnTypeFromBody(container, CheckMode.Normal);
            signature.ResolvedReturnType = inferred;
            return inferred;
        }

        return RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Ports upstream <c>checkReturnStatement</c> for class-member containers.</summary>
    private void CheckReturnStatementForClassChecking(Node node)
    {
        if (node is not ReturnStatement statement)
        {
            throw new ArgumentException("Expected a ReturnStatement node.", nameof(node));
        }

        Node? expression = statement.Expression;
        Type expressionType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        if (expression is not null)
        {
            expressionType = CheckExpressionCached(expression);
        }

        if (CheckGrammarStatementInAmbientContextForSlice(statement))
        {
            return;
        }

        Node? container = GetContainingFunctionForReturn(statement);
        if (container is not null && AstApi.IsClassStaticBlockDeclaration(container))
        {
            _ = GrammarErrorOnFirstToken(
                statement,
                DiagnosticMessages.AReturnStatementCannotBeUsedInsideAClassStaticBlock);
            return;
        }

        if (container is null)
        {
            _ = GrammarErrorOnFirstToken(
                statement,
                DiagnosticMessages.AReturnStatementCanOnlyBeUsedWithinAFunctionBody);
            return;
        }

        Type returnType = GetReturnTypeOfSignatureForClassChecking(container);
        FunctionFlags functionFlags = GetFunctionFlags(container);
        if (StrictNullChecks || expression is not null || (returnType.Flags() & TypeFlags.Never) != 0)
        {
            if (AstApi.IsSetAccessorDeclaration(container))
            {
                if (expression is not null)
                {
                    _ = Error(statement, DiagnosticMessages.SettersCannotReturnAValue);
                }
            }
            else if (AstApi.IsConstructorDeclaration(container))
            {
                if (expression is not null &&
                    !CheckTypeAssignableToAndOptionallyElaborate(
                        expressionType,
                        returnType,
                        statement,
                        expression,
                        headMessage: null,
                        diagnosticOutput: null))
                {
                    _ = Error(
                        statement,
                        DiagnosticMessages.ReturnTypeOfConstructorSignatureMustBeAssignableToTheInstanceTypeOfTheClass);
                }
            }
            else if (GetReturnTypeFromAnnotationForClassChecking(container) is not null)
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
        else if (!AstApi.IsConstructorDeclaration(container) &&
                 CompilerOptions is not null &&
                 CompilerOptions.NoImplicitReturns.IsTrue() &&
                 !IsUnwrappedReturnTypeUndefinedVoidOrAny(container, returnType))
        {
            _ = Error(statement, DiagnosticMessages.NotAllCodePathsReturnAValue);
        }
    }

    /// <summary>Ports the supported statement dispatch of <c>checkSourceElement</c> inside class member bodies.</summary>
    private void CheckClassMemberSourceElement(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Block:
            {
                _ = CheckGrammarStatementInAmbientContextForSlice(node);
                CheckClassMemberSourceElements(NodeAccessors.Statements(node));
                return;
            }

            case Kind.EmptyStatement:
                _ = CheckGrammarStatementInAmbientContextForSlice(node);
                return;

            case Kind.ExpressionStatement:
                CheckExpressionStatement(node);
                return;

            case Kind.ReturnStatement:
                CheckReturnStatementForClassChecking(node);
                return;

            case Kind.IfStatement:
                CheckIfStatementForClassChecking(node);
                return;

            case Kind.VariableStatement:
                CheckVariableStatement(node);
                return;

            default:
                throw UnsupportedClassCheckingFeature(
                    "class member statement kind '" + node.KindString() + "'");
        }
    }

    private void CheckClassMemberSourceElements(Node[]? nodes)
    {
        if (nodes is null)
        {
            return;
        }

        for (int index = 0; index < nodes.Length; index++)
        {
            CheckClassMemberSourceElement(nodes[index]);
        }
    }

    /// <summary>Ports upstream <c>checkIfStatement</c> while routing branches through the class-aware traversal.</summary>
    private void CheckIfStatementForClassChecking(Node node)
    {
        if (node is not IfStatement statement)
        {
            throw new ArgumentException("Expected an IfStatement node.", nameof(node));
        }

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
        CheckClassMemberSourceElement(thenStatement);
        if (AstApi.IsEmptyStatement(thenStatement))
        {
            _ = Error(
                thenStatement,
                DiagnosticMessages.TheBodyOfAnIfStatementCannotBeTheEmptyStatement);
        }

        CheckClassMemberSourceElement(statement.ElseStatement);
    }

    /// <summary>Ports upstream <c>findFirstSuperCall</c>.</summary>
    private static Node? FindFirstSuperCallForClassChecking(Node node)
    {
        Node? superCall = null;
        bool Visit(Node current)
        {
            if (IsSuperCallForClassChecking(current))
            {
                superCall = current;
                return true;
            }

            if (AstApi.IsFunctionLikeKind(current.Kind))
            {
                return false;
            }

            return current.ForEachChild(Visit);
        }

        Visit(node);
        return superCall;
    }

    private static bool IsSuperCallForClassChecking(Node node) =>
        AstApi.IsCallExpression(node) &&
        NodeAccessors.Expression(node) is { Kind: Kind.SuperKeyword };

    private static bool IsInstancePropertyWithInitializerOrPrivateIdentifierProperty(Node node) =>
        AstApi.IsPrivateIdentifierClassElementDeclaration(node) ||
        (AstApi.IsPropertyDeclaration(node) &&
         !BinderApi.IsStatic(node) &&
         NodeAccessors.Initializer(node) is not null);

    /// <summary>Ports upstream <c>superCallIsRootLevelInConstructor</c>.</summary>
    private static bool SuperCallIsRootLevelInConstructorForClassChecking(Node superCall, Node body)
    {
        Node? superCallParent = superCall.Parent;
        while (superCallParent is not null && superCallParent.Kind == Kind.ParenthesizedExpression)
        {
            superCallParent = superCallParent.Parent;
        }

        return superCallParent is not null &&
               AstApi.IsExpressionStatement(superCallParent) &&
               ReferenceEquals(superCallParent.Parent, body);
    }

    /// <summary>Ports upstream <c>nodeImmediatelyReferencesSuperOrThis</c>.</summary>
    private static bool NodeImmediatelyReferencesSuperOrThisForClassChecking(Node node)
    {
        switch (node.Kind)
        {
            case Kind.SuperKeyword:
            case Kind.ThisKeyword:
                return true;

            case Kind.ArrowFunction:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.PropertyDeclaration:
                return false;

            case Kind.Block:
                if (node.Parent is not null &&
                    node.Parent.Kind is Kind.Constructor or Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor)
                {
                    return false;
                }

                break;
        }

        return node.ForEachChild(NodeImmediatelyReferencesSuperOrThisForClassChecking);
    }

    /// <summary>Ports upstream <c>classDeclarationExtendsNull</c>.</summary>
    private bool ClassDeclarationExtendsNullForClassChecking(Node classDecl)
    {
        Symbol? classSymbol = GetSymbolOfDeclaration(classDecl);
        if (classSymbol is null)
        {
            return false;
        }

        Type classInstanceType = GetDeclaredTypeOfClass(classSymbol);
        Type baseConstructorType = GetBaseConstructorTypeOfClass(classInstanceType);
        return ReferenceEquals(
            baseConstructorType,
            RequireInitializedType(NullWideningType, nameof(NullWideningType)));
    }

    /// <summary>Ports upstream <c>isPrivateWithinAmbient</c>.</summary>
    private static bool IsPrivateWithinAmbient(Node node) =>
        (AstApi.HasSyntacticModifier(node, ModifierFlags.Private) ||
         AstApi.IsPrivateIdentifierClassElementDeclaration(node)) &&
        (node.Flags & NodeFlags.Ambient) != 0;

    /// <summary>Ports upstream <c>reportImplicitAny</c> for function-like class members.</summary>
    private void ReportImplicitAnyForClassChecking(Node declaration, Type type, WideningKind wideningKind)
    {
        if (AstApi.IsInJSFile(declaration))
        {
            throw UnsupportedClassCheckingFeature("JavaScript implicit-any reporting");
        }

        string typeAsString = TypeToStringForClassChecking(type);
        Node? name = AstApi.GetNameOfDeclaration(declaration);
        if (NoImplicitAny && name is null)
        {
            _ = Error(
                declaration,
                wideningKind == WideningKind.GeneratorYield
                    ? DiagnosticMessages.GeneratorImplicitlyHasYieldType0ConsiderSupplyingAReturnTypeAnnotation
                    : DiagnosticMessages.FunctionExpressionWhichLacksReturnTypeAnnotationImplicitlyHasAn0ReturnType,
                typeAsString);
            return;
        }

        if ((declaration.Flags & NodeFlags.Reparsed) != 0)
        {
            if (NoImplicitAny)
            {
                string declarationName = BinderApi.DeclarationNameToString(name);
                if (declarationName.Length != 0)
                {
                    _ = Error(
                        declaration,
                        DiagnosticMessages.X0WhichLacksReturnTypeAnnotationImplicitlyHasAn1ReturnType,
                        declarationName,
                        typeAsString);
                }
                else
                {
                    _ = Error(
                        declaration,
                        DiagnosticMessages.ThisOverloadImplicitlyReturnsTheType0BecauseItLacksAReturnTypeAnnotation,
                        typeAsString);
                }

                return;
            }
        }

        Message diagnostic;
        if (!NoImplicitAny)
        {
            diagnostic = DiagnosticMessages.X0ImplicitlyHasAn1ReturnTypeButABetterTypeMayBeInferredFromUsage;
        }
        else if (wideningKind == WideningKind.GeneratorYield)
        {
            diagnostic = DiagnosticMessages.X0WhichLacksReturnTypeAnnotationImplicitlyHasAn1YieldType;
        }
        else
        {
            diagnostic = DiagnosticMessages.X0WhichLacksReturnTypeAnnotationImplicitlyHasAn1ReturnType;
        }

        ErrorOrSuggestion(
            NoImplicitAny,
            declaration,
            diagnostic,
            BinderApi.DeclarationNameToString(name),
            typeAsString);
    }
}
