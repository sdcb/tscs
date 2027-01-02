// Apache-2.0 modifications: original command dispatcher for the real C#
// project-graph loading and full-graph binding benchmark over the locked
// microsoft/TypeScript v7.1.2 Go migration inputs.

namespace ProjectBenchmark;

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
                    ProjectMeasurement.RunVerify(options);
                    return 0;
                case "measure":
                    ProjectMeasurement.RunMeasure(options);
                    return 0;
                case "profile":
                    ProjectMeasurement.RunProfile(options);
                    return 0;
                default:
                    PrintUsage();
                    return 2;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("project-benchmark-csharp: " + exception.Message);
            return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("usage: ProjectBenchmark <verify|measure|profile> [options]");
        Console.Error.WriteLine("  verify  --corpus <vue|hono> --root <project-root> --output <json>");
        Console.Error.WriteLine("  measure --corpus <vue|hono> --root <project-root> --expected <workload.json> --warmup <n> --output <json>");
        Console.Error.WriteLine("  profile --corpus <vue|hono> --root <project-root> --expected <workload.json> --warmup <n> --iterations <n> --output <json>");
    }
}
