// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath and
// internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: frozen oracle record reader and
// structural differential assertions against the real Core path assembly.

using System.Text;
using System.Text.Json;

namespace TypeScriptCS.Verify.Paths;

internal sealed class OracleVerifier
{
    private const int MaxFailures = 25;

    private static readonly (string Name, int Count)[] ExpectedSections =
    [
        ("static-boundaries", 16729),
        ("deterministic-random", 24600),
        ("leading-dot-matrix", 78100),
    ];

    private readonly string _requiredGoVersion;
    private readonly string _requiredUnicodeVersion;
    private readonly List<string> _failures = [];
    private int _failureCount;
    private int _recordCount;
    private string _goVersion = string.Empty;
    private string _unicodeVersion = string.Empty;

    public OracleVerifier(string requiredGoVersion, string requiredUnicodeVersion)
    {
        _requiredGoVersion = requiredGoVersion;
        _requiredUnicodeVersion = requiredUnicodeVersion;
    }

    public void Verify(Stream stream)
    {
        using var reader = new StreamReader(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1 << 16,
            leaveOpen: true);

        string? headerLine = reader.ReadLine();
        if (headerLine is null)
        {
            throw new InvalidDataException("Go oracle produced no header.");
        }

        using (JsonDocument headerDocument = JsonDocument.Parse(headerLine))
        {
            if (!headerDocument.RootElement.TryGetProperty("header", out JsonElement header) ||
                header.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Go oracle header record is missing.");
            }

            string magic = GetRequiredString(header, "magic");
            _goVersion = GetRequiredString(header, "goVersion");
            _unicodeVersion = GetRequiredString(header, "unicodeVersion");
            if (!string.Equals(magic, "PTS1", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unexpected Go oracle magic: {magic}.");
            }
            if (!string.Equals(_goVersion, _requiredGoVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Go toolchain version: expected {_requiredGoVersion}, got {_goVersion}.");
            }
            if (!string.Equals(_unicodeVersion, _requiredUnicodeVersion, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Unicode version: expected {_requiredUnicodeVersion}, got {_unicodeVersion}.");
            }
        }

        int nextSection = 0;
        string? currentSection = null;
        int currentCount = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Oracle record must be a JSON object.");
            }

            if (root.TryGetProperty("section", out JsonElement sectionElement))
            {
                if (currentSection is not null)
                {
                    Fail($"Section '{sectionElement.GetString()}' started before '{currentSection}' ended.");
                }
                if (nextSection >= ExpectedSections.Length)
                {
                    Fail($"Unexpected extra oracle section '{sectionElement.GetString()}'.");
                    currentSection = sectionElement.GetString();
                }
                else
                {
                    currentSection = sectionElement.GetString();
                    if (!string.Equals(currentSection, ExpectedSections[nextSection].Name, StringComparison.Ordinal))
                    {
                        Fail($"Expected section '{ExpectedSections[nextSection].Name}', got '{currentSection}'.");
                    }
                }
                currentCount = 0;
                continue;
            }

            if (root.TryGetProperty("sectionEnd", out JsonElement sectionEndElement))
            {
                string ended = sectionEndElement.GetString()!;
                int declared = root.GetProperty("count").GetInt32();
                if (!string.Equals(ended, currentSection, StringComparison.Ordinal))
                {
                    Fail($"Section end '{ended}' does not match current section '{currentSection}'.");
                }
                if (declared != currentCount)
                {
                    Fail($"Section '{ended}' declared {declared} records but produced {currentCount}.");
                }
                if (nextSection < ExpectedSections.Length &&
                    string.Equals(ended, ExpectedSections[nextSection].Name, StringComparison.Ordinal) &&
                    declared != ExpectedSections[nextSection].Count)
                {
                    Fail($"Section '{ended}' count: expected {ExpectedSections[nextSection].Count}, got {declared}.");
                }
                currentSection = null;
                nextSection++;
                continue;
            }

            if (!root.TryGetProperty("op", out JsonElement opElement))
            {
                throw new InvalidDataException("Oracle record has neither section marker nor op.");
            }
            if (currentSection is null)
            {
                Fail($"Operation '{opElement.GetString()}' appeared outside a section.");
                continue;
            }

            string op = opElement.GetString()!;
            JsonElement argsElement = root.GetProperty("args");
            JsonElement expected = root.GetProperty("result");
            JsonElement[] args = argsElement.EnumerateArray().ToArray();
            object? actual;
            try
            {
                actual = PathOperations.Invoke(op, args);
            }
            catch (Exception)
            {
                actual = PanicMarker.Instance;
            }

            _recordCount++;
            currentCount++;
            if (!Matches(expected, actual))
            {
                string argumentText = argsElement.GetRawText();
                if (argumentText.Length > 400)
                {
                    argumentText = argumentText[..400] + "...";
                }
                Fail($"{op}({argumentText}): expected {expected.GetRawText()}, actual {DescribeActual(actual)}");
            }
        }

        if (currentSection is not null)
        {
            Fail($"Oracle ended inside section '{currentSection}'.");
        }
        if (nextSection != ExpectedSections.Length)
        {
            Fail($"Expected {ExpectedSections.Length} oracle sections, saw {nextSection}.");
        }

        int expectedTotal = ExpectedSections.Sum(section => section.Count);
        if (_recordCount != expectedTotal)
        {
            Fail($"Expected {expectedTotal} oracle records, read {_recordCount}.");
        }
    }

    public void ThrowIfFailed()
    {
        if (_failureCount == 0)
        {
            return;
        }

        var message = new StringBuilder();
        message.Append(_failureCount);
        message.Append(" TsPath differential check(s) failed.");
        foreach (string failure in _failures)
        {
            message.AppendLine();
            message.Append("  ");
            message.Append(failure);
        }
        throw new InvalidDataException(message.ToString());
    }

    public void WriteSummary()
    {
        Console.WriteLine(
            $"Verified {_recordCount} TsPath differential records against {_goVersion} / Unicode {_unicodeVersion}: " +
            "static-boundaries=16729, deterministic-random=24600, leading-dot-matrix=78100.");
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Missing string property '{propertyName}' in Go oracle header.");
        }
        return property.GetString()!;
    }

