// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/scanner/scanner.go, scanner_test.go, and regexp.go.
// Apache-2.0 modifications: deterministic regression corpus for rescans, JSDoc, and literal offsets.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Rescan.Verify;

internal static class Cases
{
    private const int EscapeString = 1 << 0;
    private const int EscapeReportErrors = 1 << 1;
    private const int EscapeRegularExpression = 1 << 2;
    private const int EscapeAnnexB = 1 << 3;
    private const int EscapeAnyUnicodeMode = 1 << 4;
    private const int EscapeAtomEscape = 1 << 5;

    internal static List<ProbeCase> Build()
    {
        var cases = new List<ProbeCase>();
        int sequence = 0;

        void Add(
            string label,
            string mode,
            string text,
            int prescans = 0,
            bool flag = false,
            int valueOffset = 0,
            int flags = 0,
            int variant = 0,
            bool skipTrivia = true)
        {
            cases.Add(new ProbeCase
            {
                Name = $"{label}-{sequence++.ToString(CultureInfo.InvariantCulture)}",
                Mode = mode,
                Text = text,
                Prescans = prescans,
                Flag = flag,
                ValueOffset = valueOffset,
                Flags = flags,
                Variant = variant,
                SkipTrivia = skipTrivia,
            });
        }

        AddEscapeAndTemplateCases(Add);
        AddRescanCases(Add);
        AddJsxCases(Add);
        AddJSDocCases(Add);
        AddLiteralOffsetCases(Add);
        AddRegexpImplementedCases(Add);
        AddDeterministicMixedCases(Add);
        return cases;
    }

    private delegate void AddCase(
        string label,
        string mode,
        string text,
        int prescans = 0,
        bool flag = false,
        int valueOffset = 0,
        int flags = 0,
        int variant = 0,
        bool skipTrivia = true);

    private static void AddEscapeAndTemplateCases(AddCase add)
    {
        string[] tails =
        [
            "0", "00", "01", "07", "08", "09", "1", "12", "123", "377", "477",
            "8", "9", "b", "t", "n", "v", "f", "r", "'", "\"", "a", "z", "_", "$",
            "é", "🦀", "x41", "x4z", "x4", "x",
            "u0041", "uD800", "uDC00", "uD83E\\uDD80", "uD800\\uDC00", "uD800\\u{DC00}",
            "u{1F980}", "u{D800}", "u{D83E}\\u{DD80}", "u{bad}", "u{110000}", "u{}", "u12", "u",
            "\r\n", "\n", "\r", "\u2028", "\u2029", string.Empty,
        ];

        foreach (string tail in tails)
        {
            string escaped = "\\" + tail;
            string label = $"escape-{ToHexLabel(tail)}";
            add($"{label}-double", "scan", "\"" + escaped + "\"");
            add($"{label}-single", "scan", "'" + escaped + "'");
            add($"{label}-template", "scan", "`" + escaped + "`");
        }

        string[] extraStrings =
        [
            "\"plain\"",
            "'plain'",
            "\"é中🦀\"",
            "\"\\uD800\"",
            "\"\\uD83E\\uDD80\"",
            "\"\\uD800\\uDC00\"",
            "\"\\uD800\\u{DC00}\"",
            "\"\\u{D83E}\\u{DD80}\"",
            "\"\\u{D800}\"",
            "\"a\\\nb\"",
            "\"a\\\rb\"",
            "\"a\\\u2028b\"",
            "\"a\\\u2029b\"",
            "\"unterminated",
            "\"unterminated\nnext",
            "'unterminated\rnext",
            "\"\\",
            "'\\",
            "\"\"",
            "''",
        ];
        foreach (string text in extraStrings)
        {
            add($"string-extra-{ToHexLabel(text)}", "scan", text);
        }

        string[] templates =
        [
            "``",
            "`plain`",
            "`é中🦀`",
            "`a${b}c`",
            "`a\r\nb`",
            "`a\rb`",
            "`a\nb`",
            "`a\u2028b`",
            "`a\u2029b`",
            "`a$b`",
            "`a$${b}`",
            "`unterminated",
            "`unterminated\r\nnext",
            "`\\",
            "`${",
            "`${x}`",
            "tag`plain`",
        ];
        foreach (string text in templates)
        {
            add($"template-extra-{ToHexLabel(text)}", "scan", text);
        }

        string[] templateSequences =
        [
            "`a${x}c`",
            "`a${x\\u0041}c`",
            "`a${x}tail`",
            "`a${x}\\n`",
            "`a${x}\\x4z`",
            "`a${x}\\u12`",
            "`a${x}\\8`",
            "`a${x}\\01`",
            "`a${x}\\u{1F980}`",
            "`a${x}\\uD83E\\uDD80`",
            "`a${x}\\uD800`",
            "`a${x}\r\n`",
            "`a${x}\r`",
            "`a${x}m${y}tail`",
            "`a${x}m${y}\\x4z`",
            "`a${x+1}tail`",
            "`a${x}m${y\\u0041}tail`",
            "`é${x}🦀`",
            "`${x}`",
            "`${x}unterminated",
        ];
        foreach (string text in templateSequences)
        {
            foreach (bool isTagged in new[] { false, true })
            {
                add(
                    $"template-sequence-{ToHexLabel(text)}-tagged-{isTagged}",
                    "template-sequence",
                    text,
                    flag: isTagged,
                    variant: 0);
            }
        }

        string[] rescanTemplates =
        [
            "`plain`",
            "`\\x41`",
            "`\\x4z`",
            "`\\u12`",
            "`\\8`",
            "`\\01`",
            "`\\u{1F980}`",
            "`\\uD800`",
            "`\\uD83E\\uDD80`",
            "`a\r\nb`",
            "}tail`",
            "}\\x4z`",
            "}\\u12`",
            "}\\8`",
            "}\\01`",
            "}\\uD800`",
            "}mid${",
            "}`",
        ];
        foreach (string text in rescanTemplates)
        {
            foreach (bool isTagged in new[] { false, true })
            {
                add(
                    $"rescan-template-{ToHexLabel(text)}-tagged-{isTagged}",
                    "rescan-template",
                    text,
                    prescans: 1,
                    flag: isTagged);
            }
        }

        string[] identifiers =
        [
            "abc",
            "a-b",
            "a:b",
            "$x",
            "\\u0061bc",
            "a\\u{62}c",
            "a\\uD83E\\uDD80",
            "\\uD83E\\uDD80",
            "\\u{D83E}\\u{DD80}",
            "\\uD800",
            "\\uD800\\uDC00",
            "\\uD800\\u{DC00}",
            "\\u0030",
            "a\\u0030",
            "\\u{110000}",
            "\\u{}",
            "\\u12",
            "a\\u200C",
            "#foo",
            "é中🦀",
        ];
        foreach (string text in identifiers)
        {
            for (int variant = 0; variant <= 2; variant++)
            {
                add(
                    $"identifier-{ToHexLabel(text)}-variant-{variant}",
                    "identifier",
                    text,
                    flags: variant,
                    variant: variant);
            }
        }
    }

