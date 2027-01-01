// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed enum; ReferenceHint member prefix removed.

namespace TypeScriptCS.Checker;

public enum ReferenceHint : int
{
    Unspecified        = 0,
    Identifier         = 1,
    Property           = 2,
    ExportAssignment   = 3,
    Jsx                = 4,
    ExportImportEquals = 5,
    ExportSpecifier    = 6,
    Decorator          = 7,
}
