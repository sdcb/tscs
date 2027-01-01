// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/parseoptions.go and tsc/internal/ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated external-module indicator selection and import, export, import.meta, and JSX probes for TypeScriptCS.

using TypeScriptCS.Core;

namespace TypeScriptCS.Ast;

internal static partial class Ast
{
    /// <summary>Sets the node that marks the supplied source file as an external module.</summary>
    internal static void SetExternalModuleIndicator(
        SourceFile file,
        ExternalModuleIndicatorOptions opts)
    {
        file.ExternalModuleIndicator = GetExternalModuleIndicator(file, opts);
    }

    private static Node? GetExternalModuleIndicator(
        SourceFile file,
        ExternalModuleIndicatorOptions opts)
    {
        if (file.ScriptKind == ScriptKind.JSON)
        {
            return null;
        }

        Node? node = IsFileProbablyExternalModule(file);
        if (node is not null)
        {
            return node;
        }

        if (file.IsDeclarationFile)
        {
            return null;
        }

        if (opts.JSX)
        {
            node = IsFileModuleFromUsingJSXTag(file);
            if (node is not null)
            {
                return node;
            }
        }

        if (opts.Force)
        {
            return file.AsNode();
        }

        return null;
    }

    private static Node? IsFileProbablyExternalModule(SourceFile sourceFile)
    {
        Node[]? statements = sourceFile.Statements?.Nodes;
        if (statements is not null)
        {
            foreach (Node statement in statements)
            {
                if (statement is not null && IsAnExternalModuleIndicatorNode(statement))
                {
                    return statement;
                }
            }
        }

        return GetImportMetaIfNecessary(sourceFile);
    }

    private static bool IsAnExternalModuleIndicatorNode(Node node)
    {
        return HasSyntacticModifier(node, ModifierFlags.Export) ||
            IsImportEqualsDeclaration(node) &&
                IsExternalModuleReference(((ImportEqualsDeclaration)node).ModuleReference!) ||
            IsImportDeclaration(node) ||
            IsExportAssignment(node) ||
            IsExportDeclaration(node);
    }

    private static Node? GetImportMetaIfNecessary(SourceFile sourceFile)
    {
        if ((sourceFile.AsNode().Flags & NodeFlags.PossiblyContainsImportMeta) != 0)
        {
            return FindChildNode(sourceFile.AsNode(), IsImportMeta);
        }

        return null;
    }

    private static Node? FindChildNode(Node root, Func<Node, bool> check)
    {
        Node? result = null;
        bool Visit(Node node)
        {
            if (check(node))
            {
                result = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        Visit(root);
        return result;
    }

    private static Node? IsFileModuleFromUsingJSXTag(SourceFile file)
    {
        return WalkTreeForJSXTags(file.AsNode());
    }

    private static Node? WalkTreeForJSXTags(Node node)
    {
        Node? found = null;
        bool Visit(Node current)
        {
            if (found is not null)
            {
                return true;
            }

            // SubtreeFacts JSX pruning is not yet ported. A full preorder walk preserves
            // the same first-match result while that cache remains absent.
            if (IsJsxOpeningLikeElement(current) || IsJsxFragment(current))
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        Visit(node);
        return found;
    }

    /// <summary>Determines whether a node carries any of the supplied syntactic modifier flags.</summary>
    internal static bool HasSyntacticModifier(Node node, ModifierFlags flags)
    {
        return (node.ModifierFlags() & flags) != 0;
    }

    /// <summary>Determines whether a node is the <c>import.meta</c> meta-property.</summary>
    internal static bool IsImportMeta(Node node)
    {
        if (node.Kind == Kind.MetaProperty)
        {
            var metaProperty = (MetaProperty)node;
            return metaProperty.KeywordToken == Kind.ImportKeyword &&
                metaProperty.Name is Identifier { Text: "meta" };
        }

        return false;
    }

    /// <summary>Determines whether a node is a JSX opening or self-closing element.</summary>
    internal static bool IsJsxOpeningLikeElement(Node node)
    {
        return IsJsxOpeningElement(node) || IsJsxSelfClosingElement(node);
    }
}
