// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/semver.
// Apache-2.0 modifications for TypeScriptCS: compares observable Semver behavior with Go 1.27.4.

using System.Text;
using TypeScriptCS.Semver;
using Version = TypeScriptCS.Semver.Version;

namespace TypeScriptCS.Verify.Semver;

internal sealed class DifferentialVerifier
{
    private const int MaxFailures = 25;

    private readonly OracleClient _oracle;
    private readonly List<string> _failures = [];
    private readonly Dictionary<string, (ParseObservation Expected, ParseObservation Actual)> _parseObservations =
        new(StringComparer.Ordinal);
    private int _failureCount;

    public DifferentialVerifier(OracleClient oracle)
    {
        _oracle = oracle;
    }

    public int RecordCount { get; private set; }

    public void Verify()
    {
        string[] versionInputs = BuildVersionInputs().ToArray();
        foreach (string input in versionInputs)
        {
            ParseObservation expected = VerifyParse(input);
            VerifyMustParse(input, expected);
        }

        string[] validVersionTexts = versionInputs
            .Where(text =>
                _parseObservations[text].Expected.Ok &&
                _parseObservations[text].Actual.Ok)
            .ToArray();
        VerifyComparisons(validVersionTexts);

        string[] rangeInputs = BuildRangeInputs().ToArray();
        VerifyRanges(rangeInputs, validVersionTexts);
        VerifyFoldSweep();
        VerifySpaceSweep();

        ThrowIfFailed();
    }

    private ParseObservation VerifyParse(string text)
    {
        OracleResponse expectedResponse = _oracle.Send(new OracleRequest
        {
            Op = "parse",
            Text = text,
        });
        RecordCount++;
        ParseObservation expected = ParseObservation.FromOracle(expectedResponse);

        ParseObservation actual;
        try
        {
            (Version version, Exception? error) = Version.TryParseVersion(text);
            actual = ParseObservation.FromCSharp(version.ToString(), error);
        }
        catch (Exception exception)
        {
            actual = new ParseObservation(false, string.Empty, "exception", exception.Message);
        }

        _parseObservations[text] = (expected, actual);
        if (!expected.Equals(actual))
        {
            Fail($"parse({Version.GoQuote(text)}): expected {expected}, actual {actual}");
        }
        return expected;
    }

    private void VerifyMustParse(string text, ParseObservation expectedParse)
    {
        OracleResponse expected = _oracle.Send(new OracleRequest
        {
            Op = "must_parse",
            Text = text,
        });
        RecordCount++;

        if (expected.Ok)
        {
            try
            {
                string actual = Version.MustParse(text).ToString();
                if (actual != expected.Value)
                {
                    Fail($"MustParse({Version.GoQuote(text)}): expected {expected.Value}, actual {actual}");
                }
                else if (!expectedParse.Ok)
                {
                    Fail($"MustParse({Version.GoQuote(text)}): oracle panic/result disagreement");
                }
            }
            catch (Exception exception)
            {
                Fail($"MustParse({Version.GoQuote(text)}): oracle succeeded with {expected.Value}, C# threw {exception.Message}");
            }
            return;
        }

        string expectedPanic = expected.Panic ?? expected.ErrorMessage;
        try
        {
            string actual = Version.MustParse(text).ToString();
            Fail($"MustParse({Version.GoQuote(text)}): oracle panicked with {expectedPanic}, C# returned {actual}");
        }
        catch (Exception exception)
        {
            if (!string.Equals(exception.Message, expectedPanic, StringComparison.Ordinal))
            {
                Fail($"MustParse({Version.GoQuote(text)}): expected panic {Version.GoQuote(expectedPanic)}, actual {Version.GoQuote(exception.Message)}");
            }
        }
    }

    private void VerifyComparisons(string[] validVersionTexts)
    {
        var versions = new List<(string? Text, Version? Value)>
        {
            (null, null),
        };
        foreach (string text in validVersionTexts)
        {
            (Version version, Exception? error) = Version.TryParseVersion(text);
            if (error is not null)
            {
                Fail($"Internal comparison setup failed to parse {Version.GoQuote(text)}: {error.Message}");
                continue;
            }
            versions.Add((text, version));
        }

        foreach ((string? leftText, Version? left) in versions)
        {
            foreach ((string? rightText, Version? right) in versions)
            {
                int actual = Version.Compare(left, right);
                OracleResponse expected = _oracle.Send(new OracleRequest
                {
                    Op = "compare",
                    Left = leftText,
                    Right = rightText,
                });
                RecordCount++;
                if (!expected.Ok)
                {
                    Fail($"compare({leftText ?? "nil"}, {rightText ?? "nil"}): oracle error {expected.ErrorMessage}");
                    continue;
                }
                if (expected.Comparison != actual)
                {
                    Fail($"compare({leftText ?? "nil"}, {rightText ?? "nil"}): expected {expected.Comparison}, actual {actual}");
                }
            }
        }
    }

