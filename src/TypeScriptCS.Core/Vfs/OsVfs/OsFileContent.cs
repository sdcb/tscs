// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/internal/internal.go (ReadFile and decodeBytes).
// Apache-2.0 modifications: pooled host-file reads, Go-compatible shared
// read/write access, UTF-8/UTF-16 byte-order-mark decoding, and Go-compatible
// invalid UTF-8 replacement over managed buffers.

using System.Buffers;
using System.Text;
using TypeScriptCS.Scanner;

namespace TypeScriptCS.Vfs.OsVfs;

internal static class OsFileContent
{
    private static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding Utf16LittleEndian = new(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);
    private static readonly UnicodeEncoding Utf16BigEndian = new(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false);

    internal static bool TryRead(string nativePath, out string contents)
    {
        byte[]? buffer = null;
        try
        {
            using var stream = new FileStream(
                nativePath,
                System.IO.FileMode.Open,
                System.IO.FileAccess.Read,
                System.IO.FileShare.ReadWrite,
                bufferSize: 1,
                System.IO.FileOptions.SequentialScan);

            long length = stream.Length;
            if (length > Array.MaxLength)
            {
                throw new IOException("File is too long.");
            }

            buffer = ArrayPool<byte>.Shared.Rent(length > 0 ? (int)length : 512);
            int total = 0;
            Span<byte> nextByte = stackalloc byte[1];
            while (true)
            {
                int requested = buffer.Length - total;
                int read = stream.Read(buffer, total, requested);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (read < requested)
                {
                    // A short read at the stat length marks EOF for a synchronous host file.
                    if (length > 0 && total >= length)
                    {
                        break;
                    }

                    continue;
                }

                // Probe for EOF without forcing a larger bucket for power-of-two files.
                if (stream.Read(nextByte) == 0)
                {
                    break;
                }

                if (buffer.Length >= Array.MaxLength)
                {
                    throw new IOException("File is too long.");
                }

                int newSize = buffer.Length <= Array.MaxLength / 2 ? buffer.Length * 2 : Array.MaxLength;
                byte[] larger = ArrayPool<byte>.Shared.Rent(newSize);
                buffer.AsSpan(0, total).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(buffer);
                buffer = larger;
                buffer[total++] = nextByte[0];
            }

            contents = Decode(buffer.AsSpan(0, total));
            return true;
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            contents = string.Empty;
            return false;
        }
        finally
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2)
        {
            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return DecodeUtf16(bytes[2..], Utf16LittleEndian);
            }

            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return DecodeUtf16(bytes[2..], Utf16BigEndian);
            }
        }

        ReadOnlySpan<byte> content = bytes;
        if (content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF)
        {
            content = content[3..];
        }

        if (content.IsEmpty)
        {
            return string.Empty;
        }

        try
        {
            return Utf8Strict.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return ScannerUTF8.Decode(content);
        }
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> bytes, UnicodeEncoding encoding)
    {
        int evenLength = bytes.Length & ~1;
        return evenLength == 0 ? string.Empty : encoding.GetString(bytes[..evenLength]);
    }
}
