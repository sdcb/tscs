// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go,
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// Apache-2.0 modifications: fail-closed --listFilesOnly command over the public
// source-loading project facade and plain Go-compatible output formatting.

using System.Globalization;
using System.Text;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Cli;

internal static class ListFilesCommand
{
    private const int SuccessExitCode = 0;
    private const int IoErrorExitCode = 1;
    private const int InvalidInvocationExitCode = 2;
    private const int ConfigurationReadErrorExitCode = 2;
    private const int UnsupportedSourceStageExitCode = 5;

    internal static int Run(string[] args)
    {
        if (!TryParseInvocation(args, out string configPath))
        {
            Console.Error.WriteLine(
                "tscs: --listFilesOnly requires exactly one project configuration.");
            Console.Error.WriteLine(
                "Usage: tscs --listFilesOnly -p <config-file>");
            return InvalidInvocationExitCode;
        }

        string workingDirectory = Directory.GetCurrentDirectory();
        RootedDirectoryPath currentDirectory = new(
            TsPathHelpers.GetNormalizedAbsolutePath(workingDirectory, default));

        ProjectFilesResult result;
        try
        {
            result = ProjectFileLister.ListFiles(configPath, workingDirectory);
        }
        catch (NotSupportedException exception)
        {
            Console.Error.WriteLine(
                "tscs: --listFilesOnly cannot load this project in the source-loading stage: " +
                exception.Message);
            Console.Error.WriteLine(
                "tscs: project references, libReplacement, and other unsupported graph features fail closed; no files were listed.");
            return UnsupportedSourceStageExitCode;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine($"tscs: invalid project path for --listFilesOnly: {exception.Message}");
            return InvalidInvocationExitCode;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(
                "tscs: --listFilesOnly failed outside the supported source-loading stage: " +
                exception.Message);
            return UnsupportedSourceStageExitCode;
        }

        try
        {
            WriteResult(result, currentDirectory);
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"tscs: failed to write project file list: {exception.Message}");
            return IoErrorExitCode;
        }

        if (result.Status == ProjectFilesStatus.ConfigurationUnreadable)
        {
            return ConfigurationReadErrorExitCode;
        }

        return result.Diagnostics.Count != 0 ? 1 : SuccessExitCode;
    }

    private static bool TryParseInvocation(string[] args, out string configPath)
    {
        if (args.Length == 3 &&
            args[0] == "--listFilesOnly" &&
            args[1] == "-p" &&
            args[2].Length != 0)
        {
            configPath = args[2];
            return true;
        }

        if (args.Length == 3 &&
            args[0] == "-p" &&
            args[1].Length != 0 &&
            args[2] == "--listFilesOnly")
        {
            configPath = args[1];
            return true;
        }

        configPath = string.Empty;
        return false;
    }

    private static void WriteResult(ProjectFilesResult result, RootedDirectoryPath currentDirectory)
    {
        CaseSensitivity caseSensitivity = OsVfs.FS().CaseSensitivity();
        Stream output = Console.OpenStandardOutput();
        using var writer = new StreamWriter(
            output,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 4096,
            leaveOpen: true)
        {
            NewLine = "\n",
        };

        foreach (ProjectDiagnostic diagnostic in result.Diagnostics)
        {
            WriteDiagnostic(writer, diagnostic, currentDirectory, caseSensitivity);
        }

        foreach (string fileName in result.FileNames)
        {
            writer.WriteLine(fileName);
        }

        writer.Flush();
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
}