    private static void AddRescanCases(AddCase add)
    {
        (string Mode, string Text, int Prescans, bool Flag)[] rescanCases =
        [
            ("rescan-less", "<< 1", 1, false),
            ("rescan-less", "<<< 1", 1, false),
            ("rescan-less", "< 1", 1, false),
            ("rescan-greater", ">>= 1", 1, false),
            ("rescan-greater", ">>> 1", 1, false),
            ("rescan-greater", ">> 1", 1, false),
            ("rescan-greater", ">= 1", 1, false),
            ("rescan-greater", ">x", 1, false),
            ("rescan-greater", ">>>= 1", 1, false),
            ("rescan-asterisk-equals", "*= x", 1, false),
            ("rescan-asterisk-equals", "* 1", 1, false),
            ("rescan-hash", "#foo", 1, false),
            ("rescan-hash", "#\\u0061", 1, false),
            ("rescan-hash", "foo", 1, false),
            ("rescan-question", "?? 1", 1, false),
            ("rescan-question", "??= 1", 1, false),
            ("rescan-question", "? 1", 1, false),
        ];
        foreach ((string mode, string text, int prescans, bool flag) in rescanCases)
        {
            add($"{mode}-{ToHexLabel(text)}", mode, text, prescans: prescans, flag: flag);
        }

        string[] slashCases =
        [
            "/a/g", "/[/]/", "/\\//", "/=", "// comment", "/* block */", "/* open",
            "/[a-z]+/gi", "/\\u{1F600}/u", "/a\nb", "x /= y",
        ];
        foreach (string text in slashCases)
        {
            add($"slash-scan-{ToHexLabel(text)}", "scan", text);
        }

        add("raw-trivia", "scan", " \t// c\n/* b */\r\nx", skipTrivia: false);
        add("raw-conflict", "scan", "\n<<<<<<< ours\nleft\n=======\nright\n>>>>>>> branch\nend", skipTrivia: false);
        add("jsx-language-scan", "scan", "a </ b <!-- c", variant: 1);
    }

