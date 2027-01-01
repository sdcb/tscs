// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/ast/kind_generated.go, internal/ast/flow.go, and internal/ast/kind_stringer_generated.go.
// Apache-2.0 modifications: command-line driver and drift check for the TypeScriptCS Kind generator.

using System.Text;

namespace TypeScriptCS.Generators.Kinds;

internal static class Program
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static int Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            if (options.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            var sources = UpstreamKindReader.Read(options.SourceDirectory);
            var outputs = new (string FileName, string Content)[]
            {
                ("Kind.cs", KindSourceEmitter.EmitKind(sources)),
                ("KindExtensions.cs", KindSourceEmitter.EmitExtensions(sources)),
                ("KindAliases.cs", KindSourceEmitter.EmitTypeAliases(sources)),
            };

            return options.Check
                ? CheckOutputs(options.OutputDirectory, outputs)
                : WriteOutputs(options.OutputDirectory, outputs);
        }
        catch (Exception exception) when (
            exception is ArgumentException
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
        string? sourceDirectory = null;
        string? outputDirectory = null;
        var check = false;
        var showHelp = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--source":
                    sourceDirectory = ReadOptionValue(args, ref index, "--source");
                    break;
                case "--output":
                    outputDirectory = ReadOptionValue(args, ref index, "--output");
                    break;
                case "--check":
                    check = true;
                    break;
                case "--help":
                case "-h":
                    showHelp = true;
                    break;
                default:
                    throw new ArgumentException($"unknown argument '{args[index]}'.");
            }
        }

        if (showHelp)
        {
            return new GeneratorOptions(string.Empty, string.Empty, check, showHelp);
        }

        if (string.IsNullOrWhiteSpace(sourceDirectory))
        {
            throw new ArgumentException("--source is required.");
        }

        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("--output is required.");
        }

        return new GeneratorOptions(
            Path.GetFullPath(sourceDirectory),
            Path.GetFullPath(outputDirectory),
            check,
            showHelp);
    }

    private static string ReadOptionValue(string[] args, ref int index, string option)
    {
        index++;
        if (index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
        {
            throw new ArgumentException($"{option} requires a path.");
        }

        return args[index];
    }

    private static int WriteOutputs(string outputDirectory, IReadOnlyList<(string FileName, string Content)> outputs)
    {
        Directory.CreateDirectory(outputDirectory);
        foreach (var output in outputs)
        {
            var path = Path.Combine(outputDirectory, output.FileName);
            File.WriteAllText(path, output.Content, Utf8WithoutBom);
            Console.Out.WriteLine($"generated {path}");
        }

        return 0;
    }

    private static int CheckOutputs(string outputDirectory, IReadOnlyList<(string FileName, string Content)> outputs)
    {
        var stale = new List<string>();
        foreach (var output in outputs)
        {
            var path = Path.Combine(outputDirectory, output.FileName);
            if (!File.Exists(path))
            {
                stale.Add($"{output.FileName} is missing");
                continue;
            }

            var existing = NormalizeNewlines(File.ReadAllText(path));
            if (!string.Equals(existing, output.Content, StringComparison.Ordinal))
            {
                stale.Add($"{output.FileName} differs from generated output");
            }
        }

        if (stale.Count > 0)
        {
            foreach (var message in stale)
            {
                Console.Error.WriteLine($"error: {message}");
            }

            return 1;
        }

        Console.Out.WriteLine("Kind generated sources are up to date.");
        return 0;
    }

    private static string NormalizeNewlines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static void PrintUsage()
    {
        Console.Out.WriteLine("Usage:");
        Console.Out.WriteLine("  Kinds --source <upstream internal/ast directory> --output <TypeScriptCS.Core/Ast directory> [--check]");
        Console.Out.WriteLine();
        Console.Out.WriteLine("  --source   Directory containing kind_generated.go, flow.go, and kind_stringer_generated.go.");
        Console.Out.WriteLine("  --output   Directory that receives Kind.cs, KindExtensions.cs, and KindAliases.cs.");
        Console.Out.WriteLine("  --check    Verify existing outputs instead of writing them.");
    }

    private sealed record GeneratorOptions(
        string SourceDirectory,
        string OutputDirectory,
        bool Check,
        bool ShowHelp);
}
