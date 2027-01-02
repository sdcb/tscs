// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (onSuccessfullyResolvedSymbol's
// block-scoped portion, checkResolvedBlockScopedVariable,
// isBlockScopedNameDeclaredBeforeUse, isUsedInFunctionOrInstanceProperty,
// isImmediatelyUsedInInitializerOfBlockScopedVariable, isSameScopeDescendentOf,
// isPropertyImmediatelyReferencedWithinDeclaration) and internal/ast/utilities.go
// (GetEnclosingBlockScopeContainer and IsBlockScope).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports block-scoped identifier ordering diagnostics over
// the shared checker diagnostics collection, including declaration locations and
// related information, while preserving upstream check order and scope rules.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using BinderHelpers = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports the block-scoped value-symbol portion of upstream
    /// <c>onSuccessfullyResolvedSymbol</c> reached by identifier expression resolution.
    /// </summary>
    private void CheckResolvedBlockScopedVariableForIdentifier(Symbol result, Node errorLocation)
    {
        Symbol? exportOrLocalSymbol = GetExportSymbolOfValueSymbolIfExported(result);
        if (exportOrLocalSymbol is null)
        {
            return;
        }

        SymbolFlags flags = exportOrLocalSymbol.Flags();
        if ((flags & (SymbolFlags.BlockScopedVariable | SymbolFlags.Class | SymbolFlags.Enum)) == 0)
        {
            return;
        }

        CheckResolvedBlockScopedVariableCoreForIdentifier(exportOrLocalSymbol, errorLocation);
    }

    /// <summary>Ports upstream <c>checkResolvedBlockScopedVariable</c>.</summary>
    private void CheckResolvedBlockScopedVariableCoreForIdentifier(Symbol result, Node errorLocation)
    {
        SymbolFlags flags = result.Flags();
        if ((flags & SymbolFlags.Class) != 0 &&
            (flags & (SymbolFlags.Function | SymbolFlags.FunctionScopedVariable | SymbolFlags.Assignment)) != 0)
        {
            // Constructor functions are not block scoped.
            return;
        }

        Node? declaration = null;
        Node[]? declarations = result.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node candidate = declarations[index];
                if (AstHelpers.IsBlockOrCatchScoped(candidate) ||
                    AstHelpers.IsClassLike(candidate) ||
                    AstHelpers.IsEnumDeclaration(candidate))
                {
                    declaration = candidate;
                    break;
                }
            }
        }

        if (declaration is null)
        {
            throw new InvalidOperationException(
                "checkResolvedBlockScopedVariable could not find block-scoped declaration.");
        }

        if ((declaration.Flags & NodeFlags.Ambient) == 0 &&
            !IsBlockScopedNameDeclaredBeforeUseForIdentifier(declaration, errorLocation))
        {
            string declarationName = BinderHelpers.DeclarationNameToString(
                AstHelpers.GetNameOfDeclaration(declaration));
            Diagnostic? diagnostic = null;
            if ((flags & SymbolFlags.BlockScopedVariable) != 0)
            {
                diagnostic = Error(
                    errorLocation,
                    DiagnosticMessages.BlockScopedVariable0UsedBeforeItsDeclaration,
                    declarationName);
            }
            else if ((flags & SymbolFlags.Class) != 0)
            {
                diagnostic = Error(
                    errorLocation,
                    DiagnosticMessages.Class0UsedBeforeItsDeclaration,
                    declarationName);
            }
            else if ((flags & SymbolFlags.RegularEnum) != 0)
            {
                diagnostic = Error(
                    errorLocation,
                    DiagnosticMessages.Enum0UsedBeforeItsDeclaration,
                    declarationName);
            }
            else if ((flags & SymbolFlags.ConstEnum) != 0 &&
                     CompilerOptions?.GetIsolatedModules() == true)
            {
                diagnostic = Error(
                    errorLocation,
                    DiagnosticMessages.Enum0UsedBeforeItsDeclaration,
                    declarationName);
            }

            if (diagnostic is not null)
            {
                _ = diagnostic.AddRelatedInfo(
                    CreateDiagnosticForNode(
                        declaration,
                        DiagnosticMessages.X0IsDeclaredHere,
                        declarationName));
            }
        }
    }

    /// <summary>Ports upstream <c>isBlockScopedNameDeclaredBeforeUse</c>.</summary>
    private bool IsBlockScopedNameDeclaredBeforeUseForIdentifier(Node declaration, Node usage)
    {
        SourceFile? declarationFile = AstHelpers.GetSourceFileOfNode(declaration);
        SourceFile? useFile = AstHelpers.GetSourceFileOfNode(usage);
        Node? declContainer = GetEnclosingBlockScopeContainerForIdentifier(declaration);
        if (!ReferenceEquals(declarationFile, useFile))
        {
            // Nodes in different files have no order.
            return true;
        }

        if ((usage.Flags & NodeFlags.JSDoc) != 0 ||
            IsInTypeQuery(usage) ||
            IsInAmbientOrTypeNode(usage))
        {
            return true;
        }

        if (declaration.Pos() <= usage.Pos() &&
            !(AstHelpers.IsPropertyDeclaration(declaration) &&
              IsThisPropertyForIdentifier(usage.Parent) &&
              NodeAccessors.Initializer(declaration) is null &&
              !IsExclamationTokenForIdentifier(NodeAccessors.PostfixToken(declaration))))
        {
            switch (declaration.Kind)
            {
                case Kind.BindingElement:
                {
                    Node? errorBindingElement = FindAncestorKindForIdentifier(usage, Kind.BindingElement);
                    if (errorBindingElement is not null)
                    {
                        Node? usageBindingElement = FindAncestorKindForIdentifier(
                            errorBindingElement,
                            Kind.BindingElement);
                        Node? declarationBindingElement = FindAncestorKindForIdentifier(
                            declaration,
                            Kind.BindingElement);
                        return !ReferenceEquals(usageBindingElement, declarationBindingElement) ||
                               declaration.Pos() < errorBindingElement.Pos();
                    }

                    Node? parentVariable = FindAncestorKindForIdentifier(
                        declaration,
                        Kind.VariableDeclaration);
                    return parentVariable is not null &&
                           IsBlockScopedNameDeclaredBeforeUseForIdentifier(parentVariable, usage);
                }

                case Kind.VariableDeclaration:
                    return !IsImmediatelyUsedInInitializerOfBlockScopedVariableForIdentifier(
                        declaration,
                        usage,
                        declContainer);

                default:
                    if (AstHelpers.IsClassLike(declaration))
                    {
                        Node? container = usage;
                        while (container is not null && !ReferenceEquals(container, declaration))
                        {
                            Node? parent = container.Parent;
                            if ((AstHelpers.IsComputedPropertyName(container) &&
                                 parent?.Parent is not null &&
                                 ReferenceEquals(parent.Parent, declaration)) ||
                                (!LegacyDecorators &&
                                 AstHelpers.IsDecorator(container) &&
                                 parent is not null &&
                                 (ReferenceEquals(parent, declaration) ||
                                  (parent.Kind == Kind.MethodDeclaration &&
                                   parent.Parent is not null &&
                                   ReferenceEquals(parent.Parent, declaration)) ||
                                  (parent.Kind is Kind.GetAccessor or Kind.SetAccessor &&
                                   parent.Parent is not null &&
                                   ReferenceEquals(parent.Parent, declaration)) ||
                                  (parent.Kind == Kind.PropertyDeclaration &&
                                   parent.Parent is not null &&
                                   ReferenceEquals(parent.Parent, declaration)) ||
                                  (parent.Kind == Kind.Parameter &&
                                   parent.Parent?.Parent is not null &&
                                   ReferenceEquals(parent.Parent.Parent, declaration)))))
                            {
                                break;
                            }

                            container = parent;
                        }

                        if (container is null || ReferenceEquals(container, declaration))
                        {
                            return true;
                        }

                        if (!LegacyDecorators && AstHelpers.IsDecorator(container))
                        {
                            Node? current = usage;
                            while (current is not null && !ReferenceEquals(current, container))
                            {
                                if (AstHelpers.IsFunctionLikeKind(current.Kind) &&
                                    BinderHelpers.GetImmediatelyInvokedFunctionExpression(current) is null)
                                {
                                    break;
                                }

                                current = current.Parent;
                            }

                            return current is not null && !ReferenceEquals(current, container);
                        }

                        return false;
                    }

                    if (AstHelpers.IsPropertyDeclaration(declaration))
                    {
                        return !IsPropertyImmediatelyReferencedWithinDeclarationForIdentifier(
                            declaration,
                            usage,
                            stopAtAnyPropertyDeclaration: false);
                    }

                    if (declaration.Parent is not null &&
                        BinderHelpers.IsParameterPropertyDeclaration(declaration, declaration.Parent))
                    {
                        return !(EmitStandardClassFields &&
                                 ReferenceEquals(
                                     AstHelpers.GetContainingClass(declaration),
                                     AstHelpers.GetContainingClass(usage)) &&
                                 IsUsedInFunctionOrInstancePropertyForIdentifier(
                                     usage,
                                     declaration,
                                     declContainer));
                    }

                    return true;
            }
        }

        // Declaration is after usage, but deferred contexts remain legal.
        if (usage.Parent is not null &&
            (AstHelpers.IsExportSpecifier(usage.Parent) ||
             (AstHelpers.IsExportAssignment(usage.Parent) &&
              NodeCasts.AsExportAssignment(usage.Parent).IsExportEquals)))
        {
            return true;
        }

        if (AstHelpers.IsExportAssignment(usage) &&
            NodeCasts.AsExportAssignment(usage).IsExportEquals)
        {
            return true;
        }

        if (IsUsedInFunctionOrInstancePropertyForIdentifier(usage, declaration, declContainer))
        {
            if (EmitStandardClassFields &&
                AstHelpers.GetContainingClass(declaration) is not null &&
                (AstHelpers.IsPropertyDeclaration(declaration) ||
                 (declaration.Parent is not null &&
                  BinderHelpers.IsParameterPropertyDeclaration(declaration, declaration.Parent))))
            {
                return !IsPropertyImmediatelyReferencedWithinDeclarationForIdentifier(
                    declaration,
                    usage,
                    stopAtAnyPropertyDeclaration: true);
            }

            return true;
        }

        return false;
    }

    /// <summary>Ports upstream <c>isUsedInFunctionOrInstanceProperty</c>.</summary>
    private bool IsUsedInFunctionOrInstancePropertyForIdentifier(
        Node usage,
        Node declaration,
        Node? declContainer)
    {
        for (Node? current = usage; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, declContainer))
            {
                return false;
            }

            if (AstHelpers.IsFunctionLikeKind(current.Kind))
            {
                return BinderHelpers.GetImmediatelyInvokedFunctionExpression(current) is null;
            }

            if (AstHelpers.IsClassStaticBlockDeclaration(current))
            {
                return declaration.Pos() < usage.Pos();
            }

            if (current.Parent is PropertyDeclaration propertyDeclaration &&
                ReferenceEquals(propertyDeclaration.Initializer, current))
            {
                if (AstHelpers.HasSyntacticModifier(propertyDeclaration, ModifierFlags.Static))
                {
                    if (AstHelpers.IsMethodDeclaration(declaration))
                    {
                        return true;
                    }

                    if (AstHelpers.IsPropertyDeclaration(declaration) &&
                        ReferenceEquals(
                            AstHelpers.GetContainingClass(usage),
                            AstHelpers.GetContainingClass(declaration)))
                    {
                        Node? propertyName = NodeAccessors.Name(declaration);
                        if (propertyName is not null &&
                            propertyName.Kind is Kind.Identifier or Kind.PrivateIdentifier)
                        {
                            throw UnsupportedIdentifierFeature(
                                "static-block property initialization analysis");
                        }
                    }
                }
                else
                {
                    bool isDeclarationInstanceProperty =
                        AstHelpers.IsPropertyDeclaration(declaration) &&
                        !AstHelpers.HasSyntacticModifier(declaration, ModifierFlags.Static);
                    if (!isDeclarationInstanceProperty ||
                        !ReferenceEquals(
                            AstHelpers.GetContainingClass(usage),
                            AstHelpers.GetContainingClass(declaration)))
                    {
                        return true;
                    }
                }

            }

            if (current.Parent is Decorator decorator && ReferenceEquals(decorator.Expression, current))
            {
                if (decorator.Parent is not null && AstHelpers.IsParameterDeclaration(decorator.Parent))
                {
                    Node? target = decorator.Parent.Parent?.Parent;
                    if (target is not null &&
                        IsUsedInFunctionOrInstancePropertyForIdentifier(target, declaration, declContainer))
                    {
                        return true;
                    }

                    return false;
                }

                if (decorator.Parent is not null && AstHelpers.IsMethodDeclaration(decorator.Parent))
                {
                    Node? target = decorator.Parent.Parent;
                    if (target is not null &&
                        IsUsedInFunctionOrInstancePropertyForIdentifier(target, declaration, declContainer))
                    {
                        return true;
                    }

                    return false;
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isImmediatelyUsedInInitializerOfBlockScopedVariable</c>.</summary>
    private static bool IsImmediatelyUsedInInitializerOfBlockScopedVariableForIdentifier(
        Node declaration,
        Node usage,
        Node? declContainer)
    {
        Node? grandParent = declaration.Parent?.Parent;
        if (grandParent?.Kind is Kind.VariableStatement or Kind.ForStatement or Kind.ForOfStatement &&
            IsSameScopeDescendentOfForIdentifier(usage, declaration, declContainer))
        {
            return true;
        }

        return grandParent is not null &&
               (AstHelpers.IsForInStatement(grandParent) || AstHelpers.IsForOfStatement(grandParent)) &&
               NodeAccessors.Expression(grandParent) is { } expression &&
               IsSameScopeDescendentOfForIdentifier(usage, expression, declContainer);
    }

    /// <summary>Ports upstream <c>isSameScopeDescendentOf</c>.</summary>
    private static bool IsSameScopeDescendentOfForIdentifier(
        Node initial,
        Node parent,
        Node? stopAt)
    {
        for (Node? current = initial; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, parent))
            {
                return true;
            }

            if (ReferenceEquals(current, stopAt) ||
                (AstHelpers.IsFunctionLikeKind(current.Kind) &&
                 (BinderHelpers.GetImmediatelyInvokedFunctionExpression(current) is null ||
                  (GetFunctionFlags(current) & FunctionFlags.AsyncGenerator) != 0)))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>isPropertyImmediatelyReferencedWithinDeclaration</c>.</summary>
    private static bool IsPropertyImmediatelyReferencedWithinDeclarationForIdentifier(
        Node declaration,
        Node usage,
        bool stopAtAnyPropertyDeclaration)
    {
        if (usage.End() > declaration.End())
        {
            return false;
        }

        for (Node? current = usage; current is not null && !ReferenceEquals(current, declaration); current = current.Parent)
        {
            switch (current.Kind)
            {
                case Kind.ArrowFunction:
                    return false;
                case Kind.PropertyDeclaration:
                {
                    Node? parent = declaration.Parent;
                    return stopAtAnyPropertyDeclaration &&
                           ((AstHelpers.IsPropertyDeclaration(declaration) &&
                             ReferenceEquals(current.Parent, parent)) ||
                            (parent is not null &&
                             BinderHelpers.IsParameterPropertyDeclaration(declaration, parent) &&
                             ReferenceEquals(current.Parent, parent.Parent)));
                }

                case Kind.Block:
                    if (current.Parent?.Kind is Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor)
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    /// <summary>Ports upstream <c>getEnclosingBlockScopeContainer</c>.</summary>
    private static Node? GetEnclosingBlockScopeContainerForIdentifier(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (IsBlockScopeForIdentifier(current, current.Parent))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>IsBlockScope</c>.</summary>
    private static bool IsBlockScopeForIdentifier(Node node, Node? parentNode)
    {
        switch (node.Kind)
        {
            case Kind.SourceFile:
            case Kind.CaseBlock:
            case Kind.CatchClause:
            case Kind.ModuleDeclaration:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
            case Kind.Constructor:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.PropertyDeclaration:
            case Kind.ClassStaticBlockDeclaration:
                return true;
            case Kind.Block:
                return parentNode is null ||
                       (!AstHelpers.IsFunctionLikeKind(parentNode.Kind) &&
                        !AstHelpers.IsClassStaticBlockDeclaration(parentNode));
            default:
                return false;
        }
    }

    private static Node? FindAncestorKindForIdentifier(Node node, Kind kind)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Kind == kind)
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsThisPropertyForIdentifier(Node? node) =>
        node is not null &&
        node.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression &&
        NodeAccessors.Expression(node)?.Kind == Kind.ThisKeyword;

    private static bool IsExclamationTokenForIdentifier(Node? node) =>
        node is not null && node.Kind == Kind.ExclamationToken;
}
