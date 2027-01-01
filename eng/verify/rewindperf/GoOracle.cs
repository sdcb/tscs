// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: runs an offline Go overlay oracle and compares every
// emitted ScannerState field with the real C# scanner after nested Mark/Rewind operations.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;

namespace RewindPerfVerifier;

internal static class GoOracle
{
    private static readonly (string Name, string Text, LanguageVariant Variant, bool SkipTrivia)[] Scenarios =
    [
        (
            "directives-unicode",
            "// @ts-ignore\r\n/** @deprecated @see x */\nconst α = \"😀\" + 0x1f;\nlet β = 1;\n",
            LanguageVariant.Standard,
            true
        ),
        (
            "jsx",
            "const el = <div data-x=\"😀\">{alpha}</div>;\n",
            LanguageVariant.JSX,
            true
        ),
        (
            "raw-trivia",
            "  // @ts-expect-error\n\tconst x = 1;\r\n",
            LanguageVariant.Standard,
            false
        ),
        (
            "nested-comments",
            "/* @ts-expect-error */ const a = 1; // @ts-ignore\n/** @see */ let b = 2;",
            LanguageVariant.Standard,
            true
        ),
    ];

    public static int Verify(string upstreamDirectory, string oracleSourcePath)
    {
        string upstream = Path.GetFullPath(upstreamDirectory);
        string oracle = Path.GetFullPath(oracleSourcePath);
        Require(Directory.Exists(upstream), "Upstream internal directory not found.");
        Require(File.Exists(Path.Combine(upstream, "scanner", "scanner.go")), "Upstream scanner/scanner.go not found.");
        Require(File.Exists(oracle), "Rewind oracle source not found.");
        string tscRoot = Directory.GetParent(upstream)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve the upstream tsc root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod not found.");

        string goTrace = RunGoOverlay(tscRoot, upstream, oracle);
        string csharpTrace = BuildCSharpTrace();
        if (!string.Equals(goTrace, csharpTrace, StringComparison.Ordinal))
        {
            throw new InvalidDataException("C# scanner state trace differs from upstream Go: " + DescribeDifference(goTrace, csharpTrace));
        }

        int records = 0;
        foreach (char ch in goTrace)
        {
            if (ch == '\n')
            {
                records++;
            }
        }
        return records;
    }

