// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/commandlineparser.go,
// internal/tsoptions/diagnostics.go, internal/tsoptions/errors.go,
// internal/tsoptions/namemap.go, internal/core/core.go (spelling suggestion),
// internal/nativepath/network.go (network-path predicate).
// English documentation is part of the TypeScriptCS port.

using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;
using FS = TypeScriptCS.Vfs.FS;
using PathKey = TypeScriptCS.TsPath.PathKey;
using RootedDirectoryPath = TypeScriptCS.TsPath.RootedDirectoryPath;
using RootedFilePath = TypeScriptCS.TsPath.RootedFilePath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions;

/// <summary>Ports the Go command-line option parser for compiler invocation.</summary>
internal static partial class CommandLineParser
{
    private static readonly ParseCommandLineWorkerDiagnostics CompilerOptionsDidYouMeanDiagnostics =
        GetParseCommandLineWorkerDiagnostics(OptionMetadata.OptionsDeclarations);

    /// <summary>Builds the diagnostics used by compiler-mode command-line parsing.</summary>
    internal static ParseCommandLineWorkerDiagnostics GetParseCommandLineWorkerDiagnostics(
        CommandLineOption[] declarations)
    {
        return new ParseCommandLineWorkerDiagnostics
        {
            DidYouMean = new DidYouMeanOptionsDiagnostics
            {
                AlternateMode = new AlternateModeDiagnostics
                {
                    Diagnostic = DiagnosticMessages.CompilerOption0MayOnlyBeUsedWithBuild,
                    OptionsNameMap = OptionMetadata.BuildNameMap,
                },
                OptionDeclarations = declarations,
                UnknownOptionDiagnostic = DiagnosticMessages.UnknownCompilerOption0,
                UnknownDidYouMeanDiagnostic = DiagnosticMessages.UnknownCompilerOption0DidYouMean1,
            },
            OptionTypeMismatchDiagnostic = DiagnosticMessages.CompilerOption0ExpectsAnArgument,
        };
    }

    /// <summary>Parses compiler command-line arguments into raw options, rooted file names, and diagnostics.</summary>
    internal static ParsedCommandLine ParseCommandLine(
        string[]? commandLine,
        FS fs,
        RootedDirectoryPath currentDirectory)
    {
        commandLine ??= Array.Empty<string>();
        var parser = ParseCommandLineWorker(
            CompilerOptionsDidYouMeanDiagnostics,
            commandLine,
            fs,
            currentDirectory);

        var rawClone = CloneOptions(parser.Options);
        var options = ConvertToOptionsWithAbsolutePaths(
            rawClone,
            OptionMetadata.CommandLineCompilerOptionsMap,
            currentDirectory);
        var compilerOptions = ConvertMapToOptions(options, new CompilerOptions());
        var caseSensitivity = fs.CaseSensitivity();
        var rootFileNames = parser.FileNames
            .Select(fileName => TsPathUtil.ToRootedFilePath(fileName, currentDirectory))
            .ToArray();

        var result = new ParsedCommandLine(
            compilerOptions,
            rootFileNames,
            currentDirectory,
            caseSensitivity)
        {
            RootFileNamesForDiagnostics = parser.FileNames.ToArray(),
            Errors = parser.Errors.ToArray(),
            Raw = parser.Options,
        };
        return result;
    }

    /// <summary>Runs the parser worker with optional custom declarations for parity verification.</summary>
    internal static (OptionOrderedMap<string, object?> Options, string[] FileNames, Diagnostic[] Errors)
        ParseCommandLineTestWorker(
            CommandLineOption[]? declarations,
            string[]? commandLine,
            FS fs,
            RootedDirectoryPath currentDirectory)
    {
        commandLine ??= Array.Empty<string>();
        var diagnostics = declarations is { Length: > 0 }
            ? GetParseCommandLineWorkerDiagnostics(declarations)
            : CompilerOptionsDidYouMeanDiagnostics;
        var parser = ParseCommandLineWorker(diagnostics, commandLine, fs, currentDirectory);
        return (parser.Options, parser.FileNames.ToArray(), parser.Errors.ToArray());
    }

