// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (TypeAlias).
// Apache-2.0 modifications: reference identity and nil-receiver behavior are preserved in C#.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Associates a type with an alias symbol and its type arguments.</summary>
internal partial class TypeAlias
{
    /// <summary>Stores the alias symbol; a null value matches the Go nil pointer.</summary>
    internal Symbol? SymbolValue;

    /// <summary>Stores type arguments; null distinguishes a nil Go slice from an empty slice.</summary>
    internal Type[]? TypeArgumentsValue;

    /// <summary>Creates an alias with optional symbol and type arguments.</summary>
    internal TypeAlias(Symbol? symbol = null, Type[]? typeArguments = null)
    {
        SymbolValue = symbol;
        TypeArgumentsValue = typeArguments;
    }
}

/// <summary>Provides null-receiver-compatible accessors matching Go pointer methods.</summary>
internal static class TypeAliasExtensions
{
    /// <summary>Returns the alias symbol, or null when the alias itself is null.</summary>
    internal static Symbol? Symbol(this TypeAlias? alias) => alias?.SymbolValue;

    /// <summary>Returns the alias type arguments, or null when the alias itself is null.</summary>
    internal static Type[]? TypeArguments(this TypeAlias? alias) => alias?.TypeArgumentsValue;
}
