// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated DocumentSymbol, SymbolInformation,
// SymbolKind, SymbolTag, and the document-symbol response union to C#.

using TypeScriptCS.Lsp.Protocol;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.Navigation;

/// <summary>Identifies the LSP kind of a document or workspace symbol.</summary>
internal enum SymbolKind : uint
{
    File = 1,
    Module = 2,
    Namespace = 3,
    Package = 4,
    Class = 5,
    Method = 6,
    Property = 7,
    Field = 8,
    Constructor = 9,
    Enum = 10,
    Interface = 11,
    Function = 12,
    Variable = 13,
    Constant = 14,
    String = 15,
    Number = 16,
    Boolean = 17,
    Array = 18,
    Object = 19,
    Key = 20,
    Null = 21,
    EnumMember = 22,
    Struct = 23,
    Event = 24,
    Operator = 25,
    TypeParameter = 26,
}

/// <summary>Provides additional symbol rendering metadata.</summary>
internal enum SymbolTag : uint
{
    Deprecated = 1,
}

/// <summary>Represents a hierarchical document symbol with full and selection ranges.</summary>
internal sealed class DocumentSymbol
{
    /// <summary>Gets or inits the display name.</summary>
    internal string Name { get; init; } = string.Empty;

    /// <summary>Gets or inits optional display detail.</summary>
    internal string? Detail { get; init; }

    /// <summary>Gets or inits the symbol kind.</summary>
    internal SymbolKind Kind { get; init; }

    /// <summary>Gets or inits optional symbol tags, preserving null versus empty.</summary>
    internal SymbolTag[]? Tags { get; init; }

    /// <summary>Gets or inits the deprecated flag when supplied.</summary>
    internal bool? Deprecated { get; init; }

    /// <summary>Gets or inits the range enclosing the symbol declaration.</summary>
    internal Range Range { get; init; }

    /// <summary>Gets or inits the range that should be selected when the symbol is chosen.</summary>
    internal Range SelectionRange { get; init; }

    /// <summary>Gets or inits child symbols, preserving null versus an empty array.</summary>
    internal DocumentSymbol[]? Children { get; set; }
}

/// <summary>Represents a flattened document symbol entry.</summary>
internal readonly struct SymbolInformation
{
    /// <summary>Gets or inits the display name.</summary>
    internal string Name { get; init; }

    /// <summary>Gets or inits the symbol kind.</summary>
    internal SymbolKind Kind { get; init; }

    /// <summary>Gets or inits optional symbol tags.</summary>
    internal SymbolTag[]? Tags { get; init; }

    /// <summary>Gets or inits the containing symbol name when nested.</summary>
    internal string? ContainerName { get; init; }

    /// <summary>Gets or inits the deprecated flag when supplied.</summary>
    internal bool? Deprecated { get; init; }

    /// <summary>Gets or inits the document location of the symbol.</summary>
    internal Location Location { get; init; }
}

/// <summary>Represents either hierarchical document symbols or flat symbol information.</summary>
internal sealed class DocumentSymbolResponse
{
    /// <summary>Gets or inits the hierarchical response variant.</summary>
    internal DocumentSymbol[]? DocumentSymbols { get; init; }

    /// <summary>Gets or inits the flat response variant.</summary>
    internal SymbolInformation[]? SymbolInformations { get; init; }
}
