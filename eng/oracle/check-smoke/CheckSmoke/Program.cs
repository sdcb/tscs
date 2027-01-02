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

internal sealed record SmokeCase(string Category, string Id, string Source, bool ExpectErrors)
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

internal sealed record CaseResult(
    SmokeCase Case,
    string Classification,
    string? WrongKind,
    string Reason,
    CSharpSnapshot CSharp,
    GoSnapshot Go);

internal static class Program
{
    private const string SourceFileName = "/__checksmoke__/src/main.ts";
    private const int GoProbeTimeoutSeconds = 120;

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
            (string goProbePath, string? reportPath) = ParseArguments(args);
            SmokeCase[] cases = BuildCases();
            ValidateCases(cases);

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

                CSharpSnapshot csharp = RunSourceChecker(item);
                GoSnapshot go = ConvertGoResponse(response);
                results.Add(Classify(item, csharp, go));
            }

            int passed = results.Count(result => result.Classification == "passed");
            int unsupported = results.Count(result => result.Classification == "unsupported");
            int wrongResults = results.Count(result => result.Classification == "wrongResult");
            int goDifferences = results.Count(result => result.Classification == "goDifference");
            int falseSuccesses = results.Count(result => result.WrongKind == "false_success");

            PrintResults(results, passed, unsupported, wrongResults, goDifferences, falseSuccesses);
            if (reportPath is not null)
            {
                WriteReport(
                    reportPath,
                    results,
                    passed,
                    unsupported,
                    wrongResults,
                    goDifferences,
                    falseSuccesses);
            }

            bool allPassed = passed == results.Count &&
                unsupported == 0 &&
                wrongResults == 0 &&
                goDifferences == 0;
            return allPassed ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("check-smoke: " + exception);
            return 2;
        }
    }

    private static (string GoProbePath, string? ReportPath) ParseArguments(string[] args)
    {
        string? goProbePath = null;
        string? reportPath = null;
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
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{argument}'. Usage: CheckSmoke --go-probe <path> [--report <path>]");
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

        return (goProbePath, reportPath);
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

    private static void PrintResults(
        IReadOnlyList<CaseResult> results,
        int passed,
        int unsupported,
        int wrongResults,
        int goDifferences,
        int falseSuccesses)
    {
        foreach (CaseResult result in results)
        {
            string label = result.Classification switch
            {
                "passed" => "PASS",
                "unsupported" => "UNSUPPORTED",
                "wrongResult" when result.WrongKind == "false_success" => "WRONG(false-success)",
                "wrongResult" => "WRONG",
                "goDifference" => "GO-DIFF",
                _ => "UNKNOWN",
            };
            Console.WriteLine(
                $"{label} {result.Case.Key} " +
                $"csharp={result.CSharp.Status}({result.CSharp.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)}) " +
                $"go={result.Go.Status}({result.Go.Diagnostics.Length.ToString(CultureInfo.InvariantCulture)}) :: " +
                OneLine(result.Reason));
        }

        Console.WriteLine(
            FormattableString.Invariant(
                $"SUMMARY total={results.Count} passed={passed} unsupported={unsupported} wrongResults={wrongResults} goDifferences={goDifferences} falseSuccesses={falseSuccesses}"));
    }

    private static void WriteReport(
        string reportPath,
        IReadOnlyList<CaseResult> results,
        int passed,
        int unsupported,
        int wrongResults,
        int goDifferences,
        int falseSuccesses)
    {
        string? directory = Path.GetDirectoryName(reportPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var report = new
        {
            schemaVersion = 1,
            total = results.Count,
            passed,
            unsupported,
            wrongResults,
            goDifferences,
            falseSuccesses,
            cases = results.Select(result => new
            {
                category = result.Case.Category,
                id = result.Case.Id,
                expectErrors = result.Case.ExpectErrors,
                classification = result.Classification,
                wrongKind = result.WrongKind,
                reason = result.Reason,
                csharp = result.CSharp,
                go = result.Go,
            }).ToArray(),
        };

        string json = JsonSerializer.Serialize(report, ReportJsonOptions);
        File.WriteAllText(
            reportPath,
            json + "\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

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

    private static void ValidateCases(SmokeCase[] cases)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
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
        }

        string[] categories =
        [
            "assignment",
            "undeclared-name",
            "annotation",
            "inference",
            "call",
            "branch",
            "type",
            "function",
        ];
        foreach (string category in categories)
        {
            SmokeCase[] matching = cases
                .Where(item => item.Category == category)
                .ToArray();
            if (matching.Length == 0 ||
                !matching.Any(item => item.ExpectErrors) ||
                !matching.Any(item => !item.ExpectErrors))
            {
                throw new InvalidDataException(
                    $"Category '{category}' must contain both valid and error smoke cases.");
            }
        }
    }

    private static string Lines(params string[] lines) =>
        string.Join('\n', lines) + "\n";

    private static SmokeCase[] BuildCases()
    {
        var cases = new List<SmokeCase>();
        void Add(string category, string id, string source, bool expectErrors) =>
            cases.Add(new SmokeCase(category, id, source, expectErrors));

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
