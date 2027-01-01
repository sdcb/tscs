// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/scanner/scanner.go and
// .reference/TypeScript/tsc/internal/ast/kind_generated.go, observed through
// eng/oracle/cmd/scanner-oracle/main.go.
// Apache-2.0 modifications: differential verifier for the C# scanner against
// committed Go scanner snapshots with UTF-8 byte offsets.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Scanner;

namespace ScannerVerifier;

/// <summary>Records the stable portion of one scanner error callback.</summary>
internal sealed record DiagnosticRecord(int Code, int Pos, int Length);

/// <summary>Records the reference options that configure one scanner run.</summary>
internal sealed record ReferenceOptions(LanguageVariant Variant, ScriptTarget Target, bool SkipTrivia);

/// <summary>Records one expected token decoded from a Go oracle snapshot.</summary>
internal sealed record ReferenceToken(
    int Index,
    int FullStart,
    int Pos,
    int End,
    int Kind,
    string KindName,
    int Flags,
    byte[] TextBytes,
    byte[] ValueBytes,
    DiagnosticRecord[] Diagnostics);

/// <summary>Records one parsed scanner oracle reference document.</summary>
internal sealed record ReferenceDocument(
    string InputName,
    byte[] InputSha256,
    ReferenceOptions Options,
    ReferenceToken[] Tokens);

/// <summary>Records one token observed from the C# scanner.</summary>
internal sealed record ScannedToken(
    int Index,
    int FullStart,
    int Pos,
    int End,
    int Kind,
    string KindName,
    int Flags,
    byte[] TextBytes,
    byte[] ValueBytes,
    DiagnosticRecord[] Diagnostics);

/// <summary>Records one expected-versus-actual comparison difference.</summary>
internal sealed record Difference(string Path, string Expected, string Actual);

/// <summary>Records the outcome of verifying one scanner reference snapshot.</summary>
internal sealed record CaseResult(
    int ReferenceTokenCount,
    int ScannedTokenCount,
    IReadOnlyList<Difference> Differences)
{
    /// <summary>Gets whether the scanner matched every compared field.</summary>
    public bool Passed => Differences.Count == 0;
}

/// <summary>Runs differential verification of the C# scanner against committed Go snapshots.</summary>
internal static class Program
{
    private const int MaxDisplayedDifferences = 20;
    private const string Usage = "Usage: ScannerVerifier [--inputs <dir>] [--reference <dir>] [--artifacts <dir>] [--self-test]";

