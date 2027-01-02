// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go
// (the NewExpression path of checkCallExpression, getResolvedSignature,
// resolveSignature, resolveNewExpression, getConstructorAccessibilityError,
// typeHasProtectedAccessibleBase, invocationErrorDetails, and invocationError).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects NewExpression checking and signature caching
// to the shared checker types, signature links, object-type signatures, relations,
// and diagnostics storage while preserving upstream branch order, return-type
// identity, and UTF-8 diagnostic ranges. Class-declaration construction, generic
// constructor instantiation, JS require/await recovery, and import-origin recovery
// remain explicit boundaries owned by their respective checker slices.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Signature? _silentNeverNewSignature;

    /// <summary>
    /// Production entry for NewExpression checking. Ports the NewExpression path of
    /// upstream <c>checkCallExpression</c>, including its signature resolution, call-
    /// signature fallback, TS2350/TS2679 diagnostics, and TS7009 result typing.
    /// </summary>
    internal Type CheckNewExpression(Node node, CheckMode checkMode)
    {
        NewExpression newExpression = RequireNewExpressionForNewSlice(node);
        _ = CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node));
        Signature signature = GetResolvedNewExpressionSignature(node, null, checkMode);
        if (ReferenceEquals(signature, GetResolvingSignature()))
        {
            return RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
        }

        CheckDeprecatedSignatureForInvocation(signature);
        if (newExpression.Expression?.Kind == Kind.SuperKeyword)
        {
            return RequireInitializedType(VoidType, nameof(VoidType));
        }

        Node? declaration = signature.DeclarationValue;
        if (declaration is not null &&
            !AstTools.IsConstructorDeclaration(declaration) &&
            !AstTools.IsConstructSignatureDeclaration(declaration) &&
            !AstTools.IsConstructorTypeNode(declaration))
        {
            if (NoImplicitAny)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.XNewExpressionWhoseTargetLacksAConstructSignatureImplicitlyHasAnAnyType);
            }

            return RequireInitializedType(AnyType, nameof(AnyType));
        }

        return GetReturnTypeOfSignature(signature);
    }

    /// <summary>
    /// Ports upstream <c>getResolvedSignature</c> for a NewExpression, preserving
    /// shared signature-link caching and candidate-output reruns.
    /// </summary>
    internal Signature GetResolvedNewExpressionSignature(
        Node node,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        _ = RequireNewExpressionForNewSlice(node);
        EnsureNoTypePredicateSentinel();
        SignatureLinks links = SignatureLinks.Get(node);
        Signature resolvingSignature = GetResolvingSignature();
        Signature? cached = links.ResolvedSignature;
        if (cached is not null &&
            !ReferenceEquals(cached, resolvingSignature) &&
            candidatesOutArray is null)
        {
            return cached;
        }

        int saveResolutionStart = _resolutionStart;
        if (cached is null)
        {
            _resolutionStart = _typeResolutions?.Count ?? 0;
        }

        links.ResolvedSignature = resolvingSignature;
        Signature result = ResolveNewExpression(node, candidatesOutArray, checkMode);
        _resolutionStart = saveResolutionStart;
        if (!ReferenceEquals(result, resolvingSignature))
        {
            if (!ReferenceEquals(links.ResolvedSignature, resolvingSignature))
            {
                result = links.ResolvedSignature!;
            }

            links.ResolvedSignature = result;
        }

        return result;
    }

    /// <summary>
    /// Ports upstream <c>resolveNewExpression</c> in source order: non-null target
    /// check, apparent type, any/error targets, construct signatures, call signatures,
    /// and the non-constructable target diagnostic.
    /// </summary>
    internal Signature ResolveNewExpression(
        Node node,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        NewExpression newExpression = RequireNewExpressionForNewSlice(node);
        Node callee = newExpression.Expression
            ?? throw new InvalidOperationException("New expression has no callee.");
        PrepareNewClassConstructSignaturesForCallee(callee);
        Type expressionType = CheckNonNullExpression(callee);
        if (ReferenceEquals(expressionType, SilentNeverType))
        {
            return GetSilentNeverNewSignature();
        }

        expressionType = GetApparentType(expressionType);
        if (IsErrorType(expressionType))
        {
            return ResolveErrorNewCall(node);
        }

        if (IsTypeAny(expressionType))
        {
            if ((NodeAccessors.TypeArguments(node)?.Length ?? 0) != 0)
            {
                _ = Error(node, DiagnosticMessages.UntypedFunctionCallsMayNotAcceptTypeArguments);
            }

            return ResolveUntypedNewCall(node);
        }

        PrepareNewClassConstructSignatures(expressionType);
        Signature[] constructSignatures = GetSignaturesOfType(expressionType, SignatureKind.Construct) ?? [];
        if (constructSignatures.Length != 0)
        {
            ConstructorAccessibilityErrorForNew? accessibilityError = GetConstructorAccessibilityErrorForNew(
                node,
                constructSignatures,
                ModifierFlags.NonPublicAccessibilityModifier);
            if (accessibilityError is not null)
            {
                if ((accessibilityError.Kind & ModifierFlags.Private) != 0)
                {
                    _ = Error(
                        node,
                        DiagnosticMessages.ConstructorOfClass0IsPrivateAndOnlyAccessibleWithinTheClassDeclaration,
                        TypeToString(accessibilityError.DeclaringClass));
                }

                if ((accessibilityError.Kind & ModifierFlags.Protected) != 0)
                {
                    _ = Error(
                        node,
                        DiagnosticMessages.ConstructorOfClass0IsProtectedAndOnlyAccessibleWithinTheClassDeclaration,
                        TypeToString(accessibilityError.DeclaringClass));
                }

                return ResolveErrorNewCall(node);
            }

            if (SomeSignature(
                    constructSignatures,
                    static signature => (signature.FlagsValue & SignatureFlags.Abstract) != 0))
            {
                _ = Error(node, DiagnosticMessages.CannotCreateAnInstanceOfAnAbstractClass);
                return ResolveErrorNewCall(node);
            }

            if (expressionType.SymbolValue is { } symbol)
            {
                Node? valueDecl = GetClassLikeDeclarationOfSymbolForNew(symbol);
                if (valueDecl is not null &&
                    AstTools.HasSyntacticModifier(valueDecl, ModifierFlags.Abstract))
                {
                    _ = Error(node, DiagnosticMessages.CannotCreateAnInstanceOfAnAbstractClass);
                    return ResolveErrorNewCall(node);
                }
            }

            return ResolveNewCall(node, constructSignatures, candidatesOutArray, checkMode);
        }

        Signature[] callSignatures = GetSignaturesOfType(expressionType, SignatureKind.Call) ?? [];
        if (callSignatures.Length != 0)
        {
            Signature signature = ResolveNewCall(node, callSignatures, candidatesOutArray, checkMode);
            if (!NoImplicitAny)
            {
                if (signature.DeclarationValue is not null &&
                    !ReferenceEquals(
                        GetReturnTypeOfSignature(signature),
                        RequireInitializedType(VoidType, nameof(VoidType))))
                {
                    _ = Error(node, DiagnosticMessages.OnlyAVoidFunctionCanBeCalledWithTheNewKeyword);
                }

                if (ReferenceEquals(
                        GetThisTypeOfSignature(signature),
                        RequireInitializedType(VoidType, nameof(VoidType))))
                {
                    _ = Error(
                        node,
                        DiagnosticMessages.AFunctionThatIsCalledWithTheNewKeywordCannotHaveAThisTypeThatIsVoid);
                }
            }

            return signature;
        }

        InvocationErrorForNew(callee, expressionType, SignatureKind.Construct);
        return ResolveErrorNewCall(node);
    }

    /// <summary>
    /// Prepares property-flavored constructor parameters before a class construct
    /// signature is materialized directly from a new expression.
    /// </summary>
    private void PrepareNewClassConstructSignatures(Type type)
    {
        PrepareNewClassConstructSignatures(type.SymbolValue);
    }

    /// <summary>
    /// Prepares property-flavored constructor parameters before checking an
    /// identifier that directly names a class used as a new-expression target.
    /// </summary>
    private void PrepareNewClassConstructSignaturesForCallee(Node callee)
    {
        Node target = AstTools.SkipOuterExpressions(callee, OuterExpressionKinds.All);
        if (target.Kind != Kind.Identifier)
        {
            return;
        }

        Symbol resolved = GetResolvedSymbol(target);
        Symbol exported = GetExportSymbolOfValueSymbolIfExported(resolved) ?? resolved;
        PrepareNewClassConstructSignatures(GetMergedSymbol(exported) ?? exported);
    }

    private void PrepareNewClassConstructSignatures(Symbol? symbol)
    {
        if (symbol is null || (symbol.Flags() & SymbolFlags.Class) == 0)
        {
            return;
        }

        Symbol? constructorSymbol = symbol.Members()?.Get(AstTools.InternalSymbolNameConstructor);
        Node[]? declarations = constructorSymbol?.Declarations();
        if (declarations is null)
        {
            return;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstTools.IsConstructorDeclaration(declarations[index]))
            {
                EnsureClassSignatureForClassChecking(declarations[index]);
            }
        }
    }

    /// <summary>Returns the cached silent-never signature used for deferred generic calls.</summary>
    private Signature GetSilentNeverNewSignature()
    {
        return _silentNeverNewSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(SilentNeverType, nameof(SilentNeverType)),
            null,
            0);
    }

    /// <summary>Ports the NewExpression arm of upstream <c>resolveUntypedCall</c>.</summary>
    private Signature ResolveUntypedNewCall(Node node)
    {
        Node[]? typeArguments = NodeAccessors.TypeArguments(node);
        if (typeArguments is not null)
        {
            CheckSourceElements(typeArguments);
        }

        Node[] arguments = NodeAccessors.Arguments(node) ?? [];
        for (int index = 0; index < arguments.Length; index++)
        {
            _ = CheckExpression(arguments[index]);
        }

        return GetAnyCallSignature();
    }

    /// <summary>Ports upstream <c>resolveErrorCall</c> for a NewExpression.</summary>
    private Signature ResolveErrorNewCall(Node node)
    {
        _ = ResolveUntypedNewCall(node);
        return GetUnknownCallSignature();
    }

    private sealed class ConstructorAccessibilityErrorForNew
    {
        internal ModifierFlags Kind;
        internal Type DeclaringClass = null!;
    }

    /// <summary>Ports upstream <c>getConstructorAccessibilityError</c>.</summary>
    private ConstructorAccessibilityErrorForNew? GetConstructorAccessibilityErrorForNew(
        Node node,
        Signature[] signatures,
        ModifierFlags modifiersMask)
    {
        for (int index = 0; index < signatures.Length; index++)
        {
            Signature signature = signatures[index];
            if (signature.DeclarationValue is not { } declaration)
            {
                continue;
            }

            ModifierFlags modifiers = NodeAccessors.ModifierFlags(declaration) & modifiersMask;
            if (modifiers == ModifierFlags.None ||
                !AstTools.IsConstructorDeclaration(declaration))
            {
                continue;
            }

            Symbol? declaringSymbol = declaration.Parent is { } declarationParent
                ? GetSymbolOfDeclaration(declarationParent)
                : null;
            Node? declaringClassDeclaration = GetClassLikeDeclarationOfSymbolForNew(declaringSymbol);
            if (!IsNodeWithinClassForNew(node, declaringClassDeclaration))
            {
                Node? containingClass = AstTools.GetContainingClass(node);
                if (containingClass is not null && (modifiers & ModifierFlags.Protected) != 0)
                {
                    Type containingType = GetTypeOfNodeForNew(containingClass);
                    if (declaringSymbol is not null &&
                        TypeHasProtectedAccessibleBaseForNew(declaringSymbol, containingType))
                    {
                        continue;
                    }
                }

                return new ConstructorAccessibilityErrorForNew
                {
                    Kind = modifiers,
                    DeclaringClass = declaringSymbol is null
                        ? RequireInitializedType(ErrorType, nameof(ErrorType))
                        : GetDeclaredTypeOfSymbol(declaringSymbol),
                };
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>typeHasProtectedAccessibleBase</c> through shared base-type lookup.</summary>
    private bool TypeHasProtectedAccessibleBaseForNew(Symbol target, Type type)
    {
        Type[] baseTypes = GetBaseTypes(GetTargetType(type)) ?? [];
        if (baseTypes.Length == 0)
        {
            return false;
        }

        Type firstBase = baseTypes[0];
        if ((firstBase.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = firstBase.Types() ?? [];
            (bool[] mixinFlags, _) = FindMixinsForNew(types);
            for (int index = 0; index < types.Length; index++)
            {
                Type intersectionMember = types[index];
                if (!mixinFlags[index] &&
                    (intersectionMember.ObjectFlags() & (ObjectFlags.Class | ObjectFlags.Interface)) != 0)
                {
                    if (ReferenceEquals(intersectionMember.SymbolValue, target) ||
                        TypeHasProtectedAccessibleBaseForNew(target, intersectionMember))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (ReferenceEquals(firstBase.SymbolValue, target))
        {
            return true;
        }

        return TypeHasProtectedAccessibleBaseForNew(target, firstBase);
    }

    /// <summary>Ports the mixin filtering used by protected-base accessibility.</summary>
    private (bool[] MixinFlags, int MixinCount) FindMixinsForNew(Type[] types)
    {
        var mixinFlags = new bool[types.Length];
        int constructorTypeCount = 0;
        int mixinCount = 0;
        int firstMixinIndex = -1;
        for (int index = 0; index < types.Length; index++)
        {
            mixinFlags[index] = IsMixinConstructorTypeForNew(types[index]);
            if ((GetSignaturesOfType(types[index], SignatureKind.Construct)?.Length ?? 0) != 0)
            {
                constructorTypeCount++;
            }

            if (mixinFlags[index])
            {
                if (firstMixinIndex < 0)
                {
                    firstMixinIndex = index;
                }

                mixinCount++;
            }
        }

        if (constructorTypeCount > 0 && constructorTypeCount == mixinCount && firstMixinIndex >= 0)
        {
            mixinFlags[firstMixinIndex] = false;
            mixinCount--;
        }

        return (mixinFlags, mixinCount);
    }

    private bool IsMixinConstructorTypeForNew(Type type)
    {
        Signature[] signatures = GetSignaturesOfType(type, SignatureKind.Construct) ?? [];
        if (signatures.Length == 1)
        {
            Signature signature = signatures[0];
            Symbol[]? parameters = signature.ParametersData;
            if ((signature.TypeParameters()?.Length ?? 0) == 0 &&
                parameters is { Length: 1 } &&
                (signature.FlagsValue & SignatureFlags.HasRestParameter) != 0)
            {
                Type parameterType = GetTypeOfParameter(parameters[0]);
                Type? elementType = GetElementTypeOfArrayType(parameterType);
                return IsTypeAny(parameterType) ||
                    (elementType is not null && ReferenceEquals(elementType, AnyType));
            }
        }

        return false;
    }

    /// <summary>Returns the first class-like declaration of a symbol, matching upstream.</summary>
    private static Node? GetClassLikeDeclarationOfSymbolForNew(Symbol? symbol)
    {
        Node[]? declarations = symbol?.Declarations();
        if (declarations is null)
        {
            return null;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            if (AstTools.IsClassLike(declarations[index]))
            {
                return declarations[index];
            }
        }

        return null;
    }

    /// <summary>Returns whether a node is enclosed by the supplied class declaration.</summary>
    private static bool IsNodeWithinClassForNew(Node node, Node? classDeclaration)
    {
        if (classDeclaration is null)
        {
            return false;
        }

        for (Node? containingClass = AstTools.GetContainingClass(node);
             containingClass is not null;
             containingClass = AstTools.GetContainingClass(containingClass))
        {
            if (ReferenceEquals(containingClass, classDeclaration))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves the declared type represented by a class-like node for protected-
    /// constructor access. Class type construction belongs to the class-checking slice.
    /// </summary>
    private Type GetTypeOfNodeForNew(Node node)
    {
        if (AstTools.IsClassLike(node))
        {
            Symbol symbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Class-like node has no symbol.");
            return GetDeclaredTypeOfSymbol(symbol);
        }

        throw new NotSupportedException(
            "Only class-like containing nodes are supported for protected-constructor access.");
    }

    /// <summary>Ports upstream <c>invocationError</c> for non-constructable new targets.</summary>
    private void InvocationErrorForNew(Node errorTarget, Type apparentType, SignatureKind kind)
    {
        Diagnostic diagnostic = InvocationErrorDetailsForNew(errorTarget, apparentType, kind);
        _ = AddDiagnostic(diagnostic);
    }

    /// <summary>Ports the non-Promise branches of upstream <c>invocationErrorDetails</c>.</summary>
    private Diagnostic InvocationErrorDetailsForNew(
        Node errorTarget,
        Type apparentType,
        SignatureKind kind)
    {
        bool isCall = kind == SignatureKind.Call;
        Node target = errorTarget;
        if (AstTools.IsPropertyAccessExpression(errorTarget) &&
            errorTarget.Parent?.Kind == Kind.CallExpression)
        {
            target = NodeAccessors.Name(errorTarget) ?? target;
        }

        Diagnostic? diagnostic = null;
        if ((apparentType.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = apparentType.Types() ?? [];
            bool hasSignatures = false;
            for (int index = 0; index < types.Length; index++)
            {
                Type constituent = types[index];
                Signature[] signatures = GetSignaturesOfType(constituent, kind) ?? [];
                if (signatures.Length != 0)
                {
                    hasSignatures = true;
                    if (diagnostic is not null)
                    {
                        break;
                    }
                }
                else if (diagnostic is null)
                {
                    diagnostic = NewDiagnosticForNode(
                        target,
                        isCall
                            ? DiagnosticMessages.Type0HasNoCallSignatures
                            : DiagnosticMessages.Type0HasNoConstructSignatures,
                        TypeToString(constituent));
                    diagnostic = NewDiagnosticChainForNode(
                        diagnostic,
                        target,
                        isCall
                            ? DiagnosticMessages.NotAllConstituentsOfType0AreCallable
                            : DiagnosticMessages.NotAllConstituentsOfType0AreConstructable,
                        TypeToString(apparentType));
                    if (hasSignatures)
                    {
                        break;
                    }
                }
            }

            if (!hasSignatures)
            {
                diagnostic = NewDiagnosticForNode(
                    target,
                    isCall
                        ? DiagnosticMessages.NoConstituentOfType0IsCallable
                        : DiagnosticMessages.NoConstituentOfType0IsConstructable,
                    TypeToString(apparentType));
            }

            diagnostic ??= NewDiagnosticForNode(
                target,
                isCall
                    ? DiagnosticMessages.EachMemberOfTheUnionType0HasSignaturesButNoneOfThoseSignaturesAreCompatibleWithEachOther
                    : DiagnosticMessages.EachMemberOfTheUnionType0HasConstructSignaturesButNoneOfThoseSignaturesAreCompatibleWithEachOther,
                TypeToString(apparentType));
        }
        else
        {
            diagnostic = NewDiagnosticChainForNode(
                diagnostic,
                target,
                isCall
                    ? DiagnosticMessages.Type0HasNoCallSignatures
                    : DiagnosticMessages.Type0HasNoConstructSignatures,
                TypeToString(apparentType));
        }

        Message headMessage = isCall
            ? DiagnosticMessages.ThisExpressionIsNotCallable
            : DiagnosticMessages.ThisExpressionIsNotConstructable;
        diagnostic = NewDiagnosticChainForNode(diagnostic, target, headMessage);
        return diagnostic;
    }

    private static NewExpression RequireNewExpressionForNewSlice(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.NewExpression)
        {
            throw new NotSupportedException(
                $"Call-like node kind '{node.KindString()}' is outside the Checker/NewExpressions slice.");
        }

        return (NewExpression)node;
    }
}
