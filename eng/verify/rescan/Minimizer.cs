// Apache-2.0 modifications: batch delta debugging for minimal scanner mismatch reproductions.

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TypeScriptCS.Rescan.Verify;

internal sealed record MinimizedMismatch(
    Mismatch Original,
    ProbeCase Case,
    ProbeResult Go,
    ProbeResult CSharp);

internal sealed class OracleEvaluator
{
    private readonly string _goExecutable;
    private readonly string _csharpProbe;
    private readonly string _workDirectory;
    private int _batchNumber;

    internal OracleEvaluator(string goExecutable, string csharpProbe, string workDirectory)
    {
        _goExecutable = goExecutable;
        _csharpProbe = csharpProbe;
        _workDirectory = workDirectory;
        Directory.CreateDirectory(_workDirectory);
    }

    internal async Task<(List<ProbeResult> Go, List<ProbeResult> CSharp)> EvaluatePairAsync(
        IReadOnlyList<ProbeCase> cases)
    {
        int batch = _batchNumber++;
        string inputPath = Path.Combine(_workDirectory, $"input-{batch.ToString(CultureInfo.InvariantCulture)}.json");
        string goOutputPath = Path.Combine(_workDirectory, $"go-{batch.ToString(CultureInfo.InvariantCulture)}.json");
        string csharpOutputPath = Path.Combine(_workDirectory, $"cs-{batch.ToString(CultureInfo.InvariantCulture)}.json");
        File.WriteAllText(inputPath, JsonSerializer.Serialize(cases, Protocol.JsonOptions));

        Task<ProcessOutput> goTask = ProcessRunner.RunAsync(
            _goExecutable,
            [inputPath, goOutputPath],
            _workDirectory,
            timeoutSeconds: 30);
        Task<ProcessOutput> csharpTask = ProcessRunner.RunAsync(
            "dotnet",
            [_csharpProbe, inputPath, csharpOutputPath],
            _workDirectory,
            new Dictionary<string, string>
            {
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            },
            timeoutSeconds: 30);
        await Task.WhenAll(goTask, csharpTask);

        ProcessOutput goProcess = await goTask;
        if (goProcess.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("Go probe", goProcess));
        }
        ProcessOutput csharpProcess = await csharpTask;
        if (csharpProcess.ExitCode != 0)
        {
            throw new InvalidOperationException(ProcessRunner.FormatFailure("C# probe", csharpProcess));
        }

        List<ProbeResult>? goResults = JsonSerializer.Deserialize<List<ProbeResult>>(
            File.ReadAllText(goOutputPath),
            Protocol.JsonOptions);
        List<ProbeResult>? csharpResults = JsonSerializer.Deserialize<List<ProbeResult>>(
            File.ReadAllText(csharpOutputPath),
            Protocol.JsonOptions);
        if (goResults is null || csharpResults is null ||
            goResults.Count != cases.Count || csharpResults.Count != cases.Count)
        {
            throw new InvalidDataException("Probe result counts did not match the candidate count.");
        }
        return (goResults, csharpResults);
    }
}