    private static bool Matches(JsonElement expected, object? actual)
    {
        if (expected.ValueKind == JsonValueKind.Object &&
            expected.TryGetProperty("$panic", out JsonElement panic) &&
            panic.ValueKind == JsonValueKind.True)
        {
            return ReferenceEquals(actual, PanicMarker.Instance);
        }
        if (ReferenceEquals(actual, PanicMarker.Instance))
        {
            return false;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.String:
                return actual is string actualString &&
                    string.Equals(actualString, expected.GetString(), StringComparison.Ordinal);
            case JsonValueKind.Number:
                return actual is int actualInt && actualInt == expected.GetInt32();
            case JsonValueKind.True:
                return actual is true;
            case JsonValueKind.False:
                return actual is false;
            case JsonValueKind.Null:
                return actual is null;
            case JsonValueKind.Array:
            {
                int expectedLength = expected.GetArrayLength();
                int actualLength = actual switch
                {
                    string[] strings => strings.Length,
                    object[] values => values.Length,
                    _ => -1,
                };
                if (actualLength != expectedLength)
                {
                    return false;
                }

                int index = 0;
                foreach (JsonElement item in expected.EnumerateArray())
                {
                    object? actualItem = actual switch
                    {
                        string[] strings => strings[index],
                        object[] values => values[index],
                        _ => null,
                    };
                    if (!Matches(item, actualItem))
                    {
                        return false;
                    }
                    index++;
                }
                return true;
            }
            default:
                return false;
        }
    }

    private static string DescribeActual(object? actual)
    {
        if (ReferenceEquals(actual, PanicMarker.Instance))
        {
            return "PANIC";
        }
        return actual switch
        {
            null => "null",
            string text => JsonSerializer.Serialize(text),
            string[] strings => JsonSerializer.Serialize(strings),
            object[] values => JsonSerializer.Serialize(values),
            _ => Convert.ToString(actual, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    private void Fail(string message)
    {
        _failureCount++;
        if (_failures.Count < MaxFailures)
        {
            _failures.Add(message);
        }
    }

    private sealed class PanicMarker
    {
        public static readonly PanicMarker Instance = new();

        private PanicMarker()
        {
        }
    }
}
