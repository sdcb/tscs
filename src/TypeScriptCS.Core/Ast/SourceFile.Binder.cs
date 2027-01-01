// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated PatternAmbientModule and hand-written SourceFile binder fields for TypeScriptCS.

using TypeScriptCS.Core;

namespace TypeScriptCS.Ast;

/// <summary>Associates an ambient-module pattern with the symbol declared for that pattern.</summary>
internal sealed class PatternAmbientModule
{
    /// <summary>Gets or sets the module-name pattern.</summary>
    internal Pattern Pattern { get; set; }

    /// <summary>Gets or sets the symbol declared for the pattern.</summary>
    internal Symbol? Symbol { get; set; }
}

internal sealed partial class SourceFile
{
    /// <summary>Gets or sets the pattern ambient modules collected while binding.</summary>
    public PatternAmbientModule[]? PatternAmbientModules { get; set; }

    /// <summary>Gets or sets the global exports table, or null when none exists.</summary>
    public SymbolTable? GlobalExports { get; set; }
}
