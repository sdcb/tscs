// Apache-2.0 modifications: original strict command-line option parser for the
// reproducible project-graph loading and full-graph binding benchmark.

namespace ProjectBenchmark;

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
