// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go and tsc/internal/lsp/lsproto/structcodec.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: manual, reflection-free UTF-8 JSON result encoding
// with upstream field order, omission rules, and Go-compatible string escaping.

using System.Buffers;
using System.Globalization;
using System.Text;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Navigation;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.Lsp.Session;
using TypeScriptCS.Lsp.Transport;
using IntegerOrString = TypeScriptCS.Lsp.Protocol.IntegerOrString;
using LspDiagnostic = TypeScriptCS.Lsp.Protocol.Diagnostic;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.Server;

/// <summary>Serializes typed server results into AOT-safe compact UTF-8 JSON payloads.</summary>
internal static class ServerResults
{
    /// <summary>Serializes InitializeResult with capabilities before serverInfo, matching Go field order.</summary>
    internal static JsonValue SerializeInitializeResult(InitializeResult result)
    {
        var writer = new ArrayBufferWriter<byte>(256);
        AppendAscii(writer, "{\"capabilities\":{");
        AppendAscii(writer, "\"positionEncoding\":");
        AppendString(writer, result.Capabilities.PositionEncoding.Value);
        AppendAscii(writer, ",\"textDocumentSync\":{");
        AppendAscii(writer, "\"openClose\":");
        AppendBool(writer, result.Capabilities.TextDocumentSync.OpenClose);
        AppendAscii(writer, ",\"change\":");
        AppendUInt32(writer, (uint)result.Capabilities.TextDocumentSync.Change);
        AppendAscii(writer, ",\"save\":");
        AppendBool(writer, result.Capabilities.TextDocumentSync.Save);
        AppendAscii(writer, "},\"documentSymbolProvider\":");
        AppendBool(writer, result.Capabilities.DocumentSymbolProvider);
        AppendAscii(writer, ",\"foldingRangeProvider\":");
        AppendBool(writer, result.Capabilities.FoldingRangeProvider);
        AppendAscii(writer, ",\"selectionRangeProvider\":");
        AppendBool(writer, result.Capabilities.SelectionRangeProvider);
        AppendAscii(writer, ",\"diagnosticProvider\":{\"identifier\":");
        AppendString(writer, result.Capabilities.DiagnosticProvider.Identifier);
        AppendAscii(writer, ",\"interFileDependencies\":");
        AppendBool(writer, result.Capabilities.DiagnosticProvider.InterFileDependencies);
        AppendAscii(writer, ",\"workspaceDiagnostics\":");
        AppendBool(writer, result.Capabilities.DiagnosticProvider.WorkspaceDiagnostics);
        AppendAscii(writer, "}},\"serverInfo\":{\"name\":");
        AppendString(writer, result.ServerInfo.Name);
        AppendAscii(writer, ",\"version\":");
        AppendString(writer, result.ServerInfo.Version);
        AppendAscii(writer, "}}");
        return JsonValue.Parse(writer.WrittenSpan);
    }

    /// <summary>Serializes a full document diagnostic report.</summary>
    internal static JsonValue SerializeDiagnosticReport(RelatedFullDocumentDiagnosticReport report)
    {
        var writer = new ArrayBufferWriter<byte>(256);
        AppendAscii(writer, "{\"kind\":");
        AppendString(writer, report.Kind.Value);
        if (report.ResultId is not null)
        {
            AppendAscii(writer, ",\"resultId\":");
            AppendString(writer, report.ResultId);
        }

        AppendAscii(writer, ",\"items\":[");
        for (int i = 0; i < report.Items.Length; i++)
        {
            if (i != 0)
            {
                AppendByte(writer, (byte)',');
            }

            AppendDiagnostic(writer, report.Items[i]);
        }

        AppendAscii(writer, "]}");
        return JsonValue.Parse(writer.WrittenSpan);
    }

    /// <summary>Serializes hierarchical or flat document symbol responses.</summary>
    internal static JsonValue SerializeDocumentSymbolResponse(DocumentSymbolResponse response)
    {
        var writer = new ArrayBufferWriter<byte>(256);
        if (response.DocumentSymbols is not null)
        {
            AppendByte(writer, (byte)'[');
            for (int i = 0; i < response.DocumentSymbols.Length; i++)
            {
                if (i != 0)
                {
                    AppendByte(writer, (byte)',');
                }

                AppendDocumentSymbol(writer, response.DocumentSymbols[i]);
            }

            AppendByte(writer, (byte)']');
        }
        else if (response.SymbolInformations is not null)
        {
            AppendByte(writer, (byte)'[');
            for (int i = 0; i < response.SymbolInformations.Length; i++)
            {
                if (i != 0)
                {
                    AppendByte(writer, (byte)',');
                }

                AppendSymbolInformation(writer, response.SymbolInformations[i]);
            }

            AppendByte(writer, (byte)']');
        }
        else
        {
            AppendAscii(writer, "null");
        }

        return JsonValue.Parse(writer.WrittenSpan);
    }

