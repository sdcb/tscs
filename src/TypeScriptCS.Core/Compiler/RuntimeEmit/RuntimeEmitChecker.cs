// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{program.go,emitHost.go} and
// .reference/TypeScript/tsc/internal/checker/emitresolver.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: creates the real bound checker and enum resolver
// over source files already parsed by the in-memory emit host.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using CheckerClass = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;

namespace TypeScriptCS.Compiler.RuntimeEmit;

/// <summary>Owns the checker-backed enum resolver for one in-memory emit host.</summary>
internal sealed class RuntimeEmitChecker
{
    private readonly CheckerClass _checker;

    private RuntimeEmitChecker(CheckerClass checker)
    {
        _checker = checker;
    }

    /// <summary>Gets the production checker backed by the exact emitter source nodes.</summary>
    internal CheckerClass Checker => _checker;

    /// <summary>Gets the checker adapter consumed by the runtime syntax transformer.</summary>
    internal CheckerEnumResolver EnumResolver => _checker.EnumResolver;

    /// <summary>
    /// Builds a minimal single-checker Program view over source files already
    /// parsed by the emit host. Upstream Program.Emit similarly obtains its
    /// emit resolver from the Program's cached checker without reparsing.
    /// </summary>
    internal static RuntimeEmitChecker Create(
        IReadOnlyList<SourceFile> sourceFiles,
        CompilerOptions options,
        RootedDirectoryPath baseDirectory,
        CaseSensitivity caseSensitivity)
    {
        ArgumentNullException.ThrowIfNull(sourceFiles);
        ArgumentNullException.ThrowIfNull(options);
        if (sourceFiles.Count == 0)
        {
            throw new ArgumentException("At least one source file is required.", nameof(sourceFiles));
        }

        var nodes = new ProgramGraphNode[sourceFiles.Count];
        var rootFiles = new RootedFilePath[sourceFiles.Count];
        var filesByPath = new Dictionary<PathKey, ProgramGraphNode>(sourceFiles.Count);
        for (int index = 0; index < sourceFiles.Count; index++)
        {
            SourceFile sourceFile = sourceFiles[index];
            PathKey path = caseSensitivity.PathKey(new RootedPath(sourceFile.FileName.AsString()));
            var node = new ProgramGraphNode
            {
                FileName = sourceFile.FileName,
                PathKey = path,
                SourceFile = sourceFile,
                IsLibFile = false,
                IsDefaultLib = false,
                LibIndex = null,
                ProgramIndex = index,
                LowestDepth = 0,
                Edges = Array.Empty<ProgramGraphEdge>(),
            };
            nodes[index] = node;
            rootFiles[index] = sourceFile.FileName;
            filesByPath.Add(path, node);
        }

        var typeAcquisition = new TypeAcquisition();
        var parsedConfig = new ParsedTsConfigResult
        {
            CompilerOptions = options,
            TypeAcquisition = typeAcquisition,
            Raw = new OrderedMap<string, object?>(),
            Errors = Array.Empty<Diagnostic>(),
            BaseDirectory = baseDirectory,
            CaseSensitivity = caseSensitivity,
        };
        ConfigFileSpecs configFileSpecs = ConfigFileSpecs.CreateFromParsedConfig(parsedConfig, out _);
        var commandLine = new ParsedProjectCommandLine(
            new ParsedOptions
            {
                CompilerOptions = options,
                TypeAcquisition = typeAcquisition,
                FileNames = rootFiles,
                ProjectReferences = Array.Empty<ProjectReference>(),
            },
            configFileSpecs,
            baseDirectory,
            caseSensitivity,
            rootFiles.Length)
        {
            Errors = Array.Empty<Diagnostic>(),
        };

        var graph = new ProgramGraph(
            commandLine,
            caseSensitivity,
            defaultLibraryPath: default,
            files: nodes,
            rootFiles: nodes,
            libraryFiles: Array.Empty<ProgramGraphNode>(),
            rootEdges: Array.Empty<ProgramGraphEdge>(),
            libraryRootEdges: Array.Empty<ProgramGraphEdge>(),
            automaticTypeDirectiveEdges: Array.Empty<ProgramGraphEdge>(),
            filesByPath: filesByPath,
            resolvedModules: new Dictionary<PathKey, ModeAwareCache<ResolvedModule>>(),
            typeResolutions: new Dictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>>(),
            missingFiles: new HashSet<PathKey>(),
            redirectTargets: new Dictionary<PathKey, RootedFilePath[]>(),
            duplicateFileSpellings: Array.Empty<KeyValuePair<RootedFilePath, RootedFilePath>>(),
            configFileParsingDiagnostics: Array.Empty<Diagnostic>(),
            processingDiagnostics: Array.Empty<Diagnostic>(),
            moduleResolutionError: null,
            cycles: Array.Empty<ProgramGraphCycle>(),
            dependencyOrder: nodes,
            projectReferenceMapper: null,
            projectReferenceDiagnostics: Array.Empty<Diagnostic>());
        var program = new CheckerProgram(graph);
        return new RuntimeEmitChecker(program.GetTypeChecker());
    }
}