    private static void AddJsxCases(AddCase add)
    {
        string[] jsxTexts =
        [
            string.Empty,
            "</div>",
            "< div>",
            "{x}",
            "  \n <div>",
            " hello\nworld",
            " \n  world",
            "a > b } c",
            "\n<<<<<<< y",
            "<!-- c -->",
            "a\r\nb",
            "a\rb",
            "a\u2028b",
            "a\u2029b",
            "a\u00A0b",
            "a\u3000b",
            "🦀<x",
            "  ",
            "\n",
            "a$b",
            "text{more}",
            "text<more>",
            "  a\n  b\n  c",
        ];
        foreach (string text in jsxTexts)
        {
            foreach (bool allowMultiline in new[] { false, true })
            {
                add(
                    $"jsx-token-{ToHexLabel(text)}-multi-{allowMultiline}",
                    "jsx-token",
                    text,
                    flag: allowMultiline,
                    variant: 1);
                add(
                    $"jsx-rescan-{ToHexLabel(text)}-multi-{allowMultiline}",
                    "jsx-rescan",
                    text,
                    prescans: 1,
                    flag: allowMultiline,
                    variant: 1);
            }
        }

        add("jsx-rescan-raw-leading", "jsx-rescan", "  \n hello", prescans: 1, flag: true, variant: 1, skipTrivia: false);
        add("jsx-rescan-nonjsx", "jsx-rescan", "  word", prescans: 1, flag: true, variant: 0);
        add("jsx-rescan-eof", "jsx-rescan", string.Empty, prescans: 1, flag: true, variant: 1);

        string[] jsxIdentifiers =
        [
            "a-b c",
            "a:b c",
            "#a",
            "#foo",
            "a\\u0062-c",
            "a🦀-b",
            "a$b-c",
            "a--b",
            "a-1",
            "a-\\u0062",
            "keyword-class",
            "\\u0061-b",
            "a-🦀",
            "a ",
            "  spaced-name",
            "a-b:c",
            "1abc",
        ];
        foreach (string text in jsxIdentifiers)
        {
            add($"jsx-ident-{ToHexLabel(text)}", "jsx-identifier", text, prescans: 1, variant: 1);
        }

        string[] jsxAttributes =
        [
            "  'a\\nb'x",
            " 'raw' ",
            " \"a\\u0041\" z",
            " \r\n\t'line\nraw' q",
            " {x}",
            " 123",
            " /x/",
            string.Empty,
            "  ",
            " '\\uD800' z",
            " '🦀\\n' ",
            " '' x",
            " \"\" x",
            " 'unterminated",
        ];
        foreach (string text in jsxAttributes)
        {
            add($"jsx-attr-{ToHexLabel(text)}", "jsx-attribute", text, variant: 1);
        }

        string[] jsxAttrRescans =
        [
            " 'raw' y",
            "  \"a\\nb\" z",
            " foo",
            "  \r\n 'x' q",
            " {x}",
            " '' x",
            " '🦀' z",
            "  123",
        ];
        foreach (string text in jsxAttrRescans)
        {
            add($"jsx-attr-rescan-{ToHexLabel(text)}", "jsx-attribute-rescan", text, prescans: 1, variant: 1);
        }

        add("jsx-attr-rescan-raw", "jsx-attribute-rescan", " 'raw' y", prescans: 1, variant: 1, skipTrivia: false);
    }

