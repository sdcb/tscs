// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/includeprocessor.go (includeReasonDiagnosticKey).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the diagnostic cache key with reference identity for reasons.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>
/// Keys include-reason diagnostics by reason identity, relative-name mode, and relative directory.
/// </summary>
internal readonly record struct IncludeReasonDiagnosticKey(
    FileIncludeReason? Reason,
    bool RelativeFileName,
    RootedDirectoryPath RelativeTo);
