// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/jsonrpc/jsonrpc.go, tsc/internal/lsp/lsproto/jsonrpc.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go (CancelParams and IntegerOrString).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JSON-RPC envelope parsing and output,
// including request/notification/response classification and cancellation params,
// into allocation-controlled System.Text.Json APIs without reflection.

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TypeScriptCS.Lsp.Transport;

/// <summary>Represents a JSON-RPC protocol error with the matching LSP error code.</summary>
internal sealed class JsonRpcProtocolException : Exception
{
    internal JsonRpcProtocolException(ErrorCode code, string message, Exception? innerException = null)
        : base($"{code.AsGoString()}: {message}", innerException)
    {
        Code = code;
    }

    /// <summary>Gets the protocol error code associated with this failure.</summary>
    internal ErrorCode Code { get; }
}

/// <summary>Parses, validates, and serializes raw JSON-RPC 2.0 messages.</summary>
internal static class JsonRPCWire
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        MaxDepth = 10000,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };

    /// <summary>Parses one inbound message using the upstream lsproto.Message rules.</summary>
    internal static Message ParseMessage(ReadOnlySpan<byte> data)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(data.ToArray(), DocumentOptions);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Null)
            {
                // Go's raw struct unmarshal accepts JSON null as a zero-valued message.
                return new Message();
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "expected JSON object");
            }

            EnsureUniquePropertiesRecursive(root);

            if (root.TryGetProperty("jsonrpc", out JsonElement versionElement))
            {
                ValidateVersion(versionElement);
            }

            ID? id = null;
            if (root.TryGetProperty("id", out JsonElement idElement))
            {
                id = ParseNullableID(idElement);
            }

            string method = string.Empty;
            if (root.TryGetProperty("method", out JsonElement methodElement))
            {
                method = ParseNullableString(methodElement, "method");
            }

            JsonValue? parameters = null;
            if (root.TryGetProperty("params", out JsonElement paramsElement))
            {
                parameters = RawValue(paramsElement);
            }

            JsonValue? result = null;
            bool hasResult = false;
            bool resultIsTypedNil = false;
            if (root.TryGetProperty("result", out JsonElement resultElement))
            {
                result = RawValue(resultElement);
                hasResult = true;
            }

            ResponseError? error = null;
            if (root.TryGetProperty("error", out JsonElement errorElement))
            {
                error = ParseNullableError(errorElement);
            }

            bool isResponse = id is not null && method.Length == 0;
            if (isResponse && !hasResult)
            {
                resultIsTypedNil = true;
            }

            return new Message
            {
                ID = id,
                Method = method,
                Params = parameters,
                Result = result,
                ResultIsTypedNil = resultIsTypedNil,
                Error = error,
            };
        }
        catch (JsonRpcProtocolException)
        {
            throw;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, exception.Message, exception);
        }
    }

    /// <summary>Parses IntegerOrString from a standalone JSON token.</summary>
    internal static IntegerOrString ParseIntegerOrString(ReadOnlySpan<byte> data)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(data.ToArray(), DocumentOptions);
            return ParseIntegerOrString(document.RootElement);
        }
        catch (JsonRpcProtocolException)
        {
            throw;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new JsonRpcProtocolException(ErrorCode.InvalidParams, exception.Message, exception);
        }
    }

    /// <summary>Parses a standalone JSON ID token directly, matching ID.UnmarshalJSON.</summary>
    internal static ID ParseID(ReadOnlySpan<byte> data)
    {
        using JsonDocument document = JsonDocument.Parse(data.ToArray(), DocumentOptions);
        JsonElement root = document.RootElement;
        return root.ValueKind switch
        {
            JsonValueKind.String => ID.NewString(root.GetString() ?? string.Empty),
            JsonValueKind.Number when root.TryGetInt32(out int value) => ID.NewInt(value),
            JsonValueKind.Null => ID.NewInt(0),
            _ => throw new FormatException("ID must be a string or int32"),
        };
    }

    /// <summary>Parses $/cancelRequest params and requires an object containing an id.</summary>
    internal static CancelParams ParseCancelParams(JsonValue? parameters)
    {
        if (parameters is null)
        {
            throw new JsonRpcProtocolException(ErrorCode.InvalidParams, "params must be an object or array");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(parameters.UTF8, DocumentOptions);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonRpcProtocolException(ErrorCode.InvalidParams, "expected object start");
            }

            EnsureUniqueProperties(root);
            if (!root.TryGetProperty("id", out JsonElement idElement))
            {
                throw new JsonRpcProtocolException(ErrorCode.InvalidParams, "missing required properties: id");
            }

            return new CancelParams { ID = ParseIntegerOrString(idElement) };
        }
        catch (JsonRpcProtocolException)
        {
            throw;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new JsonRpcProtocolException(ErrorCode.InvalidParams, exception.Message, exception);
        }
    }

    /// <summary>Serializes a generic transport envelope.</summary>
    internal static byte[] Serialize(Message message)
    {
        var writer = new ArrayBufferWriter<byte>();
        if (message.Kind == MessageKind.Response)
        {
            WriteResponse(writer, message.ID, message.Result, message.ResultIsTypedNil, message.Error);
        }
        else
        {
            WriteRequest(writer, message.ID, message.Method, message.Params);
        }

        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Serializes a request or notification.</summary>
    internal static byte[] Serialize(RequestMessage message)
    {
        var writer = new ArrayBufferWriter<byte>();
        WriteRequest(writer, message.ID, message.Method, message.Params);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Serializes a response.</summary>
    internal static byte[] Serialize(ResponseMessage message)
    {
        var writer = new ArrayBufferWriter<byte>();
        WriteResponse(writer, message.ID, message.Result, message.ResultIsTypedNil, message.Error);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Serializes a JSON-RPC ID exactly as upstream ID.MarshalJSON.</summary>
    internal static byte[] SerializeID(ID id)
    {
        return id.IsInteger
            ? Encoding.ASCII.GetBytes(id.IntegerValue.ToString(CultureInfo.InvariantCulture))
            : EncodeString(id.StringValue);
    }

    /// <summary>Serializes $/cancelRequest params in the upstream field order.</summary>
    internal static byte[] Serialize(CancelParams parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var writer = new ArrayBufferWriter<byte>();
        AppendAscii(writer, "{\"id\":");
        if (parameters.ID.String is not null)
        {
            Append(writer, EncodeString(parameters.ID.String));
        }
        else if (parameters.ID.Integer is int integer)
        {
            AppendAscii(writer, integer.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            throw new InvalidOperationException("IntegerOrString has neither an integer nor a string value");
        }

        AppendByte(writer, (byte)'}');
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Creates the upstream $/cancelRequest notification for an ID.</summary>
    internal static RequestMessage NewCancelRequestNotification(IntegerOrString id)
    {
        byte[] parameters = Serialize(new CancelParams { ID = id });
        return new RequestMessage
        {
            Method = RequestCancellationRegistry.CancelRequestMethod,
            Params = JsonValue.Parse(parameters),
        };
    }

    /// <summary>Serializes a ResponseError payload.</summary>
    internal static byte[] SerializeError(ResponseError error)
    {
        var writer = new ArrayBufferWriter<byte>();
        WriteError(writer, error);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Encodes a string with the minimal escaping used by Go's json/v2 default.</summary>
    internal static byte[] EncodeString(string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        var writer = new ArrayBufferWriter<byte>(utf8.Length + 2);
        AppendByte(writer, (byte)'"');
        foreach (byte current in utf8)
        {
            switch (current)
            {
                case (byte)'"':
                    AppendAscii(writer, "\\\"");
                    break;
                case (byte)'\\':
                    AppendAscii(writer, "\\\\");
                    break;
                case (byte)'\b':
                    AppendAscii(writer, "\\b");
                    break;
                case (byte)'\f':
                    AppendAscii(writer, "\\f");
                    break;
                case (byte)'\n':
                    AppendAscii(writer, "\\n");
                    break;
                case (byte)'\r':
                    AppendAscii(writer, "\\r");
                    break;
                case (byte)'\t':
                    AppendAscii(writer, "\\t");
                    break;
                default:
                    if (current < 0x20)
                    {
                        AppendAscii(writer, "\\u00");
                        AppendHex(writer, current);
                    }
                    else
                    {
                        AppendByte(writer, current);
                    }

                    break;
            }
        }

        AppendByte(writer, (byte)'"');
        return writer.WrittenSpan.ToArray();
    }

    private static void WriteRequest(ArrayBufferWriter<byte> writer, ID? id, string method, JsonValue? parameters)
    {
        AppendAscii(writer, "{\"jsonrpc\":\"2.0\"");
        if (id is not null)
        {
            AppendAscii(writer, ",\"id\":");
            Append(writer, SerializeID(id));
        }

        AppendAscii(writer, ",\"method\":");
        Append(writer, EncodeString(method));
        if (parameters is not null)
        {
            AppendAscii(writer, ",\"params\":");
            Append(writer, parameters.CompactUTF8());
        }

        AppendByte(writer, (byte)'}');
    }

    private static void WriteResponse(
        ArrayBufferWriter<byte> writer,
        ID? id,
        JsonValue? result,
        bool resultIsTypedNil,
        ResponseError? error)
    {
        AppendAscii(writer, "{\"jsonrpc\":\"2.0\"");
        if (id is not null)
        {
            AppendAscii(writer, ",\"id\":");
            Append(writer, SerializeID(id));
        }

        if (result is not null)
        {
            AppendAscii(writer, ",\"result\":");
            Append(writer, result.CompactUTF8());
        }
        else if (resultIsTypedNil)
        {
            AppendAscii(writer, ",\"result\":null");
        }

        if (error is not null)
        {
            AppendAscii(writer, ",\"error\":");
            WriteError(writer, error);
        }

        AppendByte(writer, (byte)'}');
    }

    private static void WriteError(ArrayBufferWriter<byte> writer, ResponseError error)
    {
        AppendAscii(writer, "{\"code\":");
        AppendAscii(writer, error.Code.ToString(CultureInfo.InvariantCulture));
        AppendAscii(writer, ",\"message\":");
        Append(writer, EncodeString(error.Message));
        if (error.Data is not null)
        {
            AppendAscii(writer, ",\"data\":");
            Append(writer, error.Data.CompactUTF8());
        }

        AppendByte(writer, (byte)'}');
    }

    private static void EnsureUniqueProperties(JsonElement element)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw new JsonRpcProtocolException(
                    ErrorCode.InvalidRequest,
                    $"duplicate JSON object member {property.Name}");
            }
        }
    }

    private static void EnsureUniquePropertiesRecursive(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            EnsureUniqueProperties(element);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                EnsureUniquePropertiesRecursive(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                EnsureUniquePropertiesRecursive(item);
            }
        }
    }

    private static void ValidateVersion(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String ||
            !string.Equals(element.GetRawText(), "\"2.0\"", StringComparison.Ordinal))
        {
            throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "invalid JSON-RPC version");
        }
    }

    private static ID? ParseNullableID(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.String:
                return ID.NewString(element.GetString() ?? string.Empty);
            case JsonValueKind.Number:
                if (!element.TryGetInt32(out int value))
                {
                    throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "ID integer is out of range or not an integer");
                }

                return ID.NewInt(value);
            default:
                throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "ID must be a string, integer, or null");
        }
    }

    private static string ParseNullableString(JsonElement element, string fieldName)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null => string.Empty,
            JsonValueKind.String => element.GetString() ?? string.Empty,
            _ => throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, $"{fieldName} must be a string or null"),
        };
    }

    private static ResponseError? ParseNullableError(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.Object:
                EnsureUniqueProperties(element);
                int code = 0;
                string message = string.Empty;
                JsonValue? data = null;
                if (element.TryGetProperty("code", out JsonElement codeElement) && codeElement.ValueKind != JsonValueKind.Null)
                {
                    if (codeElement.ValueKind != JsonValueKind.Number || !codeElement.TryGetInt32(out code))
                    {
                        throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "error code must be an int32");
                    }
                }

                if (element.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind != JsonValueKind.Null)
                {
                    if (messageElement.ValueKind != JsonValueKind.String)
                    {
                        throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "error message must be a string");
                    }

                    message = messageElement.GetString() ?? string.Empty;
                }

                if (element.TryGetProperty("data", out JsonElement dataElement))
                {
                    data = DecodeAny(dataElement);
                }

                return new ResponseError { Code = code, Message = message, Data = data };
            default:
                throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "error must be an object or null");
        }
    }

    private static IntegerOrString ParseIntegerOrString(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Number when element.TryGetInt32(out int value) => IntegerOrString.FromInt(value),
            JsonValueKind.String => IntegerOrString.FromString(element.GetString() ?? string.Empty),
            _ => throw new JsonRpcProtocolException(ErrorCode.InvalidParams, "invalid IntegerOrString"),
        };
    }

    private static JsonValue RawValue(JsonElement element)
    {
        return JsonValue.Parse(Encoding.UTF8.GetBytes(element.GetRawText()));
    }

    private static JsonValue? DecodeAny(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.True:
                return JsonValue.True;
            case JsonValueKind.False:
                return JsonValue.False;
            case JsonValueKind.String:
                return JsonValue.FromString(element.GetString() ?? string.Empty);
            case JsonValueKind.Number:
                string raw = element.GetRawText();
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                    !double.IsFinite(number))
                {
                    throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "error data number is out of range");
                }

                string formatted = number == 0
                    ? double.IsNegative(number) ? "-0" : "0"
                    : new TypeScriptCS.JsNum.Number(number).ToString();
                return JsonValue.Parse(Encoding.ASCII.GetBytes(formatted));
            case JsonValueKind.Array:
            {
                var builder = new ArrayBufferWriter<byte>();
                AppendByte(builder, (byte)'[');
                bool first = true;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (!first)
                    {
                        AppendByte(builder, (byte)',');
                    }

                    first = false;
                    JsonValue? value = DecodeAny(item);
                    if (value is null)
                    {
                        AppendAscii(builder, "null");
                    }
                    else
                    {
                        Append(builder, value.CompactUTF8());
                    }
                }

                AppendByte(builder, (byte)']');
                return JsonValue.Parse(builder.WrittenSpan);
            }
            case JsonValueKind.Object:
            {
                var builder = new ArrayBufferWriter<byte>();
                AppendByte(builder, (byte)'{');
                bool first = true;
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (!first)
                    {
                        AppendByte(builder, (byte)',');
                    }

                    first = false;
                    Append(builder, EncodeString(property.Name));
                    AppendByte(builder, (byte)':');
                    JsonValue? value = DecodeAny(property.Value);
                    if (value is null)
                    {
                        AppendAscii(builder, "null");
                    }
                    else
                    {
                        Append(builder, value.CompactUTF8());
                    }
                }

                AppendByte(builder, (byte)'}');
                return JsonValue.Parse(builder.WrittenSpan);
            }
            default:
                throw new JsonRpcProtocolException(ErrorCode.InvalidRequest, "unsupported error data JSON kind");
        }
    }

    private static void Append(ArrayBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(writer.GetSpan(bytes.Length));
        writer.Advance(bytes.Length);
    }

    private static void AppendAscii(ArrayBufferWriter<byte> writer, string value)
    {
        Append(writer, Encoding.ASCII.GetBytes(value));
    }

    private static void AppendByte(ArrayBufferWriter<byte> writer, byte value)
    {
        writer.GetSpan(1)[0] = value;
        writer.Advance(1);
    }

    private static void AppendHex(ArrayBufferWriter<byte> writer, byte value)
    {
        const string Hex = "0123456789abcdef";
        AppendByte(writer, (byte)Hex[(value >> 4) & 0xf]);
        AppendByte(writer, (byte)Hex[value & 0xf]);
    }
}
