// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: original C# steady-state profiling mode for the
// real ProgramGraph load and Checker.Program full-graph bind path. This
// diagnostic mode never replaces the official workload-verified measurement.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using TypeScriptCS.Ast;
using CheckerProgram = TypeScriptCS.Checker.Program;

namespace ProjectBenchmark;

internal sealed record ProfileAudit(
    long ElapsedNs,
    long AllocatedBytes,
    int PhysicalFiles,
    long AstNodeCount,
    long SymbolCount,
    string WorkloadDigest);

internal sealed record ProfileSample(
    int Iteration,
    LoadMetric Load,
    BindMetric Bind,
    TotalMetric Total,
    long SymbolCount);

internal static partial class ProjectMeasurement
{
    public static void RunProfile(Options options)
    {
        string corpus = options.Required("--corpus");
        string root = options.Required("--root");
        string expectedPath = options.Required("--expected");
        string output = options.Required("--output");
        int warmupPasses = options.RequiredInt("--warmup");
        int iterations = options.RequiredInt("--iterations");
        ValidateProfileArguments(corpus, warmupPasses, iterations);

        ResourceLimits limits = ResourceLimit.Apply();
        WorkloadSummary expected = ReadExpectedWorkload(expectedPath, corpus);

        LoadedProject project = ProjectWorkload.Load(root);
        SourceFile[] files = project.Graph.SourceFiles;
        var bindingProgram = new CheckerProgram(project.Graph);
        bindingProgram.BindSourceFiles();
        long auditAllocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        long auditStart = Stopwatch.GetTimestamp();
        WorkloadAnalysis analysis = ProjectWorkload.Analyze(
            corpus,
            project,
            files,
            requireBound: true);
        long auditEnd = Stopwatch.GetTimestamp();
        long auditAllocated = GC.GetTotalAllocatedBytes(precise: true) - auditAllocatedBefore;
        if (analysis.Summary != expected)
        {
            throw new InvalidDataException(
                $"Preflight workload mismatch: expected {expected.WorkloadDigest}, got {analysis.Summary.WorkloadDigest}.");
        }

        var audit = new ProfileAudit(
            TicksToNanoseconds(auditEnd - auditStart),
            auditAllocated,
            analysis.Summary.PhysicalFiles,
            analysis.Summary.NodeCount,
            analysis.Summary.SymbolCount,
            analysis.Summary.WorkloadDigest);

        for (int pass = 0; pass < warmupPasses; pass++)
        {
            WarmLoadBind(root);
        }

        DateTime profileWindowStartUtc = DateTime.UtcNow;
        var samples = new List<ProfileSample>(iterations);
        for (int iteration = 1; iteration <= iterations; iteration++)
        {
            ProfilePassResult pass = RunProfilePass(root);
            samples.Add(new ProfileSample(
                iteration,
                pass.Load,
                pass.Bind,
                pass.Total,
                pass.SymbolCount));
        }
        DateTime profileWindowEndUtc = DateTime.UtcNow;

        WriteProfileReport(
            output,
            limits,
            corpus,
            audit,
            warmupPasses,
            iterations,
            profileWindowStartUtc,
            profileWindowEndUtc,
            samples,
            expected);
    }

    private static void WarmLoadBind(string root)
    {
        LoadedProject project = ProjectWorkload.Load(root);
        SourceFile[] files = project.Graph.SourceFiles;
        var bindingProgram = new CheckerProgram(project.Graph);
        bindingProgram.BindSourceFiles();
        VerifyBound(project, files);
    }

    private static ProfilePassResult RunProfilePass(string root)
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

        long symbolCount = VerifyBound(project, files);
        long loadNs = TicksToNanoseconds(loadEnd - loadStart);
        long bindNs = TicksToNanoseconds(bindEnd - bindStart);
        return new ProfilePassResult(
            new LoadMetric(loadNs, loadAllocated, files.Length),
            new BindMetric(bindNs, bindAllocated, files.Length, files.Length),
            new TotalMetric(
                loadNs + bindNs,
                loadAllocated + bindAllocated,
                files.Length,
                files.Length),
            symbolCount);
    }

    private static long VerifyBound(LoadedProject project, SourceFile[] files)
    {
        int boundFiles = 0;
        long symbolCount = 0;
        foreach (SourceFile file in files)
        {
            if (!file.IsBound())
            {
                throw new InvalidOperationException(
                    "Source file was not bound: " + ProjectWorkload.Normalize(file.FileName.AsString(), project.RootText));
            }

            boundFiles++;
            symbolCount += file.SymbolCount;
        }

        if (boundFiles != project.Graph.Files.Length)
        {
            throw new InvalidOperationException(
                $"Bound {boundFiles} of {project.Graph.Files.Length} files.");
        }

        return symbolCount;
    }

    private static void WriteProfileReport(
        string path,
        ResourceLimits limits,
        string corpus,
        ProfileAudit audit,
        int warmupPasses,
        int iterations,
        DateTime profileWindowStartUtc,
        DateTime profileWindowEndUtc,
        List<ProfileSample> samples,
        WorkloadSummary workload)
    {
        using FileStream output = OpenReport(path);
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ProjectWorkload.SchemaVersion);
            writer.WriteString("runtime", "csharp");
            writer.WriteString("runtimeVersion", RuntimeInformation.FrameworkDescription);
            writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());
            WriteResourceLimits(writer, "resourceLimits", limits);
            writer.WriteString("corpus", corpus);
            writer.WriteBoolean("preflightWorkloadVerified", true);
            writer.WriteStartObject("verificationAudit");
            writer.WriteNumber("elapsedNs", audit.ElapsedNs);
            writer.WriteNumber("allocatedBytes", audit.AllocatedBytes);
            writer.WriteNumber("physicalFiles", audit.PhysicalFiles);
            writer.WriteNumber("astNodeCount", audit.AstNodeCount);
            writer.WriteNumber("symbolCount", audit.SymbolCount);
            writer.WriteString("workloadDigest", audit.WorkloadDigest);
            writer.WriteEndObject();
            writer.WriteNumber("warmupPasses", warmupPasses);
            writer.WriteNumber("iterations", iterations);
            writer.WriteString(
                "profileWindowStartUtc",
                profileWindowStartUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString(
                "profileWindowEndUtc",
                profileWindowEndUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString(
                "profileScope",
                "Steady-state real project load plus full-graph bind only; the preflight workload audit runs once before warmup, and warmup/profile passes skip workload hashing and AST traversal");
            writer.WriteStartArray("samples");
            foreach (ProfileSample sample in samples)
            {
                writer.WriteStartObject();
                writer.WriteNumber("iteration", sample.Iteration);
                WriteLoadMetric(writer, "load", sample.Load);
                WriteBindMetric(writer, "bind", sample.Bind);
                WriteTotalMetric(writer, "total", sample.Total);
                writer.WriteNumber("symbolCount", sample.SymbolCount);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteWorkload(writer, "workload", workload);
            writer.WriteEndObject();
        }

        output.WriteByte((byte)'\n');
    }

    private static void ValidateProfileArguments(string corpus, int warmupPasses, int iterations)
    {
        if (corpus is not ("vue" or "hono"))
        {
            throw new ArgumentException($"Unsupported corpus label '{corpus}'.");
        }

        if (warmupPasses < 1 || iterations < 1)
        {
            throw new ArgumentException("Profiling requires positive --warmup and --iterations.");
        }
    }

    private sealed record ProfilePassResult(
        LoadMetric Load,
        BindMetric Bind,
        TotalMetric Total,
        long SymbolCount);
}