internal static class Minimizer
{
    internal static async Task<MinimizedMismatch> MinimizeAsync(Mismatch mismatch, OracleEvaluator evaluator)
    {
        ProbeCase current = mismatch.Case.With(name: "minimized");

        async Task<int?> FirstMatchingCandidateAsync(IReadOnlyList<ProbeCase> candidates)
        {
            if (candidates.Count == 0)
            {
                return null;
            }
            (List<ProbeResult> go, List<ProbeResult> csharp) =
                await evaluator.EvaluatePairAsync(candidates);
            for (int index = 0; index < candidates.Count; index++)
            {
                if (Protocol.SameFailureKind(go[index], csharp[index], mismatch.Go, mismatch.CSharp))
                {
                    return index;
                }
            }
            return null;
        }

        for (int cycle = 0; cycle < 4; cycle++)
        {
            string startingText = current.Text;
            int startingPrescans = current.Prescans;
            int startingOffset = current.ValueOffset;

            List<string> units = SplitRunes(current.Text);
            if (units.Count > 1 && string.Concat(units) == current.Text)
            {
                int granularity = 2;
                while (units.Count >= 2)
                {
                    granularity = Math.Min(granularity, units.Count);
                    int chunkSize = (units.Count + granularity - 1) / granularity;
                    var candidateUnits = new List<List<string>>();
                    var candidates = new List<ProbeCase>();
                    for (int start = 0; start < units.Count; start += chunkSize)
                    {
                        int end = Math.Min(start + chunkSize, units.Count);
                        var reduced = new List<string>(units.Count - (end - start));
                        reduced.AddRange(units.Take(start));
                        reduced.AddRange(units.Skip(end));
                        if (reduced.Count == units.Count)
                        {
                            continue;
                        }
                        candidateUnits.Add(reduced);
                        candidates.Add(current.With(text: string.Concat(reduced)));
                    }

                    int? hit = await FirstMatchingCandidateAsync(candidates);
                    if (hit is int candidateIndex)
                    {
                        units = candidateUnits[candidateIndex];
                        current = current.With(text: string.Concat(units));
                        granularity = Math.Max(2, granularity - 1);
                        continue;
                    }

                    if (granularity >= units.Count)
                    {
                        break;
                    }
                    granularity = Math.Min(units.Count, granularity * 2);
                }
            }

            if (current.Prescans > 0)
            {
                var candidates = new List<ProbeCase>();
                for (int prescans = 0; prescans < current.Prescans; prescans++)
                {
                    candidates.Add(current.With(prescans: prescans));
                }
                int? hit = await FirstMatchingCandidateAsync(candidates);
                if (hit is int prescanIndex)
                {
                    current = candidates[prescanIndex];
                }
            }

            if (string.Equals(current.Mode, "offset", StringComparison.Ordinal))
            {
                int byteLength = Encoding.UTF8.GetByteCount(current.Text);
                var offsets = new SortedSet<int>();
                offsets.Add(-1);
                for (int offset = 0; offset <= Math.Min(byteLength + 3, 64); offset++)
                {
                    offsets.Add(offset);
                }
                offsets.Add(current.ValueOffset / 2);
                offsets.Add(current.ValueOffset - 1);
                offsets.Add(current.ValueOffset + 1);
                offsets.Remove(current.ValueOffset);
                var orderedOffsets = offsets
                    .OrderBy(static value => Math.Abs((long)value))
                    .ThenBy(static value => value)
                    .ToList();
                var candidates = orderedOffsets
                    .Select(offset => current.With(valueOffset: offset))
                    .ToList();
                int? hit = await FirstMatchingCandidateAsync(candidates);
                if (hit is int offsetIndex)
                {
                    current = candidates[offsetIndex];
                }
            }

            if (current.Text == startingText &&
                current.Prescans == startingPrescans &&
                current.ValueOffset == startingOffset)
            {
                break;
            }
        }

        (List<ProbeResult> finalGo, List<ProbeResult> finalCSharp) =
            await evaluator.EvaluatePairAsync([current]);
        if (!Protocol.SameFailureKind(finalGo[0], finalCSharp[0], mismatch.Go, mismatch.CSharp))
        {
            // The original always satisfies the predicate; this guard protects against a probe crash.
            current = mismatch.Case.With(name: "minimized");
            finalGo = [mismatch.Go];
            finalCSharp = [mismatch.CSharp];
        }
        return new MinimizedMismatch(mismatch, current, finalGo[0], finalCSharp[0]);
    }

    private static List<string> SplitRunes(string text)
    {
        var units = new List<string>();
        foreach (Rune rune in text.EnumerateRunes())
        {
            units.Add(rune.ToString());
        }
        return units;
    }
}
