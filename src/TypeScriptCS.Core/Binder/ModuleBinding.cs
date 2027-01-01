// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (module/namespace declaration binding and module symbol state).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated bindModuleDeclaration and declareModuleSymbol
// to C# for TypeScriptCS; ambient pattern modules, augmentation routing, export-context
// flags, and const-enum-only module state follow Go.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindModuleDeclaration(Node node)
    {
        SetExportContextFlag(node);
        if (IsAmbientModule(node))
        {
            if (HasSyntacticModifier(node, ModifierFlags.Export))
            {
                ErrorOnFirstToken(
                    node,
                    DiagnosticMessages.XExportModifierCannotBeAppliedToAmbientModulesAndModuleAugmentationsSinceTheyAreAlwaysVisible);
            }

            if (AstTools.IsModuleAugmentationExternal(node))
            {
                DeclareModuleSymbol(node);
            }
            else
            {
                var name = ((ModuleDeclaration)node).Name;
                var symbol = DeclareSymbolAndAddToSymbolTable(
                    node,
                    SymbolFlags.ValueModule,
                    SymbolFlags.ValueModuleExcludes);
                if (name is not null && name.Kind == Kind.StringLiteral)
                {
                    var attributes = ((ModuleDeclaration)node).Attributes;
                    var moduleName = NodeAccessors.Text(name);
                    var pattern = Pattern.TryParsePattern(moduleName);
                    if (!pattern.IsValid())
                    {
                        ErrorOnFirstToken(
                            name,
                            DiagnosticMessages.Pattern0CanHaveAtMostOneAsteriskCharacter,
                            moduleName);
                    }
                    else if (pattern.StarIndex >= 0)
                    {
                        var entry = new PatternAmbientModule { Pattern = pattern, Symbol = symbol };
                        var existing = File!.PatternAmbientModules;
                        if (existing is null)
                        {
                            File.PatternAmbientModules = [entry];
                        }
                        else
                        {
                            var updated = new PatternAmbientModule[existing.Length + 1];
                            Array.Copy(existing, updated, existing.Length);
                            updated[existing.Length] = entry;
                            File.PatternAmbientModules = updated;
                        }
                    }
                    else if (attributes is not null)
                    {
                        ErrorOnNode(
                            name,
                            DiagnosticMessages.AnAmbientModuleDeclarationWithImportAttributesMustUseAPatternNameWithAnAsteriskCharacter);
                    }
                }
            }
        }
        else
        {
            var state = DeclareModuleSymbol(node);
            if (state != ModuleInstanceState.NonInstantiated)
            {
                var symbol = GetSymbol(node)!;
                var constEnumOnlyModule =
                    (symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Class | SymbolFlags.RegularEnum)) == 0 &&
                    state == ModuleInstanceState.ConstEnumOnly &&
                    !NotConstEnumOnlyModules.Has(symbol);
                if (constEnumOnlyModule)
                {
                    symbol.SetFlags(symbol.Flags() | SymbolFlags.ConstEnumOnlyModule);
                }
                else
                {
                    symbol.SetFlags(symbol.Flags() & ~SymbolFlags.ConstEnumOnlyModule);
                    NotConstEnumOnlyModules.Add(symbol);
                }
            }
        }
    }

    private ModuleInstanceState DeclareModuleSymbol(Node node)
    {
        var state = AstTools.GetModuleInstanceState(node);
        var instantiated = state != ModuleInstanceState.NonInstantiated;
        DeclareSymbolAndAddToSymbolTable(
            node,
            instantiated ? SymbolFlags.ValueModule : SymbolFlags.NamespaceModule,
            instantiated ? SymbolFlags.ValueModuleExcludes : SymbolFlags.NamespaceModuleExcludes);
        return state;
    }
}
