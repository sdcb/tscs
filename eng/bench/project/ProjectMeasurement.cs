// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/binder/binder.go, and
// .reference/TypeScript/tsc/internal/tsoptions/commandLineParser.go.
// Apache-2.0 modifications: original C# verification and measurement harness
// around ProgramGraphLoader.LoadFromConfigFile and Checker.Program.BindSourceFiles.
// The runtime GC remains enabled and is never forced or disabled.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using CheckerProgram = TypeScriptCS.Checker.Program;

namespace ProjectBenchmark;

internal sealed record LoadMetric(long ElapsedNs, long AllocatedBytes, int FileCount);

internal sealed record BindMetric(
    long ElapsedNs,
    long AllocatedBytes,
    int FileCount,
    int BoundFileCount);

internal sealed record TotalMetric(
    long ElapsedNs,
    long AllocatedBytes,
    int FileCount,
    int BoundFileCount);

internal sealed record WarmupReport(
    int Passes,
    LoadMetric Load,
    BindMetric Bind,
    TotalMetric Total,
    string WorkloadDigest);

internal sealed record VerifyReport(
    int SchemaVersion,
    string Runtime,
    string RuntimeVersion,
    string Architecture,
    ResourceLimits ResourceLimits,
    bool Ok,
    string Corpus,
    WorkloadSummary Workload,
    long ParserFactoryNodeCount,
    string[] PhysicalFiles);

internal sealed record MeasureReport(
    int SchemaVersion,
    string Runtime,
    string RuntimeVersion,
    string Architecture,
    ResourceLimits ResourceLimits,
    string Corpus,
    bool ExpectedWorkloadVerified,
    WarmupReport Warmup,
    LoadMetric Load,
    BindMetric Bind,
    TotalMetric Total,
    WorkloadSummary Workload,
    long ParserFactoryNodeCount);

internal static partial class ProjectMeasurement
{
    public static void RunVerify(Options options)
    {
        string corpus = options.Required("--corpus");
        string root = options.Required("--root");
        string output = options.Required("--output");
        ValidateCorpus(corpus);

        ResourceLimits limits = ResourceLimit.Apply();
        LoadedProject project = ProjectWorkload.Load(root);
        SourceFile[] files = project.Graph.SourceFiles;
        var bindingProgram = new CheckerProgram(project.Graph);
        bindingProgram.BindSourceFiles();
        WorkloadAnalysis analysis = ProjectWorkload.Analyze(
            corpus,
            project,
            files,
            requireBound: true);

        var report = new VerifyReport(
            ProjectWorkload.SchemaVersion,
            "csharp",
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            limits,
            Ok: true,
            corpus,
            analysis.Summary,
            analysis.ParserFactoryNodeCount,
            analysis.PhysicalFiles);
        WriteVerifyReport(output, report);
    }

