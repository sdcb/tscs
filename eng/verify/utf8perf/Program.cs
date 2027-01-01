// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/scanner and Go unicode/utf8 semantics.
// Apache-2.0 modifications: standalone semantic verifier and allocation microbenchmark
// for TypeScriptCS.Scanner.ScannerUTF8.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Scanner;

namespace Utf8PerfVerifier;

internal static class Program
{
    private const string Usage =
        "Usage: Utf8PerfVerifier [verify] [--upstream <tsc/internal>]\n" +
        "       Utf8PerfVerifier benchmark [--output <json>] [--label <text>] [--upstream <tsc/internal>] " +
        "[--warmup <n>] [--batches <n>] [--iterations <n>] [--compare-reference]";

    private static readonly UTF8Encoding ReferenceUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static int Main(string[] args)
    {
        try
        {
            CommandOptions options = ParseArguments(args);
            if (options.ShowHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            if (options.Upstream is not null)
            {
                ValidateUpstream(options.Upstream);
            }

            return options.Mode switch
            {
                "verify" => RunVerification(),
                "benchmark" => RunBenchmark(options),
                _ => throw new ArgumentException("Unknown mode: " + options.Mode),
            };
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static CommandOptions ParseArguments(string[] args)
    {
        var options = new CommandOptions();
        int index = 0;
        if (args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal))
        {
            options.Mode = args[0];
            index = 1;
        }

        while (index < args.Length)
        {
            string name = args[index++];
            switch (name)
            {
                case "--help":
                case "-h":
                    options.ShowHelp = true;
                    break;
                case "--upstream":
                    options.Upstream = NextValue(args, ref index, name);
                    break;
                case "--output":
                    options.Output = NextValue(args, ref index, name);
                    break;
                case "--label":
                    options.Label = NextValue(args, ref index, name);
                    break;
                case "--warmup":
                    options.Warmup = ParsePositive(NextValue(args, ref index, name), name, allowZero: true);
                    break;
                case "--batches":
                    options.Batches = ParsePositive(NextValue(args, ref index, name), name, allowZero: false);
                    break;
                case "--iterations":
                    options.Iterations = ParsePositive(NextValue(args, ref index, name), name, allowZero: false);
                    break;
                case "--compare-reference":
                    options.CompareReference = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{name}'.\n{Usage}");
            }
        }

        return options;
    }

    private static string NextValue(string[] args, ref int index, string name)
    {
        if (index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
        {
            throw new ArgumentException($"Missing value for {name}.\n{Usage}");
        }
        return args[index++];
    }

    private static int ParsePositive(string value, string name, bool allowZero)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ||
            parsed < (allowZero ? 0 : 1))
        {
            throw new ArgumentException($"Invalid value for {name}: {value}");
        }
        return parsed;
    }

    private static void ValidateUpstream(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string internalPath;
        if (File.Exists(Path.Combine(fullPath, "scanner", "scanner.go")))
        {
            internalPath = fullPath;
        }
        else if (File.Exists(Path.Combine(fullPath, "internal", "scanner", "scanner.go")))
        {
            internalPath = Path.Combine(fullPath, "internal");
        }
        else
        {
            throw new DirectoryNotFoundException("Upstream scanner directory was not found: " + fullPath);
        }

        string[] required =
        [
            Path.Combine(internalPath, "scanner", "scanner.go"),
            Path.Combine(internalPath, "scanner", "scanner_test.go"),
            Path.Combine(internalPath, "stringutil", "util.go"),
            Path.Combine(internalPath, "stringutil", "util_test.go"),
            Path.Combine(internalPath, "..", "go.mod"),
        ];
        foreach (string file in required)
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException("Required locked upstream file was not found.", file);
            }
        }
    }

    private static int RunVerification()
    {
        int decodeCases = 0;
        int encodeCases = 0;
        int runeCases = 0;
        int scalarCount = 0;

        // Empty values and all valid scalar values in one round trip.
        CheckDecode(ReadOnlySpan<byte>.Empty, "empty decode", ref decodeCases, ref runeCases);
        string empty = ScannerUTF8.Decode(ReadOnlySpan<byte>.Empty);
        Check(empty.Length == 0, "empty decode returned non-empty string");
        byte[] emptyEncoded = ScannerUTF8.Encode(string.Empty);
        Check(emptyEncoded.Length == 0, "empty encode returned non-empty bytes");
        encodeCases++;

        string allScalars = BuildAllScalars(out scalarCount);
        CheckEncode(allScalars, "all Unicode scalars", ref encodeCases);
        byte[] allScalarBytes = ScannerUTF8.Encode(allScalars);
        string decodedAllScalars = ScannerUTF8.Decode(allScalarBytes);
        Check(string.Equals(decodedAllScalars, allScalars, StringComparison.Ordinal), "all Unicode scalars did not round-trip exactly");
        Check(allScalarBytes.Length == ReferenceUtf8.GetByteCount(allScalars), "all Unicode scalars byte length mismatch");
        decodeCases++;

        // Exhaustive one- and two-byte inputs.
        Span<byte> two = stackalloc byte[2];
        for (int b0 = 0; b0 < 256; b0++)
        {
            two[0] = (byte)b0;
            CheckDecode(two[..1], $"one-byte {b0:X2}", ref decodeCases, ref runeCases);
        }

        for (int b0 = 0; b0 < 256; b0++)
        {
            two[0] = (byte)b0;
            for (int b1 = 0; b1 < 256; b1++)
            {
                two[1] = (byte)b1;
                CheckDecode(two, $"two-byte {b0:X2}{b1:X2}", ref decodeCases, ref runeCases);
            }
        }

        // Boundary-rich three-byte inputs and four-byte inputs.
        byte[] boundary = [0x00, 0x01, 0x7F, 0x80, 0x8F, 0x90, 0x9F, 0xA0, 0xBF, 0xC0, 0xC1, 0xDF, 0xE0, 0xED, 0xEF, 0xF0, 0xF4, 0xF5, 0xFE, 0xFF];
        Span<byte> three = stackalloc byte[3];
        foreach (int b0 in boundary)
        {
            three[0] = (byte)b0;
            foreach (int b1 in boundary)
            {
                three[1] = (byte)b1;
                foreach (int b2 in boundary)
                {
                    three[2] = (byte)b2;
                    CheckDecode(three, $"three-byte {b0:X2}{b1:X2}{b2:X2}", ref decodeCases, ref runeCases);
                }
            }
        }

        for (int b0 = 0xE0; b0 <= 0xEF; b0++)
        {
            three[0] = (byte)b0;
            for (int b1 = 0; b1 < 256; b1++)
            {
                three[1] = (byte)b1;
                three[2] = (byte)(b1);
                CheckDecode(three, $"three-byte diagonal {b0:X2}{b1:X2}", ref decodeCases, ref runeCases);
            }
        }

        byte[] leading = [0xC0, 0xC1, 0xC2, 0xDF, 0xE0, 0xED, 0xEF, 0xF0, 0xF4, 0xF5, 0xFE, 0xFF];
        byte[] tailBoundary = [0x00, 0x7F, 0x80, 0x8F, 0x90, 0x9F, 0xA0, 0xBF, 0xC0, 0xFF];
        Span<byte> four = stackalloc byte[4];
        foreach (int b0 in leading)
        {
            four[0] = (byte)b0;
            foreach (int b1 in tailBoundary)
            {
                four[1] = (byte)b1;
                foreach (int b2 in tailBoundary)
                {
                    four[2] = (byte)b2;
                    foreach (int b3 in tailBoundary)
                    {
                        four[3] = (byte)b3;
                        CheckDecode(four, $"four-byte {b0:X2}{b1:X2}{b2:X2}{b3:X2}", ref decodeCases, ref runeCases);
                    }
                }
            }
        }

        // Deterministic random byte sequences, including invalid, truncated, overlong, and surrogate encodings.
        var random = new XorShift64(0x715A8BF8D11B6FFAUL);
        byte[] randomBytes = new byte[32];
        for (int index = 0; index < 65536; index++)
        {
            int length = (int)(random.Next() % (uint)randomBytes.Length);
            for (int byteIndex = 0; byteIndex < length; byteIndex++)
            {
                randomBytes[byteIndex] = (byte)(random.Next() >> 24);
            }

            if ((index & 3) == 0 && length >= 3)
            {
                randomBytes[0] = 0xED;
                randomBytes[1] = 0xA0;
                randomBytes[2] = 0x80;
            }
            else if ((index & 3) == 1 && length >= 4)
            {
                randomBytes[0] = 0xF0;
                randomBytes[1] = 0x8F;
                randomBytes[2] = 0xBF;
                randomBytes[3] = 0xBF;
            }

            CheckDecode(randomBytes.AsSpan(0, length), $"random decode #{index}", ref decodeCases, ref runeCases);
        }

        // Every UTF-16 code unit, including every lone surrogate.
        for (int unit = 0; unit <= 0xFFFF; unit++)
        {
            char character = (char)unit;
            string text = unit is >= 0xD800 and <= 0xDFFF
                ? new string(character, 1)
                : string.Create(1, character, static (span, ch) => span[0] = ch);
            CheckEncode(text, $"UTF-16 unit {unit:X4}", ref encodeCases);
            if (unit is >= 0xD800 and <= 0xDFFF)
            {
                byte[] encoded = ScannerUTF8.Encode(text);
                CheckDecode(encoded, $"surrogate encode {unit:X4}", ref decodeCases, ref runeCases);
            }
        }

        // Surrogate placement and pair boundaries.
        int[] lowSamples = [0x0000, 0x0041, 0x007F, 0x0080, 0xD7FF, 0xD800, 0xDBFF, 0xDC00, 0xDC01, 0xDFFF, 0xE000, 0xFFFF];
        Span<char> pair = stackalloc char[2];
        for (int high = 0xD800; high <= 0xDBFF; high++)
        {
            pair[0] = (char)high;
            foreach (int low in lowSamples)
            {
                pair[1] = (char)low;
                CheckEncode(new string(pair), $"surrogate pair high={high:X4} low={low:X4}", ref encodeCases);
            }
        }

        for (int low = 0xDC00; low <= 0xDFFF; low++)
        {
            pair[0] = (char)0xD800;
            pair[1] = (char)low;
            CheckEncode(new string(pair), $"surrogate pair D800/{low:X4}", ref encodeCases);
            CheckEncode("A" + new string(pair) + "B", $"surrogate pair context D800/{low:X4}", ref encodeCases);
        }

        // ASCII/non-ASCII boundaries and randomized UTF-16 strings.
        int[] lengths = [0, 1, 2, 3, 4, 7, 8, 15, 16, 31, 32, 33, 63, 64, 65, 127, 128, 129, 1024];
        foreach (int length in lengths)
        {
            string ascii = new string('a', length);
            CheckEncode(ascii, $"ASCII length {length}", ref encodeCases);
            if (length > 0)
            {
                CheckEncode("\u00E9" + ascii[1..], $"non-ASCII prefix length {length}", ref encodeCases);
                CheckEncode(ascii[..^1] + "\u4E2D", $"non-ASCII suffix length {length}", ref encodeCases);
                CheckEncode(ascii[..(length / 2)] + "\U0001F600" + ascii[(length / 2)..^1], $"non-ASCII middle length {length}", ref encodeCases);
            }
        }

        for (int index = 0; index < 16384; index++)
        {
            int length = (int)(random.Next() % 33u);
            char[] chars = new char[length];
            for (int charIndex = 0; charIndex < length; charIndex++)
            {
                chars[charIndex] = (char)(random.Next() >> 16);
            }
            CheckEncode(new string(chars), $"random encode #{index}", ref encodeCases);
        }

        Console.WriteLine(FormattableString.Invariant(
            $"PASS utf8perf semantics: {scalarCount} Unicode scalars, {decodeCases} decode cases, {encodeCases} encode cases, {runeCases} DecodeRune comparisons"));
        return 0;
    }

    private static string BuildAllScalars(out int scalarCount)
    {
        char[] chars = new char[2 * 0x110000];
        int position = 0;
        scalarCount = 0;
        for (int rune = 0; rune <= 0x10FFFF; rune++)
        {
            if (rune is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            scalarCount++;
            if (rune <= 0xFFFF)
            {
                chars[position++] = (char)rune;
            }
            else
            {
                int supplementary = rune - 0x10000;
                chars[position++] = (char)((supplementary >> 10) + 0xD800);
                chars[position++] = (char)((supplementary & 0x3FF) + 0xDC00);
            }
        }

        return new string(chars, 0, position);
    }

    private static void CheckDecode(ReadOnlySpan<byte> bytes, string context, ref int decodeCases, ref int runeCases)
    {
        string expected = ReferenceDecode(bytes);
        string actual = ScannerUTF8.Decode(bytes);
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Decode mismatch at {context} ({Convert.ToHexString(bytes)}): expected {FormatString(expected)}, actual {FormatString(actual)}.");
        }

        (int expectedRune, int expectedSize) = ReferenceDecodeRune(bytes);
        (int actualRune, int actualSize) = ScannerUTF8.DecodeRune(bytes);
        if (expectedRune != actualRune || expectedSize != actualSize)
        {
            throw new InvalidOperationException(
                $"DecodeRune mismatch at {context}: expected ({expectedRune:X},{expectedSize}), actual ({actualRune:X},{actualSize}).");
        }

        decodeCases++;
        runeCases++;
    }

    private static void CheckEncode(string text, string context, ref int encodeCases)
    {
        byte[] expected = ReferenceUtf8.GetBytes(text);
        byte[] actual = ScannerUTF8.Encode(text);
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new InvalidOperationException(
                $"Encode mismatch at {context}: expected {Convert.ToHexString(expected)}, actual {Convert.ToHexString(actual)}.");
        }

        encodeCases++;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string FormatString(string value)
    {
        var builder = new StringBuilder();
        foreach (char ch in value)
        {
            builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)ch:X4}");
        }
        return builder.ToString();
    }

    private static byte[] ReferenceEncode(string text)
    {
        return text.Length == 0 ? [] : ReferenceUtf8.GetBytes(text);
    }

    private static string ReferenceDecode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        StringBuilder result = new(bytes.Length);
        int pos = 0;
        while (pos < bytes.Length)
        {
            (int rune, int size) = ReferenceDecodeRune(bytes[pos..]);
            ReferenceAppendRune(result, rune);
            pos += size;
        }
        return result.ToString();
    }

    private static void ReferenceAppendRune(StringBuilder builder, int rune)
    {
        if ((uint)rune <= 0xFFFF && !ReferenceIsSurrogate(rune))
        {
            builder.Append((char)rune);
        }
        else if ((uint)rune <= ScannerUTF8.MaxRune)
        {
            rune -= 0x10000;
            builder.Append((char)((rune >> 10) + 0xD800));
            builder.Append((char)((rune & 0x3FF) + 0xDC00));
        }
        else
        {
            builder.Append('\uFFFD');
        }
    }

    private static (int Rune, int Size) ReferenceDecodeRune(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return (ScannerUTF8.RuneError, 0);
        }

        int b0 = bytes[0];
        if (b0 < ScannerUTF8.RuneSelf)
        {
            return (b0, 1);
        }
        if (b0 < 0xC2 || b0 > 0xF4)
        {
            return (ScannerUTF8.RuneError, 1);
        }
        if (b0 < 0xE0)
        {
            if (bytes.Length < 2)
            {
                return (ScannerUTF8.RuneError, 1);
            }
            int b1 = bytes[1];
            if (b1 < 0x80 || b1 > 0xBF)
            {
                return (ScannerUTF8.RuneError, 1);
            }
            return (((b0 & 0x1F) << 6) | (b1 & 0x3F), 2);
        }
        if (b0 < 0xF0)
        {
            if (bytes.Length < 3)
            {
                return (ScannerUTF8.RuneError, 1);
            }
            int b1 = bytes[1];
            int b2 = bytes[2];
            bool validSecond = b0 == 0xE0
                ? b1 >= 0xA0 && b1 <= 0xBF
                : b0 == 0xED
                    ? b1 >= 0x80 && b1 <= 0x9F
                    : b1 >= 0x80 && b1 <= 0xBF;
            if (!validSecond || b2 < 0x80 || b2 > 0xBF)
            {
                return (ScannerUTF8.RuneError, 1);
            }
            return (((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F), 3);
        }

        if (bytes.Length < 4)
        {
            return (ScannerUTF8.RuneError, 1);
        }
        int c1 = bytes[1];
        int c2 = bytes[2];
        int c3 = bytes[3];
        bool valid = b0 == 0xF0
            ? c1 >= 0x90 && c1 <= 0xBF
            : b0 == 0xF4
                ? c1 >= 0x80 && c1 <= 0x8F
                : c1 >= 0x80 && c1 <= 0xBF;
        if (!valid || c2 < 0x80 || c2 > 0xBF || c3 < 0x80 || c3 > 0xBF)
        {
            return (ScannerUTF8.RuneError, 1);
        }
        return (((b0 & 0x07) << 18) | ((c1 & 0x3F) << 12) | ((c2 & 0x3F) << 6) | (c3 & 0x3F), 4);
    }

    private static bool ReferenceIsSurrogate(int rune)
    {
        return rune >= 0xD800 && rune <= 0xDFFF;
    }

    private static int RunBenchmark(CommandOptions options)
    {
        Workload encode = CreateEncodeWorkload();
        Workload decodeValid = CreateDecodeWorkload(encode.Strings, valid: true);
        Workload decodeInvalid = CreateDecodeWorkload(encode.Strings, valid: false);

        WorkloadResult encodeResult = Measure(WorkloadKind.Encode, encode, options);
        WorkloadResult validResult = Measure(WorkloadKind.Decode, decodeValid, options);
        WorkloadResult invalidResult = Measure(WorkloadKind.Decode, decodeInvalid, options);
        WorkloadResult? referenceEncodeResult = null;
        WorkloadResult? referenceValidResult = null;
        WorkloadResult? referenceInvalidResult = null;
        if (options.CompareReference)
        {
            referenceEncodeResult = MeasureReference(WorkloadKind.Encode, encode, options);
            referenceValidResult = MeasureReference(WorkloadKind.Decode, decodeValid, options);
            referenceInvalidResult = MeasureReference(WorkloadKind.Decode, decodeInvalid, options);
        }

        if (!string.IsNullOrWhiteSpace(options.Output))
        {
            WriteBenchmarkReport(
                options,
                encode,
                decodeValid,
                decodeInvalid,
                encodeResult,
                validResult,
                invalidResult,
                referenceEncodeResult,
                referenceValidResult,
                referenceInvalidResult);
        }

        string label = string.IsNullOrWhiteSpace(options.Label) ? "current" : options.Label;
        Console.WriteLine(FormattableString.Invariant(
            $"Utf8Perf benchmark [{label}]: warmup={options.Warmup}, batches={options.Batches}, iterations={options.Iterations}"));
        PrintWorkloadSummary("encode", encode.InputCount, encode.InputUnits, encodeResult);
        PrintWorkloadSummary("decodeValid", decodeValid.InputCount, decodeValid.InputUnits, validResult);
        PrintWorkloadSummary("decodeInvalid", decodeInvalid.InputCount, decodeInvalid.InputUnits, invalidResult);
        if (referenceEncodeResult is not null && referenceValidResult is not null && referenceInvalidResult is not null)
        {
            Console.WriteLine("reference:");
            PrintWorkloadSummary("encode", encode.InputCount, encode.InputUnits, referenceEncodeResult);
            PrintWorkloadSummary("decodeValid", decodeValid.InputCount, decodeValid.InputUnits, referenceValidResult);
            PrintWorkloadSummary("decodeInvalid", decodeInvalid.InputCount, decodeInvalid.InputUnits, referenceInvalidResult);
        }
        return 0;
    }

    private static void PrintWorkloadSummary(string name, int inputs, long units, WorkloadResult result)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"  {name}: inputs={inputs}, units={units}, median={result.MedianElapsedNs / 1_000_000.0:F3} ms/batch, {result.MedianNsPerInput:F1} ns/input, alloc={result.MedianAllocatedBytesPerInput:F1} B/input, gc(gen0/1/2)={result.MedianGen0:F1}/{result.MedianGen1:F1}/{result.MedianGen2:F1}"));
    }

    private static Workload CreateEncodeWorkload()
    {
        var strings = new List<string>(38000);
        const string tokenAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_$";
        var random = new XorShift64(0x8BF8D11B6FFAC48BUL);
        for (int index = 0; index < 32768; index++)
        {
            int length = 1 + (int)(random.Next() % 24u);
            char[] chars = new char[length];
            for (int charIndex = 0; charIndex < length; charIndex++)
            {
                chars[charIndex] = tokenAlphabet[(int)(random.Next() % (uint)tokenAlphabet.Length)];
            }
            strings.Add(new string(chars));
        }

        string[] unicodeSamples =
        [
            "caf\u00E9",
            "na\u00EFve",
            "\u03B1\u03B2\u03B3",
            "\u041F\u0440\u0438\u0432\u0435\u0442",
            "\u4E2D\u6587",
            "\u65E5\u672C\u8A9E",
            "\U0001F600\U0001F680",
            "e\u0301\u0302",
            "\uFEFFdata",
            "\uFFFD\uFFFE\uFFFF",
            "\uD7FF\uE000",
            "a\U00010000\U0010FFFFz",
        ];
        for (int index = 0; index < 4096; index++)
        {
            strings.Add(unicodeSamples[index % unicodeSamples.Length] + index.ToString(CultureInfo.InvariantCulture));
        }

        string asciiLine = "const computeValue = (alpha, beta) => alpha + beta * 42; // source-like ASCII text\n";
        for (int index = 0; index < 64; index++)
        {
            strings.Add(RepeatToLength(asciiLine, 8192, index));
        }

        string unicodeLine = "const label = \"caf\u00E9 \u4E2D\u6587 \U0001F600\" + alpha; // mixed UTF-8 text\n";
        for (int index = 0; index < 16; index++)
        {
            strings.Add(RepeatToLength(unicodeLine, 8192, index));
        }

        string[] surrogateSamples =
        [
            "\uD800",
            "\uDC00",
            "A\uD800B",
            "A\uDC00B",
            "\uD800\uD800",
            "\uDC00\uDC00",
            "\uD800\uDC00",
            "x\uDBFF\uDFFFy",
            "\uD800\u0041\uDC00",
        ];
        for (int index = 0; index < 1024; index++)
        {
            strings.Add(surrogateSamples[index % surrogateSamples.Length]);
        }

        string[] array = [.. strings];
        long totalChars = 0;
        foreach (string text in array)
        {
            totalChars += text.Length;
        }
        return new Workload(array, [], array.Length, totalChars);
    }

    private static Workload CreateDecodeWorkload(string[] sourceStrings, bool valid)
    {
        if (valid)
        {
            byte[][] inputs = new byte[sourceStrings.Length][];
            long bytes = 0;
            for (int index = 0; index < sourceStrings.Length; index++)
            {
                inputs[index] = ReferenceEncode(sourceStrings[index]);
                bytes += inputs[index].Length;
            }
            return new Workload([], inputs, inputs.Length, bytes);
        }

        const int invalidCount = 2048;
        byte[][] invalidInputs = new byte[invalidCount][];
        var random = new XorShift64(0xD11B6FFAC48BE741UL);
        byte[][] invalidPatterns =
        [
            [0x80],
            [0xBF],
            [0xC0, 0x80],
            [0xC1, 0xBF],
            [0xE0, 0x80, 0x80],
            [0xED, 0xA0, 0x80],
            [0xED, 0xBF, 0xBF],
            [0xF0, 0x80, 0x80, 0x80],
            [0xF4, 0x90, 0x80, 0x80],
            [0xF5, 0x80, 0x80, 0x80],
            [0xE2, 0x82],
            [0xF0, 0x9F, 0x98],
            [0xFE],
            [0xFF],
        ];
        long total = 0;
        for (int index = 0; index < invalidCount; index++)
        {
            int length = 32 + (int)(random.Next() % 96u);
            byte[] bytes = new byte[length];
            for (int byteIndex = 0; byteIndex < length; byteIndex++)
            {
                bytes[byteIndex] = (index & 1) == 0
                    ? (byte)(0x20 + (random.Next() % 0x5Fu))
                    : (byte)(random.Next() >> 24);
            }

            byte[] pattern = invalidPatterns[(int)(random.Next() % (uint)invalidPatterns.Length)];
            int offset = (int)(random.Next() % (uint)(length - pattern.Length + 1));
            pattern.CopyTo(bytes, offset);
            invalidInputs[index] = bytes;
            total += length;
        }

        return new Workload([], invalidInputs, invalidInputs.Length, total);
    }

    private static string RepeatToLength(string seed, int length, int offset)
    {
        var builder = new StringBuilder(length + seed.Length);
        int position = offset % seed.Length;
        while (builder.Length < length)
        {
            int count = Math.Min(seed.Length - position, length - builder.Length);
            builder.Append(seed, position, count);
            position = 0;
        }
        return builder.ToString();
    }

    private static WorkloadResult Measure(WorkloadKind kind, Workload workload, CommandOptions options)
    {
        return MeasureCore(
            kind == WorkloadKind.Encode
                ? () => RunEncode(workload.Strings)
                : () => RunDecode(workload.Bytes),
            workload,
            options);
    }

    private static WorkloadResult MeasureReference(WorkloadKind kind, Workload workload, CommandOptions options)
    {
        return MeasureCore(
            kind == WorkloadKind.Encode
                ? () => RunReferenceEncode(workload.Strings)
                : () => RunReferenceDecode(workload.Bytes),
            workload,
            options);
    }

    private static WorkloadResult MeasureCore(Func<ulong> runPass, Workload workload, CommandOptions options)
    {
        ulong checksum = 0xcbf29ce484222325UL;
        var warmupElapsed = new List<long>(options.Warmup);
        long warmupTotalElapsed = 0;
        long warmupAllocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        int warmupGen0 = GC.CollectionCount(0);
        int warmupGen1 = GC.CollectionCount(1);
        int warmupGen2 = GC.CollectionCount(2);
        for (int pass = 0; pass < options.Warmup; pass++)
        {
            long start = Stopwatch.GetTimestamp();
            checksum = unchecked(checksum * 0x100000001b3UL ^ runPass());
            long elapsed = TicksToNanoseconds(Stopwatch.GetTimestamp() - start);
            warmupElapsed.Add(elapsed);
            warmupTotalElapsed += elapsed;
        }
        long warmupAllocated = GC.GetTotalAllocatedBytes(precise: true) - warmupAllocatedBefore;
        int warmupGen0Delta = GC.CollectionCount(0) - warmupGen0;
        int warmupGen1Delta = GC.CollectionCount(1) - warmupGen1;
        int warmupGen2Delta = GC.CollectionCount(2) - warmupGen2;

        var batches = new List<BatchResult>(options.Batches);
        long parsesPerBatch = checked((long)workload.InputCount * options.Iterations);
        for (int batch = 1; batch <= options.Batches; batch++)
        {
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            int gen0Before = GC.CollectionCount(0);
            int gen1Before = GC.CollectionCount(1);
            int gen2Before = GC.CollectionCount(2);
            long start = Stopwatch.GetTimestamp();
            for (int iteration = 0; iteration < options.Iterations; iteration++)
            {
                checksum = unchecked(checksum * 0x100000001b3UL ^ runPass());
            }
            long elapsed = TicksToNanoseconds(Stopwatch.GetTimestamp() - start);
            int gen0After = GC.CollectionCount(0);
            int gen1After = GC.CollectionCount(1);
            int gen2After = GC.CollectionCount(2);
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
            batches.Add(new BatchResult(
                batch,
                elapsed,
                elapsed / (double)parsesPerBatch,
                allocated,
                allocated / (double)parsesPerBatch,
                gen0After - gen0Before,
                gen1After - gen1Before,
                gen2After - gen2Before));
        }

        double medianElapsed = Median(batches.Select(static batch => batch.ElapsedNs));
        double medianAllocated = Median(batches.Select(static batch => batch.AllocatedBytes));
        double medianGen0 = Median(batches.Select(static batch => (double)batch.Gen0));
        double medianGen1 = Median(batches.Select(static batch => (double)batch.Gen1));
        double medianGen2 = Median(batches.Select(static batch => (double)batch.Gen2));
        return new WorkloadResult(
            warmupElapsed,
            warmupTotalElapsed,
            warmupAllocated,
            warmupGen0Delta,
            warmupGen1Delta,
            warmupGen2Delta,
            batches,
            medianElapsed,
            medianElapsed / parsesPerBatch,
            medianAllocated,
            medianAllocated / parsesPerBatch,
            medianGen0,
            medianGen1,
            medianGen2,
            checksum);
    }

    private static ulong RunReferenceEncode(string[] inputs)
    {
        ulong checksum = 0xcbf29ce484222325UL;
        for (int index = 0; index < inputs.Length; index++)
        {
            byte[] encoded = ReferenceEncode(inputs[index]);
            checksum ^= (uint)encoded.Length;
            if (encoded.Length > 0)
            {
                checksum ^= (uint)(encoded[0] << 8 | encoded[^1]);
            }
            checksum *= 0x100000001b3UL;
        }
        return checksum;
    }

    private static ulong RunReferenceDecode(byte[][] inputs)
    {
        ulong checksum = 0xcbf29ce484222325UL;
        for (int index = 0; index < inputs.Length; index++)
        {
            string decoded = ReferenceDecode(inputs[index]);
            checksum ^= (uint)decoded.Length;
            if (decoded.Length > 0)
            {
                checksum ^= (uint)(decoded[0] << 8 | decoded[^1]);
            }
            checksum *= 0x100000001b3UL;
        }
        return checksum;
    }

    private static ulong RunEncode(string[] inputs)
    {
        ulong checksum = 0xcbf29ce484222325UL;
        for (int index = 0; index < inputs.Length; index++)
        {
            byte[] encoded = ScannerUTF8.Encode(inputs[index]);
            checksum ^= (uint)encoded.Length;
            if (encoded.Length > 0)
            {
                checksum ^= (uint)(encoded[0] << 8 | encoded[^1]);
            }
            checksum *= 0x100000001b3UL;
        }
        return checksum;
    }

    private static ulong RunDecode(byte[][] inputs)
    {
        ulong checksum = 0xcbf29ce484222325UL;
        for (int index = 0; index < inputs.Length; index++)
        {
            string decoded = ScannerUTF8.Decode(inputs[index]);
            checksum ^= (uint)decoded.Length;
            if (decoded.Length > 0)
            {
                checksum ^= (uint)(decoded[0] << 8 | decoded[^1]);
            }
            checksum *= 0x100000001b3UL;
        }
        return checksum;
    }

    private static long TicksToNanoseconds(long ticks)
    {
        return checked((long)(((Int128)ticks * 1_000_000_000L) / Stopwatch.Frequency));
    }

    private static double Median(IEnumerable<long> values) => Median(values.Select(static value => (double)value));

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(static value => value).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    private static void WriteBenchmarkReport(
        CommandOptions options,
        Workload encode,
        Workload decodeValid,
        Workload decodeInvalid,
        WorkloadResult encodeResult,
        WorkloadResult validResult,
        WorkloadResult invalidResult,
        WorkloadResult? referenceEncodeResult,
        WorkloadResult? referenceValidResult,
        WorkloadResult? referenceInvalidResult)
    {
        using FileStream stream = new(options.Output!, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("label", options.Label ?? string.Empty);
        writer.WriteString("runtimeVersion", Environment.Version.ToString());
        writer.WriteString("framework", RuntimeInformation.FrameworkDescription);
        writer.WriteStartObject("config");
        writer.WriteNumber("warmupPasses", options.Warmup);
        writer.WriteNumber("batches", options.Batches);
        writer.WriteNumber("iterationsPerBatch", options.Iterations);
        writer.WriteEndObject();

        writer.WriteStartObject("workloads");
        WriteWorkload(writer, "encode", encode, encodeResult, "chars");
        WriteWorkload(writer, "decodeValid", decodeValid, validResult, "bytes");
        WriteWorkload(writer, "decodeInvalid", decodeInvalid, invalidResult, "bytes");
        writer.WriteEndObject();
        if (referenceEncodeResult is not null && referenceValidResult is not null && referenceInvalidResult is not null)
        {
            writer.WriteStartObject("reference");
            WriteWorkload(writer, "encode", encode, referenceEncodeResult, "chars");
            WriteWorkload(writer, "decodeValid", decodeValid, referenceValidResult, "bytes");
            WriteWorkload(writer, "decodeInvalid", decodeInvalid, referenceInvalidResult, "bytes");
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.Flush();
    }

    private static void WriteWorkload(Utf8JsonWriter writer, string name, Workload workload, WorkloadResult result, string unitName)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("inputs", workload.InputCount);
        writer.WriteNumber(unitName, workload.InputUnits);
        writer.WriteStartObject("warmup");
        writer.WriteNumber("passes", result.WarmupElapsedNsByPass.Count);
        writer.WriteStartArray("elapsedNsByPass");
        foreach (long elapsed in result.WarmupElapsedNsByPass)
        {
            writer.WriteNumberValue(elapsed);
        }
        writer.WriteEndArray();
        writer.WriteNumber("totalElapsedNs", result.WarmupTotalElapsedNs);
        writer.WriteNumber("allocatedBytes", result.WarmupAllocatedBytes);
        writer.WriteStartObject("gcCollections");
        writer.WriteNumber("gen0", result.WarmupGen0);
        writer.WriteNumber("gen1", result.WarmupGen1);
        writer.WriteNumber("gen2", result.WarmupGen2);
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartArray("batches");
        foreach (BatchResult batch in result.Batches)
        {
            writer.WriteStartObject();
            writer.WriteNumber("batch", batch.Batch);
            writer.WriteNumber("elapsedNs", batch.ElapsedNs);
            writer.WriteNumber("nsPerInput", batch.NsPerInput);
            writer.WriteNumber("allocatedBytes", batch.AllocatedBytes);
            writer.WriteNumber("allocatedBytesPerInput", batch.AllocatedBytesPerInput);
            writer.WriteStartObject("gcCollections");
            writer.WriteNumber("gen0", batch.Gen0);
            writer.WriteNumber("gen1", batch.Gen1);
            writer.WriteNumber("gen2", batch.Gen2);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WriteStartObject("medians");
        writer.WriteNumber("elapsedNs", result.MedianElapsedNs);
        writer.WriteNumber("nsPerInput", result.MedianNsPerInput);
        writer.WriteNumber("allocatedBytes", result.MedianAllocatedBytes);
        writer.WriteNumber("allocatedBytesPerInput", result.MedianAllocatedBytesPerInput);
        writer.WriteStartObject("gcCollections");
        writer.WriteNumber("gen0", result.MedianGen0);
        writer.WriteNumber("gen1", result.MedianGen1);
        writer.WriteNumber("gen2", result.MedianGen2);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteString("workChecksum", "0x" + result.WorkChecksum.ToString("x16", CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    private enum WorkloadKind
    {
        Encode,
        Decode,
    }

    private sealed class CommandOptions
    {
        public string Mode { get; set; } = "verify";
        public bool ShowHelp { get; set; }
        public string? Upstream { get; set; }
        public string? Output { get; set; }
        public string? Label { get; set; }
        public int Warmup { get; set; } = 3;
        public int Batches { get; set; } = 11;
        public int Iterations { get; set; } = 4;
        public bool CompareReference { get; set; }
    }

    private sealed record Workload(string[] Strings, byte[][] Bytes, int InputCount, long InputUnits);

    private sealed record BatchResult(
        int Batch,
        long ElapsedNs,
        double NsPerInput,
        long AllocatedBytes,
        double AllocatedBytesPerInput,
        int Gen0,
        int Gen1,
        int Gen2);

    private sealed record WorkloadResult(
        List<long> WarmupElapsedNsByPass,
        long WarmupTotalElapsedNs,
        long WarmupAllocatedBytes,
        int WarmupGen0,
        int WarmupGen1,
        int WarmupGen2,
        List<BatchResult> Batches,
        double MedianElapsedNs,
        double MedianNsPerInput,
        double MedianAllocatedBytes,
        double MedianAllocatedBytesPerInput,
        double MedianGen0,
        double MedianGen1,
        double MedianGen2,
        ulong WorkChecksum);

    private struct XorShift64
    {
        private ulong _state;

        public XorShift64(ulong seed)
        {
            _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public uint Next()
        {
            ulong value = _state;
            value ^= value << 13;
            value ^= value >> 7;
            value ^= value << 17;
            _state = value;
            return (uint)(value >> 32);
        }
    }
}
