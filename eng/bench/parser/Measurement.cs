// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/parser/parser.go.
// Apache-2.0 modifications: original in-memory C# microbenchmark harness with
// separate warmup, batches, medians, managed allocation bytes, and GC counts;
// the runtime GC remains enabled and is never forced or disabled.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;

namespace ParserBenchmark;

internal static class Measurement
{
    private const string UpstreamTag = "v7.1.2";
    private const string UpstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    private const ulong FnvOffsetBasis = 0xcbf29ce484222325UL;
    private const ulong FnvPrime = 0x100000001b3UL;
    private const ulong MixMultiplier = 0x9e3779b185ebca87UL;

    public static void Run(Options options)
    {
        string vueRoot = options.Required("--vue-root");
        string honoRoot = options.Required("--hono-root");
        string eligiblePath = options.Required("--eligible");
        string coveragePath = options.Required("--coverage");
        string outputPath = options.Required("--output");
        int warmupPasses = options.RequiredInt("--warmup");
        int batchCount = options.RequiredInt("--batches");
        int iterationsPerBatch = options.RequiredInt("--iterations");
        if (warmupPasses < 0 || batchCount < 1 || iterationsPerBatch < 1)
        {
            throw new ArgumentException("Measurement requires non-negative warmup, positive batches, and positive iterations.");
        }

        CoverageInfo coverage = ReadCoverage(coveragePath);
        List<EligibleEntry> eligible = ReadEligible(eligiblePath, coverage);
        PreparedInput[] inputs = LoadInputs(eligible, vueRoot, honoRoot, out long inputBytes);

        ulong checksum = FnvOffsetBasis;
        var warmupTimes = new List<long>(warmupPasses);
        long warmupTotalNs = 0;
        long warmupAllocatedBytes = 0;
        int warmupGen0 = 0;
        int warmupGen1 = 0;
        int warmupGen2 = 0;
        if (inputs.Length > 0 && warmupPasses > 0)
        {
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            int gen0Before = GC.CollectionCount(0);
            int gen1Before = GC.CollectionCount(1);
            int gen2Before = GC.CollectionCount(2);
            for (int pass = 0; pass < warmupPasses; pass++)
            {
                long start = Stopwatch.GetTimestamp();
                checksum = unchecked(checksum * FnvPrime ^ RunParsePass(inputs));
                long elapsedTicks = Stopwatch.GetTimestamp() - start;
                long elapsedNs = TicksToNanoseconds(elapsedTicks);
                warmupTimes.Add(elapsedNs);
                warmupTotalNs += elapsedNs;
            }

            warmupGen0 = GC.CollectionCount(0) - gen0Before;
            warmupGen1 = GC.CollectionCount(1) - gen1Before;
            warmupGen2 = GC.CollectionCount(2) - gen2Before;
            warmupAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        }

        var batches = new List<BatchMetric>(batchCount);
        if (inputs.Length > 0)
        {
            long parsesPerBatch = checked((long)inputs.Length * iterationsPerBatch);
            for (int batch = 1; batch <= batchCount; batch++)
            {
                long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
                int gen0Before = GC.CollectionCount(0);
                int gen1Before = GC.CollectionCount(1);
                int gen2Before = GC.CollectionCount(2);
                long start = Stopwatch.GetTimestamp();
                for (int iteration = 0; iteration < iterationsPerBatch; iteration++)
                {
                    checksum = unchecked(checksum * FnvPrime ^ RunParsePass(inputs));
                }

                long elapsedTicks = Stopwatch.GetTimestamp() - start;
                int gen0After = GC.CollectionCount(0);
                int gen1After = GC.CollectionCount(1);
                int gen2After = GC.CollectionCount(2);
                long allocatedAfter = GC.GetTotalAllocatedBytes(precise: true);
                long elapsedNs = TicksToNanoseconds(elapsedTicks);
                long allocatedBytes = allocatedAfter - allocatedBefore;
                batches.Add(new BatchMetric(
                    batch,
                    elapsedNs,
                    elapsedNs / (double)parsesPerBatch,
                    allocatedBytes,
                    allocatedBytes / (double)parsesPerBatch,
                    gen0After - gen0Before,
                    gen1After - gen1Before,
                    gen2After - gen2Before));
            }
        }

        MedianMetric? medians = inputs.Length == 0
            ? null
            : ComputeMedians(batches, checked(inputs.Length * iterationsPerBatch));

        WriteReport(
            outputPath,
            coverage,
            inputs.Length,
            inputBytes,
            warmupPasses,
            batchCount,
            iterationsPerBatch,
            new WarmupMetric(warmupPasses, warmupTimes, warmupTotalNs, warmupAllocatedBytes, warmupGen0, warmupGen1, warmupGen2),
            batches,
            medians,
            checksum);
    }

