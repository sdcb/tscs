// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go
// (getTypeFromTypeLiteralOrFunctionOrConstructorTypeNode) and
// internal/checker/types.go (emptyTypeLiteralType initialization state).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports AST type-literal, function-type, and
// constructor-type allocation to C#. Member, signature, and index-signature
// resolution are delegated to the shared ObjectTypes and Signatures slices.

using System;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Shared anonymous type returned for empty type literals without aliases.</summary>
    internal Type? EmptyTypeLiteralType;

    /// <summary>Initializes the shared empty type-literal singleton on first use.</summary>
    internal Type EnsureEmptyTypeLiteralType()
    {
        if (EmptyTypeLiteralType is not null)
        {
            return EmptyTypeLiteralType;
        }

        Symbol symbol = NewSymbolEx(
            SymbolFlags.TypeLiteral,
            AstApi.InternalSymbolNameType,
            CheckFlags.None);
        Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
        SetStructuredTypeMembers(type, null, null, null, null);
        EmptyTypeLiteralType = type;
        return type;
    }

    /// <summary>
    /// Creates the cached anonymous type for a type literal, function type, or
    /// constructor type; empty unaliased literals share the upstream singleton.
    /// </summary>
    private Type GetTypeFromTypeLiteralOrFunctionOrConstructorTypeNode(Node node)
    {
        _ = EnsureEmptyTypeLiteralType();
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            TypeAlias? alias = GetAliasForTypeNode(node);
            Symbol? symbol = NodeAccessors.DeclarationData(node)?.Symbol;
            if (symbol is null || (GetMembersOfSymbol(symbol).Len() == 0 && alias is null))
            {
                links.ResolvedType = EnsureEmptyTypeLiteralType();
            }
            else
            {
                Type type = NewObjectType(ObjectFlags.Anonymous, symbol);
                type.AliasValue = alias;
                links.ResolvedType = type;
            }
        }

        return links.ResolvedType;
    }
}
