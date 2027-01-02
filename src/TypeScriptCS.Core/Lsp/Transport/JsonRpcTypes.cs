// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/jsonrpc/jsonrpc.go, tsc/internal/lsp/lsproto/jsonrpc.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JSON-RPC IDs, message envelopes, error
// values, LSP error codes, cancellation parameters, and raw JSON values to C#.

using System.Buffers;
using System.Globalization;
using System.Text;

namespace TypeScriptCS.Lsp.Transport;

/// <summary>Identifies one of the JSON-RPC 2.0 message forms.</summary>
internal enum MessageKind
{
    /// <summary>A method call without an ID.</summary>
    Notification = 0,

    /// <summary>A method call carrying an ID.</summary>
    Request = 1,

    /// <summary>A response carrying an ID and no method.</summary>
    Response = 2,
}

/// <summary>Standard JSON-RPC and LSP error codes.</summary>
internal enum ErrorCode
{
    RequestFailed = -32803,
    ServerCancelled = -32802,
    ContentModified = -32801,
    RequestCancelled = -32800,
    ParseError = -32700,
    InternalError = -32603,
    InvalidParams = -32602,
    MethodNotFound = -32601,
    InvalidRequest = -32600,
    ServerNotInitialized = -32002,
    UnknownErrorCode = -32001,
}

/// <summary>Provides the upstream Go string forms for LSP error codes.</summary>
internal static class ErrorCodeExtensions
{
    /// <summary>Returns the generated Go enum name, or ErrorCode(n) for an unknown value.</summary>
    internal static string AsGoString(this ErrorCode code) => code switch
    {
        ErrorCode.RequestFailed => "RequestFailed",
        ErrorCode.ServerCancelled => "ServerCancelled",
        ErrorCode.ContentModified => "ContentModified",
        ErrorCode.RequestCancelled => "RequestCancelled",
        ErrorCode.ParseError => "ParseError",
        ErrorCode.InternalError => "InternalError",
        ErrorCode.InvalidParams => "InvalidParams",
        ErrorCode.MethodNotFound => "MethodNotFound",
        ErrorCode.InvalidRequest => "InvalidRequest",
        ErrorCode.ServerNotInitialized => "ServerNotInitialized",
        ErrorCode.UnknownErrorCode => "UnknownErrorCode",
        _ => $"ErrorCode({((int)code).ToString(CultureInfo.InvariantCulture)})",
    };

    /// <summary>Returns the upstream Go string form for an arbitrary numeric error code.</summary>
    internal static string ToGoString(int code)
    {
        return code switch
        {
            -32803 => "RequestFailed",
            -32802 => "ServerCancelled",
            -32801 => "ContentModified",
            -32800 => "RequestCancelled",
            -32700 => "ParseError",
            -32603 => "InternalError",
            -32602 => "InvalidParams",
            -32601 => "MethodNotFound",
            -32600 => "InvalidRequest",
            -32002 => "ServerNotInitialized",
            -32001 => "UnknownErrorCode",
            _ => $"ErrorCode({code.ToString(CultureInfo.InvariantCulture)})",
        };
    }
}

/// <summary>Represents the JSON-RPC version field, which is always the literal "2.0".</summary>
internal readonly struct JSONRPCVersion
{
}

/// <summary>Represents either a signed 32-bit integer or a string protocol value.</summary>
internal readonly struct IntegerOrString : IEquatable<IntegerOrString>
{
    /// <summary>Gets or inits the signed 32-bit integer variant.</summary>
    internal int? Integer { get; init; }

    /// <summary>Gets or inits the string variant.</summary>
    internal string? String { get; init; }

    /// <summary>Creates an integer-or-string value from an integer.</summary>
    internal static IntegerOrString FromInt(int value) => new() { Integer = value };

    /// <summary>Creates an integer-or-string value from a string.</summary>
    internal static IntegerOrString FromString(string value) => new() { String = value };

    public bool Equals(IntegerOrString other) => Integer == other.Integer && string.Equals(String, other.String, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is IntegerOrString other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Integer, String);

    public static bool operator ==(IntegerOrString left, IntegerOrString right) => left.Equals(right);

    public static bool operator !=(IntegerOrString left, IntegerOrString right) => !left.Equals(right);
}

/// <summary>Represents a JSON-RPC request ID whose stored form is either a non-empty string or int32.</summary>
internal sealed class ID : IEquatable<ID>
{
    private readonly string _str;
    private readonly int _int;

    private ID(string str, int value)
    {
        _str = str;
        _int = value;
    }

