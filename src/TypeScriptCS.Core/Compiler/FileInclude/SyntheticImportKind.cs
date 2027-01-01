// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileInclude.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the uint8 synthetic-import discriminator for TypeScriptCS.

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>
/// Identifies a synthetic import by kind rather than by node so include reasons remain valid
/// when a program reuses them with a replaced source file.
/// </summary>
internal enum SyntheticImportKind : byte
{
    /// <summary>The import came from a real source-file node.</summary>
    None = 0,

    /// <summary>The import was synthesized for the <c>importHelpers</c> option.</summary>
    Helpers = 1,

    /// <summary>The import was synthesized for the automatic JSX runtime.</summary>
    JSXRuntime = 2,
}
