// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/jsonrpc/baseproto.go and tsc/internal/lsp/lsproto/baseproto.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the streaming Content-Length reader,
// writer, and framing error semantics from Go bufio/io to .NET Stream APIs.

using System.Buffers;
using System.Globalization;
using System.Text;

namespace TypeScriptCS.Lsp.Transport;

/// <summary>Identifies a failure while decoding or writing an LSP base-protocol frame.</summary>
internal enum FrameErrorKind
{
    ReadHeader,
    InvalidHeader,
    InvalidContentLength,
    NoContentLength,
    ReadContent,
}

/// <summary>Reports an LSP base-protocol framing failure with the upstream message.</summary>
internal sealed class JsonRpcTransportException : IOException
{
    internal JsonRpcTransportException(FrameErrorKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    /// <summary>Gets the category of framing failure.</summary>
    internal FrameErrorKind Kind { get; }
}

/// <summary>Reads JSON-RPC payloads framed by Content-Length headers from a stream.</summary>
internal sealed class Reader
{
    private const int BufferSize = 4096;
    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[BufferSize];
    private int _offset;
    private int _count;

    /// <summary>Initializes a framed reader over the provided stream.</summary>
    internal Reader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <summary>Reads the next raw payload, returning null at a clean end of stream.</summary>
    internal byte[]? Read()
    {
        long contentLength = 0;
        while (true)
        {
            byte[]? line;
            try
            {
                line = ReadHeaderLine();
            }
            catch (Exception exception) when (exception is not JsonRpcTransportException)
            {
                throw new JsonRpcTransportException(
                    FrameErrorKind.ReadHeader,
                    $"jsonrpc: read header: {exception.Message}",
                    exception);
            }

            if (line is null)
            {
                return null;
            }

            if (line.Length == 2 && line[0] == (byte)'\r' && line[1] == (byte)'\n')
            {
                break;
            }

            int colon = Array.IndexOf(line, (byte)':');
            if (colon < 0)
            {
                throw new JsonRpcTransportException(
                    FrameErrorKind.InvalidHeader,
                    $"jsonrpc: invalid header: {GoQuote(line)}");
            }

            if (colon == 14 && line.AsSpan(0, colon).SequenceEqual("Content-Length"u8))
            {
                ReadOnlySpan<byte> value = TrimSpace(line.AsSpan(colon + 1));
                if (!TryParseGoInt64(value, out contentLength, out string? parseError))
                {
                    throw new JsonRpcTransportException(
                        FrameErrorKind.InvalidContentLength,
                        $"jsonrpc: invalid content length: parse error: {parseError}");
                }

                if (contentLength < 0)
                {
                    throw new JsonRpcTransportException(
                        FrameErrorKind.InvalidContentLength,
                        $"jsonrpc: invalid content length: negative value {contentLength.ToString(CultureInfo.InvariantCulture)}");
                }
            }
        }

        if (contentLength <= 0)
        {
            throw new JsonRpcTransportException(FrameErrorKind.NoContentLength, "jsonrpc: no content length");
        }

        if (contentLength > int.MaxValue)
        {
            throw new JsonRpcTransportException(
                FrameErrorKind.ReadContent,
                "jsonrpc: read content: content length exceeds maximum array size");
        }

        byte[] data = new byte[(int)contentLength];
        int filled = 0;
        int buffered = _count - _offset;
        if (buffered > 0)
        {
            int copied = Math.Min(buffered, data.Length);
            _buffer.AsSpan(_offset, copied).CopyTo(data);
            _offset += copied;
            filled = copied;
        }

        while (filled < data.Length)
        {
            int read;
            try
            {
                read = _stream.Read(data, filled, data.Length - filled);
            }
            catch (Exception exception) when (exception is not JsonRpcTransportException)
            {
                throw new JsonRpcTransportException(
                    FrameErrorKind.ReadContent,
                    $"jsonrpc: read content: {exception.Message}",
                    exception);
            }

            if (read == 0)
            {
                string reason = filled == 0 ? "EOF" : "unexpected EOF";
                throw new JsonRpcTransportException(
                    FrameErrorKind.ReadContent,
                    $"jsonrpc: read content: {reason}");
            }

            filled += read;
        }

        return data;
    }

    /// <summary>Reads and parses the next JSON-RPC message, returning null at a clean end of stream.</summary>
    internal Message? ReadMessage()
    {
        byte[]? data = Read();
        return data is null ? null : JsonRPCWire.ParseMessage(data);
    }

    private byte[]? ReadHeaderLine()
    {
        using var line = new MemoryStream();
        while (true)
        {
            int value = ReadByte();
            if (value < 0)
            {
                return null;
            }

            line.WriteByte((byte)value);
            if (value == '\n')
            {
                return line.ToArray();
            }
        }
    }

    private int ReadByte()
    {
        if (_offset == _count)
        {
            _offset = 0;
            _count = _stream.Read(_buffer, 0, _buffer.Length);
            if (_count == 0)
            {
                return -1;
            }
        }

        return _buffer[_offset++];
    }

