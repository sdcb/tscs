// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/cmd/tsc/main.go, and
// .reference/TypeScript/tsc/internal/execute/tsc.go.
// Apache-2.0 modifications: portable child-process launcher used by the
// restricted watch CLI verifier.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WatchCliVerifier;

internal sealed record CommandSpec(string FileName, string[] PrefixArguments);

internal sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

internal static class ProcessRunner
{
    internal static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal static ProcessStartInfo CreateStartInfo(
        CommandSpec command,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        bool redirectStandardInput)
        => CreateStartInfo(
            command.FileName,
            command.PrefixArguments,
            workingDirectory,
            arguments,
            redirectStandardInput);

    internal static ProcessStartInfo CreateStartInfo(
        string fileName,
        IReadOnlyList<string> prefixArguments,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        bool redirectStandardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = redirectStandardInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = StrictUtf8,
            StandardErrorEncoding = StrictUtf8,
            CreateNoWindow = true,
        };
        foreach (string argument in prefixArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    internal static async Task<ProcessResult> RunAsync(
        CommandSpec command,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan timeout)
    {
        ProcessStartInfo startInfo = CreateStartInfo(
            command,
            workingDirectory,
            arguments,
            redirectStandardInput: true);
        return await RunAsync(startInfo, timeout, command.FileName).ConfigureAwait(false);
    }

    internal static async Task<ProcessResult> RunAsync(
        ProcessStartInfo startInfo,
        TimeSpan timeout,
        string label)
    {
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start process '{label}'.");
        process.StandardInput.Close();
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();

        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            throw new TimeoutException(
                FormattableString.Invariant(
                    $"Process '{label}' timed out after {timeout.TotalSeconds} seconds."),
                exception);
        }

        return new ProcessResult(
            process.ExitCode,
            await standardOutput.ConfigureAwait(false),
            await standardError.ConfigureAwait(false));
    }
}
