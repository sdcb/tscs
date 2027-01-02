// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath and
// internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: runs the committed Go 1.27.4
// oracle against the real TypeScriptCS.Core Release assembly.

using System.Diagnostics;
using System.Text;

namespace TypeScriptCS.Verify.Paths;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string RequiredUnicodeVersion = "17.0.0";

    private static int Main(string[] args)
    {
        try
        {
            string? requestedUpstream = ParseUpstreamArgument(args);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamRoot = ResolveUpstreamRoot(repositoryRoot, requestedUpstream);
            string oracleDirectory = PrepareOracleModule(repositoryRoot, upstreamRoot);
            using Process process = StartOracle(oracleDirectory);
            try
            {
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                var verifier = new OracleVerifier(RequiredGoVersion, RequiredUnicodeVersion);
                verifier.Verify(process.StandardOutput.BaseStream);
                string standardError = errorTask.GetAwaiter().GetResult();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
                }
                verifier.ThrowIfFailed();
                verifier.WriteSummary();
                RootLengthChecks.Verify();
                return 0;
            }
            finally
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }
            }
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
        throw new ArgumentException("Usage: Path.Verify [--upstream <tsc-root>]");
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "paths")))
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
        if (!File.Exists(Path.Combine(root, "go.mod")) ||
            !Directory.Exists(Path.Combine(root, "internal", "tspath")) ||
            !Directory.Exists(Path.Combine(root, "internal", "stringutil")))
        {
            throw new DirectoryNotFoundException(
                "Upstream Go root must contain go.mod, internal/tspath, and internal/stringutil: " + root);
        }
        return root;
    }

    private static string PrepareOracleModule(string repositoryRoot, string upstreamRoot)
    {
        string sourceDirectory = Path.Combine(repositoryRoot, "eng", "verify", "paths", "oracle");
        string runDirectory = Path.Combine(repositoryRoot, "eng", "verify", "paths", "obj", "oracle-run");
        Directory.CreateDirectory(runDirectory);
        foreach (string fileName in new[] { "main.go", "static.go", "random.go" })
        {
            string source = Path.Combine(sourceDirectory, fileName);
            if (!File.Exists(source))
            {
                throw new FileNotFoundException("TsPath Go oracle source was not found.", source);
            }
            File.Copy(source, Path.Combine(runDirectory, fileName), overwrite: true);
        }

        string replacePath = upstreamRoot.Replace('\\', '/').Replace("\"", "\\\"");
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/paths/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => \"{replacePath}\"\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));
        return runDirectory;
    }

    private static Process StartOracle(string workingDirectory)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = "go",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOFLAGS"] = "";
        return Process.Start(startInfo) ??
            throw new InvalidOperationException("Failed to start the Go oracle process.");
    }
}