    private static Worker ParseCommandLineWorker(
        ParseCommandLineWorkerDiagnostics diagnostics,
        string[] commandLine,
        FS fs,
        RootedDirectoryPath currentDirectory)
    {
        var parser = new Worker(diagnostics, fs, currentDirectory);
        parser.ParseStrings(commandLine);
        return parser;
    }

    private static OptionOrderedMap<string, object?> CloneOptions(OptionOrderedMap<string, object?> source)
    {
        var clone = new OptionOrderedMap<string, object?>();
        foreach (var entry in source.Entries)
        {
            clone.Set(entry.Key, entry.Value);
        }

        return clone;
    }

    /// <summary>Removes at most two leading hyphens from a command-line option token.</summary>
    internal static string GetInputOptionName(string input)
    {
        if (input.Length != 0 && input[0] == '-')
        {
            input = input[1..];
        }

        if (input.Length != 0 && input[0] == '-')
        {
            input = input[1..];
        }

        return input;
    }

    /// <summary>Checks a normalized path using the upstream nativepath.IsNetworkPath predicate.</summary>
    internal static bool IsNetworkPathValue(string value, RootedDirectoryPath currentDirectory)
    {
        var path = TsPathUtil.GetNormalizedAbsolutePath(value, currentDirectory);
        return IsNetworkPath(path);
    }

    private static bool IsNetworkPath(string path)
    {
        if (path.Length < 2 || !IsAnyDirectorySeparator(path[0]))
        {
            return false;
        }

        if (IsAnyDirectorySeparator(path[1]))
        {
            return true;
        }

        return path.Length >= 3 &&
            path[1] == '?' &&
            path[2] == '?' &&
            (path.Length == 3 || IsAnyDirectorySeparator(path[3]));
    }

    private static bool IsAnyDirectorySeparator(char value) => value is '/' or '\\';

    private static bool TryParseGoInt(string text, out long value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        var index = 0;
        var negative = false;
        if (text[0] is '+' or '-')
        {
            negative = text[0] == '-';
            index = 1;
        }

        if (index >= text.Length)
        {
            return false;
        }

        var cutoff = negative ? 9223372036854775808UL : 9223372036854775807UL;
        ulong accumulated = 0;
        for (; index < text.Length; index++)
        {
            var current = text[index];
            if (current is < '0' or > '9')
            {
                return false;
            }

            var digit = (uint)(current - '0');
            if (accumulated > (cutoff - digit) / 10)
            {
                return false;
            }

            accumulated = accumulated * 10 + digit;
        }

        if (negative)
        {
            value = accumulated == 9223372036854775808UL
                ? long.MinValue
                : -(long)accumulated;
        }
        else
        {
            value = (long)accumulated;
        }

        return true;
    }

    private static Diagnostic CreateUnknownOptionError(
        CommandLineOption[] declarations,
        ParseCommandLineWorkerDiagnostics workerDiagnostics,
        string unknownOption,
        string unknownOptionErrorText)
    {
        var alternateMode = workerDiagnostics.DidYouMean.AlternateMode;
        if (alternateMode?.OptionsNameMap is not null)
        {
            var otherOption = alternateMode.OptionsNameMap.Get(unknownOption.ToLowerInvariant());
            if (otherOption is not null)
            {
                var diagnostic = otherOption.Name == "build"
                    ? DiagnosticMessages.OptionBuildMustBeTheFirstCommandLineArgument
                    : alternateMode.Diagnostic!;
                return AstFactory.NewCompilerDiagnostic(diagnostic, unknownOption);
            }
        }

        if (unknownOptionErrorText.Length == 0)
        {
            unknownOptionErrorText = unknownOption;
        }

        var unknownDidYouMean = workerDiagnostics.DidYouMean.UnknownDidYouMeanDiagnostic;
        if (unknownDidYouMean is not null)
        {
            var possibleOption = GetSpellingSuggestion(declarations, unknownOption);
            if (possibleOption is not null)
            {
                return AstFactory.NewCompilerDiagnostic(
                    unknownDidYouMean,
                    unknownOptionErrorText,
                    possibleOption.Name);
            }
        }

        return AstFactory.NewCompilerDiagnostic(
            workerDiagnostics.DidYouMean.UnknownOptionDiagnostic!,
            unknownOptionErrorText);
    }