    private static string RunGoOverlay(string tscRoot, string upstreamDirectory, string oracleSourcePath)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-rewindperf-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string virtualTestPath = Path.Combine(upstreamDirectory, "scanner", "zz_rewindperf_oracle_test.go");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string oracleOutputPath = Path.Combine(temporaryDirectory, "oracle.txt");
            string overlay = "{\"Replace\":{\"" + JsonEscape(Path.GetFullPath(virtualTestPath))
                + "\":\"" + JsonEscape(Path.GetFullPath(oracleSourcePath)) + "\"}}";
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
            startInfo.ArgumentList.Add("-run=^TestRewindPerfOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/scanner");
            startInfo.Environment["TSCS_REWINDPERF_ORACLE_OUT"] = oracleOutputPath;
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the upstream Go rewind oracle.");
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
                throw new TimeoutException("The upstream Go rewind oracle did not finish within 120 seconds.");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "Upstream Go rewind oracle failed with exit code " + process.ExitCode + ":"
                    + Environment.NewLine + stderr + stdout);
            }

            Require(File.Exists(oracleOutputPath), "Go rewind oracle did not write its trace.");
            return File.ReadAllText(oracleOutputPath, Encoding.UTF8);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string BuildCSharpTrace()
    {
        var trace = new StringBuilder(16 * 1024);
        foreach ((string _, string text, LanguageVariant variant, bool skipTrivia) in Scenarios)
        {
            var scanner = new Scanner();
            scanner.SetText(text);
            scanner.SetLanguageVariant(variant);
            scanner.SetSkipTrivia(skipTrivia);

            AppendRecord(trace, "initial", scanner.Mark());
            ScannerState outer = scanner.Mark();
            _ = scanner.Scan();
            AppendRecord(trace, "scan-1", scanner.Mark());
            ScannerState inner = scanner.Mark();
            _ = scanner.Scan();
            AppendRecord(trace, "scan-2", scanner.Mark());
            scanner.SetSkipJSDocLeadingAsterisks(true);
            AppendRecord(trace, "skip-true", scanner.Mark());
            ScannerState deepest = scanner.Mark();
            _ = scanner.Scan();
            AppendRecord(trace, "scan-3", scanner.Mark());
            scanner.Rewind(inner);
            AppendRecord(trace, "rewind-inner", scanner.Mark());
            _ = scanner.Scan();
            AppendRecord(trace, "rescan-after-inner", scanner.Mark());
            scanner.Rewind(outer);
            AppendRecord(trace, "rewind-outer", scanner.Mark());
            scanner.Rewind(inner);
            AppendRecord(trace, "rewind-inner-after-outer", scanner.Mark());
            scanner.Rewind(outer);
            AppendRecord(trace, "rewind-outer-again", scanner.Mark());
            _ = scanner.Scan();
            ScannerState second = scanner.Mark();
            _ = scanner.Scan();
            scanner.SetSkipJSDocLeadingAsterisks(false);
            AppendRecord(trace, "skip-false", scanner.Mark());
            scanner.Rewind(second);
            AppendRecord(trace, "rewind-second", scanner.Mark());
            scanner.Rewind(deepest);
            AppendRecord(trace, "rewind-deepest", scanner.Mark());
            scanner.Rewind(outer);
            AppendRecord(trace, "rewind-outer-final", scanner.Mark());

            for (int index = 0; index < 64; index++)
            {
                Kind token = scanner.Scan();
                AppendRecord(trace, "stream-" + index.ToString(CultureInfo.InvariantCulture), scanner.Mark());
                if (token == Kind.EndOfFile)
                {
                    break;
                }
            }
        }

        return trace.ToString();
    }

    private static void AppendRecord(StringBuilder trace, string label, ScannerState state)
    {
        trace.Append(label).Append('|')
            .Append(state.Pos.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(state.FullStartPos.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(state.TokenStart.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((int)state.Token).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((int)state.TokenFlags).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(state.SkipJSDocLeadingAsterisks.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(state.TokenValue ?? string.Empty))).Append('|')
            .Append((state.CommentDirectives is null ? -1 : state.CommentDirectives.Length).ToString(CultureInfo.InvariantCulture));
        if (state.CommentDirectives is not null)
        {
            foreach (CommentDirective directive in state.CommentDirectives)
            {
                trace.Append('|')
                    .Append(directive.Loc.Pos.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(directive.Loc.End.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(((int)directive.Kind).ToString(CultureInfo.InvariantCulture));
            }
        }
        trace.Append('\n');
    }

    private static string DescribeDifference(string expected, string actual)
    {
        int expectedLength = expected.Length;
        int actualLength = actual.Length;
        int shared = Math.Min(expectedLength, actualLength);
        int offset = 0;
        while (offset < shared && expected[offset] == actual[offset])
        {
            offset++;
        }

        int line = 1;
        int lineStart = 0;
        for (int index = 0; index < offset; index++)
        {
            if (expected[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }

        string expectedLine = ReadLineAt(expected, lineStart);
        string actualLine = ReadLineAt(actual, lineStart);
        return FormattableString.Invariant(
            $"line {line}, offset {offset}; Go='{expectedLine}', C#='{actualLine}'");
    }

    private static string ReadLineAt(string text, int start)
    {
        if (start >= text.Length)
        {
            return "<end>";
        }
        int end = text.IndexOf('\n', start);
        return end < 0 ? text[start..] : text[start..end];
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

    private static string JsonEscape(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
