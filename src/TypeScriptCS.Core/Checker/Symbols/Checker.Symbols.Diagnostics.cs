// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (diagnostic collection access for symbol and type-reference queries).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes source-file diagnostic reads from the
// shared Checker/Diagnostics collection without owning a second diagnostic store.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns shared checker diagnostics for a source file in upstream collection order.</summary>
    internal Diagnostic[]? GetDiagnosticsForFile(SourceFile sourceFile)
    {
        return Diagnostics.GetDiagnosticsForFile(sourceFile);
    }
}