    private static void AddJSDocCases(AddCase add)
    {
        string[] tokenTexts =
        [
            string.Empty,
            " \t\v\f\u00A0\u3000x",
            "\r\n\n\r",
            "abc-def $x 123 \x01",
            "@param {string} [name] (a), . < > = ` # *",
            "a\r\nb",
            "a\u2028b",
            " é 🦀",
            "a\\u0030",
            "foo:bar",
            "`",
            "{",
            "}",
            "#tag",
            "\u00A0\u2028\u2029",
            "* @see {@link X}",
        ];
        foreach (string text in tokenTexts)
        {
            add($"jsdoc-token-{ToHexLabel(text)}", "jsdoc-token", text);
            foreach (bool inBackticks in new[] { false, true })
            {
                add(
                    $"jsdoc-text-{ToHexLabel(text)}-backticks-{inBackticks}",
                    "jsdoc-text",
                    text,
                    flag: inBackticks);
            }
        }

        string[] textBoundaries =
        [
            "text @param",
            "text  @param",
            "text\t@param",
            "text\u00A0@param",
            "text\n@param",
            "text\r@param",
            "text\r\n@param",
            "email@example.com",
            "@param",
            " @param",
            "a{string}",
            "a @1 b",
            "a @_ b",
            "a @$ b",
            "a @é b",
            "a @🦀 b",
            "a @@x b",
            "a @{x}",
            "code @x ` raw @y",
            "`x` @tag",
            "a ` b @c",
            "text}",
            "text\u2028more",
            "text\u2029more",
            "text @param\r\n@see",
            "@tag",
            " @tag",
            "a\u00A0@tag",
            "a\n@tag",
            "a`@tag",
        ];
        foreach (string text in textBoundaries)
        {
            foreach (bool inBackticks in new[] { false, true })
            {
                add(
                    $"jsdoc-boundary-{ToHexLabel(text)}-backticks-{inBackticks}",
                    "jsdoc-text",
                    text,
                    flag: inBackticks);
            }
        }

        string[] followTexts =
        [
            "@x", "@_", "@$", "@é", "@🦀", "@𐐀", "@1", "@(", "@ ", "@\t", "@\u00A0",
            "@\n", "@\r\n", "@\u2028", "@", "x", "1", " ", string.Empty,
        ];
        foreach (string text in followTexts)
        {
            add($"jsdoc-follow-{ToHexLabel(text)}", "jsdoc-follow", text, prescans: text.StartsWith('@') ? 1 : 0);
        }

        add("jsdoc-follow-at-nonat", "jsdoc-follow", "1x", prescans: 1);
        add("jsdoc-follow-at-space-then", "jsdoc-follow", "@ x", prescans: 1);
    }

    private static void AddLiteralOffsetCases(AddCase add)
    {
        string[] contents =
        [
            string.Empty,
            "abc",
            "é",
            "é中🦀",
            "a\\nb",
            "\\x41",
            "\\x4z",
            "\\u0041",
            "\\u{1F980}",
            "\\uD83E\\uDD80",
            "\\uD800",
            "\\uD800x",
            "\\uD800\\uDC00",
            "\\uD800\\u{DC00}",
            "\\u{D83E}\\u{DD80}",
            "\\u{D800}",
            "\\8",
            "\\9",
            "\\0",
            "\\01",
            "\\08",
            "\\377",
            "\\477",
            "\\\r\nx",
            "\\\nx",
            "\\\rx",
            "\\\u2028x",
            "a\r\nb",
            "a\rb",
            "a\nb",
            "a\u2028b",
            "a\u2029b",
            "a\\",
            "\r\n",
            "\\u12",
            "\\u{}",
        ];
        foreach (string content in contents)
        {
            int byteLength = Encoding.UTF8.GetByteCount(content);
            for (int offset = -1; offset <= byteLength + 1; offset++)
            {
                foreach (bool isTemplate in new[] { false, true })
                {
                    add(
                        $"offset-{ToHexLabel(content)}-at-{offset}-template-{isTemplate}",
                        "offset",
                        content,
                        flag: isTemplate,
                        valueOffset: offset);
                }
            }
        }
    }

    private static void AddRegexpImplementedCases(AddCase add)
    {
        string[] escapes =
        [
            "\\0", "\\00", "\\01", "\\07", "\\08", "\\1", "\\12", "\\123", "\\377", "\\477",
            "\\8", "\\9", "\\a", "\\b", "\\c", "\\z", "\\_", "\\$", "\\é", "\\🦀",
            "\\x41", "\\x4z", "\\x", "\\u0041", "\\uD83E\\uDD80", "\\uD800", "\\uD800\\uDC00",
            "\\uD800\\u{DC00}", "\\u{1F980}", "\\u{D800}", "\\u{D83E}\\u{DD80}", "\\u{bad}",
            "\\u{110000}", "\\u{}", "\\u12", "\\", "\\\r\n", "\\\n", "\\\r", "\\\u2028", "\\\u2029",
        ];

        (string Name, int Flags)[] flagSets =
        [
            ("string", EscapeString),
            ("string-errors", EscapeString | EscapeReportErrors),
            ("string-unicode", EscapeString | EscapeReportErrors | EscapeAnyUnicodeMode),
            ("regexp-raw", EscapeRegularExpression),
            ("regexp-errors", EscapeRegularExpression | EscapeReportErrors),
            ("regexp-unicode", EscapeRegularExpression | EscapeReportErrors | EscapeAnyUnicodeMode),
            ("regexp-annexb", EscapeRegularExpression | EscapeReportErrors | EscapeAnnexB),
            ("regexp-annexb-unicode", EscapeRegularExpression | EscapeReportErrors | EscapeAnnexB | EscapeAnyUnicodeMode),
            ("regexp-atom", EscapeRegularExpression | EscapeReportErrors | EscapeAtomEscape),
            ("regexp-atom-unicode", EscapeRegularExpression | EscapeReportErrors | EscapeAtomEscape | EscapeAnyUnicodeMode),
            ("regexp-annexb-atom-unicode", EscapeRegularExpression | EscapeReportErrors | EscapeAnnexB | EscapeAnyUnicodeMode | EscapeAtomEscape),
        ];

        foreach (string text in escapes)
        {
            foreach ((string name, int flags) in flagSets)
            {
                add($"escape-flags-{name}-{ToHexLabel(text)}", "escape", text, flags: flags);
            }
        }

        string[] groupNames =
        [
            "foo",
            "\\u0061",
            "\\u{61}",
            "\\uD835\\uDC9C",
            "\\u{D835}\\u{DC9C}",
            "a\\uD835\\uDC9C",
            "a\\u{D835}\\u{DC9C}",
            "a\\u0062",
            "\\uD800",
            "\\uDC00",
            "\\u12",
            "\\u{110000}",
            "\\u{}",
            "\\u0030",
            "a\\u0030",
            "a-b",
            "a\\u200C",
            "𐐀x",
        ];
        foreach (string text in groupNames)
        {
            for (int variant = 0; variant <= 2; variant++)
            {
                add(
                    $"regexp-identifier-{ToHexLabel(text)}-variant-{variant}",
                    "identifier",
                    text,
                    flags: variant,
                    variant: variant);
            }
        }
    }

