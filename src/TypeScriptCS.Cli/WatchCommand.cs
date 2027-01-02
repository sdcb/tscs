// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go,
// .reference/TypeScript/tsc/internal/execute/watcher.go,
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// Apache-2.0 modifications: restricted --watch --listFilesOnly CLI preview
// over ProjectWatcher and its production disk watch session.

using System.Globalization;
using System.Text;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Projects;
using TypeScriptCS.Public.Watching;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Cli;

internal static class WatchCommand
{
    private const int SuccessExitCode = 0;
    private const int RuntimeErrorExitCode = 1;
    private const int InvalidInvocationExitCode = 2;
    private const int ConfigurationReadErrorExitCode = 2;
    private const int UnsupportedSourceStageExitCode = 5;
    private const int CancelledExitCode = 130;

    private const string EventPrefix = "tscs-watch: event=";
    private const string FilesMarker = "tscs-watch: files";

    internal static int Run(string[] args)
    {
        if (!TryParseInvocation(args, out string? projectPath))
        {
            WriteInvocationError();
            return InvalidInvocationExitCode;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        Console.CancelKeyPress += cancelHandler;
        try
        {
            return RunAsync(projectPath!, cancellation.Token).GetAwaiter().GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static async Task<int> RunAsync(string projectPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ProjectWatchStream stream;
        try
        {
            stream = ProjectWatcher.Watch(
                projectPath,
                new ProjectWatchOptions { CurrentDirectory = Directory.GetCurrentDirectory() },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CancelledExitCode;
        }
        catch (PlatformNotSupportedException exception)
        {
            Console.Error.WriteLine($"tscs: --watch is not supported on this platform: {exception.Message}");
            return UnsupportedSourceStageExitCode;
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine(
                "tscs: --watch cannot load this project in the source-loading stage: " + exception.Message);
            Console.Error.WriteLine(
                "tscs: project references, libReplacement, and other unsupported graph features fail closed; no watch was started.");
            return UnsupportedSourceStageExitCode;
        }
        catch (FileNotFoundException exception)
        {
            Console.Error.WriteLine($"tscs: --watch project configuration was not found: {exception.Message}");
            return ConfigurationReadErrorExitCode;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"tscs: invalid project path for --watch: {exception.Message}");
            return InvalidInvocationExitCode;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine($"tscs: the initial project configuration could not be loaded: {exception.Message}");
            return ConfigurationReadErrorExitCode;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: --watch could not read the project configuration: {exception.Message}");
            return ConfigurationReadErrorExitCode;
        }
        catch (UnauthorizedAccessException exception)
        {
            Console.Error.WriteLine($"tscs: --watch could not read the project configuration: {exception.Message}");
            return ConfigurationReadErrorExitCode;
        }

        await using (stream)
        {
            Stream output = Console.OpenStandardOutput();
            using var writer = new StreamWriter(
                output,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                bufferSize: 4096,
                leaveOpen: true)
            {
                NewLine = "\n",
            };

            RootedDirectoryPath currentDirectory = new(
                TsPathHelpers.GetNormalizedAbsolutePath(Directory.GetCurrentDirectory(), default));
            CaseSensitivity caseSensitivity = OsVfs.FS().CaseSensitivity();

            try
            {
                writer.WriteLine(EventPrefix + "initial");
                await WriteFilesAsync(writer, stream.FileNames).ConfigureAwait(false);

                await foreach (ProjectWatchEvent change in stream
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    WriteChange(writer, change, currentDirectory, caseSensitivity);
                    await writer.FlushAsync().ConfigureAwait(false);
                }

                return cancellationToken.IsCancellationRequested
                    ? CancelledExitCode
                    : SuccessExitCode;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return CancelledExitCode;
            }
            catch (IOException exception)
            {
                Console.Error.WriteLine($"tscs: --watch failed to write the file list: {exception.Message}");
                return RuntimeErrorExitCode;
            }
            catch (InvalidOperationException exception)
            {
                Console.Error.WriteLine($"tscs: --watch session failed: {exception.Message}");
                return RuntimeErrorExitCode;
            }
            catch (UnauthorizedAccessException exception)
            {
                Console.Error.WriteLine($"tscs: --watch session failed: {exception.Message}");
                return RuntimeErrorExitCode;
            }
        }
    }

    private static void WriteChange(
        TextWriter writer,
        ProjectWatchEvent change,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (change.IsConfigurationError)
        {
            writer.Write(EventPrefix);
            writer.Write("config-error config-reloaded=");
            writer.WriteLine(change.ConfigurationReloaded ? "true" : "false");
            foreach (ProjectDiagnostic diagnostic in change.Diagnostics)
            {
                WriteDiagnostic(writer, diagnostic, currentDirectory, caseSensitivity);
            }

            WriteFiles(writer, change.FileNames);
            return;
        }

        writer.Write(EventPrefix);
        writer.Write("graph-changed config-reloaded=");
        writer.Write(change.ConfigurationReloaded ? "true" : "false");
        writer.Write(" recovered=");
        writer.WriteLine(change.RecoveredFromConfigurationError ? "true" : "false");
        WriteFiles(writer, change.FileNames);
    }

    private static async Task WriteFilesAsync(TextWriter writer, IReadOnlyList<string> fileNames)
    {
        WriteFiles(writer, fileNames);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    private static void WriteFiles(TextWriter writer, IReadOnlyList<string> fileNames)
    {
        writer.WriteLine(FilesMarker);
        foreach (string fileName in fileNames)
        {
            writer.WriteLine(fileName);
        }

        writer.Write("tscs-watch: end files=");
        writer.WriteLine(fileNames.Count.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteDiagnostic(
        TextWriter writer,
        ProjectDiagnostic diagnostic,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (diagnostic.FileName is not null)
        {
            var file = new RootedFilePath(diagnostic.FileName);
            (RelativePath relative, bool ok) =
                caseSensitivity.RelativePathFromDirectory(currentDirectory, file);
            string displayName = ok ? relative.AsString() : file.AsString();
            writer.Write(displayName);
            writer.Write('(');
            writer.Write((diagnostic.Line + 1).ToString(CultureInfo.InvariantCulture));
            writer.Write(',');
            writer.Write((diagnostic.Character + 1).ToString(CultureInfo.InvariantCulture));
            writer.Write("): ");
        }

        writer.Write(diagnostic.Category.Name());
        writer.Write(' ');
        writer.Write(diagnostic.Source.Length == 0 ? "TS" : diagnostic.Source);
        writer.Write(diagnostic.Code.ToString(CultureInfo.InvariantCulture));
        writer.Write(": ");
        writer.Write(diagnostic.Message);
        WriteMessageChain(writer, diagnostic.MessageChain, level: 1);
        writer.Write('\n');
    }

    private static void WriteMessageChain(
        TextWriter writer,
        IReadOnlyList<ProjectDiagnosticMessage> messages,
        int level)
    {
        foreach (ProjectDiagnosticMessage message in messages)
        {
            writer.Write('\n');
            writer.Write(new string(' ', level * 2));
            writer.Write(message.Text);
            WriteMessageChain(writer, message.Children, level + 1);
        }
    }

    private static bool TryParseInvocation(string[] args, out string? projectPath)
    {
        projectPath = null;
        if (args.Length == 0 || !GetOptionName(args[0]).Equals("watch", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool listFilesOnly = false;
        bool projectSpecified = false;
        int index = 1;
        while (index < args.Length)
        {
            string optionName = GetOptionName(args[index++]);
            if (optionName.Equals("listFilesOnly", StringComparison.OrdinalIgnoreCase))
            {
                if (listFilesOnly)
                {
                    return false;
                }

                listFilesOnly = true;
                continue;
            }

            if (optionName.Equals("project", StringComparison.OrdinalIgnoreCase) ||
                optionName.Equals("p", StringComparison.OrdinalIgnoreCase))
            {
                if (projectSpecified || index >= args.Length)
                {
                    return false;
                }

                string value = args[index++];
                if (value.Length == 0 || string.Equals(value, "null", StringComparison.Ordinal))
                {
                    return false;
                }

                projectSpecified = true;
                projectPath = value;
                continue;
            }

            return false;
        }

        return listFilesOnly && projectSpecified;
    }

    private static string GetOptionName(string argument)
    {
        ReadOnlySpan<char> value = argument.AsSpan();
        if (value.StartsWith("--", StringComparison.Ordinal))
        {
            return value[2..].ToString();
        }

        return value.StartsWith("-", StringComparison.Ordinal)
            ? value[1..].ToString()
            : string.Empty;
    }

    private static void WriteInvocationError()
    {
        Console.Error.WriteLine(
            "tscs: --watch preview requires --listFilesOnly and exactly one -p|--project <config-file>, with --watch as the first argument.");
        Console.Error.WriteLine("Usage: tscs --watch --listFilesOnly -p <config-file>");
        Console.Error.WriteLine(
            "tscs: watch compilation, emit, type-checking, --build/-b, source-file watch, implicit tsconfig search, -w, and additional options are unsupported.");
    }
}
