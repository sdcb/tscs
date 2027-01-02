// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp.go (UnmarshalParams and strict object decoding),
// tsc/internal/lsp/lsproto/lsp_generated.go, and tsc/internal/lsp/server.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: AOT-safe manual decoding of typed LSP params from
// transport JsonValue payloads without reflection or global JSON metadata.

using System.Text.Json;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.Session;
using TypeScriptCS.Lsp.Transport;
using Range = TypeScriptCS.Lsp.Protocol.Range;

namespace TypeScriptCS.Lsp.Server;

/// <summary>Decodes typed LSP request and notification params from raw JSON values.</summary>
internal static class ServerParams
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        MaxDepth = 10000,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>Decodes initialize params and the client capability slice consumed by this server.</summary>
    internal static InitializeParams ParseInitialize(JsonValue? rawParams)
    {
        using JsonDocument document = ParseObject(rawParams);
        JsonElement root = document.RootElement;
        JsonElement capabilitiesElement = RequireObject(root, "capabilities");

        var encodings = new List<PositionEncodingKind>();
        if (OptionalObject(capabilitiesElement, "general") is { } general)
        {
            if (general.TryGetProperty("positionEncodings", out JsonElement positionEncodings))
            {
                JsonElement.ArrayEnumerator enumerator = RequireArrayValue(positionEncodings, "positionEncodings").EnumerateArray();
                while (enumerator.MoveNext())
                {
                    JsonElement item = enumerator.Current;
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        throw InvalidParams("invalid position encoding value");
                    }

                    encodings.Add(new PositionEncodingKind(item.GetString() ?? string.Empty));
                }
            }
        }

        bool hierarchical = false;
        bool lineFoldingOnly = false;
        bool collapsedText = false;
        if (OptionalObject(capabilitiesElement, "textDocument") is { } textDocument)
        {
            if (OptionalObject(textDocument, "documentSymbol") is { } documentSymbol)
            {
                hierarchical = OptionalBoolean(documentSymbol, "hierarchicalDocumentSymbolSupport");
            }

            if (OptionalObject(textDocument, "foldingRange") is { } foldingRange)
            {
                lineFoldingOnly = OptionalBoolean(foldingRange, "lineFoldingOnly");
                if (OptionalObject(foldingRange, "foldingRange") is { } foldingOptions)
                {
                    collapsedText = OptionalBoolean(foldingOptions, "collapsedText");
                }
            }
        }

        return new InitializeParams
        {
            Capabilities = new ClientCapabilities
            {
                General = new GeneralClientCapabilities
                {
                    PositionEncodings = encodings.ToArray(),
                },
                TextDocument = new TextDocumentClientCapabilities
                {
                    DocumentSymbol = new DocumentSymbolClientCapabilities
                    {
                        HierarchicalDocumentSymbolSupport = hierarchical,
                    },
                    FoldingRange = new FoldingRangeClientCapabilities
                    {
                        LineFoldingOnly = lineFoldingOnly,
                        FoldingRange = new ClientFoldingRangeOptions
                        {
                            CollapsedText = collapsedText,
                        },
                    },
                },
            },
        };
    }

    /// <summary>Decodes the empty initialized notification object.</summary>
    internal static void ParseInitialized(JsonValue? rawParams)
    {
        using JsonDocument _ = ParseObject(rawParams);
    }

    /// <summary>Decodes didOpen params.</summary>
    internal static DidOpenTextDocumentParams ParseDidOpen(JsonValue? rawParams)
    {
        using JsonDocument document = ParseObject(rawParams);
        JsonElement textDocument = RequireObject(document.RootElement, "textDocument");
        return new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem
            {
                Uri = ParseUri(textDocument, "uri"),
                LanguageId = RequireString(textDocument, "languageId"),
                Version = RequireInt32(textDocument, "version"),
                Text = RequireString(textDocument, "text"),
            },
        };
    }

    /// <summary>Decodes didChange params, including ordered partial and whole-document changes.</summary>
    internal static DidChangeTextDocumentParams ParseDidChange(JsonValue? rawParams)
    {
        using JsonDocument document = ParseObject(rawParams);
        JsonElement root = document.RootElement;
        JsonElement textDocument = RequireObject(root, "textDocument");
        var identifier = new VersionedTextDocumentIdentifier
        {
            Uri = ParseUri(textDocument, "uri"),
            Version = RequireInt32(textDocument, "version"),
        };

        JsonElement changesElement = RequireArray(root, "contentChanges");
        var changes = new List<TextDocumentContentChangePartialOrWholeDocument>();
        foreach (JsonElement change in changesElement.EnumerateArray())
        {
            if (change.ValueKind != JsonValueKind.Object)
            {
                throw InvalidParams("expected object start, but encountered " + KindName(change.ValueKind));
            }

            if (change.TryGetProperty("range", out _))
            {
                JsonElement rangeElement = RequireObject(change, "range");
                Range range = ParseRange(rangeElement);
                uint? rangeLength = null;
                if (change.TryGetProperty("rangeLength", out JsonElement rangeLengthElement))
                {
                    rangeLength = ReadUInt32(rangeLengthElement, "rangeLength");
                }

                changes.Add(new TextDocumentContentChangePartialOrWholeDocument
                {
                    Partial = new TextDocumentContentChangePartial
                    {
                        Range = range,
                        RangeLength = rangeLength,
                        Text = RequireString(change, "text"),
                    },
                });
            }
            else
            {
                changes.Add(new TextDocumentContentChangePartialOrWholeDocument
                {
                    WholeDocument = new TextDocumentContentChangeWholeDocument
                    {
                        Text = RequireString(change, "text"),
                    },
                });
            }
        }

        return new DidChangeTextDocumentParams
        {
            TextDocument = identifier,
            ContentChanges = changes.ToArray(),
        };
    }

    /// <summary>Decodes didSave params.</summary>
    internal static DidSaveTextDocumentParams ParseDidSave(JsonValue? rawParams)
    {
        return new DidSaveTextDocumentParams
        {
            TextDocument = ParseTextDocumentIdentifier(rawParams),
        };
    }

    /// <summary>Decodes didClose params.</summary>
    internal static DidCloseTextDocumentParams ParseDidClose(JsonValue? rawParams)
    {
        return new DidCloseTextDocumentParams
        {
            TextDocument = ParseTextDocumentIdentifier(rawParams),
        };
    }

    /// <summary>Decodes pull-diagnostics params.</summary>
    internal static DocumentDiagnosticParams ParseDocumentDiagnostic(JsonValue? rawParams)
    {
        return new DocumentDiagnosticParams
        {
            TextDocument = ParseTextDocumentIdentifier(rawParams),
        };
    }

    /// <summary>Decodes document-symbol params.</summary>
    internal static DocumentSymbolParams ParseDocumentSymbol(JsonValue? rawParams)
    {
        return new DocumentSymbolParams
        {
            TextDocument = ParseTextDocumentIdentifier(rawParams),
        };
    }

    /// <summary>Decodes folding-range params.</summary>
    internal static FoldingRangeParams ParseFoldingRange(JsonValue? rawParams)
    {
        return new FoldingRangeParams
        {
            TextDocument = ParseTextDocumentIdentifier(rawParams),
        };
    }

    /// <summary>Decodes selection-range params and their ordered protocol positions.</summary>
    internal static SelectionRangeParams ParseSelectionRange(JsonValue? rawParams)
    {
        using JsonDocument document = ParseObject(rawParams);
        JsonElement root = document.RootElement;
        JsonElement textDocument = RequireObject(root, "textDocument");
        JsonElement positionsElement = RequireArray(root, "positions");
        var positions = new List<Position>();
        foreach (JsonElement item in positionsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw InvalidParams("expected object start, but encountered " + KindName(item.ValueKind));
            }

            positions.Add(ParsePosition(item));
        }

        return new SelectionRangeParams
        {
            TextDocument = new TextDocumentIdentifier(ParseUri(textDocument, "uri")),
            Positions = positions.ToArray(),
        };
    }

    /// <summary>Rejects params for upstream NoParams methods.</summary>
    internal static void EnsureNoParams(JsonValue? rawParams)
    {
        if (rawParams is not null)
        {
            throw InvalidParams("expected no params, got " + rawParams.ToJsonText());
        }
    }

    private static TextDocumentIdentifier ParseTextDocumentIdentifier(JsonValue? rawParams)
    {
        using JsonDocument document = ParseObject(rawParams);
        JsonElement textDocument = RequireObject(document.RootElement, "textDocument");
        return new TextDocumentIdentifier(ParseUri(textDocument, "uri"));
    }

    private static Range ParseRange(JsonElement range)
    {
        JsonElement start = RequireObject(range, "start");
        JsonElement end = RequireObject(range, "end");
        return new Range(ParsePosition(start), ParsePosition(end));
    }

    private static Position ParsePosition(JsonElement position)
    {
        uint line = RequireUInt32(position, "line");
        uint character = RequireUInt32(position, "character");
        return new Position(line, character);
    }

    private static DocumentUri ParseUri(JsonElement parent, string name)
    {
        string value = RequireString(parent, name);
        try
        {
            return new DocumentUri(ProtocolUri.Normalize(value));
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            throw InvalidParams("invalid DocumentUri for field \"" + name + "\": " + exception.Message);
        }
    }

    private static JsonDocument ParseObject(JsonValue? rawParams)
    {
        if (rawParams is null)
        {
            throw InvalidParams("params must be an object or array");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawParams.UTF8, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw InvalidParams(exception.Message);
        }

        JsonElement root = document.RootElement;
        JsonValueKind rootKind = root.ValueKind;
        if (rootKind == JsonValueKind.Object)
        {
            return document;
        }

        document.Dispose();
        if (rootKind == JsonValueKind.Array)
        {
            throw InvalidParams("expected object start, but encountered array");
        }

        throw InvalidParams("params must be an object or array");
    }

    private static JsonElement RequireProperty(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value))
        {
            throw InvalidParams("missing required properties: " + name);
        }

        return value;
    }

    private static JsonElement RequireObject(JsonElement parent, string name)
    {
        JsonElement value = RequireProperty(parent, name);
        if (value.ValueKind == JsonValueKind.Object)
        {
            return value;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("expected object start, but encountered " + KindName(value.ValueKind));
    }

    private static JsonElement? OptionalObject(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            return value;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("expected object start, but encountered " + KindName(value.ValueKind));
    }

    private static JsonElement RequireArray(JsonElement parent, string name)
    {
        return RequireArrayValue(RequireProperty(parent, name), name);
    }

    private static JsonElement RequireArrayValue(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            return value;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("invalid array field \"" + name + "\"");
    }

    private static string RequireString(JsonElement parent, string name)
    {
        JsonElement value = RequireProperty(parent, name);
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("invalid string field \"" + name + "\"");
    }

    private static int RequireInt32(JsonElement parent, string name)
    {
        JsonElement value = RequireProperty(parent, name);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result))
        {
            return result;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("invalid int32 field \"" + name + "\"");
    }

    private static uint RequireUInt32(JsonElement parent, string name)
    {
        return ReadUInt32(RequireProperty(parent, name), name);
    }

    private static uint ReadUInt32(JsonElement value, string name)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out uint result))
        {
            return result;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("invalid uint32 field \"" + name + "\"");
    }

    private static bool OptionalBoolean(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            throw InvalidParams("null value is not allowed for field \"" + name + "\"");
        }

        throw InvalidParams("invalid boolean field \"" + name + "\"");
    }

    private static string KindName(JsonValueKind kind)
    {
        return kind switch
        {
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.String => "string",
            JsonValueKind.Number => "number",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "null",
            _ => "undefined",
        };
    }

    private static JsonRpcProtocolException InvalidParams(string message)
    {
        return new JsonRpcProtocolException(ErrorCode.InvalidParams, message);
    }
}
