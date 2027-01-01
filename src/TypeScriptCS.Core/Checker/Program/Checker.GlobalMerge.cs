// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (initializeChecker,
// mergeGlobalSymbol, mergeSymbolTable, mergeSymbol, cloneSymbol, getMergedSymbol,
// duplicate declaration diagnostics, and addUndefinedToGlobalsOrErrorOnRedeclaration).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports global-scope collection and checker symbol merging
// to C# with upstream identity, flag precedence, declaration order, and diagnostics.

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
    /// <summary>
    /// Collects script globals, UMD exports, global augmentations, ambient modules,
    /// and checker-reserved symbols in upstream initialization order.
    /// </summary>
    internal void InitializeGlobals()
    {
        var ambientModuleSymbols = new List<Symbol>();
        var augmentations = new List<Node[]?>(Files.Length);

        for (int index = 0; index < Files.Length; index++)
        {
            SourceFile file = Files[index];
            if (!AstApi.IsExternalOrCommonJSModule(file))
            {
                Symbol? fileGlobalThisSymbol = file.Locals?.Get("globalThis");
                if (fileGlobalThisSymbol is not null)
                {
                    Node[]? declarations = fileGlobalThisSymbol.Declarations();
                    if (declarations is not null)
                    {
                        for (int declarationIndex = 0; declarationIndex < declarations.Length; declarationIndex++)
                        {
                            AddDiagnostic(NewDiagnosticForNode(
                                declarations[declarationIndex],
                                DiagnosticMessages.DeclarationNameConflictsWithBuiltInGlobalIdentifier0,
                                "globalThis"));
                        }
                    }
                }

                if (file.Locals is not null)
                {
                    foreach ((_, Symbol? symbol) in file.Locals.All())
                    {
                        if (symbol is null)
                        {
                            continue;
                        }

                        if ((symbol.Flags() & SymbolFlags.Module) != 0 &&
                            AstApi.IsAmbientModuleSymbolName(symbol.Name()))
                        {
                            ambientModuleSymbols.Add(symbol);
                        }
                        else
                        {
                            MergeGlobalSymbol(symbol);
                        }
                    }
                }
            }

            if (file.PatternAmbientModules is not null)
            {
                PatternAmbientModules.AddRange(file.PatternAmbientModules);
            }

            augmentations.Add(file.ModuleAugmentations);
            if (file.Symbol is not null && file.GlobalExports is not null)
            {
                foreach ((string name, Symbol? symbol) in file.GlobalExports.All())
                {
                    if (symbol is not null && !Globals.Lookup(name).Ok)
                    {
                        Globals.Set(name, symbol);
                    }
                }
            }
        }

        for (int index = 0; index < augmentations.Count; index++)
        {
            Node[]? list = augmentations[index];
            if (list is null)
            {
                continue;
            }

            for (int item = 0; item < list.Length; item++)
            {
                Node augmentation = list[item];
                if (augmentation.Parent is { } parent && AstApi.IsGlobalScopeAugmentation(parent))
                {
                    MergeModuleAugmentation(augmentation);
                }
            }
        }

        AddUndefinedToGlobalsOrErrorOnRedeclaration();
        ValueSymbolLinks.Get(UndefinedSymbol!).ResolvedType = UndefinedWideningType;
        ValueSymbolLinks.Get(UnknownSymbol!).ResolvedType = ErrorType;
        ValueSymbolLinks.Get(GlobalThisSymbol!).ResolvedType =
            NewObjectType(ObjectFlags.Anonymous, GlobalThisSymbol);

        for (int index = 0; index < ambientModuleSymbols.Count; index++)
        {
            MergeGlobalSymbol(ambientModuleSymbols[index]);
        }

        MergePatternAmbientModules();
        for (int index = 0; index < augmentations.Count; index++)
        {
            Node[]? list = augmentations[index];
            if (list is null)
            {
                continue;
            }

            for (int item = 0; item < list.Length; item++)
            {
                Node augmentation = list[item];
                if (augmentation.Parent is { } parent && !AstApi.IsGlobalScopeAugmentation(parent))
                {
                    MergeModuleAugmentation(augmentation);
                }
            }
        }
    }

    /// <summary>Merges one script or ambient-module symbol into the Program global table.</summary>
    internal void MergeGlobalSymbol(Symbol symbol)
    {
        Symbol? globalSymbol = Globals.Get(symbol.Name());
        Symbol merged = globalSymbol is not null
            ? MergeSymbol(globalSymbol, symbol, false)
            : GetMergedSymbol(symbol)!;
        Globals.Set(symbol.Name(), merged);
    }

    /// <summary>Merges every entry of the source table into the target table in insertion order.</summary>
    internal void MergeSymbolTable(
        SymbolTable target,
        SymbolTable source,
        bool unidirectional,
        Symbol? mergedParent)
    {
        foreach ((string id, Symbol? sourceSymbol) in source.All())
        {
            if (sourceSymbol is null)
            {
                continue;
            }

            Symbol? targetSymbol = target.Get(id);
            Symbol merged = targetSymbol is not null
                ? MergeSymbol(targetSymbol, sourceSymbol, unidirectional)
                : GetMergedSymbol(sourceSymbol)!;

            if (mergedParent is not null && targetSymbol is not null &&
                (merged.Flags() & SymbolFlags.Transient) != 0)
            {
                merged.SetParent(mergedParent);
            }

            target.Set(id, merged);
        }
    }

    /// <summary>Merges two symbols according to upstream flag compatibility and identity rules.</summary>
    internal Symbol MergeSymbol(Symbol target, Symbol source, bool unidirectional)
    {
        SymbolFlags sourceFlags = source.Flags();
        if ((target.Flags() & GetExcludedSymbolFlags(sourceFlags)) == 0 ||
            ((sourceFlags | target.Flags()) & SymbolFlags.Assignment) != 0)
        {
            if (ReferenceEquals(source, target))
            {
                return target;
            }

            if ((target.Flags() & SymbolFlags.Transient) == 0)
            {
                Symbol resolvedTarget = ResolveSymbol(target);
                if (ReferenceEquals(resolvedTarget, UnknownSymbol))
                {
                    return source;
                }

                if ((resolvedTarget.Flags() & GetExcludedSymbolFlags(sourceFlags)) == 0 ||
                    ((sourceFlags | resolvedTarget.Flags()) & SymbolFlags.Assignment) != 0)
                {
                    target = CloneSymbol(resolvedTarget);
                }
                else
                {
                    ReportMergeSymbolError(target, source);
                    return source;
                }
            }

            if ((sourceFlags & SymbolFlags.ValueModule) != 0 &&
                (target.Flags() & SymbolFlags.ValueModule) != 0 &&
                (target.Flags() & SymbolFlags.ConstEnumOnlyModule) != 0 &&
                (sourceFlags & SymbolFlags.ConstEnumOnlyModule) == 0)
            {
                target.SetFlags(target.Flags() & ~SymbolFlags.ConstEnumOnlyModule);
            }

            if ((target.Flags() & SymbolFlags.ConstEnumOnlyModule) == 0)
            {
                sourceFlags &= ~SymbolFlags.ConstEnumOnlyModule;
            }

            target.SetFlags(target.Flags() | sourceFlags);
            if (source.ValueDeclaration() is { } valueDeclaration)
            {
                BinderApi.SetValueDeclaration(target, valueDeclaration);
            }

            target.SetDeclarations(AppendDeclarations(target.Declarations(), source.Declarations()));
            if (source.Members() is { } members)
            {
                MergeSymbolTable(AstApi.GetMembers(target, SymbolExtraArena), members, unidirectional, null);
            }

            if (source.Exports() is { } exports)
            {
                MergeSymbolTable(AstApi.GetExports(target, SymbolExtraArena), exports, unidirectional, target);
            }

            if (!unidirectional)
            {
                RecordMergedSymbol(target, source);
            }
        }
        else if ((target.Flags() & SymbolFlags.NamespaceModule) != 0)
        {
            if (!ReferenceEquals(target, GlobalThisSymbol))
            {
                Error(
                    AstApi.GetNameOfDeclaration(GetFirstDeclaration(source)),
                    DiagnosticMessages.CannotAugmentModule0WithValueExportsBecauseItResolvesToANonModuleEntity,
                    SymbolToString(target));
            }
        }
        else
        {
            ReportMergeSymbolError(target, source);
        }

        return target;
    }

    /// <summary>Clones a binder symbol into a transient checker symbol and records the identity mapping.</summary>
    private Symbol CloneSymbol(Symbol symbol)
    {
        Symbol result = NewSymbol(symbol.Flags(), symbol.Name());
        Node[]? declarations = symbol.Declarations();
        result.SetDeclarations(declarations is null ? null : (Node[])declarations.Clone());
        result.SetParent(symbol.Parent());
        result.SetValueDeclaration(symbol.ValueDeclaration());
        result.SetMembers(symbol.Members()?.Clone(), SymbolExtraArena);
        result.SetExports(symbol.Exports()?.Clone(), SymbolExtraArena);
        RecordMergedSymbol(result, symbol);
        return result;
    }

    /// <summary>Returns the canonical checker symbol recorded for a source symbol, or the input itself.</summary>
    internal Symbol? GetMergedSymbol(Symbol? symbol)
    {
        if (symbol is not null)
        {
            MergedSymbolLink? link = MergedSymbols.TryGet(symbol);
            if (link?.Symbol is not null)
            {
                return link.Symbol;
            }
        }

        return symbol;
    }

    private void RecordMergedSymbol(Symbol target, Symbol source)
    {
        MergedSymbols.Get(source).Symbol = target;
    }

    private Symbol ResolveSymbol(Symbol symbol)
    {
        if (IsNonLocalAlias(symbol, SymbolFlags.Value | SymbolFlags.Type | SymbolFlags.Namespace))
        {
            throw new NotSupportedException(
                "Alias resolution is outside the Checker/Program initialization slice.");
        }

        return symbol;
    }

    private static bool IsNonLocalAlias(Symbol symbol, SymbolFlags excludes)
    {
        SymbolFlags flags = symbol.Flags();
        return (flags & (SymbolFlags.Alias | excludes)) == SymbolFlags.Alias ||
            ((flags & SymbolFlags.Alias) != 0 && (flags & SymbolFlags.Assignment) != 0);
    }

    private static Node[]? AppendDeclarations(Node[]? target, Node[]? source)
    {
        if (source is null || source.Length == 0)
        {
            return target;
        }

        if (target is null || target.Length == 0)
        {
            var copy = new Node[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        var result = new Node[target.Length + source.Length];
        Array.Copy(target, 0, result, 0, target.Length);
        Array.Copy(source, 0, result, target.Length, source.Length);
        return result;
    }

    private static SymbolFlags GetExcludedSymbolFlags(SymbolFlags flags)
    {
        SymbolFlags result = SymbolFlags.None;
        if ((flags & SymbolFlags.BlockScopedVariable) != 0)
        {
            result |= SymbolFlags.BlockScopedVariableExcludes;
        }
        if ((flags & SymbolFlags.FunctionScopedVariable) != 0)
        {
            result |= SymbolFlags.FunctionScopedVariableExcludes;
        }
        if ((flags & SymbolFlags.Property) != 0)
        {
            result |= SymbolFlags.PropertyExcludes;
        }
        if ((flags & SymbolFlags.EnumMember) != 0)
        {
            result |= SymbolFlags.EnumMemberExcludes;
        }
        if ((flags & SymbolFlags.Function) != 0)
        {
            result |= SymbolFlags.FunctionExcludes;
        }
        if ((flags & SymbolFlags.Class) != 0)
        {
            result |= SymbolFlags.ClassExcludes;
        }
        if ((flags & SymbolFlags.Interface) != 0)
        {
            result |= SymbolFlags.InterfaceExcludes;
        }
        if ((flags & SymbolFlags.RegularEnum) != 0)
        {
            result |= SymbolFlags.RegularEnumExcludes;
        }
        if ((flags & SymbolFlags.ConstEnum) != 0)
        {
            result |= SymbolFlags.ConstEnumExcludes;
        }
        if ((flags & SymbolFlags.ValueModule) != 0)
        {
            result |= SymbolFlags.ValueModuleExcludes;
        }
        if ((flags & SymbolFlags.Method) != 0)
        {
            result |= SymbolFlags.MethodExcludes;
        }
        if ((flags & SymbolFlags.GetAccessor) != 0)
        {
            result |= SymbolFlags.GetAccessorExcludes;
        }
        if ((flags & SymbolFlags.SetAccessor) != 0)
        {
            result |= SymbolFlags.SetAccessorExcludes;
        }
        if ((flags & SymbolFlags.TypeParameter) != 0)
        {
            result |= SymbolFlags.TypeParameterExcludes;
        }
        if ((flags & SymbolFlags.TypeAlias) != 0)
        {
            result |= SymbolFlags.TypeAliasExcludes;
        }
        if ((flags & SymbolFlags.Alias) != 0)
        {
            result |= SymbolFlags.AliasExcludes;
        }
        if ((flags & SymbolFlags.ReplaceableByMethod) != 0)
        {
            result &= ~SymbolFlags.Method;
        }

        return result;
    }

    private void ReportMergeSymbolError(Symbol target, Symbol source)
    {
        bool isEitherEnum =
            (target.Flags() & SymbolFlags.Enum) != 0 || (source.Flags() & SymbolFlags.Enum) != 0;
        bool isEitherBlockScoped =
            (target.Flags() & SymbolFlags.BlockScopedVariable) != 0 ||
            (source.Flags() & SymbolFlags.BlockScopedVariable) != 0;
        Message message;
        if (isEitherEnum)
        {
            message = DiagnosticMessages.EnumDeclarationsCanOnlyMergeWithNamespaceOrOtherEnumDeclarations;
        }
        else if (isEitherBlockScoped)
        {
            message = DiagnosticMessages.CannotRedeclareBlockScopedVariable0;
        }
        else
        {
            message = DiagnosticMessages.DuplicateIdentifier0;
        }

        SourceFile? sourceSymbolFile = AstApi.GetSourceFileOfNode(GetFirstDeclaration(source));
        SourceFile? targetSymbolFile = AstApi.GetSourceFileOfNode(GetFirstDeclaration(target));
        bool isSourcePlainJS = IsPlainJSFile(sourceSymbolFile, CompilerOptions!.CheckJs);
        bool isTargetPlainJS = IsPlainJSFile(targetSymbolFile, CompilerOptions.CheckJs);
        string symbolName = SymbolToString(source);
        if (!isSourcePlainJS)
        {
            AddDuplicateDeclarationErrorsForSymbols(source, message, symbolName, target);
        }

        if (!isTargetPlainJS)
        {
            AddDuplicateDeclarationErrorsForSymbols(target, message, symbolName, source);
        }
    }

    private void AddDuplicateDeclarationErrorsForSymbols(
        Symbol target,
        Message message,
        string symbolName,
        Symbol source)
    {
        Node[]? declarations = target.Declarations();
        if (declarations is null)
        {
            return;
        }

        Node[]? relatedNodes = source.Declarations();
        for (int index = 0; index < declarations.Length; index++)
        {
            AddDuplicateDeclarationError(declarations[index], message, symbolName, relatedNodes);
        }
    }

    private void AddDuplicateDeclarationError(
        Node node,
        Message message,
        string symbolName,
        Node[]? relatedNodes)
    {
        Node? adjusted = GetAdjustedNodeForError(node);
        Node errorNode = adjusted ?? node;
        Diagnostic error = LookupOrIssueError(errorNode, message, symbolName);
        if (relatedNodes is null)
        {
            return;
        }

        for (int index = 0; index < relatedNodes.Length; index++)
        {
            Node relatedNode = GetAdjustedNodeForError(relatedNodes[index]) ?? relatedNodes[index];
            if (ReferenceEquals(relatedNode, errorNode))
            {
                continue;
            }

            Diagnostic leadingMessage = NewDiagnosticForNode(
                relatedNode,
                DiagnosticMessages.X0WasAlsoDeclaredHere,
                symbolName);
            Diagnostic followOnMessage = NewDiagnosticForNode(
                relatedNode,
                DiagnosticMessages.XAndHere);
            Diagnostic[]? relatedInformation = error.RelatedInformation();
            if ((relatedInformation?.Length ?? 0) >= 5 ||
                ContainsEquivalent(relatedInformation, followOnMessage) ||
                ContainsEquivalent(relatedInformation, leadingMessage))
            {
                continue;
            }

            if ((relatedInformation?.Length ?? 0) == 0)
            {
                error.AddRelatedInfo(leadingMessage);
            }
            else
            {
                error.AddRelatedInfo(followOnMessage);
            }
        }
    }

    private static bool ContainsEquivalent(Diagnostic[]? diagnostics, Diagnostic target)
    {
        if (diagnostics is null)
        {
            return false;
        }

        for (int index = 0; index < diagnostics.Length; index++)
        {
            if (AstApi.CompareDiagnostics(diagnostics[index], target) == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static Node? GetAdjustedNodeForError(Node node) =>
        AstApi.GetNameOfDeclaration(node) ?? node;

    private Diagnostic LookupOrIssueError(Node location, Message message, params object?[] args)
    {
        return AddDiagnostic(NewDiagnosticForNode(location, message, args));
    }

    private static Node? GetFirstDeclaration(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        return declarations is { Length: > 0 } ? declarations[0] : null;
    }

    private void AddUndefinedToGlobalsOrErrorOnRedeclaration()
    {
        Symbol undefinedSymbol = UndefinedSymbol!;
        string name = undefinedSymbol.Name();
        Symbol? targetSymbol = Globals.Get(name);
        if (targetSymbol is not null)
        {
            Node[]? declarations = targetSymbol.Declarations();
            if (declarations is not null)
            {
                for (int index = 0; index < declarations.Length; index++)
                {
                    if (!IsTypeDeclaration(declarations[index]))
                    {
                        AddDiagnostic(NewDiagnosticForNode(
                            declarations[index],
                            DiagnosticMessages.DeclarationNameConflictsWithBuiltInGlobalIdentifier0,
                            name));
                    }
                }
            }
        }
        else
        {
            Globals.Set(name, undefinedSymbol);
        }
    }

    private static bool IsTypeDeclaration(Node node)
    {
        switch (node.Kind)
        {
            case Kind.TypeParameter:
            case Kind.ClassDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.EnumDeclaration:
                return true;
            case Kind.ImportClause:
                return NodeAccessors.IsTypeOnly(node) && ((ImportClause)node).Name is not null;
            case Kind.ImportSpecifier:
            case Kind.ExportSpecifier:
                return node.Parent?.Parent is { } parent && NodeAccessors.IsTypeOnly(parent);
            default:
                return false;
        }
    }

    private void MergeModuleAugmentation(Node moduleName)
    {
        Node moduleNode = moduleName.Parent
            ?? throw new InvalidOperationException("Module augmentation has no module declaration parent.");
        if (moduleNode is not ModuleDeclaration moduleAugmentation)
        {
            throw new InvalidOperationException("Module augmentation parent is not a module declaration.");
        }

        Symbol? symbol = moduleAugmentation.Symbol;
        Node[]? declarations = symbol?.Declarations();
        if (symbol is null || declarations is not { Length: > 0 } ||
            !ReferenceEquals(declarations[0], moduleNode))
        {
            return;
        }

        if (AstApi.IsGlobalScopeAugmentation(moduleNode))
        {
            if (symbol.Exports() is { } exports)
            {
                MergeSymbolTable(Globals, exports, false, null);
            }

            return;
        }

        throw new NotSupportedException(
            "External module augmentations are outside the Checker/Program initialization slice.");
    }

    private void MergePatternAmbientModules()
    {
        if (PatternAmbientModules.Count == 0)
        {
            return;
        }

        var groupsByPattern = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var grouped = new List<PatternAmbientModule>(PatternAmbientModules.Count);
        for (int index = 0; index < PatternAmbientModules.Count; index++)
        {
            PatternAmbientModule module = PatternAmbientModules[index];
            Symbol symbol = module.Symbol
                ?? throw new InvalidOperationException("Pattern ambient module has no symbol.");
            IfPatternModuleHasAttributesThrow(symbol);
            if (!groupsByPattern.TryGetValue(module.Pattern.Text, out List<int>? indexes))
            {
                indexes = [];
                groupsByPattern.Add(module.Pattern.Text, indexes);
            }

            if (indexes.Count == 0)
            {
                indexes.Add(grouped.Count);
                grouped.Add(new PatternAmbientModule { Pattern = module.Pattern, Symbol = symbol });
            }
            else
            {
                PatternAmbientModule target = grouped[indexes[0]];
                target.Symbol = MergeSymbol(target.Symbol!, symbol, false);
            }
        }

        for (int index = 0; index < PatternAmbientModules.Count; index++)
        {
            PatternAmbientModule module = PatternAmbientModules[index];
            Symbol symbol = module.Symbol!;
            if (Globals.Lookup(symbol.Name()).Ok)
            {
                Globals.Set(symbol.Name(), GetMergedSymbol(symbol)!);
            }
        }

        PatternAmbientModules = grouped;
    }

    private static void IfPatternModuleHasAttributesThrow(Symbol symbol)
    {
        Node[]? declarations = symbol.Declarations();
        if (declarations is null)
        {
            return;
        }

        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (AstApi.IsModuleWithStringLiteralName(declaration) &&
                declaration is ModuleDeclaration { Attributes: not null })
            {
                throw new NotSupportedException(
                    "Pattern ambient module import attribute types are outside the Checker/Program initialization slice.");
            }
        }
    }

    private static bool IsPlainJSFile(SourceFile? file, Tristate checkJs)
    {
        return file is not null &&
            ((file.ScriptKind == ScriptKind.JS) || (file.ScriptKind == ScriptKind.JSX)) &&
            file.CheckJsDirective is null &&
            checkJs == Tristate.TSUnknown;
    }

    private static string SymbolToString(Symbol symbol) => AstApi.EscapeSymbolName(symbol.Name());
}
