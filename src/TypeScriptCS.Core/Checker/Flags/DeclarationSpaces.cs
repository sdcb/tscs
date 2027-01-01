// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed flags enum; DeclarationSpaces member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum DeclarationSpaces : int
{
    None            = 0,
    ExportValue     = 1 << 0,
    ExportType      = 1 << 1,
    ExportNamespace = 1 << 2,
}
