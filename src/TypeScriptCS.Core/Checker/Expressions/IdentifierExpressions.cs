// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkIdentifier, getTypeOfAlias,
// shouldMarkIdentifierAliasReferenced, markLinkedReferences identifier path,
// markIdentifierAliasReferenced, markAliasReferenced, markAliasSymbolAsReferenced,
// isUncalledFunctionReference, hasMatchingArgument, isReadonlySymbol,
// getControlFlowContainer, isInAmbientOrTypeNode, containsUndefinedType) and
// internal/checker/utilities.go (isInTypeQuery). Assignment, assignment-target,
// narrowing, and control-flow helpers are consumed from the shared Checker/Flow slice.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports source identifier checking over the shared
// NameResolution, Symbols, Program, Diagnostics, AliasResolution, and Flow state,
// including real alias type lookup, referenced-alias tracking, and JSDoc deprecation
// suggestions, closure flow-container extension, assignment-position scanning, and
// automatic/evolving-array flow conversion. Remaining flow boundaries fail explicitly.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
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

        if (ShouldMarkIdentifierAliasReferenced(node))
        {
            MarkLinkedReferencesForIdentifier(node);
        }

        Symbol localOrExportSymbol = GetExportSymbolOfValueSymbolIfExported(symbol)
            ?? throw new InvalidOperationException("Resolved identifier symbol has no export symbol.");
        Symbol targetSymbol = ResolveAliasWithDeprecationCheckForIdentifier(localOrExportSymbol, node);
        if (targetSymbol.Declarations() is { Length: > 0 } targetDeclarations &&
            IsDeprecatedSymbol(targetSymbol) &&
            IsUncalledFunctionReferenceForIdentifier(node, targetSymbol))
        {
            _ = AddDeprecatedSuggestion(node, targetDeclarations, NodeAccessors.Text(node));
        }

        Node? declaration = localOrExportSymbol.ValueDeclaration();
        Node? immediateDeclaration = declaration;
        if (declaration is not null && declaration.Kind == Kind.BindingElement)
        {
            throw UnsupportedIdentifierFeature("binding-element identifier checking");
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
            declaration = GetDeclarationOfAliasSymbol(symbol);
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
        bool isSpreadDestructuringAssignmentTarget =
            node.Parent is not null &&
            node.Parent.Parent is not null &&
            AstHelpers.IsSpreadAssignment(node.Parent) &&
            IsDestructuringAssignmentTargetForFlow(node.Parent.Parent);
        bool isModuleExports = (symbol.Flags() & SymbolFlags.ModuleExports) != 0;
        bool typeIsAutomatic = ReferenceEquals(t, AutoType) || ReferenceEquals(t, AutoArrayType);
        bool isAutomaticTypeInNonNull = typeIsAutomatic && node.Parent?.Kind == Kind.NonNullExpression;

        // When the control flow originates in a function expression, arrow function, method, or accessor,
        // extend the origin to the enclosing container when the closed-over value is immutable or is read
        // after its last assignment in the declaring container.
        while (flowContainer is not null &&
               !ReferenceEquals(flowContainer, declarationContainer) &&
               (AstHelpers.IsFunctionExpression(flowContainer) ||
                AstHelpers.IsArrowFunction(flowContainer) ||
                AstHelpers.IsObjectLiteralOrClassExpressionMethodOrAccessor(flowContainer)) &&
               ((IsConstantVariable(localOrExportSymbol) && !ReferenceEquals(t, AutoArrayType)) ||
                (IsParameterOrMutableLocalVariable(localOrExportSymbol) &&
                 IsPastLastAssignment(localOrExportSymbol, node))))
        {
            flowContainer = GetControlFlowContainer(flowContainer);
        }

        // Uninitialized variables can only be diagnosed when the flow graph from the declaration
        // is fully covered by the analyzed container.
        bool isNeverInitialized =
            immediateDeclaration is not null &&
            immediateDeclaration.Kind == Kind.VariableDeclaration &&
            immediateDeclaration.Parent?.Parent is not null &&
            immediateDeclaration.Parent.Parent.Kind is not (Kind.ForInStatement or Kind.ForOfStatement) &&
            NodeAccessors.Initializer(immediateDeclaration) is null &&
            ((VariableDeclaration)immediateDeclaration).ExclamationToken is null &&
            IsMutableLocalVariableDeclaration(immediateDeclaration) &&
            !IsSymbolAssignedDefinitely(symbol);

        bool assumeInitialized = isParameter ||
            isAlias ||
            (isOuterVariable && !isNeverInitialized) ||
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

        if (!IsEvolvingArrayOperationTarget(node) && typeIsAutomatic)
        {
            if (ReferenceEquals(flowType, AutoType) || ReferenceEquals(flowType, AutoArrayType))
            {
                if (NoImplicitAny)
                {
                    _ = Error(
                        AstHelpers.GetNameOfDeclaration(declaration),
                        DiagnosticMessages.Variable0ImplicitlyHasType1InSomeLocationsWhereItsTypeCannotBeDetermined,
                        SymbolToString(symbol),
                        TypeToString(flowType));
                    _ = Error(
                        node,
                        DiagnosticMessages.Variable0ImplicitlyHasAn1Type,
                        SymbolToString(symbol),
                        TypeToString(flowType));
                }

                return ConvertAutoToAnyForFlow(flowType);
            }
        }
        else if (!assumeInitialized &&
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
        return (symbol.Flags() & SymbolFlags.Alias) != 0
            ? GetTypeOfAliasForIdentifier(symbol)
            : GetTypeOfSymbol(symbol);
    }

    private static bool IsSameScopedBindingElement(Node node, Node declaration)
    {
        _ = node;
        _ = declaration;
        return false;
    }

    /// <summary>Ports upstream <c>getTypeOfAlias</c> for identifier type resolution.</summary>
    private Type GetTypeOfAliasForIdentifier(Symbol symbol)
    {
        ValueSymbolLinks links = ValueSymbolLinks.Get(symbol);
        if (links.ResolvedType is null)
        {
            if (!PushTypeResolution(symbol, TypeSystemPropertyName.Type))
            {
                return RequireInitializedType(ErrorType, nameof(ErrorType));
            }

            Symbol? exportSymbol;
            try
            {
                (Symbol? resolved, bool ok) = ResolveAlias(symbol);
                Symbol targetSymbol = ok && resolved is not null ? resolved : GetUnknownSymbol();
                exportSymbol = GetDeclarationOfAliasSymbol(symbol) is { } declaration
                    ? GetTargetOfAliasDeclaration(declaration, dontRecursivelyResolve: false)
                    : null;
                if (links.ResolvedType is null)
                {
                    links.ResolvedType =
                        (GetSymbolFlagsForAliasResolution(targetSymbol) & SymbolFlags.Value) != 0
                            ? GetTypeOfSymbol(targetSymbol)
                            : RequireInitializedType(ErrorType, nameof(ErrorType));
                }
            }
            catch
            {
                PopTypeResolutionAfterFailure(symbol, TypeSystemPropertyName.Type);
                throw;
            }

            if (!PopTypeResolution())
            {
                _ = ReportCircularityError(exportSymbol ?? symbol);
                if (links.ResolvedType is null)
                {
                    links.ResolvedType = RequireInitializedType(ErrorType, nameof(ErrorType));
                }

                return links.ResolvedType;
            }
        }

        return links.ResolvedType;
    }

    private static bool ShouldMarkIdentifierAliasReferenced(Node node)
    {
        Node? parent = node.Parent;
        if (parent is not null)
        {
            if (parent is PropertyAccessExpression access && ReferenceEquals(access.Expression, node))
            {
                return false;
            }

            if (parent is ExportSpecifier specifier && specifier.IsTypeOnly)
            {
                return false;
            }

            if (parent.Parent?.Parent is ExportDeclaration declaration && declaration.IsTypeOnly)
            {
                return false;
            }
        }

        return true;
    }

    private void MarkLinkedReferencesForIdentifier(Node location)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if ((location.Flags & NodeFlags.Ambient) != 0 &&
            !AstHelpers.IsPropertySignatureDeclaration(location) &&
            !AstHelpers.IsPropertyDeclaration(location))
        {
            return;
        }

        MarkIdentifierAliasReferenced(location);
    }

    private void MarkIdentifierAliasReferenced(Node location)
    {
        if (IsThisInTypeQuery(location))
        {
            return;
        }

        Symbol symbol = GetResolvedSymbol(location);
        if (!ReferenceEquals(symbol, ArgumentsSymbol) &&
            !ReferenceEquals(symbol, UnknownSymbol))
        {
            MarkAliasReferenced(symbol, location);
        }
    }

    private void MarkAliasReferenced(Symbol symbol, Node location)
    {
        if (!CanCollectSymbolAliasAccessibilityData)
        {
            return;
        }

        if (AstHelpers.IsNonLocalAlias(symbol, SymbolFlags.Value) &&
            !IsInTypeQuery(location))
        {
            (Symbol? resolved, bool ok) = ResolveAlias(symbol);
            Symbol target = ok && resolved is not null ? resolved : GetUnknownSymbol();
            if ((GetSymbolFlagsForAliasResolutionEx(
                    symbol,
                    excludeTypeOnlyMeanings: true,
                    excludeLocalMeanings: false) &
                 (SymbolFlags.Value | SymbolFlags.ExportValue)) != 0)
            {
                CompilerOptions options = CompilerOptions ??= new CompilerOptions();
                Symbol exportedTarget = GetExportSymbolOfValueSymbolIfExported(target) ?? target;
                if (options.GetIsolatedModules() ||
                    options.ShouldPreserveConstEnums() && IsExportOrExportExpression(location) ||
                    !IsConstEnumOrConstEnumOnlyModule(exportedTarget))
                {
                    MarkAliasSymbolAsReferenced(symbol);
                }
            }
        }
    }

    private void MarkAliasSymbolAsReferenced(Symbol symbol)
    {
        AliasSymbolLinks links = AliasSymbolLinks.Get(symbol);
        if (links.Referenced)
        {
            return;
        }

        links.Referenced = true;
        Node node = GetDeclarationOfAliasSymbol(symbol)
            ?? throw new InvalidOperationException("Unexpected nil in markAliasSymbolAsReferenced");
        if (AstHelpers.IsInternalModuleImportEqualsDeclaration(node))
        {
            (Symbol? resolved, bool ok) = ResolveAlias(symbol);
            Symbol resolvedSymbol = ok && resolved is not null ? resolved : GetUnknownSymbol();
            if ((GetSymbolFlagsForAliasResolution(resolvedSymbol) & SymbolFlags.Value) != 0)
            {
                Node moduleReference = ((ImportEqualsDeclaration)node).ModuleReference
                    ?? throw new InvalidOperationException("ImportEqualsDeclaration has no module reference.");
                Node left = GetFirstIdentifierForEntityName(moduleReference);
                MarkIdentifierAliasReferenced(left);
            }
        }
    }

    private static bool IsConstEnumOrConstEnumOnlyModule(Symbol symbol) =>
        (symbol.Flags() & (SymbolFlags.ConstEnum | SymbolFlags.ConstEnumOnlyModule)) != 0;

    private bool IsUncalledFunctionReferenceForIdentifier(Node node, Symbol symbol)
    {
        if ((symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0)
        {
            Node? parent = node.Parent;
            while (parent is not null && AstHelpers.IsAccessExpression(parent))
            {
                parent = parent.Parent;
            }

            parent ??= node.Parent;
            if (parent is not null && IsCallLikeExpressionForIdentifier(parent))
            {
                return IsCallOrNewExpressionForIdentifier(parent) &&
                    node.Kind == Kind.Identifier &&
                    HasMatchingArgumentForIdentifier(parent, node);
            }

            Node[]? declarations = symbol.Declarations();
            if (declarations is null)
            {
                return true;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (AstHelpers.IsFunctionLikeKind(declaration.Kind) &&
                    !IsDeprecatedDeclaration(declaration))
                {
                    return false;
                }
            }

            return true;
        }

        return true;
    }

    private static bool IsCallLikeExpressionForIdentifier(Node node)
    {
        switch (node.Kind)
        {
            case Kind.JsxOpeningElement:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxOpeningFragment:
            case Kind.CallExpression:
            case Kind.NewExpression:
            case Kind.TaggedTemplateExpression:
            case Kind.Decorator:
                return true;
            case Kind.BinaryExpression:
                return ((BinaryExpression)node).OperatorToken?.Kind == Kind.InstanceOfKeyword;
            default:
                return false;
        }
    }

    private static bool IsCallOrNewExpressionForIdentifier(Node node) =>
        node.Kind is Kind.CallExpression or Kind.NewExpression;

    private bool HasMatchingArgumentForIdentifier(Node expression, Node reference)
    {
        Node[]? arguments = NodeAccessors.Arguments(expression);
        if (arguments is not null)
        {
            for (int index = 0; index < arguments.Length; index++)
            {
                Node argument = arguments[index];
                if (IsOrContainsMatchingReferenceForIdentifier(reference, argument) ||
                    OptionalChainContainsReference(argument, reference))
                {
                    return true;
                }
            }
        }

        if (NodeAccessors.Expression(expression) is PropertyAccessExpression
            {
                Expression: { } receiver,
            } &&
            IsOrContainsMatchingReferenceForIdentifier(reference, receiver))
        {
            return true;
        }

        return false;
    }

    private bool IsOrContainsMatchingReferenceForIdentifier(Node source, Node target) =>
        IsMatchingFlowReference(source, target) ||
        ContainsMatchingReferenceForIdentifier(source, target);

    private bool ContainsMatchingReferenceForIdentifier(Node source, Node target)
    {
        while (AstHelpers.IsAccessExpression(source))
        {
            source = NodeAccessors.Expression(source)
                ?? throw new InvalidOperationException("Access expression has no base expression.");
            if (IsMatchingFlowReference(source, target))
            {
                return true;
            }
        }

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
