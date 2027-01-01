// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: tsc/internal/scanner/scanner.go and scanner_test.go.
// Apache-2.0 modifications: runtime-generated probe templates for Go and C#.

namespace TypeScriptCS.Rescan.Verify;

internal static class ProbeSources
{
    internal const string GoBridge = """
        package scanner

        // TSCSRescanProbeScanEscapeSequence exposes scanEscapeSequence to the generated probe module.
        func TSCSRescanProbeScanEscapeSequence(s *Scanner, flags int32) string {
            return s.scanEscapeSequence(EscapeSequenceScanningFlags(flags))
        }

        // TSCSRescanProbeScanIdentifier exposes scanIdentifier to the generated probe module.
        func TSCSRescanProbeScanIdentifier(s *Scanner, variant int32) bool {
            return s.scanIdentifier(0, identifierVariant(variant))
        }
        """;

    internal const string GoMain = """
        package main

        import (
            "encoding/json"
            "fmt"
            "os"
            "strings"
            "unicode/utf16"

            "github.com/microsoft/TypeScript/tsc/internal/ast"
            "github.com/microsoft/TypeScript/tsc/internal/core"
            "github.com/microsoft/TypeScript/tsc/internal/diagnostics"
            "github.com/microsoft/TypeScript/tsc/internal/scanner"
            "github.com/microsoft/TypeScript/tsc/internal/stringutil"
        )

        type probeCase struct {
            Name        string `json:"name"`
            Mode        string `json:"mode"`
            Text        string `json:"text"`
            Prescans    int    `json:"prescans"`
            Flag        bool   `json:"flag"`
            ValueOffset int    `json:"valueOffset"`
            Flags       int    `json:"flags"`
            Variant     int    `json:"variant"`
            SkipTrivia  bool   `json:"skipTrivia"`
        }

        type tokenResult struct {
            Kind       int    `json:"kind"`
            FullStart  int    `json:"fullStart"`
            Start      int    `json:"start"`
            End        int    `json:"end"`
            ValueUnits string `json:"valueUnits"`
            Flags      int    `json:"flags"`
            TextUnits  string `json:"textUnits"`
        }

        type diagnosticResult struct {
            Code      int      `json:"code"`
            Start     int      `json:"start"`
            Length    int      `json:"length"`
            ArgsUnits []string `json:"argsUnits"`
        }

        type probeResult struct {
            Name            string             `json:"name"`
            Tokens          []tokenResult      `json:"tokens"`
            Diagnostics     []diagnosticResult `json:"diagnostics"`
            ScalarInt       int                `json:"scalarInt"`
            ScalarBool      bool               `json:"scalarBool"`
            ScalarTextUnits string             `json:"scalarTextUnits"`
            Crashed         bool               `json:"crashed"`
        }

        func encodeUnits(value string) string {
            var builder strings.Builder
            for offset := 0; offset < len(value); {
                decoded, size := stringutil.DecodeJSStringRune(value[offset:])
                if size <= 0 {
                    break
                }
                offset += size
                if utf16.IsSurrogate(decoded) || decoded <= 0xFFFF {
                    fmt.Fprintf(&builder, "%04X", decoded)
                } else if decoded > 0x10FFFF {
                    builder.WriteString("FFFD")
                } else {
                    high, low := utf16.EncodeRune(decoded)
                    fmt.Fprintf(&builder, "%04X%04X", high, low)
                }
            }
            return builder.String()
        }

        func runCase(tc probeCase) (result probeResult) {
            result = probeResult{
                Name:            tc.Name,
                Tokens:          make([]tokenResult, 0),
                Diagnostics:     make([]diagnosticResult, 0),
                ScalarTextUnits: "",
            }
            defer func() {
                if recover() != nil {
                    result.Crashed = true
                }
            }()

            s := scanner.NewScanner()
            variant := core.LanguageVariantStandard
            if tc.Variant == 1 {
                variant = core.LanguageVariantJSX
            }
            s.SetLanguageVariant(variant)
            s.SetSkipTrivia(tc.SkipTrivia)
            s.SetOnError(func(message *diagnostics.Message, start, length int, args ...any) {
                normalized := make([]string, 0, len(args))
                for _, arg := range args {
                    normalized = append(normalized, encodeUnits(fmt.Sprint(arg)))
                }
                result.Diagnostics = append(result.Diagnostics, diagnosticResult{
                    Code:      int(message.Code()),
                    Start:     start,
                    Length:    length,
                    ArgsUnits: normalized,
                })
            })
            s.SetText(tc.Text)

            appendToken := func() {
                result.Tokens = append(result.Tokens, tokenResult{
                    Kind:       int(s.Token()),
                    FullStart:  s.TokenFullStart(),
                    Start:      s.TokenStart(),
                    End:        s.TokenEnd(),
                    ValueUnits: encodeUnits(s.TokenValue()),
                    Flags:      int(s.TokenFlags()),
                    TextUnits:  encodeUnits(s.TokenText()),
                })
            }

            switch tc.Mode {
            case "scan":
                for guard := 0; guard < 512; guard++ {
                    kind := s.Scan()
                    appendToken()
                    if kind == ast.KindEndOfFile {
                        break
                    }
                }
            case "rescan-less":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanLessThanToken()
                appendToken()
            case "rescan-greater":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanGreaterThanToken()
                appendToken()
            case "rescan-template":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanTemplateToken(tc.Flag)
                appendToken()
            case "template-sequence":
                for guard := 0; guard < 128; guard++ {
                    kind := s.Scan()
                    appendToken()
                    if kind == ast.KindCloseBraceToken {
                        kind = s.ReScanTemplateToken(tc.Flag)
                        appendToken()
                        if kind == ast.KindTemplateTail || kind == ast.KindNoSubstitutionTemplateLiteral {
                            break
                        }
                    }
                    if kind == ast.KindEndOfFile || kind == ast.KindNoSubstitutionTemplateLiteral {
                        break
                    }
                }
            case "rescan-asterisk-equals":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanAsteriskEqualsToken()
                appendToken()
            case "rescan-hash":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanHashToken()
                appendToken()
            case "rescan-question":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanQuestionToken()
                appendToken()
            case "jsx-token":
                s.ScanJsxTokenEx(tc.Flag)
                appendToken()
            case "jsx-rescan":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanJsxToken(tc.Flag)
                appendToken()
            case "jsx-identifier":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ScanJsxIdentifier()
                appendToken()
            case "jsx-attribute":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ScanJsxAttributeValue()
                appendToken()
            case "jsx-attribute-rescan":
                for i := 0; i < tc.Prescans; i++ { s.Scan() }
                s.ReScanJsxAttributeValue()
                appendToken()
            case "jsdoc-token":
                for guard := 0; guard < 512; guard++ {
                    kind := s.ScanJSDocToken()
                    appendToken()
                    if kind == ast.KindEndOfFile {
                        break
                    }
                }
            case "jsdoc-text":
                for guard := 0; guard < 512; guard++ {
                    kind := s.ScanJSDocCommentTextToken(tc.Flag)
                    appendToken()
                    if kind == ast.KindEndOfFile {
                        break
                    }
                }
            case "jsdoc-follow":
                for i := 0; i < tc.Prescans; i++ { s.ScanJSDocToken() }
                result.ScalarBool = s.CanFollowJSDocAt()
                appendToken()
            case "offset":
                result.ScalarInt = scanner.GetStringLiteralSourceOffset(tc.Text, tc.ValueOffset, tc.Flag)
            case "escape":
                result.ScalarTextUnits = encodeUnits(scanner.TSCSRescanProbeScanEscapeSequence(s, int32(tc.Flags)))
                appendToken()
            case "identifier":
                result.ScalarBool = scanner.TSCSRescanProbeScanIdentifier(s, int32(tc.Flags))
                appendToken()
            default:
                panic("unknown probe mode: " + tc.Mode)
            }

            return result
        }

        func main() {
            if len(os.Args) != 3 {
                fmt.Fprintln(os.Stderr, "usage: oracle <cases.json> <results.json>")
                os.Exit(2)
            }
            data, err := os.ReadFile(os.Args[1])
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            var cases []probeCase
            if err := json.Unmarshal(data, &cases); err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }

            results := make([]probeResult, 0, len(cases))
            for _, tc := range cases {
                results = append(results, runCase(tc))
            }
            encoded, err := json.Marshal(results)
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            if err := os.WriteFile(os.Args[2], encoded, 0o644); err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
        }
        """;

