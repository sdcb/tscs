// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/semver.
// Apache-2.0 modifications for TypeScriptCS: runs ported upstream tests and Go differential checks.

using System.Text;

namespace TypeScriptCS.Verify.Semver;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        try
        {
            string? requestedUpstream = ParseUpstreamArgument(args);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamRoot = ResolveUpstreamRoot(repositoryRoot, requestedUpstream);
            string oracleDirectory = PrepareOracleModule(repositoryRoot, upstreamRoot);

            UpstreamTests.RunAll();

            using OracleClient oracle = OracleClient.Start(oracleDirectory, RequiredGoVersion);
            DifferentialVerifier verifier = new(oracle);
            verifier.Verify();
            oracle.Complete();

            Console.WriteLine(
                $"Verified all upstream semver tests and {verifier.RecordCount} Go differential records with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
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
        throw new ArgumentException("Usage: SemverVerifier [--upstream <tsc-root>]");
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
            for (DirectoryInfo? directory = new DirectoryInfo(start);
                 directory is not null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "semver")))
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

        string root = Path.GetFullPath(configured);
        string semverDirectory = Path.Combine(root, "internal", "semver");
        string[] requiredFiles =
        [
            Path.Combine(root, "go.mod"),
            Path.Combine(semverDirectory, "version.go"),
            Path.Combine(semverDirectory, "version_range.go"),
            Path.Combine(semverDirectory, "version_test.go"),
            Path.Combine(semverDirectory, "version_range_test.go"),
        ];
        if (requiredFiles.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream Go root must contain go.mod and internal/semver sources/tests: " + root);
        }
        return root;
    }

    private static string PrepareOracleModule(string repositoryRoot, string upstreamRoot)
    {
        string source = Path.Combine(repositoryRoot, "eng", "verify", "semver", "oracle", "main.go");
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Semver Go oracle source was not found.", source);
        }

        string runDirectory = Path.Combine(repositoryRoot, "eng", "verify", "semver", "obj", "oracle-run");
        Directory.CreateDirectory(runDirectory);
        File.Copy(source, Path.Combine(runDirectory, "main.go"), overwrite: true);

        string replacePath = upstreamRoot.Replace('\\', '/').Replace("\"", "\\\"");
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/semver/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{replacePath}\"\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));
        return runDirectory;
    }
}
