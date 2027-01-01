// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (declareSymbol, getDeclarationName, getDisplayName,
// addDeclarationToSymbol, and diagnostic accumulation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; symbol merging,
// conflict ordering, flag calculations, and declaration identity are preserved.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>Declares a symbol for a node and adds it to the supplied symbol table.</summary>
    internal Symbol DeclareSymbol(
        SymbolTable symbolTable,
        Symbol? parent,
        Node node,
        SymbolFlags includes,
        SymbolFlags excludes)
    {
        return DeclareSymbolEx(symbolTable, parent, node, includes, excludes, false, false);
    }

    /// <summary>
    /// Declares or merges a symbol, applies replaceable-method rules, reports declaration conflicts,
    /// and records the declaration on both the symbol and declaration node.
    /// </summary>
    internal Symbol DeclareSymbolEx(
        SymbolTable symbolTable,
        Symbol? parent,
        Node node,
        SymbolFlags includes,
        SymbolFlags excludes,
        bool isReplaceableByMethod,
        bool isComputedName)
    {
        if (!isComputedName && HasDynamicName(node))
        {
            throw new InvalidOperationException("Debug failure. False expression: computed declaration name");
        }

        var isDefaultExport = HasSyntacticModifier(node, ModifierFlags.Default) ||
            (AstTools.IsExportSpecifier(node) &&
                NodeAccessors.Name(node) is { } exportName &&
                ModuleExportNameIsDefault(exportName));

        string name;
        if (isComputedName)
        {
            name = AstTools.InternalSymbolNameComputed;
        }
        else if (isDefaultExport && parent is not null)
        {
            name = AstTools.InternalSymbolNameDefault;
        }
        else
        {
            name = GetDeclarationName(node);
        }

        Symbol symbol;
        if (name == AstTools.InternalSymbolNameMissing)
        {
            symbol = NewSymbol(SymbolFlags.None, AstTools.InternalSymbolNameMissing);
        }
        else
        {
            symbol = symbolTable.Get(name)!;
            if (symbol is null)
            {
                symbol = NewSymbol(SymbolFlags.None, name);
                symbolTable.Set(name, symbol);
                if (isReplaceableByMethod)
                {
                    symbol.SetFlags(symbol.Flags() | SymbolFlags.ReplaceableByMethod);
                }
            }
            else if (isReplaceableByMethod && (symbol.Flags() & SymbolFlags.ReplaceableByMethod) == 0)
            {
                // A symbol already exists, so do not add this declaration.
                return symbol;
            }
            else if ((symbol.Flags() & excludes) != 0)
            {
                if ((symbol.Flags() & SymbolFlags.ReplaceableByMethod) != 0)
                {
                    // Constructor-declared symbols can be discarded in favor of prototype symbols.
                    symbol = NewSymbol(SymbolFlags.None, name);
                    symbolTable.Set(name, symbol);
                }
                else if (!(((includes & SymbolFlags.Variable) != 0 && (symbol.Flags() & SymbolFlags.Assignment) != 0) ||
                    ((includes & SymbolFlags.Assignment) != 0 && (symbol.Flags() & SymbolFlags.Variable) != 0)))
                {
                    var message = (symbol.Flags() & SymbolFlags.BlockScopedVariable) != 0
                        ? DiagnosticMessages.CannotRedeclareBlockScopedVariable0
                        : DiagnosticMessages.DuplicateIdentifier0;
                    var messageNeedsName = true;
                    if ((symbol.Flags() & SymbolFlags.Enum) != 0 || (includes & SymbolFlags.Enum) != 0)
                    {
                        message = DiagnosticMessages.EnumDeclarationsCanOnlyMergeWithNamespaceOrOtherEnumDeclarations;
                        messageNeedsName = false;
                    }

                    var multipleDefaultExports = false;
                    var existingDeclarations = symbol.Declarations();
                    if (existingDeclarations is { Length: > 0 })
                    {
                        if (isDefaultExport)
                        {
                            message = DiagnosticMessages.AModuleCannotHaveMultipleDefaultExports;
                            messageNeedsName = false;
                            multipleDefaultExports = true;
                        }
                        else if (AstTools.IsExportAssignment(node) &&
                            !NodeCasts.AsExportAssignment(node).IsExportEquals)
                        {
                            message = DiagnosticMessages.AModuleCannotHaveMultipleDefaultExports;
                            messageNeedsName = false;
                            multipleDefaultExports = true;
                        }
                    }

                    var declarationName = GetNameOfDeclaration(node) ?? node;
                    var diag = messageNeedsName
                        ? CreateDiagnosticForNode(declarationName, message, GetDisplayName(node))
                        : CreateDiagnosticForNode(declarationName, message);

                    if (AstTools.IsTypeAliasDeclaration(node) &&
                        NodeIsMissing(NodeAccessors.Type(node)) &&
                        HasSyntacticModifier(node, ModifierFlags.Export) &&
                        (symbol.Flags() & (SymbolFlags.Alias | SymbolFlags.Type | SymbolFlags.Namespace)) != 0)
                    {
                        var typeAliasName = NodeAccessors.Name(node);
                        diag.AddRelatedInfo(CreateDiagnosticForNode(
                            node,
                            DiagnosticMessages.DidYouMean0,
                            "export type { " + (typeAliasName is null ? string.Empty : NodeAccessors.Text(typeAliasName)) + " }"));
                    }

                    if (existingDeclarations is not null)
                    {
                        for (var index = 0; index < existingDeclarations.Length; index++)
                        {
                            var declaration = existingDeclarations[index];
                            var decl = GetNameOfDeclaration(declaration) ?? declaration;
                            var priorDiagnostic = messageNeedsName
                                ? CreateDiagnosticForNode(decl, message, GetDisplayName(declaration))
                                : CreateDiagnosticForNode(decl, message);
                            if (multipleDefaultExports)
                            {
                                priorDiagnostic.AddRelatedInfo(CreateDiagnosticForNode(
                                    declarationName,
                                    index == 0
                                        ? DiagnosticMessages.AnotherExportDefaultIsHere
                                        : DiagnosticMessages.XAndHere));
                            }

                            AddDiagnostic(priorDiagnostic);
                            if (multipleDefaultExports)
                            {
                                diag.AddRelatedInfo(CreateDiagnosticForNode(
                                    decl,
                                    DiagnosticMessages.TheFirstExportDefaultIsHere));
                            }
                        }
                    }

                    AddDiagnostic(diag);
                    if ((symbol.Flags() & SymbolFlags.Accessor) != 0 &&
                        (symbol.Flags() & SymbolFlags.Accessor) != (includes & SymbolFlags.Accessor))
                    {
                        symbol.SetFlags(symbol.Flags() | SymbolFlags.Accessor);
                    }

                    symbol = NewSymbol(SymbolFlags.None, name);
                }
            }
        }

        AddDeclarationToSymbol(symbol, node, includes);
        if (symbol.Parent() is null)
        {
            symbol.SetParent(parent);
        }
        else if (!ReferenceEquals(symbol.Parent(), parent))
        {
            throw new InvalidOperationException("Existing symbol parent should match new one");
        }

        return symbol;
    }

    /// <summary>Returns the declaration symbol name using the binder's computed and ambient-name rules.</summary>
    internal string GetDeclarationName(Node node)
    {
        if (AstTools.IsExportAssignment(node))
        {
            return NodeCasts.AsExportAssignment(node).IsExportEquals
                ? AstTools.InternalSymbolNameExportEquals
                : AstTools.InternalSymbolNameDefault;
        }

        var name = GetNameOfDeclaration(node);
        if (name is not null)
        {
            if (IsAmbientModule(node))
            {
                var moduleName = NodeAccessors.Text(name);
                if (IsGlobalScopeAugmentation(node))
                {
                    return AstTools.InternalSymbolNameGlobal;
                }

                var pattern = Pattern.TryParsePattern(moduleName);
                if (pattern.IsValid() && pattern.StarIndex >= 0)
                {
                    var attributes = ((ModuleDeclaration)node).Attributes;
                    if (attributes is not null)
                    {
                        var nodeId = ((ulong)AstTools.GetNodeId(attributes)).ToString(CultureInfo.InvariantCulture);
                        return AstTools.InternalSymbolNamePrefix + "\"" + moduleName + "\"pattern@" + nodeId;
                    }
                }

                return "\"" + moduleName + "\"";
            }

            if (AstTools.IsPrivateIdentifier(name))
            {
                var containingClass = GetContainingClass(node);
                if (containingClass is null)
                {
                    return AstTools.InternalSymbolNameMissing;
                }

                var containingClassSymbol = NodeAccessors.DeclarationData(containingClass)!.Symbol!;
                return GetSymbolNameForPrivateIdentifier(containingClassSymbol, NodeAccessors.Text(name));
            }

            if (IsPropertyNameLiteral(name) || AstTools.IsJsxNamespacedName(name))
            {
                return NodeAccessors.Text(name);
            }

            if (AstTools.IsComputedPropertyName(name))
            {
                var nameExpression = ((ComputedPropertyName)name).Expression;
                if (IsStringOrNumericLiteralLike(nameExpression))
                {
                    return NodeAccessors.Text(nameExpression!);
                }

                if (nameExpression is not null && IsSignedNumericLiteral(nameExpression))
                {
                    var unary = NodeCasts.AsPrefixUnaryExpression(nameExpression);
                    return ScannerClass.TokenToString(unary.Operator) + NodeAccessors.Text(unary.Operand!);
                }

                throw new InvalidOperationException("Only computed properties with literal names have declaration names");
            }

            return AstTools.InternalSymbolNameMissing;
        }

        return node.Kind switch
        {
            Kind.Constructor => AstTools.InternalSymbolNameConstructor,
            Kind.FunctionType or Kind.CallSignature => AstTools.InternalSymbolNameCall,
            Kind.ConstructorType or Kind.ConstructSignature => AstTools.InternalSymbolNameNew,
            Kind.IndexSignature => AstTools.InternalSymbolNameIndex,
            Kind.ExportDeclaration => AstTools.InternalSymbolNameExportStar,
            Kind.SourceFile or Kind.BinaryExpression => AstTools.InternalSymbolNameExportEquals,
            _ => AstTools.InternalSymbolNameMissing,
        };
    }

    /// <summary>Returns the display text for a declaration name used in diagnostics.</summary>
    internal string GetDisplayName(Node node)
    {
        var nameNode = NodeAccessors.Name(node);
        if (nameNode is not null)
        {
            return DeclarationNameToString(nameNode);
        }

        var name = GetDeclarationName(node);
        return name != AstTools.InternalSymbolNameMissing ? name : "(Missing)";
    }

    /// <summary>Adds symbol flags and a unique declaration, updates the node slot, and selects the value declaration.</summary>
    internal void AddDeclarationToSymbol(Symbol symbol, Node node, SymbolFlags symbolFlags)
    {
        symbol.SetFlags(symbol.Flags() | symbolFlags);
        NodeAccessors.DeclarationData(node)!.Symbol = symbol;
        var declarations = symbol.Declarations();
        symbol.SetDeclarations(declarations is null
            ? NewSingleDeclaration(node)
            : Slice.AppendIfUnique(declarations, node));

        if ((symbol.Flags() & SymbolFlags.ConstEnumOnlyModule) != 0 &&
            (symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Class | SymbolFlags.RegularEnum)) != 0)
        {
            symbol.SetFlags(symbol.Flags() & ~SymbolFlags.ConstEnumOnlyModule);
            NotConstEnumOnlyModules.Add(symbol);
        }

        if ((symbolFlags & SymbolFlags.Value) != 0)
        {
            SetValueDeclaration(symbol, node);
        }
    }

    private Diagnostic CreateDiagnosticForNode(Node node, Message message, params object?[]? args)
    {
        return AstTools.NewDiagnostic(File, GetErrorRangeForNode(File!, node), message, args);
    }

    /// <summary>Reports a diagnostic at the node's declaration error range.</summary>
    internal void ErrorOnNode(Node node, Message message, params object?[]? args)
    {
        AddDiagnostic(CreateDiagnosticForNode(node, message, args));
    }

    /// <summary>Reports a diagnostic at the first token starting at the node's position.</summary>
    internal void ErrorOnFirstToken(Node node, Message message, params object?[]? args)
    {
        AddDiagnostic(AstTools.NewDiagnostic(
            File,
            GetRangeOfTokenAtPosition(File!, node.Pos()),
            message,
            args));
    }

    private void AddDiagnostic(Diagnostic diagnostic)
    {
        var existing = File!.BindDiagnostics();
        if (existing is null)
        {
            File.SetBindDiagnostics([diagnostic]);
            return;
        }

        var updated = new Diagnostic[existing.Length + 1];
        Array.Copy(existing, updated, existing.Length);
        updated[^1] = diagnostic;
        File.SetBindDiagnostics(updated);
    }
}
