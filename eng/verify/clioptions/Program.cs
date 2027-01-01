// Apache-2.0 modifications for the TypeScriptCS port.
// Independently verifies the command-line option parser against the upstream Python-free
// TypeScript Go test scenarios and focused regressions.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions;
using AstFactory = TypeScriptCS.Ast.Ast;
using TsCaseSensitivity = TypeScriptCS.TsPath.CaseSensitivity;
using TsRootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using TsRootedFilePath = TypeScriptCS.TsPath.RootedFilePath;

namespace TypeScriptCS.CliOptions.Verify;

internal static partial class Program
{
    private static readonly List<string> Failures = [];
    private static int _testsRun;

    private static int Main()
    {
        Run("simple switches, arguments, and aliases", TestSimpleFlagsArgumentsAndAliases);
        Run("boolean null and tsconfig-only handling", TestBooleanNullAndTsConfigOnly);
        Run("unknown options, alternates, and spelling suggestions", TestUnknownOptionsAndSpelling);
        Run("list options", TestListOptions);
        Run("number options", TestNumberOptions);
        Run("string, locale, and path options", TestStringLocaleAndPathOptions);
        Run("response files", TestResponseFiles);
        Run("file order, raw map order, and lookup", TestFilesRawOrderAndLookup);
        Run("complete compiler option field mapping", TestCompilerOptionFieldMapping);
        Run("Go TestCommandLineParseResult scenarios", TestGoCommandLineParseResultScenarios);
        Run("removed watch options and diagnostic formatting", TestRemovedWatchOptionsAndDiagnosticFormatting);
        Run("upstream tsconfig-only null matrix", TestVerifyNullMatrix);

        if (Failures.Count == 0)
        {
            Console.WriteLine($"clioptions verification passed: {_testsRun} test groups, 0 failures.");
            return 0;
        }

        Console.Error.WriteLine($"clioptions verification failed: {_testsRun} test groups, {Failures.Count} failure(s).");
        foreach (var failure in Failures)
        {
            Console.Error.WriteLine("FAIL: " + failure);
        }

        return 1;
    }

    private static void Run(string name, Action test)
    {
        var before = Failures.Count;
        try
        {
            test();
        }
        catch (Exception exception)
        {
            Failures.Add($"{name}: unexpected {exception.GetType().Name}: {exception.Message}");
        }

        _testsRun++;
        if (Failures.Count == before)
        {
            Console.WriteLine("PASS " + name);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            Failures.Add(message);
        }
    }

    private static void Equal<T>(T actual, T expected, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            Failures.Add($"{message}: expected [{Format(expected)}], actual [{Format(actual)}]");
        }
    }

    private static void SequenceEqual<T>(IEnumerable<T> actual, IEnumerable<T> expected, string message)
    {
        var actualItems = actual.ToArray();
        var expectedItems = expected.ToArray();
        if (!actualItems.SequenceEqual(expectedItems))
        {
            Failures.Add($"{message}: expected [{string.Join(", ", expectedItems.Select(Format))}], actual [{string.Join(", ", actualItems.Select(Format))}]");
        }
    }

    private static string Format<T>(T value)
    {
        return value switch
        {
            null => "<null>",
            string text => text,
            bool flag => flag ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private static MemoryFileSystem FileSystem(params (string Path, string Contents)[] files)
    {
        return new MemoryFileSystem(TsCaseSensitivity.CaseSensitive, files);
    }

    private static ParsedCommandLine Parse(
        string[]? commandLine,
        MemoryFileSystem? fs = null,
        string currentDirectory = "/project")
    {
        return CommandLineParser.ParseCommandLine(
            commandLine,
            fs ?? FileSystem(),
            new TsRootedDirectoryPath(currentDirectory));
    }

    private static void NoErrors(ParsedCommandLine parsed, string label)
    {
        Equal(parsed.Errors.Length, 0, label + ": diagnostics");
    }

    private static void ErrorCodes(ParsedCommandLine parsed, string label, params int[] expected)
    {
        SequenceEqual(parsed.Errors.Select(error => error.Code()), expected, label + ": error codes");
    }

    private static Diagnostic ErrorAt(ParsedCommandLine parsed, int index, int code, string label)
    {
        Check(index < parsed.Errors.Length, label + $": missing diagnostic at index {index}");
        if (index >= parsed.Errors.Length)
        {
            return AstFactory.NewCompilerDiagnostic(DiagnosticMessages.UnknownCompilerOption0, "<missing>");
        }

        var diagnostic = parsed.Errors[index];
        Equal(diagnostic.Code(), code, label + $": diagnostic[{index}] code");
        Equal(diagnostic.Loc(), TextRange.UndefinedTextRange(), label + $": diagnostic[{index}] range");
        Equal(diagnostic.Pos(), -1, label + $": diagnostic[{index}] pos");
        Equal(diagnostic.End(), -1, label + $": diagnostic[{index}] end");
        Equal(diagnostic.Len(), 0, label + $": diagnostic[{index}] length");
        Equal(diagnostic.Category(), Category.Error, label + $": diagnostic[{index}] category");
        Equal(diagnostic.Source(), string.Empty, label + $": diagnostic[{index}] source");
        return diagnostic;
    }

    private static void DiagnosticArgs(Diagnostic diagnostic, string label, params string[] expected)
    {
        SequenceEqual(diagnostic.MessageArgs() ?? [], expected, label + ": diagnostic args");
    }

    private static object? RawValue(ParsedCommandLine parsed, string optionName, string label)
    {
        Check(parsed.Raw is not null, label + ": raw map missing");
        Check(parsed.Raw is not null && parsed.Raw.TryGetValue(optionName, out _), label + $": raw key '{optionName}' missing");
        return parsed.Raw is not null && parsed.Raw.TryGetValue(optionName, out var value)
            ? value
            : null;
    }

    private static bool HasRaw(ParsedCommandLine parsed, string optionName)
    {
        return parsed.Raw is not null && parsed.Raw.TryGetValue(optionName, out _);
    }

    private static void Files(ParsedCommandLine parsed, string label, params string[] expected)
    {
        SequenceEqual(parsed.FileNames.Select(file => file.AsString()), expected, label + ": file names");
    }

    private static string[] Tokens(string commandLine)
    {
        return commandLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }
}
