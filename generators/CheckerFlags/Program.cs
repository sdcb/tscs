// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: command-line driver for the TypeScriptCS checker flags generator.

using System.Text;

namespace TypeScriptCS.Generators.CheckerFlags;

internal static class Program
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private static int Main(string[] args)
    {
        try
        {
            GeneratorOptions options = ParseArguments(args);
            if (options.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            IReadOnlyList<FlagEnumModel> models = new GoFlagReader(options.SourceDirectory).Read();
            var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (FlagEnumModel model in models)
            {
                outputs.Add(
                    Path.Combine(options.OutputDirectory, model.CSharpName + ".cs"),
                    NormalizeNewLines(CSharpFlagEmitter.Emit(model)));
            }

            if (options.InventoryPath is not null)
            {
                outputs.Add(options.InventoryPath, NormalizeNewLines(InventoryEmitter.Emit(models)));
            }

            return options.Check
                ? CheckOutputs(options.OutputDirectory, outputs)
                : WriteOutputs(outputs, models, models.Sum(static model => model.Members.Count));
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException
            or FormatException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 1;
        }
    }

    private static GeneratorOptions ParseArguments(string[] args)
    {
        string? sourceDirectory = null;
        string? outputDirectory = null;
        string? inventoryPath = null;
        bool check = false;
        bool showHelp = false;

        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--source":
                    sourceDirectory = ReadOptionValue(args, ref index, "--source");
                    break;
                case "--output":
                    outputDirectory = ReadOptionValue(args, ref index, "--output");
                    break;
                case "--inventory":
                    inventoryPath = ReadOptionValue(args, ref index, "--inventory");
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
            return new GeneratorOptions(string.Empty, string.Empty, null, false, true);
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
            inventoryPath is null ? null : Path.GetFullPath(inventoryPath),
            check,
            false);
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

    private static int WriteOutputs(
        IReadOnlyDictionary<string, string> outputs,
        IReadOnlyList<FlagEnumModel> models,
        int memberCount)
    {
        foreach ((string path, string content) in outputs)
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content, Utf8WithoutBom);
        }

        Console.WriteLine($"generated {models.Count} checker enums and {memberCount} constants in {outputs.Count} files");
        return 0;
    }

    private static int CheckOutputs(string outputDirectory, IReadOnlyDictionary<string, string> outputs)
    {
        var stale = new List<string>();
        foreach ((string path, string expected) in outputs)
        {
            if (!File.Exists(path))
            {
                stale.Add($"missing {Path.GetFileName(path)}");
                continue;
            }

            string actual = NormalizeNewLines(File.ReadAllText(path, Encoding.UTF8));
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                stale.Add($"stale {Path.GetFileName(path)}");
            }
        }

        if (Directory.Exists(outputDirectory))
        {
            foreach (string existingPath in Directory.EnumerateFiles(outputDirectory, "*.cs", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(existingPath);
                if (string.Equals(fileName, "AssemblyInfo.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!outputs.ContainsKey(Path.GetFullPath(existingPath)))
                {
                    stale.Add($"unexpected {fileName}");
                }
            }
        }

        if (stale.Count > 0)
        {
            foreach (string message in stale)
            {
                Console.Error.WriteLine($"error: {message}");
            }

            return 1;
        }

        Console.WriteLine($"check passed for {outputs.Count} generated files");
        return 0;
    }

    private static string NormalizeNewLines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  CheckerFlags --source <upstream internal/checker> --output <TypeScriptCS.Core/Checker/Flags> [--inventory <FlagInventory.g.cs>] [--check]");
        Console.WriteLine();
        Console.WriteLine("  --source     Directory containing the pinned upstream checker Go files.");
        Console.WriteLine("  --output     Directory that receives one C# enum source file per Go enum.");
        Console.WriteLine("  --inventory  Optional path for the verifier's reflection-free enum inventory.");
        Console.WriteLine("  --check      Verify existing outputs instead of writing them.");
    }

    private sealed record GeneratorOptions(
        string SourceDirectory,
        string OutputDirectory,
        string? InventoryPath,
        bool Check,
        bool ShowHelp);
}
