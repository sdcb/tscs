// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/internal/internal.go (ReadFile and decodeBytes).
// Apache-2.0 modifications: UTF-8/UTF-16 byte-order-mark decoding over managed
// byte arrays while preserving empty-file success and BOM stripping.

using System.Text;

namespace TypeScriptCS.Vfs.OsVfs;

internal static class OsFileContent
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly UnicodeEncoding Utf16LittleEndian = new(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);
    private static readonly UnicodeEncoding Utf16BigEndian = new(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false);

    internal static bool TryRead(string nativePath, out string contents)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(nativePath);
            contents = Decode(bytes);
            return true;
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            contents = string.Empty;
            return false;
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

        return content.IsEmpty ? string.Empty : Utf8.GetString(content);
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> bytes, UnicodeEncoding encoding)
    {
        int evenLength = bytes.Length & ~1;
        return evenLength == 0 ? string.Empty : encoding.GetString(bytes[..evenLength]);
    }
}
