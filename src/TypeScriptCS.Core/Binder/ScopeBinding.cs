// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (module/class/source-file declaration routing and
// anonymous/block-scoped binding) and internal/ast/utilities.go (supporting predicates).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; symbol table selection,
// dual local/export symbols, flag derivation, and declaration order are preserved.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    internal static bool IsLocalsContainer(Node node)
    {
        return NodeAccessors.LocalsContainerData(node) is not null;
    }

    internal static SymbolTable GetLocals(Node container)
    {
        var localsContainer = NodeAccessors.LocalsContainerData(container)!;
        localsContainer.Locals ??= SymbolTable.NewSymbolTable();
        return localsContainer.Locals;
    }

    internal static Symbol? GetSymbol(Node node)
    {
        return NodeAccessors.DeclarationData(node)?.Symbol;
    }

    internal static bool IsClassElement(Node node)
    {
        return node.Kind is Kind.Constructor or Kind.PropertyDeclaration or Kind.MethodDeclaration or
            Kind.GetAccessor or Kind.SetAccessor or Kind.IndexSignature or
            Kind.ClassStaticBlockDeclaration or Kind.SemicolonClassElement;
    }

    internal static bool IsStatic(Node node)
    {
        return (IsClassElement(node) && HasSyntacticModifier(node, ModifierFlags.Static)) ||
            AstTools.IsClassStaticBlockDeclaration(node);
    }

    internal static NodeFlags GetCombinedNodeFlags(Node node)
    {
        node = GetRootDeclaration(node);
        var flags = node.Flags;
        if (node.Kind == Kind.VariableDeclaration)
        {
            node = node.Parent!;
        }

        if (node is not null && node.Kind == Kind.VariableDeclarationList)
        {
            flags |= node.Flags;
            node = node.Parent!;
        }

        if (node is not null && node.Kind == Kind.VariableStatement)
        {
            flags |= node.Flags;
        }

        return flags;
    }

    internal static bool IsBlockOrCatchScoped(Node declaration)
    {
        return (GetCombinedNodeFlags(declaration) & NodeFlags.BlockScoped) != 0 ||
            IsCatchClauseVariableDeclarationOrBindingElement(declaration);
    }

    private static bool IsCatchClauseVariableDeclarationOrBindingElement(Node declaration)
    {
        var node = GetRootDeclaration(declaration);
        return node.Kind == Kind.VariableDeclaration && node.Parent?.Kind == Kind.CatchClause;
    }

    internal static bool IsPartOfParameterDeclaration(Node node)
    {
        return GetRootDeclaration(node).Kind == Kind.Parameter;
    }

    internal static bool IsEnumConst(Node node)
    {
        return (GetCombinedModifierFlags(node) & ModifierFlags.Const) != 0;
    }

    internal static bool IsExternalOrCommonJSModule(SourceFile file)
    {
        return file.ExternalModuleIndicator is not null || file.CommonJSModuleIndicator is not null;
    }

    internal bool IsExternalOrCommonJSModule()
    {
        return File!.ExternalModuleIndicator is not null || SeenCommonJSModuleIndicator;
    }

    internal static bool IsImplicitlyExportedJSDocDeclaration(Node node)
    {
        if (node.Parent?.Kind != Kind.SourceFile ||
            !IsExternalOrCommonJSModule((SourceFile)node.Parent))
        {
            return false;
        }

        if (AstTools.IsJSTypeAliasDeclaration(node))
        {
            return true;
        }

        return AstTools.IsModuleDeclaration(node) && (node.Flags & NodeFlags.Reparsed) != 0;
    }

    internal static bool IsObjectLiteralMethod(Node node)
    {
        return node.Kind == Kind.MethodDeclaration && node.Parent?.Kind == Kind.ObjectLiteralExpression;
    }

    internal static Node? FindAncestor(Node? node, Func<Node, bool> callback)
    {
        while (node is not null)
        {
            if (callback(node))
            {
                return node;
            }

            node = node.Parent;
        }

        return null;
    }

    internal static Node? GetInferTypeContainer(Node node)
    {
        var extendsType = FindAncestor(node, current =>
        {
            var parent = current.Parent;
            return parent is not null &&
                parent.Kind == Kind.ConditionalType &&
                ReferenceEquals(((ConditionalTypeNode)parent).ExtendsType, current);
        });
        return extendsType?.Parent;
    }

    /// <summary>Declares an exported or local member in the current module-like container.</summary>
    internal Symbol DeclareModuleMember(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        var container = Container!;
        var hasExportModifier = (GetCombinedModifierFlags(node) & ModifierFlags.Export) != 0 ||
            IsImplicitlyExportedJSDocDeclaration(node);
        if ((symbolFlags & SymbolFlags.Alias) != 0)
        {
            if (node.Kind == Kind.ExportSpecifier ||
                (node.Kind == Kind.ImportEqualsDeclaration && hasExportModifier))
            {
                return DeclareSymbol(
                    AstTools.GetExports(GetSymbol(container)!, SymbolExtraArena),
                    GetSymbol(container),
                    node,
                    symbolFlags,
                    symbolExcludes);
            }

            return DeclareSymbol(GetLocals(container), null, node, symbolFlags, symbolExcludes);
        }

        if (!IsAmbientModule(node) &&
            (hasExportModifier || (container.Flags & NodeFlags.ExportContext) != 0))
        {
            if (!IsLocalsContainer(container) ||
                (HasSyntacticModifier(node, ModifierFlags.Default) &&
                    GetDeclarationName(node) == AstTools.InternalSymbolNameMissing))
            {
                return DeclareSymbol(
                    AstTools.GetExports(GetSymbol(container)!, SymbolExtraArena),
                    GetSymbol(container),
                    node,
                    symbolFlags,
                    symbolExcludes);
            }

            var exportKind = (symbolFlags & SymbolFlags.Value) != 0
                ? SymbolFlags.ExportValue
                : SymbolFlags.None;
            var local = DeclareSymbol(GetLocals(container), null, node, exportKind, symbolExcludes);
            var exported = DeclareSymbol(
                AstTools.GetExports(GetSymbol(container)!, SymbolExtraArena),
                GetSymbol(container),
                node,
                symbolFlags,
                symbolExcludes);
            local.SetExportSymbol(exported, SymbolExtraArena);
            NodeAccessors.ExportableData(node)!.LocalSymbol = local;
            return local;
        }

        return DeclareSymbol(GetLocals(container), null, node, symbolFlags, symbolExcludes);
    }

    /// <summary>Declares a static member on the container's exports table or an instance member on its members table.</summary>
    internal Symbol DeclareClassMember(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        var containerSymbol = GetSymbol(Container!)!;
        return IsStatic(node)
            ? DeclareSymbol(AstTools.GetExports(containerSymbol, SymbolExtraArena), containerSymbol, node, symbolFlags, symbolExcludes)
            : DeclareSymbol(AstTools.GetMembers(containerSymbol, SymbolExtraArena), containerSymbol, node, symbolFlags, symbolExcludes);
    }

    /// <summary>Declares a source-file member, routing external modules through module member publication.</summary>
    internal Symbol DeclareSourceFileMember(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        if (IsExternalModule(File!))
        {
            return DeclareModuleMember(node, symbolFlags, symbolExcludes);
        }

        return DeclareSymbol(GetLocals(File!.AsNode()), null, node, symbolFlags, symbolExcludes);
    }

    /// <summary>Selects the symbol table for the current container kind and declares the member there.</summary>
    internal Symbol DeclareSymbolAndAddToSymbolTable(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        var container = Container!;
        switch (container.Kind)
        {
            case Kind.ModuleDeclaration:
                return DeclareModuleMember(node, symbolFlags, symbolExcludes);

            case Kind.SourceFile:
                return DeclareSourceFileMember(node, symbolFlags, symbolExcludes);

            case Kind.ClassExpression:
            case Kind.ClassDeclaration:
                return DeclareClassMember(node, symbolFlags, symbolExcludes);

            case Kind.EnumDeclaration:
                var enumSymbol = GetSymbol(container)!;
                return DeclareSymbol(
                    AstTools.GetExports(enumSymbol, SymbolExtraArena),
                    enumSymbol,
                    node,
                    symbolFlags,
                    symbolExcludes);

            case Kind.TypeLiteral:
            case Kind.ObjectLiteralExpression:
            case Kind.InterfaceDeclaration:
            case Kind.JsxAttributes:
                var memberContainerSymbol = GetSymbol(container)!;
                return DeclareSymbol(
                    AstTools.GetMembers(memberContainerSymbol, SymbolExtraArena),
                    memberContainerSymbol,
                    node,
                    symbolFlags,
                    symbolExcludes);

            case Kind.FunctionType:
            case Kind.ConstructorType:
            case Kind.CallSignature:
            case Kind.ConstructSignature:
            case Kind.IndexSignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
            case Kind.Constructor:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.ClassStaticBlockDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.MappedType:
                return DeclareSymbol(GetLocals(container), null, node, symbolFlags, symbolExcludes);

            default:
                throw new InvalidOperationException("Unhandled case in declareSymbolAndAddToSymbolTable");
        }
    }

    /// <summary>Creates an anonymous symbol and records the declaration directly on it.</summary>
    internal void BindAnonymousDeclaration(Node node, SymbolFlags symbolFlags, string name)
    {
        var symbol = NewSymbol(symbolFlags, name);
        if ((symbolFlags & (SymbolFlags.EnumMember | SymbolFlags.ClassMember)) != 0)
        {
            symbol.SetParent(GetSymbol(Container!));
        }

        AddDeclarationToSymbol(symbol, node, symbolFlags);
    }

    /// <summary>Declares a block-scoped symbol in the active block/module/source-file scope.</summary>
    internal void BindBlockScopedDeclaration(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        var blockScopeContainer = BlockScopeContainer!;
        switch (blockScopeContainer.Kind)
        {
            case Kind.ModuleDeclaration:
                DeclareModuleMember(node, symbolFlags, symbolExcludes);
                break;

            case Kind.SourceFile:
                if (IsExternalOrCommonJSModule())
                {
                    DeclareModuleMember(node, symbolFlags, symbolExcludes);
                    break;
                }

                goto default;

            default:
                DeclareSymbol(GetLocals(blockScopeContainer), null, node, symbolFlags, symbolExcludes);
                break;
        }
    }

    /// <summary>Binds an enum declaration as a const enum or regular enum symbol.</summary>
    internal void BindEnumDeclaration(Node node)
    {
        if (IsEnumConst(node))
        {
            BindBlockScopedDeclaration(node, SymbolFlags.ConstEnum, SymbolFlags.ConstEnumExcludes);
        }
        else
        {
            BindBlockScopedDeclaration(node, SymbolFlags.RegularEnum, SymbolFlags.RegularEnumExcludes);
        }
    }

    /// <summary>Creates the signature symbol and wrapper type-literal symbol for a function or constructor type.</summary>
    internal void BindFunctionOrConstructorType(Node node)
    {
        var symbol = NewSymbol(SymbolFlags.Signature, GetDeclarationName(node));
        AddDeclarationToSymbol(symbol, node, SymbolFlags.Signature);
        var typeLiteralSymbol = NewSymbol(SymbolFlags.TypeLiteral, AstTools.InternalSymbolNameType);
        AddDeclarationToSymbol(typeLiteralSymbol, node, SymbolFlags.TypeLiteral);
        typeLiteralSymbol.SetMembers(SymbolTable.NewSymbolTable(), SymbolExtraArena);
        typeLiteralSymbol.Members()!.Set(symbol.Name(), symbol);
    }

    /// <summary>Declares a type parameter in its infer-type, signature/container, or anonymous scope.</summary>
    internal void BindTypeParameter(Node node)
    {
        if (node.Parent?.Kind == Kind.InferType)
        {
            var container = GetInferTypeContainer(node.Parent);
            if (container is not null)
            {
                DeclareSymbol(
                    GetLocals(container),
                    null,
                    node,
                    SymbolFlags.TypeParameter,
                    SymbolFlags.TypeParameterExcludes);
                return;
            }

            BindAnonymousDeclaration(node, SymbolFlags.TypeParameter, GetDeclarationName(node));
            return;
        }

        DeclareSymbolAndAddToSymbolTable(
            node,
            SymbolFlags.TypeParameter,
            SymbolFlags.TypeParameterExcludes);
    }
}
