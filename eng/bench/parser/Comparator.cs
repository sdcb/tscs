// Apache-2.0 modifications: original streaming comparator for Go and C# real-parser
// verification artifacts. Only exact script-kind, AST-node, and diagnostic matches
// become eligible for measurement; coverage always retains the 282-input denominator.

using System.Buffers;
using System.Text;
using System.Text.Json;

namespace ParserBenchmark;

internal sealed class CorpusCoverage
{
    public int Inputs { get; set; }
    public int Matched { get; set; }
    public int Mismatched => Inputs - Matched;
}

internal sealed class CoverageSummary
{
    public int ManifestInputs { get; set; }
    public int ComparedInputs { get; set; }
    public int MatchedInputs { get; set; }
    public int MismatchedInputs => ComparedInputs - MatchedInputs;
    public int ExcludedInputs => ManifestInputs - MatchedInputs;
    public string Coverage => $"{MatchedInputs}/{ManifestInputs}";
    public bool FullCoverage => MatchedInputs == ManifestInputs;
    public string MeasurementScope => FullCoverage ? "full-manifest" : "matched-subset";
    public CorpusCoverage Vue { get; } = new();
    public CorpusCoverage Hono { get; } = new();
    public Dictionary<string, int> FailureClassCounts { get; } = new(StringComparer.Ordinal);
    public List<MismatchSample> MismatchSamples { get; } = [];
}