    /// <summary>Serializes folding ranges or upstream union null.</summary>
    internal static JsonValue SerializeFoldingRangeResponse(FoldingRangeResponse response)
    {
        var writer = new ArrayBufferWriter<byte>(256);
        if (response.FoldingRanges is null)
        {
            AppendAscii(writer, "null");
            return JsonValue.Parse(writer.WrittenSpan);
        }

        AppendByte(writer, (byte)'[');
        for (int i = 0; i < response.FoldingRanges.Length; i++)
        {
            if (i != 0)
            {
                AppendByte(writer, (byte)',');
            }

            AppendFoldingRange(writer, response.FoldingRanges[i]);
        }

        AppendByte(writer, (byte)']');
        return JsonValue.Parse(writer.WrittenSpan);
    }

    /// <summary>Serializes selection ranges or the upstream nullable response union.</summary>
    internal static JsonValue SerializeSelectionRangeResponse(SelectionRangeResponse response)
    {
        var writer = new ArrayBufferWriter<byte>(256);
        if (response.SelectionRanges is null)
        {
            AppendAscii(writer, "null");
            return JsonValue.Parse(writer.WrittenSpan);
        }

        AppendByte(writer, (byte)'[');
        for (int index = 0; index < response.SelectionRanges.Length; index++)
        {
            if (index != 0)
            {
                AppendByte(writer, (byte)',');
            }

            AppendSelectionRange(writer, response.SelectionRanges[index]);
        }

        AppendByte(writer, (byte)']');
        return JsonValue.Parse(writer.WrittenSpan);
    }

    private static void AppendDiagnostic(ArrayBufferWriter<byte> writer, LspDiagnostic diagnostic)
    {
        AppendAscii(writer, "{\"range\":");
        AppendRange(writer, diagnostic.Range);
        if (diagnostic.Severity is DiagnosticSeverity severity)
        {
            AppendAscii(writer, ",\"severity\":");
            AppendUInt32(writer, (uint)severity);
        }

        if (diagnostic.Code is IntegerOrString code)
        {
            AppendAscii(writer, ",\"code\":");
            if (code.Integer is int integer)
            {
                AppendInt32(writer, integer);
            }
            else if (code.String is string text)
            {
                AppendString(writer, text);
            }
            else
            {
                AppendAscii(writer, "null");
            }
        }

        if (diagnostic.Source is not null)
        {
            AppendAscii(writer, ",\"source\":");
            AppendString(writer, diagnostic.Source);
        }

        AppendAscii(writer, ",\"message\":");
        if (diagnostic.Message.String is not null)
        {
            AppendString(writer, diagnostic.Message.String);
        }
        else if (diagnostic.Message.MarkupContent is MarkupContent markup)
        {
            AppendAscii(writer, "{\"kind\":");
            AppendString(writer, markup.Kind);
            AppendAscii(writer, ",\"value\":");
            AppendString(writer, markup.Value);
            AppendByte(writer, (byte)'}');
        }
        else
        {
            AppendString(writer, string.Empty);
        }

        if (diagnostic.Tags is not null)
        {
            AppendAscii(writer, ",\"tags\":[");
            for (int i = 0; i < diagnostic.Tags.Length; i++)
            {
                if (i != 0)
                {
                    AppendByte(writer, (byte)',');
                }

                AppendUInt32(writer, (uint)diagnostic.Tags[i]);
            }

            AppendByte(writer, (byte)']');
        }

        if (diagnostic.RelatedInformation is not null)
        {
            AppendAscii(writer, ",\"relatedInformation\":[");
            for (int i = 0; i < diagnostic.RelatedInformation.Length; i++)
            {
                if (i != 0)
                {
                    AppendByte(writer, (byte)',');
                }

                DiagnosticRelatedInformation related = diagnostic.RelatedInformation[i];
                AppendAscii(writer, "{\"location\":{\"uri\":");
                AppendString(writer, related.Location.Uri.Value);
                AppendAscii(writer, ",\"range\":");
                AppendRange(writer, related.Location.Range);
                AppendAscii(writer, "},\"message\":");
                AppendString(writer, related.Message);
                AppendByte(writer, (byte)'}');
            }

            AppendByte(writer, (byte)']');
        }

        AppendByte(writer, (byte)'}');
    }

    private static void AppendDocumentSymbol(ArrayBufferWriter<byte> writer, DocumentSymbol symbol)
    {
        AppendAscii(writer, "{\"name\":");
        AppendString(writer, symbol.Name);
        if (symbol.Detail is not null)
        {
            AppendAscii(writer, ",\"detail\":");
            AppendString(writer, symbol.Detail);
        }

        AppendAscii(writer, ",\"kind\":");
        AppendUInt32(writer, (uint)symbol.Kind);
        AppendOptionalTags(writer, symbol.Tags);
        if (symbol.Deprecated is bool deprecated)
        {
            AppendAscii(writer, ",\"deprecated\":");
            AppendBool(writer, deprecated);
        }

        AppendAscii(writer, ",\"range\":");
        AppendRange(writer, symbol.Range);
        AppendAscii(writer, ",\"selectionRange\":");
        AppendRange(writer, symbol.SelectionRange);
        if (symbol.Children is not null)
        {
            AppendAscii(writer, ",\"children\":[");
            for (int i = 0; i < symbol.Children.Length; i++)
            {
                if (i != 0)
                {
                    AppendByte(writer, (byte)',');
                }

                AppendDocumentSymbol(writer, symbol.Children[i]);
            }

            AppendByte(writer, (byte)']');
        }

        AppendByte(writer, (byte)'}');
    }

