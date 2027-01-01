// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileInclude.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the uint8 include-kind discriminant for TypeScriptCS.

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>Identifies why a source file was included in a program.</summary>
internal enum FileIncludeKind : byte
{
    /// <summary>The file was reached through a source-file import.</summary>
    Import = 0,

    /// <summary>The file was reached through a <c>reference path</c> directive.</summary>
    ReferenceFile = 1,

    /// <summary>The file was reached through a <c>reference types</c> directive.</summary>
    TypeReferenceDirective = 2,

    /// <summary>The file was reached through a <c>reference lib</c> directive.</summary>
    LibReferenceDirective = 3,

    /// <summary>The file was supplied as a root input file.</summary>
    RootFile = 4,

    /// <summary>The file is a library selected explicitly or by default.</summary>
    LibFile = 5,

    /// <summary>The file is an entry point for an automatically included type library.</summary>
    AutomaticTypeDirectiveFile = 6,

    /// <summary>The file is a supplemental virtual file produced by a content mapper.</summary>
    ContentMapperSupplemental = 7,
}
