// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the text document content-change union
// and its partial and whole-document variants from Go to C#.

using TypeScriptCS.Lsp.Protocol;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Describes an incremental replacement of one document range.</summary>
internal sealed class TextDocumentContentChangePartial
{
    /// <summary>Gets or inits the range of the document that changed.</summary>
    internal Range Range { get; init; }

    /// <summary>Gets or inits the deprecated optional UTF-16 length of the replaced range.</summary>
    internal uint? RangeLength { get; init; }

    /// <summary>Gets or inits the replacement text.</summary>
    internal string Text { get; init; } = string.Empty;
}

/// <summary>Describes a replacement of the entire document text.</summary>
internal sealed class TextDocumentContentChangeWholeDocument
{
    /// <summary>Gets or inits the new text of the whole document.</summary>
    internal string Text { get; init; } = string.Empty;
}

/// <summary>Represents either an incremental or whole-document content change.</summary>
internal sealed class TextDocumentContentChangePartialOrWholeDocument
{
    /// <summary>Gets or inits the partial variant; when present it is applied before the whole-document variant.</summary>
    internal TextDocumentContentChangePartial? Partial { get; init; }

    /// <summary>Gets or inits the whole-document variant.</summary>
    internal TextDocumentContentChangeWholeDocument? WholeDocument { get; init; }
}
