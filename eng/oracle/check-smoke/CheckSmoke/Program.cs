// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: strict single-file semantic diagnostic smoke measurement
// over the public SourceChecker and the independently built Go Program oracle.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Checking;

namespace TypeScriptCS.CheckSmoke;

internal enum SmokeSuite
{
    Full,
    Baseline,
    Expanded,
}

internal sealed record SmokeCase(string Category, string Id, string Source, bool ExpectErrors, bool Baseline)
{
    public string Key => Category + "/" + Id;
}

internal sealed record GoRequest(string Id, string Source);

internal sealed record GoRelatedDiagnostic(
    int Code,
    int Category,
    int Pos,
    int End,
    string Message);

internal sealed record GoDiagnostic(
    int Code,
    int Category,
    int Pos,
    int End,
    string Message,
    GoRelatedDiagnostic[] Related);

internal sealed record GoResponse(
    string Id,
    string Status,
    GoDiagnostic[] Diagnostics,
    string Error);

internal sealed record RelatedDiagnosticSnapshot(
    int? Code,
    int Category,
    int Pos,
    int End,
    string Message);

internal sealed record DiagnosticSnapshot(
    int? Code,
    int Category,
    int Pos,
    int End,
    string Message,
    RelatedDiagnosticSnapshot[] Related);

internal sealed record CSharpSnapshot(string Status, DiagnosticSnapshot[] Diagnostics);

internal sealed record GoSnapshot(string Status, DiagnosticSnapshot[] Diagnostics, string Error);

internal sealed record SourceExceptionSnapshot(
    string Name,
    string Type,
    string Message,
    string FirstStackFrame);

internal sealed record CaseResult(
    SmokeCase Case,
    string Classification,
    string? WrongKind,
    string Reason,
    CSharpSnapshot CSharp,
    GoSnapshot Go,
    SourceExceptionSnapshot? SourceException = null)
{
    public string GapKind => Classification switch
    {
        "passed" => "passed",
        "unsupported" => "unsupported",
        "goDifference" => "unexpected_failure",
        "sourceCheckerException" => "unexpected_failure",
        "wrongResult" when WrongKind == "false_success" => "missed_detection",
        "wrongResult" when WrongKind == "diagnostic_mismatch" => "diagnostic_mismatch",
        "wrongResult" when WrongKind == "false_error" => "false_error",
        "wrongResult" when WrongKind == "wrong_status" => "wrong_status",
        _ => "unknown",
    };
}

internal sealed record ResultSummary(
    int Total,
    int Passed,
    int Unsupported,
    int WrongResults,
    int GoDifferences,
    int FalseSuccesses,
    int DiagnosticMismatches,
    int FalseErrors,
    int WrongStatuses,
    int SourceCheckerExceptions)
{
    public int MissedDetections => FalseSuccesses;

    public int UnexpectedFailures => GoDifferences + SourceCheckerExceptions;

    public int Gaps => Total - Passed;

    public double PassRate => Total == 0 ? 0.0 : (double)Passed / Total;
}

internal sealed record CategorySummary(
    string Category,
    int Total,
    int ValidCases,
    int ErrorCases,
    int Passed,
    int Unsupported,
    int MissedDetections,
    int DiagnosticMismatches,
    int FalseErrors,
    int WrongStatuses,
    int SourceCheckerExceptions,
    int UnexpectedFailures,
    int Gaps,
    double PassRate);

internal sealed record GapKindSummary(string GapKind, int Count);

internal static class Program
{
    private const string SourceFileName = "/__checksmoke__/src/main.ts";
    private const int GoProbeTimeoutSeconds = 120;
    private const int BaselineCaseCount = 69;

