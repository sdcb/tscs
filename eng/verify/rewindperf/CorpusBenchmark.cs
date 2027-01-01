// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/scanner/scanner.go and
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Apache-2.0 modifications: direct Scanner.Rewind microbenchmark and locked-corpus
// parser benchmark with manifest hash checks, warmup, medians, allocation, and GC counts.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace RewindPerfVerifier;

internal static class CorpusBenchmark
{
    private const int ExpectedVueFiles = 125;
    private const int ExpectedHonoFiles = 157;
    private const int ExpectedCorpusFiles = ExpectedVueFiles + ExpectedHonoFiles;
    private const string ExpectedVueTreeDigest = "ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e";
    private const string ExpectedHonoTreeDigest = "377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c";
    private const ulong FnvOffsetBasis = 0xcbf29ce484222325UL;
    private const ulong FnvPrime = 0x100000001b3UL;
    private const ulong MixMultiplier = 0x9e3779b185ebca87UL;
    private const int DirectStateCount = 64;

    public static void RunDirect(int warmupPasses, int batchCount, int operationsPerBatch)
    {
        ScannerState[] states = BuildRewindStates();
        var scanner = new Scanner();
        scanner.SetText("// @ts-ignore\nconst seed = 1;");

        ulong checksum = FnvOffsetBasis;
        for (int pass = 0; pass < warmupPasses; pass++)
        {
            checksum ^= RunDirectPass(scanner, states, operationsPerBatch);
        }

        var elapsed = new long[batchCount];
        var gen0 = new int[batchCount];
        var allocated = new long[batchCount];
        for (int batch = 0; batch < batchCount; batch++)
        {
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            int gen0Before = GC.CollectionCount(0);
            long start = Stopwatch.GetTimestamp();
            checksum = unchecked(checksum * FnvPrime ^ RunDirectPass(scanner, states, operationsPerBatch));
            long elapsedTicks = Stopwatch.GetTimestamp() - start;
            elapsed[batch] = TicksToNanoseconds(elapsedTicks);
            gen0[batch] = GC.CollectionCount(0) - gen0Before;
            allocated[batch] = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        }

        double medianNsPerOperation = Median(elapsed) / operationsPerBatch;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"DIRECT_BENCH warmup={warmupPasses} batches={batchCount} ops_per_batch={operationsPerBatch} median_ns_per_op={medianNsPerOperation:F3} median_allocated_bytes={Median(allocated)} median_gen0={Median(gen0)} checksum={checksum:X16}"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong RunDirectPass(Scanner scanner, ScannerState[] states, int operations)
    {
        int stateIndex = 0;
        ulong checksum = 0;
        int operation = 0;
        while (operation + 8 <= operations)
        {
            for (int inner = 0; inner < 8; inner++)
            {
                stateIndex = (stateIndex + 13) & (DirectStateCount - 1);
                scanner.Rewind(states[stateIndex]);
                checksum += (uint)scanner.TokenEnd();
            }
            checksum = unchecked(
                checksum * FnvPrime
                + (uint)scanner.TokenStart()
                + (uint)scanner.TokenFlags()
                + (uint)scanner.TokenValue().Length
                + (uint)scanner.CommentDirectives().Count);
            operation += 8;
        }
        for (; operation < operations; operation++)
        {
            stateIndex = (stateIndex + 13) & (DirectStateCount - 1);
            scanner.Rewind(states[stateIndex]);
            checksum += (uint)scanner.TokenEnd();
        }
        return checksum;
    }

    private static ScannerState[] BuildRewindStates()
    {
        const string source =
            "// @ts-expect-error\n/** @deprecated @see value */\nconst alpha = 0x1f + \"beta\"; "
            + "// @ts-ignore\nlet gamma = 123n;\nconst item = { value: \"😀\", flag: true };";
        var scanner = new Scanner();
        scanner.SetText(source);
        var sampled = new List<ScannerState>(32) { scanner.Mark() };
        while (sampled.Count < 128)
        {
            Kind token = scanner.Scan();
            sampled.Add(scanner.Mark());
            if (token == Kind.EndOfFile)
            {
                break;
            }
        }

        var states = new ScannerState[DirectStateCount];
        for (int index = 0; index < states.Length; index++)
        {
            states[index] = sampled[index % sampled.Count];
        }
        return states;
    }

    public static void RunCorpus(
        string vueRoot,
        string honoRoot,
        string? manifestDirectory,
        int warmupPasses,
        int batchCount,
        int iterations)
    {
        string manifestRoot = manifestDirectory is null
            ? Path.Combine(Directory.GetCurrentDirectory(), "eng", "oracle", "parse-corpus", "locked-corpus")
            : Path.GetFullPath(manifestDirectory);
        List<ManifestEntry> vueEntries = ReadManifest(
            Path.Combine(manifestRoot, "vue.sha256"),
            "vue",
            ExpectedVueFiles,
            ExpectedVueTreeDigest);
        List<ManifestEntry> honoEntries = ReadManifest(
            Path.Combine(manifestRoot, "hono.sha256"),
            "hono",
            ExpectedHonoFiles,
            ExpectedHonoTreeDigest);
        if (vueEntries.Count + honoEntries.Count != ExpectedCorpusFiles)
        {
            throw new InvalidDataException("Locked corpus manifests do not total 282 files.");
        }

        string vueRootFull = Path.GetFullPath(vueRoot);
        string honoRootFull = Path.GetFullPath(honoRoot);
        var inputs = new List<PreparedInput>(ExpectedCorpusFiles);
        long inputBytes = 0;
        LoadEntries(vueRootFull, vueEntries, inputs, ref inputBytes);
        LoadEntries(honoRootFull, honoEntries, inputs, ref inputBytes);
        PreparedInput[] prepared = inputs.ToArray();

        ulong checksum = FnvOffsetBasis;
        for (int pass = 0; pass < warmupPasses; pass++)
        {
            checksum = unchecked(checksum * FnvPrime ^ RunParsePass(prepared));
        }

        var elapsed = new long[batchCount];
        var allocated = new long[batchCount];
        var gen0 = new int[batchCount];
        var gen1 = new int[batchCount];
        var gen2 = new int[batchCount];
        long parsesPerBatch = checked((long)prepared.Length * iterations);
        for (int batch = 0; batch < batchCount; batch++)
        {
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            int gen0Before = GC.CollectionCount(0);
            int gen1Before = GC.CollectionCount(1);
            int gen2Before = GC.CollectionCount(2);
            long start = Stopwatch.GetTimestamp();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                checksum = unchecked(checksum * FnvPrime ^ RunParsePass(prepared));
            }
            long elapsedTicks = Stopwatch.GetTimestamp() - start;
            elapsed[batch] = TicksToNanoseconds(elapsedTicks);
            allocated[batch] = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
            gen0[batch] = GC.CollectionCount(0) - gen0Before;
            gen1[batch] = GC.CollectionCount(1) - gen1Before;
            gen2[batch] = GC.CollectionCount(2) - gen2Before;
        }

        double medianMs = Median(elapsed) / 1_000_000.0;
        double perParseUs = medianMs * 1_000.0 / parsesPerBatch;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"PARSE_BENCH files={prepared.Length} bytes={inputBytes} warmup={warmupPasses} batches={batchCount} iterations={iterations} median_ms={medianMs:F4} per_parse_us={perParseUs:F3} allocated_bytes_per_batch={Median(allocated)} median_gen0={Median(gen0)} median_gen1={Median(gen1)} median_gen2={Median(gen2)} checksum={checksum:X16}"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong RunParsePass(PreparedInput[] inputs)
    {
        ulong checksum = FnvOffsetBasis;
        for (int index = 0; index < inputs.Length; index++)
        {
            PreparedInput input = inputs[index];
            SourceFile file = Parser.ParseSourceFile(input.Options, input.Source, input.ScriptKind);
            int statements = file.Statements?.Nodes?.Length ?? 0;
            ulong value = unchecked((ulong)(uint)file.NodeCount * MixMultiplier)
                ^ unchecked((ulong)(uint)file.TextCount * 0xc2b2ae3d27d4eb4fUL)
                ^ (uint)file.IdentifierCount
                ^ (uint)file.End()
                ^ (uint)statements;
            checksum ^= value;
            checksum = unchecked(checksum * FnvPrime);
        }
        return checksum;
    }

    private static void LoadEntries(
        string root,
        List<ManifestEntry> entries,
        List<PreparedInput> inputs,
        ref long inputBytes)
    {
        foreach (ManifestEntry entry in entries)
        {
            string relative = entry.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(root, relative));
            string rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                throw new InvalidDataException("Corpus path escapes its configured root: " + entry.RelativePath);
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            string actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (!string.Equals(actualHash, entry.Sha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Corpus digest mismatch for " + entry.Corpus + "/" + entry.RelativePath);
            }

            ScriptKind scriptKind = GetScriptKind(entry.RelativePath);
            if (scriptKind == ScriptKind.Unknown)
            {
                throw new InvalidDataException("Unsupported script extension for " + entry.RelativePath);
            }
            string virtualFileName = "/parse-corpus/" + Path.GetFileName(entry.RelativePath);
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(virtualFileName),
                PathKey = new PathKey(virtualFileName),
            };
            inputs.Add(new PreparedInput(options, scriptKind, ScannerUTF8.Decode(bytes), bytes.Length));
            inputBytes += bytes.Length;
        }
    }