    /// <summary>Creates an ID from an IntegerOrString union, matching upstream NewID.</summary>
    internal static ID New(IntegerOrString rawValue)
    {
        if (rawValue.String is not null)
        {
            return NewString(rawValue.String);
        }

        if (rawValue.Integer is int integer)
        {
            return NewInt(integer);
        }

        throw new InvalidOperationException("IntegerOrString has neither an integer nor a string value");
    }

    /// <summary>Creates a string ID.</summary>
    internal static ID NewString(string str) => new(str, 0);

    /// <summary>Creates an int32 ID.</summary>
    internal static ID NewInt(int value) => new(string.Empty, value);

    /// <summary>Returns the string form, using the integer form when the string is empty.</summary>
    public override string ToString() => String();

    /// <summary>Returns the string form, matching upstream ID.String.</summary>
    internal string String() => _str.Length != 0 ? _str : _int.ToString(CultureInfo.InvariantCulture);

    /// <summary>Returns true when this ID encodes an integer and produces its value.</summary>
    internal bool TryInt(out int value)
    {
        if (_str.Length != 0)
        {
            value = 0;
            return false;
        }

        value = _int;
        return true;
    }

    /// <summary>Returns the integer value, throwing when the ID is a non-empty string.</summary>
    internal int MustInt()
    {
        if (_str.Length != 0)
        {
            throw new InvalidOperationException("ID is not an integer");
        }

        return _int;
    }

    /// <summary>Gets whether the stored representation is an integer, matching upstream TryInt.</summary>
    internal bool IsInteger => _str.Length == 0;

    /// <summary>Gets the stored integer field, which is zero for non-empty string IDs.</summary>
    internal int IntegerValue => _int;

    /// <summary>Gets the stored string field, which is empty for integer IDs.</summary>
    internal string StringValue => _str;

    public bool Equals(ID? other) => other is not null && _str == other._str && _int == other._int;

    public override bool Equals(object? obj) => obj is ID other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_str, _int);
}

/// <summary>Represents a JSON-RPC error response payload.</summary>
internal sealed class ResponseError
{
    /// <summary>Gets or inits the signed 32-bit error code.</summary>
    internal int Code { get; init; }

    /// <summary>Gets or inits the error message.</summary>
    internal string Message { get; init; } = string.Empty;

    /// <summary>Gets or inits optional raw JSON error data.</summary>
    internal JsonValue? Data { get; init; }

    /// <summary>Creates an error from an LSP error code using the upstream enum string as its message.</summary>
    internal static ResponseError FromErrorCode(ErrorCode code, JsonValue? data = null)
    {
        return new ResponseError
        {
            Code = (int)code,
            Message = code.AsGoString(),
            Data = data,
        };
    }

    /// <summary>Returns the upstream formatted error string.</summary>
    public override string ToString()
    {
        string prefix = $"[{Code.ToString(CultureInfo.InvariantCulture)}]: {Message}";
        return Data is null ? prefix : prefix + "\n" + Encoding.UTF8.GetString(Data.CompactUTF8());
    }
}

/// <summary>Represents a raw JSON-RPC 2.0 message and its classification.</summary>
internal sealed class Message
{
    /// <summary>Gets or inits the JSON-RPC version field.</summary>
    internal JSONRPCVersion JSONRPC { get; init; }

    /// <summary>Gets or inits the request or response ID when present.</summary>
    internal ID? ID { get; init; }

    /// <summary>Gets or inits the method name, or the empty string for responses.</summary>
    internal string Method { get; init; } = string.Empty;

    /// <summary>Gets or inits raw params JSON when the field is present.</summary>
    internal JsonValue? Params { get; init; }

    /// <summary>Gets or inits raw result JSON when the field is present.</summary>
    internal JsonValue? Result { get; init; }

    /// <summary>Gets or inits whether Result is upstream's typed nil json.Value awaiting null output.</summary>
    internal bool ResultIsTypedNil { get; init; }

    /// <summary>Gets or inits the error payload when present.</summary>
    internal ResponseError? Error { get; init; }

    /// <summary>Returns the kind using the upstream JSON-RPC classification rules.</summary>
    internal MessageKind Kind
    {
        get
        {
            if (ID is not null && Method.Length == 0)
            {
                return MessageKind.Response;
            }

            return ID is null ? MessageKind.Notification : MessageKind.Request;
        }
    }

    /// <summary>Returns true for a message with both an ID and a non-empty method.</summary>
    internal bool IsRequest() => ID is not null && Method.Length != 0;

    /// <summary>Returns true for a message with a non-empty method and no ID.</summary>
    internal bool IsNotification() => ID is null && Method.Length != 0;

    /// <summary>Returns true for a message with an ID and no method.</summary>
    internal bool IsResponse() => ID is not null && Method.Length == 0;