    private static void AddDeterministicMixedCases(AddCase add)
    {
        string[] scanFragments =
        [
            "a", " ", "\t", "\n", "\r\n", "//", "/*", "*/", "\"", "'", "`", "\\",
            "\\n", "\\x4z", "\\u0041", "\\u{1F980}", "\\uD800", "${", "}", "/", "=", "🦀",
            "{", "<", "</", "#", "??", "*=", "<<", ">>=", "\0", "\u2028", "\u00A0",
        ];
        var random = new Random(0x715A712);
        for (int sample = 0; sample < 64; sample++)
        {
            string text = BuildRandomText(random, scanFragments, 0, 12);
            add($"mixed-scan-{sample}", "scan", text, skipTrivia: sample % 4 != 0);
        }

        string[] jsxFragments =
        [
            "a", " ", "\t", "\n", "\r\n", "\u2028", "\u00A0", "🦀", "{", "}", "<", "</",
            ">", "<!--", "<<<<<<< x", "=", ".", "-", ":", "#", "${", "`", "\\", "'x'",
        ];
        for (int sample = 0; sample < 32; sample++)
        {
            string text = BuildRandomText(random, jsxFragments, 0, 10);
            bool allowMultiline = sample % 2 == 0;
            add($"mixed-jsx-token-{sample}", "jsx-token", text, flag: allowMultiline, variant: 1);
            add($"mixed-jsx-rescan-{sample}", "jsx-rescan", text, prescans: 1, flag: allowMultiline, variant: 1);
        }

        string[] jsdocFragments =
        [
            "text", " ", "\t", "\u00A0", "\n", "\r\n", "\u2028", "@param", "@", "@1", "@_",
            "@🦀", "email@example.com", "{", "}", "`", "[", "]", "(", ")", "#", "*", "-",
            "é", "🦀", "\\u0061", "@tag", "{@link X}",
        ];
        for (int sample = 0; sample < 32; sample++)
        {
            string text = BuildRandomText(random, jsdocFragments, 0, 9);
            add($"mixed-jsdoc-token-{sample}", "jsdoc-token", text);
            add(
                $"mixed-jsdoc-text-{sample}",
                "jsdoc-text",
                text,
                flag: sample % 3 == 0);
            add(
                $"mixed-jsdoc-follow-{sample}",
                "jsdoc-follow",
                text,
                prescans: sample % 3);
        }
    }

    private static string BuildRandomText(Random random, string[] fragments, int minTokens, int maxTokens)
    {
        int count = random.Next(minTokens, maxTokens + 1);
        var builder = new StringBuilder();
        for (int index = 0; index < count; index++)
        {
            builder.Append(fragments[random.Next(fragments.Length)]);
        }
        return builder.ToString();
    }

    private static string ToHexLabel(string text)
    {
        if (text.Length == 0)
        {
            return "empty";
        }
        var builder = new StringBuilder(Math.Min(text.Length * 4, 80));
        int count = 0;
        foreach (char ch in text)
        {
            if (count == 16)
            {
                builder.Append("-more");
                break;
            }
            builder.Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
            count++;
        }
        return builder.ToString();
    }
}
