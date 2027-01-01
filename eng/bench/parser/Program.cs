// Apache-2.0 modifications: command dispatcher for the C# parser benchmark,
// tree comparator, and coverage manifest writer. It uses only compile-time API
// references and no reflection or runtime code generation.

namespace ParserBenchmark;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 2;
            }

            Options options = Options.Parse(args.AsSpan(1));
            switch (args[0])
            {
                case "verify":
                    Verification.Run(options);
                    return 0;
                case "compare":
                    Comparator.Run(options);
                    return 0;
                case "measure":
                    Measurement.Run(options);
                    return 0;
                default:
                    PrintUsage();
                    return 2;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("parser-benchmark-csharp: " + exception.Message);
            return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("usage: ParserBenchmark <verify|compare|measure> [options]");
        Console.Error.WriteLine("  verify  --manifest-dir <dir> --vue-root <dir> --hono-root <dir> --output <jsonl>");
        Console.Error.WriteLine("  compare --go <jsonl> --csharp <jsonl> --eligible <jsonl> --coverage <json> --max-samples <n> --max-field-diffs <n>");
        Console.Error.WriteLine("  measure --vue-root <dir> --hono-root <dir> --eligible <jsonl> --coverage <json> --warmup <n> --batches <n> --iterations <n> --output <json>");
    }
}

internal sealed class Options
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public static Options Parse(ReadOnlySpan<string> args)
    {
        var result = new Options();
        for (int index = 0; index < args.Length; index += 2)
        {
            string name = args[index];
            if (!name.StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length)
            {
                throw new ArgumentException($"Malformed option '{name}'.");
            }

            if (!result._values.TryAdd(name, args[index + 1]))
            {
                throw new ArgumentException($"Duplicate option '{name}'.");
            }
        }

        return result;
    }

    public string Required(string name)
    {
        if (!_values.TryGetValue(name, out string? value) || value.Length == 0)
        {
            throw new ArgumentException($"Missing required option '{name}'.");
        }

        return value;
    }

    public int RequiredInt(string name)
    {
        string value = Required(name);
        if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int result))
        {
            throw new ArgumentException($"Option '{name}' must be an integer.");
        }

        return result;
    }
}
