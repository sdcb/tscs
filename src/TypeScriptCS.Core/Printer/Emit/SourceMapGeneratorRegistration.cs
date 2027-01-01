// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/sourcemap/{source.go,generator.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: completes Generator source registration for printer source-map emission.

using TypeScriptCS.TsPath;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.SourceMap;

internal sealed partial class Generator
{
    private CaseSensitivity _caseSensitivity;
    private RootedDirectoryPath _sourcesDirectoryPath;
    private readonly List<string> _rawSources = [];
    private Dictionary<string, SourceIndex>? _sourceToSourceIndexMap;

    internal Generator(
        string file,
        string sourceRoot,
        RootedDirectoryPath sourcesDirectoryPath,
        CaseSensitivity caseSensitivity)
    {
        _file = file;
        _sourceRoot = sourceRoot;
        _sourcesDirectoryPath = sourcesDirectoryPath;
        _caseSensitivity = caseSensitivity;
    }

    internal static Generator NewGenerator(
        string file,
        string sourceRoot,
        RootedDirectoryPath sourcesDirectoryPath,
        CaseSensitivity caseSensitivity)
    {
        return new Generator(file, sourceRoot, sourcesDirectoryPath, caseSensitivity);
    }

    internal List<string> Sources()
    {
        return _rawSources;
    }

    internal SourceIndex AddSource(RootedFilePath fileName)
    {
        string source = TsPathHelpers.GetRelativePathToDirectoryOrUrl(
            _sourcesDirectoryPath.AsString(),
            fileName.AsString(),
            isAbsolutePathAnUrl: true,
            _caseSensitivity);
        _sourceToSourceIndexMap ??= new Dictionary<string, SourceIndex>(StringComparer.Ordinal);
        if (!_sourceToSourceIndexMap.TryGetValue(source, out SourceIndex sourceIndex))
        {
            sourceIndex = new SourceIndex(_sources.Count);
            _sources.Add(source);
            _rawSources.Add(fileName.AsString());
            _sourceToSourceIndexMap[source] = sourceIndex;
        }

        return sourceIndex;
    }
}