    private static CommandLineOption? GetSpellingSuggestion(CommandLineOption[] declarations, string name)
    {
        var candidates = new Dictionary<string, CommandLineOption>(StringComparer.Ordinal);
        foreach (var option in declarations)
        {
            candidates[option.Name] = option;
            candidates[option.Name.ToLowerInvariant()] = option;
        }

        var runeName = name.EnumerateRunes().ToArray();
        var maximumLengthDifference = Math.Max(2, (int)(runeName.Length * 0.34));
        var bestDistance = Math.Floor(runeName.Length * 0.4) + 0.9;
        CommandLineOption? bestCandidate = null;
        var hasBest = false;

        foreach (var candidate in candidates.Values)
        {
            var candidateName = candidate.Name;
            var candidateByteLength = PathText.ByteLength(candidateName);
            var maxLength = Math.Max(candidateByteLength, runeName.Length);
            var minLength = Math.Min(candidateByteLength, runeName.Length);
            if (candidateName.Length == 0 || maxLength - minLength > maximumLengthDifference)
            {
                continue;
            }

            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                continue;
            }

            if (candidateByteLength < 3 && !PathText.EqualsCaseInsensitive(candidateName, name))
            {
                continue;
            }

            var distance = LevenshteinWithMax(
                runeName,
                candidateName.EnumerateRunes().ToArray(),
                bestDistance);
            if (distance < 0)
            {
                continue;
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestCandidate = candidate;
                hasBest = true;
            }
            else if (!hasBest || string.CompareOrdinal(candidate.Name, bestCandidate!.Name) < 0)
            {
                bestCandidate = candidate;
                hasBest = true;
            }
        }

