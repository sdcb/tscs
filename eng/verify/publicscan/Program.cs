// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: cross-assembly verifier for the public scanning API.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Scanning;

namespace PublicScanVerifier;

internal sealed record ExpectedDiagnostic(int Code, int Pos, int Length);

internal sealed record ExpectedToken(int Index, int Pos, int End, int Kind, string Text, ExpectedDiagnostic[] Diagnostics);

internal sealed record ExpectedDocument(
    string InputName,
    byte[] InputSha256,
    LanguageVariant Variant,
    ScriptTarget Target,
    bool SkipTrivia,
    ExpectedToken[] Tokens);

internal static class Program
{
    private const string Usage = "Usage: PublicScanVerifier [--upstream <scanner-dir>] [--repo <repository-root>]";

    private static readonly string[] ExpectedSnapshotNames =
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
            (bool showHelp, string? upstreamDirectory, string? repositoryArgument) = ParseArguments(args);
            if (showHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            string repositoryRoot = repositoryArgument is null
                ? FindRepositoryRoot()
                : ValidateRepositoryRoot(repositoryArgument);
            if (upstreamDirectory is not null)
            {
                VerifyUpstreamInputs(upstreamDirectory);
            }

            (int snapshotCount, int tokenCount) = VerifyCommittedSnapshots(repositoryRoot);
            VerifyLifecycleAndDiagnostics();
            Console.WriteLine(FormattableString.Invariant(
                $"PASS public scanning API ({snapshotCount} snapshots, {tokenCount} tokens, lifecycle, diagnostics)"));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static (bool ShowHelp, string? UpstreamDirectory, string? RepositoryRoot) ParseArguments(string[] args)
    {
        string? upstream = null;
        string? repository = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--help":
                case "-h":
                    return (true, null, null);
                case "--upstream":
                    upstream = ResolveOptionPath(args, ref index, "--upstream");
                    break;
                case "--repo":
                    repository = ResolveOptionPath(args, ref index, "--repo");
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{args[index]}'. {Usage}");
            }
        }

