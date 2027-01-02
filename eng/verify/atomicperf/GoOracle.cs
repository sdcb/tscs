// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/ast/ast.go.
// Apache-2.0 modifications: compares C# CompositeBase Facts behavior with a
// read-only Go overlay oracle for the embedded atomic.Uint32 state.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;

namespace AtomicPerfVerifier;

internal static class GoOracle
{
    public static int Verify(string upstreamDirectory, string oracleSourcePath)
    {
        string upstream = Path.GetFullPath(upstreamDirectory);
        string oracle = Path.GetFullPath(oracleSourcePath);
        Require(Directory.Exists(upstream), "Upstream internal directory not found.");
        Require(File.Exists(Path.Combine(upstream, "ast", "ast.go")), "Upstream ast/ast.go not found.");
        Require(File.Exists(oracle), "Atomic facts oracle source not found.");
        string tscRoot = Directory.GetParent(upstream)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve the upstream tsc root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod not found.");

        string goTrace = RunGoOverlay(tscRoot, upstream, oracle);
        string csharpTrace = BuildCSharpTrace();
        if (!string.Equals(goTrace, csharpTrace, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "C# CompositeBase Facts trace differs from upstream Go: " + DescribeDifference(goTrace, csharpTrace));
        }

        return CountLines(goTrace);
    }

    private static string RunGoOverlay(string tscRoot, string upstreamDirectory, string oracleSourcePath)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-atomicperf-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string virtualTestPath = Path.Combine(upstreamDirectory, "ast", "zz_atomicperf_oracle_test.go");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string oracleOutputPath = Path.Combine(temporaryDirectory, "oracle.txt");
            string overlay = JsonSerializer.Serialize(new Dictionary<string, Dictionary<string, string>>
            {
                ["Replace"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [Path.GetFullPath(virtualTestPath)] = Path.GetFullPath(oracleSourcePath),
                },
            });
            File.WriteAllText(overlayPath, overlay, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = ResolveGo1274Executable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-mod=readonly");
            startInfo.ArgumentList.Add("-vet=off");
            startInfo.ArgumentList.Add("-overlay=" + overlayPath);
            startInfo.ArgumentList.Add("-run=^TestAtomicPerfOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/ast");
            startInfo.Environment["TSCS_ATOMICPERF_ORACLE_OUT"] = oracleOutputPath;
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go atomic facts oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The upstream Go atomic facts oracle did not finish within 120 seconds.");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "Upstream Go atomic facts oracle failed with exit code " + process.ExitCode + ":"
                    + Environment.NewLine + stderr + stdout);
            }

            Require(File.Exists(oracleOutputPath), "Go atomic facts oracle did not write its trace.");
            return File.ReadAllText(oracleOutputPath, Encoding.UTF8);
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    private static string BuildCSharpTrace()
    {
        var trace = new StringBuilder();
        var factory = new NodeFactory();
        Node a = factory.NewIdentifier("a");
        Node b = factory.NewIdentifier("b");
        Node c = factory.NewIdentifier("c");
        var qualified = (QualifiedName)factory.NewQualifiedName(a, b);
        Append(trace, "atomic.initial", qualified.Facts.Load());
        qualified.Facts.Store(0xfffffff0u);
        Append(trace, "atomic.store", qualified.Facts.Load());
        Append(trace, "atomic.add", qualified.Facts.Add(0x20u));
        Append(trace, "atomic.add.load", qualified.Facts.Load());
        Append(trace, "atomic.swap", qualified.Facts.Swap(0x12345678u));
        Append(trace, "atomic.swap.load", qualified.Facts.Load());
        Append(trace, "atomic.cas.fail", qualified.Facts.CompareAndSwap(0u, 1u));
        Append(trace, "atomic.cas.fail.load", qualified.Facts.Load());
        Append(trace, "atomic.cas.ok", qualified.Facts.CompareAndSwap(0x12345678u, 0x89abcdefu));
        Append(trace, "atomic.cas.ok.load", qualified.Facts.Load());

        qualified.Facts.Store(0x11223344u);
        var unchanged = (QualifiedName)factory.UpdateQualifiedName(qualified, a, b);
        Append(trace, "update.same", ReferenceEquals(unchanged, qualified));
        Append(trace, "update.same.facts", unchanged.Facts.Load());
        var changed = (QualifiedName)factory.UpdateQualifiedName(qualified, c, b);
        Append(trace, "update.changed", !ReferenceEquals(changed, qualified));
        Append(trace, "update.changed.facts", changed.Facts.Load());
        changed.Facts.Store(0x55667788u);
        Append(trace, "update.original.facts", qualified.Facts.Load());

        var clone = (QualifiedName)qualified.Clone(factory)!;
        Append(trace, "clone.distinct", !ReferenceEquals(clone, qualified));
        Append(trace, "clone.facts", clone.Facts.Load());
        clone.Facts.Store(0xaabbccddu);
        Append(trace, "clone.original.facts", qualified.Facts.Load());
        Append(trace, "clone.own.facts", clone.Facts.Load());

        var independent = (QualifiedName)factory.NewQualifiedName(a, b);
        Append(trace, "independent.initial", independent.Facts.Load());
        independent.Facts.Store(7u);
        Append(trace, "independent.own", independent.Facts.Load());
        Append(trace, "independent.other", qualified.Facts.Load());

        SourceFile source = factory.NewSourceFile(
            default,
            string.Empty,
            factory.NewNodeList(null),
            factory.NewToken(Kind.EndOfFile)).AsSourceFile();
        Append(trace, "source.initial", source.Facts.Load());
        source.Facts.Store(0xcafebabeu);
        SourceFile sourceClone = ((Node)source).Clone(factory)!.AsSourceFile();
        Append(trace, "source.clone.distinct", !ReferenceEquals(sourceClone, source));
        Append(trace, "source.clone.facts", sourceClone.Facts.Load());
        sourceClone.Facts.Store(0x01020304u);
        Append(trace, "source.original.facts", source.Facts.Load());
        return trace.ToString();
    }

    private static void Append(StringBuilder trace, string name, uint value)
    {
        trace.Append(name).Append('=').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    private static void Append(StringBuilder trace, string name, bool value)
    {
        trace.Append(name).Append('=').Append(value ? "true" : "false").Append('\n');
    }

    private static int CountLines(string text)
    {
        int lines = 0;
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private static string DescribeDifference(string expected, string actual)
    {
        string[] expectedLines = expected.Split('\n');
        string[] actualLines = actual.Split('\n');
        int count = Math.Max(expectedLines.Length, actualLines.Length);
        for (int index = 0; index < count; index++)
        {
            string left = index < expectedLines.Length ? expectedLines[index] : "<missing>";
            string right = index < actualLines.Length ? actualLines[index] : "<missing>";
            if (!string.Equals(left, right, StringComparison.Ordinal))
            {
                return $"line {index + 1}: Go '{left}', C# '{right}'";
            }
        }

        return "unknown difference";
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string relative = Path.Combine(
            "golang.org",
            "toolchain@v0.0.1-go1.27.4." + goOs + "-" + goArch,
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