        return hasBest ? bestCandidate : null;
    }

    private static double LevenshteinWithMax(Rune[] s1, Rune[] s2, double maxValue)
    {
        var previous = new double[s2.Length + 1];
        var current = new double[s2.Length + 1];
        var big = maxValue + 0.01;
        for (var index = 0; index < previous.Length; index++)
        {
            previous[index] = index;
        }

        for (var i = 1; i <= s1.Length; i++)
        {
            var c1 = s1[i - 1];
            var minJ = Math.Max((int)Math.Ceiling(i - maxValue), 1);
            var maxJ = Math.Min((int)Math.Floor(maxValue + i), s2.Length);
            var colMin = (double)i;
            current[0] = colMin;
            for (var j = 1; j < minJ; j++)
            {
                current[j] = big;
            }

            for (var j = minJ; j <= maxJ; j++)
            {
                double substitutionDistance;
                if (Rune.ToLowerInvariant(s1[i - 1]).Value == Rune.ToLowerInvariant(s2[j - 1]).Value)
                {
                    substitutionDistance = previous[j - 1] + 0.1;
                }
                else
                {
                    substitutionDistance = previous[j - 1] + 2;
                }

                double distance;
                if (c1.Value == s2[j - 1].Value)
                {
                    distance = previous[j - 1];
                }
                else
                {
                    distance = Math.Min(
                        previous[j] + 1,
                        Math.Min(current[j - 1] + 1, substitutionDistance));
                }

                current[j] = distance;
                colMin = Math.Min(colMin, distance);
            }

            for (var j = maxJ + 1; j <= s2.Length; j++)
            {
                current[j] = big;
            }

            if (colMin > maxValue)
            {
                return -1;
            }

            (previous, current) = (current, previous);
        }

        var result = previous[s2.Length];
        return result > maxValue ? -1 : result;
    }

    private sealed class Worker
    {
        private readonly ParseCommandLineWorkerDiagnostics _workerDiagnostics;
        private readonly NameMap _optionsMap;
        private readonly FS? _fs;
        private readonly RootedDirectoryPath _currentDirectory;
        private readonly List<string> _fileNames = [];
        private readonly HashSet<PathKey> _responseFileStack = [];

        internal Worker(
            ParseCommandLineWorkerDiagnostics workerDiagnostics,
            FS? fs,
            RootedDirectoryPath currentDirectory)
        {
            _workerDiagnostics = workerDiagnostics;
            _optionsMap = NameMap.GetNameMapFromList(workerDiagnostics.DidYouMean.OptionDeclarations);
            _fs = fs;
            _currentDirectory = currentDirectory;
        }

        internal OptionOrderedMap<string, object?> Options { get; } = new();

        internal List<string> FileNames => _fileNames;

        internal List<Diagnostic> Errors { get; } = [];

        internal void ParseStrings(string[] args)
        {
            var index = 0;
            while (index < args.Length)
            {
                var current = args[index];
                index++;
                if (current.Length == 0)
                {
                    continue;
                }

                switch (current[0])
                {
                    case '@':
                        ParseResponseFile(current[1..]);
                        break;
                    case '-':
                        var inputOptionName = GetInputOptionName(current);
                        var option = _optionsMap.GetOptionDeclarationFromName(inputOptionName, allowShort: true);
                        if (option is not null)
                        {
                            index = ParseOptionValue(
                                args,
                                index,
                                option,
                                _workerDiagnostics.OptionTypeMismatchDiagnostic!);
                        }
                        else
                        {
                            Errors.Add(CreateUnknownOptionError(
                                _workerDiagnostics.DidYouMean.OptionDeclarations,
                                _workerDiagnostics,
                                inputOptionName,
                                current));
                        }

                        break;
                    default:
                        _fileNames.Add(current);
                        break;
                }
            }
        }

        private void ParseResponseFile(string fileName)
        {
            var typedFileName = TsPathUtil.RootedFilePathFromPath(_currentDirectory.AsPath());
            if (fileName.Length != 0)
            {
                typedFileName = TsPathUtil.ToRootedFilePath(fileName, _currentDirectory);
            }

            var caseSensitivity = _fs?.CaseSensitivity() ?? CaseSensitivity.CaseSensitive;
            var path = caseSensitivity.PathKey(typedFileName.AsPath());
            if (_responseFileStack.Contains(path))
            {
                return;
            }

            _responseFileStack.Add(path);
            try
            {
                var (fileContents, readOk) = TryReadFile(typedFileName);
                if (!readOk)
                {
                    Errors.Add(AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.CannotReadFile0,
                        typedFileName.AsString()));
                    return;
                }

                if (fileContents.Length == 0)
                {
                    return;
                }

                var args = new List<string>();
                var text = new List<Rune>(fileContents.Length);
                foreach (var rune in fileContents.EnumerateRunes())
                {
                    text.Add(rune);
                }

                var textLength = text.Count;
                var position = 0;
                while (position < textLength)
                {
                    while (position < textLength && text[position].Value <= ' ')
                    {
                        position++;
                    }

                    if (position >= textLength)
                    {
                        break;
                    }

                    var start = position;
                    if (text[position].Value == '"')
                    {
                        position++;
                        while (position < textLength && text[position].Value != '"')
                        {
                            position++;
                        }

                        if (position < textLength)
                        {
                            args.Add(RunesToString(text, start + 1, position - start - 1));
                            position++;
                        }
                        else
                        {
                            Errors.Add(AstFactory.NewCompilerDiagnostic(
                                DiagnosticMessages.UnterminatedQuotedStringInResponseFile0,
                                fileName));
                        }
                    }
                    else
                    {
                        while (position < textLength && text[position].Value > ' ')
                        {
                            position++;
                        }

                        args.Add(RunesToString(text, start, position - start));
                    }
                }

                ParseStrings(args.ToArray());
            }
            finally
            {
                _responseFileStack.Remove(path);
            }
        }

        private (string Text, bool Ok) TryReadFile(RootedFilePath fileName)
        {
            if (_fs is null)
            {
                return (string.Empty, false);
            }

            var ok = _fs.ReadFile(fileName, out var contents);
            return ok ? (contents, true) : (string.Empty, false);
        }

        private static string RunesToString(IReadOnlyList<Rune> runes, int start, int length)
        {
            var builder = new StringBuilder(length);
            for (var index = 0; index < length; index++)
            {
                builder.Append(runes[start + index].ToString());
            }

            return builder.ToString();
        }

        private int ParseOptionValue(
            string[] args,
            int index,
            CommandLineOption option,
            Message diagnostic)
        {
            if (option.Name == "runExternalCode" && _responseFileStack.Count > 0)
            {
                Errors.Add(AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.Option0CanOnlyBeSpecifiedOnCommandLine,
                    option.Name));
                if (index < args.Length && args[index] is "true" or "false" or "null")
                {
                    index++;
                }

                return index;
            }

            if (option.IsTSConfigOnly && index <= args.Length)
            {
                var optionValue = index < args.Length ? args[index] : string.Empty;
                if (optionValue == "null")
                {
                    Options.Set(option.Name, null);
                    index++;
                }
                else if (option.Kind == CommandLineOptionKind.Boolean)
                {
                    if (optionValue == "false")
                    {
                        Options.Set(option.Name, false);
                        index++;
                    }
                    else
                    {
                        if (optionValue == "true")
                        {
                            index++;
                        }

                        Errors.Add(AstFactory.NewCompilerDiagnostic(
                            DiagnosticMessages.Option0CanOnlyBeSpecifiedInTsconfigJsonFileOrSetToFalseOrNullOnCommandLine,
                            option.Name));
                    }
                }
                else
                {
                    Errors.Add(AstFactory.NewCompilerDiagnostic(
                        DiagnosticMessages.Option0CanOnlyBeSpecifiedInTsconfigJsonFileOrSetToNullOnCommandLine,
                        option.Name));
                    if (optionValue.Length != 0 && !optionValue.StartsWith('-', StringComparison.Ordinal))
                    {
                        index++;
                    }
                }

                return index;
            }

            if (index >= args.Length)
            {
                if (option.Kind != CommandLineOptionKind.Boolean)
                {
                    Errors.Add(AstFactory.NewCompilerDiagnostic(
                        diagnostic,
                        option.Name,
                        GetCompilerOptionValueTypeString(option)));
                    if (option.Kind == CommandLineOptionKind.List)
                    {
                        Options.Set(option.Name, Array.Empty<string>());
                    }
                    else if (option.Kind == CommandLineOptionKind.Enum)
                    {
                        Errors.Add(CreateDiagnosticForInvalidEnumType(option));
                    }
                }
                else
                {
                    Options.Set(option.Name, true);
                }

                return index;
            }

            if (args[index] != "null")
            {
                switch (option.Kind)
                {
                    case CommandLineOptionKind.Number:
                        if (TryParseGoInt(args[index], out var number))
                        {
                            if (number >= option.MinValue)
                            {
                                Options.Set(option.Name, number);
                            }
                            else
                            {
                                Errors.Add(AstFactory.NewCompilerDiagnostic(
                                    DiagnosticMessages.Option0RequiresValueToBeGreaterThan1,
                                    option.Name,
                                    option.MinValue.ToString(CultureInfo.InvariantCulture)));
                            }
                        }
                        else
                        {
                            Errors.Add(AstFactory.NewCompilerDiagnostic(diagnostic, option.Name, "number"));
                        }

                        index++;
                        break;
                    case CommandLineOptionKind.Boolean:
                        var optionValue = args[index];
                        Options.Set(option.Name, optionValue != "false");
                        if (optionValue is "false" or "true")
                        {
                            index++;
                        }

                        break;
                    case CommandLineOptionKind.String:
                        var validated = ValidateJsonOptionValue(option, args[index]);
                        if (validated.Value is string path &&
                            validated.Errors.Length == 0 &&
                            option.PathKind.IsRooted() &&
                            IsNetworkPathValue(path, _currentDirectory))
                        {
                            Errors.Add(AstFactory.NewCompilerDiagnostic(
                                DiagnosticMessages.NetworkPath0IsNotSupported,
                                path));
                        }
                        else if (validated.Errors.Length == 0)
                        {
                            Options.Set(option.Name, validated.Value);
                        }
                        else
                        {
                            Errors.AddRange(validated.Errors);
                        }

                        index++;
                        break;
                    case CommandLineOptionKind.List:
                        var parsedList = ParseListTypeOption(option, args[index]);
                        Options.Set(option.Name, parsedList.Values);
                        Errors.AddRange(parsedList.Errors);
                        if (parsedList.Values.Length > 0 || parsedList.Errors.Length > 0)
                        {
                            index++;
                        }

                        break;
                    case CommandLineOptionKind.ListOrElement:
                        throw new InvalidOperationException("listOrElement not supported here");
                    default:
                        var converted = ConvertJsonOptionOfEnumType(
                            option,
                            TrimWhiteSpaceLike(args[index]));
                        Options.Set(option.Name, converted.Value);
                        Errors.AddRange(converted.Errors);
                        index++;
                        break;
                }
            }
            else
            {
                Options.Set(option.Name, null);
                index++;
            }

            return index;
        }
    }
}
