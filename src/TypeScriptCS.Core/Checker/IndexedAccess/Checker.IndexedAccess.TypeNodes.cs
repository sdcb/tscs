// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go (getTypeFromIndexedAccessTypeNode
// and the keyof branch of getTypeFromTypeOperatorNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates indexed-access and keyof AST-node
// resolution to C# and shares TypeNodeLinks with the existing TypeNodes slice.

using System;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Resolves an <c>IndexedAccessTypeNode</c> and caches its result on the node.</summary>
    internal Type GetTypeFromIndexedAccessTypeNode(Node node)
    {
        if (node.Kind != Kind.IndexedAccessType)
        {
            throw new ArgumentException("Expected an IndexedAccessType node.", nameof(node));
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            IndexedAccessTypeNode indexed = NodeCasts.AsIndexedAccessTypeNode(node);
            Node objectNode = indexed.ObjectType
                ?? throw new InvalidOperationException("IndexedAccessTypeNode has no object type.");
            Node indexNode = indexed.IndexType
                ?? throw new InvalidOperationException("IndexedAccessTypeNode has no index type.");
            Type objectType = GetTypeFromTypeNode(objectNode);
            Type indexType = GetTypeFromTypeNode(indexNode);
            TypeAlias? potentialAlias = GetAliasForTypeNode(node);
            links.ResolvedType = GetIndexedAccessTypeEx(
                objectType,
                indexType,
                AccessFlags.None,
                node,
                potentialAlias);
        }

        return links.ResolvedType;
    }

    /// <summary>Resolves the <c>keyof</c> branch of <c>getTypeFromTypeOperatorNode</c>.</summary>
    internal Type GetTypeFromKeyOfTypeOperatorNode(Node node)
    {
        if (node.Kind != Kind.TypeOperator)
        {
            throw new ArgumentException("Expected a TypeOperator node.", nameof(node));
        }

        TypeOperatorNode typeOperator = NodeCasts.AsTypeOperatorNode(node);
        if (typeOperator.Operator != Kind.KeyOfKeyword)
        {
            throw new ArgumentException("Expected a keyof TypeOperator node.", nameof(node));
        }

        TypeNodeLinks links = TypeNodeLinks.Get(node);
        if (links.ResolvedType is null)
        {
            Node argumentType = typeOperator.Type
                ?? throw new InvalidOperationException("TypeOperatorNode has no argument type.");
            links.ResolvedType = GetIndexType(GetTypeFromTypeNode(argumentType));
        }

        return links.ResolvedType;
    }
}
