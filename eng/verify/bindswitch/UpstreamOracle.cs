// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: invokes a temporary offline Go module over the pinned
// read-only upstream sources for switch-flow differential verification.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BindSwitchVerifier;

internal static class UpstreamOracle
{
    internal static string ResolveUpstreamDirectory(string[] args)
    {
        string? explicitPath = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Unknown argument. Usage: --upstream <tsc/internal/binder>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal", "binder"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal", "binder"),
            ];

        foreach (var candidate in candidates)
        {
            var fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "binder.go")) &&
                Directory.Exists(Path.Combine(fullPath, "..", "parser")) &&
                File.Exists(Path.Combine(fullPath, "..", "ast", "ast.go")))
            {
                return fullPath;
            }
        }

        throw new FileNotFoundException(
            "Upstream binder, parser, and AST sources were not found.");
    }

    internal static string Run(string upstreamDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(upstreamDirectory, "..", ".."));
        string goSum = Path.Combine(tscRoot, "go.sum");
        if (!File.Exists(goSum))
        {
            throw new FileNotFoundException("The upstream module go.sum was not found.");
        }

        string oracleSourceDirectory = Path.Combine(AppContext.BaseDirectory, "oracle");
        string harnessSource = Path.Combine(oracleSourceDirectory, "harness.go");
        string mainSource = Path.Combine(oracleSourceDirectory, "main.go");
        if (!File.Exists(harnessSource) || !File.Exists(mainSource))
        {
            throw new FileNotFoundException("Copied bindswitch oracle sources were not found in the verifier output.");
        }

        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-bindswitch-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string binderDirectory = Path.Combine(temporaryDirectory, "binder");
        Directory.CreateDirectory(binderDirectory);

        try
        {
            foreach (var source in Directory.GetFiles(upstreamDirectory, "*.go"))
            {
                if (!source.EndsWith("_test.go", StringComparison.Ordinal))
                {
                    File.Copy(source, Path.Combine(binderDirectory, Path.GetFileName(source)));
                }
            }

            File.Copy(harnessSource, Path.Combine(binderDirectory, "harness.go"));
            File.Copy(mainSource, Path.Combine(temporaryDirectory, "main.go"));
            File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));

            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/bindswitchoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=mod");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Unable to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle process exceeded 60 seconds.");
            }

            process.WaitForExit();
            string output = stdoutTask.GetAwaiter().GetResult();
            string error = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                string detail = error.Trim();
                if (detail.Length > 3000)
                {
                    detail = detail[..3000];
                }

                throw new InvalidOperationException($"The Go oracle failed with exit code {process.ExitCode}: {detail}");
            }

            return output;
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }
}
