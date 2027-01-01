// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (PrinterOptions, PrintHandlers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated printer option and callback records to C# properties.

using TypeScriptCS.Core;

namespace TypeScriptCS.Printer.Emit;

/// <summary>Options that affect textual printer output.</summary>
internal sealed class PrinterOptions
{
    internal bool RemoveComments { get; set; }

    internal NewLineKind NewLine { get; set; }

    internal bool OmitTrailingSemicolon { get; set; }

    internal bool NoEmitHelpers { get; set; }

    internal ScriptTarget Target { get; set; }

    internal bool SourceMap { get; set; }

    internal bool InlineSourceMap { get; set; }

    internal bool InlineSources { get; set; }

    internal bool OmitBraceSourceMapPositions { get; set; }

    internal bool OnlyPrintJSDocStyle { get; set; }

    internal bool NeverAsciiEscape { get; set; }

    internal bool PreserveSourceNewlines { get; set; }

    internal bool TerminateUnterminatedLiterals { get; set; }
}

/// <summary>Optional callbacks observed by the printer around nodes, lists, and tokens.</summary>
internal sealed class PrintHandlers
{
    internal Func<string, bool>? HasGlobalName { get; set; }

    internal Func<ISourceMapSource, int, (ISourceMapSource? Source, int Position, bool Ok)>? MapSourcePosition { get; set; }

    internal Action<Ast.Node?>? OnBeforeEmitNode { get; set; }

    internal Action<Ast.Node?>? OnAfterEmitNode { get; set; }

    internal Action<Ast.NodeList?>? OnBeforeEmitNodeList { get; set; }

    internal Action<Ast.NodeList?>? OnAfterEmitNodeList { get; set; }

    internal Action<Ast.Node?>? OnBeforeEmitToken { get; set; }

    internal Action<Ast.Node?>? OnAfterEmitToken { get; set; }
}