    private static CoverageInfo ReadCoverage(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Coverage report must be a JSON object.");
        }

        int manifestInputs = ReadRequiredInt(root, "manifestInputs");
        int comparedInputs = ReadRequiredInt(root, "comparedInputs");
        int matchedInputs = ReadRequiredInt(root, "matchedInputs");
        int mismatchedInputs = ReadRequiredInt(root, "mismatchedInputs");
        int excludedInputs = ReadRequiredInt(root, "excludedInputs");
        int numerator = ReadRequiredInt(root, "coverageNumerator");
        int denominator = ReadRequiredInt(root, "coverageDenominator");
        string coverage = ReadRequiredString(root, "coverage");
        bool fullCoverage = ReadRequiredBool(root, "fullCoverage");
        string scope = ReadRequiredString(root, "measurementScope");
        if (manifestInputs != InputManifest.ExpectedAllInputs ||
            comparedInputs != InputManifest.ExpectedAllInputs ||
            denominator != InputManifest.ExpectedAllInputs ||
            matchedInputs + mismatchedInputs != manifestInputs ||
            excludedInputs != mismatchedInputs ||
            numerator != matchedInputs ||
            fullCoverage != (matchedInputs == manifestInputs) ||
            !string.Equals(coverage, $"{matchedInputs}/{manifestInputs}", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Coverage report is inconsistent with the locked 282-input denominator.");
        }

        return new CoverageInfo(
            manifestInputs,
            comparedInputs,
            matchedInputs,
            mismatchedInputs,
            excludedInputs,
            numerator,
            denominator,
            coverage,
            fullCoverage,
            scope);
    }

    private static List<EligibleEntry> ReadEligible(string path, CoverageInfo coverage)
    {
        var entries = new List<EligibleEntry>(coverage.MatchedInputs);
        var seenIds = new HashSet<int>();
        using var reader = new StreamReader(
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
            {
                throw new InvalidDataException("Eligible list contains an empty line.");
            }

            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            int id = ReadRequiredInt(root, "id");
            string corpus = ReadRequiredString(root, "corpus");
            string relativePath = ReadRequiredString(root, "path");
            string sha256 = ReadRequiredString(root, "sha256");
            if (id < 1 || id > InputManifest.ExpectedAllInputs ||
                corpus is not ("vue" or "hono") ||
                !InputManifest.IsSafeRelativePath(relativePath) ||
                !InputManifest.IsLowerHex64(sha256))
            {
                throw new InvalidDataException($"Eligible entry {id} is invalid.");
            }

            if (!seenIds.Add(id))
            {
                throw new InvalidDataException($"Eligible entry {id} is duplicated.");
            }

            entries.Add(new EligibleEntry(id, corpus, relativePath, sha256));
        }

        if (entries.Count != coverage.MatchedInputs)
        {
            throw new InvalidDataException(
                $"Eligible list has {entries.Count} inputs, coverage reports {coverage.MatchedInputs} matched inputs.");
        }

        return entries;
    }