    private static readonly string[] CategoryOrder =
    [
        "assignment",
        "undeclared-name",
        "annotation",
        "inference",
        "call",
        "branch",
        "type",
        "function",
        "expression",
        "generic",
        "control-flow",
        "module",
        "class",
        "error-combinations",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            (string goProbePath, string? reportPath, SmokeSuite suite) = ParseArguments(args);
            SmokeCase[] cases = BuildCases(suite);
            ValidateCases(cases, suite);

            GoResponse[] goResponses = await RunGoProbeAsync(goProbePath, cases);
            if (goResponses.Length != cases.Length)
            {
                throw new InvalidDataException(
                    FormattableString.Invariant(
                        $"Go probe returned {goResponses.Length} responses for {cases.Length} cases."));
            }

            var results = new List<CaseResult>(cases.Length);
            for (int index = 0; index < cases.Length; index++)
            {
                SmokeCase item = cases[index];
                GoResponse response = goResponses[index];
                if (!string.Equals(item.Key, response.Id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go probe response order mismatch at index {index.ToString(CultureInfo.InvariantCulture)}: " +
                        $"expected '{item.Key}', received '{response.Id}'.");
                }

                CSharpSnapshot csharp;
                SourceExceptionSnapshot? sourceException = null;
                try
                {
                    csharp = RunSourceChecker(item);
                }
                catch (Exception exception)
                {
                    sourceException = CaptureSourceException(item, exception);
                    csharp = new CSharpSnapshot("exception", []);
                }

                GoSnapshot go = ConvertGoResponse(response);
                results.Add(sourceException is null
                    ? Classify(item, csharp, go)
                    : ClassifySourceException(item, csharp, go, sourceException));
            }

            ResultSummary summary = Summarize(results);
            CategorySummary[] categories = SummarizeCategories(results);
            GapKindSummary[] gapKinds = RankGapKinds(results);
            CategorySummary[] gapRanking = RankCategories(categories);

            PrintResults(results, summary, categories, gapKinds, gapRanking, suite);
            if (reportPath is not null)
            {
                WriteReport(
                    reportPath,
                    suite,
                    results,
                    summary,
                    categories,
                    gapKinds,
                    gapRanking);
            }

            bool allPassed = summary.Passed == summary.Total &&
                summary.Unsupported == 0 &&
                summary.WrongResults == 0 &&
                summary.UnexpectedFailures == 0;
            return allPassed ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("check-smoke: " + exception);
            return 2;
        }
    }

    private static (string GoProbePath, string? ReportPath, SmokeSuite Suite) ParseArguments(string[] args)
    {
        string? goProbePath = null;
        string? reportPath = null;
        SmokeSuite? suite = null;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--go-probe" && index + 1 < args.Length)
            {
                if (goProbePath is not null)
                {
                    throw new ArgumentException("--go-probe was supplied more than once.");
                }
                goProbePath = Path.GetFullPath(args[++index]);
            }
            else if (argument == "--report" && index + 1 < args.Length)
            {
                if (reportPath is not null)
                {
                    throw new ArgumentException("--report was supplied more than once.");
                }
                reportPath = Path.GetFullPath(args[++index]);
            }
            else if (argument == "--suite" && index + 1 < args.Length)
            {
                if (suite is not null)
                {
                    throw new ArgumentException("--suite was supplied more than once.");
                }

                string value = args[++index];
                suite = value switch
                {
                    "full" or "all" => SmokeSuite.Full,
                    "baseline" or "baseline69" => SmokeSuite.Baseline,
                    "expanded" => SmokeSuite.Expanded,
                    _ => throw new ArgumentException(
                        $"Unknown suite '{value}'. Expected full, baseline, or expanded."),
                };
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{argument}'. Usage: CheckSmoke --go-probe <path> " +
                    "[--suite full|baseline|expanded] [--report <path>]");
            }
        }

        if (goProbePath is null)
        {
            throw new ArgumentException("--go-probe <path> is required.");
        }
        if (!File.Exists(goProbePath))
        {
            throw new FileNotFoundException("Go probe executable was not found.", goProbePath);
        }

        return (goProbePath, reportPath, suite ?? SmokeSuite.Full);
    }

    private static async Task<GoResponse[]> RunGoProbeAsync(string goProbePath, SmokeCase[] cases)
    {
        GoRequest[] requests = cases
            .Select(item => new GoRequest(item.Key, item.Source))
            .ToArray();
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);

        var startInfo = new ProcessStartInfo
        {
            FileName = goProbePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go probe process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(requestJson);
        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(GoProbeTimeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(
                FormattableString.Invariant(
                    $"Go probe exceeded {GoProbeTimeoutSeconds} seconds and was terminated."));
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go probe exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}." +
                $"{Environment.NewLine}stderr:{Environment.NewLine}{stderr}" +
                $"{Environment.NewLine}stdout:{Environment.NewLine}{stdout}");
        }

        GoResponse[]? responses = JsonSerializer.Deserialize<GoResponse[]>(stdout, JsonOptions);
        if (responses is null)
        {
            throw new InvalidDataException("Go probe returned an empty response payload.");
        }

        for (int index = 0; index < responses.Length; index++)
        {
            if (responses[index] is null ||
                responses[index].Diagnostics is null ||
                responses[index].Error is null ||
                string.IsNullOrEmpty(responses[index].Id) ||
                string.IsNullOrEmpty(responses[index].Status))
            {
                throw new InvalidDataException(
                    $"Go probe returned an incomplete response at index {index.ToString(CultureInfo.InvariantCulture)}.");
            }
        }

        return responses;
    }

    private static CSharpSnapshot RunSourceChecker(SmokeCase item)
    {
        SourceCheckResult result = SourceChecker.CheckSourceFile(item.Source, SourceFileName, ScriptKind.TS);
        string status = result.Status switch
        {
            SourceCheckStatus.Succeeded => "success",
            SourceCheckStatus.SyntaxErrors => "syntax",
            SourceCheckStatus.SemanticErrors => "semantic",
            SourceCheckStatus.Unsupported => "unsupported",
            _ => throw new InvalidOperationException($"Unknown SourceChecker status '{result.Status}'."),
        };

        var diagnostics = new DiagnosticSnapshot[result.Diagnostics.Count];
        for (int index = 0; index < result.Diagnostics.Count; index++)
        {
            SourceCheckDiagnostic diagnostic = result.Diagnostics[index];
            var related = new RelatedDiagnosticSnapshot[diagnostic.RelatedInformation.Count];
            for (int relatedIndex = 0; relatedIndex < diagnostic.RelatedInformation.Count; relatedIndex++)
            {
                SourceCheckDiagnostic itemRelated = diagnostic.RelatedInformation[relatedIndex];
                related[relatedIndex] = new RelatedDiagnosticSnapshot(
                    itemRelated.Code,
                    (int)itemRelated.Category,
                    itemRelated.Range.Pos,
                    itemRelated.Range.End,
                    itemRelated.Message);
            }

            diagnostics[index] = new DiagnosticSnapshot(
                diagnostic.Code,
                (int)diagnostic.Category,
                diagnostic.Range.Pos,
                diagnostic.Range.End,
                diagnostic.Message,
                related);
        }

        return new CSharpSnapshot(status, diagnostics);
    }

    private static SourceExceptionSnapshot CaptureSourceException(SmokeCase item, Exception exception) =>
        new(
            item.Key,
            exception.GetType().FullName ?? exception.GetType().Name,
            exception.Message,
            FirstStackFrame(exception));

    private static string FirstStackFrame(Exception exception)
    {
        string? stackTrace = exception.StackTrace;
        if (string.IsNullOrWhiteSpace(stackTrace))
        {
            return "<unavailable>";
        }

        string[] lines = stackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length != 0)
            {
                return trimmed;
            }
        }

        return "<unavailable>";
    }

    private static CaseResult ClassifySourceException(
        SmokeCase item,
        CSharpSnapshot csharp,
        GoSnapshot go,
        SourceExceptionSnapshot sourceException)
    {
        string reason =
            $"SourceChecker exception on '{item.Key}': {sourceException.Type}: " +
            $"{OneLine(sourceException.Message)}; first stack frame: " +
            OneLine(sourceException.FirstStackFrame);
        return new CaseResult(
            item,
            "sourceCheckerException",
            "exception",
            reason,
            csharp,
            go,
            sourceException);
    }

    private static GoSnapshot ConvertGoResponse(GoResponse response)
    {
        var diagnostics = new DiagnosticSnapshot[response.Diagnostics.Length];
        for (int index = 0; index < response.Diagnostics.Length; index++)
        {
            GoDiagnostic diagnostic = response.Diagnostics[index];
            GoRelatedDiagnostic[] sourceRelated = diagnostic.Related ?? [];
            var related = new RelatedDiagnosticSnapshot[sourceRelated.Length];
            for (int relatedIndex = 0; relatedIndex < sourceRelated.Length; relatedIndex++)
            {
                GoRelatedDiagnostic itemRelated = sourceRelated[relatedIndex];
                related[relatedIndex] = new RelatedDiagnosticSnapshot(
                    itemRelated.Code,
                    itemRelated.Category,
                    itemRelated.Pos,
                    itemRelated.End,
                    itemRelated.Message ?? string.Empty);
            }

            diagnostics[index] = new DiagnosticSnapshot(
                diagnostic.Code,
                diagnostic.Category,
                diagnostic.Pos,
                diagnostic.End,
                diagnostic.Message ?? string.Empty,
                related);
        }

        return new GoSnapshot(response.Status, diagnostics, response.Error ?? string.Empty);
    }

    private static CaseResult Classify(
        SmokeCase item,
        CSharpSnapshot csharp,
        GoSnapshot go)
    {
        string? goProblem = ValidateGoResult(item, go);
        if (goProblem is not null)
        {
            return new CaseResult(item, "goDifference", null, goProblem, csharp, go);
        }

        if (csharp.Status == "unsupported")
        {
            DiagnosticSnapshot? boundary = csharp.Diagnostics
                .LastOrDefault(diagnostic => diagnostic.Code is null);
            string detail = boundary is null
                ? "unsupported"
                : OneLine(boundary.Message);
            string reason =
                $"C# unsupported while Go returned {go.Status} with " +
                $"{go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s): {detail}";
            return new CaseResult(item, "unsupported", null, reason, csharp, go);
        }

        if (item.ExpectErrors)
        {
            if (csharp.Status == "success")
            {
                string reason =
                    $"C# returned success with {csharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} " +
                    $"diagnostic(s), while Go returned semantic errors: {FormatDiagnosticBrief(go.Diagnostics[0])}";
                return new CaseResult(item, "wrongResult", "false_success", reason, csharp, go);
            }

            if (csharp.Status != "semantic")
            {
                string reason =
                    $"C# returned {csharp.Status} with " +
                    $"{csharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s), " +
                    $"expected semantic errors matching Go ({go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)}).";
                return new CaseResult(item, "wrongResult", "wrong_status", reason, csharp, go);
            }

            string? diagnosticDifference = FirstDiagnosticDifference(csharp.Diagnostics, go.Diagnostics);
            if (diagnosticDifference is not null)
            {
                return new CaseResult(
                    item,
                    "wrongResult",
                    "diagnostic_mismatch",
                    diagnosticDifference,
                    csharp,
                    go);
            }

            return new CaseResult(
                item,
                "passed",
                null,
                $"matched Go with {go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} semantic diagnostic(s).",
                csharp,
                go);
        }

        if (csharp.Status == "success" && csharp.Diagnostics.Length == 0)
        {
            return new CaseResult(item, "passed", null, "success matched Go with no diagnostics.", csharp, go);
        }

        if (csharp.Status is "semantic" or "syntax")
        {
            string first = csharp.Diagnostics.Length == 0
                ? "no diagnostic detail"
                : FormatDiagnosticBrief(csharp.Diagnostics[0]);
            string reason =
                $"C# returned {csharp.Status} with " +
                $"{csharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s), " +
                $"while Go returned success: {first}";
            return new CaseResult(item, "wrongResult", "false_error", reason, csharp, go);
        }

        string unexpected =
            $"C# returned {csharp.Status} with " +
            $"{csharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s), " +
            "while Go returned success.";
        return new CaseResult(item, "wrongResult", "wrong_status", unexpected, csharp, go);
    }

    private static string? ValidateGoResult(SmokeCase item, GoSnapshot go)
    {
        if (go.Error.Length != 0)
        {
            return "Go Program error: " + OneLine(go.Error);
        }

        if (go.Status is not ("success" or "semantic" or "syntax"))
        {
            return $"Go probe returned invalid status '{go.Status}'.";
        }

        if (go.Status == "syntax")
        {
            string detail = go.Diagnostics.Length == 0
                ? "no diagnostic detail"
                : FormatDiagnosticBrief(go.Diagnostics[0]);
            return "Go reported syntax diagnostics for a syntactically valid smoke fixture: " + detail;
        }

        if (item.ExpectErrors)
        {
            if (go.Status != "semantic" || go.Diagnostics.Length == 0)
            {
                return $"Fixture expects errors, but Go returned {go.Status} with " +
                    $"{go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s).";
            }
        }
        else if (go.Status != "success" || go.Diagnostics.Length != 0)
        {
            return $"Fixture expects success, but Go returned {go.Status} with " +
                $"{go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)} diagnostic(s)" +
                (go.Diagnostics.Length == 0 ? "." : $": {FormatDiagnosticBrief(go.Diagnostics[0])}");
        }

        return null;
    }

    private static string? FirstDiagnosticDifference(
        DiagnosticSnapshot[] csharp,
        DiagnosticSnapshot[] go)
    {
        if (csharp.Length != go.Length)
        {
            string csharpCodes = csharp.Length == 0
                ? "none"
                : string.Join(", ", csharp.Select(diagnostic => FormatCode(diagnostic.Code)));
            string goCodes = go.Length == 0
                ? "none"
                : string.Join(", ", go.Select(diagnostic => FormatCode(diagnostic.Code)));
            return $"Diagnostic count differs: C#={csharp.Length.ToString(CultureInfo.InvariantCulture)} " +
                $"[{csharpCodes}], Go={go.Length.ToString(CultureInfo.InvariantCulture)} [{goCodes}].";
        }

        for (int index = 0; index < csharp.Length; index++)
        {
            DiagnosticSnapshot left = csharp[index];
            DiagnosticSnapshot right = go[index];
            string prefix = "Diagnostic " + index.ToString(CultureInfo.InvariantCulture) + " ";

            if (left.Code != right.Code)
            {
                return prefix + "code differs: C#=" + FormatCode(left.Code) +
                    ", Go=" + FormatCode(right.Code) + ".";
            }
            if (left.Category != right.Category)
            {
                return prefix + FormattableString.Invariant(
                    $"category differs: C#={left.Category}, Go={right.Category}.");
            }
            if (left.Pos != right.Pos || left.End != right.End)
            {
                return prefix + FormattableString.Invariant(
                    $"range differs: C#=[{left.Pos},{left.End}), Go=[{right.Pos},{right.End}).");
            }
            if (!string.Equals(left.Message, right.Message, StringComparison.Ordinal))
            {
                return prefix + "message differs: C#=\"" + OneLine(left.Message) +
                    "\", Go=\"" + OneLine(right.Message) + "\".";
            }
            if (left.Related.Length != right.Related.Length)
            {
                return prefix + FormattableString.Invariant(
                    $"related count differs: C#={left.Related.Length}, Go={right.Related.Length}.");
            }

            for (int relatedIndex = 0; relatedIndex < left.Related.Length; relatedIndex++)
            {
                RelatedDiagnosticSnapshot leftRelated = left.Related[relatedIndex];
                RelatedDiagnosticSnapshot rightRelated = right.Related[relatedIndex];
                string relatedPrefix = prefix + "related " +
                    relatedIndex.ToString(CultureInfo.InvariantCulture) + " ";
                if (leftRelated.Code != rightRelated.Code)
                {
                    return relatedPrefix + "code differs: C#=" + FormatCode(leftRelated.Code) +
                        ", Go=" + FormatCode(rightRelated.Code) + ".";
                }
                if (leftRelated.Category != rightRelated.Category)
                {
                    return relatedPrefix + FormattableString.Invariant(
                        $"category differs: C#={leftRelated.Category}, Go={rightRelated.Category}.");
                }
                if (leftRelated.Pos != rightRelated.Pos || leftRelated.End != rightRelated.End)
                {
                    return relatedPrefix + FormattableString.Invariant(
                        $"range differs: C#=[{leftRelated.Pos},{leftRelated.End}), Go=[{rightRelated.Pos},{rightRelated.End}).");
                }
                if (!string.Equals(leftRelated.Message, rightRelated.Message, StringComparison.Ordinal))
                {
                    return relatedPrefix + "message differs: C#=\"" + OneLine(leftRelated.Message) +
                        "\", Go=\"" + OneLine(rightRelated.Message) + "\".";
                }
            }
        }

        return null;
    }

    private static ResultSummary Summarize(IReadOnlyList<CaseResult> results)
    {
        int passed = results.Count(result => result.Classification == "passed");
        int unsupported = results.Count(result => result.Classification == "unsupported");
        int wrongResults = results.Count(result => result.Classification == "wrongResult");
        int goDifferences = results.Count(result => result.Classification == "goDifference");
        int falseSuccesses = results.Count(result => result.WrongKind == "false_success");
        int diagnosticMismatches = results.Count(result => result.WrongKind == "diagnostic_mismatch");
        int falseErrors = results.Count(result => result.WrongKind == "false_error");
        int wrongStatuses = results.Count(result => result.WrongKind == "wrong_status");
        int sourceCheckerExceptions = results.Count(result => result.Classification == "sourceCheckerException");
        return new ResultSummary(
            results.Count,
            passed,
            unsupported,
            wrongResults,
            goDifferences,
            falseSuccesses,
            diagnosticMismatches,
            falseErrors,
            wrongStatuses,
            sourceCheckerExceptions);
    }

    private static CategorySummary[] SummarizeCategories(IReadOnlyList<CaseResult> results)
    {
        var summaries = new List<CategorySummary>(CategoryOrder.Length);
        foreach (string category in CategoryOrder)
        {
            CaseResult[] matching = results
                .Where(result => result.Case.Category == category)
                .ToArray();
            if (matching.Length == 0)
            {
                continue;
            }

            ResultSummary summary = Summarize(matching);
            summaries.Add(new CategorySummary(
                category,
                summary.Total,
                matching.Count(result => !result.Case.ExpectErrors),
                matching.Count(result => result.Case.ExpectErrors),
                summary.Passed,
                summary.Unsupported,
                summary.MissedDetections,
                summary.DiagnosticMismatches,
                summary.FalseErrors,
                summary.WrongStatuses,
                summary.SourceCheckerExceptions,
                summary.UnexpectedFailures,
                summary.Gaps,
                summary.PassRate));
        }

        return [.. summaries];
    }

    private static GapKindSummary[] RankGapKinds(IReadOnlyList<CaseResult> results) =>
        results
            .Where(result => result.Classification != "passed")
            .GroupBy(result => result.GapKind, StringComparer.Ordinal)
            .Select(group => new GapKindSummary(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.GapKind, StringComparer.Ordinal)
            .ToArray();

    private static CategorySummary[] RankCategories(IEnumerable<CategorySummary> categories) =>
        categories
            .Where(item => item.Gaps > 0)
            .OrderByDescending(item => item.Gaps)
            .ThenByDescending(item => item.MissedDetections)
            .ThenByDescending(item => item.Unsupported)
            .ThenByDescending(item => item.DiagnosticMismatches)
            .ThenBy(item => item.Category, StringComparer.Ordinal)
            .ToArray();

    private static void PrintResults(
        IReadOnlyList<CaseResult> results,
        ResultSummary summary,
        IReadOnlyList<CategorySummary> categories,
        IReadOnlyList<GapKindSummary> gapKinds,
        IReadOnlyList<CategorySummary> gapRanking,
        SmokeSuite suite)
    {
        foreach (CaseResult result in results)
        {
            string label = result.Classification switch
            {
                "passed" => "PASS",
                "unsupported" => "UNSUPPORTED",
                "wrongResult" when result.WrongKind == "false_success" => "MISSED",
                "wrongResult" when result.WrongKind == "diagnostic_mismatch" => "MISMATCH",
                "wrongResult" when result.WrongKind == "false_error" => "FALSE-ERROR",
                "wrongResult" when result.WrongKind == "wrong_status" => "WRONG-STATUS",
                "wrongResult" => "WRONG",
                "goDifference" => "UNEXPECTED-GO",
                "sourceCheckerException" => "UNEXPECTED-EXCEPTION",
                _ => "UNKNOWN",
            };
            Console.WriteLine(
                $"{label} {result.Case.Key} " +
                $"csharp={result.CSharp.Status}({result.CSharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)}) " +
                $"go={result.Go.Status}({result.Go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)}) :: " +
                OneLine(result.Reason));
        }

        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"SUMMARY suite={SuiteName(suite)} total={summary.Total} passed={summary.Passed} unsupported={summary.Unsupported} wrongResults={summary.WrongResults} goDifferences={summary.GoDifferences} sourceCheckerExceptions={summary.SourceCheckerExceptions} falseSuccesses={summary.FalseSuccesses} missedDetections={summary.MissedDetections} diagnosticMismatches={summary.DiagnosticMismatches} falseErrors={summary.FalseErrors} wrongStatuses={summary.WrongStatuses} unexpectedFailures={summary.UnexpectedFailures} gaps={summary.Gaps} passRate={FormatRate(summary.PassRate)}"));

        foreach (CategorySummary category in categories)
        {
            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"CATEGORY {category.Category} total={category.Total} valid={category.ValidCases} errors={category.ErrorCases} passed={category.Passed} unsupported={category.Unsupported} missedDetections={category.MissedDetections} diagnosticMismatches={category.DiagnosticMismatches} falseErrors={category.FalseErrors} wrongStatuses={category.WrongStatuses} sourceCheckerExceptions={category.SourceCheckerExceptions} unexpectedFailures={category.UnexpectedFailures} gaps={category.Gaps} passRate={FormatRate(category.PassRate)}"));
        }

        for (int index = 0; index < gapKinds.Count; index++)
        {
            GapKindSummary gap = gapKinds[index];
            Console.WriteLine(
                FormattableString.Invariant(
                    $"GAP_KIND_RANK {index + 1} {gap.GapKind} count={gap.Count}"));
        }

        for (int index = 0; index < gapRanking.Count; index++)
        {
            CategorySummary category = gapRanking[index];
            Console.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"GAP_RANK {index + 1} {category.Category} gaps={category.Gaps} unsupported={category.Unsupported} missedDetections={category.MissedDetections} diagnosticMismatches={category.DiagnosticMismatches} falseErrors={category.FalseErrors} wrongStatuses={category.WrongStatuses} sourceCheckerExceptions={category.SourceCheckerExceptions} unexpectedFailures={category.UnexpectedFailures}"));
        }

        foreach (CaseResult result in results.Where(result =>
            result.Classification is "goDifference" or "sourceCheckerException"))
        {
            if (result.SourceException is { } sourceException)
            {
                Console.WriteLine(
                    $"UNEXPECTED_FAILURE {sourceException.Name} kind=source_checker_exception " +
                    $"type={sourceException.Type} message={OneLine(sourceException.Message)} " +
                    $"firstStackFrame={OneLine(sourceException.FirstStackFrame)}");
            }
            else
            {
                Console.WriteLine(
                    $"UNEXPECTED_FAILURE {result.Case.Key} kind=go_difference " +
                    $"reason={OneLine(result.Reason)}");
            }
        }
    }

    private static void WriteReport(
        string reportPath,
        SmokeSuite suite,
        IReadOnlyList<CaseResult> results,
        ResultSummary summary,
        CategorySummary[] categories,
        GapKindSummary[] gapKinds,
        CategorySummary[] gapRanking)
    {
        string? directory = Path.GetDirectoryName(reportPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var report = new
        {
            schemaVersion = 3,
            suite = SuiteName(suite),
            includesBaseline = suite != SmokeSuite.Expanded,
            baselineCases = results.Count(result => result.Case.Baseline),
            expandedCases = results.Count(result => !result.Case.Baseline),
            total = summary.Total,
            passed = summary.Passed,
            unsupported = summary.Unsupported,
            wrongResults = summary.WrongResults,
            goDifferences = summary.GoDifferences,
            sourceCheckerExceptions = summary.SourceCheckerExceptions,
            falseSuccesses = summary.FalseSuccesses,
            missedDetections = summary.MissedDetections,
            diagnosticMismatches = summary.DiagnosticMismatches,
            falseErrors = summary.FalseErrors,
            wrongStatuses = summary.WrongStatuses,
            unexpectedFailures = summary.UnexpectedFailures,
            gaps = summary.Gaps,
            passRate = summary.PassRate,
            categories,
            gapKindRanking = gapKinds,
            gapRanking,
            unexpectedFailureCases = results
                .Where(result => result.Classification is "goDifference" or "sourceCheckerException")
                .Select(result => new
                {
                    name = result.Case.Key,
                    classification = result.Classification,
                    wrongKind = result.WrongKind,
                    gapKind = result.GapKind,
                    reason = result.Reason,
                    sourceException = result.SourceException,
                })
                .ToArray(),
            cases = results.Select(result => new
            {
                name = result.Case.Key,
                category = result.Case.Category,
                id = result.Case.Id,
                baseline = result.Case.Baseline,
                expectErrors = result.Case.ExpectErrors,
                classification = result.Classification,
                wrongKind = result.WrongKind,
                gapKind = result.GapKind,
                reason = result.Reason,
                csharp = result.CSharp,
                go = result.Go,
                sourceException = result.SourceException,
            }).ToArray(),
        };

        string json = JsonSerializer.Serialize(report, ReportJsonOptions);
        File.WriteAllText(
            reportPath,
            json + "\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string SuiteName(SmokeSuite suite) => suite switch
    {
        SmokeSuite.Full => "full",
        SmokeSuite.Baseline => "baseline",
        SmokeSuite.Expanded => "expanded",
        _ => throw new InvalidOperationException($"Unknown suite '{suite}'."),
    };

    private static string FormatRate(double value) =>
        (value * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string FormatCode(int? code) =>
        code is null ? "none" : "TS" + code.Value.ToString(CultureInfo.InvariantCulture);

    private static string FormatDiagnosticBrief(DiagnosticSnapshot diagnostic) =>
        $"TS{diagnostic.Code?.ToString(CultureInfo.InvariantCulture) ?? "none"} " +
        $"at [{diagnostic.Pos.ToString(CultureInfo.InvariantCulture)}," +
        $"{diagnostic.End.ToString(CultureInfo.InvariantCulture)}): " +
        OneLine(diagnostic.Message);

    private static string OneLine(string value) =>
        value.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ');

    private static void ValidateCases(SmokeCase[] cases, SmokeSuite suite)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var knownCategories = new HashSet<string>(CategoryOrder, StringComparer.Ordinal);
        foreach (SmokeCase item in cases)
        {
            if (!seen.Add(item.Key))
            {
                throw new InvalidDataException($"Duplicate smoke case id '{item.Key}'.");
            }
            if (string.IsNullOrWhiteSpace(item.Source))
            {
                throw new InvalidDataException($"Smoke case '{item.Key}' has empty source.");
            }
            if (!knownCategories.Contains(item.Category))
            {
                throw new InvalidDataException(
                    $"Smoke case '{item.Key}' uses unknown category '{item.Category}'.");
            }
        }

        bool includesBaseline = suite != SmokeSuite.Expanded;
        bool includesExpanded = suite != SmokeSuite.Baseline;
        int baselineCount = cases.Count(item => item.Baseline);
        int expandedCount = cases.Count(item => !item.Baseline);
        if (includesBaseline && baselineCount != BaselineCaseCount)
        {
            throw new InvalidDataException(
                $"Suite '{SuiteName(suite)}' must contain exactly {BaselineCaseCount} baseline cases; found {baselineCount}.");
        }
        if (!includesBaseline && baselineCount != 0)
        {
            throw new InvalidDataException(
                $"Expanded suite must not contain baseline cases; found {baselineCount}.");
        }
        if (includesBaseline && cases.Take(BaselineCaseCount).Any(item => !item.Baseline))
        {
            throw new InvalidDataException("Baseline cases must remain the first 69 cases in the full suite.");
        }
        if (includesExpanded && expandedCount == 0)
        {
            throw new InvalidDataException($"Suite '{SuiteName(suite)}' must contain expanded cases.");
        }
        if (!includesExpanded && expandedCount != 0)
        {
            throw new InvalidDataException($"Baseline suite must not contain expanded cases; found {expandedCount}.");
        }

        foreach (string category in CategoryOrder)
        {
            SmokeCase[] matching = cases
                .Where(item => item.Category == category)
                .ToArray();
            if (matching.Length == 0)
            {
                if (suite != SmokeSuite.Baseline)
                {
                    throw new InvalidDataException(
                        $"Category '{category}' has no smoke cases in suite '{SuiteName(suite)}'.");
                }

                continue;
            }

            if (!matching.Any(item => item.ExpectErrors) ||
                !matching.Any(item => !item.ExpectErrors))
            {
                throw new InvalidDataException(
                    $"Category '{category}' must contain both valid and error smoke cases.");
            }
        }
    }

    private static string Lines(params string[] lines) =>
        string.Join('\n', lines) + "\n";

    private static SmokeCase[] BuildCases(SmokeSuite suite)
    {
        SmokeCase[] baseline = BuildBaselineCases();
        SmokeCase[] expanded = BuildExpandedCases();
        return suite switch
        {
            SmokeSuite.Baseline => baseline,
            SmokeSuite.Expanded => expanded,
            SmokeSuite.Full => [.. baseline, .. expanded],
            _ => throw new InvalidOperationException($"Unknown suite '{suite}'."),
        };
    }

    private static SmokeCase[] BuildExpandedCases()
    {
        var cases = new List<SmokeCase>();
        void Add(string category, string id, string source, bool expectErrors) =>
            cases.Add(new SmokeCase(category, id, source, expectErrors, Baseline: false));
        void Pair(string category, string id, string validSource, string invalidSource)
        {
            Add(category, "valid-" + id, validSource, expectErrors: false);
            Add(category, "invalid-" + id, invalidSource, expectErrors: true);
        }

        Pair(
            "assignment",
            "member-write",
            Lines(
                "let point: { x: number } = { x: 1 };",
                "point.x = 2;"),
            Lines(
                "let point: { x: number } = { x: 1 };",
                "point.x = \"bad\";"));
        Pair(
            "assignment",
            "tuple-element-write",
            Lines(
                "let pair: [number, string] = [1, \"a\"];",
                "pair[0] = 2;"),
            Lines(
                "let pair: [number, string] = [1, \"a\"];",
                "pair[0] = \"bad\";"));
        Pair(
            "assignment",
            "logical-or-assign",
            Lines(
                "let value: number = 0;",
                "value ||= 2;"),
            Lines(
                "let value: number | undefined = undefined;",
                "value ||= \"bad\";"));
        Pair(
            "assignment",
            "nullish-assign",
            Lines(
                "let label: string | undefined = undefined;",
                "label ??= \"ready\";"),
            Lines(
                "let count: number | undefined = undefined;",
                "count ??= \"bad\";"));
        Pair(
            "assignment",
            "readonly-property",
            Lines(
                "let config: { readonly id: number } = { id: 1 };",
                "let copy: number = config.id;"),
            Lines(
                "let config: { readonly id: number } = { id: 1 };",
                "config.id = 2;"));
        Pair(
            "assignment",
            "chained-write",
            Lines(
                "let first: number = 0;",
                "let second: number = 0;",
                "first = second = 1;"),
            Lines(
                "let first: number = 0;",
                "let second: string = \"x\";",
                "first = second = 1;"));

        Pair(
            "undeclared-name",
            "block-shadow",
            Lines(
                "let value: number = 1;",
                "{",
                "  let value: string = \"ok\";",
                "  let text: string = value;",
                "}",
                "let count: number = value;"),
            Lines(
                "{",
                "  let hidden: number = 1;",
                "}",
                "let count: number = hidden;"));
        Pair(
            "undeclared-name",
            "shorthand-property",
            Lines(
                "const x: number = 1;",
                "const record = { x };",
                "const n: number = record.x;"),
            Lines(
                "const record = { missing };",
                "const n: number = 1;"));
        Pair(
            "undeclared-name",
            "function-body-read",
            Lines(
                "function read(value: number): number {",
                "  return value;",
                "}",
                "const n: number = read(1);"),
            Lines(
                "function read(value: number): number {",
                "  return absent;",
                "}",
                "const n: number = read(1);"));

        Pair(
            "annotation",
            "unknown-assignment",
            Lines(
                "let input: unknown = \"ok\";",
                "input = 1;"),
            Lines(
                "let input: unknown = \"ok\";",
                "let text: string = input;"));
        Pair(
            "annotation",
            "strict-null",
            Lines(
                "let text: string | null = null;",
                "text = \"ok\";"),
            Lines(
                "let text: string = null;"));
        Pair(
            "annotation",
            "template-literal-type",
            Lines(
                "let route: `api/${\"users\" | \"posts\"}` = \"api/users\";"),
            Lines(
                "let route: `api/${\"users\" | \"posts\"}` = \"api/items\";"));
        Pair(
            "annotation",
            "negative-literal-type",
            Lines(
                "let negative: -1 = -1;",
                "let yes: true = true;"),
            Lines(
                "let negative: -1 = 1;"));

        Pair(
            "inference",
            "object-property",
            Lines(
                "const record = { count: 1, label: \"ok\" };",
                "let count: number = record.count;"),
            Lines(
                "const record = { count: 1, label: \"ok\" };",
                "let count: string = record.count;"));
        Pair(
            "inference",
            "as-const-tuple",
            Lines(
                "const tuple = [1, \"ok\"] as const;",
                "let first: 1 = tuple[0];"),
            Lines(
                "const tuple = [1, \"ok\"] as const;",
                "let first: 2 = tuple[0];"));
        Pair(
            "inference",
            "conditional-literal-union",
            Lines(
                "const chosen = true ? \"yes\" : \"no\";",
                "let text: \"yes\" | \"no\" = chosen;"),
            Lines(
                "const chosen = true ? \"yes\" : \"no\";",
                "let text: \"yes\" = chosen;"));
        Pair(
            "inference",
            "nullish-result",
            Lines(
                "let maybe: string | undefined = undefined;",
                "const text: string = maybe ?? \"fallback\";"),
            Lines(
                "let maybe: string | undefined = undefined;",
                "const count: number = maybe ?? \"fallback\";"));

        Pair(
            "call",
            "method-argument",
            Lines(
                "const box = { add(left: number, right: number): number { return left + right; } };",
                "const total: number = box.add(1, 2);"),
            Lines(
                "const box = { add(left: number, right: number): number { return left + right; } };",
                "const total: number = box.add(1, \"2\");"));
        Pair(
            "call",
            "optional-call-argument",
            Lines(
                "const callback = (value: number): number => value;",
                "const result: number = callback?.(1);"),
            Lines(
                "const callback = (value: number): number => value;",
                "const result: number = callback?.(\"bad\");"));
        Pair(
            "call",
            "explicit-type-argument",
            Lines(
                "function identity<T>(value: T): T { return value; }",
                "const result: string = identity<string>(\"ok\");"),
            Lines(
                "function identity<T>(value: T): T { return value; }",
                "const result: number = identity<string>(\"ok\");"));
        Pair(
            "call",
            "default-parameter",
            Lines(
                "function greet(name: string = \"world\"): string { return name; }",
                "const message: string = greet();"),
            Lines(
                "function greet(name: string = \"world\"): string { return name; }",
                "const message: string = greet(1);"));
        Pair(
            "call",
            "overload-selection",
            Lines(
                "function convert(value: string): number;",
                "function convert(value: number): string;",
                "function convert(value: string | number): string | number {",
                "  return value;",
                "}",
                "const text: string = convert(1);"),
            Lines(
                "function convert(value: string): number;",
                "function convert(value: number): string;",
                "function convert(value: string | number): string | number {",
                "  return value;",
                "}",
                "const count: number = convert(1);"));

        Pair(
            "branch",
            "typeof-and-guard",
            Lines(
                "let value: string | number = \"ok\";",
                "if (typeof value === \"string\" && value !== \"\") {",
                "  let text: string = value;",
                "}"),
            Lines(
                "let value: string | number = \"ok\";",
                "if (typeof value === \"string\" && value !== \"\") {",
                "  let count: number = value;",
                "}"));
        Pair(
            "branch",
            "null-else-narrowing",
            Lines(
                "let value: string | null = null;",
                "if (value === null) {",
                "  let empty: null = value;",
                "} else {",
                "  let text: string = value;",
                "}"),
            Lines(
                "let value: string | null = null;",
                "if (value !== null) {",
                "  let text: string = value;",
                "} else {",
                "  let count: number = value;",
                "}"));
        Pair(
            "branch",
            "ternary-narrowing",
            Lines(
                "let value: string | null = \"ok\";",
                "const text: string = value !== null ? value : \"fallback\";"),
            Lines(
                "let value: string | null = \"ok\";",
                "const count: number = value !== null ? value : 1;"));
        Pair(
            "branch",
            "truthy-narrowing",
            Lines(
                "let value: string | null = \"ok\";",
                "if (value) {",
                "  let text: string = value;",
                "}"),
            Lines(
                "let value: string | null = \"ok\";",
                "if (value) {",
                "  let count: number = value;",
                "}"));

        Pair(
            "type",
            "mapped-property",
            Lines(
                "type Flags<T> = { [K in keyof T]: boolean };",
                "let flags: Flags<{ x: number }> = { x: true };"),
            Lines(
                "type Flags<T> = { [K in keyof T]: boolean };",
                "let flags: Flags<{ x: number }> = { x: 1 };"));
        Pair(
            "type",
            "conditional-branch",
            Lines(
                "type Unwrap<T> = T extends string ? number : boolean;",
                "let a: Unwrap<string> = 1;",
                "let b: Unwrap<number> = true;"),
            Lines(
                "type Unwrap<T> = T extends string ? number : boolean;",
                "let a: Unwrap<string> = true;"));
        Pair(
            "type",
            "indexed-access",
            Lines(
                "type Person = { name: string; age: number };",
                "let name: Person[\"name\"] = \"ok\";"),
            Lines(
                "type Person = { name: string; age: number };",
                "let name: Person[\"name\"] = 1;"));
        Pair(
            "type",
            "keyof-literal",
            Lines(
                "let key: keyof { x: number; y: string } = \"x\";"),
            Lines(
                "let key: keyof { x: number; y: string } = \"z\";"));
        Pair(
            "type",
            "typeof-query",
            Lines(
                "const origin: number = 1;",
                "let copy: typeof origin = 2;"),
            Lines(
                "const origin: number = 1;",
                "let copy: typeof origin = \"bad\";"));
        Pair(
            "type",
            "excess-property",
            Lines(
                "const source: { x: number; y: number } = { x: 1, y: 2 };",
                "let point: { x: number } = source;"),
            Lines(
                "let point: { x: number } = { x: 1, y: 2 };"));
        Pair(
            "type",
            "index-signature",
            Lines(
                "let item: { name?: string } = {};",
                "let dictionary: { [key: string]: number } = { a: 1 };"),
            Lines(
                "let dictionary: { [key: string]: number } = { a: \"bad\" };"));
        Pair(
            "type",
            "tuple-rest",
            Lines(
                "let pair: [number, string?] = [1];",
                "let list: [string, ...number[]] = [\"a\", 1, 2];"),
            Lines(
                "let list: [string, ...number[]] = [\"a\", \"bad\"];"));

        Pair(
            "function",
            "optional-parameter",
            Lines(
                "function label(value: string, suffix?: string): string { return value; }",
                "const a: string = label(\"x\");"),
            Lines(
                "function label(value: string, suffix?: string): string { return value; }",
                "const a: string = label(1);"));
        Pair(
            "function",
            "rest-parameter",
            Lines(
                "function collect(prefix: string, ...values: number[]): number { return 0; }",
                "const n: number = collect(\"x\", 1, 2);"),
            Lines(
                "function collect(prefix: string, ...values: number[]): number { return 0; }",
                "const n: number = collect(true, 1, 2);"));
        Pair(
            "function",
            "function-type-arrow",
            Lines(
                "let formatter: (value: number) => string = (value: number): string => \"ok\";"),
            Lines(
                "let formatter: (value: number) => string = (value: number): number => value;"));
        Pair(
            "function",
            "callback-parameter",
            Lines(
                "function apply(value: number, callback: (item: number) => number): number {",
                "  return callback(value);",
                "}",
                "const result: number = apply(2, (item: number): number => item * 2);"),
            Lines(
                "function apply(value: number, callback: (item: number) => number): number {",
                "  return callback(value);",
                "}",
                "const result: number = apply(2, (item: string): number => 1);"));

        Pair(
            "expression",
            "template-interpolation",
            Lines(
                "const name: string = \"world\";",
                "const message: string = `hello ${name}`;"),
            Lines(
                "const name: string = \"world\";",
                "const count: number = `hello ${name}`;"));
        Pair(
            "expression",
            "optional-member",
            Lines(
                "let value: { value: number } | null = { value: 1 };",
                "const n: number = value?.value;"),
            Lines(
                "let value: { value: number } | null = { value: 1 };",
                "const n: string = value?.value;"));
        Pair(
            "expression",
            "object-destructuring",
            Lines(
                "const source = { a: 1, b: \"x\" };",
                "const { a, b }: { a: number; b: string } = source;"),
            Lines(
                "const source = { a: 1, b: \"x\" };",
                "const { a, b }: { a: string; b: string } = source;"));
        Pair(
            "expression",
            "array-destructuring",
            Lines(
                "const pair: [number, string] = [1, \"x\"];",
                "const [n, s]: [number, string] = pair;"),
            Lines(
                "const pair: [number, string] = [1, \"x\"];",
                "const [n, s]: [string, number] = pair;"));
        Pair(
            "expression",
            "object-spread",
            Lines(
                "const base = { x: 1 };",
                "const copy: { x: number; y: string } = { ...base, y: \"ok\" };"),
            Lines(
                "const base = { x: 1 };",
                "const copy: { x: number; y: string } = { ...base, y: 2 };"));
        Pair(
            "expression",
            "tuple-spread",
            Lines(
                "const base: [number] = [1];",
                "const copy: [number, string] = [...base, \"ok\"];"),
            Lines(
                "const base: [number] = [1];",
                "const copy: [number, string] = [...base, 2];"));
        Pair(
            "expression",
            "regex-literal",
            Lines(
                "const pattern = /abc/;"),
            Lines(
                "const pattern: number = /abc/;"));
        Pair(
            "expression",
            "bigint-literal",
            Lines(
                "const big: bigint = 10n;"),
            Lines(
                "const big: number = 10n;"));
        Pair(
            "expression",
            "type-assertion",
            Lines(
                "const value: unknown = \"ok\";",
                "const text: string = value as string;"),
            Lines(
                "const value: unknown = \"ok\";",
                "const text: string = value as number;"));
        Pair(
            "expression",
            "satisfies-expression",
            Lines(
                "const record = { x: 1 } satisfies { x: number };",
                "const n: number = record.x;"),
            Lines(
                "const wrong = { x: \"bad\" } satisfies { x: number };"));
        Pair(
            "expression",
            "logical-truthiness",
            Lines(
                "let prefix: string = \"\";",
                "const value: string = prefix || \"fallback\";"),
            Lines(
                "const value = \"a\" || \"b\";"));
        Pair(
            "expression",
            "logical-and-result",
            Lines(
                "const value: number = true && 2;"),
            Lines(
                "const value: boolean = true && 2;"));
        Pair(
            "expression",
            "exponentiation-operand",
            Lines(
                "const value: number = 2 ** 3;"),
            Lines(
                "const value = \"x\" ** 2;"));
        Pair(
            "expression",
            "loose-equality",
            Lines(
                "const same: boolean = 1 == 1;"),
            Lines(
                "const same: boolean = 1 == \"1\";"));
        Pair(
            "expression",
            "bigint-addition",
            Lines(
                "const total: bigint = 1n + 2n;"),
            Lines(
                "const total = 1n + 1;"));
        Pair(
            "expression",
            "bitwise-boolean",
            Lines(
                "const bits: number = 6 & 3;"),
            Lines(
                "const bits: number = true & false;"));
        Pair(
            "expression",
            "shift-operand",
            Lines(
                "const shifted: number = 1 << 2;"),
            Lines(
                "const shifted: number = \"x\" << 1;"));
        Pair(
            "expression",
            "in-operator",
            Lines(
                "const has: boolean = \"x\" in { x: 1 };"),
            Lines(
                "const has: boolean = 1 in 2;"));
        Pair(
            "expression",
            "delete-operand",
            Lines(
                "const value: { x?: number } = {};",
                "const ok: boolean = delete value.x;"),
            Lines(
                "const ok: boolean = delete (1 as any);"));

        Pair(
            "generic",
            "identity-call",
            Lines(
                "function identity<T>(value: T): T { return value; }",
                "const result: string = identity(\"ok\");"),
            Lines(
                "function identity<T>(value: T): T { return value; }",
                "const result: number = identity(\"ok\");"));
        Pair(
            "generic",
            "return-type-parameter",
            Lines(
                "function same<T>(value: T): T { return value; }",
                "const result: number = same(3);"),
            Lines(
                "function same<T>(value: T): T { return 1; }"));
        Pair(
            "generic",
            "generic-interface",
            Lines(
                "interface Box<T> { value: T; }",
                "let box: Box<number> = { value: 1 };"),
            Lines(
                "interface Box<T> { value: T; }",
                "let box: Box<number> = { value: \"bad\" };"));
        Pair(
            "generic",
            "missing-type-argument",
            Lines(
                "interface Box<T> { value: T; }",
                "let box: Box<string> = { value: \"ok\" };"),
            Lines(
                "interface Box<T> { value: T; }",
                "let box: Box = { value: 1 };"));
        Pair(
            "generic",
            "default-type-argument",
            Lines(
                "interface Wrapper<T = string> { value: T; }",
                "let wrapped: Wrapper = { value: \"ok\" };"),
            Lines(
                "interface Wrapper<T = string> { value: T; }",
                "let wrapped: Wrapper<number> = { value: \"bad\" };"));
        Pair(
            "generic",
            "constraint-check",
            Lines(
                "function first<T extends string>(value: T): T { return value; }",
                "const result: \"ok\" = first(\"ok\");"),
            Lines(
                "function first<T extends string>(value: T): T { return value; }",
                "const result = first(1);"));
        Pair(
            "generic",
            "keyof-constraint",
            Lines(
                "function get<T, K extends keyof T>(obj: T, key: K): T[K] {",
                "  return obj[key];",
                "}",
                "const n: number = get({ x: 1 }, \"x\");"),
            Lines(
                "function get<T, K extends keyof T>(obj: T, key: K): T[K] {",
                "  return obj[key];",
                "}",
                "const n: number = get({ x: 1 }, \"y\");"));
        Pair(
            "generic",
            "generic-type-alias",
            Lines(
                "type Identity<T> = T;",
                "let text: Identity<string> = \"ok\";"),
            Lines(
                "type Identity<T> = T;",
                "let text: Identity<string> = 1;"));

        Pair(
            "control-flow",
            "for-loop",
            Lines(
                "let total: number = 0;",
                "for (let i: number = 0; i < 3; i++) {",
                "  total += i;",
                "}"),
            Lines(
                "for (let i: number = 0; i < \"3\"; i++) {}"));
        Pair(
            "control-flow",
            "for-of-loop",
            Lines(
                "const values: [number, string] = [1, \"x\"];",
                "let seen: number = 0;",
                "for (const value of values) {",
                "  seen++;",
                "}"),
            Lines(
                "const values: [number, string] = [1, \"x\"];",
                "for (const value of values) {",
                "  value = \"bad\";",
                "}"));
        Pair(
            "control-flow",
            "for-in-loop",
            Lines(
                "const record = { a: 1, b: 2 };",
                "let last: string = \"\";",
                "for (const key in record) {",
                "  last = key;",
                "}"),
            Lines(
                "for (const key in 1) {}"));
        Pair(
            "control-flow",
            "while-loop",
            Lines(
                "let value: number = 0;",
                "while (value < 3) {",
                "  value++;",
                "}"),
            Lines(
                "let value: number = 0;",
                "while (value < \"3\") {",
                "  break;",
                "}"));
        Pair(
            "control-flow",
            "do-while-loop",
            Lines(
                "let value: number = 0;",
                "do {",
                "  value++;",
                "} while (value < 2);"),
            Lines(
                "let value: number = 0;",
                "do {",
                "  value++;",
                "} while (value < \"2\");"));
        Pair(
            "control-flow",
            "switch-selection",
            Lines(
                "function describe(value: number): string {",
                "  switch (value) {",
                "    case 1: return \"one\";",
                "    default: return \"other\";",
                "  }",
                "}"),
            Lines(
                "function classify(value: number): string {",
                "  switch (value) {",
                "    case \"x\": return \"text\";",
                "    default: return \"other\";",
                "  }",
                "}"));
        Pair(
            "control-flow",
            "try-catch-finally",
            Lines(
                "try {",
                "  let x: number = 1;",
                "} catch (error) {",
                "  let message: string = \"failed\";",
                "} finally {",
                "  let done: boolean = true;",
                "}"),
            Lines(
                "try {",
                "  let x: number = 1;",
                "} catch (error) {",
                "  let text: string = error;",
                "}"));
        Pair(
            "control-flow",
            "null-narrowing-branch",
            Lines(
                "let value: string | null = \"ok\";",
                "if (value !== null) {",
                "  let text: string = value;",
                "}"),
            Lines(
                "let value: string | null = null;",
                "if (value !== null) {",
                "  let text: string = value;",
                "} else {",
                "  let count: number = value;",
                "}"));
        Pair(
            "control-flow",
            "definite-assignment-branches",
            Lines(
                "let flag: boolean = true;",
                "let value: number;",
                "if (flag) {",
                "  value = 1;",
                "} else {",
                "  value = 2;",
                "}",
                "let copy: number = value;"),
            Lines(
                "let flag: boolean = true;",
                "let value: number;",
                "if (flag) {",
                "  value = 1;",
                "}",
                "let copy: number = value;"));
        Pair(
            "control-flow",
            "early-return-branch",
            Lines(
                "function stop(): number {",
                "  if (true) {",
                "    return 1;",
                "  }",
                "  return 2;",
                "}"),
            Lines(
                "function stop(): number {",
                "  if (true) {",
                "    return \"bad\";",
                "  }",
                "  return 2;",
                "}"));

        Pair(
            "module",
            "named-export",
            Lines(
                "export const answer: number = 42;"),
            Lines(
                "export const answer: number = \"bad\";"));
        Pair(
            "module",
            "default-export",
            Lines(
                "const value: number = 1;",
                "export default value;"),
            Lines(
                "export default missing;"));
        Pair(
            "module",
            "export-list",
            Lines(
                "const answer: number = 42;",
                "export { answer };"),
            Lines(
                "export { missing };"));
        Pair(
            "module",
            "duplicate-export",
            Lines(
                "const answer: number = 1;",
                "export { answer as result };"),
            Lines(
                "const answer: number = 1;",
                "export { answer };",
                "export { answer };"));
        Pair(
            "module",
            "export-type-list",
            Lines(
                "type Id = string;",
                "export type { Id };"),
            Lines(
                "type Id = string;",
                "export type { Missing };"));
        Pair(
            "module",
            "missing-module-import",
            Lines(
                "export {};"),
            Lines(
                "import { value } from \"./missing\";",
                "const n: number = value;"));
        Pair(
            "module",
            "missing-type-import",
            Lines(
                "declare module \"pkg\" { export const value: number; }"),
            Lines(
                "import type { Shape } from \"./missing\";",
                "let shape: Shape;"));
        Pair(
            "module",
            "ambient-module-initializer",
            Lines(
                "declare namespace Values { const answer: number; }"),
            Lines(
                "declare module \"pkg\" { export const value: number = 1; }"));

        Pair(
            "class",
            "instance-construction",
            Lines(
                "class Point {",
                "  x: number;",
                "  constructor(x: number) { this.x = x; }",
                "}",
                "const point = new Point(1);"),
            Lines(
                "class Box { value: number = \"bad\"; }"));
        Pair(
            "class",
            "method-return",
            Lines(
                "class MathBox {",
                "  value(): number { return 1; }",
                "}",
                "const n: number = new MathBox().value();"),
            Lines(
                "class WordBox {",
                "  label(): string { return 42; }",
                "}"));
        Pair(
            "class",
            "constructor-argument",
            Lines(
                "class Point {",
                "  constructor(x: number, y: number) {}",
                "}",
                "const point = new Point(1, 2);"),
            Lines(
                "class Point {",
                "  constructor(x: number, y: number) {}",
                "}",
                "const point = new Point(\"bad\", 2);"));
        Pair(
            "class",
            "implements-interface",
            Lines(
                "interface Named { name: string; }",
                "class Person implements Named { name: string = \"Ada\"; }",
                "const named: Named = new Person();"),
            Lines(
                "interface Named { name: string; }",
                "class Empty implements Named {}"));
        Pair(
            "class",
            "abstract-instantiation",
            Lines(
                "abstract class Base { abstract run(): void; }",
                "class Ready extends Base { run(): void {} }",
                "const ready = new Ready();"),
            Lines(
                "abstract class Base { abstract run(): void; }",
                "new Base();"));
        Pair(
            "class",
            "private-member-access",
            Lines(
                "class Vault {",
                "  private token: number = 1;",
                "  read(): number { return this.token; }",
                "}",
                "const n: number = new Vault().read();"),
            Lines(
                "class Secret { private token: number = 1; }",
                "const secret = new Secret();",
                "const token = secret.token;"));
        Pair(
            "class",
            "readonly-member-write",
            Lines(
                "class Fixed { readonly value: number = 1; }",
                "const fixed = new Fixed();",
                "const n: number = fixed.value;"),
            Lines(
                "class Fixed { readonly value: number = 1; }",
                "const fixed = new Fixed();",
                "fixed.value = 2;"));
        Pair(
            "class",
            "method-override",
            Lines(
                "class Base { value(): number { return 1; } }",
                "class Child extends Base { value(): number { return 2; } }",
                "const n: number = new Child().value();"),
            Lines(
                "class Base { value(): number { return 1; } }",
                "class Child extends Base { value(): string { return \"x\"; } }"));
        Pair(
            "class",
            "generic-wrapper",
            Lines(
                "class Wrapper<T> {",
                "  constructor(public value: T) {}",
                "}",
                "const wrapped: Wrapper<number> = new Wrapper<number>(1);"),
            Lines(
                "class Wrapper<T> {",
                "  constructor(public value: T) {}",
                "}",
                "const wrapped: Wrapper<number> = new Wrapper<string>(\"bad\");"));
        Pair(
            "class",
            "static-via-instance",
            Lines(
                "class Counter { static count: number = 0; }",
                "const n: number = Counter.count;"),
            Lines(
                "class Counter { static count: number = 0; }",
                "const counter = new Counter();",
                "const n: number = counter.count;"));

        Pair(
            "error-combinations",
            "multiple-initializers",
            Lines(
                "let a: number = 1;",
                "let b: string = \"ok\";",
                "let c: boolean = true;"),
            Lines(
                "let a: number = \"one\";",
                "let b: string = 2;",
                "let c: boolean = \"yes\";"));
        Pair(
            "error-combinations",
            "write-and-undeclared",
            Lines(
                "let count: number = 1;",
                "count = 2;",
                "const other: number = count + 1;"),
            Lines(
                "let count: number = 1;",
                "count = \"bad\";",
                "const other: number = unknownName;"));
        Pair(
            "error-combinations",
            "duplicate-and-type",
            Lines(
                "let value: number = 1;",
                "value = 2;"),
            Lines(
                "let value: number = \"bad\";",
                "let value: boolean = 1;"));
        Pair(
            "error-combinations",
            "function-return-and-call",
            Lines(
                "function convert(value: number): string { return \"ok\"; }",
                "const text: string = convert(1);"),
            Lines(
                "function convert(value: number): string {",
                "  return 1;",
                "}",
                "const n: number = convert(\"bad\");"));
        Pair(
            "error-combinations",
            "call-and-comparison",
            Lines(
                "function twice(value: number): number { return value * 2; }",
                "twice(2);",
                "const same: boolean = 1 === 1;"),
            Lines(
                "function twice(value: number): number { return value * 2; }",
                "twice(\"one\");",
                "const same: boolean = 1 === \"1\";"));
        Pair(
            "error-combinations",
            "class-multiple-errors",
            Lines(
                "class Ok {",
                "  count: number = 1;",
                "  label(): string { return \"ok\"; }",
                "}",
                "const n: number = 1;"),
            Lines(
                "class Broken {",
                "  count: number = \"bad\";",
                "  label(): string { return 42; }",
                "}",
                "const n: number = \"two\";"));
        Pair(
            "error-combinations",
            "two-missing-names",
            Lines(
                "const left: number = 1;",
                "const right: number = 2;",
                "const sum: number = left + right;"),
            Lines(
                "const sum: number = missingLeft + missingRight;"));

        return [.. cases];
    }

    private static SmokeCase[] BuildBaselineCases()
    {
        var cases = new List<SmokeCase>();
        void Add(string category, string id, string source, bool expectErrors) =>
            cases.Add(new SmokeCase(category, id, source, expectErrors, Baseline: true));

        Add(
            "assignment",
            "valid-number",
            Lines(
                "let count: number = 1;",
                "count = 2;"),
            expectErrors: false);
        Add(
            "assignment",
            "invalid-string-to-number",
            Lines(
                "let count: number = 1;",
                "count = \"two\";"),
            expectErrors: true);
        Add(
            "assignment",
            "valid-compound-number",
            Lines(
                "let count: number = 1;",
                "count += 2;"),
            expectErrors: false);
        Add(
            "assignment",
            "invalid-compound-string",
            Lines(
                "let text: string = \"a\";",
                "text -= 1;"),
            expectErrors: true);
        Add(
            "assignment",
            "invalid-const-reassignment",
            Lines(
                "const answer = 42;",
                "answer = 1;"),
            expectErrors: true);
        Add(
            "assignment",
            "invalid-const-increment",
            Lines(
                "const count = 1;",
                "count++;"),
            expectErrors: true);
        Add(
            "assignment",
            "invalid-undeclared-target",
            Lines(
                "missing = 1;"),
            expectErrors: true);

        Add(
            "undeclared-name",
            "valid-declared-read",
            Lines(
                "let declared: number = 7;",
                "let copy: number = declared;"),
            expectErrors: false);
        Add(
            "undeclared-name",
            "invalid-initializer",
            Lines(
                "let value: number = missingName;"),
            expectErrors: true);
        Add(
            "undeclared-name",
            "invalid-expression-statement",
            Lines(
                "missingName;"),
            expectErrors: true);
        Add(
            "undeclared-name",
            "invalid-assignment-rhs",
            Lines(
                "let value: number = 1;",
                "value = absentValue;"),
            expectErrors: true);
        Add(
            "undeclared-name",
            "invalid-binary-operand",
            Lines(
                "const sum: number = knownMissing + 1;"),
            expectErrors: true);
        Add(
            "undeclared-name",
            "invalid-branch-condition",
            Lines(
                "if (insideMissing) {",
                "  let ok: number = 1;",
                "}"),
            expectErrors: true);

        Add(
            "annotation",
            "valid-primitives",
            Lines(
                "let title: string = \"ok\";",
                "const amount: number = 4;",
                "let enabled: boolean = true;"),
            expectErrors: false);
        Add(
            "annotation",
            "invalid-primitive",
            Lines(
                "let amount: number = \"four\";"),
            expectErrors: true);
        Add(
            "annotation",
            "valid-union-null",
            Lines(
                "let value: string | number = 3;",
                "let nullable: string | null = null;"),
            expectErrors: false);
        Add(
            "annotation",
            "invalid-union",
            Lines(
                "let value: string | number = false;"),
            expectErrors: true);
        Add(
            "annotation",
            "valid-literal-annotations",
            Lines(
                "let flag: true = true;",
                "const mode: \"read\" | \"write\" = \"write\";"),
            expectErrors: false);
        Add(
            "annotation",
            "invalid-missing-type",
            Lines(
                "let value: MissingType = 1;"),
            expectErrors: true);
        Add(
            "annotation",
            "invalid-equality-comparison",
            Lines(
                "let same: boolean = 1 === \"1\";"),
            expectErrors: true);
        Add(
            "annotation",
            "invalid-relational-comparison",
            Lines(
                "let ordered: boolean = 1 < \"1\";"),
            expectErrors: true);
        Add(
            "annotation",
            "invalid-boolean-addition",
            Lines(
                "let total: number = true + false;"),
            expectErrors: true);

        Add(
            "inference",
            "valid-let-widening",
            Lines(
                "let count = 1;",
                "count = 2;"),
            expectErrors: false);
        Add(
            "inference",
            "invalid-let-widening",
            Lines(
                "let label = \"ready\";",
                "label = false;"),
            expectErrors: true);
        Add(
            "inference",
            "valid-const-literal",
            Lines(
                "const exact = \"fixed\";",
                "let copy: \"fixed\" = exact;"),
            expectErrors: false);
        Add(
            "inference",
            "invalid-const-literal",
            Lines(
                "const exact = 42;",
                "let copy: 41 = exact;"),
            expectErrors: true);
        Add(
            "inference",
            "valid-flow-assignment",
            Lines(
                "let count: number;",
                "count = 1;",
                "let copy: number = count;"),
            expectErrors: false);
        Add(
            "inference",
            "invalid-use-before-assigned",
            Lines(
                "let count: number;",
                "let copy: number = count;"),
            expectErrors: true);
        Add(
            "inference",
            "invalid-use-before-declaration",
            Lines(
                "let copy: number = later;",
                "let later: number = 1;"),
            expectErrors: true);
        Add(
            "inference",
            "invalid-circular-inference",
            Lines(
                "let first = second;",
                "let second = first;"),
            expectErrors: true);
        Add(
            "inference",
            "invalid-boolean-addition",
            Lines(
                "const total = true + false;"),
            expectErrors: true);
        Add(
            "inference",
            "invalid-comma-operator",
            Lines(
                "const value = (1, 2);"),
            expectErrors: true);
        Add(
            "inference",
            "invalid-unreachable-nullish",
            Lines(
                "const value = 1 ?? 2;"),
            expectErrors: true);

        Add(
            "call",
            "valid-declared-function",
            Lines(
                "function add(left: number, right: number): number {",
                "  return left + right;",
                "}",
                "const total: number = add(2, 3);"),
            expectErrors: false);
        Add(
            "call",
            "invalid-argument-type",
            Lines(
                "function double(value: number): number {",
                "  return value * 2;",
                "}",
                "const total: number = double(\"4\");"),
            expectErrors: true);
        Add(
            "call",
            "invalid-arity",
            Lines(
                "function pair(left: number, right: number): number {",
                "  return left + right;",
                "}",
                "const total: number = pair(1);"),
            expectErrors: true);
        Add(
            "call",
            "invalid-undeclared-callee",
            Lines(
                "const result: number = notDefined(1);"),
            expectErrors: true);
        Add(
            "call",
            "invalid-nullable-call",
            Lines(
                "let value: null = null;",
                "value();"),
            expectErrors: true);
        Add(
            "call",
            "valid-arrow-call",
            Lines(
                "const increment = (value: number): number => value + 1;",
                "const next: number = increment(4);"),
            expectErrors: false);

        Add(
            "branch",
            "valid-if-assignment",
            Lines(
                "let condition: boolean = true;",
                "let value: number = 0;",
                "if (condition) {",
                "  value = 1;",
                "}"),
            expectErrors: false);
        Add(
            "branch",
            "invalid-if-assignment",
            Lines(
                "let condition: boolean = true;",
                "let value: number = 0;",
                "if (condition) {",
                "  value = \"bad\";",
                "}"),
            expectErrors: true);
        Add(
            "branch",
            "valid-if-else",
            Lines(
                "let condition: boolean = false;",
                "let value: number = 0;",
                "if (condition) {",
                "  value = 1;",
                "} else {",
                "  value = 2;",
                "}"),
            expectErrors: false);
        Add(
            "branch",
            "invalid-empty-body",
            Lines(
                "let condition: boolean = true;",
                "if (condition);"),
            expectErrors: true);
        Add(
            "branch",
            "invalid-equality-condition",
            Lines(
                "if (1 === \"1\") {",
                "  let ok: number = 1;",
                "}"),
            expectErrors: true);
        Add(
            "branch",
            "invalid-relational-condition",
            Lines(
                "if (1 < \"1\") {",
                "  let ok: number = 1;",
                "}"),
            expectErrors: true);
        Add(
            "branch",
            "valid-typeof-narrowing",
            Lines(
                "let value: string | number = \"text\";",
                "if (typeof value === \"string\") {",
                "  let text: string = value;",
                "}"),
            expectErrors: false);
        Add(
            "branch",
            "invalid-typeof-narrowing",
            Lines(
                "let value: string | number = \"text\";",
                "if (typeof value === \"string\") {",
                "  let count: number = value;",
                "}"),
            expectErrors: true);
        Add(
            "branch",
            "valid-conditional-expression",
            Lines(
                "const condition: boolean = true;",
                "const chosen: string = condition ? \"yes\" : \"no\";"),
            expectErrors: false);
        Add(
            "branch",
            "invalid-conditional-expression",
            Lines(
                "const condition: boolean = true;",
                "const chosen: number = condition ? 1 : \"no\";"),
            expectErrors: true);

        Add(
            "type",
            "valid-literal-union",
            Lines(
                "let mode: \"read\" | \"write\" = \"read\";",
                "let id: number | string = 7;"),
            expectErrors: false);
        Add(
            "type",
            "invalid-literal-union",
            Lines(
                "let mode: \"read\" | \"write\" = \"append\";"),
            expectErrors: true);
        Add(
            "type",
            "invalid-intersection",
            Lines(
                "let impossible: string & number = \"text\";"),
            expectErrors: true);
        Add(
            "type",
            "valid-type-alias",
            Lines(
                "type Identifier = string | number;",
                "let id: Identifier = \"abc\";"),
            expectErrors: false);
        Add(
            "type",
            "invalid-type-alias",
            Lines(
                "type Identifier = string | number;",
                "let id: Identifier = true;"),
            expectErrors: true);
        Add(
            "type",
            "valid-tuple",
            Lines(
                "let pair: [number, string] = [1, \"two\"];"),
            expectErrors: false);
        Add(
            "type",
            "invalid-tuple-element",
            Lines(
                "let pair: [number, string] = [1, 2];"),
            expectErrors: true);
        Add(
            "type",
            "invalid-boolean-literal-equality",
            Lines(
                "let same: boolean = true === false;"),
            expectErrors: true);
        Add(
            "type",
            "valid-object",
            Lines(
                "let point: { x: number; y: number } = { x: 1, y: 2 };"),
            expectErrors: false);
        Add(
            "type",
            "invalid-object-property",
            Lines(
                "let point: { x: number } = { x: \"bad\" };"),
            expectErrors: true);

        Add(
            "function",
            "valid-declaration",
            Lines(
                "function square(value: number): number {",
                "  return value * value;",
                "}",
                "const result: number = square(3);"),
            expectErrors: false);
        Add(
            "function",
            "invalid-return-type",
            Lines(
                "function label(): string {",
                "  return 42;",
                "}"),
            expectErrors: true);
        Add(
            "function",
            "invalid-missing-return",
            Lines(
                "function maybe(flag: boolean): number {",
                "  if (flag) {",
                "    return 1;",
                "  }",
                "}"),
            expectErrors: true);
        Add(
            "function",
            "invalid-implicit-any-parameter",
            Lines(
                "function twice(value) {",
                "  return value * 2;",
                "}"),
            expectErrors: true);
        Add(
            "function",
            "valid-function-expression",
            Lines(
                "const addOne = function (value: number): number {",
                "  return value + 1;",
                "};",
                "const result: number = addOne(4);"),
            expectErrors: false);
        Add(
            "function",
            "invalid-function-expression-return",
            Lines(
                "const addOne = function (value: number): number {",
                "  return \"bad\";",
                "};"),
            expectErrors: true);
        Add(
            "function",
            "valid-arrow",
            Lines(
                "const twice = (value: number): number => value * 2;",
                "const result: number = twice(5);"),
            expectErrors: false);
        Add(
            "function",
            "valid-return-inference",
            Lines(
                "function word() {",
                "  return \"hello\";",
                "}",
                "const text: string = word();"),
            expectErrors: false);
        Add(
            "function",
            "invalid-return-inference",
            Lines(
                "function word() {",
                "  return \"hello\";",
                "}",
                "const count: number = word();"),
            expectErrors: true);
        Add(
            "function",
            "invalid-duplicate-declaration",
            Lines(
                "function ping(): void {}",
                "function ping(): void {}"),
            expectErrors: true);

        return [.. cases];
    }
}