    /// <summary>Returns the request/notification view of this envelope.</summary>
    internal RequestMessage AsRequest()
    {
        if (Kind == MessageKind.Response)
        {
            throw new InvalidOperationException("message is a response");
        }

        return new RequestMessage
        {
            JSONRPC = JSONRPC,
            ID = ID,
            Method = Method,
            Params = Params,
        };
    }

    /// <summary>Returns the response view of this envelope.</summary>
    internal ResponseMessage AsResponse()
    {
        if (Kind != MessageKind.Response)
        {
            throw new InvalidOperationException("message is not a response");
        }

        return new ResponseMessage
        {
            JSONRPC = JSONRPC,
            ID = ID,
            Result = Result,
            ResultIsTypedNil = ResultIsTypedNil,
            Error = Error,
        };
    }

    /// <summary>Wraps a request or notification in a transport message envelope.</summary>
    internal static Message From(RequestMessage message)
    {
        return new Message
        {
            JSONRPC = message.JSONRPC,
            ID = message.ID,
            Method = message.Method,
            Params = message.Params,
        };
    }

    /// <summary>Wraps a response in a transport message envelope.</summary>
    internal static Message From(ResponseMessage message)
    {
        return new Message
        {
            JSONRPC = message.JSONRPC,
            ID = message.ID,
            Result = message.Result,
            ResultIsTypedNil = message.ResultIsTypedNil,
            Error = message.Error,
        };
    }
}

/// <summary>Convenience representation for a request or notification.</summary>
internal sealed class RequestMessage
{
    /// <summary>Gets or inits the JSON-RPC version field.</summary>
    internal JSONRPCVersion JSONRPC { get; init; }

    /// <summary>Gets or inits the optional request ID; null creates a notification.</summary>
    internal ID? ID { get; init; }

    /// <summary>Gets or inits the method name.</summary>
    internal string Method { get; init; } = string.Empty;

    /// <summary>Gets or inits raw params JSON when present.</summary>
    internal JsonValue? Params { get; init; }

    /// <summary>Wraps this request or notification in a generic message.</summary>
    internal Message Message() => global::TypeScriptCS.Lsp.Transport.Message.From(this);
}

/// <summary>Convenience representation for a JSON-RPC response.</summary>
internal sealed class ResponseMessage
{
    /// <summary>Gets or inits the JSON-RPC version field.</summary>
    internal JSONRPCVersion JSONRPC { get; init; }

    /// <summary>Gets or inits the optional response ID.</summary>
    internal ID? ID { get; init; }

    /// <summary>Gets or inits raw result JSON when present.</summary>
    internal JsonValue? Result { get; init; }

    /// <summary>Gets or inits whether Result is upstream's typed nil json.Value awaiting null output.</summary>
    internal bool ResultIsTypedNil { get; init; }

    /// <summary>Gets or inits the error payload when present.</summary>
    internal ResponseError? Error { get; init; }

    /// <summary>Wraps this response in a generic message.</summary>
    internal Message Message() => global::TypeScriptCS.Lsp.Transport.Message.From(this);

    /// <summary>Creates an error response for an LSP error code.</summary>
    internal static ResponseMessage FromError(ID? id, ErrorCode code, JsonValue? data = null)
    {
        return new ResponseMessage
        {
            ID = id,
            Error = ResponseError.FromErrorCode(code, data),
        };
    }

    /// <summary>Maps a cancelled operation or other failure to an LSP error response.</summary>
    internal static ResponseMessage FromException(ID? id, Exception exception)
    {
        if (exception is OperationCanceledException)
        {
            return FromError(id, ErrorCode.RequestCancelled);
        }

        return new ResponseMessage
        {
            ID = id,
            Error = new ResponseError
            {
                Code = (int)ErrorCode.InternalError,
                Message = exception.Message,
            },
        };
    }
}

/// <summary>Represents an immutable raw UTF-8 JSON value without reflection.</summary>
internal sealed class JsonValue : IEquatable<JsonValue>
{
    private readonly byte[] _utf8;

    private JsonValue(byte[] utf8)
    {
        _utf8 = utf8;
    }

    /// <summary>Gets the JSON null value.</summary>
    internal static JsonValue Null { get; } = new(Encoding.ASCII.GetBytes("null"));

    /// <summary>Gets the JSON true value.</summary>
    internal static JsonValue True { get; } = new(Encoding.ASCII.GetBytes("true"));

    /// <summary>Gets the JSON false value.</summary>
    internal static JsonValue False { get; } = new(Encoding.ASCII.GetBytes("false"));

