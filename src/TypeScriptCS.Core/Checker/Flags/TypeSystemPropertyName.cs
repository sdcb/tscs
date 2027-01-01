// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed enum; TypeSystemPropertyName member prefix removed.

namespace TypeScriptCS.Checker;

public enum TypeSystemPropertyName : int
{
    Type                        = 0,
    ResolvedBaseConstructorType = 1,
    DeclaredType                = 2,
    ResolvedReturnType          = 3,
    ResolvedBaseConstraint      = 4,
    ResolvedTypeArguments       = 5,
    ResolvedBaseTypes           = 6,
    WriteType                   = 7,
    InitializerIsUndefined      = 8,
    AliasTarget                 = 9,
}