        return (false, upstream, repository);
    }

    private static string ResolveOptionPath(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for {option}.");
        }

        index++;
        return Path.GetFullPath(args[index]);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? current = new(Path.GetFullPath(start));
            while (current is not null)
            {
                string candidate = Path.Combine(
                    current.FullName,
                    "eng",
                    "oracle",
                    "artifacts",
                    "reference",
                    "go",
                    "scanner",
                    "all-keywords.json");
                if (File.Exists(candidate))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            "Repository root not found. Run from the repository or pass --repo <repository-root>.");
    }

    private static string ValidateRepositoryRoot(string repositoryRoot)
    {
        if (!Directory.Exists(repositoryRoot))
        {
            throw new DirectoryNotFoundException($"Repository root not found: {repositoryRoot}");
        }

        return repositoryRoot;
    }

    private static void VerifyUpstreamInputs(string scannerDirectory)
    {
        if (!Directory.Exists(scannerDirectory))
        {
            throw new DirectoryNotFoundException($"Upstream scanner directory not found: {scannerDirectory}");
        }

        string internalDirectory = Path.GetFullPath(Path.Combine(scannerDirectory, ".."));
        string[] requiredFiles =
        [
            Path.Combine(scannerDirectory, "scanner.go"),
            Path.Combine(internalDirectory, "ast", "kind_generated.go"),
            Path.Combine(internalDirectory, "ast", "tokenflags.go"),
            Path.Combine(internalDirectory, "core", "languagevariant.go"),
            Path.Combine(internalDirectory, "diagnostics", "diagnostics.go"),
        ];
        foreach (string requiredFile in requiredFiles)
        {
            Check(File.Exists(requiredFile), $"Required upstream source is missing: {requiredFile}");
        }
    }

    private static (int SnapshotCount, int TokenCount) VerifyCommittedSnapshots(string repositoryRoot)
    {
        string artifacts = Path.Combine(repositoryRoot, "eng", "oracle", "artifacts");
        string inputDirectory = Path.Combine(artifacts, "inputs", "scanner");
        string referenceDirectory = Path.Combine(artifacts, "reference", "go", "scanner");
        if (!Directory.Exists(inputDirectory))
        {
            throw new DirectoryNotFoundException($"Scanner input directory not found: {inputDirectory}");
        }

        if (!Directory.Exists(referenceDirectory))
        {
            throw new DirectoryNotFoundException($"Scanner reference directory not found: {referenceDirectory}");
        }

        string[] referencePaths = Directory.GetFiles(referenceDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();
        var availableNames = referencePaths
            .Select(static path => Path.GetFileNameWithoutExtension(path))
            .ToHashSet(StringComparer.Ordinal);
        string[] missingNames = ExpectedSnapshotNames.Where(name => !availableNames.Contains(name)).ToArray();
        Check(missingNames.Length == 0, $"Missing committed scanner snapshots: {string.Join(", ", missingNames)}");

        int totalTokens = 0;
        foreach (string referencePath in referencePaths)
        {
            string caseName = Path.GetFileNameWithoutExtension(referencePath);
            ExpectedDocument document = ParseReferenceDocument(referencePath);
            string inputPath = Path.Combine(inputDirectory, document.InputName);
            if (!File.Exists(inputPath))
            {
                throw new FileNotFoundException($"Scanner input not found: {inputPath}", inputPath);
            }

            byte[] inputBytes = File.ReadAllBytes(inputPath);
            byte[] inputHash = SHA256.HashData(inputBytes);
            Check(
                inputHash.AsSpan().SequenceEqual(document.InputSha256),
                $"{caseName}: input SHA-256 does not match the reference document");
            int tokenCount = VerifyDocument(caseName, document, inputBytes);
            totalTokens += tokenCount;
            Console.WriteLine(FormattableString.Invariant($"PASS {caseName} ({tokenCount} tokens)"));
        }

        return (referencePaths.Length, totalTokens);
    }

    private static ExpectedDocument ParseReferenceDocument(string referencePath)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(File.ReadAllBytes(referencePath));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{referencePath}: invalid JSON.", exception);
        }

        using (json)
        {
            JsonElement root = json.RootElement;
            Check(root.ValueKind == JsonValueKind.Object, $"{referencePath}: root must be an object");
            Check(RequireInt32(root, "schemaVersion", "$") == 1, $"{referencePath}: unsupported schema version");
            Check(
                RequireString(root, "offsetUnit", "$") == "utf8-byte",
                $"{referencePath}: offsetUnit must be utf8-byte");

            string inputName = RequireString(root, "inputName", "$");
            Check(
                inputName.Length > 0 &&
                inputName is not "." and not ".." &&
                inputName.IndexOfAny(['/', '\\', '\0']) < 0 &&
                inputName == Path.GetFileName(inputName),
                $"{referencePath}: inputName must be a plain file name");
            byte[] inputHash = ParseHex(RequireString(root, "inputSha256", "$"), "$.inputSha256");
            Check(inputHash.Length == SHA256.HashSizeInBytes, $"{referencePath}: inputSha256 must be 32 bytes");

            JsonElement options = RequireProperty(root, "options", "$");
            Check(options.ValueKind == JsonValueKind.Object, $"{referencePath}: options must be an object");
            LanguageVariant variant = ParseVariant(RequireString(options, "variant", "$.options"));
            ScriptTarget target = ParseTarget(RequireString(options, "target", "$.options"));
            bool skipTrivia = RequireBool(options, "skipTrivia", "$.options");

            JsonElement tokensElement = RequireProperty(root, "tokens", "$");
            Check(tokensElement.ValueKind == JsonValueKind.Array, $"{referencePath}: tokens must be an array");
            int count = tokensElement.GetArrayLength();
            Check(count > 0, $"{referencePath}: tokens must not be empty");
            var tokens = new ExpectedToken[count];
            for (int index = 0; index < count; index++)
            {
                string path = FormattableString.Invariant($"$.tokens[{index}]");
                JsonElement tokenElement = tokensElement[index];
                Check(tokenElement.ValueKind == JsonValueKind.Object, $"{referencePath}: {path} must be an object");
                int declaredIndex = RequireInt32(tokenElement, "index", path);
                Check(declaredIndex == index, $"{referencePath}: {path}.index must be {index}");
                int kind = RequireInt32(tokenElement, "kind", path);
                Check(kind is >= short.MinValue and <= short.MaxValue, $"{referencePath}: {path}.kind is outside Int16");
                ExpectedDiagnostic[] diagnostics = ParseDiagnostics(
                    RequireProperty(tokenElement, "diagnostics", path),
                    $"{path}.diagnostics");
                tokens[index] = new ExpectedToken(
                    index,
                    RequireInt32(tokenElement, "pos", path),
                    RequireInt32(tokenElement, "end", path),
                    kind,
                    RequireString(tokenElement, "text", path),
                    diagnostics);
            }

            for (int index = 0; index < count; index++)
            {
                bool isEndOfFile = tokens[index].Kind == (int)Kind.EndOfFile;
                Check(
                    isEndOfFile == (index == count - 1),
                    $"{referencePath}: EndOfFile must be the single final reference token");
            }

            return new ExpectedDocument(inputName, inputHash, variant, target, skipTrivia, tokens);
        }
    }

    private static ExpectedDiagnostic[] ParseDiagnostics(JsonElement element, string path)
    {
        Check(element.ValueKind == JsonValueKind.Array, $"{path} must be an array");
        int count = element.GetArrayLength();
        if (count == 0)
        {
            return [];
        }

        var diagnostics = new ExpectedDiagnostic[count];
        for (int index = 0; index < count; index++)
        {
            string itemPath = FormattableString.Invariant($"{path}[{index}]");
            JsonElement item = element[index];
            Check(item.ValueKind == JsonValueKind.Object, $"{itemPath} must be an object");
            diagnostics[index] = new ExpectedDiagnostic(
                RequireInt32(item, "code", itemPath),
                RequireInt32(item, "pos", itemPath),
                RequireInt32(item, "length", itemPath));
        }

        return diagnostics;
    }

    private static int VerifyDocument(string caseName, ExpectedDocument document, byte[] inputBytes)
    {
        var options = new ScanOptions(document.Variant, document.Target, includeTrivia: !document.SkipTrivia);
        using var scanner = new SourceScanner(inputBytes.AsSpan(), options);
        int actualIndex = 0;
        int maxTokens = Math.Max(inputBytes.Length + 2, 16);
        while (true)
        {
            Check(actualIndex < maxTokens, $"{caseName}: scanner did not reach EndOfFile within {maxTokens} tokens");
            ScanToken token = scanner.NextToken();
            Check(actualIndex < document.Tokens.Length, $"{caseName}: scanner produced extra token {actualIndex}");
            CompareToken(caseName, actualIndex, document.Tokens[actualIndex], token);
            actualIndex++;

            if (token.Kind == Kind.EndOfFile)
            {
                ScanToken repeated = scanner.NextToken();
                Check(repeated.Kind == Kind.EndOfFile, $"{caseName}: repeated terminal kind changed to {repeated.Kind}");
                Check(repeated.Range == token.Range, $"{caseName}: repeated terminal range changed");
                Check(string.Equals(repeated.Text, token.Text, StringComparison.Ordinal), $"{caseName}: repeated terminal text changed");
                Check(repeated.Diagnostics.IsEmpty, $"{caseName}: repeated terminal token emitted diagnostics");
                break;
            }
        }

        Check(
            actualIndex == document.Tokens.Length,
            FormattableString.Invariant(
                $"{caseName}: expected {document.Tokens.Length} tokens, actual {actualIndex}"));
        return actualIndex;
    }

    private static void CompareToken(string caseName, int index, ExpectedToken expected, ScanToken actual)
    {
        string path = FormattableString.Invariant($"{caseName}/tokens/{index}");
        Check((int)actual.Kind == expected.Kind, $"{path}/kind: expected {expected.Kind}, actual {(int)actual.Kind}");
        Check(actual.Range.Pos == expected.Pos, $"{path}/pos: expected {expected.Pos}, actual {actual.Range.Pos}");
        Check(actual.Range.End == expected.End, $"{path}/end: expected {expected.End}, actual {actual.Range.End}");
        Check(
            string.Equals(actual.Text, expected.Text, StringComparison.Ordinal),
            $"{path}/text: expected {Quote(expected.Text)}, actual {Quote(actual.Text)}");

        ReadOnlySpan<ScanDiagnostic> diagnostics = actual.Diagnostics;
        Check(
            diagnostics.Length == expected.Diagnostics.Length,
            $"{path}/diagnostics: expected {expected.Diagnostics.Length}, actual {diagnostics.Length}");
        for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Length; diagnosticIndex++)
        {
            ExpectedDiagnostic expectedDiagnostic = expected.Diagnostics[diagnosticIndex];
            ScanDiagnostic actualDiagnostic = diagnostics[diagnosticIndex];
            string diagnosticPath = FormattableString.Invariant($"{path}/diagnostics/{diagnosticIndex}");
            Check(
                actualDiagnostic.Code == expectedDiagnostic.Code,
                $"{diagnosticPath}/code: expected {expectedDiagnostic.Code}, actual {actualDiagnostic.Code}");
            Check(
                actualDiagnostic.Range.Pos == expectedDiagnostic.Pos,
                $"{diagnosticPath}/pos: expected {expectedDiagnostic.Pos}, actual {actualDiagnostic.Range.Pos}");
            Check(
                actualDiagnostic.Range.End == unchecked(expectedDiagnostic.Pos + expectedDiagnostic.Length),
                $"{diagnosticPath}/end: expected {unchecked(expectedDiagnostic.Pos + expectedDiagnostic.Length)}, actual {actualDiagnostic.Range.End}");
            Check(
                actualDiagnostic.Range.Len() == expectedDiagnostic.Length,
                $"{diagnosticPath}/length: expected {expectedDiagnostic.Length}, actual {actualDiagnostic.Range.Len()}");
        }
    }

    private static void VerifyLifecycleAndDiagnostics()
    {
        VerifyUtf8CopyAndOffsets();
        VerifyDiagnosticsAndTokenLifetime();
        VerifyFormattedDiagnostic();
        VerifyOptionsAndReset();
        VerifyDisposeContract();
    }

    private static void VerifyUtf8CopyAndOffsets()
    {
        byte[] source = Encoding.UTF8.GetBytes("const 名字 = \"🦀\";");
        using (var scanner = new SourceScanner(source.AsSpan()))
        {
            Array.Fill(source, (byte)' ');
            ScanToken keyword = ExpectToken(scanner, Kind.ConstKeyword, 0, 5, "const");
            Check(keyword.Diagnostics.IsEmpty, "const keyword unexpectedly reported diagnostics");
            ExpectToken(scanner, Kind.Identifier, 6, 12, "名字");
            ExpectToken(scanner, Kind.EqualsToken, 13, 14, "=");
            ExpectToken(scanner, Kind.StringLiteral, 15, 21, "\"🦀\"");
            ExpectToken(scanner, Kind.SemicolonToken, 21, 22, ";");
            ScanToken eof = ExpectToken(scanner, Kind.EndOfFile, 22, 22, string.Empty);
            ScanToken repeated = scanner.NextToken();
            Check(repeated.Kind == eof.Kind && repeated.Range == eof.Range, "terminal token was not stable");
            Check(repeated.Text.Length == 0 && repeated.Diagnostics.IsEmpty, "repeated terminal token was not empty");
        }
    }

    private static void VerifyDiagnosticsAndTokenLifetime()
    {
        ScanToken unterminated;
        using (var scanner = new SourceScanner("\"abc"))
        {
            unterminated = ExpectToken(scanner, Kind.StringLiteral, 0, 4, "\"abc", diagnosticCount: 1);
            ScanDiagnostic diagnostic = unterminated.Diagnostics[0];
            Check(diagnostic.Code == 1002, $"unterminated string code was {diagnostic.Code}");
            Check(diagnostic.Category == Category.Error, "unterminated string category was not Error");
            Check(diagnostic.Range == new TextRange(4, 4), "unterminated string diagnostic range was not 4..4");
            Check(diagnostic.Message == "Unterminated string literal.", "unterminated string message differed");
            ExpectToken(scanner, Kind.EndOfFile, 4, 4, string.Empty);
        }

        Check(unterminated.Kind == Kind.StringLiteral, "token kind changed after dispose");
        Check(unterminated.Range == new TextRange(0, 4), "token range changed after dispose");
        Check(unterminated.Text == "\"abc", "token text changed after dispose");
        Check(
            unterminated.Diagnostics.Length == 1 &&
            unterminated.Diagnostics[0].Message == "Unterminated string literal.",
            "token diagnostics changed after dispose");
    }

    private static void VerifyFormattedDiagnostic()
    {
        byte[] source = Encoding.UTF8.GetBytes("\"\\8\"");
        using var scanner = new SourceScanner(source.AsSpan());
        ScanToken token = ExpectToken(scanner, Kind.StringLiteral, 0, 4, "\"\\8\"", diagnosticCount: 1);
        ScanDiagnostic diagnostic = token.Diagnostics[0];
        Check(diagnostic.Code == 1488, $"invalid escape code was {diagnostic.Code}");
        Check(diagnostic.Category == Category.Error, "invalid escape category was not Error");
        Check(diagnostic.Range == new TextRange(1, 3), "invalid escape diagnostic range was not 1..3");
        Check(
            diagnostic.Message == "Escape sequence '\\8' is not allowed.",
            $"formatted escape message was {Quote(diagnostic.Message)}");
    }

    private static void VerifyOptionsAndReset()
    {
        using (var scanner = new SourceScanner("  x"))
        {
            ExpectToken(scanner, Kind.Identifier, 2, 3, "x");
        }

        using (var scanner = new SourceScanner("  x", new ScanOptions(includeTrivia: true)))
        {
            ExpectToken(scanner, Kind.WhitespaceTrivia, 0, 2, "  ");
            ExpectToken(scanner, Kind.Identifier, 2, 3, "x");
        }

        using (var scanner = new SourceScanner("</div>", new ScanOptions(LanguageVariant.Standard, ScriptTarget.ESNext)))
        {
            ExpectToken(scanner, Kind.LessThanToken, 0, 1, "<");
            ExpectToken(scanner, Kind.SlashToken, 1, 2, "/");
            ExpectToken(scanner, Kind.Identifier, 2, 5, "div");
            ExpectToken(scanner, Kind.GreaterThanToken, 5, 6, ">");
        }

        using (var scanner = new SourceScanner("</div>", new ScanOptions(LanguageVariant.JSX, ScriptTarget.ESNext)))
        {
            ExpectToken(scanner, Kind.LessThanSlashToken, 0, 2, "</");
            ExpectToken(scanner, Kind.Identifier, 2, 5, "div");
            ExpectToken(scanner, Kind.GreaterThanToken, 5, 6, ">");
        }

        using var reusable = new SourceScanner("\"abc");
        ScanToken old = ExpectToken(reusable, Kind.StringLiteral, 0, 4, "\"abc", diagnosticCount: 1);
        ExpectToken(reusable, Kind.EndOfFile, 4, 4, string.Empty);
        reusable.Reset("let ok = 1;");
        ScanToken fresh = ExpectToken(reusable, Kind.LetKeyword, 0, 3, "let");
        Check(fresh.Diagnostics.IsEmpty, "reset retained a diagnostic from the prior input");
        ExpectToken(reusable, Kind.Identifier, 4, 6, "ok");
        reusable.Reset(Encoding.UTF8.GetBytes("π").AsSpan());
        ExpectToken(reusable, Kind.Identifier, 0, 2, "π");
        Check(old.Diagnostics.Length == 1 && old.Text == "\"abc", "reset invalidated an earlier token snapshot");
        ExpectThrows<ArgumentNullException>(() => reusable.Reset((string)null!));
        ExpectThrows<ArgumentNullException>(() => _ = new SourceScanner((string)null!));
    }

    private static void VerifyDisposeContract()
    {
        var scanner = new SourceScanner("x");
        scanner.Dispose();
        scanner.Dispose();
        ExpectThrows<ObjectDisposedException>(() => scanner.NextToken());
        ExpectThrows<ObjectDisposedException>(() => scanner.Reset("x"));
        byte[] empty = [];
        ExpectThrows<ObjectDisposedException>(() => scanner.Reset(empty.AsSpan()));
    }

    private static ScanToken ExpectToken(
        SourceScanner scanner,
        Kind kind,
        int pos,
        int end,
        string text,
        int diagnosticCount = 0)
    {
        ScanToken token = scanner.NextToken();
        Check(token.Kind == kind, $"expected kind {kind}, actual {token.Kind}");
        Check(token.Range == new TextRange(pos, end), $"expected range {pos}..{end}, actual {token.Range.Pos}..{token.Range.End}");
        Check(string.Equals(token.Text, text, StringComparison.Ordinal), $"expected text {Quote(text)}, actual {Quote(token.Text)}");
        Check(
            token.Diagnostics.Length == diagnosticCount,
            $"expected {diagnosticCount} diagnostics, actual {token.Diagnostics.Length}");
        return token;
    }

    private static void ExpectThrows<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"Expected {typeof(TException).Name}, got {exception.GetType().Name}: {exception.Message}",
                exception);
        }

        throw new InvalidDataException($"Expected {typeof(TException).Name}, but no exception was thrown.");
    }

    private static JsonElement RequireProperty(JsonElement parent, string propertyName, string path)
    {
        Check(parent.ValueKind == JsonValueKind.Object, $"{path}: expected an object");
        Check(parent.TryGetProperty(propertyName, out JsonElement value), $"{path}: missing property '{propertyName}'");
        return value;
    }

    private static string RequireString(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        Check(value.ValueKind == JsonValueKind.String, $"{path}.{propertyName}: expected a string");
        return value.GetString() ?? throw new InvalidDataException($"{path}.{propertyName}: expected a non-null string");
    }

    private static int RequireInt32(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result))
        {
            return result;
        }

        throw new InvalidDataException($"{path}.{propertyName}: expected a 32-bit signed integer");
    }

    private static bool RequireBool(JsonElement parent, string propertyName, string path)
    {
        JsonElement value = RequireProperty(parent, propertyName, path);
        Check(
            value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            $"{path}.{propertyName}: expected a boolean");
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
            throw new InvalidDataException($"{path}: expected an even-length hexadecimal string", exception);
        }
    }

    private static LanguageVariant ParseVariant(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "standard" => LanguageVariant.Standard,
            "jsx" => LanguageVariant.JSX,
            _ => throw new InvalidDataException($"Unknown language variant '{value}'."),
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
            _ => throw new InvalidDataException($"Unknown script target '{value}'."),
        };
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Public scanning verification failed: " + message);
        }
    }
}
