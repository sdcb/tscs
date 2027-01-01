// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go, regexp.go, and scanner.go.
// Apache-2.0 modifications: compares the C# Unicode property, regexp, and lexical rescan slice with an upstream Go oracle.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Scanner.Verify;

internal static class Program
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly RescanSample[] RescanSamples =
    [
        new("simple regex", "/abc/", Kind.SlashToken, TokenFlags.None, 0),
        new("regex with flags", "/abc/gimsuy", Kind.SlashToken, TokenFlags.None, 0),
        new("slash-equals token", "/=/", Kind.SlashEqualsToken, TokenFlags.None, 0),
        new("slash-equals token with flags", "/=/g", Kind.SlashEqualsToken, TokenFlags.None, 0),
        new("invalid flags are not validated in lexer-only mode", "/a/uvggz", Kind.SlashToken, TokenFlags.None, 0),
        new("escaped slash", @"/a\/b/g", Kind.SlashToken, TokenFlags.None, 0),
        new("escaped backslash before closing slash", @"/a\\/g", Kind.SlashToken, TokenFlags.None, 0),
        new("slash inside character class", "/[a/b]/i", Kind.SlashToken, TokenFlags.None, 0),
        new("escaped closing bracket inside character class", @"/[\]/]/g", Kind.SlashToken, TokenFlags.None, 0),
        new("nested brackets in Unicode Sets mode", "/[[]/v", Kind.SlashToken, TokenFlags.None, 0),
        new("unclosed character class at EOF", "/[/", Kind.SlashToken, TokenFlags.None, 0),
        new("named capture group", "/(?<name>a)/g", Kind.SlashToken, TokenFlags.None, 0),
        new("lookbehind assertion", "/(?<=a)/", Kind.SlashToken, TokenFlags.None, 0),
        new("Unicode identifier flag rune", "/a/\u03C0", Kind.SlashToken, TokenFlags.None, 0),
        new("Unicode identifier flags stop at hyphen", "/a/g1_$\u03C0-rest", Kind.SlashToken, TokenFlags.None, 0),
        new("replacement character stops flags", "/a/\uFFFDx", Kind.SlashToken, TokenFlags.None, 0),
        new("flag run stops at semicolon", "/a/g;next", Kind.SlashToken, TokenFlags.None, 0),
        new("non-ASCII regex body", "/\u03C0\U0001F980/g", Kind.SlashToken, TokenFlags.None, 0),
        new("NUL byte in regex body", "/a\0b/g", Kind.SlashToken, TokenFlags.None, 0),
        new("line separator in body follows byte-oriented first pass", "/a\u2028b/", Kind.SlashToken, TokenFlags.None, 0),
        new("paragraph separator in body follows byte-oriented first pass", "/a\u2029b/", Kind.SlashToken, TokenFlags.None, 0),
        new("LF terminates before closing slash", "/abc\nnext/", Kind.SlashToken, TokenFlags.None, 0),
        new("CRLF terminates before closing slash", "/abc\r\nnext", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated at EOF", "/abc", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated lone slash", "/", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated slash-equals", "/=", Kind.SlashEqualsToken, TokenFlags.None, 0),
        new("unterminated trailing ASCII whitespace and semicolon", "/abc   ; \t", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated trailing Unicode whitespace and semicolon", "/abc\u00A0\u3000; \uFEFF", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated trailing line separator", "/abc\u2028", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated escape at EOF", @"/abc\", Kind.SlashToken, TokenFlags.None, 0),
        new("unterminated escape before LF", "/abc\\\nnext", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery stops at unmatched closing group", "/abc)def", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery stops at unmatched closing bracket", "/abc]   ;", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery stops at unmatched closing brace", "/abc}   ;", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery tracks nested groups before unmatched close", "/abc(def)ghi)", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery keeps unclosed group at EOF", "/abc(def", Kind.SlashToken, TokenFlags.None, 0),
        new("recovery tracks decimal quantifier braces", "/abc{2}xyz", Kind.SlashToken, TokenFlags.None, 0),
        new("leading spaces and tab", " \t/abc/g;", Kind.SlashToken, TokenFlags.None, 2),
        new("leading block comment", "/*x*/ /abc/g", Kind.SlashToken, TokenFlags.None, 6),
        new("leading newline flag", "\n/abc/g", Kind.SlashToken, TokenFlags.PrecedingLineBreak, 1),
        new("leading two-byte whitespace", "\u00A0/abc/g", Kind.SlashToken, TokenFlags.None, 2),
        new("leading three-byte BOM whitespace", "\uFEFF/abc/g", Kind.SlashToken, TokenFlags.None, 3),
        new("leading three-byte line separator", "\u2028/abc/g", Kind.SlashToken, TokenFlags.PrecedingLineBreak, 3),
        new("non-slash identifier token", "identifier", Kind.Identifier, TokenFlags.None, 0),
        new("non-slash plus token", "+", Kind.PlusToken, TokenFlags.None, 0),
    ];

    private static readonly string[] DecimalSamples =
    [
        "",
        "0",
        "00",
        "000000",
        "1",
        "01",
        "001",
        "9",
        "09",
        "10",
        "010",
        "99",
        "100",
        "099",
        "00100",
        "123",
        "124",
        "1230",
        "999999999999999999999999999999999",
        "1000000000000000000000000000000000",
        "0a",
        "a",
        "a0",
        "z",
        "\u00E9",
        "\u20AC",
        "\uE000",
        "\uFFFF",
        "\U00010000",
        "\U0001F980",
        "\U0001F600",
    ];

    private sealed record RescanSample(
        string Name,
        string Text,
        Kind ExpectedInitialToken,
        TokenFlags ExpectedInitialFlags,
        int ExpectedInitialTokenStart);

    private sealed record RescanInitialState(
        Kind Token,
        TokenFlags Flags,
        int TokenStart,
        int Pos,
        string TokenValue);

    private sealed record ScannerError(int Code, int Start, int Length);

    private sealed record GoOracleRun(string Output, IReadOnlyList<RescanInitialState> RescanInitialStates);

    internal static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamDirectory = ResolveUpstreamDirectory(args);
            VerifyCSharpInventory();
            VerifyForcedValidationUnsupported();
            GoOracleRun oracle = await RunGoOracleAsync(upstreamDirectory);
            VerifyGoOracle(oracle);
            await Console.Out.WriteLineAsync(FormattableString.Invariant(
                $"PASS {UnicodeProperties.NonBinaryUnicodeProperties.Count} aliases, {UnicodeProperties.BinaryUnicodeProperties.Count} binary properties, {UnicodeProperties.BinaryUnicodePropertiesOfStrings.Count} string properties, {UnicodeProperties.ScriptValues.Count} script values, {UnicodeProperties.GeneralCategoryValues.Count} general categories, {Regexp.CharCodeToRegExpFlag.Count} flag characters, {DecimalSamples.Length * DecimalSamples.Length} decimal pairs, {RescanSamples.Length} ReScanSlashToken lexical cases"));
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException
            or TimeoutException
            or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamDirectory(string[] args)
    {
        string? upstreamDirectory = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                upstreamDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal/scanner>");
            }
        }

        upstreamDirectory ??= Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "scanner");
        upstreamDirectory = Path.GetFullPath(upstreamDirectory);

        foreach (string fileName in new[] { "unicodeproperties.go", "regexp.go" })
        {
            string path = Path.Combine(upstreamDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream scanner file not found: {path}");
            }
        }

        string internalDirectory = Directory.GetParent(upstreamDirectory)?.FullName
            ?? throw new InvalidDataException($"Cannot resolve the internal directory from {upstreamDirectory}.");
        foreach (string relativePath in new[] { Path.Combine("collections", "set.go"), Path.Combine("core", "options_generated.go") })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream dependency not found: {path}");
            }
        }

        return upstreamDirectory;
    }

    private static void VerifyCSharpInventory()
    {
        CheckEqual(UnicodeProperties.NonBinaryUnicodeProperties.Count, 6, "non-binary alias count");
        CheckEqual(UnicodeProperties.BinaryUnicodeProperties.Count, 98, "binary property count");
        CheckEqual(UnicodeProperties.BinaryUnicodePropertiesOfStrings.Count, 7, "binary string property count");
        CheckEqual(UnicodeProperties.ScriptValues.Count, 324, "script value count");
        CheckEqual(UnicodeProperties.GeneralCategoryValues.Count, 80, "general category count");
        CheckEqual(UnicodeProperties.ValuesOfNonBinaryUnicodeProperties.Count, 3, "non-binary property set count");

        (string Alias, string Canonical)[] expectedAliases =
        [
            ("General_Category", "General_Category"),
            ("gc", "General_Category"),
            ("Script", "Script"),
            ("sc", "Script"),
            ("Script_Extensions", "Script_Extensions"),
            ("scx", "Script_Extensions"),
        ];
        foreach ((string alias, string canonical) in expectedAliases)
        {
            CheckEqual(UnicodeProperties.NonBinaryUnicodeProperties[alias], canonical, $"alias table {alias}");
            CheckEqual(UnicodeProperties.GetNonBinaryUnicodeProperty(alias), canonical, $"alias query {alias}");
        }

        CheckEqual(UnicodeProperties.GetNonBinaryUnicodeProperty("missing"), string.Empty, "unknown alias query");
        Check(UnicodeProperties.GetNonBinaryUnicodePropertyValues("missing") is null, "unknown canonical property query");
        Check(UnicodeProperties.GetNonBinaryUnicodePropertyValues("gc") is null, "alias is not a canonical property key");
        Check(UnicodeProperties.IsBinaryUnicodeProperty("ASCII"), "binary property query");
        Check(!UnicodeProperties.IsBinaryUnicodeProperty("Basic_Emoji"), "binary property does not include strings");
        Check(UnicodeProperties.IsBinaryUnicodePropertyOfStrings("RGI_Emoji"), "binary string property query");
        Check(!UnicodeProperties.IsBinaryUnicodePropertyOfStrings("ASCII"), "string property does not include binary scalars");
        Check(UnicodeProperties.IsScriptValue("Adlam"), "script value query");
        Check(UnicodeProperties.IsScriptValue("Unknown"), "script value query last alias");
        Check(!UnicodeProperties.IsScriptValue("ASCII"), "unknown script value query");

        IReadOnlySet<string> script = UnicodeProperties.ValuesOfNonBinaryUnicodeProperties["Script"];
        IReadOnlySet<string> scriptExtensions = UnicodeProperties.ValuesOfNonBinaryUnicodeProperties["Script_Extensions"];
        IReadOnlySet<string> generalCategory = UnicodeProperties.ValuesOfNonBinaryUnicodeProperties["General_Category"];
        CheckReference(script, UnicodeProperties.ScriptValues, "Script shares ScriptValues instance");
        CheckReference(scriptExtensions, UnicodeProperties.ScriptValues, "Script_Extensions shares ScriptValues instance");
        CheckReference(UnicodeProperties.GetNonBinaryUnicodePropertyValues("Script"), UnicodeProperties.ScriptValues, "Script query identity");
        CheckReference(UnicodeProperties.GetNonBinaryUnicodePropertyValues("Script_Extensions"), UnicodeProperties.ScriptValues, "Script_Extensions query identity");
        CheckReference(UnicodeProperties.GetNonBinaryUnicodePropertyValues("General_Category"), generalCategory, "General_Category query identity");

        CheckEqual((int)RegularExpressionFlags.None, 0, "RegularExpressionFlags.None");
        CheckEqual((int)RegularExpressionFlags.HasIndices, 1, "RegularExpressionFlags.HasIndices");
        CheckEqual((int)RegularExpressionFlags.Global, 2, "RegularExpressionFlags.Global");
        CheckEqual((int)RegularExpressionFlags.IgnoreCase, 4, "RegularExpressionFlags.IgnoreCase");
        CheckEqual((int)RegularExpressionFlags.Multiline, 8, "RegularExpressionFlags.Multiline");
        CheckEqual((int)RegularExpressionFlags.DotAll, 16, "RegularExpressionFlags.DotAll");
        CheckEqual((int)RegularExpressionFlags.Unicode, 32, "RegularExpressionFlags.Unicode");
        CheckEqual((int)RegularExpressionFlags.UnicodeSets, 64, "RegularExpressionFlags.UnicodeSets");
        CheckEqual((int)RegularExpressionFlags.Sticky, 128, "RegularExpressionFlags.Sticky");
        CheckEqual((int)RegularExpressionFlags.AnyUnicodeMode, 96, "RegularExpressionFlags.AnyUnicodeMode");
        CheckEqual((int)RegularExpressionFlags.Modifiers, 28, "RegularExpressionFlags.Modifiers");

        CheckEqual(Regexp.CharCodeToRegExpFlag.Count, 8, "flag character count");
        (char Character, RegularExpressionFlags Flag)[] expectedFlags =
        [
            ('d', RegularExpressionFlags.HasIndices),
            ('g', RegularExpressionFlags.Global),
            ('i', RegularExpressionFlags.IgnoreCase),
            ('m', RegularExpressionFlags.Multiline),
            ('s', RegularExpressionFlags.DotAll),
            ('u', RegularExpressionFlags.Unicode),
            ('v', RegularExpressionFlags.UnicodeSets),
            ('y', RegularExpressionFlags.Sticky),
        ];
        foreach ((char character, RegularExpressionFlags flag) in expectedFlags)
        {
            Check(Regexp.TryGetRegularExpressionFlag(character, out RegularExpressionFlags byCode), $"flag lookup {character}");
            CheckEqual(byCode, flag, $"flag lookup value {character}");
            Check(Regexp.TryGetRegularExpressionFlag(new Rune(character), out RegularExpressionFlags byRune), $"rune flag lookup {character}");
            CheckEqual(byRune, flag, $"rune flag lookup value {character}");
        }

        Check(!Regexp.TryGetRegularExpressionFlag('x', out _), "unknown flag character");
        Check(!Regexp.TryGetRegularExpressionFlag(-1, out _), "invalid rune flag character");
        CheckEqual(Regexp.RegExpFlagToFirstAvailableLanguageVersion.Count, 3, "target-gated flag count");
        Check(Regexp.TryGetFirstAvailableLanguageVersion(RegularExpressionFlags.HasIndices, out ScriptTarget hasIndicesTarget), "has-indices target lookup");
        CheckEqual(hasIndicesTarget, ScriptTarget.ES2022, "has-indices first target");
        Check(Regexp.TryGetFirstAvailableLanguageVersion(RegularExpressionFlags.DotAll, out ScriptTarget dotAllTarget), "dot-all target lookup");
        CheckEqual(dotAllTarget, ScriptTarget.ES2018, "dot-all first target");
        Check(Regexp.TryGetFirstAvailableLanguageVersion(RegularExpressionFlags.UnicodeSets, out ScriptTarget unicodeSetsTarget), "unicode-sets target lookup");
        CheckEqual(unicodeSetsTarget, ScriptTarget.ES2024, "unicode-sets first target");
        Check(!Regexp.TryGetFirstAvailableLanguageVersion(RegularExpressionFlags.Global, out _), "ungated flag target lookup");

        Check(!Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.HasIndices, ScriptTarget.ES2021), "has-indices unavailable before ES2022");
        Check(Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.HasIndices, ScriptTarget.ES2022), "has-indices available at ES2022");
        Check(!Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.DotAll, ScriptTarget.ES2017), "dot-all unavailable before ES2018");
        Check(Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.DotAll, ScriptTarget.ES2018), "dot-all available at ES2018");
        Check(!Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.UnicodeSets, ScriptTarget.ES2022), "unicode-sets unavailable before ES2024");
        Check(Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.UnicodeSets, ScriptTarget.ES2024), "unicode-sets available at ES2024");
        Check(Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.Global, ScriptTarget.None), "ungated flag is available at any target");
        Check(Regexp.IsRegularExpressionFlagAvailable(RegularExpressionFlags.HasIndices | RegularExpressionFlags.DotAll, ScriptTarget.None), "exact-map lookup leaves combinations ungated");
        Check(Regexp.IsRegularExpressionFlagAvailable((RegularExpressionFlags)(1 << 20), ScriptTarget.None), "unknown flag is ungated");

        CheckEqual(Regexp.CompareDecimalStrings("", "0"), 0, "empty equals zero");
        CheckEqual(Regexp.CompareDecimalStrings("000", "0"), 0, "leading zeroes");
        CheckEqual(Regexp.CompareDecimalStrings("0010", "9"), 1, "numeric length after trim");
        CheckEqual(Regexp.CompareDecimalStrings("9", "0010"), -1, "numeric length reverse");
        CheckEqual(Regexp.CompareDecimalStrings("123", "124"), -1, "lexicographic comparison");
        CheckEqual(Regexp.CompareDecimalStrings("12", "12"), 0, "equal decimal strings");
    }

    private static void VerifyForcedValidationUnsupported()
    {
        var scanner = new Scanner();
        scanner.SetText("/ok/g");
        CheckEqual(scanner.Scan(), Kind.SlashToken, "default rescan initial token");
        CheckEqual(scanner.ReScanSlashToken(), Kind.RegularExpressionLiteral, "default rescan result");
        CheckEqual(scanner.TokenValue(), "/ok/g", "default rescan token value");
        CheckEqual(scanner.TokenEnd(), 5, "default rescan end offset");

        scanner.SetText("name");
        CheckEqual(scanner.Scan(), Kind.Identifier, "forced mode non-slash initial token");
        CheckEqual(scanner.ReScanSlashToken(true), Kind.Identifier, "forced mode leaves non-slash token unchanged");

        scanner.SetText("/a/g");
        CheckEqual(scanner.Scan(), Kind.SlashToken, "forced mode slash initial token");
        int originalEnd = scanner.TokenEnd();
        int originalFlags = (int)scanner.TokenFlags();
        string originalValue = scanner.TokenValue();
        var rejected = false;
        try
        {
            scanner.ReScanSlashToken(true);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains("reportErrors: true", StringComparison.Ordinal))
        {
            rejected = true;
        }

        Check(rejected, "forced pattern validation is explicitly rejected");
        CheckEqual(scanner.Token(), Kind.SlashToken, "forced validation rejection preserves token");
        CheckEqual(scanner.TokenEnd(), originalEnd, "forced validation rejection preserves end offset");
        CheckEqual((int)scanner.TokenFlags(), originalFlags, "forced validation rejection preserves token flags");
        CheckEqual(scanner.TokenValue(), originalValue, "forced validation rejection preserves token value");
    }

    private static string BuildOracleSource(
        string unicodeSource,
        string regexpSource,
        string optionsSource,
        string scannerSource,
        IReadOnlyList<RescanInitialState> rescanInitialStates)
    {
        if (rescanInitialStates.Count != RescanSamples.Length)
        {
            throw new InvalidDataException("Rescan sample state count does not match the sample corpus.");
        }

        int unicodeStart = unicodeSource.IndexOf("var nonBinaryUnicodeProperties =", StringComparison.Ordinal);
        if (unicodeStart < 0)
        {
            throw new InvalidDataException("unicodeproperties.go does not contain nonBinaryUnicodeProperties.");
        }

        string unicodeDeclarations = unicodeSource[unicodeStart..];
        foreach (string declaration in new[]
                 {
                     "var binaryUnicodeProperties =",
                     "var binaryUnicodePropertiesOfStrings =",
                     "var scriptValues =",
                     "var valuesOfNonBinaryUnicodeProperties =",
                 })
        {
            if (!unicodeDeclarations.Contains(declaration, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"unicodeproperties.go does not contain {declaration}");
            }
        }

        string flagDeclarations = ExtractRange(
            regexpSource,
            "type regularExpressionFlags int32",
            "type classSetExpressionType int");
        string compareDecimalStrings = ExtractFunction(regexpSource, "compareDecimalStrings");
        string reScanSlashToken = ExtractMethod(scannerSource, "func (s *Scanner) ReScanSlashToken(");

        var builder = new StringBuilder();
        AppendGoLine(builder, "package main");
        AppendGoLine(builder);
        AppendGoLine(builder, "import (");
        AppendGoLine(builder, "\t\"encoding/base64\"");
        AppendGoLine(builder, "\t\"fmt\"");
        AppendGoLine(builder, "\t\"sort\"");
        AppendGoLine(builder, "\t\"strings\"");
        AppendGoLine(builder, "\t\"unicode/utf8\"");
        AppendGoLine(builder);
        AppendGoLine(builder, "\t\"oracle/ast\"");
        AppendGoLine(builder, "\t\"oracle/collections\"");
        AppendGoLine(builder, "\t\"oracle/core\"");
        AppendGoLine(builder, "\t\"oracle/diagnostics\"");
        AppendGoLine(builder, "\t\"oracle/stringutil\"");
        AppendGoLine(builder, ")");
        AppendGoLine(builder);
        builder.Append(unicodeDeclarations).Append('\n');
        builder.Append(flagDeclarations).Append('\n');
        builder.Append(compareDecimalStrings).Append("\n\n");
        builder.Append(reScanSlashToken).Append("\n\n");
        builder.Append("""
type scanError struct {
    code   int
    pos    int
    length int
}

type Scanner struct {
    text         string
    end          int
    pos          int
    tokenStart   int
    token        ast.Kind
    tokenFlags   ast.TokenFlags
    tokenValue   string
    scriptTarget core.ScriptTarget
    errors       []scanError
}

func (s *Scanner) languageVersion() core.ScriptTarget {
    if s.scriptTarget == core.ScriptTargetNone {
        return core.ScriptTargetLatest
    }
    return s.scriptTarget
}

func (s *Scanner) errorAt(diagnostic *diagnostics.Message, pos int, length int, args ...any) {
    s.errors = append(s.errors, scanError{code: diagnostic.Code, pos: pos, length: length})
}

func isWordCharacter(ch rune) bool {
    return stringutil.IsASCIILetter(ch) || stringutil.IsDigit(ch) || ch == '_'
}

func IsIdentifierPart(ch rune) bool {
    return isWordCharacter(ch) || ch == '$' || ch >= utf8.RuneSelf && stringutil.IsUnicodeIdentifierPart(ch)
}

type regExpParser struct {
    scanner            *Scanner
    end                int
    regExpFlags        regularExpressionFlags
    anyUnicodeMode     bool
    unicodeSetsMode    bool
    annexB             bool
    namedCaptureGroups bool
    groupSpecifiers    map[string]bool
}

func (p *regExpParser) run() {
    panic("reportErrors=true validation is outside the supported ReScanSlashToken oracle path")
}

type rescanSample struct {
    name       string
    text       string
    token      ast.Kind
    tokenFlags ast.TokenFlags
    tokenStart int
    pos        int
    tokenValue string
}

""");
        builder.Append("var rescanSamples = []rescanSample{\n");
        for (var index = 0; index < RescanSamples.Length; index++)
        {
            RescanSample sample = RescanSamples[index];
            RescanInitialState state = rescanInitialStates[index];
            builder.Append("\t{name: ").Append(ToGoStringLiteral(sample.Name))
                .Append(", text: ").Append(ToGoStringLiteral(sample.Text))
                .Append(", token: ast.Kind(").Append(((int)state.Token).ToString(CultureInfo.InvariantCulture))
                .Append("), tokenFlags: ast.TokenFlags(").Append(((int)state.Flags).ToString(CultureInfo.InvariantCulture))
                .Append("), tokenStart: ").Append(state.TokenStart.ToString(CultureInfo.InvariantCulture))
                .Append(", pos: ").Append(state.Pos.ToString(CultureInfo.InvariantCulture))
                .Append(", tokenValue: ").Append(ToGoStringLiteral(state.TokenValue))
                .Append("},\n");
        }

        builder.Append("}\n\n");
        builder.Append("var decimalSamples = []string{");
        foreach (string sample in DecimalSamples)
        {
            builder.Append(ToGoStringLiteral(sample)).Append(", ");
        }

        builder.Append("}\n\n");
        builder.Append("""
func sortedStringSetKeys(items map[string]struct{}) []string {
    keys := make([]string, 0, len(items))
    for key := range items {
        keys = append(keys, key)
    }
    sort.Strings(keys)
    return keys
}

func main() {
    fmt.Printf("NB_COUNT\t%d\n", len(nonBinaryUnicodeProperties))
    nonBinaryKeys := make([]string, 0, len(nonBinaryUnicodeProperties))
    for key := range nonBinaryUnicodeProperties {
        nonBinaryKeys = append(nonBinaryKeys, key)
    }
    sort.Strings(nonBinaryKeys)
    for _, key := range nonBinaryKeys {
        fmt.Printf("NB\t%s\t%s\n", key, nonBinaryUnicodeProperties[key])
    }

    fmt.Printf("BIN_COUNT\t%d\n", binaryUnicodeProperties.Len())
    for _, key := range sortedStringSetKeys(binaryUnicodeProperties.Keys()) {
        fmt.Printf("BIN\t%s\n", key)
    }
    fmt.Printf("BSTR_COUNT\t%d\n", binaryUnicodePropertiesOfStrings.Len())
    for _, key := range sortedStringSetKeys(binaryUnicodePropertiesOfStrings.Keys()) {
        fmt.Printf("BSTR\t%s\n", key)
    }
    fmt.Printf("SCRIPT_COUNT\t%d\n", scriptValues.Len())
    for _, key := range sortedStringSetKeys(scriptValues.Keys()) {
        fmt.Printf("SCRIPT\t%s\n", key)
    }

    generalCategory := valuesOfNonBinaryUnicodeProperties["General_Category"]
    fmt.Printf("VALUES_COUNT\t%d\n", len(valuesOfNonBinaryUnicodeProperties))
    fmt.Printf("GC_COUNT\t%d\n", generalCategory.Len())
    for _, key := range sortedStringSetKeys(generalCategory.Keys()) {
        fmt.Printf("GC\t%s\n", key)
    }
    fmt.Printf("VALUES_IDENTITY\t%t\t%t\n", valuesOfNonBinaryUnicodeProperties["Script"] == scriptValues, valuesOfNonBinaryUnicodeProperties["Script_Extensions"] == scriptValues)

    fmt.Printf("FLAGCHAR_COUNT\t%d\n", len(charCodeToRegExpFlag))
    charKeys := make([]int, 0, len(charCodeToRegExpFlag))
    for ch := range charCodeToRegExpFlag {
        charKeys = append(charKeys, int(ch))
    }
    sort.Ints(charKeys)
    for _, ch := range charKeys {
        fmt.Printf("FLAGCHAR\t%d\t%d\n", ch, int(charCodeToRegExpFlag[rune(ch)]))
    }

    type flagVersion struct {
        flag   int
        target int
    }
    versions := make([]flagVersion, 0, len(regExpFlagToFirstAvailableLanguageVersion))
    for flag, target := range regExpFlagToFirstAvailableLanguageVersion {
        versions = append(versions, flagVersion{flag: int(flag), target: int(target)})
    }
    sort.Slice(versions, func(i int, j int) bool { return versions[i].flag < versions[j].flag })
    fmt.Printf("FIRSTVER_COUNT\t%d\n", len(versions))
    for _, entry := range versions {
        fmt.Printf("FIRSTVER\t%d\t%d\n", entry.flag, entry.target)
    }

    const offset64 uint64 = 14695981039346656037
    const prime64 uint64 = 1099511628211
    availabilityHash := offset64
    for flag := 0; flag <= 255; flag++ {
        typedFlag := regularExpressionFlags(flag)
        for target := -1; target <= 101; target++ {
            available := true
            if availableFrom, ok := regExpFlagToFirstAvailableLanguageVersion[typedFlag]; ok && core.ScriptTarget(target) < availableFrom {
                available = false
            }
            if available {
                availabilityHash ^= 1
            }
            availabilityHash *= prime64
        }
    }
    fmt.Printf("AVAILABILITY_HASH\t%016x\n", availabilityHash)

    fmt.Printf("DECIMAL_COUNT\t%d\n", len(decimalSamples)*len(decimalSamples))
    decimalIndex := 0
    for _, a := range decimalSamples {
        for _, b := range decimalSamples {
            fmt.Printf("DEC\t%d\t%d\n", decimalIndex, compareDecimalStrings(a, b))
            decimalIndex++
        }
    }

    fmt.Printf("RESCAN_COUNT\t%d\n", len(rescanSamples))
    for index, sample := range rescanSamples {
        s := &Scanner{
            text:       sample.text,
            end:        len(sample.text),
            pos:        sample.pos,
            tokenStart: sample.tokenStart,
            token:      sample.token,
            tokenFlags: sample.tokenFlags,
            tokenValue: sample.tokenValue,
        }
        kind := s.ReScanSlashToken(false)
        errParts := make([]string, 0, len(s.errors))
        for _, scanErr := range s.errors {
            errParts = append(errParts, fmt.Sprintf("%d:%d:%d", scanErr.code, scanErr.pos, scanErr.length))
        }
        errText := "-"
        if len(errParts) > 0 {
            errText = strings.Join(errParts, ",")
        }
        fmt.Printf("RESCAN\t%d\t%d\t%d\t%d\t%d\t%s\t%s\n", index, int(kind), int(s.tokenFlags), s.pos, s.tokenStart, base64.StdEncoding.EncodeToString([]byte(s.tokenValue)), errText)
    }
}

""");
        return builder.ToString();
    }

    private static async Task<GoOracleRun> RunGoOracleAsync(string upstreamDirectory)
    {
        string unicodeSource = File.ReadAllText(Path.Combine(upstreamDirectory, "unicodeproperties.go"), Encoding.UTF8);
        string regexpSource = File.ReadAllText(Path.Combine(upstreamDirectory, "regexp.go"), Encoding.UTF8);
        string scannerSource = File.ReadAllText(Path.Combine(upstreamDirectory, "scanner.go"), Encoding.UTF8);
        string internalDirectory = Directory.GetParent(upstreamDirectory)?.FullName
            ?? throw new InvalidDataException($"Cannot resolve the internal directory from {upstreamDirectory}.");
        string collectionsSource = File.ReadAllText(Path.Combine(internalDirectory, "collections", "set.go"), Encoding.UTF8);
        string optionsSource = File.ReadAllText(Path.Combine(internalDirectory, "core", "options_generated.go"), Encoding.UTF8);
        string scriptTargetStringerSource = File.ReadAllText(
            Path.Combine(internalDirectory, "core", "scripttarget_stringer_generated.go"),
            Encoding.UTF8);
        string astKindSource = File.ReadAllText(Path.Combine(internalDirectory, "ast", "kind_generated.go"), Encoding.UTF8);
        string astTokenFlagsSource = File.ReadAllText(Path.Combine(internalDirectory, "ast", "tokenflags.go"), Encoding.UTF8);
        string stringUtilSource = File.ReadAllText(Path.Combine(internalDirectory, "stringutil", "util.go"), Encoding.UTF8);
        string identifierSource = File.ReadAllText(Path.Combine(internalDirectory, "stringutil", "identifier.go"), Encoding.UTF8);
        string identifierPartsSource = File.ReadAllText(
            Path.Combine(internalDirectory, "stringutil", "identifier_parts_generated.go"),
            Encoding.UTF8);
        string diagnosticsGeneratedSource = File.ReadAllText(
            Path.Combine(internalDirectory, "diagnostics", "diagnostics_generated.go"),
            Encoding.UTF8);
        string diagnosticsSource = BuildDiagnosticsOracleSource(diagnosticsGeneratedSource);

        var rescanInitialStates = new RescanInitialState[RescanSamples.Length];
        for (var index = 0; index < RescanSamples.Length; index++)
        {
            (_, RescanInitialState state) = ScanRescanSample(RescanSamples[index], out List<ScannerError> initialErrors);
            if (initialErrors.Count != 0)
            {
                throw new InvalidDataException($"Initial scan reported errors for sample '{RescanSamples[index].Name}'.");
            }

            rescanInitialStates[index] = state;
        }

        string oracleSource = BuildOracleSource(unicodeSource, regexpSource, optionsSource, scannerSource, rescanInitialStates);
        string scriptTargetSource = "package core\n\n" + ExtractScriptTarget(optionsSource) + "\n";
        string temporaryDirectory = Path.Combine(
            Directory.GetCurrentDirectory(),
            ".scratch",
            "regexp-verify-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "ast"));
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "collections"));
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "core"));
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "diagnostics"));
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "stringutil"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "go.mod"), "module oracle\n\ngo 1.27\n", Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "main.go"), oracleSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "ast", "kind_generated.go"), astKindSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "ast", "tokenflags.go"), astTokenFlagsSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "collections", "set.go"), collectionsSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "core", "core.go"), scriptTargetSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "core", "scripttarget_stringer_generated.go"), scriptTargetStringerSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "diagnostics", "diagnostics.go"), diagnosticsSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "stringutil", "util.go"), stringUtilSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "stringutil", "identifier.go"), identifierSource, Utf8NoBom);
            await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "stringutil", "identifier_parts_generated.go"), identifierPartsSource, Utf8NoBom);

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            string? configuredToolchain = Environment.GetEnvironmentVariable("GOTOOLCHAIN");
            startInfo.Environment["GOTOOLCHAIN"] = string.IsNullOrWhiteSpace(configuredToolchain)
                ? "go1.27.4"
                : configuredToolchain;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return new GoOracleRun(stdout, rescanInitialStates);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporaryDirectory))
                {
                    Directory.Delete(temporaryDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
                // The scratch directory is ignored and can be removed on a later run if Windows still holds a cache file.
            }
            catch (UnauthorizedAccessException)
            {
                // Keep the primary verification result; leftover scratch output is ignored.
            }
        }
    }

    private static void VerifyGoOracle(GoOracleRun oracle)
    {
        string output = oracle.Output;
        var goNonBinary = new Dictionary<string, string>(StringComparer.Ordinal);
        var goBinary = new HashSet<string>(StringComparer.Ordinal);
        var goBinaryStrings = new HashSet<string>(StringComparer.Ordinal);
        var goScripts = new HashSet<string>(StringComparer.Ordinal);
        var goGeneralCategory = new HashSet<string>(StringComparer.Ordinal);
        var goFlagChars = new Dictionary<int, int>();
        var goFirstVersions = new Dictionary<int, int>();
        var goDecimals = new Dictionary<int, int>();
        var goRescan = new Dictionary<int, string>();
        int nonBinaryCount = -1;
        int binaryCount = -1;
        int binaryStringCount = -1;
        int scriptCount = -1;
        int valuesCount = -1;
        int generalCategoryCount = -1;
        int flagCharCount = -1;
        int firstVersionCount = -1;
        int decimalCount = -1;
        int rescanCount = -1;
        ulong? availabilityHash = null;
        bool scriptIdentity = false;
        bool scriptExtensionsIdentity = false;

        foreach (string rawLine in output.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            string[] parts = line.Split('\t');
            switch (parts[0])
            {
                case "NB_COUNT": nonBinaryCount = ParseInt(parts[1], parts[0]); break;
                case "NB": AddUnique(goNonBinary, parts[1], parts[2], "NB"); break;
                case "BIN_COUNT": binaryCount = ParseInt(parts[1], parts[0]); break;
                case "BIN": AddUnique(goBinary, parts[1], "BIN"); break;
                case "BSTR_COUNT": binaryStringCount = ParseInt(parts[1], parts[0]); break;
                case "BSTR": AddUnique(goBinaryStrings, parts[1], "BSTR"); break;
                case "SCRIPT_COUNT": scriptCount = ParseInt(parts[1], parts[0]); break;
                case "SCRIPT": AddUnique(goScripts, parts[1], "SCRIPT"); break;
                case "VALUES_COUNT": valuesCount = ParseInt(parts[1], parts[0]); break;
                case "GC_COUNT": generalCategoryCount = ParseInt(parts[1], parts[0]); break;
                case "GC": AddUnique(goGeneralCategory, parts[1], "GC"); break;
                case "VALUES_IDENTITY":
                    scriptIdentity = parts[1] == "true";
                    scriptExtensionsIdentity = parts[2] == "true";
                    break;
                case "FLAGCHAR_COUNT": flagCharCount = ParseInt(parts[1], parts[0]); break;
                case "FLAGCHAR":
                    AddUnique(goFlagChars, ParseInt(parts[1], parts[0]), ParseInt(parts[2], parts[0]), "FLAGCHAR");
                    break;
                case "FIRSTVER_COUNT": firstVersionCount = ParseInt(parts[1], parts[0]); break;
                case "FIRSTVER":
                    AddUnique(goFirstVersions, ParseInt(parts[1], parts[0]), ParseInt(parts[2], parts[0]), "FIRSTVER");
                    break;
                case "AVAILABILITY_HASH":
                    availabilityHash = ulong.Parse(parts[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                    break;
                case "DECIMAL_COUNT": decimalCount = ParseInt(parts[1], parts[0]); break;
                case "DEC":
                    AddUnique(goDecimals, ParseInt(parts[1], parts[0]), ParseInt(parts[2], parts[0]), "DEC");
                    break;
                case "RESCAN_COUNT": rescanCount = ParseInt(parts[1], parts[0]); break;
                case "RESCAN":
                    if (parts.Length != 8)
                    {
                        throw new InvalidDataException($"Malformed RESCAN oracle record: {line}");
                    }

                    AddUnique(goRescan, ParseInt(parts[1], parts[0]), string.Join("\t", parts.Skip(2)), "RESCAN");
                    break;
                default:
                    throw new InvalidDataException($"Unknown Go oracle record: {line}");
            }
        }

        CheckEqual(nonBinaryCount, goNonBinary.Count, "oracle non-binary count header");
        CheckEqual(binaryCount, goBinary.Count, "oracle binary count header");
        CheckEqual(binaryStringCount, goBinaryStrings.Count, "oracle binary string count header");
        CheckEqual(scriptCount, goScripts.Count, "oracle script count header");
        CheckEqual(valuesCount, 3, "oracle values map key count");
        CheckEqual(generalCategoryCount, goGeneralCategory.Count, "oracle general category count header");
        CheckEqual(flagCharCount, goFlagChars.Count, "oracle flag character count header");
        CheckEqual(firstVersionCount, goFirstVersions.Count, "oracle first-version count header");
        CheckEqual(decimalCount, goDecimals.Count, "oracle decimal count header");
        CheckEqual(rescanCount, goRescan.Count, "oracle rescan count header");
        CheckEqual(goRescan.Count, RescanSamples.Length, "oracle rescan sample count");
        Check(availabilityHash is not null, "oracle availability hash present");
        Check(scriptIdentity && scriptExtensionsIdentity, "oracle Script value-set identity");

        CheckStringMapEqual(UnicodeProperties.NonBinaryUnicodeProperties, goNonBinary, "non-binary property aliases");
        CheckSetEqual(UnicodeProperties.BinaryUnicodeProperties, goBinary, "binary Unicode properties");
        CheckSetEqual(UnicodeProperties.BinaryUnicodePropertiesOfStrings, goBinaryStrings, "binary Unicode properties of strings");
        CheckSetEqual(UnicodeProperties.ScriptValues, goScripts, "script values");
        CheckSetEqual(UnicodeProperties.GeneralCategoryValues, goGeneralCategory, "General_Category values");
        foreach (KeyValuePair<string, string> entry in goNonBinary)
        {
            CheckEqual(UnicodeProperties.GetNonBinaryUnicodeProperty(entry.Key), entry.Value, $"non-binary query {entry.Key}");
        }

        foreach (KeyValuePair<string, string> entry in goNonBinary)
        {
            IReadOnlySet<string>? actualSet = UnicodeProperties.GetNonBinaryUnicodePropertyValues(entry.Value);
            IReadOnlySet<string> expectedSet = entry.Value switch
            {
                "General_Category" => goGeneralCategory,
                "Script" or "Script_Extensions" => goScripts,
                _ => throw new InvalidDataException($"Unexpected Go canonical property {entry.Value}."),
            };
            Check(actualSet is not null, $"canonical value query {entry.Value}");
            CheckSetEqual(actualSet!, expectedSet, $"canonical value set {entry.Value}");
        }

        CheckStringSetMembership(goBinary, UnicodeProperties.IsBinaryUnicodeProperty, "binary property query");
        CheckStringSetMembership(goBinaryStrings, UnicodeProperties.IsBinaryUnicodePropertyOfStrings, "binary string property query");
        CheckStringSetMembership(goScripts, UnicodeProperties.IsScriptValue, "script value query");

        var actualFlags = Regexp.CharCodeToRegExpFlag.ToDictionary(
            entry => entry.Key,
            entry => (int)entry.Value);
        CheckIntMapEqual(actualFlags, goFlagChars, "regular-expression flag character map");

        var actualVersions = Regexp.RegExpFlagToFirstAvailableLanguageVersion.ToDictionary(
            entry => (int)entry.Key,
            entry => (int)entry.Value);
        CheckIntMapEqual(actualVersions, goFirstVersions, "regular-expression flag target map");

        ulong actualAvailabilityHash = ComputeAvailabilityHash();
        CheckEqual(availabilityHash!.Value, actualAvailabilityHash, "regular-expression flag availability matrix hash");

        int expectedDecimalCount = DecimalSamples.Length * DecimalSamples.Length;
        CheckEqual(goDecimals.Count, expectedDecimalCount, "oracle decimal pair count");
        var decimalIndex = 0;
        foreach (string a in DecimalSamples)
        {
            foreach (string b in DecimalSamples)
            {
                if (!goDecimals.TryGetValue(decimalIndex, out int expected))
                {
                    throw new InvalidDataException($"Go oracle omitted decimal comparison {decimalIndex}.");
                }

                int actual = Regexp.CompareDecimalStrings(a, b);
                if (actual != expected)
                {
                    throw new InvalidDataException(
                        $"CompareDecimalStrings mismatch at pair {decimalIndex} ({a} vs {b}): expected {expected}, found {actual}.");
                }

                decimalIndex++;
            }
        }

        VerifyRescanSamples(oracle.RescanInitialStates, goRescan);
    }

    private static (Scanner Scanner, RescanInitialState State) ScanRescanSample(
        RescanSample sample,
        out List<ScannerError> errors)
    {
        var scanner = new Scanner();
        scanner.SetText(sample.Text);
        var capturedErrors = new List<ScannerError>();
        errors = capturedErrors;
        scanner.SetOnError((message, start, length, _) =>
            capturedErrors.Add(new ScannerError(message.Code, start, length)));

        Kind initialToken = scanner.Scan();
        CheckEqual(initialToken, sample.ExpectedInitialToken, $"initial token for '{sample.Name}'");
        CheckEqual(scanner.TokenFlags(), sample.ExpectedInitialFlags, $"initial token flags for '{sample.Name}'");
        CheckEqual(scanner.TokenStart(), sample.ExpectedInitialTokenStart, $"initial token start for '{sample.Name}'");

        return (scanner, new RescanInitialState(
            initialToken,
            scanner.TokenFlags(),
            scanner.TokenStart(),
            scanner.TokenEnd(),
            scanner.TokenValue()));
    }

    private static void VerifyRescanSamples(
        IReadOnlyList<RescanInitialState> oracleInitialStates,
        Dictionary<int, string> goRescan)
    {
        for (var index = 0; index < RescanSamples.Length; index++)
        {
            RescanSample sample = RescanSamples[index];
            (Scanner scanner, RescanInitialState state) = ScanRescanSample(sample, out List<ScannerError> errors);
            if (errors.Count != 0)
            {
                throw new InvalidDataException($"Initial scan reported errors for sample '{sample.Name}'.");
            }

            CheckEqual(state, oracleInitialStates[index], $"initial scanner state for '{sample.Name}'");
            errors.Clear();

            Kind rescannedToken = scanner.ReScanSlashToken(false);
            CheckEqual(scanner.Token(), rescannedToken, $"returned token matches scanner token for '{sample.Name}'");
            string payload = FormatRescanPayload(
                rescannedToken,
                scanner.TokenFlags(),
                scanner.TokenEnd(),
                scanner.TokenStart(),
                scanner.TokenValue(),
                errors);

            if (!goRescan.TryGetValue(index, out string? expectedPayload))
            {
                throw new InvalidDataException($"Go oracle omitted ReScanSlashToken sample {index} ('{sample.Name}').");
            }

            if (!string.Equals(payload, expectedPayload, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"ReScanSlashToken mismatch for sample {index} ('{sample.Name}'): expected [{expectedPayload}], found [{payload}].");
            }
        }
    }

    private static string FormatRescanPayload(
        Kind kind,
        TokenFlags flags,
        int pos,
        int tokenStart,
        string tokenValue,
        List<ScannerError> errors)
    {
        string errorText = errors.Count == 0
            ? "-"
            : string.Join(",", errors.Select(error =>
                error.Code.ToString(CultureInfo.InvariantCulture) + ":" +
                error.Start.ToString(CultureInfo.InvariantCulture) + ":" +
                error.Length.ToString(CultureInfo.InvariantCulture)));

        return string.Join(
            "\t",
            ((int)kind).ToString(CultureInfo.InvariantCulture),
            ((int)flags).ToString(CultureInfo.InvariantCulture),
            pos.ToString(CultureInfo.InvariantCulture),
            tokenStart.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(tokenValue)),
            errorText);
    }

    private static string BuildDiagnosticsOracleSource(string source)
    {
        string[] messageNames =
        [
            "Unterminated_regular_expression_literal",
            "Unknown_regular_expression_flag",
            "Duplicate_regular_expression_flag",
            "This_regular_expression_flag_is_only_available_when_targeting_0_or_later",
            "The_Unicode_u_flag_and_the_Unicode_Sets_v_flag_cannot_be_set_simultaneously",
        ];

        var builder = new StringBuilder();
        AppendGoLine(builder, "package diagnostics");
        AppendGoLine(builder);
        AppendGoLine(builder, "type Message struct {");
        AppendGoLine(builder, "\tCode int");
        AppendGoLine(builder, "}");
        AppendGoLine(builder);
        foreach (string messageName in messageNames)
        {
            string marker = "var " + messageName + " = &Message{code: ";
            int markerIndex = source.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
            {
                throw new InvalidDataException($"Upstream diagnostic message '{messageName}' was not found.");
            }

            int codeStart = markerIndex + marker.Length;
            int codeEnd = source.IndexOf(',', codeStart);
            if (codeEnd < 0)
            {
                throw new InvalidDataException($"Upstream diagnostic message '{messageName}' has no code terminator.");
            }

            int code = ParseInt(source[codeStart..codeEnd].Trim(), messageName);
            AppendGoLine(
                builder,
                "var " + messageName + " = &Message{Code: " + code.ToString(CultureInfo.InvariantCulture) + "}");
        }

        return builder.ToString();
    }

    private static ulong ComputeAvailabilityHash()
    {
        const ulong offset64 = 14695981039346656037UL;
        const ulong prime64 = 1099511628211UL;
        ulong hash = offset64;
        for (var flag = 0; flag <= 255; flag++)
        {
            var typedFlag = (RegularExpressionFlags)flag;
            for (var target = -1; target <= 101; target++)
            {
                if (Regexp.IsRegularExpressionFlagAvailable(typedFlag, (ScriptTarget)target))
                {
                    hash ^= 1;
                }

                hash = unchecked(hash * prime64);
            }
        }

        return hash;
    }

    private static void CheckStringMapEqual(
        IEnumerable<KeyValuePair<string, string>> actual,
        Dictionary<string, string> expected,
        string description)
    {
        KeyValuePair<string, string>[] actualSorted = actual
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToArray();
        KeyValuePair<string, string>[] expectedSorted = expected
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToArray();
        CheckEqual(actualSorted.Length, expectedSorted.Length, $"{description} count");
        for (var index = 0; index < actualSorted.Length; index++)
        {
            CheckEqual(actualSorted[index].Key, expectedSorted[index].Key, $"{description} key {index}");
            CheckEqual(actualSorted[index].Value, expectedSorted[index].Value, $"{description} value {actualSorted[index].Key}");
        }
    }

    private static void CheckSetEqual(IEnumerable<string> actual, IEnumerable<string> expected, string description)
    {
        string[] actualSorted = actual.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        string[] expectedSorted = expected.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        CheckEqual(actualSorted.Length, expectedSorted.Length, $"{description} count");
        for (var index = 0; index < actualSorted.Length; index++)
        {
            CheckEqual(actualSorted[index], expectedSorted[index], $"{description} item {index}");
        }
    }

    private static void CheckIntMapEqual(
        Dictionary<int, int> actual,
        Dictionary<int, int> expected,
        string description)
    {
        int[] actualKeys = actual.Keys.Order().ToArray();
        int[] expectedKeys = expected.Keys.Order().ToArray();
        CheckEqual(actualKeys.Length, expectedKeys.Length, $"{description} count");
        for (var index = 0; index < actualKeys.Length; index++)
        {
            CheckEqual(actualKeys[index], expectedKeys[index], $"{description} key {index}");
            CheckEqual(actual[actualKeys[index]], expected[expectedKeys[index]], $"{description} value {actualKeys[index]}");
        }
    }

    private static void CheckStringSetMembership(
        HashSet<string> names,
        Func<string, bool> query,
        string description)
    {
        foreach (string name in names)
        {
            Check(query(name), $"{description} accepts {name}");
        }

        Check(!query("definitely_not_a_unicode_property_or_value"), $"{description} rejects unknown name");
    }

    private static string ExtractScriptTarget(string source)
    {
        const string marker = "type ScriptTarget int32";
        int typeIndex = source.IndexOf(marker, StringComparison.Ordinal);
        if (typeIndex < 0)
        {
            throw new InvalidDataException("options_generated.go does not contain ScriptTarget.");
        }

        int constIndex = source.IndexOf("const (", typeIndex + marker.Length, StringComparison.Ordinal);
        if (constIndex < 0)
        {
            throw new InvalidDataException("options_generated.go ScriptTarget has no constant block.");
        }

        int openParen = source.IndexOf('(', constIndex);
        int closeParen = FindClosingDelimiter(source, openParen, '(', ')');
        return source[typeIndex..(closeParen + 1)];
    }

    private static string ExtractRange(string source, string startMarker, string endMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidDataException($"Upstream marker not found: {startMarker}");
        }

        int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        if (end < 0)
        {
            throw new InvalidDataException($"Upstream end marker not found: {endMarker}");
        }

        return source[start..end];
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingDelimiter(source, openBrace, '{', '}');
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
    }

    private static string ExtractMethod(string source, string signaturePrefix)
    {
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(signaturePrefix, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream method '{signaturePrefix}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + signaturePrefix.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream method '{signaturePrefix}' has no body.");
                }

                int end = FindClosingDelimiter(source, openBrace, '{', '}');
                return source[start..(end + 1)];
            }

            searchIndex = start + signaturePrefix.Length;
        }
    }

    private static int FindClosingDelimiter(string source, int openIndex, char openDelimiter, char closeDelimiter)
    {
        var depth = 0;
        for (var index = openIndex; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '"' or '\'' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal.");
                }

                continue;
            }

            if (current == openDelimiter)
            {
                depth++;
            }
            else if (current == closeDelimiter)
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go declaration.");
    }

    private static string ToGoStringLiteral(string value)
    {
        var builder = new StringBuilder("\"");
        foreach (Rune rune in value.EnumerateRunes())
        {
            int codePoint = rune.Value;
            switch (codePoint)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (codePoint is >= 0x20 and <= 0x7E)
                    {
                        builder.Append((char)codePoint);
                    }
                    else if (codePoint <= 0xFFFF)
                    {
                        builder.Append("\\u").Append(codePoint.ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append("\\U").Append(codePoint.ToString("x8", CultureInfo.InvariantCulture));
                    }

                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    private static void AppendGoLine(StringBuilder builder, string value = "")
    {
        builder.Append(value);
        builder.Append('\n');
    }

    private static int ParseInt(string value, string record) =>
        int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static void AddUnique<TKey>(HashSet<TKey> set, TKey value, string description)
        where TKey : notnull
    {
        if (!set.Add(value))
        {
            throw new InvalidDataException($"Duplicate {description} oracle record: {value}");
        }
    }

    private static void AddUnique<TKey, TValue>(
        Dictionary<TKey, TValue> dictionary,
        TKey key,
        TValue value,
        string description)
        where TKey : notnull
    {
        if (!dictionary.TryAdd(key, value))
        {
            throw new InvalidDataException($"Duplicate {description} oracle record: {key}");
        }
    }

    private static void CheckEqual<T>(T actual, T expected, string description)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidDataException($"{description}: expected [{expected}], found [{actual}].");
        }
    }

    private static void CheckReference(object? actual, object? expected, string description)
    {
        if (!ReferenceEquals(actual, expected))
        {
            throw new InvalidDataException($"{description}: references differ.");
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Check failed: {description}.");
        }
    }
}
