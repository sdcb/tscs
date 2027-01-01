// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: Go differential and zero-allocation verifier for
// the keyword perfect-hash lookup implemented by ScannerKeywords.cs.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Scanner;

namespace KeywordPerfVerifier;

internal static class Program
{
    private const string Usage =
        "Usage: KeywordPerfVerifier --upstream <tsc/internal> [--oracle <go test source>]";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (string upstreamDirectory, string oracleSourcePath) = ParseArguments(args);
            int directChecks = VerifyDirectContract();
            List<OracleCase> cases = CreateCases();
            string oracleOutput = await RunUpstreamOracleAsync(
                upstreamDirectory,
                oracleSourcePath,
                cases,
                CancellationToken.None);
            OracleSummary summary = VerifyOracleOutput(oracleOutput, cases);
            int allocationCalls = VerifyZeroAllocation();

            Console.Out.WriteLine(
                $"PASS keywordperf: {summary.KeywordCount} keyword entries, "
                + $"{summary.Utf16Cases} UTF-16 cases, {summary.RawCases} raw-byte cases, "
                + $"{directChecks} direct checks, {allocationCalls} zero-allocation calls");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static (string UpstreamDirectory, string OracleSourcePath) ParseArguments(string[] args)
    {
        string? upstreamDirectory = null;
        string? oracleSourcePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--upstream requires a path to tsc/internal.");
                    }

