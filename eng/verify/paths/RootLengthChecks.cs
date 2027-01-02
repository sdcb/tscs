// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath/path.go.
// Apache-2.0 modifications for TypeScriptCS: byte-level root-length reference
// checks and a zero-allocation gate for the UTF-8 offset implementation.

using System.Text;
using PathUtilities = global::TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.Paths;

internal static class RootLengthChecks
{
    private const int AllocationIterations = 32768;

    private static readonly string[] FixedSamples =
    [
        "",
        "a",
        "/",
        "/path",
        "c:",
        "c:d",
        "c:/",
        "c:\\",
        "//server",
        "//server/",
        "//server/share",
        "\\\\server",
        "\\\\server\\share",
        "file:///",
        "file:///c:",
        "file:///c:/path",
        "file:///c%3a/目录",
        "file://localhost/c:/path",
        "file://localhoſt/c:/path",
        "file://server/path",
        "https://例え.jp/路径",
        "é://server/path",
        "🚀://例え.jp/路径",
        "^/untitled/ts-nul-authority/Untitled-1",
        "^/~ts-uri~/",
        "^/~ts-uri~/计划/例え",
        "^/~ts-uri~/计划/例え/文件",
        "^/~ts-uri~/😀/例え/文件",
        "\uD800",
        "\uDC00",
        "\uD800/目录/\uDC00",
        "é://\uD800/\uDC00",
        "^/~ts-uri~/计划/\uD800/file.ts",
    ];

    private static readonly string[] UnicodeTokens =
    [
        "",
        "a",
        "/",
        "é",
        "目录",
        "🚀",
        "e\u0301",
        "İ",
        "ı",
        "K",
        "ſ",
        "\uD800",
        "\uDC00",
        "\uD83D\uDE80",
        "\uD800x",
        "x\uDC00",
        "c:",
    ];

    private static readonly string[] SingleTokenTemplates =
    [
        "{0}",
        "/{0}",
        "/{0}/file.ts",
        "//{0}",
        "//{0}/share",
        "\\\\{0}\\share",
        "{0}://host/path",
        "{0}://{0}/path",
        "{0}://{0}",
        "https://{0}/路径",
        "https://{0}",
        "^/{0}/untitled",
        "^/~ts-uri~/{0}/{0}/file.ts",
        "^/~ts-uri~/{0}/{0}",
        "^/~ts-uri~/{0}",
        "file:///{0}/c:/path",
        "file:///{0}/c%3a/path",
        "file://{0}/c:/path",
        "file:///c:/{0}",
        "c:/{0}",
        "c:{0}",
        "{0}/x://host/path",
    ];

    private static readonly string[] PairTemplates =
    [
        "{0}://{1}/c:/path",
        "file://{0}/c:/{1}",
        "file:///{0}/c%3a/{1}",
        "^/~ts-uri~/{0}/{1}/x",
        "//{0}/{1}",
    ];

    private static readonly string[] AllocationPaths =
    [
        "",
        "src/file.ts",
        "./packages/compiler-core/src/parse.ts",
        "/project/src/file.ts",
        "c:\\project\\src\\file.ts",
        "\\\\server\\share\\file.ts",
        "//服务器/share/目录/🚀.ts",
        "file:///c:/project/src/file.ts",
        "file://localhoſt/c:/项目/文件.ts",
        "https://例え.jp/路径/🚀.ts",
        "^/untitled/ts-nul-authority/Untitled-1",
        "^/~ts-uri~/计划/例え/文件.ts",
        "^/~ts-uri~/计划/例え",
        "é://例え.jp/路径",
    ];

    public static void Verify()
    {
        int parityCount = VerifyUtf8ByteParity();
        long legacyBufferBytes = VerifyZeroAllocation();
        long callCount = (long)AllocationIterations * AllocationPaths.Length;
        Console.WriteLine(
            $"Verified {parityCount} UTF-8 root-length reference cases, including lone surrogates and non-ASCII byte offsets.");
        Console.WriteLine(
            $"Verified zero-allocation GetEncodedRootLength: allocated=0 bytes over {callCount} calls across " +
            $"{AllocationPaths.Length} path shapes; pre-optimization full-path UTF-8 buffers alone were {legacyBufferBytes} bytes.");
    }

    private static int VerifyUtf8ByteParity()
    {
        int count = 0;
        foreach (string value in FixedSamples)
        {
            CompareWithReference(value);
            count++;
        }

        foreach (string token in UnicodeTokens)
        {
            CompareWithReference(token);
            count++;
            foreach (string template in SingleTokenTemplates)
            {
                CompareWithReference(template.Replace("{0}", token, StringComparison.Ordinal));
                count++;
            }
        }

        foreach (string first in UnicodeTokens)
        {
            foreach (string second in UnicodeTokens)
            {
                foreach (string template in PairTemplates)
                {
                    string value = template
                        .Replace("{0}", first, StringComparison.Ordinal)
                        .Replace("{1}", second, StringComparison.Ordinal);
                    CompareWithReference(value);
                    count++;
                }
            }
        }

        return count;
    }

    private static void CompareWithReference(string value)
    {
        int expected = ReferenceGetEncodedRootLength(value);
        int actual = PathUtilities.GetEncodedRootLength(value);
        if (expected != actual)
        {
            throw new InvalidDataException(
                $"GetEncodedRootLength mismatch for {Escape(value)}: expected {expected}, actual {actual}.");
        }
    }

