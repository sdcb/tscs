// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: verifier entry point for exact Scanner.Mark/Rewind state
// preservation, upstream Go differential checks, and same-process benchmarks.

using System.Globalization;

namespace RewindPerfVerifier;

internal static class Program
{
    private const string Usage =
        "Usage: RewindPerfVerifier [--upstream <tsc/internal>] [--oracle <rewind_oracle_test.go>] "
        + "[--skip-oracle] [--skip-state-checks] [--benchmark] [--vue-root <dir>] [--hono-root <dir>] "
        + "[--manifest-dir <dir>] [--warmup <n>] [--batches <n>] [--iterations <n>] "
        + "[--direct-iterations <n>]";

    private static int Main(string[] args)
    {
        try
        {
            Options options = Options.Parse(args);
            if (options.Help)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            int stateChecks = options.SkipStateChecks ? 0 : StateVerifier.Verify();
            int oracleRecords = 0;
            if (!options.SkipOracle)
            {
                string upstream = options.Upstream
                    ?? throw new ArgumentException("Missing required option '--upstream'.");
                string oracle = options.Oracle ?? DefaultOraclePath();
                oracleRecords = GoOracle.Verify(upstream, oracle);
            }

            if (options.Benchmark)
            {
                if (options.VueRoot is not null || options.HonoRoot is not null)
                {
                    if (options.VueRoot is null || options.HonoRoot is null)
                    {
                        throw new ArgumentException("Both '--vue-root' and '--hono-root' are required for corpus benchmarking.");
                    }

                    CorpusBenchmark.RunCorpus(
                        options.VueRoot,
                        options.HonoRoot,
                        options.ManifestDirectory,
                        options.Warmup,
                        options.Batches,
                        options.Iterations);
                }

                CorpusBenchmark.RunDirect(
                    options.Warmup,
                    options.Batches,
                    options.DirectIterations);
            }

            string oracleSummary = options.SkipOracle
                ? "oracle skipped"
                : FormattableString.Invariant($"{oracleRecords} Go oracle state records matched");
            string stateSummary = options.SkipStateChecks
                ? "state checks skipped"
                : FormattableString.Invariant($"{stateChecks} state checks");
            Console.WriteLine(FormattableString.Invariant(
                $"PASS rewindperf: {stateSummary}, {oracleSummary}"));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("RewindPerfVerifier: " + exception.Message);
            return 2;
        }
    }

    private static string DefaultOraclePath()
    {
        return Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "rewindperf",
            "oracle",
            "rewind_oracle_test.go");
    }
}

internal sealed class Options
{
    public bool Help { get; private set; }
    public bool SkipOracle { get; private set; }
    public bool SkipStateChecks { get; private set; }
    public bool Benchmark { get; private set; }
    public string? Upstream { get; private set; }
    public string? Oracle { get; private set; }
    public string? VueRoot { get; private set; }
    public string? HonoRoot { get; private set; }
    public string? ManifestDirectory { get; private set; }
    public int Warmup { get; private set; } = 3;
    public int Batches { get; private set; } = 9;
    public int Iterations { get; private set; } = 1;
    public int DirectIterations { get; private set; } = 5_000_000;

    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            switch (argument)
            {
                case "--help" or "-h":
                    options.Help = true;
                    break;
                case "--skip-oracle":
                    options.SkipOracle = true;
                    break;
                case "--skip-state-checks":
                    options.SkipStateChecks = true;
                    break;
                case "--benchmark":
                    options.Benchmark = true;
                    break;
                case "--upstream":
                    options.Upstream = ReadValue(args, ref index);
                    break;
                case "--oracle":
                    options.Oracle = ReadValue(args, ref index);
                    break;
                case "--vue-root":
                    options.VueRoot = ReadValue(args, ref index);
                    break;
                case "--hono-root":
                    options.HonoRoot = ReadValue(args, ref index);
                    break;
                case "--manifest-dir":
                    options.ManifestDirectory = ReadValue(args, ref index);
                    break;
                case "--warmup":
                    options.Warmup = ReadNonNegativeInt(args, ref index, argument);
                    break;
                case "--batches":
                    options.Batches = ReadPositiveInt(args, ref index, argument);
                    break;
                case "--iterations":
                    options.Iterations = ReadPositiveInt(args, ref index, argument);
                    break;
                case "--direct-iterations":
                    options.DirectIterations = ReadPositiveInt(args, ref index, argument);
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{argument}'.");
            }
        }

        return options;
    }

    private static string ReadValue(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value for '{args[index]}'.");
        }

        return args[++index];
    }

    private static int ReadNonNegativeInt(string[] args, ref int index, string name)
    {
        return ReadInt(args, ref index, name, minimum: 0);
    }

    private static int ReadPositiveInt(string[] args, ref int index, string name)
    {
        return ReadInt(args, ref index, name, minimum: 1);
    }

    private static int ReadInt(string[] args, ref int index, string name, int minimum)
    {
        string text = ReadValue(args, ref index);
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < minimum)
        {
            throw new ArgumentException($"Option '{name}' must be an integer at least {minimum}.");
        }

        return value;
    }
}
