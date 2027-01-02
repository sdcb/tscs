// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{program.go,emitHost.go} and .reference/TypeScript/tsc/internal/outputpaths/commonsourcedirectory.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: added a deterministic in-memory emit host with
// program-compatible common-source-directory and output retention behavior.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.RuntimeEmit;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Stores emitted JavaScript in memory for an already parsed set of source files.</summary>
internal sealed class InMemoryEmitHost : EmitHost
{
    private readonly SourceFile[] _sourceFiles;
    private readonly RootedDirectoryPath _configuredCommonSourceDirectory;
    private readonly HashSet<RootedFilePath> _blockedFiles;
    private readonly HashSet<SourceFile> _externalLibraryFiles;
    private readonly HashSet<PathKey> _projectReferences;
    private readonly Dictionary<PathKey, string> _outputs = new();
    private readonly List<RootedFilePath> _writtenFiles = [];
    private RootedDirectoryPath _commonSourceDirectory;
    private bool _commonSourceDirectoryComputed;
    private RuntimeEmitChecker? _runtimeEmitChecker;

    /// <summary>Initializes an in-memory host around parsed source files.</summary>
    internal InMemoryEmitHost(
        CompilerOptions options,
        IReadOnlyList<SourceFile> sourceFiles,
        RootedDirectoryPath baseDirectory,
        CaseSensitivity caseSensitivity,
        RootedDirectoryPath commonSourceDirectory = default,
        IEnumerable<RootedFilePath>? blockedFiles = null,
        IEnumerable<SourceFile>? externalLibraryFiles = null,
        IEnumerable<PathKey>? projectReferences = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(sourceFiles);
        Options = options;
        _sourceFiles = sourceFiles.ToArray();
        BaseDirectory = baseDirectory;
        CaseSensitivity = caseSensitivity;
        _configuredCommonSourceDirectory = commonSourceDirectory;
        _blockedFiles = blockedFiles is null
            ? []
            : new HashSet<RootedFilePath>(blockedFiles);
        _externalLibraryFiles = externalLibraryFiles is null
            ? new HashSet<SourceFile>(ReferenceEqualityComparer.Instance)
            : new HashSet<SourceFile>(externalLibraryFiles, ReferenceEqualityComparer.Instance);
        _projectReferences = projectReferences is null
            ? []
            : new HashSet<PathKey>(projectReferences);
    }

    /// <summary>Gets the effective compiler options for this emit.</summary>
    public CompilerOptions Options { get; }

    /// <summary>Gets source files in caller-provided program order.</summary>
    public IReadOnlyList<SourceFile> SourceFiles => _sourceFiles;

    /// <summary>Gets the path comparison policy used for output path calculations.</summary>
    public CaseSensitivity CaseSensitivity { get; }

    /// <summary>Gets the rooted base directory for the program.</summary>
    public RootedDirectoryPath BaseDirectory { get; }

    /// <summary>Gets the computed common directory of emit-eligible non-declaration files.</summary>
    public RootedDirectoryPath CommonSourceDirectory
    {
        get
        {
            if (!_commonSourceDirectoryComputed)
            {
                _commonSourceDirectory = ComputeCommonSourceDirectory();
                _commonSourceDirectoryComputed = true;
            }

            return _commonSourceDirectory;
        }
    }

    /// <summary>Returns whether writing the specified output path is blocked.</summary>
    public bool IsEmitBlocked(RootedFilePath file) => _blockedFiles.Contains(file);

    /// <summary>Returns whether the source file comes from an external library.</summary>
    public bool IsSourceFileFromExternalLibrary(SourceFile file) => _externalLibraryFiles.Contains(file);

    /// <summary>Returns whether the source path belongs to a referenced project.</summary>
    public bool HasProjectReference(PathKey sourcePath) => _projectReferences.Contains(sourcePath);

    /// <summary>Returns the module format used for emitted JavaScript.</summary>
    public ModuleKind GetEmitModuleFormatOfFile(SourceFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ModuleKind implied = AstTools.GetImpliedNodeFormatForEmitWorker(
            file.FileName,
            Options.GetEmitModuleKind(),
            default);
        return implied != ModuleKind.None ? implied : Options.GetEmitModuleKind();
    }

    /// <summary>Lazily creates the checker-backed enum resolver over the parsed source files.</summary>
    public CheckerEnumResolver GetCheckerEnumResolver()
    {
        _runtimeEmitChecker ??= RuntimeEmitChecker.Create(
            _sourceFiles,
            Options,
            BaseDirectory,
            CaseSensitivity);
        return _runtimeEmitChecker.EnumResolver;
    }

    /// <summary>Stores one emitted output in memory and returns null on success.</summary>
    public Exception? WriteFile(RootedFilePath file, string text)
    {
        _outputs[CaseSensitivity.PathKey(file.AsPath())] = text;
        _writtenFiles.Add(file);
        return null;
    }

    /// <summary>Returns whether an output path was written by this host.</summary>
    internal bool TryGetOutput(RootedFilePath file, out string text)
    {
        return _outputs.TryGetValue(CaseSensitivity.PathKey(file.AsPath()), out text!);
    }

    /// <summary>Gets output paths in the exact order the host write method received them.</summary>
    internal IReadOnlyList<RootedFilePath> WrittenFiles => _writtenFiles;

    private RootedDirectoryPath ComputeCommonSourceDirectory()
    {
        if (_configuredCommonSourceDirectory.Value.Length != 0)
        {
            return _configuredCommonSourceDirectory;
        }

        if (Options.RootDir.Value.Length != 0)
        {
            return Options.RootDir;
        }

        if (Options.ConfigFilePath.Value.Length != 0)
        {
            return Options.ConfigFilePath.Directory();
        }

        var fileNames = new List<RootedFilePath>(_sourceFiles.Length);
        foreach (SourceFile file in _sourceFiles)
        {
            if (file.IsDeclarationFile ||
                file.ContentMapper().Length != 0 ||
                _externalLibraryFiles.Contains(file) ||
                _projectReferences.Contains(file.PathKey) ||
                (Options.NoEmitForJsFiles.IsTrue() && AstTools.IsSourceFileJS(file)))
            {
                continue;
            }

            fileNames.Add(file.FileName);
        }

        return fileNames.Count == 0
            ? BaseDirectory
            : CaseSensitivity.CommonDirectoryOfFiles(fileNames);
    }
}