                    upstreamDirectory = args[++index];
                    break;
                case "--oracle":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--oracle requires a path to the Go overlay test source.");
                    }

                    oracleSourcePath = args[++index];
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        upstreamDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        oracleSourcePath ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "keywordperf",
            "upstream-oracle",
            "keywordperf_oracle_test.go");

        upstreamDirectory = Path.GetFullPath(upstreamDirectory);
        oracleSourcePath = Path.GetFullPath(oracleSourcePath);
        Require(Directory.Exists(upstreamDirectory), $"Upstream internal directory not found: {upstreamDirectory}");
        Require(
            File.Exists(Path.Combine(upstreamDirectory, "scanner", "scanner.go")),
            "Upstream scanner/scanner.go was not found under --upstream.");
        Require(
            File.Exists(Path.Combine(upstreamDirectory, "ast", "kind_generated.go")),
            "Upstream ast/kind_generated.go was not found under --upstream.");
        Require(File.Exists(oracleSourcePath), $"Go overlay oracle source not found: {oracleSourcePath}");
        string? tscRoot = Directory.GetParent(upstreamDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return (upstreamDirectory, oracleSourcePath);
    }

    private static int VerifyDirectContract()
    {
        int checks = 0;

        void Expect(bool condition, string name)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false.");
            }
        }

        void ExpectNullReference(Action action, string name)
        {
            checks++;
            try
            {
                action();
            }
            catch (NullReferenceException)
            {
                return;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{name}: expected NullReferenceException, got {exception.GetType().Name}.");
            }

            throw new InvalidOperationException($"{name}: expected NullReferenceException.");
        }

        Expect(Scanner.LookupKeyword(string.Empty) == Kind.Unknown, "empty lookup");
        Expect(Scanner.GetIdentifierToken(string.Empty) == Kind.Identifier, "empty identifier token");
        ExpectNullReference(() => Scanner.LookupKeyword(null!), "null lookup");
        ExpectNullReference(() => Scanner.GetIdentifierToken(null!), "null identifier token");

        string[] invalidTexts =
        [
            "élse",
            "中文",
            "\u00E9",
            "\u07FF",
            "\u0800",
            "\uFFFD",
            "\uFFFE",
            "\uFFFF",
            "\uD800",
            "\uDC00",
            "a\uD800s",
            "as\uDC00",
            "a\U0001F600s",
            "a\0s",
            "\0as",
            "as\0",
            "constructorx",
        ];
        foreach (string text in invalidTexts)
        {
            Expect(Scanner.LookupKeyword(text) == Kind.Unknown, $"non-keyword {Describe(text)}");
            Expect(Scanner.GetIdentifierToken(text) == Kind.Identifier, $"identifier token {Describe(text)}");
        }

        foreach ((string text, Kind kind) in Scanner.TextToKeyword.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            Expect(Scanner.LookupKeyword(text) == kind, $"keyword {text}");
            Expect(Scanner.GetIdentifierToken(text) == kind, $"identifier keyword {text}");
            Expect(Scanner.TextToToken.TryGetValue(text, out Kind token) && token == kind, $"text-to-token {text}");
        }

        return checks;
    }

    private static List<OracleCase> CreateCases()
    {
        var cases = new List<OracleCase>(430_000);

        void AddUtf16(string text)
        {
            cases.Add(new OracleCase(
                Raw: false,
                EncodeUtf16Hex(text),
                Scanner.LookupKeyword(text),
                Scanner.GetIdentifierToken(text)));
        }

        void AddRaw(ReadOnlySpan<byte> bytes)
        {
            string decoded = ScannerUTF8.Decode(bytes);
            cases.Add(new OracleCase(
                Raw: true,
                Convert.ToHexString(bytes),
                Scanner.LookupKeyword(decoded),
                Scanner.GetIdentifierToken(decoded)));
        }

        string[] coreUtf16Cases =
        [
            string.Empty,
            "a",
            "A",
            "z",
            "as",
            "async",
            "abstract",
            "constructor",
            "constructorx",
            "constructo",
            "constructors",
            "\0",
            "\0\0",
            "a\0",
            "\0as",
            "as\0",
            "as\0x",
            "while\0",
            "As",
            "AS",
            "_as",
            "$as",
            "0as",
            " as",
            "\u007Fas",
            "\u0080as",
            "élse",
            "aélse",
            "asé",
            "é",
            "\u07FF",
            "\u0800",
            "\uFFFD",
            "\uFFFE",
            "\uFFFF",
            "\U00010000",
            "\U0010FFFF",
            "abstract\u00E9",
            "a\uD800s",
            "\uD800as",
            "as\uD800",
            "as\uDC00",
            "\uD800",
            "\uDC00",
            "a\uD800",
            "\uD800a",
            "a\uD800b",
            "ab\uDC00",
            "\uD800\uD800",
            "\uDC00\uDC00",
            "\uD800a\uDC00",
            "\uD800\uDC00",
            "\uDC00\uD800",
            "a\uD83D\uDE00z",
            "12345678901",
            "123456789012",
            "aaaaaaaaaaa",
            "aaaaaaaaaaaa",
        ];
        foreach (string text in coreUtf16Cases)
        {
            AddUtf16(text);
        }

        for (int length = 0; length <= 13; length++)
        {
            AddUtf16(new string('a', length));
        }

        string[] keywords = [.. Scanner.TextToKeyword.Keys.OrderBy(static key => key, StringComparer.Ordinal)];
        foreach (string word in keywords)
        {
            AddUtf16(word);
            AddUtf16(word + "s");
            AddUtf16(word[..^1]);
            AddUtf16(char.ToUpperInvariant(word[0]) + word[1..]);
            AddUtf16("x" + word[1..]);
            AddUtf16("_" + word);
            AddUtf16(word[..1] + "\u00E9" + word[2..]);
            AddUtf16(word + "\uD800");
            AddUtf16("\uD800" + word);
            AddUtf16(word[..1] + "\0" + word[2..]);
        }

        for (int value = 0; value <= char.MaxValue; value++)
        {
            char unit = (char)value;
            AddUtf16(new string(new char[] { unit, 'a' }));
            AddUtf16(new string(new char[] { 'a', unit }));
            AddUtf16(new string(new char[] { 'a', 'b', unit }));
            AddUtf16(new string(new char[] { 'a', unit, 'z' }));
            AddUtf16(new string(new char[] { 'a', 'b', 'c', unit }));
        }

        char[] highSurrogates = ['\uD800', '\uD801', '\uDBFF'];
        char[] lowSurrogates = ['\uDC00', '\uDC01', '\uDFFF'];
        foreach (char high in highSurrogates)
        {
            foreach (char low in lowSurrogates)
            {
                string pair = new(new char[] { high, low });
                AddUtf16(pair);
                AddUtf16("a" + pair);
                AddUtf16(pair + "a");
                AddUtf16(high + "a" + low);
                AddUtf16("as" + pair);
                AddUtf16(pair + "s");
            }
        }

        var random = new XorShift64(0x9E3779B97F4A7C15UL);
        const string lowercase = "abcdefghijklmnopqrstuvwxyz";
        const string asciiAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_$ \0.+-/";
        for (int caseIndex = 0; caseIndex < 8192; caseIndex++)
        {
            int length = 1 + (int)(random.Next() % 20u);
            char[] chars = new char[length];
            for (int charIndex = 0; charIndex < chars.Length; charIndex++)
            {
                if (charIndex == 0 && (random.Next() & 3u) != 0)
                {
                    chars[charIndex] = lowercase[(int)(random.Next() % (uint)lowercase.Length)];
                }
                else
                {
                    chars[charIndex] = asciiAlphabet[(int)(random.Next() % (uint)asciiAlphabet.Length)];
                }
            }
            AddUtf16(new string(chars));
        }

        string[] fragments =
        [
            "a", "b", "c", "z", "_", "$", "0", " ", "\0", ".", "\u007F",
            "\u0080", "é", "中", "😀", "\uD800", "\uDC00", "\uFFFD", "\uFFFE", "\uFFFF",
        ];
        for (int caseIndex = 0; caseIndex < 4096; caseIndex++)
        {
            var builder = new StringBuilder();
            int count = (int)(random.Next() % 18u);
            if (count > 0 && (random.Next() & 3u) != 0)
            {
                builder.Append('a');
            }
            for (int fragmentIndex = 0; fragmentIndex < count; fragmentIndex++)
            {
                builder.Append(fragments[(int)(random.Next() % (uint)fragments.Length)]);
            }
            AddUtf16(builder.ToString());
        }

        for (int value = 0; value <= byte.MaxValue; value++)
        {
            AddRaw(new byte[] { (byte)value });
        }

        foreach (string word in keywords)
        {
            AddRaw(Encoding.ASCII.GetBytes(word));
        }

        for (int value = 0; value <= byte.MaxValue; value++)
        {
            byte b = (byte)value;
            AddRaw(new byte[] { b, (byte)'s' });
            AddRaw(new byte[] { (byte)'a', b });
            AddRaw(new byte[] { (byte)'a', b, (byte)'s' });
            AddRaw(new byte[] { (byte)'a', (byte)'s', b });
        }

        Span<byte> pairBuffer = stackalloc byte[2];
        for (int first = 0; first <= byte.MaxValue; first++)
        {
            for (int second = 0; second <= byte.MaxValue; second++)
            {
                pairBuffer[0] = (byte)first;
                pairBuffer[1] = (byte)second;
                AddRaw(pairBuffer);
            }
        }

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
        foreach (byte[] pattern in invalidPatterns)
        {
            AddRaw(pattern);
        }

        string[] rawPrefixes = ["as", "a", "while", "abstract", "of"];
        foreach (string prefix in rawPrefixes)
        {
            foreach (byte[] pattern in invalidPatterns)
            {
                byte[] combined = new byte[prefix.Length + pattern.Length];
                Encoding.ASCII.GetBytes(prefix, 0, prefix.Length, combined, 0);
                pattern.CopyTo(combined, prefix.Length);
                AddRaw(combined);
            }
        }

        Span<byte> rawBuffer = stackalloc byte[16];
        for (int caseIndex = 0; caseIndex < 4096; caseIndex++)
        {
            int length = (int)(random.Next() % 16u);
            for (int byteIndex = 0; byteIndex < length; byteIndex++)
            {
                rawBuffer[byteIndex] = (byte)(random.Next() & 0xFFu);
            }
            if (length > 0 && (random.Next() & 1u) == 0)
            {
                rawBuffer[0] = (byte)'a';
            }
            AddRaw(rawBuffer[..length]);
        }

        return cases;
    }

    private static string EncodeUtf16Hex(string text)
    {
        var builder = new StringBuilder(text.Length * 4);
        foreach (char value in text)
        {
            builder.Append(((int)value).ToString("X4", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    private static async Task<string> RunUpstreamOracleAsync(
        string upstreamDirectory,
        string oracleSourcePath,
        List<OracleCase> cases,
        CancellationToken cancellationToken)
    {
        string tscRoot = Directory.GetParent(upstreamDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-keywordperf-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string virtualTestPath = Path.Combine(
                upstreamDirectory,
                "scanner",
                "zz_keywordperf_oracle_test.go");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string inputPath = Path.Combine(temporaryDirectory, "input.tsv");
            string oracleOutputPath = Path.Combine(temporaryDirectory, "oracle.tsv");
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string overlay = JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, string>>
            {
                ["Replace"] = new() { [virtualTestPath] = oracleSourcePath },
            });
            await File.WriteAllTextAsync(overlayPath, overlay, utf8, cancellationToken);

            using (var writer = new StreamWriter(inputPath, append: false, utf8, bufferSize: 64 * 1024))
            {
                foreach (OracleCase item in cases)
                {
                    writer.Write(item.Raw ? "B\t" : "U\t");
                    writer.Write(item.Hex);
                    writer.Write('\n');
                }
            }

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-mod=readonly");
            startInfo.ArgumentList.Add("-overlay=" + overlayPath);
            startInfo.ArgumentList.Add("-run=^TestKeywordPerfOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("./internal/scanner");
            startInfo.Environment["TSCS_KEYWORDPERF_INPUT"] = inputPath;
            startInfo.Environment["TSCS_KEYWORDPERF_OUTPUT"] = oracleOutputPath;
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go keyword oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go keyword oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Upstream Go keyword oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(oracleOutputPath), "Upstream Go keyword oracle did not emit its output file.");
            return await File.ReadAllTextAsync(oracleOutputPath, cancellationToken);
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    private static OracleSummary VerifyOracleOutput(string goOutput, List<OracleCase> cases)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int cursor = 0;
        string[] constantParts = NextLine(lines, ref cursor).Split('\t');
        Require(constantParts.Length == 4 && constantParts[0] == "CONST", "Malformed Go CONST record.");
        int minimumLength = ParseInt(constantParts[1], "minimum keyword length");
        int maximumLength = ParseInt(constantParts[2], "maximum keyword length");
        uint multiplier = ParseHexUInt32(constantParts[3], "keyword hash multiplier");
        Require(
            minimumLength == Scanner.MinKeywordLength,
            $"MinKeywordLength differs: Go {minimumLength}, C# {Scanner.MinKeywordLength}.");
        Require(
            maximumLength == Scanner.MaxKeywordLength,
            $"MaxKeywordLength differs: Go {maximumLength}, C# {Scanner.MaxKeywordLength}.");
        Require(
            multiplier == Scanner.KeywordHashMultiplier,
            $"KeywordHashMultiplier differs: Go 0x{multiplier:x8}, C# 0x{Scanner.KeywordHashMultiplier:x8}.");

        var keywordTexts = new HashSet<string>(StringComparer.Ordinal);
        bool[] occupiedSlots = new bool[256];
        while (cursor < lines.Length && lines[cursor].StartsWith("KEYWORD\t", StringComparison.Ordinal))
        {
            string[] parts = lines[cursor++].Split('\t');
            Require(parts.Length == 5, $"Malformed Go KEYWORD record: {parts[0]}");
            byte[] bytes = Convert.FromHexString(parts[1]);
            string text = Encoding.ASCII.GetString(bytes);
            Require(keywordTexts.Add(text), $"Duplicate Go keyword item: {text}");
            int lookup = ParseInt(parts[2], $"lookup kind for {text}");
            int identifier = ParseInt(parts[3], $"identifier kind for {text}");
            int hash = ParseInt(parts[4], $"hash for {text}");
            Require(
                Scanner.TextToKeyword.TryGetValue(text, out Kind actualKind),
                $"C# keyword map is missing Go keyword '{text}'.");
            Require((int)actualKind == lookup, $"Keyword '{text}' kind differs from Go.");
            Require(identifier == lookup, $"Go GetIdentifierToken differs from lookupKeyword for '{text}'.");
            Require((int)Scanner.LookupKeyword(text) == lookup, $"C# LookupKeyword differs for '{text}'.");
            Require((int)Scanner.GetIdentifierToken(text) == identifier, $"C# GetIdentifierToken differs for '{text}'.");
            int actualHash = Scanner.KeywordHash(bytes, Scanner.KeywordHashMultiplier);
            Require(actualHash == hash, $"KeywordHash differs for '{text}': Go {hash}, C# {actualHash}.");
            Require(!occupiedSlots[hash], $"Go keyword hash slot 0x{hash:x2} is not collision-free.");
            occupiedSlots[hash] = true;
        }

        Require(
            keywordTexts.Count == Scanner.TextToKeyword.Count,
            $"Keyword count differs: Go {keywordTexts.Count}, C# {Scanner.TextToKeyword.Count}.");
        ExpectMarker(lines, ref cursor, "RESULTS");

        int remaining = lines.Length - cursor;
        Require(
            remaining == cases.Count,
            $"Go returned {remaining} case results, expected {cases.Count}.");

        int utf16Cases = 0;
        int rawCases = 0;
        for (int index = 0; index < cases.Count; index++)
        {
            OracleCase item = cases[index];
            string line = lines[cursor++];
            string[] parts = line.Split('\t');
            bool expectsHash = item.Raw && item.Hex.Length >= 4;
            Require(
                parts.Length == (expectsHash ? 3 : 2),
                $"Malformed Go result for {(item.Raw ? "raw" : "UTF-16")} case {item.Hex}.");
            int goLookup = ParseInt(parts[0], $"lookup result for {item.Hex}");
            int goIdentifier = ParseInt(parts[1], $"identifier result for {item.Hex}");
            Require(
                (int)item.Lookup == goLookup,
                $"LookupKeyword mismatch for {(item.Raw ? "raw" : "UTF-16")} case {item.Hex}: Go {goLookup}, C# {(int)item.Lookup}.");
            Require(
                (int)item.Identifier == goIdentifier,
                $"GetIdentifierToken mismatch for {(item.Raw ? "raw" : "UTF-16")} case {item.Hex}: Go {goIdentifier}, C# {(int)item.Identifier}.");
            if (expectsHash)
            {
                int goHash = ParseInt(parts[2], $"hash result for {item.Hex}");
                byte[] bytes = Convert.FromHexString(item.Hex);
                int actualHash = Scanner.KeywordHash(bytes, Scanner.KeywordHashMultiplier);
                Require(
                    actualHash == goHash,
                    $"KeywordHash mismatch for raw bytes {item.Hex}: Go {goHash}, C# {actualHash}.");
            }
            if (item.Raw)
            {
                rawCases++;
            }
            else
            {
                utf16Cases++;
            }
        }

        Require(cursor == lines.Length, "Go oracle returned unexpected trailing output.");
        return new OracleSummary(keywordTexts.Count, utf16Cases, rawCases);
    }

    private static int VerifyZeroAllocation()
    {
        string[] inputs =
        [
            "abstract",
            "constructor",
            "of",
            "unknownname",
            string.Empty,
            "a",
            "averyverylongkeywordvalue",
            "élse",
            "中文",
            "\uD800",
            "\uDC00",
            "a\uD800s",
            "a\uDC00z",
            "\uFFFE",
            "\uFFFF",
            "a\0s",
            "\0as",
            "as\0",
            "\U0001F600",
        ];

        int checksum = 0;
        for (int round = 0; round < 128; round++)
        {
            foreach (string input in inputs)
            {
                checksum ^= (int)Scanner.LookupKeyword(input);
                checksum ^= (int)Scanner.GetIdentifierToken(input);
            }
        }

        const int iterations = 1024;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            foreach (string input in inputs)
            {
                checksum ^= (int)Scanner.LookupKeyword(input);
                checksum ^= (int)Scanner.GetIdentifierToken(input);
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0)
        {
            throw new InvalidDataException(
                $"LookupKeyword/GetIdentifierToken allocated {allocated} bytes across {iterations * inputs.Length * 2} calls.");
        }
        if (checksum == 0x5A5A5A5A)
        {
            throw new InvalidOperationException("Zero-allocation checksum unexpectedly matched the sentinel.");
        }
        return iterations * inputs.Length * 2;
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static string NextLine(string[] lines, ref int cursor)
    {
        if (cursor >= lines.Length)
        {
            throw new InvalidDataException("Go oracle output ended unexpectedly.");
        }
        return lines[cursor++];
    }

    private static void ExpectMarker(string[] lines, ref int cursor, string expected)
    {
        string actual = NextLine(lines, ref cursor);
        Require(actual == expected, $"Expected Go oracle marker '{expected}', found '{actual}'.");
    }

    private static int ParseInt(string value, string context)
    {
        try
        {
            return int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"Invalid integer '{value}' for {context}.", exception);
        }
    }

    private static uint ParseHexUInt32(string value, string context)
    {
        string digits = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? value[2..] : value;
        try
        {
            return uint.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"Invalid hexadecimal value '{value}' for {context}.", exception);
        }
    }

    private static string Describe(string text)
    {
        var builder = new StringBuilder();
        foreach (char value in text)
        {
            builder.Append(((int)value).ToString("X4", CultureInfo.InvariantCulture));
        }
        return "U:" + builder;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record OracleCase(bool Raw, string Hex, Kind Lookup, Kind Identifier);

    private sealed record OracleSummary(int KeywordCount, int Utf16Cases, int RawCases);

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