    private void VerifyRanges(string[] rangeInputs, string[] validVersionTexts)
    {
        var versions = new List<(string? Text, Version? Value)>
        {
            (null, null),
        };
        foreach (string text in validVersionTexts)
        {
            (Version version, Exception? error) = Version.TryParseVersion(text);
            if (error is null)
            {
                versions.Add((text, version));
            }
        }

        string?[] versionTexts = versions.Select(item => item.Text).ToArray();
        foreach (string rangeText in rangeInputs)
        {
            OracleResponse expected = _oracle.Send(new OracleRequest
            {
                Op = "range",
                Text = rangeText,
                Versions = versionTexts,
            });
            RecordCount++;

            VersionRange range = default;
            bool ok = false;
            string canonical = string.Empty;
            bool[] tests = [];
            string? exceptionMessage = null;
            try
            {
                (range, ok) = VersionRange.TryParseVersionRange(rangeText);
                canonical = range.ToString();
                tests = versions.Select(item => range.Test(item.Value)).ToArray();
            }
            catch (Exception exception)
            {
                exceptionMessage = exception.Message;
            }

            if (exceptionMessage is not null)
            {
                Fail($"range({Version.GoQuote(rangeText)}): C# threw {exceptionMessage}");
                continue;
            }

            if (expected.Ok != ok || !string.Equals(expected.Value, canonical, StringComparison.Ordinal))
            {
                Fail(
                    $"range({Version.GoQuote(rangeText)}) header: expected ok={expected.Ok}, value={Version.GoQuote(expected.Value)}; " +
                    $"actual ok={ok}, value={Version.GoQuote(canonical)}");
            }

            bool[] expectedTests = expected.Tests ?? [];
            if (expectedTests.Length != tests.Length)
            {
                Fail(
                    $"range({Version.GoQuote(rangeText)}) test count: expected {expectedTests.Length}, actual {tests.Length}");
                continue;
            }

            for (int index = 0; index < tests.Length; index++)
            {
                if (expectedTests[index] == tests[index])
                {
                    continue;
                }
                Fail(
                    $"range({Version.GoQuote(rangeText)}).Test({versions[index].Text ?? "nil"}): " +
                    $"expected {expectedTests[index]}, actual {tests[index]}");
                break;
            }
        }
    }

    private void VerifyFoldSweep()
    {
        OracleResponse expected = _oracle.Send(new OracleRequest
        {
            Op = "fold_sweep",
        });
        RecordCount++;
        if (!expected.Ok)
        {
            Fail("fold_sweep: oracle failed: " + expected.ErrorMessage);
            return;
        }

        var prereleaseRunes = new List<int>();
        var buildRunes = new List<int>();
        for (int codePoint = 0x80; codePoint <= 0x10FFFF; codePoint++)
        {
            if (codePoint is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }
            string text = char.ConvertFromUtf32(codePoint);
            if (Version.PrereleaseRegex.IsMatch(text))
            {
                prereleaseRunes.Add(codePoint);
            }
            if (Version.BuildRegex.IsMatch(text))
            {
                buildRunes.Add(codePoint);
            }
        }

        CompareSweep("fold_sweep.prerelease", expected.PrereleaseRunes ?? [], prereleaseRunes);
        CompareSweep("fold_sweep.build", expected.BuildRunes ?? [], buildRunes);
    }

    private void VerifySpaceSweep()
    {
        OracleResponse expected = _oracle.Send(new OracleRequest
        {
            Op = "space_sweep",
        });
        RecordCount++;
        if (!expected.Ok)
        {
            Fail("space_sweep: oracle failed: " + expected.ErrorMessage);
            return;
        }

        var trimmedRunes = new List<int>();
        for (int codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
        {
            if (codePoint is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }
            string text = char.ConvertFromUtf32(codePoint);
            if (VersionRange.TryParseVersionRange(text + "1.2.3" + text).Ok)
            {
                trimmedRunes.Add(codePoint);
            }
        }

        CompareSweep("space_sweep", expected.TrimSpaceRunes ?? [], trimmedRunes);
    }

    private void CompareSweep(string name, int[] expected, List<int> actual)
    {
        if (expected.Length == actual.Count && expected.SequenceEqual(actual))
        {
            return;
        }

        Fail(
            $"{name}: expected [{string.Join(", ", expected.Select(FormatCodePoint))}], " +
            $"actual [{string.Join(", ", actual.Select(FormatCodePoint))}]");
    }

    private static string FormatCodePoint(int value) => "U+" + value.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);

