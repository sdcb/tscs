// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkUnusedIdentifiers, isReferenced, reportUnusedVariable, reportUnused,
// unusedIsError, checkUnusedClassMembers, checkUnusedLocalsAndParameters,
// reportUnusedLocal, reportUnusedVariables, reportUnusedParameters,
// reportUnusedBindingElements, reportUnusedVariableDeclarations,
// isUnreferencedVariableDeclaration, reportUnusedImports,
// isIdentifierThatStartsWithUnderscore, importClauseFromImported,
// checkUnusedInferTypeParameter, checkUnusedTypeParameters, and
// isUnreferencedTypeParameter) and
// .reference/TypeScript/tsc/internal/checker/utilities.go
// (rangeOfTypeParameters and allDeclarationsInSameSourceFile).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the unused-identifier pass to C# over the
// existing checker symbol, reference-link, diagnostic, and source-file link state.
// The independent entry runs the migrated type-check stage first without touching
// Checker/SourceChecking, then applies the upstream unused pass and per-file guard.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using DiagnosticsCollection = TypeScriptCS.Ast.DiagnosticsCollection;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Runs the unused-identifier pass after the normal type-check stage and returns
    /// checker diagnostics for the source file. This independent entry mirrors the
    /// upstream <c>getDiagnostics</c> ordering while leaving SourceChecking unchanged.
    /// </summary>
    internal Diagnostic[]? CheckUnusedIdentifiersAndGetDiagnostics(SourceFile sourceFile) =>
        CheckUnusedIdentifiersAndGetDiagnostics(sourceFile, Diagnostics);

    /// <summary>
    /// Runs the unused-identifier pass for either the error or suggestion collection,
    /// including the upstream option and suggestion-collection activation condition.
    /// </summary>
    internal Diagnostic[]? CheckUnusedIdentifiersAndGetDiagnostics(
        SourceFile sourceFile,
        DiagnosticsCollection collection)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(collection);
        CompilerOptions options = RequireSourceCheckingOptions();
        bool checkUnused = options.NoUnusedLocals.IsTrue() ||
            options.NoUnusedParameters.IsTrue() ||
            ReferenceEquals(collection, SuggestionDiagnostics);

        CheckSourceFile(sourceFile, checkUnused: false);
        SourceFileLinks links = GetSourceFileLinks(sourceFile);
        if (checkUnused && !links.UnusedChecked)
        {
            if (!sourceFile.IsDeclarationFile)
            {
                CheckUnusedIdentifiers(links.IdentifierCheckNodes);
            }

            links.UnusedChecked = true;
        }

        return collection.GetDiagnosticsForFile(sourceFile);
    }

    /// <summary>Ports upstream <c>checkUnusedIdentifiers</c> dispatch in registration order.</summary>
    internal void CheckUnusedIdentifiers(Node[]? potentiallyUnusedIdentifiers)
    {
        if (potentiallyUnusedIdentifiers is null)
        {
            return;
        }

        for (int index = 0; index < potentiallyUnusedIdentifiers.Length; index++)
        {
            Node node = potentiallyUnusedIdentifiers[index];
            switch (node.Kind)
            {
                case Kind.ClassDeclaration:
                case Kind.ClassExpression:
                    CheckUnusedClassMembers(node);
                    CheckUnusedTypeParameters(node);
                    break;
                case Kind.SourceFile:
                case Kind.ModuleDeclaration:
                case Kind.Block:
                case Kind.CaseBlock:
                case Kind.ForStatement:
                case Kind.ForInStatement:
                case Kind.ForOfStatement:
                case Kind.ClassStaticBlockDeclaration:
                    CheckUnusedLocalsAndParameters(node);
                    break;
                case Kind.Constructor:
                case Kind.FunctionExpression:
                case Kind.FunctionDeclaration:
                case Kind.ArrowFunction:
                case Kind.MethodDeclaration:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                    // Only report unused parameters on the implementation, not overloads.
                    if (NodeAccessors.Body(node) is not null)
                    {
                        CheckUnusedLocalsAndParameters(node);
                    }

                    CheckUnusedTypeParameters(node);
                    break;
                case Kind.MethodSignature:
                case Kind.CallSignature:
                case Kind.ConstructSignature:
                case Kind.FunctionType:
                case Kind.ConstructorType:
                case Kind.TypeAliasDeclaration:
                case Kind.JSTypeAliasDeclaration:
                case Kind.InterfaceDeclaration:
                    CheckUnusedTypeParameters(node);
                    break;
                case Kind.InferType:
                    CheckUnusedInferTypeParameter(node);
                    break;
                default:
                    throw new InvalidOperationException("Unhandled case in CheckUnusedIdentifiers");
            }
        }
    }

    /// <summary>Ports upstream <c>isReferenced</c> using recorded symbol reference meanings.</summary>
    private bool IsReferenced(Symbol symbol) => GetSymbolReferenceKinds(symbol) != 0;

    /// <summary>Ports upstream <c>reportUnusedVariable</c> binding-root lifting.</summary>
    private void ReportUnusedVariable(Node location, Diagnostic diagnostic)
    {
        while (AstApi.IsBindingElement(location) || AstApi.IsBindingPattern(location))
        {
            location = location.Parent
                ?? throw new InvalidOperationException("Binding node has no parent.");
        }

        ReportUnused(
            location,
            AstApi.IsParameterDeclaration(location) ? UnusedKind.Parameter : UnusedKind.Local,
            diagnostic);
    }

    /// <summary>Ports upstream <c>reportUnused</c> error/suggestion routing and ambient gating.</summary>
    private void ReportUnused(Node location, UnusedKind kind, Diagnostic diagnostic)
    {
        if ((location.Flags & (NodeFlags.Ambient | NodeFlags.ThisNodeOrAnySubNodesHasError)) == 0)
        {
            if (UnusedIsError(kind))
            {
                _ = AddDiagnostic(diagnostic);
            }
            else
            {
                Diagnostic suggestion = diagnostic.Clone();
                suggestion.SetCategory(Category.Suggestion);
                _ = AddSuggestionDiagnostic(suggestion);
            }
        }
    }

    /// <summary>Ports upstream <c>unusedIsError</c> option selection.</summary>
    private bool UnusedIsError(UnusedKind kind)
    {
        return kind switch
        {
            UnusedKind.Local => CompilerOptions!.NoUnusedLocals.IsTrue(),
            UnusedKind.Parameter => CompilerOptions!.NoUnusedParameters.IsTrue(),
            _ => throw new InvalidOperationException("Unhandled case in UnusedIsError"),
        };
    }

    /// <summary>Ports upstream <c>checkUnusedClassMembers</c> in member order.</summary>
    private void CheckUnusedClassMembers(Node node)
    {
        Node[]? members = NodeAccessors.Members(node);
        if (members is null)
        {
            return;
        }

        for (int index = 0; index < members.Length; index++)
        {
            Node member = members[index];
            switch (member.Kind)
            {
                case Kind.MethodDeclaration:
                case Kind.PropertyDeclaration:
                case Kind.GetAccessor:
                case Kind.SetAccessor:
                {
                    if (AstApi.IsSetAccessorDeclaration(member) &&
                        (RequireDeclarationSymbol(member).Flags() & SymbolFlags.GetAccessor) != 0)
                    {
                        break; // Already would have reported an error on the getter.
                    }

                    Symbol symbol = RequireMergedSymbolOfDeclaration(member);
                    Node? name = NodeAccessors.Name(member);
                    if (!IsReferenced(symbol) &&
                        (AstApi.HasSyntacticModifier(member, ModifierFlags.Private) ||
                         name is not null && AstApi.IsPrivateIdentifier(name)) &&
                        (member.Flags & NodeFlags.Ambient) == 0)
                    {
                        ReportUnused(
                            member,
                            UnusedKind.Local,
                            NewDiagnosticForNode(
                                name,
                                DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead,
                                SymbolToStringForUnused(symbol)));
                    }

                    break;
                }
                case Kind.Constructor:
                {
                    Node[]? parameters = ((ConstructorDeclaration)member).Parameters?.Nodes;
                    if (parameters is null)
                    {
                        break;
                    }

                    for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
                    {
                        Node parameter = parameters[parameterIndex];
                        Symbol parameterSymbol = RequireDeclarationSymbol(parameter);
                        if (!IsReferenced(parameterSymbol) &&
                            AstApi.HasSyntacticModifier(parameter, ModifierFlags.Private))
                        {
                            ReportUnused(
                                parameter,
                                UnusedKind.Local,
                                NewDiagnosticForNode(
                                    NodeAccessors.Name(parameter),
                                    DiagnosticMessages.Property0IsDeclaredButItsValueIsNeverRead,
                                    AstApi.SymbolName(parameterSymbol)));
                        }
                    }

                    break;
                }
                case Kind.IndexSignature:
                case Kind.SemicolonClassElement:
                case Kind.ClassStaticBlockDeclaration:
                case Kind.JSTypeAliasDeclaration:
                    // Can't be private.
                    break;
                default:
                    throw new InvalidOperationException("Unhandled case in CheckUnusedClassMembers");
            }
        }
    }

    /// <summary>Ports upstream <c>checkUnusedLocalsAndParameters</c> filtering and grouping.</summary>
    private void CheckUnusedLocalsAndParameters(Node node)
    {
        var variableParents = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        var variableParentOrder = new List<Node>();
        Dictionary<Node, List<Node>>? importClauses = null;

        SymbolTable? locals = NodeAccessors.LocalsContainerData(node)?.Locals;
        foreach ((_, Symbol? candidate) in locals.All())
        {
            Symbol local = candidate
                ?? throw new InvalidOperationException("Local symbol table contains a null symbol.");
            SymbolFlags referenceKinds = GetSymbolReferenceKinds(local);
            SymbolFlags localFlags = local.Flags();
            if (((localFlags & SymbolFlags.TypeParameter) != 0 &&
                 ((localFlags & SymbolFlags.Variable) == 0 ||
                  (referenceKinds & SymbolFlags.Variable) != 0)) ||
                ((localFlags & SymbolFlags.TypeParameter) == 0 &&
                 (referenceKinds != 0 ||
                  local.ExportSymbol() is not null ||
                  (localFlags & SymbolFlags.ModuleExports) != 0)))
            {
                continue;
            }

            Node[]? declarations = local.Declarations();
            if (declarations is null)
            {
                continue;
            }

            for (int index = 0; index < declarations.Length; index++)
            {
                Node declaration = declarations[index];
                if (AstApi.IsVariableDeclaration(declaration) ||
                    AstApi.IsParameterDeclaration(declaration) ||
                    AstApi.IsBindingElement(declaration))
                {
                    Node variableParent = AstApi.GetRootDeclaration(declaration).Parent
                        ?? throw new InvalidOperationException("Variable declaration root has no parent.");
                    if (variableParents.Add(variableParent))
                    {
                        variableParentOrder.Add(variableParent);
                    }
                }
                else if (AstApi.IsImportClause(declaration) ||
                         AstApi.IsImportSpecifier(declaration) ||
                         AstApi.IsNamespaceImport(declaration))
                {
                    if (!IsIdentifierThatStartsWithUnderscore(NodeAccessors.Name(declaration)))
                    {
                        importClauses ??= new Dictionary<Node, List<Node>>(ReferenceEqualityComparer.Instance);
                        Node importClause = ImportClauseFromImported(declaration);
                        if (!importClauses.TryGetValue(importClause, out List<Node>? unuseds))
                        {
                            unuseds = [];
                            importClauses.Add(importClause, unuseds);
                        }

                        unuseds.Add(declaration);
                    }
                }
                else if (!AstApi.IsTypeParameterDeclaration(declaration) &&
                         !AstApi.IsAmbientModule(declaration))
                {
                    ReportUnusedLocal(declaration, AstApi.SymbolName(local));
                }
            }
        }

        for (int index = 0; index < variableParentOrder.Count; index++)
        {
            Node declaration = variableParentOrder[index];
            if (AstApi.IsVariableDeclarationList(declaration))
            {
                ReportUnusedVariables(declaration);
            }
            else
            {
                ReportUnusedParameters(declaration);
            }
        }

        if (importClauses is not null)
        {
            foreach ((Node declaration, List<Node> unuseds) in importClauses)
            {
                ReportUnusedImports(declaration, unuseds);
            }
        }
    }

    /// <summary>Ports upstream <c>reportUnusedLocal</c> message and location selection.</summary>
    private void ReportUnusedLocal(Node node, string name)
    {
        Message message = IsTypeDeclaration(node)
            ? DiagnosticMessages.X0IsDeclaredButNeverUsed
            : DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead;
        ReportUnused(
            node,
            UnusedKind.Local,
            NewDiagnosticForNode(NodeAccessors.Name(node) ?? node, message, name));
    }

    /// <summary>Ports upstream <c>reportUnusedVariables</c> aggregate diagnostic selection.</summary>
    private void ReportUnusedVariables(Node node)
    {
        Node[]? declarations = ((VariableDeclarationList)node).Declarations?.Nodes;
        if (declarations is { Length: > 1 } &&
            AllDeclarationsAreUnreferenced(declarations))
        {
            ReportUnusedVariable(
                node,
                NewDiagnosticForNode(node, DiagnosticMessages.AllVariablesAreUnused));
        }
        else
        {
            ReportUnusedVariableDeclarations(declarations);
        }
    }

    /// <summary>Ports upstream <c>reportUnusedParameters</c>.</summary>
    private void ReportUnusedParameters(Node node)
    {
        ReportUnusedVariableDeclarations(NodeAccessors.Parameters(node));
    }

    /// <summary>Ports upstream <c>reportUnusedBindingElements</c> aggregate diagnostic selection.</summary>
    private void ReportUnusedBindingElements(Node node)
    {
        Node[]? declarations = NodeAccessors.Elements(node);
        if (declarations is { Length: > 1 } &&
            AllDeclarationsAreUnreferenced(declarations))
        {
            ReportUnusedVariable(
                node,
                NewDiagnosticForNode(node, DiagnosticMessages.AllDestructuredElementsAreUnused));
        }
        else
        {
            ReportUnusedVariableDeclarations(declarations);
        }
    }

    /// <summary>Ports upstream <c>reportUnusedVariableDeclarations</c> in declaration order.</summary>
    private void ReportUnusedVariableDeclarations(Node[]? declarations)
    {
        if (declarations is null)
        {
            return;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            Node? name = NodeAccessors.Name(declaration);
            if (name is not null)
            {
                Node parent = declaration.Parent
                    ?? throw new InvalidOperationException("Declaration has no parent.");
                if (BinderApi.IsParameterPropertyDeclaration(declaration, parent) ||
                    AstApi.IsThisParameter(declaration))
                {
                    continue;
                }

                if (AstApi.IsBindingPattern(name))
                {
                    ReportUnusedBindingElements(name);
                }
                else if (IsUnreferencedVariableDeclaration(declaration))
                {
                    ReportUnusedVariable(
                        declaration,
                        NewDiagnosticForNode(
                            name,
                            DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead,
                            NodeAccessors.Text(name)));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>isUnreferencedVariableDeclaration</c> and its exemptions.</summary>
    private bool IsUnreferencedVariableDeclaration(Node node)
    {
        Node? name = NodeAccessors.Name(node);
        if (name is null)
        {
            return true;
        }

        if (AstApi.IsBindingPattern(name))
        {
            Node[]? elements = NodeAccessors.Elements(name);
            return elements is null || AllDeclarationsAreUnreferenced(elements);
        }

        if ((GetSymbolReferenceKinds(RequireMergedSymbolOfDeclaration(node)) & SymbolFlags.Variable) != 0)
        {
            return false;
        }

        if (AstApi.IsBindingElement(node) &&
            node.Parent is { } bindingParent &&
            AstApi.IsObjectBindingPattern(bindingParent))
        {
            // In `{ a, ...b }`, `a` is considered used since it removes a property
            // from `b`. `b` may still be unused though.
            Node[]? elements = NodeAccessors.Elements(bindingParent);
            Node lastElement = elements is { Length: > 0 }
                ? elements[^1]
                : throw new InvalidOperationException("Object binding pattern has no last element.");
            if (!ReferenceEquals(node, lastElement) && HasDotDotDotToken(lastElement))
            {
                return false;
            }
        }

        if ((AstApi.IsParameterDeclaration(node) ||
             AstApi.IsVariableDeclaration(node) &&
             (IsForInOrOfStatement(node.Parent!.Parent!) ||
              (GetCombinedNodeFlagsCached(node) & NodeFlags.Using) != 0) ||
             AstApi.IsBindingElement(node) &&
             !(AstApi.IsObjectBindingPattern(node.Parent!) &&
               NodeAccessors.PropertyName(node) is null)) &&
            IsIdentifierThatStartsWithUnderscore(name))
        {
            return false;
        }

        return true;
    }

    /// <summary>Ports upstream <c>reportUnusedImports</c> aggregate and per-binding routing.</summary>
    private void ReportUnusedImports(Node node, List<Node> unuseds)
    {
        int declarationCount = NodeAccessors.Name(node) is not null ? 1 : 0;
        Node? namedBindings = ((ImportClause)node).NamedBindings;
        if (namedBindings is not null)
        {
            if (AstApi.IsNamespaceImport(namedBindings))
            {
                declarationCount++;
            }
            else
            {
                declarationCount += NodeAccessors.Elements(namedBindings)?.Length ?? 0;
            }
        }

        if (declarationCount > 1 && declarationCount == unuseds.Count)
        {
            ReportUnused(
                node,
                UnusedKind.Local,
                NewDiagnosticForNode(
                    node.Parent,
                    DiagnosticMessages.AllImportsInImportDeclarationAreUnused));
        }
        else
        {
            for (int index = 0; index < unuseds.Count; index++)
            {
                Node unused = unuseds[index];
                Node name = NodeAccessors.Name(unused)
                    ?? throw new InvalidOperationException("Import declaration has no name.");
                ReportUnusedLocal(unused, NodeAccessors.Text(name));
            }
        }
    }

    /// <summary>Ports upstream <c>checkUnusedInferTypeParameter</c>.</summary>
    private void CheckUnusedInferTypeParameter(Node node)
    {
        Node typeParameter = ((InferTypeNode)node).TypeParameter
            ?? throw new InvalidOperationException("InferTypeNode has no type parameter.");
        if (IsUnreferencedTypeParameter(typeParameter))
        {
            Node name = NodeAccessors.Name(typeParameter)
                ?? throw new InvalidOperationException("Inferred type parameter has no name.");
            ReportUnused(
                node,
                UnusedKind.Parameter,
                NewDiagnosticForNode(
                    name,
                    DiagnosticMessages.X0IsDeclaredButNeverUsed,
                    NodeAccessors.Text(name)));
        }
    }

    /// <summary>Ports upstream <c>checkUnusedTypeParameters</c> aggregate and per-parameter diagnostics.</summary>
    private void CheckUnusedTypeParameters(Node node)
    {
        if (!AllDeclarationsInSameSourceFile(RequireMergedSymbolOfDeclaration(node)))
        {
            return;
        }

        NodeList? typeParameterList = NodeAccessors.TypeParameterList(node);
        if (typeParameterList is null)
        {
            return;
        }

        Node[]? typeParameters = typeParameterList.Nodes;
        if (typeParameters is { Length: > 1 } &&
            AllTypeParametersAreUnreferenced(typeParameters))
        {
            SourceFile file = AstApi.GetSourceFileOfNode(node)
                ?? throw new InvalidOperationException("Type-parameter container is not in a source file.");
            TextRange location = RangeOfTypeParameters(file, typeParameterList);
            ReportUnused(
                node,
                UnusedKind.Parameter,
                AstApi.NewDiagnostic(file, location, DiagnosticMessages.AllTypeParametersAreUnused));
        }
        else if (typeParameters is not null)
        {
            for (int index = 0; index < typeParameters.Length; index++)
            {
                Node typeParameter = typeParameters[index];
                if (IsUnreferencedTypeParameter(typeParameter))
                {
                    Node name = NodeAccessors.Name(typeParameter)
                        ?? throw new InvalidOperationException("Type parameter has no name.");
                    ReportUnused(
                        node,
                        UnusedKind.Parameter,
                        NewDiagnosticForNode(
                            typeParameter,
                            DiagnosticMessages.X0IsDeclaredButNeverUsed,
                            NodeAccessors.Text(name)));
                }
            }
        }
    }

    /// <summary>Ports upstream <c>isUnreferencedTypeParameter</c>.</summary>
    private bool IsUnreferencedTypeParameter(Node typeParameter)
    {
        Symbol symbol = RequireMergedSymbol(RequireDeclarationSymbol(typeParameter), typeParameter);
        return (GetSymbolReferenceKinds(symbol) & SymbolFlags.TypeParameter) == 0 &&
            !IsIdentifierThatStartsWithUnderscore(NodeAccessors.Name(typeParameter));
    }

    private static bool IsIdentifierThatStartsWithUnderscore(Node? node)
    {
        if (node is null || !AstApi.IsIdentifier(node))
        {
            return false;
        }

        string text = NodeAccessors.Text(node);
        return text.Length != 0 && text[0] == '_';
    }

    private static Node ImportClauseFromImported(Node node)
    {
        return node.Kind switch
        {
            Kind.ImportClause => node,
            Kind.NamespaceImport => node.Parent
                ?? throw new InvalidOperationException("Namespace import has no import clause."),
            _ => node.Parent?.Parent
                ?? throw new InvalidOperationException("Import specifier has no import clause."),
        };
    }

    private bool AllDeclarationsAreUnreferenced(Node[] declarations)
    {
        for (int index = 0; index < declarations.Length; index++)
        {
            if (!IsUnreferencedVariableDeclaration(declarations[index]))
            {
                return false;
            }
        }

        return true;
    }

    private bool AllTypeParametersAreUnreferenced(Node[] typeParameters)
    {
        for (int index = 0; index < typeParameters.Length; index++)
        {
            if (!IsUnreferencedTypeParameter(typeParameters[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsForInOrOfStatement(Node node) =>
        node.Kind is Kind.ForInStatement or Kind.ForOfStatement;

    private static bool AllDeclarationsInSameSourceFile(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is { Length: > 1 })
        {
            SourceFile? sourceFile = null;
            for (int index = 0; index < declarations.Length; index++)
            {
                SourceFile? declarationSourceFile = AstApi.GetSourceFileOfNode(declarations[index]);
                if (index == 0)
                {
                    sourceFile = declarationSourceFile;
                }
                else if (!ReferenceEquals(declarationSourceFile, sourceFile))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static TextRange RangeOfTypeParameters(SourceFile sourceFile, NodeList typeParameters)
    {
        return new TextRange(
            typeParameters.Pos() - 1,
            Math.Min(
                PathText.ByteLength(sourceFile.Text),
                ScannerApi.SkipTrivia(sourceFile.Text, typeParameters.End()) + 1));
    }

    private static Symbol RequireDeclarationSymbol(Node node) =>
        GetSymbolOfDeclaration(node)
        ?? throw new InvalidOperationException("Declaration has no bound symbol.");

    private static string SymbolToStringForUnused(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                Node? name = AstApi.GetNameOfDeclaration(declarations[index]);
                if (name is not null)
                {
                    // Upstream symbolToString prints the first declaration name as written,
                    // preserving hash-private identifiers and leading double underscores.
                    return BinderApi.DeclarationNameToString(name);
                }
            }
        }

        return AstApi.EscapeInternalSymbolName(symbol.Name());
    }

    private Symbol RequireMergedSymbolOfDeclaration(Node node) =>
        GetMergedSymbolOfDeclaration(node)
        ?? throw new InvalidOperationException("Declaration has no bound symbol.");

    private Symbol RequireMergedSymbol(Symbol symbol, Node node) =>
        GetMergedSymbol(symbol)
        ?? throw new InvalidOperationException("Declaration symbol could not be merged for " + node.KindString() + ".");
}