    /// <summary>Gets the raw UTF-8 bytes of this value.</summary>
    internal ReadOnlyMemory<byte> UTF8 => _utf8;

    /// <summary>Parses and validates a single raw JSON value, preserving its original token bytes.</summary>
    internal static JsonValue Parse(ReadOnlySpan<byte> utf8)
    {
        var options = new System.Text.Json.JsonReaderOptions
        {
            MaxDepth = 10000,
            CommentHandling = System.Text.Json.JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        };
        var reader = new System.Text.Json.Utf8JsonReader(utf8, options);
        if (!reader.Read())
        {
            throw new FormatException("expected a JSON value");
        }

        int start = checked((int)reader.TokenStartIndex);
        int depth = reader.TokenType switch
        {
            System.Text.Json.JsonTokenType.StartObject or System.Text.Json.JsonTokenType.StartArray => 1,
            _ => 0,
        };
        while (depth > 0)
        {
            if (!reader.Read())
            {
                throw new FormatException("incomplete JSON value");
            }

            if (reader.TokenType is System.Text.Json.JsonTokenType.StartObject or System.Text.Json.JsonTokenType.StartArray)
            {
                depth++;
            }
            else if (reader.TokenType is System.Text.Json.JsonTokenType.EndObject or System.Text.Json.JsonTokenType.EndArray)
            {
                depth--;
            }
        }

        int end = checked((int)reader.BytesConsumed);
        if (reader.Read())
        {
            throw new FormatException("unexpected trailing JSON value");
        }

        byte[] value = utf8[start..end].ToArray();
        using (System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
            value,
            new System.Text.Json.JsonDocumentOptions
            {
                MaxDepth = 10000,
                CommentHandling = System.Text.Json.JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            }))
        {
            EnsureNoDuplicateNames(document.RootElement);
        }

        return new JsonValue(value);
    }

    private static void EnsureNoDuplicateNames(System.Text.Json.JsonElement element)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (System.Text.Json.JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new FormatException($"duplicate JSON object member {property.Name}");
                }

                EnsureNoDuplicateNames(property.Value);
            }
        }
        else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (System.Text.Json.JsonElement item in element.EnumerateArray())
            {
                EnsureNoDuplicateNames(item);
            }
        }
    }

    /// <summary>Creates a JSON string using the minimal escaping of Go's json/v2 encoder.</summary>
    internal static JsonValue FromString(string value)
    {
        return new JsonValue(JsonRPCWire.EncodeString(value));
    }

    /// <summary>Creates a JSON int32 number.</summary>
    internal static JsonValue FromInt32(int value)
    {
        return new JsonValue(Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Creates a JSON boolean.</summary>
    internal static JsonValue FromBoolean(bool value) => value ? True : False;

    /// <summary>Returns the exact raw JSON text decoded as UTF-8.</summary>
    internal string ToJsonText() => Encoding.UTF8.GetString(_utf8);

    /// <summary>
    /// Removes whitespace and rewrites escaped strings in minimal form, matching Go's
    /// jsontext.Value formatting as a nested marshaler.
    /// </summary>
    internal byte[] CompactUTF8()
    {
        var compacted = new ArrayBufferWriter<byte>(_utf8.Length);
        int index = 0;
        while (index < _utf8.Length)
        {
            byte current = _utf8[index];
            if (current == (byte)'"')
            {
                int start = index++;
                while (index < _utf8.Length)
                {
                    if (_utf8[index] == (byte)'\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (_utf8[index] == (byte)'"')
                    {
                        index++;
                        break;
                    }

                    index++;
                }

                using System.Text.Json.JsonDocument stringDocument = System.Text.Json.JsonDocument.Parse(
                    _utf8.AsSpan(start, index - start).ToArray());
                string decoded = stringDocument.RootElement.GetString() ?? string.Empty;
                byte[] encoded = JsonRPCWire.EncodeString(decoded);
                encoded.CopyTo(compacted.GetSpan(encoded.Length));
                compacted.Advance(encoded.Length);
                continue;
            }

            if (current is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                compacted.GetSpan(1)[0] = current;
                compacted.Advance(1);
            }

            index++;
        }

        return compacted.WrittenSpan.ToArray();
    }

    public bool Equals(JsonValue? other) => other is not null && _utf8.AsSpan().SequenceEqual(other._utf8);

    public override bool Equals(object? obj) => obj is JsonValue other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_utf8);
        return hash.ToHashCode();
    }
}

/// <summary>Represents the params of an LSP $/cancelRequest notification.</summary>
internal sealed class CancelParams
{
    /// <summary>Gets or inits the request ID to cancel.</summary>
    internal IntegerOrString ID { get; init; }
}
