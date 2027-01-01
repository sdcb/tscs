// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/generate.go.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.Diagnostics;

internal static class Program
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        string? generatedJsonPath = null;
        var checkOnly = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--input" when index + 1 < args.Length:
                    inputPath = RequireSingleValue(inputPath, ref index, args, "--input");
                    break;
                case "--output" when index + 1 < args.Length:
                    outputPath = RequireSingleValue(outputPath, ref index, args, "--output");
                    break;
                case "--generated-json" when index + 1 < args.Length:
                    generatedJsonPath = RequireSingleValue(generatedJsonPath, ref index, args, "--generated-json");
                    break;
                case "--check":
                    checkOnly = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            throw new ArgumentException("Missing required --input path to diagnostics_generated.go.");
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Missing required --output path for DiagnosticMessages.Generated.cs.");
        }

        var goSource = File.ReadAllText(inputPath, Encoding.UTF8);
        var document = GoDiagnosticsParser.Parse(goSource);
        DiagnosticInventoryValidator.Validate(document);

        if (generatedJsonPath is not null)
        {
            GeneratedJsonVerifier.Verify(document, generatedJsonPath);
        }

        var generatedSource = CSharpDiagnosticEmitter.Emit(document);
        if (checkOnly)
        {
            var existingSource = File.ReadAllText(outputPath, Encoding.UTF8);
            if (!string.Equals(existingSource, generatedSource, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Generated diagnostics source is out of date: {outputPath}.");
            }

            Console.WriteLine(FormattableString.Invariant($"Verified {document.Messages.Count} diagnostic messages in {outputPath}."));
            return 0;
        }

        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (outputDirectory is not null)
        {
            Directory.CreateDirectory(outputDirectory);
        }

        File.WriteAllText(outputPath, generatedSource, Utf8NoBom);
        Console.WriteLine(FormattableString.Invariant($"Generated {document.Messages.Count} diagnostic messages in {outputPath}."));
        return 0;
    }

    private static string RequireSingleValue(string? existing, ref int index, string[] args, string option)
    {
        if (existing is not null)
        {
            throw new ArgumentException($"Option {option} was specified more than once.");
        }

        index++;
        if (string.IsNullOrWhiteSpace(args[index]))
        {
            throw new ArgumentException($"Option {option} requires a non-empty value.");
        }

        return args[index];
    }
}
