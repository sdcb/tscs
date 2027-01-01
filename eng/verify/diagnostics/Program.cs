// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go and diagnostics_test.go.

using System.Globalization;
using System.Numerics;
using System.Text;

namespace TypeScriptCS.Diagnostics.Verify;

internal static class Program
{
    private static void Main()
    {
        VerifyFormat();
        VerifyInvalidPlaceholders();
        VerifyStringifyArgs();
        VerifyLocalizationAndMessages();
        Console.WriteLine("Diagnostics formatting verification passed.");
    }

    private static void VerifyFormat()
    {
        var unchanged = new string("Identifier expected.".ToCharArray());
        CheckReference(DiagnosticMessages.Format(unchanged), unchanged, "empty args return original text");
        CheckReference(DiagnosticMessages.Format("{0}", Array.Empty<string>()), "{0}", "empty array returns original text");
        CheckEqual(DiagnosticMessages.Format("{0}", (string[]?)null), "{0}", "null args keep placeholder");
        CheckEqual(DiagnosticMessages.Format("{0}", ")"), ")", "single placeholder");
        CheckEqual(DiagnosticMessages.Format("{0} expected.", ")"), ") expected.", "upstream single argument");
        CheckEqual(
            DiagnosticMessages.Format(
                "The parser expected to find a '{1}' to match the '{0}' token here.",
                "{",
                "}"),
            "The parser expected to find a '}' to match the '{' token here.",
            "upstream multiple arguments");
        CheckEqual(DiagnosticMessages.Format("{0}-{0}", "x"), "x-x", "repeated placeholder");
        CheckEqual(DiagnosticMessages.Format("{1}:{0}", "a", "b"), "b:a", "reordered placeholders");
        CheckEqual(DiagnosticMessages.Format("{00}/{0001}", "zero", "one"), "zero/one", "leading-zero indices");
        CheckEqual(DiagnosticMessages.Format("{{0}}", "x"), "{x}", "nested braces");
        CheckEqual(DiagnosticMessages.Format("{{{0}}}", "x"), "{{x}}", "multiple surrounding braces");
        CheckEqual(DiagnosticMessages.Format("{0}{1}", "a", "b"), "ab", "adjacent placeholders");
        CheckEqual(DiagnosticMessages.Format("<{0}>", string.Empty), "<>", "empty argument");
        CheckEqual(DiagnosticMessages.Format("{1}", "a", "b", "c"), "b", "unused arguments");
        CheckEqual(DiagnosticMessages.Format("a{0}b", "$1$&{1}\\x"), "a$1$&{1}\\xb", "replacement is literal and not rescanned");
        CheckEqual(
            DiagnosticMessages.Format("{x} {+0} {-0} { 0} {0 } {\u0660} {} {0 {1", "a"),
            "{x} {+0} {-0} { 0} {0 } {\u0660} {} {0 {1",
            "non-matching brace forms remain unchanged");
        CheckEqual(DiagnosticMessages.Format("bad\uD800-{0}", "ok"), "bad\uD800-ok", "template invalid surrogate is unchanged");

        var invalidArgument = "\uD800";
        CheckEqual(DiagnosticMessages.Format("{0}", invalidArgument), "\uFFFD", "single unpaired surrogate");
        CheckEqual(invalidArgument, "\uD800", "caller argument array elements are not mutated");
        CheckEqual(DiagnosticMessages.Format("{0}", "\uD800\uD801"), "\uFFFD", "consecutive invalid run collapses");
        CheckEqual(DiagnosticMessages.Format("{0}", "\uDC00\uDBFF"), "\uFFFD", "consecutive low/high run collapses");
        CheckEqual(DiagnosticMessages.Format("{0}", "a\uD800\uD801b"), "a\uFFFDb", "invalid run between valid text");
        CheckEqual(DiagnosticMessages.Format("{0}", "a\uD800b\uDC00c"), "a\uFFFDb\uFFFDc", "ASCII resets invalid run");
        CheckEqual(DiagnosticMessages.Format("{0}", "\uD800a\uD801"), "\uFFFD" + "a" + "\uFFFD", "separated invalid runs");
        CheckEqual(DiagnosticMessages.Format("{0}", "\uD83D\uDE00"), "\uD83D\uDE00", "valid surrogate pair is unchanged");
        CheckEqual(DiagnosticMessages.Format("{0}", "\uFFFD"), "\uFFFD", "valid replacement character is unchanged");
        CheckEqual(DiagnosticMessages.Format("{0}/{1}", "\uD800", "ok"), "\uFFFD/ok", "normalization applies per argument");

        var originalArgs = new[] { "\uD800" };
        CheckEqual(DiagnosticMessages.Format("{0}", originalArgs), "\uFFFD", "invalid argument is normalized");
        CheckEqual(originalArgs[0], "\uD800", "Go SameMap semantics do not mutate input slice");
    }

