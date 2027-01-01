// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/positionmap_test.go and tsc/internal/ast/positionmap.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# verifier for the migrated position map and self-contained parse options.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;

namespace PositionMapVerify;

internal static class Program
{
    private static readonly string[] UpstreamPositionMapTests =
    [
        "TestPositionMapASCII",
        "TestPositionMapTwoByte",
        "TestPositionMapFourByte",
        "TestPositionMapMultipleNonASCII",
        "TestPositionMapLoneSurrogateSentinel",
        "TestPositionMapRoundtrip",
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            var checks = new Checks();

            VerifyParseOptions(checks);
            VerifyUpstreamCases(checks);
            VerifyEdgeCases(checks);

            List<string> corpus = BuildCorpus();
            await VerifyUpstreamAndDifferentialAsync(upstreamInternal, corpus, checks);

            Console.WriteLine(
                $"PASS {checks.Count} checks, {UpstreamPositionMapTests.Length} upstream Go tests, and {corpus.Count} Go oracle cases");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "ast", "positionmap.go")) &&
                File.Exists(Path.Combine(fullPath, "ast", "positionmap_test.go")) &&
                File.Exists(Path.Combine(fullPath, "stringutil", "util.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory was not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream ../upstream/tsc/internal or --upstream .reference/TypeScript/tsc/internal.");
    }

    private static void VerifyParseOptions(Checks checks)
    {
        ExternalModuleIndicatorOptions empty = default;
        checks.True(!empty.JSX && !empty.Force, "ExternalModuleIndicatorOptions default is false/false");

        var options = new ExternalModuleIndicatorOptions
        {
            JSX = true,
            Force = false,
        };
        checks.True(options.JSX && !options.Force, "ExternalModuleIndicatorOptions JSX assignment");

        ExternalModuleIndicatorOptions copy = options;
        copy.Force = true;
        checks.True(options.JSX && !options.Force && copy.JSX && copy.Force, "ExternalModuleIndicatorOptions value copy");
    }

    private static void VerifyUpstreamCases(Checks checks)
    {
        // TestPositionMapASCII
        string asciiText = "const x = 1;";
        PositionMap ascii = PositionMap.ComputePositionMap(asciiText);
        checks.True(ascii.IsAsciiOnly(), "ASCII text is ASCII-only");
        int asciiLength = UTF8Length(asciiText);
        for (int i = 0; i <= asciiLength; i++)
        {
            checks.Equal(i, ascii.UTF8ToUTF16(i), $"ASCII UTF8ToUTF16({i})");
            checks.Equal(i, ascii.UTF16ToUTF8(i), $"ASCII UTF16ToUTF8({i})");
        }

        // TestPositionMapTwoByte
        string twoByteText = "const café = 1;\nconst x = 2;";
        PositionMap twoByte = PositionMap.ComputePositionMap(twoByteText);
        checks.True(!twoByte.IsAsciiOnly(), "two-byte text is not ASCII-only");
        for (int i = 0; i < 10; i++)
        {
            checks.Equal(i, twoByte.UTF8ToUTF16(i), $"two-byte prefix offset {i}");
        }
        checks.Equal(9, twoByte.UTF8ToUTF16(9), "two-byte offset at e-acute");
        checks.Equal(10, twoByte.UTF8ToUTF16(11), "two-byte offset after e-acute");
        int xUTF8 = LastUTF8ByteIndex(twoByteText, "x");
        checks.Equal(xUTF8 - 1, twoByte.UTF8ToUTF16(xUTF8), "two-byte offset at x");
        checks.Equal(xUTF8, twoByte.UTF16ToUTF8(xUTF8 - 1), "two-byte reverse offset at x");

        // TestPositionMapFourByte
        string fourByteText = "const a = \"🎉\";\nconst b = 2;";
        PositionMap fourByte = PositionMap.ComputePositionMap(fourByteText);
        checks.True(!fourByte.IsAsciiOnly(), "four-byte text is not ASCII-only");
        int bUTF8 = LastUTF8ByteIndex(fourByteText, "b");
        int bUTF16 = bUTF8 - 2;
        checks.Equal(bUTF16, fourByte.UTF8ToUTF16(bUTF8), "four-byte offset at b");
        checks.Equal(bUTF8, fourByte.UTF16ToUTF8(bUTF16), "four-byte reverse offset at b");

        // TestPositionMapMultipleNonASCII
        string multipleText = "à🎉x";
        PositionMap multiple = PositionMap.ComputePositionMap(multipleText);
        (int UTF8, int UTF16)[] pairs =
        [
            (0, 0),
            (2, 1),
            (6, 3),
            (7, 4),
        ];
        foreach ((int utf8, int utf16) in pairs)
        {
            checks.Equal(utf16, multiple.UTF8ToUTF16(utf8), $"multiple UTF8ToUTF16({utf8})");
            checks.Equal(utf8, multiple.UTF16ToUTF8(utf16), $"multiple UTF16ToUTF8({utf16})");
        }

        // TestPositionMapLoneSurrogateSentinel
        string loneSurrogateText = "a\uD800b";
        PositionMap loneSurrogate = PositionMap.ComputePositionMap(loneSurrogateText);
        checks.True(!loneSurrogate.IsAsciiOnly(), "lone surrogate text is not ASCII-only");
        int loneUTF8Length = UTF8Length(loneSurrogateText);
        checks.Equal(5, loneUTF8Length, "lone surrogate UTF-8 width is three");
        checks.Equal(3, loneSurrogate.UTF8ToUTF16(loneUTF8Length), "lone surrogate end UTF-16 offset");
        checks.Equal(loneUTF8Length - 1, loneSurrogate.UTF16ToUTF8(2), "lone surrogate reverse offset");

        // TestPositionMapRoundtrip
        string roundtripText = "let café = \"🎉\"; // naïve";
        PositionMap roundtrip = PositionMap.ComputePositionMap(roundtripText);
        int utf16Length = roundtrip.UTF8ToUTF16(UTF8Length(roundtripText));
        for (int i = 0; i <= utf16Length; i++)
        {
            int utf8Pos = roundtrip.UTF16ToUTF8(i);
            checks.Equal(i, roundtrip.UTF8ToUTF16(utf8Pos), $"upstream roundtrip at {i}");
        }
    }

    private static void VerifyEdgeCases(Checks checks)
    {
        PositionMap empty = PositionMap.ComputePositionMap(string.Empty);
        checks.True(empty.IsAsciiOnly(), "empty text is ASCII-only");
        foreach (int offset in new[] { -7, -1, 0, 1, 9 })
        {
            checks.Equal(offset, empty.UTF8ToUTF16(offset), $"empty UTF8ToUTF16({offset})");
            checks.Equal(offset, empty.UTF16ToUTF8(offset), $"empty UTF16ToUTF8({offset})");
        }

        PositionMap twoByte = PositionMap.ComputePositionMap("é");
        checks.True(!twoByte.IsAsciiOnly(), "single two-byte character is not ASCII-only");
        checks.Equal(0, twoByte.UTF8ToUTF16(0), "e-acute byte 0");
        checks.Equal(1, twoByte.UTF8ToUTF16(1), "e-acute interior byte 1");
        checks.Equal(1, twoByte.UTF8ToUTF16(2), "e-acute end byte 2");
        checks.Equal(2, twoByte.UTF8ToUTF16(3), "e-acute after end");
        checks.Equal(-1, twoByte.UTF8ToUTF16(-1), "e-acute before start");
        checks.Equal(0, twoByte.UTF16ToUTF8(0), "e-acute UTF-16 0");
        checks.Equal(2, twoByte.UTF16ToUTF8(1), "e-acute UTF-16 1");
        checks.Equal(3, twoByte.UTF16ToUTF8(2), "e-acute UTF-16 past end");

        PositionMap fourByte = PositionMap.ComputePositionMap("🎉");
        int[] insideEmojiUTF8 = [0, 1, 2, 3, 2, 3];
        for (int i = 0; i < insideEmojiUTF8.Length; i++)
        {
            checks.Equal(insideEmojiUTF8[i], fourByte.UTF8ToUTF16(i), $"emoji UTF8ToUTF16({i})");
        }
        checks.Equal(0, fourByte.UTF16ToUTF8(0), "emoji UTF16ToUTF8(0)");
        checks.Equal(1, fourByte.UTF16ToUTF8(1), "emoji UTF16ToUTF8(1)");
        checks.Equal(4, fourByte.UTF16ToUTF8(2), "emoji UTF16ToUTF8(2)");
        checks.Equal(5, fourByte.UTF16ToUTF8(3), "emoji UTF16ToUTF8(3)");
        checks.Equal(-1, fourByte.UTF16ToUTF8(-1), "emoji UTF16ToUTF8(-1)");

        PositionMap threeByte = PositionMap.ComputePositionMap("中");
        checks.Equal(1, threeByte.UTF8ToUTF16(3), "CJK end maps to one UTF-16 unit");
        checks.Equal(3, threeByte.UTF16ToUTF8(1), "CJK reverse end offset");
        checks.Equal(2, threeByte.UTF8ToUTF16(4), "CJK after end");
        checks.Equal(4, threeByte.UTF16ToUTF8(2), "CJK reverse after end");

        string mixedText = "aé中🎉z";
        PositionMap mixed = PositionMap.ComputePositionMap(mixedText);
        checks.Equal(11, UTF8Length(mixedText), "mixed UTF-8 length");
        checks.Equal(6, mixedText.Length, "mixed UTF-16 length");
        checks.Equal(6, mixed.UTF8ToUTF16(11), "mixed end UTF8ToUTF16");
        checks.Equal(11, mixed.UTF16ToUTF8(6), "mixed end UTF16ToUTF8");
        checks.Equal(16, mixed.UTF8ToUTF16(21), "mixed past-end UTF8ToUTF16");
        checks.Equal(16, mixed.UTF16ToUTF8(11), "mixed past-end UTF16ToUTF8");
        checks.Equal(-7, mixed.UTF8ToUTF16(-7), "mixed negative UTF8ToUTF16");
        checks.Equal(-7, mixed.UTF16ToUTF8(-7), "mixed negative UTF16ToUTF8");
        AssertRoundTrip(checks, "mixed", mixed, mixedText.Length);

        string[] widthSamples =
        [
            "\u0080",
            "\u07FF",
            "\u0800",
            "\u4E2D",
            "\uD7FF",
            "\uE000",
            "\uFFFF",
            char.ConvertFromUtf32(0x10000),
            char.ConvertFromUtf32(0x10FFFF),
        ];
        int[] expectedUTF8Lengths = [2, 2, 3, 3, 3, 3, 3, 4, 4];
        for (int i = 0; i < widthSamples.Length; i++)
        {
            string sample = widthSamples[i];
            PositionMap map = PositionMap.ComputePositionMap(sample);
            checks.True(!map.IsAsciiOnly(), $"width sample {i} is not ASCII-only");
            checks.Equal(expectedUTF8Lengths[i], UTF8Length(sample), $"width sample {i} UTF-8 width");
            checks.Equal(sample.Length, map.UTF8ToUTF16(expectedUTF8Lengths[i]), $"width sample {i} end mapping");
            checks.Equal(expectedUTF8Lengths[i], map.UTF16ToUTF8(sample.Length), $"width sample {i} reverse mapping");
            AssertRoundTrip(checks, $"width sample {i}", map, sample.Length);
        }

        string loneLowText = "x\uDC00y";
        PositionMap loneLow = PositionMap.ComputePositionMap(loneLowText);
        checks.True(!loneLow.IsAsciiOnly(), "lone low surrogate text is not ASCII-only");
        checks.Equal(5, UTF8Length(loneLowText), "lone low surrogate UTF-8 width is three");
        checks.Equal(3, loneLow.UTF8ToUTF16(5), "lone low surrogate end mapping");
        checks.Equal(4, loneLow.UTF16ToUTF8(2), "lone low surrogate reverse mapping");
        AssertRoundTrip(checks, "lone low surrogate", loneLow, loneLowText.Length);

        string twoLoneHighText = "a\uD800\uD800b";
        PositionMap twoLoneHigh = PositionMap.ComputePositionMap(twoLoneHighText);
        checks.Equal(4, twoLoneHigh.UTF8ToUTF16(8), "two lone high surrogates end mapping");
        checks.Equal(7, twoLoneHigh.UTF16ToUTF8(3), "two lone high surrogates reverse mapping");
        AssertRoundTrip(checks, "two lone high surrogates", twoLoneHigh, twoLoneHighText.Length);

        string combiningText = "e\u0301";
        PositionMap combining = PositionMap.ComputePositionMap(combiningText);
        checks.Equal(2, combining.UTF8ToUTF16(3), "combining sequence end mapping");
        checks.Equal(3, combining.UTF16ToUTF8(2), "combining sequence reverse mapping");

        string repeated = string.Concat(Enumerable.Repeat("xé中🎉", 64)) + "\uD800";
        PositionMap repeatedMap = PositionMap.ComputePositionMap(repeated);
        checks.Equal(643, UTF8Length(repeated), "repeated mixed UTF-8 length");
        checks.Equal(321, repeated.Length, "repeated mixed UTF-16 length");
        checks.Equal(321, repeatedMap.UTF8ToUTF16(643), "repeated mixed end mapping");
        checks.Equal(643, repeatedMap.UTF16ToUTF8(321), "repeated mixed reverse end mapping");
        AssertRoundTrip(checks, "repeated mixed", repeatedMap, repeated.Length);
    }

    private static void AssertRoundTrip(Checks checks, string name, PositionMap map, int utf16Length)
    {
        for (int i = 0; i <= utf16Length; i++)
        {
            int utf8Pos = map.UTF16ToUTF8(i);
            checks.Equal(i, map.UTF8ToUTF16(utf8Pos), $"{name} roundtrip at {i}");
        }
    }

    private static List<string> BuildCorpus()
    {
        var corpus = new List<string>
        {
            string.Empty,
            "const x = 1;",
            "const café = 1;\nconst x = 2;",
            "const a = \"🎉\";\nconst b = 2;",
            "à🎉x",
            "a\uD800b",
            "let café = \"🎉\"; // naïve",
            "é",
            "🎉",
            "中",
            "a\uDC00b",
            "a\uD800\uD800b",
            "a\uDC00\uDC00b",
            "a\uD800\uDC00b",
            "\u0080",
            "\u07FF",
            "\u0800",
            "\u4E2D",
            "\uD7FF",
            "\uE000",
            "\uFFFF",
            char.ConvertFromUtf32(0x10000),
            char.ConvertFromUtf32(0x10FFFF),
            "\u0080|\u07FF|\u0800|\u4E2D|\uD7FF|\uE000|\uFFFF|\U00010000|\U0010FFFF",
            "e\u0301",
            "aé中🎉z",
            "a\r\nb\nc\r",
            string.Concat(Enumerable.Repeat("xé中🎉", 64)) + "\uD800",
        };

        return corpus;
    }

    private static async Task VerifyUpstreamAndDifferentialAsync(
        string upstreamInternal,
        List<string> corpus,
        Checks checks)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-positionmap-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string astDirectory = Path.Combine(temporaryDirectory, "internal", "ast");
        string stringUtilDirectory = Path.Combine(temporaryDirectory, "internal", "stringutil");
        string oracleDirectory = Path.Combine(temporaryDirectory, "cmd", "oracle");
        string goTempDirectory = Path.Combine(temporaryDirectory, "gotmp");

        Directory.CreateDirectory(astDirectory);
        Directory.CreateDirectory(stringUtilDirectory);
        Directory.CreateDirectory(oracleDirectory);
        Directory.CreateDirectory(goTempDirectory);

        try
        {
            File.Copy(
                Path.Combine(upstreamInternal, "ast", "positionmap.go"),
                Path.Combine(astDirectory, "positionmap.go"));
            File.Copy(
                Path.Combine(upstreamInternal, "ast", "positionmap_test.go"),
                Path.Combine(astDirectory, "positionmap_test.go"));
            File.Copy(
                Path.Combine(upstreamInternal, "stringutil", "util.go"),
                Path.Combine(stringUtilDirectory, "util.go"));

            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc\n\ngo 1.22\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            Dictionary<string, string> environment = CreateGoEnvironment(temporaryDirectory, goTempDirectory);
            (int testExitCode, string testOutput, string testError) = await RunProcessAsync(
                "go",
                ["test", "./internal/ast", "-run", "^TestPositionMap", "-count=1", "-v"],
                temporaryDirectory,
                environment);
            if (testExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream position map Go tests failed with exit code {testExitCode}:{Environment.NewLine}{testError}");
            }

            foreach (string testName in UpstreamPositionMapTests)
            {
                if (!testOutput.Contains("--- PASS: " + testName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Upstream Go test did not report PASS: {testName}");
                }
            }
            checks.Add(UpstreamPositionMapTests.Length);

            await File.WriteAllTextAsync(
                Path.Combine(oracleDirectory, "main.go"),
                BuildOracleSource(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var vectorLines = new StringBuilder();
            foreach (string text in corpus)
            {
                byte[] bytes = EncodeWtf8(text);
                vectorLines.AppendLine(bytes.Length == 0 ? "-" : Convert.ToHexString(bytes));
            }
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "vectors.hex"),
                vectorLines.ToString(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            (int oracleExitCode, string oracleOutput, string oracleError) = await RunProcessAsync(
                "go",
                ["run", "./cmd/oracle", "vectors.hex"],
                temporaryDirectory,
                environment);
            if (oracleExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go position map oracle failed with exit code {oracleExitCode}:{Environment.NewLine}{oracleError}");
            }

            VerifyOracleOutput(oracleOutput, corpus, checks);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static Dictionary<string, string> CreateGoEnvironment(
        string temporaryDirectory,
        string goTempDirectory)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GO111MODULE"] = "on",
            ["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache"),
            ["GOFLAGS"] = string.Empty,
            ["GOMODCACHE"] = Path.Combine(temporaryDirectory, "gomodcache"),
            ["GOPROXY"] = "off",
            ["GOSUMDB"] = "off",
            ["GOTMPDIR"] = goTempDirectory,
            ["GOTOOLCHAIN"] = "local",
            ["GOWORK"] = "off",
        };
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Process '{fileName}' did not finish within 60 seconds.");
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static string BuildOracleSource()
    {
        return """
            package main

            import (
                "bufio"
                "encoding/hex"
                "fmt"
                "os"
                "strings"

                "github.com/microsoft/TypeScript/tsc/internal/ast"
            )

            func main() {
                file, err := os.Open(os.Args[1])
                if err != nil {
                    panic(err)
                }
                defer file.Close()

                scanner := bufio.NewScanner(file)
                scanner.Buffer(make([]byte, 1024), 1024*1024)
                writer := bufio.NewWriter(os.Stdout)
                defer writer.Flush()

                for scanner.Scan() {
                    line := strings.TrimSpace(scanner.Text())
                    var raw []byte
                    if line != "-" {
                        raw, err = hex.DecodeString(line)
                        if err != nil {
                            panic(err)
                        }
                    }

                    text := string(raw)
                    pm := ast.ComputePositionMap(text)
                    utf8Len := len(text)
                    utf16Len := pm.UTF8ToUTF16(utf8Len)
                    fmt.Fprintf(writer, "%t %d %d", pm.IsAsciiOnly(), utf8Len, utf16Len)
                    for offset := -4; offset <= utf8Len+4; offset++ {
                        fmt.Fprintf(writer, " %d", pm.UTF8ToUTF16(offset))
                    }
                    for offset := -4; offset <= utf16Len+4; offset++ {
                        fmt.Fprintf(writer, " %d", pm.UTF16ToUTF8(offset))
                    }
                    fmt.Fprintln(writer)
                }
                if err := scanner.Err(); err != nil {
                    panic(err)
                }
            }
            """;
    }

    private static void VerifyOracleOutput(string output, List<string> corpus, Checks checks)
    {
        string[] lines = output.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != corpus.Count)
        {
            throw new InvalidDataException(
                $"Go oracle returned {lines.Length} lines for {corpus.Count} input cases.");
        }

        for (int caseIndex = 0; caseIndex < corpus.Count; caseIndex++)
        {
            string text = corpus[caseIndex];
            string[] parts = lines[caseIndex].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                throw new InvalidDataException($"Malformed Go oracle output for case {caseIndex}.");
            }

            bool expectedAsciiOnly = bool.Parse(parts[0]);
            int utf8Length = int.Parse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture);
            int utf16Length = int.Parse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture);
            int expectedUTF8Length = EncodeWtf8(text).Length;
            if (utf8Length != expectedUTF8Length || utf16Length != text.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle length mismatch for case {caseIndex}: UTF-8 {utf8Length}/{expectedUTF8Length}, UTF-16 {utf16Length}/{text.Length}.");
            }

            int utf8ResultCount = utf8Length + 9;
            int utf16ResultCount = utf16Length + 9;
            int expectedPartCount = 3 + utf8ResultCount + utf16ResultCount;
            if (parts.Length != expectedPartCount)
            {
                throw new InvalidDataException(
                    $"Go oracle output length mismatch for case {caseIndex}: {parts.Length}/{expectedPartCount}.");
            }

            PositionMap map = PositionMap.ComputePositionMap(text);
            checks.Equal(expectedAsciiOnly, map.IsAsciiOnly(), $"oracle case {caseIndex} IsAsciiOnly");

            int partIndex = 3;
            for (int offset = -4; offset <= utf8Length + 4; offset++)
            {
                int expected = int.Parse(parts[partIndex++], NumberStyles.Integer, CultureInfo.InvariantCulture);
                checks.Equal(expected, map.UTF8ToUTF16(offset), $"oracle case {caseIndex} UTF8ToUTF16({offset})");
            }
            for (int offset = -4; offset <= utf16Length + 4; offset++)
            {
                int expected = int.Parse(parts[partIndex++], NumberStyles.Integer, CultureInfo.InvariantCulture);
                checks.Equal(expected, map.UTF16ToUTF8(offset), $"oracle case {caseIndex} UTF16ToUTF8({offset})");
            }
        }
    }

    private static byte[] EncodeWtf8(string text)
    {
        var bytes = new List<byte>(text.Length * 3);
        Span<byte> buffer = stackalloc byte[4];
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (char.IsHighSurrogate(character) &&
                i + 1 < text.Length &&
                char.IsLowSurrogate(text[i + 1]))
            {
                var rune = new Rune(character, text[i + 1]);
                int written = rune.EncodeToUtf8(buffer);
                for (int j = 0; j < written; j++)
                {
                    bytes.Add(buffer[j]);
                }
                i++;
            }
            else if (char.IsSurrogate(character))
            {
                int value = character;
                bytes.Add(0xED);
                bytes.Add((byte)(0x80 | ((value >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (value & 0x3F)));
            }
            else
            {
                var rune = new Rune(character);
                int written = rune.EncodeToUtf8(buffer);
                for (int j = 0; j < written; j++)
                {
                    bytes.Add(buffer[j]);
                }
            }
        }

        return bytes.ToArray();
    }

    private static int UTF8Length(string text)
    {
        return Encoding.UTF8.GetByteCount(text);
    }

    private static int LastUTF8ByteIndex(string text, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        byte[] needle = Encoding.UTF8.GetBytes(value);
        for (int index = bytes.Length - needle.Length; index >= 0; index--)
        {
            if (bytes.AsSpan(index, needle.Length).SequenceEqual(needle))
            {
                return index;
            }
        }

        throw new InvalidOperationException($"Value '{value}' was not found in the supplied text.");
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Add(int count)
        {
            Count += count;
        }

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }
    }
}
