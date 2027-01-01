// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (WriteKind constants).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated WriteKind constants to a C# enum with prefix removed.

namespace TypeScriptCS.Printer.Emit;

/// <summary>Selects the writer channel used by a printer write operation.</summary>
internal enum WriteKind
{
    None,
    Keyword,
    Operator,
    Punctuation,
    StringLiteral,
    Parameter,
    Property,
    Comment,
    Literal,
}

/// <summary>Controls comment and source-map handling for an emitted token.</summary>
[System.Flags]
internal enum TokenEmitFlags : uint
{
    None = 0,
    NoComments = 1u << 0,
    IndentLeadingComments = 1u << 1,
    NoSourceMaps = 1u << 2,
}
