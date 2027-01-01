// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/parsedcommandline.go (command-line result subset).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.TsOptions;

/// <summary>
/// Holds the result of parsing compiler command-line arguments. File names are rooted and
/// normalized; the original unrooted spellings remain available for diagnostic output.
/// </summary>
internal sealed class ParsedCommandLine
{
    private readonly CompilerOptions _compilerOptions;
    private readonly RootedFilePath[] _fileNames;
    private readonly RootedDirectoryPath _baseDirectory;
    private readonly CaseSensitivity _caseSensitivity;

    internal ParsedCommandLine(
        CompilerOptions compilerOptions,
        RootedFilePath[] fileNames,
        RootedDirectoryPath baseDirectory,
        CaseSensitivity caseSensitivity)
    {
        _compilerOptions = compilerOptions;
        _fileNames = fileNames;
        _baseDirectory = baseDirectory;
        _caseSensitivity = caseSensitivity;
    }

    /// <summary>Gets or sets diagnostics produced while parsing the command line.</summary>
    internal Diagnostic[] Errors { get; set; } = [];

    /// <summary>Gets or sets raw parsed option values before path conversion and compiler-option assignment.</summary>
    internal OptionOrderedMap<string, object?>? Raw { get; set; }

    /// <summary>Gets the original command-line file-name spellings used for diagnostics.</summary>
    internal string[]? RootFileNamesForDiagnostics { get; set; }

    /// <summary>Gets the parsed compiler options.</summary>
    internal CompilerOptions CompilerOptions => _compilerOptions;

    /// <summary>Gets the rooted, normalized input file names in command-line order.</summary>
    internal RootedFilePath[] FileNames => _fileNames;

    /// <summary>Gets the base directory used to root relative paths.</summary>
    internal RootedDirectoryPath BaseDirectory => _baseDirectory;

    /// <summary>Gets the case sensitivity used by the filesystem.</summary>
    internal CaseSensitivity CaseSensitivity => _caseSensitivity;

    /// <summary>Returns the file-name spelling for the diagnostic at the supplied index.</summary>
    internal string RootFileNameForDiagnostic(int index)
    {
        if (RootFileNamesForDiagnostics is not null && index < RootFileNamesForDiagnostics.Length)
        {
            return RootFileNamesForDiagnostics[index];
        }

        return _fileNames[index].AsString();
    }

    /// <summary>Returns a shallow result copy whose file-name list has been replaced.</summary>
    internal ParsedCommandLine WithFileNames(RootedFilePath[] fileNames)
    {
        return new ParsedCommandLine(_compilerOptions, fileNames, _baseDirectory, _caseSensitivity)
        {
            Errors = Errors,
            Raw = Raw,
            RootFileNamesForDiagnostics = RootFileNamesForDiagnostics,
        };
    }

    /// <summary>Returns the command-line config path when no config source file exists.</summary>
    internal RootedFilePath ConfigFileName() => _compilerOptions.ConfigFilePath;
}
