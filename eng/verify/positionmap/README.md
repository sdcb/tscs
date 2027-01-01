# Position map verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
tsc/internal/ast/positionmap.go, positionmap_test.go, and parseoptions.go.

This verifier links PositionMap.cs and ParseOptions.cs from the real Core project. It checks the
six upstream position map test scenarios, UTF-8/UTF-16 boundary and lone-surrogate behavior,
round trips at every UTF-16 offset, and the standalone ExternalModuleIndicatorOptions value type.
It then copies the upstream Go sources into a unique temporary module and runs:

- the original upstream TestPositionMap Go tests with no source modifications;
- a Go oracle that reports both conversion directions for every offset in a mixed corpus,
  including negative, interior, and beyond-end offsets.

The temporary Go module, build caches, and generated binaries are disposable and ignored by Git.
The upstream source tree is only read and is never modified.

From the repository root, verify the real main project first:

    dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false

Then build and run the standalone verifier:

    dotnet build eng/verify/positionmap/PositionMapVerify.csproj -c Release -m:1 -nr:false
    dotnet eng/verify/positionmap/bin/Release/net11.0/PositionMapVerify.dll --upstream ../upstream/tsc/internal

When using the ignored reference layout, pass:

    --upstream .reference/TypeScript/tsc/internal

The Go oracle runs with GOPROXY=off, GOSUMDB=off, GOWORK=off, and GOTOOLCHAIN=local, so it
does not access the network. It uses only the standard library in the local Go installation.

The remaining SourceFileParseOptions and external-module detection functions are deferred because
they depend on RootedFilePath, PathKey, CompilerOptions, SourceFileMetaData,
GetImpliedNodeFormatForEmitWorker, and SourceFile, which are not yet present in Core.