    private static long VerifyZeroAllocation()
    {
        long singlePass = SumRootLengths(1);
        _ = SumRootLengths(2);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long actual = SumRootLengths(AllocationIterations);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        if (allocated != 0)
        {
            throw new InvalidDataException(
                $"GetEncodedRootLength allocated {allocated} bytes over {(long)AllocationIterations * AllocationPaths.Length} calls; expected 0.");
        }
        if (actual != singlePass * AllocationIterations)
        {
            throw new InvalidDataException("GetEncodedRootLength allocation-gate checksum mismatch.");
        }

        long bytesPerPass = 0;
        foreach (string path in AllocationPaths)
        {
            bytesPerPass += Encoding.UTF8.GetByteCount(path);
        }
        return bytesPerPass * AllocationIterations;
    }

    private static long SumRootLengths(int iterations)
    {
        long sum = 0;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            for (int index = 0; index < AllocationPaths.Length; index++)
            {
                sum += PathUtilities.GetEncodedRootLength(AllocationPaths[index]);
            }
        }
        return sum;
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (char ch in value)
        {
            if (ch < 0x20 || ch >= 0x7f)
            {
                builder.Append($"\\u{(int)ch:X4}");
            }
            else
            {
                builder.Append(ch);
            }
        }
        return "\"" + builder + "\"";
    }

    private static int ReferenceGetEncodedRootLength(string path)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(path);
        int length = bytes.Length;
        if (length == 0)
        {
            return 0;
        }

        byte ch0 = bytes[0];

        // POSIX or UNC.
        if (ch0 is (byte)'/' or (byte)'\\')
        {
            if (length == 1 || bytes[1] != ch0)
            {
                return 1;
            }

            int offset = 2;
            int p1 = IndexOfByte(bytes, ch0, offset);
            return p1 < 0 ? length : p1 + 1;
        }

        // DOS.
        if (IsVolumeCharacter(ch0) && length > 1 && bytes[1] == ':')
        {
            if (length == 2)
            {
                return 2;
            }

            if (bytes[2] is (byte)'/' or (byte)'\\')
            {
                return 3;
            }
        }

        // Untitled and encoded dynamic paths.
        if (ch0 == '^' && length > 1 && bytes[1] == '/')
        {
            ReadOnlySpan<byte> prefix = "^/~ts-uri~/"u8;
            if (length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix))
            {
                int schemeEnd = IndexOfByte(bytes, (byte)'/', prefix.Length);
                if (schemeEnd != -1)
                {
                    int authorityStart = schemeEnd + 1;
                    int authorityEnd = IndexOfByte(bytes, (byte)'/', authorityStart);
                    if (authorityEnd != -1)
                    {
                        return authorityEnd + 1;
                    }

                    return ~length;
                }
            }

            return 2;
        }

        // URL.
        int schemeEndIndex = IndexOfBytes(bytes, "://"u8);
        if (schemeEndIndex != -1)
        {
            int authorityStart = schemeEndIndex + 3;
            int authoritySlash = IndexOfByte(bytes, (byte)'/', authorityStart);
            if (authoritySlash != -1)
            {
                int authorityEnd = authoritySlash;
                ReadOnlySpan<byte> scheme = bytes.AsSpan(0, schemeEndIndex);
                ReadOnlySpan<byte> authority = bytes.AsSpan(authorityStart, authorityEnd - authorityStart);
                if (EqualsAsciiFold(scheme, "file"u8) &&
                    (authority.IsEmpty || EqualsAsciiFold(authority, "localhost"u8)) &&
                    length > authorityEnd + 2 &&
                    IsVolumeCharacter(bytes[authorityEnd + 1]))
                {
                    int volumeSeparatorEnd = GetFileUrlVolumeSeparatorEnd(bytes, authorityEnd + 2);
                    if (volumeSeparatorEnd != -1)
                    {
                        if (volumeSeparatorEnd == length)
                        {
                            return ~volumeSeparatorEnd;
                        }

                        if (bytes[volumeSeparatorEnd] == '/')
                        {
                            return ~(volumeSeparatorEnd + 1);
                        }
                    }
                }

                return ~(authorityEnd + 1);
            }

            return ~length;
        }

        return 0;
    }

    private static int GetFileUrlVolumeSeparatorEnd(ReadOnlySpan<byte> url, int start)
    {
        if (url.Length <= start)
        {
            return -1;
        }

        byte ch0 = url[start];
        if (ch0 == ':')
        {
            return start + 1;
        }

        if (ch0 == '%' && url.Length > start + 2 && url[start + 1] == '3')
        {
            byte ch2 = url[start + 2];
            if (ch2 is (byte)'a' or (byte)'A')
            {
                return start + 3;
            }
        }

        return -1;
    }

    private static bool EqualsAsciiFold(ReadOnlySpan<byte> value, ReadOnlySpan<byte> ascii)
    {
        int valueIndex = 0;
        int asciiIndex = 0;
        while (valueIndex < value.Length)
        {
            if (asciiIndex >= ascii.Length)
            {
                return false;
            }

            Rune.DecodeFromUtf8(value[valueIndex..], out Rune rune, out int consumed);
            int target = ascii[asciiIndex++];
            bool matches = rune.Value == target ||
                target is >= 'a' and <= 'z' && rune.Value == target - ('a' - 'A') ||
                rune.Value == 0x017F && target == 's' ||
                rune.Value == 0x212A && target == 'k';
            if (!matches)
            {
                return false;
            }

            valueIndex += consumed;
        }

        return asciiIndex == ascii.Length;
    }

    private static int IndexOfByte(ReadOnlySpan<byte> value, byte target, int start = 0)
    {
        for (int index = start; index < value.Length; index++)
        {
            if (value[index] == target)
            {
                return index;
            }
        }

        return -1;
    }

    private static int IndexOfBytes(ReadOnlySpan<byte> value, ReadOnlySpan<byte> needle)
    {
        for (int index = 0; index <= value.Length - needle.Length; index++)
        {
            if (value.Slice(index, needle.Length).SequenceEqual(needle))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool IsVolumeCharacter(byte value)
        => value is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
}
