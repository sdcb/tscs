// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/unicodeproperties.go.
// Apache-2.0 modifications: command-line driver and drift check for the TypeScriptCS Unicode property table generator.

using System.Text;

namespace TypeScriptCS.Generators.RegExp;

internal static class Program
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static int Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            var source = File.ReadAllText(options.InputPath, Encoding.UTF8);
            var document = UnicodePropertiesReader.Read(source);
            var generatedSource = UnicodePropertiesEmitter.Emit(document);

            if (options.Check)
            {
                var existingSource = NormalizeNewlines(File.ReadAllText(options.OutputPath, Encoding.UTF8));
                if (!string.Equals(existingSource, generatedSource, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Generated Unicode properties source is out of date: {options.OutputPath}.");
                }

                Console.Out.WriteLine(FormattableString.Invariant(
                    $"Verified {document.NonBinaryProperties.Count} aliases, {document.BinaryProperties.Count} binary properties, {document.BinaryPropertiesOfStrings.Count} string properties, {document.ScriptValues.Count} script values, and {document.GeneralCategoryValues.Count} general categories."));
                return 0;
            }

            var outputDirectory = Path.GetDirectoryName(options.OutputPath);
            if (outputDirectory is not null)
            {
                Directory.CreateDirectory(outputDirectory);
            }

            File.WriteAllText(options.OutputPath, generatedSource, Utf8NoBom);
            Console.Out.WriteLine($"Generated {options.OutputPath}.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or FormatException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 1;
        }
    }

    private static GeneratorOptions ParseArguments(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        var check = false;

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
                case "--check":
                    check = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown or incomplete argument '{args[index]}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            throw new ArgumentException("Missing required --input path to unicodeproperties.go.");
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Missing required --output path for UnicodeProperties.cs.");
        }

        return new GeneratorOptions(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), check);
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

    private static string NormalizeNewlines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private sealed record GeneratorOptions(string InputPath, string OutputPath, bool Check);
}