    private static readonly string[] CommittedScannerCases =
    [
        "all-keywords",
        "binary-marker",
        "jsx-variant",
        "jsx-vs-standard",
        "keywords-and-punctuation",
        "literal-flags-and-jsdoc",
        "trivia-and-conflict",
        "unicode-utf8-offsets",
    ];

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] is "--help" or "-h")
            {
                Console.WriteLine(Usage);
                Console.WriteLine("  --inputs <dir>     directory containing raw scanner input files");
                Console.WriteLine("  --reference <dir>  directory containing Go scanner token snapshots");
                Console.WriteLine("  --artifacts <dir>  oracle artifacts root with inputs/scanner and reference/go/scanner");
                Console.WriteLine("  --self-test        run raw-byte and failure-detection regression checks");
                return 0;
            }
            if (args.Length == 1 && args[0] == "--self-test")
            {
                RunSelfTest();
                return 0;
            }

            bool enforceCommittedInventory = args.Length == 0;
            (string inputDirectory, string referenceDirectory) = ParseArguments(args);
            string[] referencePaths = Directory.GetFiles(referenceDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal)
                .ToArray();
            if (referencePaths.Length == 0)
            {
                throw new InvalidDataException($"No scanner reference snapshots found in {referenceDirectory}.");
            }
            if (enforceCommittedInventory)
            {
                EnsureCommittedCaseInventory(referencePaths);
            }

            int passed = 0;
            int failed = 0;
            int errors = 0;
            int passedTokens = 0;
            foreach (string referencePath in referencePaths)
            {
                string caseName = Path.GetFileNameWithoutExtension(referencePath);
                try
                {
                    CaseResult result = VerifyCase(referencePath, inputDirectory);
                    if (result.Passed)
                    {
                        passed++;
                        passedTokens += result.ScannedTokenCount;
                        Console.WriteLine(FormattableString.Invariant($"PASS {caseName} ({result.ScannedTokenCount} tokens)"));
                    }
                    else
                    {
                        failed++;
                        Console.WriteLine(FormattableString.Invariant(
                            $"FAIL {caseName} ({result.ReferenceTokenCount} reference tokens, {result.ScannedTokenCount} scanned tokens, {result.Differences.Count} differences)"));
                        int displayed = Math.Min(result.Differences.Count, MaxDisplayedDifferences);
                        for (int index = 0; index < displayed; index++)
                        {
                            Difference difference = result.Differences[index];
                            Console.WriteLine($"  {difference.Path}: expected {difference.Expected}, actual {difference.Actual}");
                        }
                        if (result.Differences.Count > displayed)
                        {
                            Console.WriteLine(FormattableString.Invariant(
                                $"  ... {result.Differences.Count - displayed} more differences"));
                        }
                    }
                }
                catch (Exception exception)
                {
                    errors++;
                    Console.WriteLine($"ERROR {caseName}: {exception.Message}");
                }
            }

            int total = passed + failed + errors;
            if (failed == 0 && errors == 0)
            {
                Console.WriteLine(FormattableString.Invariant($"PASS {passed} scanner cases ({passedTokens} tokens)"));
            }
            else
            {
                Console.WriteLine(FormattableString.Invariant(
                    $"FAILED: {passed} passed, {failed} failed, {errors} errors ({total} cases)"));
            }
            return GetExitCode(failed, errors);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static (string InputDirectory, string ReferenceDirectory) ParseArguments(string[] args)
    {
        string? inputs = null;
        string? reference = null;
        string? artifacts = null;

        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--inputs":
                    inputs = ResolveArgumentPath(args, ref index, "--inputs");
                    break;
                case "--reference":
                    reference = ResolveArgumentPath(args, ref index, "--reference");
                    break;
                case "--artifacts":
                    artifacts = ResolveArgumentPath(args, ref index, "--artifacts");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        string currentDirectory = Directory.GetCurrentDirectory();
        string inputDirectory;
        string referenceDirectory;
        if (artifacts is not null)
        {
            inputDirectory = inputs ?? Path.Combine(artifacts, "inputs", "scanner");
            referenceDirectory = reference ?? Path.Combine(artifacts, "reference", "go", "scanner");
        }
        else
        {
            inputDirectory = inputs ?? Path.Combine(currentDirectory, "eng", "oracle", "artifacts", "inputs", "scanner");
            referenceDirectory = reference ?? Path.Combine(currentDirectory, "eng", "oracle", "artifacts", "reference", "go", "scanner");
        }

        if (!Directory.Exists(inputDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Scanner input directory not found: {inputDirectory}. Run from the repository root or pass --inputs <dir>.");
        }
        if (!Directory.Exists(referenceDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Scanner reference directory not found: {referenceDirectory}. Run from the repository root or pass --reference <dir>.");
        }

        return (inputDirectory, referenceDirectory);
    }

    private static string ResolveArgumentPath(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for {option}. {Usage}");
        }

        index++;
        return Path.GetFullPath(args[index]);
    }

    private static CaseResult VerifyCase(string referencePath, string inputDirectory)
    {
        byte[] referenceBytes = File.ReadAllBytes(referencePath);
        ReferenceDocument document = ParseReferenceDocument(referenceBytes);

        string inputPath = Path.Combine(inputDirectory, document.InputName);
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException($"Input file not found for {document.InputName}: {inputPath}", inputPath);
        }
        byte[] inputBytes = File.ReadAllBytes(inputPath);
        return VerifyDocument(document, inputBytes);
    }

    private static CaseResult VerifyDocument(ReferenceDocument document, byte[] inputBytes)
    {
        var differences = new List<Difference>();
        byte[] actualInputSha256 = SHA256.HashData(inputBytes);
        if (!document.InputSha256.AsSpan().SequenceEqual(actualInputSha256))
        {
            differences.Add(new Difference(
                "/inputSha256", FormatHex(document.InputSha256), FormatHex(actualInputSha256)));
        }

        Scanner scanner = Scanner.NewScanner();
        scanner.SetLanguageVariant(document.Options.Variant);
        scanner.SetScriptTarget(document.Options.Target);
        scanner.SetSkipTrivia(document.Options.SkipTrivia);

        var pendingDiagnostics = new List<DiagnosticRecord>();
        ErrorCallback onError = (Message diagnostic, int start, int length, object?[]? _) =>
        {
            pendingDiagnostics.Add(new DiagnosticRecord(diagnostic.Code, start, length));
        };
        scanner.SetOnError(onError);
        SetInputText(scanner, inputBytes);

        int maxTokens = Math.Max(inputBytes.Length + 2, 16);
        var actualTokens = new List<ScannedToken>();
        bool exceededTokenLimit = false;
        while (true)
        {
            if (actualTokens.Count >= maxTokens)
            {
                exceededTokenLimit = true;
                break;
            }

            pendingDiagnostics.Clear();
            Kind kind = scanner.Scan();
            DiagnosticRecord[] diagnostics = pendingDiagnostics.ToArray();
            actualTokens.Add(new ScannedToken(
                Index: actualTokens.Count,
                FullStart: scanner.TokenFullStart(),
                Pos: scanner.TokenStart(),
                End: scanner.TokenEnd(),
                Kind: (int)kind,
                KindName: GetKindName(kind),
                Flags: (int)scanner.TokenFlags(),
                TextBytes: ReadTokenTextBytes(scanner),
                ValueBytes: ReadTokenValueBytes(scanner),
                Diagnostics: diagnostics));

            if (kind == Kind.EndOfFile)
            {
                break;
            }
        }

        if (exceededTokenLimit)
        {
            differences.Add(new Difference(
                "/tokens",
                FormattableString.Invariant($"termination at EndOfFile within {maxTokens} tokens"),
                "token limit exceeded"));
        }

        ReferenceToken[] expectedTokens = document.Tokens;
        if (expectedTokens.Length != actualTokens.Count)
        {
            differences.Add(new Difference(
                "/tokens",
                FormattableString.Invariant($"{expectedTokens.Length} tokens"),
                FormattableString.Invariant($"{actualTokens.Count} tokens")));
        }

        int comparable = Math.Min(expectedTokens.Length, actualTokens.Count);
        for (int index = 0; index < comparable; index++)
        {
            CompareToken(index, expectedTokens[index], actualTokens[index], differences);
        }

        for (int index = comparable; index < expectedTokens.Length; index++)
        {
            differences.Add(new Difference(
                FormattableString.Invariant($"/tokens/{index}"),
                $"{expectedTokens[index].KindName} ({expectedTokens[index].Kind.ToString(CultureInfo.InvariantCulture)})",
                "missing"));
        }

        for (int index = comparable; index < actualTokens.Count; index++)
        {
            differences.Add(new Difference(
                FormattableString.Invariant($"/tokens/{index}"),
                "no extra token",
                $"{actualTokens[index].KindName} ({actualTokens[index].Kind.ToString(CultureInfo.InvariantCulture)})"));
        }

        if (!exceededTokenLimit && (actualTokens.Count == 0 || actualTokens[^1].Kind != (int)Kind.EndOfFile))
        {
            int lastIndex = Math.Max(actualTokens.Count - 1, 0);
            differences.Add(new Difference(
                FormattableString.Invariant($"/tokens/{lastIndex}/kind"),
                GetKindName(Kind.EndOfFile),
                actualTokens.Count == 0 ? "no tokens" : actualTokens[^1].KindName));
        }

        return new CaseResult(expectedTokens.Length, actualTokens.Count, differences);
    }

    private static ReferenceDocument ParseReferenceDocument(byte[] referenceBytes)
    {
        using JsonDocument json = JsonDocument.Parse(referenceBytes);
        JsonElement root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("$: expected a JSON object.");
        }

        int schemaVersion = RequireInt32(root, "schemaVersion", "$");
        if (schemaVersion != 1)
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"$.schemaVersion: unsupported schema version {schemaVersion}; expected 1."));
        }

        string offsetUnit = RequireString(root, "offsetUnit", "$");
        if (!string.Equals(offsetUnit, "utf8-byte", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"$.offsetUnit: expected \"utf8-byte\", found \"{offsetUnit}\".");
        }

        string inputName = RequireString(root, "inputName", "$");
        ValidateInputName(inputName);

        string inputSha256Hex = RequireString(root, "inputSha256", "$");
        byte[] inputSha256 = ParseHex(inputSha256Hex, "$.inputSha256");
        if (inputSha256.Length != SHA256.HashSizeInBytes)
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"$.inputSha256: expected a {SHA256.HashSizeInBytes}-byte SHA-256 digest."));
        }

        JsonElement optionsElement = RequireProperty(root, "options", "$");
        if (optionsElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("$.options: expected a JSON object.");
        }

        var options = new ReferenceOptions(
            ParseVariant(RequireString(optionsElement, "variant", "$.options")),
            ParseTarget(RequireString(optionsElement, "target", "$.options")),
            RequireBool(optionsElement, "skipTrivia", "$.options"));

        ReferenceToken[] tokens = ParseTokens(RequireProperty(root, "tokens", "$"));
        return new ReferenceDocument(inputName, inputSha256, options, tokens);
    }

    private static ReferenceToken[] ParseTokens(JsonElement tokensElement)
    {
        if (tokensElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("$.tokens: expected a JSON array.");
        }

        int count = tokensElement.GetArrayLength();
        if (count == 0)
        {
            throw new InvalidDataException("$.tokens: expected the terminating EndOfFile token.");
        }

        var tokens = new ReferenceToken[count];
        for (int index = 0; index < count; index++)
        {
            string path = FormattableString.Invariant($"$.tokens[{index}]");
            JsonElement tokenElement = tokensElement[index];
            if (tokenElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"{path}: expected a JSON object.");
            }

            int declaredIndex = RequireInt32(tokenElement, "index", path);
            if (declaredIndex != index)
            {
                throw new InvalidDataException(FormattableString.Invariant(
                    $"{path}.index: expected {index}, found {declaredIndex}."));
            }

            int fullStart = RequireInt32(tokenElement, "fullStart", path);
            int pos = RequireInt32(tokenElement, "pos", path);
            int end = RequireInt32(tokenElement, "end", path);
            int kind = RequireInt32(tokenElement, "kind", path);
            if (kind < short.MinValue || kind > short.MaxValue)
            {
                throw new InvalidDataException(FormattableString.Invariant(
                    $"{path}.kind: {kind} is outside the signed 16-bit Kind range."));
            }
            string kindName = RequireString(tokenElement, "kindName", path);
            int flags = RequireInt32(tokenElement, "flags", path);
            byte[] textBytes = ParseHex(RequireString(tokenElement, "textHex", path), $"{path}.textHex");
            byte[] valueBytes = ParseHex(RequireString(tokenElement, "valueHex", path), $"{path}.valueHex");
            DiagnosticRecord[] diagnostics = ParseDiagnostics(
                RequireProperty(tokenElement, "diagnostics", path), $"{path}.diagnostics");

            tokens[index] = new ReferenceToken(
                declaredIndex, fullStart, pos, end, kind, kindName, flags, textBytes, valueBytes, diagnostics);
        }

        for (int index = 0; index < count; index++)
        {
            bool isEndOfFile = tokens[index].Kind == (int)Kind.EndOfFile;
            bool isLast = index == count - 1;
            if (isEndOfFile && !isLast)
            {
                throw new InvalidDataException(FormattableString.Invariant(
                    $"$.tokens[{index}]: EndOfFile must be the final reference token."));
            }
            if (isLast && !isEndOfFile)
            {
                throw new InvalidDataException(FormattableString.Invariant(
                    $"$.tokens[{index}]: final reference token must have EndOfFile kind {(int)Kind.EndOfFile}."));
            }
        }

        if (!string.Equals(tokens[^1].KindName, GetKindName(Kind.EndOfFile), StringComparison.Ordinal))
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"$.tokens[{count - 1}].kindName: expected \"{GetKindName(Kind.EndOfFile)}\", found \"{tokens[^1].KindName}\"."));
        }

        return tokens;
    }

    private static DiagnosticRecord[] ParseDiagnostics(JsonElement diagnosticsElement, string path)
    {
        if (diagnosticsElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"{path}: expected a JSON array.");
        }

        int count = diagnosticsElement.GetArrayLength();
        if (count == 0)
        {
            return [];
        }

        var diagnostics = new DiagnosticRecord[count];
        for (int index = 0; index < count; index++)
        {
            string itemPath = FormattableString.Invariant($"{path}[{index}]");
            JsonElement item = diagnosticsElement[index];
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"{itemPath}: expected a JSON object.");
            }

            diagnostics[index] = new DiagnosticRecord(
                RequireInt32(item, "code", itemPath),
                RequireInt32(item, "pos", itemPath),
                RequireInt32(item, "length", itemPath));
        }

        return diagnostics;
    }

    private static void CompareToken(
        int index,
        ReferenceToken expected,
        ScannedToken actual,
        List<Difference> differences)
    {
        string path = FormattableString.Invariant($"/tokens/{index}");
        CompareInt(differences, $"{path}/index", expected.Index, actual.Index);
        CompareInt(differences, $"{path}/fullStart", expected.FullStart, actual.FullStart);
        CompareInt(differences, $"{path}/pos", expected.Pos, actual.Pos);
        CompareInt(differences, $"{path}/end", expected.End, actual.End);
        CompareInt(differences, $"{path}/kind", expected.Kind, actual.Kind);
        CompareString(differences, $"{path}/kindName", expected.KindName, actual.KindName);
        CompareInt(differences, $"{path}/flags", expected.Flags, actual.Flags);
        CompareBytes(differences, $"{path}/textHex", expected.TextBytes, actual.TextBytes);
        CompareBytes(differences, $"{path}/valueHex", expected.ValueBytes, actual.ValueBytes);
        CompareDiagnostics(differences, $"{path}/diagnostics", expected.Diagnostics, actual.Diagnostics);
    }

    private static void CompareDiagnostics(
        List<Difference> differences,
        string path,
        DiagnosticRecord[] expected,
        DiagnosticRecord[] actual)
    {
        if (expected.Length != actual.Length)
        {
            CompareInt(differences, path, expected.Length, actual.Length);
        }

        int comparable = Math.Min(expected.Length, actual.Length);
        for (int index = 0; index < comparable; index++)
        {
            string itemPath = FormattableString.Invariant($"{path}/{index}");
            CompareInt(differences, $"{itemPath}/code", expected[index].Code, actual[index].Code);
            CompareInt(differences, $"{itemPath}/pos", expected[index].Pos, actual[index].Pos);
            CompareInt(differences, $"{itemPath}/length", expected[index].Length, actual[index].Length);
        }

        for (int index = comparable; index < expected.Length; index++)
        {
            differences.Add(new Difference(
                FormattableString.Invariant($"{path}/{index}"),
                $"code {expected[index].Code.ToString(CultureInfo.InvariantCulture)}",
                "missing"));
        }

        for (int index = comparable; index < actual.Length; index++)
        {
            differences.Add(new Difference(
                FormattableString.Invariant($"{path}/{index}"),
                "no extra diagnostic",
                $"code {actual[index].Code.ToString(CultureInfo.InvariantCulture)}"));
        }
    }

    private static void CompareInt(List<Difference> differences, string path, int expected, int actual)
    {
        if (expected != actual)
        {
            differences.Add(new Difference(
                path,
                expected.ToString(CultureInfo.InvariantCulture),
                actual.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static void CompareString(List<Difference> differences, string path, string expected, string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            differences.Add(new Difference(path, Quote(expected), Quote(actual)));
        }
    }

    private static void CompareBytes(List<Difference> differences, string path, byte[] expected, byte[] actual)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            differences.Add(new Difference(path, FormatHex(expected), FormatHex(actual)));
        }
    }

    private static JsonElement RequireProperty(JsonElement parent, string propertyName, string path)
    {
        if (parent.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{path}: expected a JSON object.");
        }
        if (!parent.TryGetProperty(propertyName, out JsonElement value))
        {
            throw new InvalidDataException($"{path}: missing required property '{propertyName}'.");
        }
        return value;
    }

    private static string RequireString(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"{path}.{propertyName}: expected a string.");
        }
        return value.GetString()
            ?? throw new InvalidDataException($"{path}.{propertyName}: expected a non-null string.");
    }

    private static int RequireInt32(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
        {
            throw new InvalidDataException($"{path}.{propertyName}: expected a 32-bit signed integer.");
        }
        return result;
    }

    private static bool RequireBool(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidDataException($"{path}.{propertyName}: expected a boolean.");
        }
        return value.GetBoolean();
    }

    private static byte[] ParseHex(string value, string path)
    {
        try
        {
            return Convert.FromHexString(value);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"{path}: expected an even-length hexadecimal string.", exception);
        }
    }

    private static void ValidateInputName(string inputName)
    {
        if (inputName.Length == 0 ||
            inputName is "." or ".." ||
            inputName.IndexOfAny(['/', '\\', '\0']) >= 0 ||
            !string.Equals(inputName, Path.GetFileName(inputName), StringComparison.Ordinal))
        {
            throw new InvalidDataException($"$.inputName: expected a plain file name, found \"{inputName}\".");
        }
    }

    private static LanguageVariant ParseVariant(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "standard" => LanguageVariant.Standard,
            "jsx" => LanguageVariant.JSX,
            _ => throw new InvalidDataException($"$.options.variant: unknown language variant \"{value}\"."),
        };
    }

    private static ScriptTarget ParseTarget(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "none" => ScriptTarget.None,
            "es5" => ScriptTarget.ES5,
            "es2015" => ScriptTarget.ES2015,
            "es2016" => ScriptTarget.ES2016,
            "es2017" => ScriptTarget.ES2017,
            "es2018" => ScriptTarget.ES2018,
            "es2019" => ScriptTarget.ES2019,
            "es2020" => ScriptTarget.ES2020,
            "es2021" => ScriptTarget.ES2021,
            "es2022" => ScriptTarget.ES2022,
            "es2023" => ScriptTarget.ES2023,
            "es2024" => ScriptTarget.ES2024,
            "es2025" => ScriptTarget.ES2025,
            "es2026" => ScriptTarget.ES2026,
            "esnext" => ScriptTarget.ESNext,
            "json" => ScriptTarget.JSON,
            "latest" => ScriptTarget.Latest,
            "latest-standard" => ScriptTarget.LatestStandard,
            _ => throw new InvalidDataException($"$.options.target: unknown script target \"{value}\"."),
        };
    }

    private static void EnsureCommittedCaseInventory(string[] referencePaths)
    {
        var available = referencePaths
            .Select(static path => Path.GetFileNameWithoutExtension(path))
            .ToHashSet(StringComparer.Ordinal);
        string[] missing = CommittedScannerCases
            .Where(name => !available.Contains(name))
            .ToArray();
        if (missing.Length != 0)
        {
            throw new InvalidDataException(
                $"Committed scanner snapshot inventory is missing: {string.Join(", ", missing)}.");
        }
    }

    private static void RunSelfTest()
    {
        byte[] rawBytes = [0xFF];
        ReferenceDocument expected = CreateInvalidByteSelfTestDocument(rawBytes);

        CaseResult rawResult = VerifyDocument(expected, rawBytes);
        if (!rawResult.Passed || rawResult.ScannedTokenCount != expected.Tokens.Length)
        {
            Difference first = rawResult.Differences.Count > 0
                ? rawResult.Differences[0]
                : new Difference("/tokens", "two tokens", rawResult.ScannedTokenCount.ToString(CultureInfo.InvariantCulture));
            throw new InvalidDataException(
                $"Scanner raw-byte self-test failed at {first.Path}: expected {first.Expected}, actual {first.Actual}.");
        }

        byte[] degradedBytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(rawBytes));
        CaseResult degradedResult = VerifyDocument(expected, degradedBytes);
        ExpectSelfTestDifference(
            degradedResult,
            "/inputSha256",
            FormatHex(expected.InputSha256),
            FormatHex(SHA256.HashData(degradedBytes)));
        ExpectSelfTestDifference(degradedResult, "/tokens/0/end", "1", "3");
        ExpectSelfTestDifference(degradedResult, "/tokens/0/textHex", "ff", "efbfbd");
        ExpectSelfTestDifference(degradedResult, "/tokens/1/fullStart", "1", "3");
        ExpectSelfTestDifference(degradedResult, "/tokens/1/pos", "1", "3");
        ExpectSelfTestDifference(degradedResult, "/tokens/1/end", "1", "3");
        if (degradedResult.Differences.Count != 6)
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"Scanner degraded-string self-test expected 6 differences, found {degradedResult.Differences.Count}."));
        }

        if (GetExitCode(0, 0) != 0 || GetExitCode(1, 0) != 1 || GetExitCode(0, 1) != 1)
        {
            throw new InvalidDataException("Scanner verifier exit-code mapping regressed.");
        }

        Console.WriteLine("PASS scanner verifier self-test (raw byte fidelity, degraded string detection, exit code)");
    }

    private static ReferenceDocument CreateInvalidByteSelfTestDocument(byte[] rawBytes)
    {
        return new ReferenceDocument(
            InputName: "invalid-byte-selftest.bin",
            InputSha256: SHA256.HashData(rawBytes),
            Options: new ReferenceOptions(LanguageVariant.Standard, ScriptTarget.ESNext, SkipTrivia: true),
            Tokens:
            [
                new ReferenceToken(
                    Index: 0,
                    FullStart: 0,
                    Pos: 0,
                    End: 1,
                    Kind: (int)Kind.NonTextFileMarkerTrivia,
                    KindName: GetKindName(Kind.NonTextFileMarkerTrivia),
                    Flags: 0,
                    TextBytes: [0xFF],
                    ValueBytes: [],
                    Diagnostics: [new DiagnosticRecord(DiagnosticMessages.FileAppearsToBeBinary.Code, 0, 0)]),
                new ReferenceToken(
                    Index: 1,
                    FullStart: 1,
                    Pos: 1,
                    End: 1,
                    Kind: (int)Kind.EndOfFile,
                    KindName: GetKindName(Kind.EndOfFile),
                    Flags: 0,
                    TextBytes: [],
                    ValueBytes: [],
                    Diagnostics: []),
            ]);
    }

    private static void ExpectSelfTestDifference(CaseResult result, string path, string expected, string actual)
    {
        foreach (Difference difference in result.Differences)
        {
            if (difference.Path == path && difference.Expected == expected && difference.Actual == actual)
            {
                return;
            }
        }
        throw new InvalidDataException(
            $"Scanner self-test did not report {path}: expected {expected}, actual {actual}.");
    }

    private static int GetExitCode(int failed, int errors)
    {
        return failed == 0 && errors == 0 ? 0 : 1;
    }

    // Pass raw input bytes directly and copy token text bytes before the next scan,
    // avoiding any UTF-16 string round trip for invalid UTF-8.
    private static void SetInputText(Scanner scanner, byte[] inputBytes)
    {
        scanner.SetTextBytes(inputBytes);
    }

    private static byte[] ReadTokenTextBytes(Scanner scanner)
    {
        return scanner.TokenTextBytes().ToArray();
    }

    private static byte[] ReadTokenValueBytes(Scanner scanner)
    {
        return Encoding.UTF8.GetBytes(scanner.TokenValue());
    }

    private static string GetKindName(Kind kind)
    {
        const string prefix = "Kind";
        string goName = kind.ToGoString();
        return goName.StartsWith(prefix, StringComparison.Ordinal) ? goName[prefix.Length..] : goName;
    }

    private static string FormatHex(byte[] bytes)
    {
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
