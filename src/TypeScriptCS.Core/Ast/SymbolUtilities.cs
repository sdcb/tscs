// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/utilities.go (symbol, private-identifier, source-file, and ambient-module helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; node ancestry, ambient-name parsing, and modifier behavior are preserved.

using System.Diagnostics.CodeAnalysis;

namespace TypeScriptCS.Ast;

/// <summary>Provides node accessor helpers needed by symbol utilities.</summary>
internal static class SymbolNodeExtensions
{
    /// <summary>Returns the node's modifier flags from its modifier list, or none when absent.</summary>
    internal static ModifierFlags ModifierFlags(this Node node)
    {
        if (node is null)
        {
            throw new NullReferenceException();
        }

        return node is IModifiersBase { Modifiers: { } modifiers }
            ? modifiers.ModifierFlags
            : TypeScriptCS.Ast.ModifierFlags.None;
    }
}

internal static partial class Ast
{
    /// <summary>Returns true for method declarations, get accessors, and set accessors.</summary>
    internal static bool IsMethodOrAccessor(Node node)
    {
        return node.Kind is Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor;
    }

    /// <summary>Returns true for property, method, or accessor declarations named by a private identifier.</summary>
    internal static bool IsPrivateIdentifierClassElementDeclaration(Node node)
    {
        return (IsPropertyDeclaration(node) || IsMethodOrAccessor(node)) &&
            IsPrivateIdentifier(((INamedMemberBase)node).Name!);
    }

    /// <summary>Walks up parent links to return the containing source file, or null when unowned.</summary>
    internal static SourceFile? GetSourceFileOfNode(Node? node)
    {
        for (; node is not null; node = node.Parent)
        {
            if (node.Kind == Kind.SourceFile)
            {
                return node.AsSourceFile();
            }
        }

        return null;
    }

    /// <summary>Returns true when the supplied symbol name denotes an ambient module.</summary>
    internal static bool IsAmbientModuleSymbolName(string s)
    {
        var (_, ok) = TryGetAmbientModuleNameFromSymbolName(s);
        return ok;
    }

    /// <summary>
    /// Extracts an ambient module name from a quoted module symbol name or an internal
    /// <c>"modulename"pattern@nodeId</c> name.
    /// </summary>
    internal static (string Name, bool Ok) TryGetAmbientModuleNameFromSymbolName(string s)
    {
        if (s.StartsWith('"') && s.EndsWith('"'))
        {
            return (s[1..^1], true);
        }

        var patternPrefix = InternalSymbolNamePrefix + "\"";
        if (!s.StartsWith(patternPrefix, StringComparison.Ordinal))
        {
            return (string.Empty, false);
        }

        var rest = s[patternPrefix.Length..];
        var markerIndex = rest.LastIndexOf("\"pattern@", StringComparison.Ordinal);
        if (markerIndex < 1)
        {
            return (string.Empty, false);
        }

        return (rest[..markerIndex], true);
    }

    /// <summary>Asserts an upstream debug invariant and throws when it does not hold.</summary>
    private static void DebugAssert([DoesNotReturnIf(false)] bool value, string message)
    {
        if (!value)
        {
            throw new InvalidOperationException("Debug failure. False expression: " + message);
        }
    }
}