    public static void RunMeasure(Options options)
    {
        string corpus = options.Required("--corpus");
        string root = options.Required("--root");
        string expectedPath = options.Required("--expected");
        string output = options.Required("--output");
        int warmupPasses = options.RequiredInt("--warmup");
        ValidateCorpus(corpus);
        if (warmupPasses < 1)
        {
            throw new ArgumentException(
                "Measurement requires positive --warmup so workload equivalence is verified before timing.");
        }

        ResourceLimits limits = ResourceLimit.Apply();
        WorkloadSummary expected = ReadExpectedWorkload(expectedPath, corpus);
        ValidatePass(corpus, root, expected);

        long warmupLoadNs = 0;
        long warmupLoadAllocated = 0;
        long warmupBindNs = 0;
        long warmupBindAllocated = 0;
        long warmupTotalNs = 0;
        long warmupTotalAllocated = 0;
        int warmupFiles = expected.Files;
        int warmupBoundFiles = expected.BoundFiles;
        for (int passIndex = 0; passIndex < warmupPasses; passIndex++)
        {
            PassResult result = RunPass(corpus, root);
            if (result.Summary != expected)
            {
                throw new InvalidDataException(
                    $"Warmup workload mismatch: expected {expected.WorkloadDigest}, got {result.Summary.WorkloadDigest}.");
            }

            warmupLoadNs += result.Load.ElapsedNs;
            warmupLoadAllocated += result.Load.AllocatedBytes;
            warmupBindNs += result.Bind.ElapsedNs;
            warmupBindAllocated += result.Bind.AllocatedBytes;
            warmupTotalNs += result.Total.ElapsedNs;
            warmupTotalAllocated += result.Total.AllocatedBytes;
            warmupFiles = result.Total.FileCount;
            warmupBoundFiles = result.Total.BoundFileCount;
        }

        var warmup = new WarmupReport(
            warmupPasses,
            new LoadMetric(warmupLoadNs, warmupLoadAllocated, warmupFiles),
            new BindMetric(warmupBindNs, warmupBindAllocated, warmupFiles, warmupBoundFiles),
            new TotalMetric(warmupTotalNs, warmupTotalAllocated, warmupFiles, warmupBoundFiles),
            expected.WorkloadDigest);

        PassResult measured = RunPass(corpus, root);
        if (measured.Summary != expected)
        {
            throw new InvalidDataException(
                $"Measured workload mismatch: expected {expected.WorkloadDigest}, got {measured.Summary.WorkloadDigest}.");
        }

        var report = new MeasureReport(
            ProjectWorkload.SchemaVersion,
            "csharp",
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            limits,
            corpus,
            ExpectedWorkloadVerified: true,
            warmup,
            measured.Load,
            measured.Bind,
            measured.Total,
            measured.Summary,
            measured.ParserFactoryNodeCount);
        WriteMeasureReport(output, report);
    }

    private static PassResult RunPass(string corpus, string root)
    {
        long loadAllocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        long loadStart = Stopwatch.GetTimestamp();
        LoadedProject project = ProjectWorkload.Load(root);
        long loadEnd = Stopwatch.GetTimestamp();
        long loadAllocated = GC.GetTotalAllocatedBytes(precise: true) - loadAllocatedBefore;

        SourceFile[] files = project.Graph.SourceFiles;
        var bindingProgram = new CheckerProgram(project.Graph);
        long bindAllocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        long bindStart = Stopwatch.GetTimestamp();
        bindingProgram.BindSourceFiles();
        long bindEnd = Stopwatch.GetTimestamp();
        long bindAllocated = GC.GetTotalAllocatedBytes(precise: true) - bindAllocatedBefore;

        WorkloadAnalysis analysis = ProjectWorkload.Analyze(
            corpus,
            project,
            files,
            requireBound: true);
        long loadNs = TicksToNanoseconds(loadEnd - loadStart);
        long bindNs = TicksToNanoseconds(bindEnd - bindStart);
        return new PassResult(
            new LoadMetric(loadNs, loadAllocated, analysis.Summary.Files),
            new BindMetric(bindNs, bindAllocated, analysis.Summary.Files, analysis.Summary.BoundFiles),
            new TotalMetric(
                loadNs + bindNs,
                loadAllocated + bindAllocated,
                analysis.Summary.Files,
                analysis.Summary.BoundFiles),
            analysis.Summary,
            analysis.ParserFactoryNodeCount);
    }

    private static void ValidatePass(string corpus, string root, WorkloadSummary expected)
    {
        LoadedProject project = ProjectWorkload.Load(root);
        SourceFile[] files = project.Graph.SourceFiles;
        var bindingProgram = new CheckerProgram(project.Graph);
        bindingProgram.BindSourceFiles();
        WorkloadAnalysis analysis = ProjectWorkload.Analyze(
            corpus,
            project,
            files,
            requireBound: true);
        if (analysis.Summary != expected)
        {
            throw new InvalidDataException(
                $"Preflight workload mismatch before timing: expected {expected.WorkloadDigest}, got {analysis.Summary.WorkloadDigest}.");
        }
    }

