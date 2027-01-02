// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/watcher.go, and
// .reference/TypeScript/tsc/internal/execute/tsc/diagnostics.go.
// Apache-2.0 modifications: live child-process driver for the restricted
// tscs watch preview protocol, including Ctrl+Break shutdown verification.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;

namespace WatchCliVerifier;

internal sealed record WatchBlock(
    string Event,
    bool? ConfigReloaded,
    bool? Recovered,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Files);

internal sealed class WatchProcess : IAsyncDisposable
{
    private const string EventPrefix = "tscs-watch: event=";
    private const string FilesMarker = "tscs-watch: files";
    private const string EndPrefix = "tscs-watch: end files=";
    private const uint CtrlBreakEvent = 1;

    private readonly Process process;
    private readonly Channel<string> lines;
    private readonly Task stdoutPump;
    private readonly Task<string> stderrTask;
    private bool disposed;

    private WatchProcess(Process process)
    {
        this.process = process;
        lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
        });
        stdoutPump = PumpStandardOutputAsync(process.StandardOutput);
        stderrTask = process.StandardError.ReadToEndAsync();
    }

    internal int ExitCode => process.ExitCode;

    internal static WatchProcess Start(
        CommandSpec command,
        string workingDirectory,
        IReadOnlyList<string> arguments)
    {
        ProcessStartInfo startInfo = ProcessRunner.CreateStartInfo(
            command,
            workingDirectory,
            arguments,
            redirectStandardInput: true);
        if (OperatingSystem.IsWindows())
        {
            startInfo.CreateNoWindow = false;
            startInfo.CreateNewProcessGroup = true;
        }

        Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start watch process '{command.FileName}'.");
        return new WatchProcess(process);
    }

    internal async Task<WatchBlock> ReadBlockAsync(TimeSpan timeout, string label)
    {
        string header = await ReadLineAsync(timeout, label + " header").ConfigureAwait(false);
        if (!header.StartsWith(EventPrefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{label}: expected a watch event header, received {Quote(header)}.");
        }

        (string eventName, bool? configReloaded, bool? recovered) = ParseHeader(header, label);
        var diagnostics = new List<string>();
        while (true)
        {
            string line = await ReadLineAsync(timeout, label + " files marker").ConfigureAwait(false);
            if (string.Equals(line, FilesMarker, StringComparison.Ordinal))
            {
                break;
            }

            diagnostics.Add(line);
        }

        var files = new List<string>();
        while (true)
        {
            string line = await ReadLineAsync(timeout, label + " file list").ConfigureAwait(false);
            if (line.StartsWith(EndPrefix, StringComparison.Ordinal))
            {
                string countText = line[EndPrefix.Length..];
                if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
                {
                    throw new InvalidDataException(
                        $"{label}: invalid watch file count marker {Quote(line)}.");
                }

                if (count != files.Count)
                {
                    throw new InvalidDataException(
                        FormattableString.Invariant(
                            $"{label}: watch file count marker says {count}, but {files.Count} paths were written."));
                }

                break;
            }

            if (line.StartsWith("tscs-watch: ", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{label}: unexpected protocol marker {Quote(line)} inside the file list.");
            }

            files.Add(line);
        }

        return new WatchBlock(eventName, configReloaded, recovered, diagnostics, files);
    }

    internal async Task AssertIdleAsync(TimeSpan duration, string label)
    {
        TimeSpan before = process.TotalProcessorTime;
        using var timeout = new CancellationTokenSource(duration);
        try
        {
            if (await lines.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
            {
                string? line = lines.Reader.TryRead(out string? unexpected) ? unexpected : null;
                throw new InvalidDataException(
                    $"{label}: unexpected watch output while files were idle: {Quote(line ?? string.Empty)}.");
            }

            throw new EndOfStreamException($"{label}: watch process closed stdout while idle.");
        }
        catch (OperationCanceledException)
        {
            // The bounded wait elapsed without a child event.
        }

        if (process.HasExited)
        {
            throw new InvalidDataException(
                $"{label}: watch process exited while idle with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}.");
        }

        TimeSpan cpuUsed = process.TotalProcessorTime - before;
        if (cpuUsed >= TimeSpan.FromMilliseconds(600))
        {
            throw new InvalidDataException(
                FormattableString.Invariant(
                    $"{label}: watch process consumed {cpuUsed.TotalMilliseconds:F0} ms of CPU during {duration.TotalMilliseconds:F0} ms idle; polling loop suspected."));
        }
    }

    internal async Task<string> CancelAndWaitAsync(TimeSpan timeout)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Ctrl+Break shutdown verification requires Windows.");
        }

        if (!GenerateConsoleCtrlEvent(CtrlBreakEvent, checked((uint)process.Id)))
        {
            int error = Marshal.GetLastPInvokeError();
            throw new Win32Exception(
                error,
                $"Failed to send Ctrl+Break to watch process {process.Id.ToString(CultureInfo.InvariantCulture)}.");
        }

        return await WaitForExitAsync(timeout, "Ctrl+Break shutdown").ConfigureAwait(false);
    }

    internal async Task<string> WaitForExitAsync(TimeSpan timeout, string label)
    {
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
            throw new TimeoutException($"{label}: watch process did not exit in time.", exception);
        }

        await stdoutPump.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return await stderrTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    internal void AssertNoTrailingOutput(string label)
    {
        if (lines.Reader.TryPeek(out string? line))
        {
            throw new InvalidDataException($"{label}: unexpected trailing stdout line {Quote(line)}.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (NotSupportedException)
        {
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        process.Dispose();
    }

    private async Task<string> ReadLineAsync(TimeSpan timeout, string label)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            if (!await lines.Reader.WaitToReadAsync(cancellation.Token).ConfigureAwait(false))
            {
                throw new EndOfStreamException($"{label}: watch process closed stdout.");
            }
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException($"{label}: timed out waiting for watch process output.", exception);
        }

        if (lines.Reader.TryRead(out string? line))
        {
            return line;
        }

        throw new InvalidOperationException($"{label}: watch output channel became empty.");
    }

    private async Task PumpStandardOutputAsync(StreamReader reader)
    {
        Exception? failure = null;
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lines.Writer.TryWrite(line);
            }
        }
        catch (Exception exception) when (exception is IOException or DecoderFallbackException)
        {
            failure = exception;
        }
        finally
        {
            lines.Writer.TryComplete(failure);
        }
    }

    private static (string Event, bool? ConfigReloaded, bool? Recovered) ParseHeader(
        string header,
        string label)
    {
        string[] tokens = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2 || tokens[0] != "tscs-watch:")
        {
            throw new InvalidDataException($"{label}: malformed watch event header {Quote(header)}.");
        }

        string? eventName = null;
        bool? configReloaded = null;
        bool? recovered = null;
        for (int index = 1; index < tokens.Length; index++)
        {
            string token = tokens[index];
            int equals = token.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                throw new InvalidDataException($"{label}: malformed watch header field {Quote(token)}.");
            }

            string key = token[..equals];
            string value = token[(equals + 1)..];
            switch (key)
            {
                case "event" when eventName is null && value.Length != 0:
                    eventName = value;
                    break;
                case "config-reloaded" when configReloaded is null:
                    configReloaded = ParseBoolean(value, label, key);
                    break;
                case "recovered" when recovered is null:
                    recovered = ParseBoolean(value, label, key);
                    break;
                default:
                    throw new InvalidDataException(
                        $"{label}: unknown or duplicate watch header field {Quote(token)}.");
            }
        }

        if (eventName is null)
        {
            throw new InvalidDataException($"{label}: watch event header omitted event name.");
        }

        return (eventName, configReloaded, recovered);
    }

    private static bool ParseBoolean(string value, string label, string key)
    {
        return value switch
        {
            "true" => true,
            "false" => false,
            _ => throw new InvalidDataException(
                $"{label}: watch header field {Quote(key)} has invalid boolean {Quote(value)}."),
        };
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);
}