    private static void VerifyInvalidPlaceholders()
    {
        CheckEqual(DiagnosticMessages.Format("{9}", Array.Empty<string>()), "{9}", "no args skips placeholder validation");
        CheckInvalidFormat("{1}", "a");
        CheckInvalidFormat("{2}", "a", "b");
        CheckInvalidFormat("{0}{2}", "a", "b");
        CheckInvalidFormat("{9223372036854775807}", "a");
        CheckInvalidFormat("{9223372036854775808}", "a");
        CheckInvalidFormat("{999999999999999999999999999999999999999999999999999999999999}", "a");

        var zeros = new string('0', 100);
        CheckEqual(DiagnosticMessages.Format("{" + zeros + "1}", "a", "b"), "b", "long leading-zero index");
        CheckEqual(DiagnosticMessages.Format("{" + zeros + "0}", "a"), "a", "long leading-zero zero index");
    }

    private static void VerifyStringifyArgs()
    {
        Check(DiagnosticMessages.StringifyArgs() is null, "no arguments produce nil-equivalent result");
        Check(DiagnosticMessages.StringifyArgs((object?[]?)null) is null, "null arguments produce nil-equivalent result");
        Check(DiagnosticMessages.StringifyArgs(Array.Empty<object?>()) is null, "empty arguments produce nil-equivalent result");

        var args = new object?[]
        {
            "plain",
            null,
            true,
            false,
            (sbyte)-42,
            (short)-42,
            -42,
            -42L,
            (byte)7,
            (ushort)7,
            7u,
            7ul,
            (nint)(-42),
            (nuint)42,
            'a',
            new Rune(97),
            0d,
            -0d,
            1d,
            -1d,
            0.1d,
            0.0001d,
            0.00001d,
            0.0001234d,
            1e6,
            1e5,
            1234567.0d,
            -1234567.89d,
            1.2345678901234567d,
            1e20,
            1e-7,
            double.MaxValue,
            double.Epsilon,
            double.NaN,
            double.PositiveInfinity,
            double.NegativeInfinity,
            0.1f,
            1e6f,
            1e-5f,
            float.MaxValue,
            float.Epsilon,
            float.NaN,
            float.PositiveInfinity,
            float.NegativeInfinity,
            Category.Warning,
            Category.Error,
            Category.Suggestion,
            Category.Message,
            (Category)4,
            new Key("some_key"),
            DiagnosticMessages.IdentifierExpected,
            123.45m,
            BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture),
            new InvalidOperationException("boom"),
            new byte[] { 1, 2 },
            new[] { "a", "b" },
            new List<int> { 1, 2, 3 },
            Array.Empty<int>(),
            new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 },
            new CustomValue(),
            string.Empty,
        };

        var expected = new[]
        {
            "plain",
            "<nil>",
            "true",
            "false",
            "-42",
            "-42",
            "-42",
            "-42",
            "7",
            "7",
            "7",
            "7",
            "-42",
            "42",
            "97",
            "97",
            "0",
            "-0",
            "1",
            "-1",
            "0.1",
            "0.0001",
            "1e-05",
            "0.0001234",
            "1e+06",
            "100000",
            "1.234567e+06",
            "-1.23456789e+06",
            "1.2345678901234567",
            "1e+20",
            "1e-07",
            "1.7976931348623157e+308",
            "5e-324",
            "NaN",
            "+Inf",
            "-Inf",
            "0.1",
            "1e+06",
            "1e-05",
            "3.4028235e+38",
            "1e-45",
            "NaN",
            "+Inf",
            "-Inf",
            "CategoryWarning",
            "CategoryError",
            "CategorySuggestion",
            "CategoryMessage",
            "Category(4)",
            "some_key",
            "Identifier expected.",
            "123.45",
            "123456789012345678901234567890",
            "boom",
            "[1 2]",
            "[a b]",
            "[1 2 3]",
            "[]",
            "map[a:1 b:2]",
            "custom",
            string.Empty,
        };

        var actual = DiagnosticMessages.StringifyArgs(args);
        Check(actual is not null, "non-empty arguments produce result");
        CheckEqual(actual!.Length, expected.Length, "stringified argument count");
        for (var index = 0; index < expected.Length; index++)
        {
            CheckEqual(actual[index], expected[index], $"StringifyArgs[{index}] ({args[index] ?? "<null>"})");
        }

        var stringArgument = new string("same".ToCharArray());
        var stringified = DiagnosticMessages.StringifyArgs(stringArgument)!;
        CheckReference(stringified[0], stringArgument, "string argument is preserved verbatim");
    }

    private static void VerifyLocalizationAndMessages()
    {
        CheckEqual(DiagnosticMessages.IdentifierExpected.Localize(null), "Identifier expected.", "default locale");
        CheckEqual(DiagnosticMessages.IdentifierExpected.Localize(string.Empty), "Identifier expected.", "empty locale");
        CheckEqual(DiagnosticMessages.IdentifierExpected.Localize("en"), "Identifier expected.", "English locale");
        CheckEqual(DiagnosticMessages.IdentifierExpected.Localize("af-ZA"), "Identifier expected.", "unknown locale fallback");
        CheckEqual(DiagnosticMessages.X0Expected.Localize(null), "'{0}' expected.", "no args leave placeholders intact");
        CheckEqual(DiagnosticMessages.X0Expected.Localize(null, ")"), "')' expected.", "message localize one argument");
        CheckEqual(DiagnosticMessages.X0Expected.Localize("en", 12), "'12' expected.", "message localize integer argument");
        CheckEqual(
            DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere.Localize(null, "{", "}"),
            "The parser expected to find a '}' to match the '{' token here.",
            "message localize multiple arguments");
        CheckEqual(DiagnosticMessages.X0Expected.Format(")"), "')' expected.", "message English Format");
        CheckEqual(DiagnosticMessages.NewAdHocMessage("{0}!").Localize(null, "ok"), "ok!", "ad hoc localize");

        CheckEqual(
            DiagnosticMessages.Localize(null, null, "Identifier_expected_1003"),
            "Identifier expected.",
            "lookup by key");
        CheckEqual(
            DiagnosticMessages.Localize(null, null, "_0_expected_1005", ")"),
            "')' expected.",
            "lookup by key with args");
        CheckEqual(
            DiagnosticMessages.Localize(null, DiagnosticMessages.X0Expected, "ignored_key", ")"),
            "')' expected.",
            "message takes precedence over key");

        CheckThrows(
            () => DiagnosticMessages.Localize(null, null, "missing_key"),
            "Unknown diagnostic message: missing_key");
        CheckThrows(
            () => DiagnosticMessages.Localize(null, null, default),
            "Unknown diagnostic message: ");

        foreach (var message in DiagnosticMessages.AllMessages)
        {
            CheckEqual(message.Localize(null), message.Text, $"English localize for {message.Key}");
            CheckEqual(message.Format(), message.Text, $"English format for {message.Key}");
            CheckEqual(
                DiagnosticMessages.Localize(null, null, message.Key),
                message.Text,
                $"key lookup for {message.Key}");
        }
    }

    private static void CheckInvalidFormat(string text, params string[] args)
    {
        CheckThrows(() => DiagnosticMessages.Format(text, args), "Invalid formatting placeholder");
    }

    private static void CheckThrows(Action action, string expectedMessage)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException exception) when (exception.Message == expectedMessage)
        {
            return;
        }

        throw new InvalidOperationException($"Expected InvalidOperationException({expectedMessage}).");
    }

    private static void CheckEqual<T>(T actual, T expected, string description)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidOperationException($"{description}: expected [{expected}], found [{actual}].");
        }
    }

    private static void CheckReference<T>(T actual, T expected, string description)
        where T : class
    {
        if (!ReferenceEquals(actual, expected))
        {
            throw new InvalidOperationException($"{description}: references differ.");
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Check failed: {description}.");
        }
    }

    private sealed class CustomValue
    {
        public override string ToString() => "custom";
    }
}