    private static List<ManifestEntry> ReadManifest(
        string path,
        string corpus,
        int expectedCount,
        string expectedTreeDigest)
    {
        string[] lines = File.ReadAllLines(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var entries = new List<ManifestEntry>(expectedCount);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (line.Length <= 66 || line[64] != ' ' || line[65] != ' ')
            {
                throw new InvalidDataException("Malformed locked corpus manifest line in " + corpus + " manifest.");
            }
            string sha256 = line[..64];
            string relativePath = line[66..];
            if (!IsLowerHex64(sha256) || !IsSafeRelativePath(relativePath) || !seen.Add(relativePath))
            {
                throw new InvalidDataException("Invalid or duplicate locked corpus manifest entry in " + corpus + " manifest.");
            }
            entries.Add(new ManifestEntry(corpus, relativePath, sha256));
        }

        if (entries.Count != expectedCount)
        {
            throw new InvalidDataException(
                "Locked corpus manifest '" + corpus + "' has " + entries.Count + " entries; expected " + expectedCount + ".");
        }
        entries.Sort(static (left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        var canonical = new StringBuilder();
        foreach (ManifestEntry entry in entries)
        {
            canonical.Append(entry.Sha256).Append("  ").Append(entry.RelativePath).Append('\n');
        }
        string treeDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();
        if (!string.Equals(treeDigest, expectedTreeDigest, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Locked corpus manifest tree digest mismatch for " + corpus + ".");
        }
        return entries;
    }

    private static bool IsLowerHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }
        foreach (char ch in value)
        {
            if (!(ch is >= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSafeRelativePath(string path)
    {
        if (path.Length == 0 || path.Contains('\\') || path.StartsWith('/') || path.EndsWith('/') || path.Contains(':'))
        {
            return false;
        }
        string[] segments = path.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }
        }
        return true;
    }

    private static ScriptKind GetScriptKind(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    private static double Median(long[] values)
    {
        long[] sorted = (long[])values.Clone();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    private static double Median(int[] values)
    {
        int[] sorted = (int[])values.Clone();
        Array.Sort(sorted);
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }

    private static long TicksToNanoseconds(long ticks)
    {
        return checked((long)(((Int128)ticks * 1_000_000_000L) / Stopwatch.Frequency));
    }

    private sealed record ManifestEntry(string Corpus, string RelativePath, string Sha256);

    private sealed record PreparedInput(SourceFileParseOptions Options, ScriptKind ScriptKind, string Source, int Length);
}
