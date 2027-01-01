// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics_generated.go.

using System.Globalization;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Generators.Diagnostics;

internal static class GoDiagnosticsParser
{
    private static readonly Regex MessagePattern = new(
        "^var (?<name>[A-Za-z_][A-Za-z0-9_]*) = &Message\\{code: (?<code>-?[0-9]+), category: Category(?<category>Warning|Error|Suggestion|Message), key: \"(?<key>(?:\\\\.|[^\"\\\\])*)\", text: \"(?<text>(?:\\\\.|[^\"\\\\])*)\"(?<flags>(?:, (?:reportsUnnecessary|elidedInCompatibilityPyramid|reportsDeprecated): true)*)\\}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FlagPattern = new(
        ", (?<name>[A-Za-z]+): true",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ReferencePattern = new(
        "^&(?<name>[A-Za-z_][A-Za-z0-9_]*),$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static GoDiagnosticsDocument Parse(string source)
    {
        var lines = source.Split('\n');
        var messages = new List<DiagnosticRecord>();
        var references = new List<string>();
        var inAllMessages = false;
        var sawAllMessagesDeclaration = false;

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var lineNumber = lineIndex + 1;
            var line = lines[lineIndex].TrimEnd('\r');

            if (!inAllMessages && line == "var allMessages = [...]**Message{")
            {
                if (sawAllMessagesDeclaration)
                {
                    throw ParseError(lineNumber, "duplicate allMessages declaration");
                }

                sawAllMessagesDeclaration = true;
                inAllMessages = true;
                continue;
            }

            if (inAllMessages)
            {
                var trimmedLine = line.TrimStart('\t', ' ');
                if (trimmedLine == "}")
                {
                    inAllMessages = false;
                    continue;
                }

                var referenceMatch = ReferencePattern.Match(trimmedLine);
                if (!referenceMatch.Success)
                {
                    throw ParseError(lineNumber, $"unexpected allMessages entry: {line}");
                }

                references.Add(referenceMatch.Groups["name"].Value);
                continue;
            }

            if (!line.StartsWith("var ", StringComparison.Ordinal) || line.Contains("= &Message{", StringComparison.Ordinal) is false)
            {
                continue;
            }

            var match = MessagePattern.Match(line);
            if (!match.Success)
            {
                throw ParseError(lineNumber, "malformed generated diagnostic message");
            }

            if (!int.TryParse(match.Groups["code"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code))
            {
                throw ParseError(lineNumber, "diagnostic code does not fit in Int32");
            }

            if (!Enum.TryParse<DiagnosticCategory>(match.Groups["category"].Value, ignoreCase: false, out var category) ||
                !Enum.IsDefined(category))
            {
                throw ParseError(lineNumber, $"unknown diagnostic category {match.Groups["category"].Value}");
            }

            var reportsUnnecessary = false;
            var elidedInCompatibilityPyramid = false;
            var reportsDeprecated = false;
            var flags = match.Groups["flags"].Value;
            var consumedLength = 0;
            foreach (Match flagMatch in FlagPattern.Matches(flags))
            {
                if (flagMatch.Index != consumedLength)
                {
                    throw ParseError(lineNumber, "malformed diagnostic flag list");
                }

                consumedLength += flagMatch.Length;
                switch (flagMatch.Groups["name"].Value)
                {
                    case "reportsUnnecessary" when !reportsUnnecessary:
                        reportsUnnecessary = true;
                        break;
                    case "elidedInCompatibilityPyramid" when !elidedInCompatibilityPyramid:
                        elidedInCompatibilityPyramid = true;
                        break;
                    case "reportsDeprecated" when !reportsDeprecated:
                        reportsDeprecated = true;
                        break;
                    default:
                        throw ParseError(lineNumber, $"duplicate or unsupported diagnostic flag {flagMatch.Groups["name"].Value}");
                }
            }

            if (consumedLength != flags.Length)
            {
                throw ParseError(lineNumber, "malformed diagnostic flag list");
            }

            messages.Add(new DiagnosticRecord(
                GoName: match.Groups["name"].Value,
                Code: code,
                Category: category,
                Key: GoStringLiteral.Unescape(match.Groups["key"].Value, lineNumber),
                Text: GoStringLiteral.Unescape(match.Groups["text"].Value, lineNumber),
                ReportsUnnecessary: reportsUnnecessary,
                ElidedInCompatibilityPyramid: elidedInCompatibilityPyramid,
                ReportsDeprecated: reportsDeprecated));
        }

        if (inAllMessages)
        {
            throw new FormatException("Unterminated allMessages declaration.");
        }

        if (!sawAllMessagesDeclaration)
        {
            throw new FormatException("Missing allMessages declaration.");
        }

        return new GoDiagnosticsDocument(messages, references);
    }

    private static FormatException ParseError(int lineNumber, string message) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Invalid diagnostics_generated.go on line {lineNumber}: {message}."));
}
