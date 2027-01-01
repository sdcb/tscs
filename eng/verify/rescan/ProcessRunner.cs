// Apache-2.0 modifications: bounded child-process execution for the rescan regression tool.

using System.Diagnostics;
using System.Text;

namespace TypeScriptCS.Rescan.Verify;

internal sealed record ProcessOutput(int ExitCode, string StandardOutput, string StandardError);

internal static class ProcessRunner
{
    internal static async Task<ProcessOutput> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        int timeoutSeconds = 60)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        if (environment is not null)
        {
            foreach ((string key, string value) in environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start '{fileName}'.");
        }
        process.StandardInput.Close();

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            throw new TimeoutException($"'{fileName}' did not finish within {timeoutSeconds} seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        return new ProcessOutput(process.ExitCode, stdout, stderr);
    }

    internal static string FormatFailure(string description, ProcessOutput output)
    {
        var builder = new StringBuilder();
        builder.Append(description);
        builder.Append(" exited with code ");
        builder.Append(output.ExitCode);
        builder.Append('.');
        if (output.StandardOutput.Length != 0)
        {
            builder.AppendLine();
            builder.AppendLine("stdout:");
            builder.Append(output.StandardOutput.TrimEnd());
        }
        if (output.StandardError.Length != 0)
        {
            builder.AppendLine();
            builder.AppendLine("stderr:");
            builder.Append(output.StandardError.TrimEnd());
        }
        return builder.ToString();
    }
}