    private static void AppendSymbolInformation(ArrayBufferWriter<byte> writer, SymbolInformation symbol)
    {
        AppendAscii(writer, "{\"name\":");
        AppendString(writer, symbol.Name);
        AppendAscii(writer, ",\"kind\":");
        AppendUInt32(writer, (uint)symbol.Kind);
        AppendOptionalTags(writer, symbol.Tags);
        if (symbol.ContainerName is not null)
        {
            AppendAscii(writer, ",\"containerName\":");
            AppendString(writer, symbol.ContainerName);
        }

        if (symbol.Deprecated is bool deprecated)
        {
            AppendAscii(writer, ",\"deprecated\":");
            AppendBool(writer, deprecated);
        }

        AppendAscii(writer, ",\"location\":{\"uri\":");
        AppendString(writer, symbol.Location.Uri.Value);
        AppendAscii(writer, ",\"range\":");
        AppendRange(writer, symbol.Location.Range);
        AppendAscii(writer, "}}");
    }

    private static void AppendSelectionRange(ArrayBufferWriter<byte> writer, SelectionRange range)
    {
        AppendAscii(writer, "{\"range\":");
        AppendRange(writer, range.Range);
        if (range.Parent is not null)
        {
            AppendAscii(writer, ",\"parent\":");
            AppendSelectionRange(writer, range.Parent);
        }

        AppendByte(writer, (byte)'}');
    }

    private static void AppendFoldingRange(ArrayBufferWriter<byte> writer, FoldingRange range)
    {
        AppendAscii(writer, "{\"startLine\":");
        AppendUInt32(writer, range.StartLine);
        if (range.StartCharacter is uint startCharacter)
        {
            AppendAscii(writer, ",\"startCharacter\":");
            AppendUInt32(writer, startCharacter);
        }

        AppendAscii(writer, ",\"endLine\":");
        AppendUInt32(writer, range.EndLine);
        if (range.EndCharacter is uint endCharacter)
        {
            AppendAscii(writer, ",\"endCharacter\":");
            AppendUInt32(writer, endCharacter);
        }

        if (range.Kind is FoldingRangeKind kind)
        {
            AppendAscii(writer, ",\"kind\":");
            AppendString(writer, kind.Value);
        }

        if (range.CollapsedText is not null)
        {
            AppendAscii(writer, ",\"collapsedText\":");
            AppendString(writer, range.CollapsedText);
        }

        AppendByte(writer, (byte)'}');
    }

    private static void AppendOptionalTags(ArrayBufferWriter<byte> writer, uint[]? tags)
    {
        if (tags is null)
        {
            return;
        }

        AppendAscii(writer, ",\"tags\":[");
        for (int i = 0; i < tags.Length; i++)
        {
            if (i != 0)
            {
                AppendByte(writer, (byte)',');
            }

            AppendUInt32(writer, tags[i]);
        }

        AppendByte(writer, (byte)']');
    }

    private static void AppendOptionalTags(ArrayBufferWriter<byte> writer, SymbolTag[]? tags)
    {
        if (tags is null)
        {
            return;
        }

        AppendAscii(writer, ",\"tags\":[");
        for (int i = 0; i < tags.Length; i++)
        {
            if (i != 0)
            {
                AppendByte(writer, (byte)',');
            }

            AppendUInt32(writer, (uint)tags[i]);
        }

        AppendByte(writer, (byte)']');
    }

    private static void AppendRange(ArrayBufferWriter<byte> writer, Range range)
    {
        AppendAscii(writer, "{\"start\":{\"line\":");
        AppendUInt32(writer, range.Start.Line);
        AppendAscii(writer, ",\"character\":");
        AppendUInt32(writer, range.Start.Character);
        AppendAscii(writer, "},\"end\":{\"line\":");
        AppendUInt32(writer, range.End.Line);
        AppendAscii(writer, ",\"character\":");
        AppendUInt32(writer, range.End.Character);
        AppendAscii(writer, "}}");
    }

    private static void AppendString(ArrayBufferWriter<byte> writer, string value)
    {
        AppendBytes(writer, JsonRPCWire.EncodeString(value));
    }

    private static void AppendBool(ArrayBufferWriter<byte> writer, bool value)
    {
        AppendAscii(writer, value ? "true" : "false");
    }

    private static void AppendInt32(ArrayBufferWriter<byte> writer, int value)
    {
        AppendAscii(writer, value.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendUInt32(ArrayBufferWriter<byte> writer, uint value)
    {
        AppendAscii(writer, value.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendAscii(ArrayBufferWriter<byte> writer, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        AppendBytes(writer, bytes);
    }

    private static void AppendBytes(ArrayBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(writer.GetSpan(bytes.Length));
        writer.Advance(bytes.Length);
    }

    private static void AppendByte(ArrayBufferWriter<byte> writer, byte value)
    {
        writer.GetSpan(1)[0] = value;
        writer.Advance(1);
    }
}