    private static IEnumerable<string> BuildVersionInputs()
    {
        var inputs = new List<string>
        {
            "0",
            "0.0",
            "0.0.0",
            "0.0.0-0",
            "0.0.0-alpha",
            "0.0.0-alpha.1",
            "0.0.0-0.3.7",
            "1.2.3-alpha.beta.11.zeta",
            "1.2.3+build.001",
            "1.2.3-alpha+build",
            "4294967295",
            "4294967295.4294967295.4294967295",
            "1.4294967295.3",
            "1.2.4294967295",
            "4294967296",
            "1.4294967296.3",
            "1.2.4294967296",
            "1.2.4294967296+build.1",
            "1.2.3-alpha.4294967295",
            "1.2.3-alpha.4294967296",
            "1.2.3-alpha.999999999999999999999999999999999999",
            "1.2.3-alpha.999999999999999999999999999999999998",
            "1.2.3-alpha.100000000000000000000000000000000000",
            "1.2.3-alpha.18446744073709551616",
            "1.2.3-9999999999999999999999999999999999999999999",
            "01.2.3",
            "1.02.3",
            "1.2.03",
            "1.2.3-0",
            "1.2.3-00",
            "1.2.3-01",
            "1.2.3-0a",
            "1.2.3-a-0",
            "1.2.3-",
            "1.2.3+",
            "1.2.3-.",
            "1.2.3-.a",
            "1.2.3-a.",
            "1.2.3-a..b",
            "1.2.3+a..b",
            "1.2.3+a.",
            "1.2.3-a+b+c",
            "+1.2.3",
            "V1.2.3",
            "v1.2.3",
            " 1.2.3",
            "1.2.3 ",
            "1.2.3\n",
            "1.2.3\r",
            "1.2.3\t",
            "1.2.3\v",
            "1.2.3\u00A0",
            "1.2.3-\u212A",
            "1.2.3-\u017F",
            "1.2.3-\u0661",
            "1.2.3-a\u0000b",
            "x\u0001\"\\\n\r\t\b\f\v\u007F",
            "\u0080\u0085\u00A0\u200B\u2028\u3000\uE000\U0001F600",
            "\u2003-\u2004",
            "\"",
            "\\",
            "\n",
            "\r\n",
            "\0",
        };
        inputs.AddRange(UpstreamTestCases.AllVersionTexts());
        inputs.AddRange(GenerateRandomStrings(
            count: 1_200,
            maxLength: 36,
            alphabet:
            [
                "0", "1", "2", "9", "a", "b", "k", "s", "x", "X", "A", "Z", "-", ".", "+", " ",
                "\t", "\n", "\r", "\f", "\v", "_", "", "^", "~", "<", ">", "=", "|", "\"", "\\",
                "\0", "\u007F", "\u0080", "\u00A0", "\u017F", "\u0661", "\u2003", "\u2028", "\u212A",
                "\u3000", "\uE000", "\U0001F600",
            ]));
        return inputs.Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> BuildRangeInputs()
    {
        var inputs = new List<string>
        {
            "",
            " ",
            "\t\n\f\r ",
            "\v",
            "\u00A0",
            "*",
            "x",
            "X",
            "*.*",
            "*.*.*",
            "x.X.x",
            "||",
            " || ",
            " || || ",
            "1 || ",
            " || 1",
            "1 || || 2",
            "|| * - * || 1.2.3",
            "* - *",
            "1.0.0 - 2.0.0",
            "1.0.0 - *",
            "* - 2.0.0",
            "1 - 2",
            "1.2 - 2.3",
            "1.2 - 2.3.4",
            "1.2.3 - 2.3.4",
            "1.2.3-pre+build - 2.3.4+foo",
            " 1.2.3   -   2.3.4 ",
            "1.2.3\t-\t2.3.4",
            "1.2.3\n-\n2.3.4",
            "1.2.3\v-\v2.3.4",
            "1.2.3\u00A0-\u00A02.3.4",
            "1\t2",
            "1\n2",
            "1\f2",
            "1\r2",
            "1\v2",
            "1\u00A02",
            "\u00A01\u00A0",
            "\u20031\u2003",
            "1\u20032",
            ">= 1.2.3",
            "< 2",
            "= 1.2",
            "^ 1",
            "~ 1.2",
            "<= 3.8.0",
            "> 3.8.0",
            ">=1.2.3 <2.0.0",
            ">=1.2.3\t<2.0.0",
            ">=1.2.3\n<2.0.0",
            ">=1.2.3\f<2.0.0",
            ">=1.2.3\r<2.0.0",
            ">=1.2.3\v<2.0.0",
            ">=1.2.3\u00A0<2.0.0",
            "^4294967295.0.0",
            "^0.4294967295.0",
            "^0.0.4294967295",
            "~4294967295.1",
            ">=4294967295",
            "<=4294967295",
            ">4294967295",
            "<4294967295",
            "=4294967295",
            "4294967295 - 4294967295",
            "4294967295 - 4294967295.1",
            "1.2.3 - 4294967295.*",
            "4294967296",
            "~4294967296",
            ">=1.2.4294967296",
            "01",
            "1.02",
            "1.2.03",
            "1.2.3-01",
            "1.2.3-00.alpha",
            "1.2.3-.",
            "1.2.3-.a",
            "1.2.3-a..b",
            "1.2.3+.",
            "1.2.3-a.",
            "^1.2.3-.",
            ">=1.2.3-.a",
            ">=1.2.x-pre+build",
            "=1.2.x-pre+build",
            "<1.x-pre+build",
            "<=1.x-pre+build",
            ">1.x-pre+build",
            "~1.x-pre+build",
            "^1.x-pre+build",
            "1.2.3-\u212A",
            "1.2.3-\u017F",
            "1.2.3 || 2.3.4 - 3.0.0 || ^4.0.0-beta.1",
            "not-a-range",
            "1.2.3-\u0661",
            "1.2.3+a||b",
        };
        inputs.AddRange(UpstreamTestCases.AllRangeTexts());

        string[] operators = ["", "=", "<", "<=", ">", ">=", "~", "^"];
        string[] partials =
        [
            "0", "1", "2", "4294967295", "4294967296", "*", "x", "X", "0.0", "0.1", "1.0", "1.2",
            "4294967295.0", "1.2.3", "1.2.*", "1.*", "1.x.x", "1.2.3-0", "1.2.3-alpha.1",
            "1.2.3+build.5", "1.2.3-a+b", "1.2.3-", "01", "1.02", "1.2.3-01", "1.2.3-.", "1.2.3+.",
        ];
        foreach (string comparatorOperator in operators)
        {
            foreach (string partial in partials)
            {
                inputs.Add(comparatorOperator + partial);
                inputs.Add(comparatorOperator + " " + partial);
            }
        }
        foreach (string left in partials.Take(18))
        {
            foreach (string right in partials.Take(12))
            {
                inputs.Add(left + " - " + right);
            }
        }
        inputs.AddRange(GenerateRandomStrings(
            count: 800,
            maxLength: 42,
            alphabet:
            [
                "0", "1", "2", "9", "a", "b", "k", "s", "x", "X", "-", ".", "+", "*", " ", "\t", "\n",
                "\r", "\f", "\v", "^", "~", "<", ">", "=", "|", "||", "\u00A0", "\u017F", "\u212A",
                "\u2003", "\u2028", "\u3000", "\uE000", "\U0001F600",
            ]));
        return inputs.Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> GenerateRandomStrings(int count, int maxLength, string[] alphabet)
    {
        ulong state = 0x5E4F_1234_9E37_79B9UL;
        for (int index = 0; index < count; index++)
        {
            state = unchecked((state * 6364136223846793005UL) + 1442695040888963407UL);
            int length = (int)((state >> 32) % (ulong)(maxLength + 1));
            var builder = new StringBuilder(length);
            for (int position = 0; position < length; position++)
            {
                state = unchecked((state * 6364136223846793005UL) + 1442695040888963407UL);
                int alphabetIndex = (int)((state >> 24) % (ulong)alphabet.Length);
                builder.Append(alphabet[alphabetIndex]);
            }
            yield return builder.ToString();
        }
    }

    private void Fail(string message)
    {
        _failureCount++;
        if (_failures.Count < MaxFailures)
        {
            _failures.Add(message);
        }
    }

    private void ThrowIfFailed()
    {
        if (_failureCount == 0)
        {
            return;
        }

        var message = new StringBuilder();
        message.Append(_failureCount);
        message.Append(" semver differential check(s) failed.");
        foreach (string failure in _failures)
        {
            message.AppendLine();
            message.Append("  ");
            message.Append(failure);
        }
        throw new InvalidDataException(message.ToString());
    }

    private sealed record ParseObservation(bool Ok, string Value, string ErrorKind, string ErrorMessage)
    {
        internal static ParseObservation FromOracle(OracleResponse response)
        {
            return new ParseObservation(
                response.Ok,
                response.Value,
                response.ErrorKind,
                response.ErrorMessage);
        }

        internal static ParseObservation FromCSharp(string value, Exception? error)
        {
            if (error is null)
            {
                return new ParseObservation(true, value, "none", string.Empty);
            }

            string kind = error switch
            {
                SemverParseError => "semver",
                OverflowException => "range",
                FormatException => "syntax",
                _ => "other:" + error.GetType().FullName,
            };
            return new ParseObservation(false, value, kind, error.Message);
        }
    }
}