    private static ReadOnlySpan<byte> TrimSpace(ReadOnlySpan<byte> value)
    {
        int start = 0;
        int end = value.Length;
        while (start < end)
        {
            byte current = value[start];
            if (current < 0x80)
            {
                if (!IsAsciiSpace(current))
                {
                    break;
                }

                start++;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(value[start..end], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || !IsUnicodeSpace(rune))
            {
                break;
            }

            start += consumed;
        }

        while (end > start)
        {
            byte current = value[end - 1];
            if (current < 0x80)
            {
                if (!IsAsciiSpace(current))
                {
                    break;
                }

                end--;
                continue;
            }

            OperationStatus status = Rune.DecodeLastFromUtf8(value[start..end], out Rune rune, out int consumed);
            if (status != OperationStatus.Done || !IsUnicodeSpace(rune))
            {
                break;
            }

            end -= consumed;
        }

        return value[start..end];
    }

    private static bool IsAsciiSpace(byte value) => value is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r';

    private static bool IsUnicodeSpace(Rune rune)
    {
        return rune.Value is
            ' ' or '\t' or '\n' or '\v' or '\f' or '\r' or 0x85 or 0xa0 or
            0x1680 or (>= 0x2000 and <= 0x200a) or 0x2028 or 0x2029 or 0x202f or 0x205f or 0x3000;
    }

    private static bool TryParseGoInt64(ReadOnlySpan<byte> text, out long value, out string? error)
    {
        value = 0;
        error = null;
        int index = 0;
        bool negative = false;
        if (text.Length > 0 && (text[0] == (byte)'+' || text[0] == (byte)'-'))
        {
            negative = text[0] == (byte)'-';
            index = 1;
        }

        if (index == text.Length)
        {
            error = $"strconv.ParseInt: parsing {GoQuote(text)}: invalid syntax";
            return false;
        }

        ulong magnitude = 0;
        ulong limit = negative ? 9223372036854775808UL : 9223372036854775807UL;
        for (; index < text.Length; index++)
        {
            byte current = text[index];
            if (current < (byte)'0' || current > (byte)'9')
            {
                error = $"strconv.ParseInt: parsing {GoQuote(text)}: invalid syntax";
                return false;
            }

            ulong digit = (ulong)(current - (byte)'0');
            if (magnitude > (limit - digit) / 10UL)
            {
                error = $"strconv.ParseInt: parsing {GoQuote(text)}: value out of range";
                return false;
            }

            magnitude = magnitude * 10UL + digit;
        }

        value = negative
            ? magnitude == 9223372036854775808UL ? long.MinValue : -(long)magnitude
            : (long)magnitude;
        return true;
    }

    private static string GoQuote(ReadOnlySpan<byte> value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        int index = 0;
        while (index < value.Length)
        {
            byte current = value[index];
            if (current < 0x80)
            {
                AppendQuotedAscii(builder, current);
                index++;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(value[index..], out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                AppendHexEscape(builder, 'x', current, 2);
                index++;
                continue;
            }

            if (IsGoPrintable(rune))
            {
                builder.Append(rune.ToString());
            }
            else if (rune.Value <= 0xffff)
            {
                AppendHexEscape(builder, 'u', (uint)rune.Value, 4);
            }
            else
            {
                AppendHexEscape(builder, 'U', (uint)rune.Value, 8);
            }

            index += consumed;
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static void AppendQuotedAscii(StringBuilder builder, byte current)
    {
        switch (current)
        {
            case (byte)'"':
                builder.Append("\\\"");
                break;
            case (byte)'\\':
                builder.Append("\\\\");
                break;
            case (byte)'\a':
                builder.Append("\\a");
                break;
            case (byte)'\b':
                builder.Append("\\b");
                break;
            case (byte)'\f':
                builder.Append("\\f");
                break;
            case (byte)'\n':
                builder.Append("\\n");
                break;
            case (byte)'\r':
                builder.Append("\\r");
                break;
            case (byte)'\t':
                builder.Append("\\t");
                break;
            case (byte)'\v':
                builder.Append("\\v");
                break;
            default:
                if (current >= 0x20 && current < 0x7f)
                {
                    builder.Append((char)current);
                }
                else
                {
                    AppendHexEscape(builder, 'x', current, 2);
                }

                break;
        }
    }

    private static bool IsGoPrintable(Rune rune)
    {
        if (rune.Value == ' ')
        {
            return true;
        }

        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        return category is
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
            UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or
            UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber or
            UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber or UnicodeCategory.ConnectorPunctuation or
            UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or
            UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation or
            UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol or
            UnicodeCategory.OtherSymbol;
    }

    private static void AppendHexEscape(StringBuilder builder, char prefix, uint value, int width)
    {
        const string Hex = "0123456789abcdef";
        builder.Append('\\');
        builder.Append(prefix);
        for (int shift = (width - 1) * 4; shift >= 0; shift -= 4)
        {
            builder.Append(Hex[(int)((value >> shift) & 0xf)]);
        }
    }
}

/// <summary>Writes JSON-RPC payloads framed by Content-Length headers to a stream.</summary>
internal sealed class Writer
{
    private readonly Stream _stream;

    /// <summary>Initializes a framed writer over the provided stream.</summary>
    internal Writer(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <summary>Writes a raw payload with a Content-Length header and flushes the stream.</summary>
    internal void Write(ReadOnlySpan<byte> data)
    {
        byte[] header = Encoding.ASCII.GetBytes(
            $"Content-Length: {data.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
        _stream.Write(header);
        _stream.Write(data);
        _stream.Flush();
    }

    /// <summary>Writes a raw payload with a Content-Length header and flushes the stream.</summary>
    internal void Write(byte[] data) => Write(data.AsSpan());

    /// <summary>Serializes and writes a transport message.</summary>
    internal void Write(Message message) => Write(JsonRPCWire.Serialize(message));

    /// <summary>Serializes and writes a request or notification.</summary>
    internal void Write(RequestMessage message) => Write(JsonRPCWire.Serialize(message));

    /// <summary>Serializes and writes a response.</summary>
    internal void Write(ResponseMessage message) => Write(JsonRPCWire.Serialize(message));
}