    internal const string CSharpMain = """
        using System.Globalization;
        using System.Text;
        using System.Text.Json;
        using TypeScriptCS.Ast;
        using TypeScriptCS.Core;
        using TypeScriptCS.Diagnostics;
        using EscapeSequenceScanningFlags = TypeScriptCS.Scanner.EscapeSequenceScanningFlags;
        using IdentifierVariant = TypeScriptCS.Scanner.IdentifierVariant;
        using ScannerClass = TypeScriptCS.Scanner.Scanner;

        namespace TypeScriptCS.Rescan.GeneratedProbe;

        internal static class Program
        {
            private static readonly JsonSerializerOptions JsonOptions = new()
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                WriteIndented = false,
            };

            private static int Main(string[] args)
            {
                if (args.Length != 2)
                {
                    Console.Error.WriteLine("usage: probe <cases.json> <results.json>");
                    return 2;
                }

                List<ProbeCase>? cases = JsonSerializer.Deserialize<List<ProbeCase>>(
                    File.ReadAllText(args[0]),
                    JsonOptions);
                if (cases is null)
                {
                    Console.Error.WriteLine("cases JSON was null");
                    return 2;
                }

                var results = new List<ProbeResult>(cases.Count);
                foreach (ProbeCase testCase in cases)
                {
                    results.Add(RunCase(testCase));
                }
                File.WriteAllText(args[1], JsonSerializer.Serialize(results, JsonOptions));
                return 0;
            }

            private static ProbeResult RunCase(ProbeCase testCase)
            {
                var result = new ProbeResult
                {
                    Name = testCase.Name,
                    Tokens = [],
                    Diagnostics = [],
                    ScalarTextUnits = string.Empty,
                };
                try
                {
                    ScannerClass scanner = ScannerClass.NewScanner();
                    scanner.SetLanguageVariant(testCase.Variant == 1 ? LanguageVariant.JSX : LanguageVariant.Standard);
                    scanner.SetSkipTrivia(testCase.SkipTrivia);
                    scanner.SetOnError((Message message, int start, int length, object?[]? args) =>
                    {
                        var normalized = new List<string>();
                        if (args is not null)
                        {
                            foreach (object? arg in args)
                            {
                                normalized.Add(EncodeUnits(Convert.ToString(arg, CultureInfo.InvariantCulture) ?? string.Empty));
                            }
                        }
                        result.Diagnostics.Add(new DiagnosticResult
                        {
                            Code = message.Code,
                            Start = start,
                            Length = length,
                            ArgsUnits = normalized,
                        });
                    });
                    scanner.SetText(testCase.Text);

                    void AppendToken()
                    {
                        result.Tokens.Add(new TokenResult
                        {
                            Kind = (int)scanner.Token(),
                            FullStart = scanner.TokenFullStart(),
                            Start = scanner.TokenStart(),
                            End = scanner.TokenEnd(),
                            ValueUnits = EncodeUnits(scanner.TokenValue()),
                            Flags = (int)scanner.TokenFlags(),
                            TextUnits = EncodeUnits(scanner.TokenText()),
                        });
                    }

                    switch (testCase.Mode)
                    {
                        case "scan":
                            for (int guard = 0; guard < 512; guard++)
                            {
                                Kind kind = scanner.Scan();
                                AppendToken();
                                if (kind == Kind.EndOfFile) { break; }
                            }
                            break;
                        case "rescan-less":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanLessThanToken();
                            AppendToken();
                            break;
                        case "rescan-greater":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanGreaterThanToken();
                            AppendToken();
                            break;
                        case "rescan-template":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanTemplateToken(testCase.Flag);
                            AppendToken();
                            break;
                        case "template-sequence":
                            for (int guard = 0; guard < 128; guard++)
                            {
                                Kind kind = scanner.Scan();
                                AppendToken();
                                if (kind == Kind.CloseBraceToken)
                                {
                                    kind = scanner.ReScanTemplateToken(testCase.Flag);
                                    AppendToken();
                                    if (kind == Kind.TemplateTail || kind == Kind.NoSubstitutionTemplateLiteral) { break; }
                                }
                                if (kind == Kind.EndOfFile || kind == Kind.NoSubstitutionTemplateLiteral) { break; }
                            }
                            break;
                        case "rescan-asterisk-equals":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanAsteriskEqualsToken();
                            AppendToken();
                            break;
                        case "rescan-hash":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanHashToken();
                            AppendToken();
                            break;
                        case "rescan-question":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanQuestionToken();
                            AppendToken();
                            break;
                        case "jsx-token":
                            scanner.ScanJsxTokenEx(testCase.Flag);
                            AppendToken();
                            break;
                        case "jsx-rescan":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanJsxToken(testCase.Flag);
                            AppendToken();
                            break;
                        case "jsx-identifier":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ScanJsxIdentifier();
                            AppendToken();
                            break;
                        case "jsx-attribute":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ScanJsxAttributeValue();
                            AppendToken();
                            break;
                        case "jsx-attribute-rescan":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.Scan(); }
                            scanner.ReScanJsxAttributeValue();
                            AppendToken();
                            break;
                        case "jsdoc-token":
                            for (int guard = 0; guard < 512; guard++)
                            {
                                Kind kind = scanner.ScanJSDocToken();
                                AppendToken();
                                if (kind == Kind.EndOfFile) { break; }
                            }
                            break;
                        case "jsdoc-text":
                            for (int guard = 0; guard < 512; guard++)
                            {
                                Kind kind = scanner.ScanJSDocCommentTextToken(testCase.Flag);
                                AppendToken();
                                if (kind == Kind.EndOfFile) { break; }
                            }
                            break;
                        case "jsdoc-follow":
                            for (int i = 0; i < testCase.Prescans; i++) { scanner.ScanJSDocToken(); }
                            result.ScalarBool = scanner.CanFollowJSDocAt();
                            AppendToken();
                            break;
                        case "offset":
                            result.ScalarInt = ScannerClass.GetStringLiteralSourceOffset(
                                testCase.Text,
                                testCase.ValueOffset,
                                testCase.Flag);
                            break;
                        case "escape":
                            result.ScalarTextUnits = EncodeUnits(
                                scanner.ScanEscapeSequence((EscapeSequenceScanningFlags)testCase.Flags));
                            AppendToken();
                            break;
                        case "identifier":
                            result.ScalarBool = scanner.ScanIdentifier(0, (IdentifierVariant)testCase.Flags);
                            AppendToken();
                            break;
                        default:
                            throw new InvalidOperationException("unknown probe mode: " + testCase.Mode);
                    }
                }
                catch
                {
                    result.Crashed = true;
                }
                return result;
            }

            private static string EncodeUnits(string value)
            {
                var builder = new StringBuilder(value.Length * 4);
                foreach (char ch in value)
                {
                    builder.Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                }
                return builder.ToString();
            }
        }

        internal sealed class ProbeCase
        {
            public string Name { get; set; } = string.Empty;
            public string Mode { get; set; } = string.Empty;
            public string Text { get; set; } = string.Empty;
            public int Prescans { get; set; }
            public bool Flag { get; set; }
            public int ValueOffset { get; set; }
            public int Flags { get; set; }
            public int Variant { get; set; }
            public bool SkipTrivia { get; set; } = true;
        }

        internal sealed class ProbeResult
        {
            public string Name { get; set; } = string.Empty;
            public List<TokenResult> Tokens { get; set; } = [];
            public List<DiagnosticResult> Diagnostics { get; set; } = [];
            public int ScalarInt { get; set; }
            public bool ScalarBool { get; set; }
            public string ScalarTextUnits { get; set; } = string.Empty;
            public bool Crashed { get; set; }
        }

        internal sealed class TokenResult
        {
            public int Kind { get; set; }
            public int FullStart { get; set; }
            public int Start { get; set; }
            public int End { get; set; }
            public string ValueUnits { get; set; } = string.Empty;
            public int Flags { get; set; }
            public string TextUnits { get; set; } = string.Empty;
        }

        internal sealed class DiagnosticResult
        {
            public int Code { get; set; }
            public int Start { get; set; }
            public int Length { get; set; }
            public List<string> ArgsUnits { get; set; } = [];
        }
        """;
}