internal sealed class MismatchSample
{
    public int Id { get; init; }
    public string Corpus { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string PrimaryClass { get; init; } = string.Empty;
    public string GoErrorKind { get; init; } = string.Empty;
    public string CsharpErrorKind { get; init; } = string.Empty;
    public int DifferenceCount { get; init; }
    public List<string> FailureClasses { get; init; } = [];
    public List<string> FieldDiffs { get; init; } = [];
}

internal static class Comparator
{
    public static void Run(Options options)
    {
        string goPath = options.Required("--go");
        string csharpPath = options.Required("--csharp");
        string eligiblePath = options.Required("--eligible");
        string coveragePath = options.Required("--coverage");
        int maxSamples = options.RequiredInt("--max-samples");
        int maxFieldDiffs = options.RequiredInt("--max-field-diffs");
        if (maxSamples < 0 || maxFieldDiffs < 1)
        {
            throw new ArgumentException("--max-samples must be non-negative and --max-field-diffs must be positive.");
        }

        var coverage = new CoverageSummary
        {
            ManifestInputs = InputManifest.ExpectedAllInputs,
        };

        using StreamReader goReader = OpenJsonLines(goPath);
        using StreamReader csharpReader = OpenJsonLines(csharpPath);
        using FileStream eligibleStream = new(eligiblePath, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);

        int row = 0;
        while (true)
        {
            string? goLine = goReader.ReadLine();
            string? csharpLine = csharpReader.ReadLine();
            if (goLine is null && csharpLine is null)
            {
                break;
            }

            if (goLine is null || csharpLine is null)
            {
                throw new InvalidDataException("Go and C# verification files have different line counts.");
            }

            row++;
            using JsonDocument goDocument = JsonDocument.Parse(goLine);
            using JsonDocument csharpDocument = JsonDocument.Parse(csharpLine);
            JsonElement go = goDocument.RootElement;
            JsonElement csharp = csharpDocument.RootElement;

            int id = RequireInt(go, "id");
            string corpus = RequireString(go, "corpus");
            string path = RequireString(go, "path");
            string sha256 = RequireString(go, "sha256");
            if (id != RequireInt(csharp, "id") ||
                !string.Equals(corpus, RequireString(csharp, "corpus"), StringComparison.Ordinal) ||
                !string.Equals(path, RequireString(csharp, "path"), StringComparison.Ordinal) ||
                !string.Equals(sha256, RequireString(csharp, "sha256"), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Verification rows {row} do not describe the same locked input.");
            }

            CorpusCoverage corpusCoverage = corpus switch
            {
                "vue" => coverage.Vue,
                "hono" => coverage.Hono,
                _ => throw new InvalidDataException($"Unknown corpus label '{corpus}' at row {row}."),
            };
            corpusCoverage.Inputs++;
            coverage.ComparedInputs++;

            bool goOk = RequireBool(go, "ok");
            bool csharpOk = RequireBool(csharp, "ok");
            SampleBuilder sample = CompareRecord(id, corpus, path, go, csharp, goOk, csharpOk, maxFieldDiffs);
            if (sample.IsMatch)
            {
                coverage.MatchedInputs++;
                corpusCoverage.Matched++;
                byte[] eligibleLine = EncodeEligible(id, corpus, path, sha256);
                eligibleStream.Write(eligibleLine);
                eligibleStream.WriteByte((byte)'\n');
            }
            else
            {
                string primary = sample.FailureClasses.Count > 0 ? sample.FailureClasses[0] : "mismatch";
                coverage.FailureClassCounts[primary] = coverage.FailureClassCounts.GetValueOrDefault(primary) + 1;
                if (coverage.MismatchSamples.Count < maxSamples)
                {
                    coverage.MismatchSamples.Add(sample.Build(primary));
                }
            }
        }

        if (row != InputManifest.ExpectedAllInputs || coverage.ComparedInputs != InputManifest.ExpectedAllInputs)
        {
            throw new InvalidDataException($"Compared {row} verification rows, expected {InputManifest.ExpectedAllInputs}.");
        }

        if (coverage.Vue.Inputs != InputManifest.ExpectedVueInputs ||
            coverage.Hono.Inputs != InputManifest.ExpectedHonoInputs)
        {
            throw new InvalidDataException("Verification rows do not match the locked 125/157 corpus split.");
        }

        WriteCoverage(coveragePath, coverage);
    }

    private static StreamReader OpenJsonLines(string path)
    {
        return new StreamReader(
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true);
    }

    private static SampleBuilder CompareRecord(
        int id,
        string corpus,
        string path,
        JsonElement go,
        JsonElement csharp,
        bool goOk,
        bool csharpOk,
        int maxFieldDiffs)
    {
        var sample = new SampleBuilder(id, corpus, path, maxFieldDiffs);
        if (!goOk || !csharpOk)
        {
            string goKind = goOk ? string.Empty : OptionalString(go, "errorKind");
            string csharpKind = csharpOk ? string.Empty : OptionalString(csharp, "errorKind");
            sample.GoErrorKind = goKind;
            sample.CsharpErrorKind = csharpKind;
            if (!goOk && !csharpOk)
            {
                sample.Status = "both_parse_failure";
                sample.AddFailureClass("both_failure");
                sample.AddFailureClass("go_" + NormalizeKind(goKind));
                sample.AddFailureClass("csharp_" + NormalizeKind(csharpKind));
                sample.AddDetail($"both parsers failed (go={NormalizeKind(goKind)}, csharp={NormalizeKind(csharpKind)})");
            }
            else if (!goOk)
            {
                sample.Status = "go_failure";
                sample.AddFailureClass("go_" + NormalizeKind(goKind));
                sample.AddDetail("Go parser failed: " + OptionalString(go, "message"));
            }
            else
            {
                sample.Status = "csharp_failure";
                sample.AddFailureClass("csharp_" + NormalizeKind(csharpKind));
                sample.AddDetail("C# parser failed: " + OptionalString(csharp, "message"));
            }

            return sample;
        }

        sample.Status = "mismatch";
        CompareNumber(go, csharp, "scriptKind", "/scriptKind", "ast_script_kind", sample);
        CompareNodes(go, csharp, sample);
        CompareDiagnostics(go, csharp, "diagnostics", sample);
        CompareDiagnostics(go, csharp, "jsDiagnostics", sample);
        CompareDiagnostics(go, csharp, "jsdocDiagnostics", sample);
        if (sample.DifferenceCount == 0)
        {
            sample.Status = "pass";
        }

        return sample;
    }

    private static void CompareNodes(JsonElement go, JsonElement csharp, SampleBuilder sample)
    {
        JsonElement goNodes = RequireProperty(go, "nodes");
        JsonElement csharpNodes = RequireProperty(csharp, "nodes");
        if (goNodes.ValueKind != JsonValueKind.Array || csharpNodes.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Verification node lists must be JSON arrays.");
        }

        int goLength = goNodes.GetArrayLength();
        int csharpLength = csharpNodes.GetArrayLength();
        if (goLength != csharpLength)
        {
            sample.AddDifference("/nodes", "ast_structure", goLength.ToString(), csharpLength.ToString());
            return;
        }

        for (int index = 0; index < goLength; index++)
        {
            JsonElement goNode = goNodes[index];
            JsonElement csharpNode = csharpNodes[index];
            CompareNumber(goNode, csharpNode, "depth", $"/nodes/{index}/depth", "ast_structure", sample);
            CompareNumber(goNode, csharpNode, "childIndex", $"/nodes/{index}/childIndex", "ast_structure", sample);
            CompareNumber(goNode, csharpNode, "kind", $"/nodes/{index}/kind", "ast_kind", sample);
            CompareString(goNode, csharpNode, "kindName", $"/nodes/{index}/kindName", "ast_kind_name", sample);
            CompareNumber(goNode, csharpNode, "pos", $"/nodes/{index}/pos", "ast_range", sample);
            CompareNumber(goNode, csharpNode, "end", $"/nodes/{index}/end", "ast_range", sample);
            CompareNumber(goNode, csharpNode, "flags", $"/nodes/{index}/flags", "ast_flags", sample);
        }
    }

    private static void CompareDiagnostics(JsonElement go, JsonElement csharp, string propertyName, SampleBuilder sample)
    {
        JsonElement goDiagnostics = RequireProperty(go, propertyName);
        JsonElement csharpDiagnostics = RequireProperty(csharp, propertyName);
        if (goDiagnostics.ValueKind != JsonValueKind.Array || csharpDiagnostics.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"Verification '{propertyName}' fields must be JSON arrays.");
        }

        int goLength = goDiagnostics.GetArrayLength();
        int csharpLength = csharpDiagnostics.GetArrayLength();
        if (goLength != csharpLength)
        {
            sample.AddDifference("/" + propertyName, "diagnostic_count", goLength.ToString(), csharpLength.ToString());
            return;
        }

        for (int index = 0; index < goLength; index++)
        {
            JsonElement goDiagnostic = goDiagnostics[index];
            JsonElement csharpDiagnostic = csharpDiagnostics[index];
            string prefix = $"/{propertyName}/{index}";
            CompareNumber(goDiagnostic, csharpDiagnostic, "code", prefix + "/code", "diagnostic_code", sample);
            CompareNumber(goDiagnostic, csharpDiagnostic, "pos", prefix + "/pos", "diagnostic_range", sample);
            CompareNumber(goDiagnostic, csharpDiagnostic, "end", prefix + "/end", "diagnostic_range", sample);
            CompareNumber(goDiagnostic, csharpDiagnostic, "category", prefix + "/category", "diagnostic_category", sample);
            CompareString(goDiagnostic, csharpDiagnostic, "source", prefix + "/source", "diagnostic_source", sample);
            CompareString(goDiagnostic, csharpDiagnostic, "messageKey", prefix + "/messageKey", "diagnostic_message_key", sample);
            CompareString(goDiagnostic, csharpDiagnostic, "message", prefix + "/message", "diagnostic_message", sample);
        }
    }