    private static PreparedInput[] LoadInputs(
        List<EligibleEntry> entries,
        string vueRoot,
        string honoRoot,
        out long inputBytes)
    {
        string vueRootFull = Path.GetFullPath(vueRoot);
        string honoRootFull = Path.GetFullPath(honoRoot);
        var prepared = new PreparedInput[entries.Count];
        inputBytes = 0;
        for (int index = 0; index < entries.Count; index++)
        {
            EligibleEntry entry = entries[index];
            string root = string.Equals(entry.Corpus, "hono", StringComparison.Ordinal) ? honoRootFull : vueRootFull;
            string fullPath = InputManifest.RootedFullPath(root, entry.Path);
            byte[] bytes = File.ReadAllBytes(fullPath);
            string actualHash = InputManifest.ComputeSha256Hex(bytes);
            if (!string.Equals(actualHash, entry.Sha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Eligible input digest mismatch for {entry.Corpus}/{entry.Path}.");
            }

            ScriptKind scriptKind = InputManifest.GetScriptKind(entry.Path);
            if (scriptKind == ScriptKind.Unknown)
            {
                throw new InvalidDataException($"Unsupported script kind for {entry.Corpus}/{entry.Path}.");
            }

            prepared[index] = new PreparedInput(
                InputManifest.CreateParseOptions(entry.Path),
                scriptKind,
                InputManifest.DecodeSource(bytes));
            inputBytes += bytes.Length;
        }

        return prepared;
    }

    private static ulong RunParsePass(PreparedInput[] inputs)
    {
        ulong checksum = FnvOffsetBasis;
        for (int index = 0; index < inputs.Length; index++)
        {
            PreparedInput input = inputs[index];
            SourceFile file = Parser.ParseSourceFile(input.Options, input.Source, input.ScriptKind);
            int statements = file.Statements?.Nodes?.Length ?? 0;
            ulong value = unchecked((ulong)(uint)file.NodeCount * MixMultiplier) ^
                unchecked((ulong)(uint)file.TextCount * 0xc2b2ae3d27d4eb4fUL) ^
                (uint)file.IdentifierCount ^
                (uint)file.End() ^
                (uint)statements;
            checksum ^= value;
            checksum = unchecked(checksum * FnvPrime);
        }

        return checksum;
    }

    private static MedianMetric ComputeMedians(List<BatchMetric> batches, int parsesPerBatch)
    {
        long[] elapsed = new long[batches.Count];
        long[] allocated = new long[batches.Count];
        int[] gen0 = new int[batches.Count];
        int[] gen1 = new int[batches.Count];
        int[] gen2 = new int[batches.Count];
        for (int index = 0; index < batches.Count; index++)
        {
            BatchMetric batch = batches[index];
            elapsed[index] = batch.ElapsedNs;
            allocated[index] = batch.AllocatedBytes;
            gen0[index] = batch.Gen0;
            gen1[index] = batch.Gen1;
            gen2[index] = batch.Gen2;
        }

        double medianElapsed = Median(elapsed);
        double medianAllocated = Median(allocated);
        return new MedianMetric(
            medianElapsed,
            medianElapsed / parsesPerBatch,
            medianAllocated,
            medianAllocated / parsesPerBatch,
            Median(gen0),
            Median(gen1),
            Median(gen2));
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

    private static void WriteReport(
        string path,
        CoverageInfo coverage,
        int eligibleCount,
        long inputBytes,
        int warmupPasses,
        int batchCount,
        int iterationsPerBatch,
        WarmupMetric warmup,
        List<BatchMetric> batches,
        MedianMetric? medians,
        ulong checksum)
    {
        using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("runtime", "dotnet");
        writer.WriteString("runtimeVersion", Environment.Version.ToString());
        writer.WriteString("runtimeDescription", RuntimeInformation.FrameworkDescription);
        writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
        writer.WriteString("upstreamTag", UpstreamTag);
        writer.WriteString("upstreamCommit", UpstreamCommit);

        writer.WriteStartObject("coverage");
        writer.WriteNumber("manifestInputs", coverage.ManifestInputs);
        writer.WriteNumber("comparedInputs", coverage.ComparedInputs);
        writer.WriteNumber("matchedInputs", coverage.MatchedInputs);
        writer.WriteNumber("mismatchedInputs", coverage.MismatchedInputs);
        writer.WriteNumber("excludedInputs", coverage.ExcludedInputs);
        writer.WriteNumber("coverageNumerator", coverage.Numerator);
        writer.WriteNumber("coverageDenominator", coverage.Denominator);
        writer.WriteString("coverage", coverage.Coverage);
        writer.WriteBoolean("fullCoverage", coverage.FullCoverage);
        writer.WriteString("measurementScope", coverage.MeasurementScope);
        writer.WriteEndObject();

        writer.WriteStartObject("config");
        writer.WriteNumber("eligibleInputs", eligibleCount);
        writer.WriteNumber("inputBytes", inputBytes);
        writer.WriteNumber("warmupPasses", warmupPasses);
        writer.WriteNumber("batches", batchCount);
        writer.WriteNumber("iterationsPerBatch", iterationsPerBatch);
        writer.WriteNumber("parsesPerBatch", checked((long)eligibleCount * iterationsPerBatch));
        writer.WriteString("policy", "in-memory parse only; build and I/O excluded; GC enabled; warmup excluded from medians");
        writer.WriteEndObject();

        writer.WriteStartObject("warmup");
        writer.WriteNumber("passes", warmup.Passes);
        writer.WriteStartArray("elapsedNsByPass");
        foreach (long elapsedNs in warmup.ElapsedNsByPass)
        {
            writer.WriteNumberValue(elapsedNs);
        }

        writer.WriteEndArray();
        writer.WriteNumber("totalElapsedNs", warmup.TotalElapsedNs);
        writer.WriteNumber("allocatedBytes", warmup.AllocatedBytes);
        WriteGcObject(writer, "gcCollections", warmup.Gen0, warmup.Gen1, warmup.Gen2);
        writer.WriteBoolean("includedInMedians", false);
        writer.WriteEndObject();

        writer.WriteStartArray("batches");
        foreach (BatchMetric batch in batches)
        {
            writer.WriteStartObject();
            writer.WriteNumber("batch", batch.Batch);
            writer.WriteNumber("elapsedNs", batch.ElapsedNs);
            writer.WriteNumber("nsPerInput", batch.NsPerInput);
            writer.WriteNumber("allocatedBytes", batch.AllocatedBytes);
            writer.WriteNumber("allocatedBytesPerInput", batch.AllocatedBytesPerInput);
            WriteGcObject(writer, "gcCollections", batch.Gen0, batch.Gen1, batch.Gen2);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (medians is not { } medianValues)
        {
            writer.WriteNull("medians");
        }
        else
        {
            writer.WriteStartObject("medians");
            writer.WriteNumber("elapsedNs", medianValues.ElapsedNs);
            writer.WriteNumber("nsPerInput", medianValues.NsPerInput);
            writer.WriteNumber("allocatedBytes", medianValues.AllocatedBytes);
            writer.WriteNumber("allocatedBytesPerInput", medianValues.AllocatedBytesPerInput);
            WriteGcFloatObject(writer, "gcCollections", medianValues.Gen0, medianValues.Gen1, medianValues.Gen2);
            writer.WriteEndObject();
        }

        writer.WriteString("workChecksum", "0x" + checksum.ToString("x16", CultureInfo.InvariantCulture));
        writer.WriteEndObject();
        writer.Flush();
    }

    private static void WriteGcObject(Utf8JsonWriter writer, string propertyName, int gen0, int gen1, int gen2)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("gen0", gen0);
        writer.WriteNumber("gen1", gen1);
        writer.WriteNumber("gen2", gen2);
        writer.WriteEndObject();
    }

    private static void WriteGcFloatObject(Utf8JsonWriter writer, string propertyName, double gen0, double gen1, double gen2)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("gen0", gen0);
        writer.WriteNumber("gen1", gen1);
        writer.WriteNumber("gen2", gen2);
        writer.WriteEndObject();
    }

    private static int ReadRequiredInt(JsonElement element, string propertyName)
    {
        return checked((int)RequireProperty(element, propertyName).GetInt64());
    }

    private static string ReadRequiredString(JsonElement element, string propertyName)
    {
        JsonElement value = RequireProperty(element, propertyName);
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Coverage property '{propertyName}' must be a string.");
        }

        return value.GetString() ?? string.Empty;
    }

