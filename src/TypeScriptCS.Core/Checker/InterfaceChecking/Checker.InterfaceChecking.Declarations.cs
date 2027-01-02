// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/checker/checker.go (checkTypeAliasDeclaration,
// checkTypeNameIsReserved, checkExportsOnMergedDeclarations, getDeclarationSpaces,
// checkTypeParameters, checkTypeParametersNotReferenced, checkTypeParameter,
// checkTypeParameterListsIdentical, areTypeParametersIdentical,
// registerForUnusedIdentifiersCheck, getEffectiveDeclarationFlags, and
// getEnclosingContainer).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates declaration-level interface and type-alias
// checks to C#, reusing the existing grammar, symbol, declared-type, type-node,
// relation, and diagnostics slices. Constraint/default type resolution fills the
// existing TypeParameter slots before delegating to the shared type-parameter
// queries; unsupported merged declaration kinds fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private static readonly HashSet<string> InterfaceIntrinsicTypeNames =
        new(StringComparer.Ordinal)
        {
            "Uppercase",
            "Lowercase",
            "Capitalize",
            "Uncapitalize",
            "NoInfer",
        };

    private Type? _interfaceCircularDefaultType;

    /// <summary>Ports upstream <c>checkTypeAliasDeclaration</c>.</summary>
    internal void CheckTypeAliasDeclaration(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind is not (Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration))
        {
            throw new ArgumentException(
                "Expected a TypeAliasDeclaration or JSTypeAliasDeclaration node.",
                nameof(node));
        }

        _ = CheckGrammarModifiers(node);
        Node name = NodeAccessors.Name(node)
            ?? throw new InvalidOperationException("TypeAliasDeclaration has no name.");
        CheckTypeNameIsReserved(name, DiagnosticMessages.TypeAliasNameCannotBe0);

        if (!ContainerAllowsBlockScopedVariable(node.Parent!))
        {
            _ = GrammarErrorOnNode(
                node,
                DiagnosticMessages.X0DeclarationsCanOnlyBeDeclaredInsideABlock,
                "type");
        }

        CheckExportsOnMergedDeclarations(node);

        Node? typeNode = NodeAccessors.Type(node);
        Node[]? typeParameters = NodeAccessors.TypeParameters(node);
        CheckTypeParameters(typeParameters);
        if (typeNode is { Kind: Kind.IntrinsicKeyword })
        {
            int typeParameterCount = typeParameters?.Length ?? 0;
            string nameText = NodeAccessors.Text(name);
            if (!(typeParameterCount == 0 && nameText == "BuiltinIteratorReturn" ||
                  typeParameterCount == 1 && InterfaceIntrinsicTypeNames.Contains(nameText)))
            {
                _ = Error(
                    typeNode,
                    DiagnosticMessages.TheIntrinsicKeywordCanOnlyBeUsedToDeclareCompilerProvidedIntrinsicTypes);
            }

            // The intrinsic keyword is a leaf type node with no child nodes to check.
            return;
        }

        if (typeNode is not null)
        {
            CheckInterfaceTypeNode(typeNode);
        }

        RegisterForUnusedIdentifiersCheck(node);
    }

    /// <summary>Ports upstream <c>checkTypeNameIsReserved</c>.</summary>
    private void CheckTypeNameIsReserved(Node name, Message message)
    {
        string text = NodeAccessors.Text(name);
        switch (text)
        {
            case "any":
            case "unknown":
            case "never":
            case "number":
            case "bigint":
            case "boolean":
            case "string":
            case "symbol":
            case "void":
            case "object":
            case "undefined":
                _ = Error(name, message, text);
                break;
        }
    }

    /// <summary>Ports upstream <c>checkExportsOnMergedDeclarations</c>.</summary>
    private void CheckExportsOnMergedDeclarations(Node node)
    {
        // If localSymbol is defined on node then node itself is exported.
        Symbol? symbol = NodeAccessors.ExportableData(node)?.LocalSymbol;
        if (symbol is null)
        {
            // Local symbol is undefined, so this declaration is non-exported; the
            // symbol might still contain other exported declarations.
            symbol = GetSymbolOfDeclaration(node);
            if (symbol is null || symbol.ExportSymbol() is null)
            {
                return;
            }
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is null || declarations.Length < 2 ||
            !_interfaceMergedExportsChecked.Add(symbol))
        {
            return;
        }

        DeclarationSpaces exportedDeclarationSpaces = DeclarationSpaces.None;
        DeclarationSpaces nonExportedDeclarationSpaces = DeclarationSpaces.None;
        DeclarationSpaces defaultExportedDeclarationSpaces = DeclarationSpaces.None;
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            DeclarationSpaces declarationSpaces = GetDeclarationSpaces(declaration);
            ModifierFlags effectiveFlags = GetEffectiveDeclarationFlags(
                declaration,
                ModifierFlags.Export | ModifierFlags.Default);
            if ((effectiveFlags & ModifierFlags.Export) != 0)
            {
                if ((effectiveFlags & ModifierFlags.Default) != 0)
                {
                    defaultExportedDeclarationSpaces |= declarationSpaces;
                }
                else
                {
                    exportedDeclarationSpaces |= declarationSpaces;
                }
            }
            else
            {
                nonExportedDeclarationSpaces |= declarationSpaces;
            }
        }

        // Spaces for anything not declared a default export.
        DeclarationSpaces nonDefaultExportedDeclarationSpaces =
            exportedDeclarationSpaces | nonExportedDeclarationSpaces;
        DeclarationSpaces commonDeclarationSpacesForExportsAndLocals =
            exportedDeclarationSpaces & nonExportedDeclarationSpaces;
        DeclarationSpaces commonDeclarationSpacesForDefaultAndNonDefault =
            defaultExportedDeclarationSpaces & nonDefaultExportedDeclarationSpaces;
        if (commonDeclarationSpacesForExportsAndLocals != DeclarationSpaces.None ||
            commonDeclarationSpacesForDefaultAndNonDefault != DeclarationSpaces.None)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                DeclarationSpaces declarationSpaces = GetDeclarationSpaces(declaration);
                Node? name = AstApi.GetNameOfDeclaration(declaration);
                if ((declarationSpaces & commonDeclarationSpacesForDefaultAndNonDefault) != 0)
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.MergedDeclaration0CannotIncludeADefaultExportDeclarationConsiderAddingASeparateExportDefault0DeclarationInstead,
                        BinderApi.DeclarationNameToString(name));
                }
                else if ((declarationSpaces & commonDeclarationSpacesForExportsAndLocals) != 0)
                {
                    _ = Error(
                        name,
                        DiagnosticMessages.IndividualDeclarationsInMergedDeclaration0MustBeAllExportedOrAllLocal,
                        BinderApi.DeclarationNameToString(name));
                }
            }
        }
    }

    /// <summary>Ports the supported declaration branches of upstream <c>getDeclarationSpaces</c>.</summary>
    private DeclarationSpaces GetDeclarationSpaces(Node node)
    {
        switch (node.Kind)
        {
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.JSDocTypedefTag:
            case Kind.JSDocCallbackTag:
                return DeclarationSpaces.ExportType;

            case Kind.ModuleDeclaration:
                if (AstApi.IsAmbientModule(node) ||
                    AstApi.GetModuleInstanceState(node) != ModuleInstanceState.NonInstantiated)
                {
                    return DeclarationSpaces.ExportNamespace | DeclarationSpaces.ExportValue;
                }

                return DeclarationSpaces.ExportNamespace;

            case Kind.ClassDeclaration:
            case Kind.EnumDeclaration:
            case Kind.EnumMember:
                return DeclarationSpaces.ExportType | DeclarationSpaces.ExportValue;

            case Kind.SourceFile:
                return DeclarationSpaces.ExportType |
                       DeclarationSpaces.ExportValue |
                       DeclarationSpaces.ExportNamespace;

            case Kind.ExportAssignment:
            case Kind.BinaryExpression:
            case Kind.ImportEqualsDeclaration:
            case Kind.NamespaceImport:
            case Kind.ImportClause:
                throw UnsupportedInterfaceChecking(
                    "getDeclarationSpaces for alias or export assignment declarations");

            case Kind.VariableDeclaration:
            case Kind.BindingElement:
            case Kind.FunctionDeclaration:
            case Kind.ImportSpecifier:
                return DeclarationSpaces.ExportValue;

            case Kind.MethodSignature:
            case Kind.PropertySignature:
                return DeclarationSpaces.ExportType;

            default:
                throw UnsupportedInterfaceChecking(
                    "getDeclarationSpaces for " + node.KindString());
        }
    }

    /// <summary>Ports upstream <c>getEffectiveDeclarationFlags</c> for directly checked declarations.</summary>
    private ModifierFlags GetEffectiveDeclarationFlags(Node node, ModifierFlags flagsToCheck)
    {
        ModifierFlags flags = AstApi.GetCombinedModifierFlags(node);
        Node? parent = node.Parent;

        // Children of classes, even ambient classes, are not themselves ambient or exported.
        if (parent is not null &&
            !AstApi.IsInterfaceDeclaration(parent) &&
            !AstApi.IsClassDeclaration(parent) &&
            !AstApi.IsClassExpression(parent) &&
            (node.Flags & NodeFlags.Ambient) != 0)
        {
            Node? container = GetEnclosingContainerForInterfaceChecking(node);
            bool isExportedGlobalAugmentation =
                parent.Kind == Kind.ModuleBlock &&
                parent.Parent is not null &&
                AstApi.IsGlobalScopeAugmentation(parent.Parent);
            if (container is not null &&
                (container.Flags & NodeFlags.ExportContext) != 0 &&
                (flags & ModifierFlags.Ambient) == 0 &&
                !isExportedGlobalAugmentation)
            {
                flags |= ModifierFlags.Export;
            }

            flags |= ModifierFlags.Ambient;
        }

        return flags & flagsToCheck;
    }

    private static Node? GetEnclosingContainerForInterfaceChecking(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if ((BinderApi.GetContainerFlags(current) & ContainerFlags.IsContainer) != 0)
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>checkTypeParameters</c>.</summary>
    private void CheckTypeParameters(Node[]? typeParameterDeclarations)
    {
        if (typeParameterDeclarations is null)
        {
            return;
        }

        bool seenDefault = false;
        for (int index = 0; index < typeParameterDeclarations.Length; index++)
        {
            Node node = typeParameterDeclarations[index];
            CheckTypeParameter(node);
            TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
            Node? defaultTypeNode = declaration.DefaultType;
            if (defaultTypeNode is not null)
            {
                seenDefault = true;
                CheckTypeParametersNotReferenced(
                    defaultTypeNode,
                    typeParameterDeclarations,
                    index);
            }
            else if (seenDefault)
            {
                _ = Error(
                    node,
                    DiagnosticMessages.RequiredTypeParametersMayNotFollowOptionalTypeParameters);
            }

            Symbol nodeSymbol = GetSymbolOfDeclaration(node)
                ?? throw new InvalidOperationException("Bound type parameter has no symbol.");
            for (int previous = 0; previous < index; previous++)
            {
                if (ReferenceEquals(GetSymbolOfDeclaration(typeParameterDeclarations[previous]), nodeSymbol))
                {
                    Node name = declaration.Name
                        ?? throw new InvalidOperationException("TypeParameterDeclaration has no name.");
                    _ = Error(
                        name,
                        DiagnosticMessages.DuplicateIdentifier0,
                        BinderApi.DeclarationNameToString(name));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>checkTypeParameter</c> with shared type-node constraint/default resolution.</summary>
    private void CheckTypeParameter(Node node)
    {
        _ = CheckGrammarModifiers(node);
        TypeParameterDeclaration declaration = NodeCasts.AsTypeParameterDeclaration(node);
        if (declaration.Expression is not null)
        {
            _ = GrammarErrorOnFirstToken(declaration.Expression, DiagnosticMessages.TypeExpected);
        }

        if (declaration.Constraint is not null)
        {
            CheckInterfaceTypeNode(declaration.Constraint);
        }

        if (declaration.DefaultType is not null)
        {
            CheckInterfaceTypeNode(declaration.DefaultType);
        }

        Symbol symbol = GetSymbolOfDeclaration(node)
            ?? throw new InvalidOperationException("Bound type parameter has no symbol.");
        Type typeParameter = GetDeclaredTypeOfTypeParameter(symbol);
        EnsureInterfaceTypeParameterConstraintResolved(typeParameter);

        // Resolve the base constraint to reveal circularity errors.
        _ = GetBaseConstraintOfType(typeParameter);
        Type? resolvedDefault = GetInterfaceResolvedTypeParameterDefault(typeParameter);
        if (ReferenceEquals(resolvedDefault, GetInterfaceCircularDefaultType()))
        {
            Node? defaultNode = declaration.DefaultType;
            _ = Error(
                defaultNode,
                DiagnosticMessages.TypeParameter0HasACircularDefault,
                TypeToString(typeParameter));
        }

        Type? constraintType = GetInterfaceConstraintOfTypeParameter(typeParameter);
        Type? defaultType = GetInterfaceDefaultFromTypeParameter(typeParameter);
        if (constraintType is not null && defaultType is not null)
        {
            Type? instantiated = InstantiateType(
                constraintType,
                NewSimpleTypeMapper(typeParameter, defaultType));
            _ = CheckTypeAssignableTo(
                defaultType,
                GetTypeWithThisArgument(
                    instantiated ?? throw new InvalidOperationException("Constraint instantiation returned null."),
                    defaultType,
                    false),
                declaration.DefaultType,
                DiagnosticMessages.Type0DoesNotSatisfyTheConstraint1);
        }

        Node name = declaration.Name
            ?? throw new InvalidOperationException("TypeParameterDeclaration has no name.");
        CheckTypeNameIsReserved(name, DiagnosticMessages.TypeParameterNameCannotBe0);
        CheckInterfaceNodeDeferred(node);
    }

    /// <summary>Ports the supported checks in upstream <c>checkTypeParametersNotReferenced</c>.</summary>
    private void CheckTypeParametersNotReferenced(
        Node root,
        Node[] typeParameters,
        int index)
    {
        bool Visit(Node node)
        {
            if (AstApi.IsTypeReferenceNode(node))
            {
                Type type = GetTypeFromTypeNode(node);
                if ((type.Flags() & TypeFlags.TypeParameter) != 0)
                {
                    for (int current = index; current < typeParameters.Length; current++)
                    {
                        Symbol? parameterSymbol = GetSymbolOfDeclaration(typeParameters[current]);
                        if (ReferenceEquals(type.SymbolValue, parameterSymbol))
                        {
                            _ = Error(
                                node,
                                DiagnosticMessages.TypeParameterDefaultsCanOnlyReferencePreviouslyDeclaredTypeParameters);
                        }
                    }
                }
            }

            _ = node.ForEachChild(child => Visit(child));
            return false;
        }

        _ = Visit(root);
    }

    /// <summary>Ports upstream <c>checkTypeParameterListsIdentical</c>.</summary>
    private void CheckTypeParameterListsIdentical(Symbol symbol)
    {
        Node[]? symbolDeclarations = symbol.Declarations();
        if (symbolDeclarations is null || symbolDeclarations.Length == 1)
        {
            return;
        }

        DeclaredTypeLinks links = DeclaredTypeLinks.Get(symbol);
        if (links.TypeParametersChecked)
        {
            return;
        }

        links.TypeParametersChecked = true;
        var declarations = new List<Node>();
        for (int index = 0; index < symbolDeclarations.Length; index++)
        {
            Node declaration = symbolDeclarations[index];
            if (AstApi.IsClassDeclaration(declaration) || AstApi.IsInterfaceDeclaration(declaration))
            {
                declarations.Add(declaration);
            }
        }

        if (declarations.Count <= 1)
        {
            return;
        }

        Type type = GetDeclaredTypeForInterfaceChecking(symbol);
        Type[]? targetParameters = type.AsInterfaceType()?.LocalTypeParameters();
        if (!AreTypeParametersIdentical(
                declarations.ToArray(),
                targetParameters,
                NodeAccessors.TypeParameters))
        {
            string name = SymbolToString(symbol);
            for (int index = 0; index < declarations.Count; index++)
            {
                _ = Error(
                    NodeAccessors.Name(declarations[index]),
                    DiagnosticMessages.AllDeclarationsOf0MustHaveIdenticalTypeParameters,
                    name);
            }
        }
    }

    /// <summary>Ports upstream <c>areTypeParametersIdentical</c>.</summary>
    private bool AreTypeParametersIdentical(
        Node[] declarations,
        Type[]? targetParameters,
        Func<Node, Node[]?> getTypeParameterDeclarations)
    {
        int maxTypeArgumentCount = targetParameters?.Length ?? 0;
        int minTypeArgumentCount = GetMinTypeArgumentCount(targetParameters);
        for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
        {
            Node declaration = declarations[declarationIndex];
            Node[] sourceParameters = getTypeParameterDeclarations(declaration) ?? [];
            if (sourceParameters.Length < minTypeArgumentCount ||
                sourceParameters.Length > maxTypeArgumentCount)
            {
                return false;
            }

            for (int index = 0; index < sourceParameters.Length; index++)
            {
                Node source = sourceParameters[index];
                Type target = targetParameters![index];
                Node sourceName = NodeAccessors.Name(source)
                    ?? throw new InvalidOperationException("Type parameter has no name.");
                if (NodeAccessors.Text(sourceName) != target.SymbolValue?.Name())
                {
                    return false;
                }

                TypeParameterDeclaration sourceDeclaration =
                    NodeCasts.AsTypeParameterDeclaration(source);
                EnsureInterfaceTypeParameterConstraintResolved(target);
                EnsureInterfaceTypeParameterDefaultResolved(target);
                Type? targetConstraint = GetInterfaceConstraintOfTypeParameter(target);
                if (sourceDeclaration.Constraint is not null &&
                    targetConstraint is not null &&
                    !IsTypeIdenticalTo(
                        GetTypeFromTypeNode(sourceDeclaration.Constraint),
                        targetConstraint))
                {
                    return false;
                }

                Type? targetDefault = GetInterfaceDefaultFromTypeParameter(target);
                if (sourceDeclaration.DefaultType is not null &&
                    targetDefault is not null &&
                    !IsTypeIdenticalTo(
                        GetTypeFromTypeNode(sourceDeclaration.DefaultType),
                        targetDefault))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Ports upstream <c>registerForUnusedIdentifiersCheck</c>.</summary>
    private void RegisterForUnusedIdentifiersCheck(Node node)
    {
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Declaration is not parented to a source file.");
        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        if (links.IdentifierCheckNodes is null)
        {
            links.IdentifierCheckNodes = [node];
            return;
        }

        Node[] previous = links.IdentifierCheckNodes;
        var updated = new Node[previous.Length + 1];
        Array.Copy(previous, updated, previous.Length);
        updated[^1] = node;
        links.IdentifierCheckNodes = updated;
    }

    private void CheckInterfaceNodeDeferred(Node node)
    {
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Declaration is not parented to a source file.");
        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        links.DeferredNodes ??= new OrderedSet<Node>();
        links.DeferredNodes.Add(node);
    }

    private void EnsureInterfaceTypeParameterConstraintResolved(Type typeParameter)
    {
        TypeParameter parameter = typeParameter.AsTypeParameter();
        if (parameter.Constraint is not null)
        {
            return;
        }

        Node? constraintDeclaration = null;
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (declarations[index] is TypeParameterDeclaration declaration &&
                    declaration.Constraint is not null)
                {
                    constraintDeclaration = declaration.Constraint;
                    break;
                }
            }
        }

        if (constraintDeclaration is null)
        {
            return;
        }

        Type constraint = GetTypeFromTypeNode(constraintDeclaration);
        if ((constraint.Flags() & TypeFlags.Any) != 0 && !IsErrorType(constraint))
        {
            // Upstream uses string | number | symbol for mapped-type key
            // constraints that resolve to `any`, and unknown otherwise.
            constraint = constraintDeclaration.Parent?.Parent?.Kind == Kind.MappedType
                ? EnsureStringNumberSymbolTypeForVariable()
                : RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        parameter.Constraint = constraint;
    }

    private Type? GetInterfaceConstraintOfTypeParameter(Type typeParameter)
    {
        EnsureInterfaceTypeParameterConstraintResolved(typeParameter);
        return GetConstraintOfTypeParameter(typeParameter);
    }

    private Type? GetInterfaceDefaultFromTypeParameter(Type typeParameter)
    {
        Type? resolved = GetInterfaceResolvedTypeParameterDefault(typeParameter);
        return ReferenceEquals(resolved, GetInterfaceCircularDefaultType()) ? null : resolved;
    }

    private Type? GetInterfaceResolvedTypeParameterDefault(Type typeParameter)
    {
        TypeParameter parameter = typeParameter.AsTypeParameter();
        if (parameter.ResolvedDefaultType is not null)
        {
            return parameter.ResolvedDefaultType;
        }

        Node? defaultDeclaration = null;
        Node[]? declarations = typeParameter.SymbolValue?.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (declarations[index] is TypeParameterDeclaration declaration &&
                    declaration.DefaultType is not null)
                {
                    defaultDeclaration = declaration.DefaultType;
                    break;
                }
            }
        }

        if (defaultDeclaration is null)
        {
            return null;
        }

        if (!_interfaceDefaultResolutionStack.Add(typeParameter))
        {
            parameter.ResolvedDefaultType = GetInterfaceCircularDefaultType();
            return parameter.ResolvedDefaultType;
        }

        try
        {
            parameter.ResolvedDefaultType = GetTypeFromTypeNode(defaultDeclaration);
            return parameter.ResolvedDefaultType;
        }
        finally
        {
            _ = _interfaceDefaultResolutionStack.Remove(typeParameter);
        }
    }

    private void EnsureInterfaceTypeParameterDefaultResolved(Type typeParameter)
    {
        _ = GetInterfaceResolvedTypeParameterDefault(typeParameter);
    }

    private Type GetInterfaceCircularDefaultType()
    {
        return _interfaceCircularDefaultType ??= NewIntrinsicType(TypeFlags.Never, "circular");
    }
}
