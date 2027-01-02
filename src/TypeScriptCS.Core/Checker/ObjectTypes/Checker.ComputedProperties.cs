// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getLateBoundSymbol, getExportsOfSymbol, getResolvedMembersOrExportsOfSymbol,
// lateBindMember, lateBindIndexSignature, isNotReplacableByMethod,
// addDeclarationToLateBoundSymbol, getMembersOfSymbol, getIndexInfosOfSymbol,
// getIndexInfosOfIndexSymbol, hasBindableName, hasLateBindableName,
// isLateBindableName, hasLateBindableIndexSignature,
// isLateBindableIndexSignature, isTypeUsableAsIndexSignatureDeclaration,
// isLateBindableAST, combineSymbolTables, checkComputedPropertyName,
// isInvalidComputedPropertyName), utilities.go (getMembersOfDeclaration,
// isTypeUsableAsPropertyName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated late-bound computed member and index
// signature resolution to C# over the shared checker symbol, link, type, and
// diagnostic stores. Symbol identity, declaration ordering, flag merging,
// index signature aggregation, and computed-property validation order follow
// the pinned Go checker. Member and index type helpers reuse the existing
// ObjectTypes and ObjectLiterals implementations.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Lazy identity sentinel used while a computed property name is resolving recursively.</summary>
    private Type? _circularConstraintType;

    /// <summary>Tracks computed property names whose expression is currently being checked.</summary>
    private readonly HashSet<Node> _resolvingComputedPropertyNames =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Returns the upstream anonymous-object sentinel used for circular computed names.</summary>
    private Type GetCircularConstraintType()
    {
        return _circularConstraintType ??= NewAnonymousType(null, null, null, null, null);
    }

    /// <summary>Returns whether a declaration has an early-bound name or a late-bindable dynamic name.</summary>
    internal bool HasBindableName(Node node)
    {
        return !AstApi.HasDynamicName(node) || HasLateBindableName(node);
    }

    /// <summary>Returns whether a declaration has a late-bindable dynamic name.</summary>
    internal bool HasLateBindableName(Node node)
    {
        Node? name = AstApi.GetNameOfDeclaration(node);
        return name is not null && IsLateBindableName(name);
    }

    /// <summary>
    /// Returns whether a declaration name is definitely late-bindable. A computed
    /// property name or element access over an entity-name expression is late-bindable
    /// when its checked type is a string literal, number literal, or unique symbol.
    /// </summary>
    internal bool IsLateBindableName(Node node)
    {
        if (!IsLateBindableAst(node))
        {
            return false;
        }

        if (AstApi.IsComputedPropertyName(node))
        {
            return IsTypeUsableAsPropertyName(CheckComputedPropertyName(node));
        }

        return IsTypeUsableAsPropertyName(
            CheckExpressionCached(((ElementAccessExpression)node).ArgumentExpression!));
    }

    /// <summary>Returns whether a declaration has a late-bindable computed index signature name.</summary>
    internal bool HasLateBindableIndexSignature(Node node)
    {
        Node? name = AstApi.GetNameOfDeclaration(node);
        return name is not null && IsLateBindableIndexSignature(name);
    }

    /// <summary>Returns whether a name can produce a computed index signature key.</summary>
    internal bool IsLateBindableIndexSignature(Node node)
    {
        if (!IsLateBindableAst(node))
        {
            return false;
        }

        if (AstApi.IsComputedPropertyName(node))
        {
            return IsTypeUsableAsIndexSignatureDeclaration(CheckComputedPropertyName(node));
        }

        return IsTypeUsableAsIndexSignatureDeclaration(
            CheckExpressionCached(((ElementAccessExpression)node).ArgumentExpression!));
    }

    /// <summary>Returns whether a computed key type is assignable to string, number, or symbol.</summary>
    internal bool IsTypeUsableAsIndexSignatureDeclaration(Type type)
    {
        return IsTypeAssignableTo(type, GetStringNumberSymbolTypeForObjectLiteral());
    }

    /// <summary>Returns whether a node is a computed property name or element access over an entity name.</summary>
    private static bool IsLateBindableAst(Node node)
    {
        Node? expression = node.Kind switch
        {
            Kind.ComputedPropertyName => NodeAccessors.Expression(node),
            Kind.ElementAccessExpression => ((ElementAccessExpression)node).ArgumentExpression,
            _ => null,
        };
        return expression is not null && AstApi.IsEntityNameExpression(expression);
    }

    /// <summary>Returns whether a type can supply the symbolic name of a property.</summary>
    internal static bool IsTypeUsableAsPropertyName(Type type)
    {
        return (type.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) != 0;
    }

    /// <summary>Ports upstream <c>checkComputedPropertyName</c>.</summary>
    internal Type CheckComputedPropertyName(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is not null)
        {
            return links.ResolvedType;
        }

        if (!_resolvingComputedPropertyNames.Add(node))
        {
            return GetCircularConstraintType();
        }

        try
        {
            if (IsInvalidComputedPropertyName(node))
            {
                links.ResolvedType = RequireInitializedType(ErrorType, nameof(ErrorType));
                return links.ResolvedType;
            }

            Node expression = NodeAccessors.Expression(node)
                ?? throw new InvalidOperationException("Computed property name has no expression.");
            Type expressionType = CheckExpression(expression);
            Type resolvedType = GetRegularTypeOfLiteralType(expressionType)
                ?? throw new InvalidOperationException("Computed property name has no regular literal type.");
            links.ResolvedType = resolvedType;
            // This allows number, string, symbol, or any. It also allows enums,
            // unknown, and any union of these types (like string | number).
            if ((resolvedType.Flags() & TypeFlags.Nullable) != 0 ||
                !IsTypeAssignableToKind(
                    resolvedType,
                    TypeFlags.StringLike | TypeFlags.NumberLike | TypeFlags.ESSymbolLike) &&
                !IsTypeAssignableTo(resolvedType, GetStringNumberSymbolTypeForObjectLiteral()))
            {
                _ = Error(
                    node,
                    DiagnosticMessages.AComputedPropertyNameMustBeOfTypeStringNumberSymbolOrAny);
            }

            return links.ResolvedType;
        }
        finally
        {
            _resolvingComputedPropertyNames.Remove(node);
        }
    }

    /// <summary>Ports upstream <c>isInvalidComputedPropertyName</c>.</summary>
    private static bool IsInvalidComputedPropertyName(Node node)
    {
        Node? parent = node.Parent;
        Node? grandParent = parent?.Parent;
        Node? expression = NodeAccessors.Expression(node);
        return grandParent is not null &&
            (AstApi.IsTypeLiteralNode(grandParent) ||
             AstApi.IsClassLike(grandParent) ||
             AstApi.IsInterfaceDeclaration(grandParent)) &&
            expression is not null &&
            AstApi.IsBinaryExpression(expression) &&
            ((BinaryExpression)expression).OperatorToken?.Kind == Kind.InKeyword &&
            parent is not null &&
            parent.Kind is not (Kind.GetAccessor or Kind.SetAccessor);
    }

    /// <summary>Ports upstream <c>getLateBoundSymbol</c> for computed class members.</summary>
    internal Symbol GetLateBoundSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.ClassMember) == 0 ||
            symbol.Name() != AstApi.InternalSymbolNameComputed)
        {
            return symbol;
        }

        LateBoundLinks links = LateBoundLinks.Get(symbol);
        Node[]? declarations = symbol.Declarations();
        bool hasLateBindable = false;
        if (declarations is not null)
        {
            for (int index = 0; index < declarations.Length; index++)
            {
                if (HasLateBindableName(declarations[index]))
                {
                    hasLateBindable = true;
                    break;
                }
            }
        }

        if (links.LateSymbol is null && hasLateBindable)
        {
            // Force late binding of members/exports. This sets the late-bound symbol.
            Symbol parent = GetMergedSymbol(symbol.Parent()) ?? symbol.Parent()
                ?? throw new InvalidOperationException("Computed class member has no parent symbol.");
            bool hasStatic = false;
            if (declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (HasStaticModifier(declarations[index]))
                    {
                        hasStatic = true;
                        break;
                    }
                }
            }

            if (hasStatic)
            {
                _ = GetExportsOfSymbol(parent);
            }
            else
            {
                _ = GetMembersOfSymbol(parent);
            }
        }

        if (links.LateSymbol is null)
        {
            links.LateSymbol = symbol;
        }

        return links.LateSymbol;
    }

    /// <summary>Ports upstream <c>getExportsOfSymbol</c>.</summary>
    internal SymbolTable? GetExportsOfSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.LateBindingContainer) != 0)
        {
            return GetResolvedMembersOrExportsOfSymbol(
                symbol,
                MembersOrExportsResolutionKind.ResolvedExports);
        }

        if ((symbol.Flags() & SymbolFlags.Module) != 0)
        {
            return GetExportsOfModule(symbol);
        }

        return symbol.Exports();
    }

    /// <summary>
    /// Ports upstream <c>getResolvedMembersOrExportsOfSymbol</c>. Early-bound,
    /// static, module, and late-bound symbol tables are resolved and cached in
    /// declaration order.
    /// </summary>
    internal SymbolTable? GetResolvedMembersOrExportsOfSymbol(
        Symbol symbol,
        MembersOrExportsResolutionKind resolutionKind)
    {
        MembersAndExportsLinks links = MembersAndExportsLinks.Get(symbol);
        if (links[resolutionKind] is null)
        {
            bool isStatic = resolutionKind == MembersOrExportsResolutionKind.ResolvedExports;
            SymbolTable? earlySymbols = symbol.Exports();
            switch (isStatic)
            {
                case false:
                    earlySymbols = symbol.Members();
                    break;
                case true when (symbol.Flags() & SymbolFlags.Module) != 0:
                    earlySymbols = GetExportsOfModuleWorker(symbol).Exports;
                    break;
            }

            links[resolutionKind] = earlySymbols;
            // Fill in any as-yet-unresolved late-bound members.
            SymbolTable? lateSymbols = null;
            Node[]? declarations = symbol.Declarations();
            if (declarations is not null)
            {
                for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                {
                    Node[]? members = GetMembersOfDeclaration(declarations[declarationIndex]);
                    if (members is null)
                    {
                        continue;
                    }

                    for (int memberIndex = 0; memberIndex < members.Length; memberIndex++)
                    {
                        Node member = members[memberIndex];
                        if (isStatic != HasStaticModifier(member))
                        {
                            continue;
                        }

                        if (HasLateBindableName(member))
                        {
                            lateSymbols ??= SymbolTable.NewSymbolTable();
                            _ = LateBindMember(symbol, earlySymbols, lateSymbols, member);
                        }
                        else if (HasLateBindableIndexSignature(member))
                        {
                            lateSymbols ??= SymbolTable.NewSymbolTable();
                            LateBindIndexSignature(symbol, earlySymbols, lateSymbols, member);
                        }
                    }
                }
            }

            if (isStatic)
            {
                Symbol? assignmentSymbol = symbol.Exports().Get(AstApi.InternalSymbolNameAssignmentDeclaration);
                Node[]? assignmentDeclarations = assignmentSymbol?.Declarations();
                if (assignmentDeclarations is not null)
                {
                    for (int index = 0; index < assignmentDeclarations.Length; index++)
                    {
                        Node member = assignmentDeclarations[index];
                        if (HasLateBindableName(member))
                        {
                            lateSymbols ??= SymbolTable.NewSymbolTable();
                            _ = LateBindMember(symbol, earlySymbols, lateSymbols, member);
                        }
                    }
                }
            }

            links[resolutionKind] = CombineSymbolTables(earlySymbols, lateSymbols);
        }

        return links[resolutionKind];
    }

    /// <summary>Returns the member declarations of a late-binding container declaration, in order.</summary>
    private static Node[]? GetMembersOfDeclaration(Node node)
    {
        return node.Kind switch
        {
            Kind.InterfaceDeclaration or Kind.ClassDeclaration or Kind.ClassExpression or Kind.TypeLiteral =>
                NodeAccessors.Members(node),
            Kind.ObjectLiteralExpression => NodeAccessors.Properties(node),
            _ => null,
        };
    }

    /// <summary>
    /// Performs late binding of a dynamic member. A computed property whose
    /// expression has a string literal, numeric literal, or unique symbol type
    /// supplies the resolved member name and merges accessor or method declarations.
    /// </summary>
    internal Symbol LateBindMember(
        Symbol parent,
        SymbolTable? earlySymbols,
        SymbolTable lateSymbols,
        Node decl)
    {
        Symbol declarationSymbol = NodeAccessors.DeclarationData(decl)?.Symbol
            ?? throw new InvalidOperationException("The member is expected to have a symbol.");
        SymbolNodeLinks links = SymbolNodeLinks.Get(decl);
        if (links.ResolvedSymbol is null)
        {
            // In the event we attempt to resolve the late-bound name of this member
            // recursively, fall back to the early-bound name of this member.
            links.ResolvedSymbol = declarationSymbol;
            Node? declName = AstApi.IsBinaryExpression(decl)
                ? ((BinaryExpression)decl).Left
                : NodeAccessors.Name(decl);
            Type type;
            if (declName is not null && AstApi.IsElementAccessExpression(declName))
            {
                type = CheckExpressionCached(
                    ((ElementAccessExpression)declName).ArgumentExpression!);
            }
            else
            {
                type = CheckComputedPropertyName(declName
                    ?? throw new InvalidOperationException("Late-bound member has no name."));
            }

            if (IsTypeUsableAsPropertyName(type))
            {
                string memberName = GetPropertyNameFromType(type);
                SymbolFlags symbolFlags = declarationSymbol.Flags();
                // Get or add a late-bound symbol for the member. This allows us to
                // merge late-bound accessor declarations.
                Symbol? lateSymbol = lateSymbols.Get(memberName);
                if (lateSymbol is null)
                {
                    lateSymbol = NewSymbolEx(SymbolFlags.None, memberName, CheckFlags.Late);
                    lateSymbols.Set(memberName, lateSymbol);
                }

                // Report an error if there is a declaration with the same name and conflicting flags.
                Symbol? earlySymbol = earlySymbols.Get(memberName);
                if ((lateSymbol.Flags() & GetExcludedSymbolFlags(symbolFlags)) != 0)
                {
                    // If we have an existing early-bound member, combine its declarations so
                    // that we can report an error at each declaration.
                    Node[]? declarations = earlySymbol is not null
                        ? AppendDeclarations(earlySymbol.Declarations(), lateSymbol.Declarations())
                        : lateSymbol.Declarations();
                    string name = memberName;
                    if ((type.Flags() & TypeFlags.UniqueESSymbol) != 0)
                    {
                        name = BinderApi.DeclarationNameToString(declName);
                    }

                    if (declarations is not null)
                    {
                        for (int index = 0; index < declarations.Length; index++)
                        {
                            Node declaration = declarations[index];
                            _ = Error(
                                AstApi.GetNameOfDeclaration(declaration) ?? declaration,
                                DiagnosticMessages.DuplicateIdentifier0,
                                name);
                        }
                    }

                    _ = Error(
                        declName ?? decl,
                        DiagnosticMessages.DuplicateIdentifier0,
                        name);
                    if ((lateSymbol.Flags() & SymbolFlags.Accessor) != 0 &&
                        (lateSymbol.Flags() & SymbolFlags.Accessor) !=
                        (symbolFlags & SymbolFlags.Accessor))
                    {
                        lateSymbol.SetFlags(lateSymbol.Flags() | SymbolFlags.Accessor);
                    }

                    lateSymbol = NewSymbolEx(SymbolFlags.None, memberName, CheckFlags.Late);
                }

                ValueSymbolLinks.Get(lateSymbol).SetNameType(this, type);
                AddDeclarationToLateBoundSymbol(lateSymbol, decl, symbolFlags);
                if (lateSymbol.Parent() is null)
                {
                    lateSymbol.SetParent(parent);
                }

                links.ResolvedSymbol = lateSymbol;
            }
        }

        return links.ResolvedSymbol;
    }

    /// <summary>Late-binds a computed index-signature declaration onto a shared index symbol.</summary>
    internal void LateBindIndexSignature(
        Symbol parent,
        SymbolTable? earlySymbols,
        SymbolTable lateSymbols,
        Node decl)
    {
        // First, late bind the index symbol itself, if needed.
        Symbol? indexSymbol = lateSymbols.Get(AstApi.InternalSymbolNameIndex);
        if (indexSymbol is null)
        {
            Symbol? early = earlySymbols.Get(AstApi.InternalSymbolNameIndex);
            if (early is null)
            {
                indexSymbol = NewSymbolEx(
                    SymbolFlags.None,
                    AstApi.InternalSymbolNameIndex,
                    CheckFlags.Late);
            }
            else
            {
                indexSymbol = CloneSymbol(early);
                indexSymbol.SetCheckFlags(indexSymbol.CheckFlags() | CheckFlags.Late);
            }

            lateSymbols.Set(AstApi.InternalSymbolNameIndex, indexSymbol);
        }

        // Then add the computed name as a late-bound declaration. Unlike
        // AddDeclarationToLateBoundSymbol, do not assign a late symbol to decl's
        // links because that would point at the shared index symbol.
        Symbol declarationSymbol = NodeAccessors.DeclarationData(decl)?.Symbol
            ?? throw new InvalidOperationException("The index signature is expected to have a symbol.");
        if ((indexSymbol.Declarations()?.Length ?? 0) == 0 ||
            (declarationSymbol.Flags() & SymbolFlags.ReplaceableByMethod) == 0)
        {
            indexSymbol.SetDeclarations(
                AppendDeclarations(indexSymbol.Declarations(), [decl]));
        }
    }

    /// <summary>Returns whether a declaration is not replaceable by a method declaration.</summary>
    private static bool IsNotReplacableByMethod(Node decl)
    {
        return ((NodeAccessors.DeclarationData(decl)?.Symbol?.Flags() ?? SymbolFlags.None) &
                SymbolFlags.ReplaceableByMethod) == 0;
    }

    /// <summary>Adds a declaration to a late-bound dynamic member, merging flags and value declarations.</summary>
    internal void AddDeclarationToLateBoundSymbol(Symbol symbol, Node member, SymbolFlags symbolFlags)
    {
        if ((symbol.CheckFlags() & CheckFlags.Late) == 0)
        {
            throw new InvalidOperationException("Expected a late-bound symbol.");
        }

        Symbol memberSymbol = NodeAccessors.DeclarationData(member)?.Symbol
            ?? throw new InvalidOperationException("The late-bound member is expected to have a symbol.");
        LateBoundLinks.Get(memberSymbol).LateSymbol = symbol;
        if ((symbol.Declarations()?.Length ?? 0) == 0 ||
            (memberSymbol.Flags() & SymbolFlags.ReplaceableByMethod) == 0)
        {
            symbol.SetFlags(symbol.Flags() | symbolFlags);
            symbol.SetDeclarations(AppendDeclarations(symbol.Declarations(), [member]));
        }
        else if ((symbol.Flags() & SymbolFlags.ReplaceableByMethod) != 0 &&
                 (memberSymbol.Flags() & SymbolFlags.Method) != 0)
        {
            // Remove all replaceable-by-method members, along with their flags.
            var declarations = new List<Node>();
            Node[]? existing = symbol.Declarations();
            if (existing is not null)
            {
                for (int index = 0; index < existing.Length; index++)
                {
                    if (IsNotReplacableByMethod(existing[index]))
                    {
                        declarations.Add(existing[index]);
                    }
                }
            }

            declarations.Add(member);
            symbol.SetDeclarations(declarations.ToArray());
            SymbolFlags oldFlags = symbol.Flags();
            symbol.SetFlags(SymbolFlags.Transient);
            Node[]? updatedDeclarations = symbol.Declarations();
            if (updatedDeclarations is not null)
            {
                for (int index = 0; index < updatedDeclarations.Length; index++)
                {
                    Symbol? declarationSymbol = NodeAccessors.DeclarationData(updatedDeclarations[index])?.Symbol;
                    if (declarationSymbol is not null)
                    {
                        symbol.SetFlags(symbol.Flags() | declarationSymbol.Flags());
                    }
                }
            }

            if ((oldFlags & SymbolFlags.Accessor) != 0)
            {
                symbol.SetFlags(symbol.Flags() | SymbolFlags.Accessor);
            }
        }

        if ((symbolFlags & SymbolFlags.Value) != 0)
        {
            BinderApi.SetValueDeclaration(symbol, member);
        }
    }

    /// <summary>Returns the upstream combined symbol table for early- and late-bound members.</summary>
    internal SymbolTable? CombineSymbolTables(SymbolTable? first, SymbolTable? second)
    {
        if (first.Len() == 0)
        {
            return second;
        }

        if (second.Len() == 0)
        {
            return first;
        }

        SymbolTable combined = SymbolTable.NewSymbolTable();
        MergeSymbolTable(combined, first!, unidirectional: false, mergedParent: null);
        MergeSymbolTable(combined, second!, unidirectional: false, mergedParent: null);
        return combined;
    }

    /// <summary>Returns early- or late-bound members for a symbol.</summary>
    internal SymbolTable? GetMembersOfSymbol(Symbol symbol)
    {
        if ((symbol.Flags() & SymbolFlags.LateBindingContainer) == 0)
        {
            return symbol.Members();
        }

        return GetResolvedMembersOrExportsOfSymbol(
            symbol,
            MembersOrExportsResolutionKind.ResolvedMembers);
    }
}
