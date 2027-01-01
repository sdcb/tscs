// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson.
// Apache-2.0 modifications: runs ported upstream tests against the real
// TypeScriptCS.Core Release assembly and optionally the Go differential oracle.

namespace TypeScriptCS.Verify.PackageJson;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string? requestedUpstream = ParseUpstreamArgument(args);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamRoot = ResolveUpstreamRoot(repositoryRoot, requestedUpstream);
            TestContext tests = new();
            UpstreamTests.RunAll(tests, repositoryRoot);
            CacheTests.RunAll(tests);
            int differentialRecords = DifferentialVerifier.Verify(repositoryRoot, upstreamRoot);
            Console.WriteLine(
                $"Verified {tests.Assertions} package.json assertions and {differentialRecords} Go differential records against TypeScriptCS.Core.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: PackageJsonVerifier [--upstream <tsc-root>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts =
        [
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory,
        ];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "packagejson")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamRoot(string repositoryRoot, string? requested)
    {
        string? configured = requested;
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        }

        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc");
        }

        return Path.GetFullPath(configured);
    }
}
