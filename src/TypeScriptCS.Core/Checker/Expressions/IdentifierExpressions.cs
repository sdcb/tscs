// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkIdentifier, isReadonlySymbol,
// getControlFlowContainer, isInAmbientOrTypeNode, containsUndefinedType) and
// internal/checker/utilities.go (isInTypeQuery). Assignment, assignment-target,
// narrowing, and control-flow helpers are consumed from the shared Checker/Flow slice.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports source identifier checking over the shared
// NameResolution, Symbols, Program, Diagnostics, and Flow state. Aliases, JSDoc
// deprecation, unsupported flow nodes, and unported automatic typing fail explicitly.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using BinderHelpers = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Ports the supported source-identifier path of upstream <c>checkIdentifier</c>.</summary>
    private Type CheckIdentifier(Node node, CheckMode checkMode)
    {
        if (IsThisInTypeQuery(node))
        {
            throw UnsupportedIdentifierFeature("this in a type query");
        }

        Symbol symbol = GetResolvedSymbol(node);
        if (ReferenceEquals(symbol, UnknownSymbol))
        {
            return RequireInitializedType(ErrorType, nameof(ErrorType));
        }

        // Upstream reports block-scoped declaration order during successful name
        // resolution, before assignment validation and control-flow analysis.
        CheckResolvedBlockScopedVariableForIdentifier(symbol, node);

        if (ReferenceEquals(symbol, ArgumentsSymbol))
        {
            throw UnsupportedIdentifierFeature("the implicit arguments symbol type");
        }

        if ((symbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedIdentifierFeature("alias resolution and deprecation checks");
        }

        // Upstream calls markLinkedReferences here. For a non-alias symbol that
        // call reaches markAliasReferenced, whose IsNonLocalAlias guard is false;
        // alias symbols were rejected above before that tracking could be omitted.

        Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol)
            ?? throw new InvalidOperationException("Resolved identifier symbol has no export symbol.");
        if ((localOrExportSymbol.Flags() & SymbolFlags.Alias) != 0)
        {
            throw UnsupportedIdentifierFeature("alias resolution and deprecation checks");
        }

        Node? declaration = localOrExportSymbol.ValueDeclaration();
        Node? immediateDeclaration = declaration;
        if (declaration is not null && declaration.Kind == Kind.BindingElement)
        {
            throw UnsupportedIdentifierFeature("binding-element identifier checking");
        }

        if (declaration is not null && HasUnsupportedDeprecationMetadata(declaration))
        {
            throw UnsupportedIdentifierFeature("JSDoc deprecation suggestions");
        }

        Type t = GetNarrowedTypeOfSymbol(localOrExportSymbol, node);
        AssignmentKind assignmentKind = GetAssignmentTargetKind(node);
        if (assignmentKind != AssignmentKind.None)
        {
            if ((localOrExportSymbol.Flags() & SymbolFlags.Variable) == 0 &&
                !(AstHelpers.IsInJSFile(node) &&
                  (localOrExportSymbol.Flags() & SymbolFlags.ValueModule) != 0))
            {
                Message assignmentError;
                if ((localOrExportSymbol.Flags() & SymbolFlags.Enum) != 0)
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAnEnum;
                }
                else if ((localOrExportSymbol.Flags() & SymbolFlags.Class) != 0)
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAClass;
                }
                else if ((localOrExportSymbol.Flags() & SymbolFlags.Module) != 0)
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsANamespace;
                }
                else if ((localOrExportSymbol.Flags() & SymbolFlags.Function) != 0)
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAFunction;
                }
                else if ((localOrExportSymbol.Flags() & SymbolFlags.Alias) != 0)
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsAnImport;
                }
                else
                {
                    assignmentError = DiagnosticMessages.CannotAssignTo0BecauseItIsNotAVariable;
                }

                _ = Error(node, assignmentError, SymbolToString(symbol));
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            if (IsReadonlySymbol(localOrExportSymbol))
            {
                Message readonlyError = (localOrExportSymbol.Flags() & SymbolFlags.Variable) != 0
                    ? DiagnosticMessages.CannotAssignTo0BecauseItIsAConstant
                    : DiagnosticMessages.CannotAssignTo0BecauseItIsAReadOnlyProperty;
                _ = Error(node, readonlyError, SymbolToString(symbol));
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }
        }

        bool isAlias = (localOrExportSymbol.Flags() & SymbolFlags.Alias) != 0;
        if ((localOrExportSymbol.Flags() & SymbolFlags.Variable) != 0)
        {
            if (assignmentKind == AssignmentKind.Definite)
            {
                if (IsInCompoundLikeAssignment(node))
                {
                    return GetBaseTypeOfLiteralTypeExpression(t);
                }

                return t;
            }
        }
        else if (isAlias)
        {
            throw UnsupportedIdentifierFeature("alias declaration lookup");
        }
        else
        {
            return t;
        }

        if (declaration is null)
        {
            return t;
        }

        // An unannotated, uninitialized declaration requires upstream autoType
        // control-flow typing. The shared Symbols slice either rejects that
        // inference or lacks the autoType value, so block this path before an
        // implicit any can escape through an identifier.
        if (declaration.Kind == Kind.VariableDeclaration &&
            NodeAccessors.Type(declaration) is null &&
            NodeAccessors.Initializer(declaration) is null)
        {
            throw UnsupportedIdentifierFeature("control-flow auto typing for an uninitialized variable");
        }

        t = GetNarrowableTypeForReferenceForFlow(t, node);
        bool isParameter = AstHelpers.GetRootDeclaration(declaration).Kind == Kind.Parameter;
        Node? declarationContainer = GetControlFlowContainer(declaration);
        Node? flowContainer = GetControlFlowContainer(node);
        bool isOuterVariable = !ReferenceEquals(flowContainer, declarationContainer);
        if (isOuterVariable)
        {
            throw UnsupportedIdentifierFeature("control flow across a function or module boundary");
        }

        bool isSpreadDestructuringAssignmentTarget =
            node.Parent is not null &&
            node.Parent.Parent is not null &&
            AstHelpers.IsSpreadAssignment(node.Parent) &&
            IsDestructuringAssignmentTargetForFlow(node.Parent.Parent);
        bool isModuleExports = (symbol.Flags() & SymbolFlags.ModuleExports) != 0;
        Type? autoType = AutoType;
        bool typeIsAutomatic = ReferenceEquals(t, autoType);
        bool isAutomaticTypeInNonNull = typeIsAutomatic && node.Parent?.Kind == Kind.NonNullExpression;

        bool assumeInitialized = isParameter ||
            isAlias ||
            (isOuterVariable && immediateDeclaration is not null) ||
            isSpreadDestructuringAssignmentTarget ||
            isModuleExports ||
            IsSameScopedBindingElement(node, declaration) ||
            (!typeIsAutomatic &&
             (!StrictNullChecks ||
              (t.Flags() & (TypeFlags.AnyOrUnknown | TypeFlags.Void)) != 0 ||
              IsInTypeQuery(node) ||
              IsInAmbientOrTypeNode(node) ||
              node.Parent?.Kind == Kind.ExportSpecifier)) ||
            node.Parent?.Kind == Kind.NonNullExpression ||
            (declaration.Kind == Kind.VariableDeclaration &&
             ((VariableDeclaration)declaration).ExclamationToken is not null) ||
            (declaration.Flags & NodeFlags.Ambient) != 0;

        Type initialType;
        Type flowType;
        if (isAutomaticTypeInNonNull)
        {
            initialType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        }
        else if (assumeInitialized && isParameter)
        {
            initialType = RemoveOptionalityFromDeclaredTypeForIdentifier(t, declaration);
        }
        else if (assumeInitialized)
        {
            initialType = t;
        }
        else if (typeIsAutomatic)
        {
            initialType = RequireInitializedType(UndefinedType, nameof(UndefinedType));
        }
        else
        {
            initialType = GetOptionalType(t, isProperty: false);
        }

        if (isAutomaticTypeInNonNull)
        {
            flowType = GetNonNullableType(
                GetFlowTypeOfReferenceEx(node, t, initialType, flowContainer, null));
        }
        else
        {
            flowType = GetFlowTypeOfReferenceEx(node, t, initialType, flowContainer, null);
        }

        if (typeIsAutomatic)
        {
            throw UnsupportedIdentifierFeature("automatic/evolving array control-flow typing");
        }

        if (!assumeInitialized &&
            !ContainsUndefinedTypeForIdentifier(t) &&
            ContainsUndefinedTypeForIdentifier(flowType))
        {
            _ = Error(node, DiagnosticMessages.Variable0IsUsedBeforeBeingAssigned, SymbolToString(symbol));
            return t;
        }

        if (assignmentKind != AssignmentKind.None)
        {
            return GetBaseTypeOfLiteralTypeExpression(flowType);
        }

        return flowType;
    }

    private Type GetNarrowedTypeOfSymbol(Symbol symbol, Node location)
    {
        _ = location;
        return GetTypeOfSymbol(symbol);
    }

    private static bool HasUnsupportedDeprecationMetadata(Node declaration) =>
        (declaration.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) != 0;

    private static bool IsSameScopedBindingElement(Node node, Node declaration)
    {
        _ = node;
        _ = declaration;
        return false;
    }

    private bool IsReadonlySymbol(Symbol symbol)
    {
        if ((symbol.CheckFlags() & CheckFlags.Readonly) != 0 ||
            ((symbol.Flags() & SymbolFlags.Property) != 0 &&
             (GetDeclarationModifierFlagsFromSymbol(symbol) & ModifierFlags.Readonly) != 0) ||
            ((symbol.Flags() & SymbolFlags.Variable) != 0 &&
             (GetDeclarationNodeFlagsFromSymbol(symbol) & NodeFlags.Constant) != 0) ||
            ((symbol.Flags() & SymbolFlags.Accessor) != 0 &&
             (symbol.Flags() & SymbolFlags.SetAccessor) == 0) ||
            (symbol.Flags() & SymbolFlags.EnumMember) != 0)
        {
            return true;
        }

        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (declarations[index].Kind == Kind.CallExpression)
                {
                    throw UnsupportedIdentifierFeature("readonly Object.defineProperty assignment analysis");
                }
            }
        }

        return false;
    }

    private Node? GetControlFlowContainer(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if ((AstHelpers.IsFunctionLikeKind(current.Kind) &&
                 BinderHelpers.GetImmediatelyInvokedFunctionExpression(current) is null) ||
                current.Kind is Kind.ModuleBlock or Kind.SourceFile or Kind.PropertyDeclaration)
            {
                return current;
            }
        }

        return null;
    }

    private Type RemoveOptionalityFromDeclaredTypeForIdentifier(Type declaredType, Node declaration)
    {
        bool removeUndefined = StrictNullChecks &&
            declaration.Kind == Kind.Parameter &&
            NodeAccessors.Initializer(declaration) is not null &&
            HasTypeFacts(declaredType, TypeFacts.IsUndefined);
        if (!removeUndefined)
        {
            return declaredType;
        }

        throw UnsupportedIdentifierFeature("parameter initializer undefined-flow analysis");
    }

    private static bool IsInAmbientOrTypeNode(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if ((current.Flags & NodeFlags.Ambient) != 0 ||
                current.Kind is Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration or
                    Kind.JSTypeAliasDeclaration or Kind.TypeLiteral)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInTypeQuery(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            switch (current.Kind)
            {
                case Kind.TypeQuery:
                    return true;
                case Kind.Identifier:
                case Kind.QualifiedName:
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    private static bool ContainsUndefinedTypeForIdentifier(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            type = type.Types()![0];
        }

        return (type.Flags() & TypeFlags.Undefined) != 0;
    }

    private static NotSupportedException UnsupportedIdentifierFeature(string feature) =>
        new(feature + " is outside the Checker/Expressions identifier slice.");
}