    internal static WorkloadSummary ReadExpectedWorkload(string path, string corpus)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Expected workload must be a JSON object.");
        }

        var expected = new WorkloadSummary(
            ReadRequiredInt(root, "schemaVersion"),
            ReadRequiredString(root, "corpus"),
            ReadRequiredInt(root, "files"),
            ReadRequiredInt(root, "physicalFiles"),
            ReadRequiredInt(root, "bundledFiles"),
            ReadRequiredInt(root, "libFiles"),
            ReadRequiredInt(root, "moduleResolutions"),
            ReadRequiredInt(root, "typeResolutions"),
            ReadRequiredInt(root, "configDiagnostics"),
            ReadRequiredInt(root, "parseDiagnostics"),
            ReadRequiredLong(root, "nodeCount"),
            ReadRequiredLong(root, "textCount"),
            ReadRequiredLong(root, "identifierCount"),
            ReadRequiredLong(root, "inputTextBytes"),
            ReadRequiredString(root, "graphDigest"),
            ReadRequiredInt(root, "boundFiles"),
            ReadRequiredLong(root, "symbolCount"),
            ReadRequiredInt(root, "bindDiagnostics"),
            ReadRequiredString(root, "bindDigest"),
            ReadRequiredString(root, "workloadDigest"));
        if (expected.SchemaVersion != ProjectWorkload.SchemaVersion ||
            !string.Equals(expected.Corpus, corpus, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected workload does not describe {corpus} schema {ProjectWorkload.SchemaVersion}.");
        }

        return expected;
    }

    private static void WriteVerifyReport(string path, VerifyReport report)
    {
        using FileStream output = OpenReport(path);
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", report.SchemaVersion);
            writer.WriteString("runtime", report.Runtime);
            writer.WriteString("runtimeVersion", report.RuntimeVersion);
            writer.WriteString("architecture", report.Architecture);
            WriteResourceLimits(writer, "resourceLimits", report.ResourceLimits);
            writer.WriteBoolean("ok", report.Ok);
            writer.WriteString("corpus", report.Corpus);
            WriteWorkload(writer, "workload", report.Workload);
            writer.WriteNumber("parserFactoryNodeCount", report.ParserFactoryNodeCount);
            writer.WriteStartArray("physicalFiles");
            foreach (string file in report.PhysicalFiles)
            {
                writer.WriteStringValue(file);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        output.WriteByte((byte)'\n');
    }

    private static void WriteMeasureReport(string path, MeasureReport report)
    {
        using FileStream output = OpenReport(path);
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", report.SchemaVersion);
            writer.WriteString("runtime", report.Runtime);
            writer.WriteString("runtimeVersion", report.RuntimeVersion);
            writer.WriteString("architecture", report.Architecture);
            WriteResourceLimits(writer, "resourceLimits", report.ResourceLimits);
            writer.WriteString("corpus", report.Corpus);
            writer.WriteBoolean("expectedWorkloadVerified", report.ExpectedWorkloadVerified);
            writer.WriteStartObject("warmup");
            writer.WriteNumber("passes", report.Warmup.Passes);
            WriteLoadMetric(writer, "load", report.Warmup.Load);
            WriteBindMetric(writer, "bind", report.Warmup.Bind);
            WriteTotalMetric(writer, "total", report.Warmup.Total);
            writer.WriteString("workloadDigest", report.Warmup.WorkloadDigest);
            writer.WriteEndObject();
            WriteLoadMetric(writer, "load", report.Load);
            WriteBindMetric(writer, "bind", report.Bind);
            WriteTotalMetric(writer, "total", report.Total);
            WriteWorkload(writer, "workload", report.Workload);
            writer.WriteNumber("parserFactoryNodeCount", report.ParserFactoryNodeCount);
            writer.WriteEndObject();
        }

        output.WriteByte((byte)'\n');
    }

    internal static FileStream OpenReport(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);
    }

    internal static void WriteResourceLimits(Utf8JsonWriter writer, string propertyName, ResourceLimits limits)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("maxCores", limits.MaxCores);
        writer.WriteBoolean("enforced", limits.Enforced);
        writer.WriteNumber("effectiveProcessors", limits.EffectiveProcessors);
        writer.WriteString("affinityMask", limits.AffinityMask);
        writer.WriteEndObject();
    }

    internal static void WriteWorkload(Utf8JsonWriter writer, string propertyName, WorkloadSummary workload)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("schemaVersion", workload.SchemaVersion);
        writer.WriteString("corpus", workload.Corpus);
        writer.WriteNumber("files", workload.Files);
        writer.WriteNumber("physicalFiles", workload.PhysicalFiles);
        writer.WriteNumber("bundledFiles", workload.BundledFiles);
        writer.WriteNumber("libFiles", workload.LibFiles);
        writer.WriteNumber("moduleResolutions", workload.ModuleResolutions);
        writer.WriteNumber("typeResolutions", workload.TypeResolutions);
        writer.WriteNumber("configDiagnostics", workload.ConfigDiagnostics);
        writer.WriteNumber("parseDiagnostics", workload.ParseDiagnostics);
        writer.WriteNumber("nodeCount", workload.NodeCount);
        writer.WriteNumber("textCount", workload.TextCount);
        writer.WriteNumber("identifierCount", workload.IdentifierCount);
        writer.WriteNumber("inputTextBytes", workload.InputTextBytes);
        writer.WriteString("graphDigest", workload.GraphDigest);
        writer.WriteNumber("boundFiles", workload.BoundFiles);
        writer.WriteNumber("symbolCount", workload.SymbolCount);
        writer.WriteNumber("bindDiagnostics", workload.BindDiagnostics);
        writer.WriteString("bindDigest", workload.BindDigest);
        writer.WriteString("workloadDigest", workload.WorkloadDigest);
        writer.WriteEndObject();
    }

    internal static void WriteLoadMetric(Utf8JsonWriter writer, string propertyName, LoadMetric metric)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("elapsedNs", metric.ElapsedNs);
        writer.WriteNumber("allocatedBytes", metric.AllocatedBytes);
        writer.WriteNumber("fileCount", metric.FileCount);
        writer.WriteEndObject();
    }

    internal static void WriteBindMetric(Utf8JsonWriter writer, string propertyName, BindMetric metric)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("elapsedNs", metric.ElapsedNs);
        writer.WriteNumber("allocatedBytes", metric.AllocatedBytes);
        writer.WriteNumber("fileCount", metric.FileCount);
        writer.WriteNumber("boundFileCount", metric.BoundFileCount);
        writer.WriteEndObject();
    }

    internal static void WriteTotalMetric(Utf8JsonWriter writer, string propertyName, TotalMetric metric)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteNumber("elapsedNs", metric.ElapsedNs);
        writer.WriteNumber("allocatedBytes", metric.AllocatedBytes);
        writer.WriteNumber("fileCount", metric.FileCount);
        writer.WriteNumber("boundFileCount", metric.BoundFileCount);
        writer.WriteEndObject();
    }

    private static JsonElement RequireProperty(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement value))
        {
            throw new InvalidDataException($"Expected workload is missing property '{propertyName}'.");
        }

        return value;
    }

    private static int ReadRequiredInt(JsonElement element, string propertyName)
    {
        return RequireProperty(element, propertyName).GetInt32();
    }

    private static long ReadRequiredLong(JsonElement element, string propertyName)
    {
        return RequireProperty(element, propertyName).GetInt64();
    }

    private static string ReadRequiredString(JsonElement element, string propertyName)
    {
        JsonElement value = RequireProperty(element, propertyName);
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Expected workload property '{propertyName}' must be a string.");
        }

        return value.GetString() ?? string.Empty;
    }

    internal static long TicksToNanoseconds(long ticks)
    {
        return (long)(ticks * (1_000_000_000.0 / Stopwatch.Frequency));
    }

    private static void ValidateCorpus(string corpus)
    {
        if (corpus is not ("vue" or "hono"))
        {
            throw new ArgumentException($"Unsupported corpus label '{corpus}'.");
        }
    }

    private sealed record PassResult(
        LoadMetric Load,
        BindMetric Bind,
        TotalMetric Total,
        WorkloadSummary Summary,
        long ParserFactoryNodeCount);
}
