// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/emitresolver.go and checker/emitresolver.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: defines the JSX-facing subset of the upstream EmitResolver contract.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Transformer.Jsx;

/// <summary>Exposes the upstream emit-resolver services consumed by the JSX transformer.</summary>
internal interface IJsxEmitResolver
{
    /// <summary>Returns the configured or pragma-selected JSX factory entity for a source location.</summary>
    Node? GetJsxFactoryEntity(Node location);

    /// <summary>Returns the configured or pragma-selected JSX fragment factory entity for a source location.</summary>
    Node? GetJsxFragmentFactoryEntity(Node location);

    /// <summary>Returns the declaration container that owns an exported reference, if any.</summary>
    Node? GetReferencedExportContainer(Node node, bool prefixLocals);

    /// <summary>Records the generated import declaration associated with a synthetic identifier.</summary>
    void SetReferencedImportDeclaration(Node node, Node declaration);
}