    private static bool ReadRequiredBool(JsonElement element, string propertyName)
    {
        JsonElement value = RequireProperty(element, propertyName);
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidDataException($"Coverage property '{propertyName}' must be boolean.");
        }

        return value.GetBoolean();
    }

    private static JsonElement RequireProperty(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            throw new InvalidDataException($"Missing required coverage property '{name}'.");
        }

        return value;
    }

    private sealed class CoverageInfo
    {
        public CoverageInfo(
            int manifestInputs,
            int comparedInputs,
            int matchedInputs,
            int mismatchedInputs,
            int excludedInputs,
            int numerator,
            int denominator,
            string coverage,
            bool fullCoverage,
            string measurementScope)
        {
            ManifestInputs = manifestInputs;
            ComparedInputs = comparedInputs;
            MatchedInputs = matchedInputs;
            MismatchedInputs = mismatchedInputs;
            ExcludedInputs = excludedInputs;
            Numerator = numerator;
            Denominator = denominator;
            Coverage = coverage;
            FullCoverage = fullCoverage;
            MeasurementScope = measurementScope;
        }

        public int ManifestInputs { get; }
        public int ComparedInputs { get; }
        public int MatchedInputs { get; }
        public int MismatchedInputs { get; }
        public int ExcludedInputs { get; }
        public int Numerator { get; }
        public int Denominator { get; }
        public string Coverage { get; }
        public bool FullCoverage { get; }
        public string MeasurementScope { get; }
    }

    private readonly struct EligibleEntry
    {
        public EligibleEntry(int id, string corpus, string path, string sha256)
        {
            Id = id;
            Corpus = corpus;
            Path = path;
            Sha256 = sha256;
        }

        public int Id { get; }
        public string Corpus { get; }
        public string Path { get; }
        public string Sha256 { get; }
    }

    private readonly struct PreparedInput
    {
        public PreparedInput(SourceFileParseOptions options, ScriptKind scriptKind, string source)
        {
            Options = options;
            ScriptKind = scriptKind;
            Source = source;
        }

        public SourceFileParseOptions Options { get; }
        public ScriptKind ScriptKind { get; }
        public string Source { get; }
    }

    private readonly struct WarmupMetric
    {
        public WarmupMetric(int passes, List<long> elapsedNsByPass, long totalElapsedNs, long allocatedBytes, int gen0, int gen1, int gen2)
        {
            Passes = passes;
            ElapsedNsByPass = elapsedNsByPass;
            TotalElapsedNs = totalElapsedNs;
            AllocatedBytes = allocatedBytes;
            Gen0 = gen0;
            Gen1 = gen1;
            Gen2 = gen2;
        }

        public int Passes { get; }
        public List<long> ElapsedNsByPass { get; }
        public long TotalElapsedNs { get; }
        public long AllocatedBytes { get; }
        public int Gen0 { get; }
        public int Gen1 { get; }
        public int Gen2 { get; }
    }

    private readonly struct BatchMetric
    {
        public BatchMetric(
            int batch,
            long elapsedNs,
            double nsPerInput,
            long allocatedBytes,
            double allocatedBytesPerInput,
            int gen0,
            int gen1,
            int gen2)
        {
            Batch = batch;
            ElapsedNs = elapsedNs;
            NsPerInput = nsPerInput;
            AllocatedBytes = allocatedBytes;
            AllocatedBytesPerInput = allocatedBytesPerInput;
            Gen0 = gen0;
            Gen1 = gen1;
            Gen2 = gen2;
        }

        public int Batch { get; }
        public long ElapsedNs { get; }
        public double NsPerInput { get; }
        public long AllocatedBytes { get; }
        public double AllocatedBytesPerInput { get; }
        public int Gen0 { get; }
        public int Gen1 { get; }
        public int Gen2 { get; }
    }

    private readonly struct MedianMetric
    {
        public MedianMetric(
            double elapsedNs,
            double nsPerInput,
            double allocatedBytes,
            double allocatedBytesPerInput,
            double gen0,
            double gen1,
            double gen2)
        {
            ElapsedNs = elapsedNs;
            NsPerInput = nsPerInput;
            AllocatedBytes = allocatedBytes;
            AllocatedBytesPerInput = allocatedBytesPerInput;
            Gen0 = gen0;
            Gen1 = gen1;
            Gen2 = gen2;
        }

        public double ElapsedNs { get; }
        public double NsPerInput { get; }
        public double AllocatedBytes { get; }
        public double AllocatedBytesPerInput { get; }
        public double Gen0 { get; }
        public double Gen1 { get; }
        public double Gen2 { get; }
    }
}