    private static void CompareNumber(
        JsonElement go,
        JsonElement csharp,
        string propertyName,
        string fieldPath,
        string failureClass,
        SampleBuilder sample)
    {
        long expected = RequireProperty(go, propertyName).GetInt64();
        long actual = RequireProperty(csharp, propertyName).GetInt64();
        if (expected != actual)
        {
            sample.AddDifference(fieldPath, failureClass, expected.ToString(), actual.ToString());
        }
    }

    private static void CompareString(
        JsonElement go,
        JsonElement csharp,
        string propertyName,
        string fieldPath,
        string failureClass,
        SampleBuilder sample)
    {
        string expected = RequireString(go, propertyName);
        string actual = RequireString(csharp, propertyName);
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            sample.AddDifference(fieldPath, failureClass, Quote(expected), Quote(actual));
        }
    }

    private static JsonElement RequireProperty(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            throw new InvalidDataException($"Missing required verification property '{name}'.");
        }

        return value;
    }

    private static int RequireInt(JsonElement element, string name)
    {
        return checked((int)RequireProperty(element, name).GetInt64());
    }

    private static bool RequireBool(JsonElement element, string name)
    {
        JsonElement value = RequireProperty(element, name);
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidDataException($"Verification property '{name}' must be boolean.");
        }

        return value.GetBoolean();
    }

    private static string RequireString(JsonElement element, string name)
    {
        JsonElement value = RequireProperty(element, name);
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Verification property '{name}' must be a string.");
        }

        return value.GetString() ?? string.Empty;
    }

    private static string OptionalString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string NormalizeKind(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "failure" : value;
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static byte[] EncodeEligible(int id, string corpus, string path, string sha256)
    {
        var output = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteString("corpus", corpus);
            writer.WriteString("path", path);
            writer.WriteString("sha256", sha256);
            writer.WriteEndObject();
        }

        return output.WrittenSpan.ToArray();
    }

    private static void WriteCoverage(string path, CoverageSummary coverage)
    {
        using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.Read, 16 * 1024);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteNumber("manifestInputs", coverage.ManifestInputs);
        writer.WriteNumber("comparedInputs", coverage.ComparedInputs);
        writer.WriteNumber("matchedInputs", coverage.MatchedInputs);
        writer.WriteNumber("mismatchedInputs", coverage.MismatchedInputs);
        writer.WriteNumber("excludedInputs", coverage.ExcludedInputs);
        writer.WriteNumber("coverageNumerator", coverage.MatchedInputs);
        writer.WriteNumber("coverageDenominator", coverage.ManifestInputs);
        writer.WriteString("coverage", coverage.Coverage);
        writer.WriteBoolean("fullCoverage", coverage.FullCoverage);
        writer.WriteString("measurementScope", coverage.MeasurementScope);

        writer.WriteStartObject("corpora");
        WriteCorpusCoverage(writer, "vue", coverage.Vue);
        WriteCorpusCoverage(writer, "hono", coverage.Hono);
        writer.WriteEndObject();

        writer.WriteStartObject("failureClassCounts");
        foreach (KeyValuePair<string, int> item in coverage.FailureClassCounts.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteNumber(item.Key, item.Value);
        }

        writer.WriteEndObject();
        writer.WriteStartArray("mismatchSamples");
        foreach (MismatchSample sample in coverage.MismatchSamples)
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", sample.Id);
            writer.WriteString("corpus", sample.Corpus);
            writer.WriteString("path", sample.Path);
            writer.WriteString("status", sample.Status);
            writer.WriteString("primaryClass", sample.PrimaryClass);
            if (sample.GoErrorKind.Length > 0)
            {
                writer.WriteString("goErrorKind", sample.GoErrorKind);
            }

            if (sample.CsharpErrorKind.Length > 0)
            {
                writer.WriteString("csharpErrorKind", sample.CsharpErrorKind);
            }

            writer.WriteNumber("differenceCount", sample.DifferenceCount);
            writer.WriteStartArray("failureClasses");
            foreach (string failureClass in sample.FailureClasses)
            {
                writer.WriteStringValue(failureClass);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("fieldDiffs");
            foreach (string diff in sample.FieldDiffs)
            {
                writer.WriteStringValue(diff);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
    }

    private static void WriteCorpusCoverage(Utf8JsonWriter writer, string name, CorpusCoverage corpus)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("inputs", corpus.Inputs);
        writer.WriteNumber("matched", corpus.Matched);
        writer.WriteNumber("mismatched", corpus.Mismatched);
        writer.WriteEndObject();
    }

    private sealed class SampleBuilder
    {
        private readonly int _maxFieldDiffs;
        private readonly List<string> _failureClasses = [];
        private readonly HashSet<string> _seenFailureClasses = new(StringComparer.Ordinal);
        private readonly List<string> _fieldDiffs = [];

        public SampleBuilder(int id, string corpus, string path, int maxFieldDiffs)
        {
            Id = id;
            Corpus = corpus;
            Path = path;
            _maxFieldDiffs = maxFieldDiffs;
        }

        public int Id { get; }
        public string Corpus { get; }
        public string Path { get; }
        public string Status { get; set; } = "mismatch";
        public string GoErrorKind { get; set; } = string.Empty;
        public string CsharpErrorKind { get; set; } = string.Empty;
        public int DifferenceCount { get; private set; }
        public bool IsMatch => string.Equals(Status, "pass", StringComparison.Ordinal);
        public IReadOnlyList<string> FailureClasses => _failureClasses;

        public void AddFailureClass(string failureClass)
        {
            if (_seenFailureClasses.Add(failureClass))
            {
                _failureClasses.Add(failureClass);
            }
        }

        public void AddDetail(string detail)
        {
            if (_fieldDiffs.Count < _maxFieldDiffs)
            {
                _fieldDiffs.Add(detail);
            }
        }

        public void AddDifference(string fieldPath, string failureClass, string expected, string actual)
        {
            DifferenceCount++;
            AddFailureClass(failureClass);
            AddDetail($"{fieldPath}: expected {expected}, actual {actual}");
        }

        public MismatchSample Build(string primaryClass)
        {
            return new MismatchSample
            {
                Id = Id,
                Corpus = Corpus,
                Path = Path,
                Status = Status,
                PrimaryClass = primaryClass,
                GoErrorKind = GoErrorKind,
                CsharpErrorKind = CsharpErrorKind,
                DifferenceCount = DifferenceCount,
                FailureClasses = [.. _failureClasses],
                FieldDiffs = [.. _fieldDiffs],
            };
        }
    }
}
