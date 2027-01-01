// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getSignatureFromDeclaration, getTypeParametersFromDeclaration,
// getAnnotatedAccessorThisParameter, getAccessorThisParameter, hasBindableName,
// and getSignatureOfFullSignatureType) and
// .reference/TypeScript/tsc/internal/ast/utilities.go (GetThisParameter).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: wires real parsed/bound AST symbols and TypeNodes
// type-parameter identities into signature declarations for TypeScriptCS.
// Contextual-JS, resolveName, late-bindable name, and JSDoc full-signature
// branches fail explicitly until their owning slices are available.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Builds or returns the cached signature for a parsed and bound signature declaration.</summary>
    internal Signature GetSignatureFromDeclaration(Node declaration)
    {
        SignatureLinks links = SignatureLinks.Get(declaration);
        if (links.ResolvedSignature is not null)
        {
            return links.ResolvedSignature;
        }

        List<Symbol>? parameters = null;
        SignatureFlags flags = SignatureFlags.None;
        Symbol? thisParameter = null;
        int minArgumentCount = 0;
        bool hasThisParameter = false;
        Node? iife = BinderTools.GetImmediatelyInvokedFunctionExpression(declaration);
        if (iife is null &&
            AstTools.IsInJSFile(declaration) &&
            (AstTools.IsFunctionExpression(declaration) ||
             AstTools.IsArrowFunction(declaration) ||
             AstTools.IsMethodOrAccessor(declaration) ||
             AstTools.IsFunctionDeclaration(declaration) ||
             AstTools.IsConstructorDeclaration(declaration)) &&
            AllParametersUntyped(declaration))
        {
            throw new NotSupportedException(
                "Contextual typing for untyped JavaScript function signatures is outside the Checker/Signatures slice.");
        }

        Node[]? parameterDeclarations = NodeAccessors.Parameters(declaration);
        if (parameterDeclarations is not null)
        {
            for (int index = 0; index < parameterDeclarations.Length; index++)
            {
                Node param = parameterDeclarations[index];
                Symbol paramSymbol = GetBoundParameterSymbol(param);
                Node? typeNode = NodeAccessors.Type(param);
                if ((paramSymbol.Flags() & SymbolFlags.Property) != 0 &&
                    !BinderTools.IsBindingPattern(NodeAccessors.Name(param)))
                {
                    throw new NotSupportedException(
                        "Resolving property-flavored parameter symbols requires Checker.ResolveName and is outside the Checker/Signatures slice.");
                }

                if (index == 0 && paramSymbol.Name() == AstTools.InternalSymbolNameThis)
                {
                    hasThisParameter = true;
                    thisParameter = GetSymbolOfDeclaration(param);
                }
                else
                {
                    (parameters ??= new List<Symbol>()).Add(paramSymbol);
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
        }

        if ((AstTools.IsGetAccessorDeclaration(declaration) ||
             AstTools.IsSetAccessorDeclaration(declaration)) &&
            HasBindableName(declaration) &&
            (!hasThisParameter || thisParameter is null))
        {
            Kind otherKind = AstTools.IsGetAccessorDeclaration(declaration)
                ? Kind.SetAccessor
                : Kind.GetAccessor;
            Symbol? declarationSymbol = GetSymbolOfDeclaration(declaration);
            Node? other = declarationSymbol is null
                ? null
                : AstTools.GetDeclarationOfKind(declarationSymbol, otherKind);
            if (other is not null)
            {
                thisParameter = GetAnnotatedAccessorThisParameter(other);
            }
        }

        Type[]? typeParameters;
        if (AstTools.IsConstructorDeclaration(declaration))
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

        if (AstTools.IsConstructorTypeNode(declaration) ||
            AstTools.IsConstructorDeclaration(declaration) ||
            AstTools.IsConstructSignatureDeclaration(declaration))
        {
            flags |= SignatureFlags.Construct;
        }

        if ((AstTools.IsConstructorTypeNode(declaration) &&
             AstTools.HasSyntacticModifier(declaration, ModifierFlags.Abstract)) ||
            (AstTools.IsConstructorDeclaration(declaration) &&
             declaration.Parent is not null &&
             AstTools.HasSyntacticModifier(declaration.Parent, ModifierFlags.Abstract)))
        {
            flags |= SignatureFlags.Abstract;
        }

        Signature signature = NewSignature(
            flags,
            declaration,
            typeParameters,
            thisParameter,
            parameters?.ToArray(),
            null,
            null,
            minArgumentCount);
        links.ResolvedSignature = signature;
        return signature;
    }

    /// <summary>Resolves type parameters from a JSDoc full signature or declared type-parameter symbols.</summary>
    internal Type[]? GetTypeParametersFromDeclaration(Node declaration)
    {
        Signature? fullSignature = GetSignatureOfFullSignatureType(declaration);
        if (fullSignature is not null)
        {
            return fullSignature.TypeParameters();
        }

        List<Type>? result = AppendTypeParameters(
            null,
            NodeAccessors.TypeParameters(declaration));
        return result?.ToArray();
    }

    /// <summary>Returns the this symbol from a getter or setter that declares an explicit this parameter.</summary>
    internal Symbol? GetAnnotatedAccessorThisParameter(Node accessor)
    {
        Node? parameter = GetAccessorThisParameter(accessor);
        return parameter is not null ? GetSymbolOfDeclaration(parameter) : null;
    }

    /// <summary>Returns the first this parameter only when an accessor has the exact upstream parameter arity.</summary>
    internal static Node? GetAccessorThisParameter(Node accessor)
    {
        Node[]? parameters = NodeAccessors.Parameters(accessor);
        int expectedCount = AstTools.IsGetAccessorDeclaration(accessor) ? 1 : 2;
        if ((parameters?.Length ?? 0) == expectedCount)
        {
            return GetThisParameterNode(accessor);
        }

        return null;
    }

    /// <summary>Returns whether a declaration has an early-bound name or a supported late-bound dynamic name.</summary>
    internal bool HasBindableName(Node node)
    {
        return !AstTools.HasDynamicName(node) || HasLateBindableName(node);
    }

    private bool HasLateBindableName(Node node)
    {
        throw new NotSupportedException(
            "Late-bindable computed declaration names require expression checking and are outside the Checker/Signatures slice.");
    }

    /// <summary>Returns the JSDoc full-signature type's single call signature when supported.</summary>
    private Signature? GetSignatureOfFullSignatureType(Node node)
    {
        if (AstTools.IsInJSFile(node) &&
            (AstTools.IsFunctionDeclaration(node) ||
             AstTools.IsMethodDeclaration(node) ||
             AstTools.IsFunctionExpression(node) ||
             AstTools.IsArrowFunction(node)) &&
            NodeAccessors.FunctionLikeData(node)?.FullSignature is not null)
        {
            throw new NotSupportedException(
                "JavaScript full-signature type resolution requires single-call-signature lookup and is outside the Checker/Signatures slice.");
        }

        return null;
    }

    private static bool AllParametersUntyped(Node declaration)
    {
        Node[]? parameters = NodeAccessors.Parameters(declaration);
        if (parameters is null)
        {
            return true;
        }

        for (int index = 0; index < parameters.Length; index++)
        {
            if (NodeAccessors.Type(parameters[index]) is not null)
            {
                return false;
            }
        }

        return true;
    }

    private static Symbol GetBoundParameterSymbol(Node parameter)
    {
        return GetSymbolOfDeclaration(parameter) ??
            throw new NotSupportedException(
                "Signature parameter declarations must be bound before their signature is requested.");
    }

    private static Node? GetThisParameterNode(Node signature)
    {
        Node[]? parameters = NodeAccessors.Parameters(signature);
        if (parameters is { Length: > 0 } && AstTools.IsThisParameter(parameters[0]))
        {
            return parameters[0];
        }

        return null;
    }

    private Type[]? GetConstructorClassLocalTypeParameters(Node declaration)
    {
        Node? parent = declaration.Parent;
        if (parent is null ||
            parent.Kind is not (Kind.ClassDeclaration or Kind.ClassExpression))
        {
            throw new NotSupportedException(
                "Constructor signatures require a bound containing class or class expression.");
        }

        Symbol? classSymbol = GetSymbolOfDeclaration(parent);
        if (classSymbol is null)
        {
            throw new NotSupportedException(
                "Constructor signatures require a bound containing class symbol.");
        }

        Node[]? classDeclarations = classSymbol.Declarations();
        if (classDeclarations is null || classDeclarations.Length == 0)
        {
            throw new NotSupportedException(
                "Constructor signatures require at least one class declaration on the containing symbol.");
        }

        List<Type>? result = null;
        for (int index = 0; index < classDeclarations.Length; index++)
        {
            Node classDeclaration = classDeclarations[index];
            if (classDeclaration.Kind is Kind.ClassDeclaration or Kind.ClassExpression)
            {
                result = AppendTypeParameters(result, NodeAccessors.TypeParameters(classDeclaration));
            }
        }

        return result?.ToArray() ?? [];
    }

    private List<Type>? AppendTypeParameters(List<Type>? typeParameters, Node[]? declarations)
    {
        if (declarations is null)
        {
            return typeParameters;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            Symbol symbol = GetSymbolOfDeclaration(declaration) ??
                throw new NotSupportedException(
                    "Type parameter declarations must be bound before their signature is requested.");
            Type type = GetDeclaredTypeOfTypeParameter(symbol);
            if (ContainsTypeReference(typeParameters, type))
            {
                continue;
            }

            (typeParameters ??= new List<Type>()).Add(type);
        }

        return typeParameters;
    }

    private static bool ContainsTypeReference(List<Type>? types, Type type)
    {
        if (types is null)
        {
            return false;
        }

        for (int index = 0; index < types.Count; index++)
        {
            if (ReferenceEquals(types[index], type))
            {
                return true;
            }
        }

        return false;
    }
}
