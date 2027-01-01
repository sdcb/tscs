// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications: runs package-resolution unit assertions and an
// offline Go differential oracle against the real Release Core assembly.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.PackageResolution;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string? requestedUpstream = ParseUpstreamArgument(args);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamRoot = ResolveUpstreamRoot(repositoryRoot, requestedUpstream);
            List<ResolutionCase> cases = ResolutionCases.Create();
            int assertions = RunUnitAssertions(cases);
            int differentialRecords = GoOracleDifferential.Verify(repositoryRoot, upstreamRoot, cases);
            Console.WriteLine(
                $"Verified {assertions} package-resolution assertions and {differentialRecords} Go differential records against TypeScriptCS.Core.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static int RunUnitAssertions(List<ResolutionCase> cases)
    {
        int assertions = 0;
        foreach (ResolutionCase testCase in cases)
        {
            DefaultResolver resolver = CreateResolver(testCase, out MemoryFileSystem fs);
            if (testCase.Operation == "automaticTypeDirectives")
            {
                RootedDirectoryPath baseDirectory = TsPathApi.RootedDirectoryPathFromAbsolute(
                    testCase.BaseDirectory
                    ?? TsPathApi.RootedFilePathFromAbsolute(testCase.ContainingFile).Directory().AsString());
                string[] names = DefaultResolver.GetAutomaticTypeDirectiveNames(
                    resolver.GetResolutionData().CompilerOptions,
                    baseDirectory,
                    fs);
                Assert(
                    names.SequenceEqual(
                        testCase.ExpectedNames ?? Array.Empty<string>(),
                        StringComparer.Ordinal),
                    testCase.Name + ": automatic type directives mismatch: [" +
                    string.Join(", ", names) + "]");
                assertions++;
                continue;
            }

            if (testCase.Operation == "packageScope")
            {
                TypeScriptCS.PackageJson.InfoCacheEntry? scope = resolver.GetPackageScopeForPath(
                    TsPathApi.RootedDirectoryPathFromAbsolute(testCase.TargetDirectory!));
                Assert(
                    testCase.ExpectedScopeExists == true
                        ? scope is not null && scope.Exists()
                        : scope is null || !scope.Exists(),
                    testCase.Name + ": package scope existence mismatch");
                assertions++;
                if (scope is not null && testCase.ExpectedScopeExists == true)
                {
                    Assert(
                        scope.PackageDirectory.AsDirectoryPath().AsString() ==
                        testCase.ExpectedScopeDirectory,
                        testCase.Name + ": package scope directory mismatch");
                    Assert(
                        scope.DirectoryExists == testCase.ExpectedScopeDirectoryExists,
                        testCase.Name + ": package scope DirectoryExists mismatch");
                    Assert(
                        scope.Contents?.Parseable == testCase.ExpectedScopeParseable,
                        testCase.Name + ": package scope Parseable mismatch");
                    Assert(
                        string.Equals(
                            scope.Contents?.Name.Value ?? string.Empty,
                            testCase.ExpectedScopeName,
                            StringComparison.Ordinal),
                        testCase.Name + ": package scope name mismatch");
                    Assert(
                        string.Equals(
                            scope.Contents?.Types.Value ?? string.Empty,
                            testCase.ExpectedScopeTypes,
                            StringComparison.Ordinal),
                        testCase.Name + ": package scope types mismatch");
                    Assert(
                        string.Equals(
                            scope.Contents?.Main.Value ?? string.Empty,
                            testCase.ExpectedScopeMain,
                            StringComparison.Ordinal),
                        testCase.Name + ": package scope main mismatch");
                    assertions += 5;
                }

                continue;
            }

            if (testCase.Operation == "entrypoints")
            {
                TypeScriptCS.PackageJson.InfoCacheEntry? scope = resolver.GetPackageScopeForPath(
                    TsPathApi.RootedDirectoryPathFromAbsolute(testCase.TargetDirectory!));
                Assert(scope is not null && scope.Exists(), testCase.Name + ": package scope missing");
                ResolvedEntrypoint[]? entrypoints = resolver.GetEntrypointsFromPackageJsonInfo(
                    scope!,
                    testCase.ModuleName,
                    testCase.EnableDirectorySearch);
                string[] expectedFiles =
                    testCase.ExpectedEntrypointFiles ?? Array.Empty<string>();
                string[] expectedSpecifiers =
                    testCase.ExpectedEntrypointSpecifiers ?? Array.Empty<string>();
                int[] expectedEndings =
                    testCase.ExpectedEntrypointEndings ?? Array.Empty<int>();
                Assert(
                    entrypoints is not null && entrypoints.Length == expectedFiles.Length,
                    testCase.Name + ": entrypoint count mismatch, got " +
                    (entrypoints?.Length ?? 0));
                ResolvedEntrypoint[] actualEntrypoints = entrypoints!;
                Assert(
                    actualEntrypoints.Select(static entry => entry.ResolvedFileName.AsString())
                        .SequenceEqual(expectedFiles, StringComparer.Ordinal),
                    testCase.Name + ": entrypoint files mismatch: [" +
                    string.Join(", ", actualEntrypoints.Select(static entry => entry.ResolvedFileName.AsString())) +
                    "]");
                Assert(
                    actualEntrypoints.Select(static entry => entry.ModuleSpecifier.AsString())
                        .SequenceEqual(expectedSpecifiers, StringComparer.Ordinal),
                    testCase.Name + ": entrypoint specifiers mismatch: [" +
                    string.Join(", ", actualEntrypoints.Select(static entry => entry.ModuleSpecifier.AsString())) +
                    "]");
                Assert(
                    actualEntrypoints.Select(static entry => (int)entry.Ending)
                        .SequenceEqual(expectedEndings),
                    testCase.Name + ": entrypoint endings mismatch: [" +
                    string.Join(", ", actualEntrypoints.Select(static entry => (int)entry.Ending)) +
                    "]");
                assertions += 4;
                continue;
            }

            ResolvedModule? result = null;
            ResolvedTypeReferenceDirective? directive = null;
            DiagAndArgs[]? diagnostics = null;
            RootedFilePath containingFile =
                TsPathApi.RootedFilePathFromAbsolute(testCase.ContainingFile);
            ModuleKind resolutionMode = ParseResolutionMode(testCase.ResolutionMode);
            switch (testCase.Operation)
            {
                case "module":
                    (ResolvedModule? moduleResult, DiagAndArgs[]? moduleDiagnostics, Exception? error) =
                        resolver.ResolveModuleName(
                            testCase.ModuleName,
                            containingFile,
                            resolutionMode,
                            redirectedReference: null);
                    result = moduleResult;
                    diagnostics = moduleDiagnostics;
                    Assert(error is null, testCase.Name + ": resolution returned an error");
                    break;
                case "typeReference":
                    (directive, diagnostics) = resolver.ResolveTypeReferenceDirective(
                        testCase.ModuleName,
                        containingFile,
                        resolutionMode,
                        redirectedReference: null);
                    break;
                case "packageDirectory":
                    result = resolver.ResolvePackageDirectory(
                        testCase.ModuleName,
                        containingFile,
                        resolutionMode,
                        redirectedReference: null);
                    break;
                case "resolveConfig":
                    result = DefaultResolver.ResolveConfig(
                        testCase.ModuleName,
                        containingFile,
                        fs);
                    break;
                default:
                    throw new InvalidOperationException(
                        testCase.Name + ": unknown operation " + testCase.Operation);
            }

            assertions++;
            string resolvedFile = result?.ResolvedFileName.AsString()
                ?? directive?.ResolvedFileName.AsString()
                ?? string.Empty;
            if (testCase.ExpectedFile is null)
            {
                Assert(
                    resolvedFile.Length == 0,
                    testCase.Name + ": expected unresolved result, got " + resolvedFile);
            }
            else
            {
                Assert(
                    string.Equals(resolvedFile, testCase.ExpectedFile, StringComparison.Ordinal),
                    testCase.Name + ": expected " + testCase.ExpectedFile + ", got " + resolvedFile);
            }

            assertions++;
            if (directive is not null)
            {
                if (testCase.ExpectedPrimary.HasValue)
                {
                    Assert(
                        directive.Primary == testCase.ExpectedPrimary.Value,
                        testCase.Name + ": type directive primary mismatch");
                    assertions++;
                }

                if (testCase.ExpectedExternalLibraryImport.HasValue)
                {
                    Assert(
                        directive.IsExternalLibraryImport ==
                        testCase.ExpectedExternalLibraryImport.Value,
                        testCase.Name + ": type directive external flag mismatch");
                    assertions++;
                }
            }

            if (testCase.ExpectedPackageName is not null)
            {
                PackageId packageId = result?.PackageId ?? directive?.PackageId ?? default;
                Assert(
                    string.Equals(packageId.Name, testCase.ExpectedPackageName, StringComparison.Ordinal),
                    testCase.Name + ": package name mismatch");
                Assert(
                    string.Equals(packageId.Version, testCase.ExpectedPackageVersion, StringComparison.Ordinal),
                    testCase.Name + ": package version mismatch");
                Assert(
                    string.Equals(packageId.SubModuleName, testCase.ExpectedPackageSubModule, StringComparison.Ordinal),
                    testCase.Name + ": package submodule mismatch");
                Assert(
                    string.Equals(packageId.PeerDependencies, testCase.ExpectedPeerDependencies ?? string.Empty, StringComparison.Ordinal),
                    testCase.Name + ": peer dependency identity mismatch");
                assertions += 4;
            }

            if (testCase.Trace)
            {
                Assert(diagnostics is not null && diagnostics.Length > 0, testCase.Name + ": trace missing");
                assertions++;
            }
        }

        assertions += TestAutomaticTypeDirectiveNames();
        assertions += TestTypeReferenceDirective();
        assertions += TestPackageDirectory();
        assertions += TestPackageScope();
        assertions += TestSharedResolutionData();
        assertions += TestResolutionDataCaches();
        return assertions;
    }

    internal static DefaultResolver CreateResolver(
        ResolutionCase testCase,
        out MemoryFileSystem fs)
    {
        fs = new MemoryFileSystem(testCase.Files, testCase.Directories, testCase.RealPaths);
        var options = new CompilerOptions
        {
            ModuleResolution = ParseModuleResolution(testCase.ModuleResolution),
            TraceResolution = testCase.Trace ? Tristate.TSTrue : Tristate.TSUnknown,
            ConfigFilePath = testCase.ConfigFilePath is null
                ? default
                : TsPathApi.RootedFilePathFromAbsolute(testCase.ConfigFilePath),
        };

        if (testCase.TypeRoots is not null)
        {
            options.TypeRoots = testCase.TypeRoots
                .Select(TsPathApi.RootedDirectoryPathFromAbsolute)
                .ToArray();
        }

        if (testCase.RootDirs is not null)
        {
            options.RootDirs = testCase.RootDirs
                .Select(TsPathApi.RootedDirectoryPathFromAbsolute)
                .ToArray();
        }

        if (testCase.Paths is not null)
        {
            var paths = new OrderedMap<string, string[]?>();
            foreach (PathMapping mapping in testCase.Paths)
            {
                paths.Set(mapping.Key, mapping.Values);
            }

            options.Paths = paths;
        }

        if (testCase.PathsBasePath is not null)
        {
            options.PathsBasePath = TsPathApi.RootedDirectoryPathFromAbsolute(testCase.PathsBasePath);
        }

        if (testCase.Types is not null)
        {
            options.Types = (string[])testCase.Types.Clone();
        }

        var resolverOptions = new ResolverOptions
        {
            Host = new MemoryResolutionHost(fs, TsPathApi.RootedFilePathFromAbsolute(testCase.ContainingFile).Directory()),
            CompilerOptions = options,
            TypingsLocation = testCase.TypingsLocation is null
                ? default
                : TsPathApi.RootedDirectoryPathFromAbsolute(testCase.TypingsLocation),
            ProjectName = testCase.ProjectName ?? string.Empty,
        };
        return DefaultResolver.NewResolver(resolverOptions);
    }

    internal static ModuleResolutionKind ParseModuleResolution(string value)
    {
        return value switch
        {
            "Node16" => ModuleResolutionKind.Node16,
            "NodeNext" => ModuleResolutionKind.NodeNext,
            "Bundler" => ModuleResolutionKind.Bundler,
            _ => throw new ArgumentException("unknown module resolution: " + value),
        };
    }

    internal static ModuleKind ParseResolutionMode(string value)
    {
        return value switch
        {
            "ESNext" => ModuleKind.ESNext,
            "CommonJS" => ModuleKind.CommonJS,
            "None" => ModuleKind.None,
            _ => throw new ArgumentException("unknown resolution mode: " + value),
        };
    }

    private static int TestAutomaticTypeDirectiveNames()
    {
        var fs = new MemoryFileSystem(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/node_modules/@types/alpha/package.json"] = "{\"name\":\"@types/alpha\"}",
                ["/project/node_modules/@types/alpha/index.d.ts"] = "export {};",
                ["/project/node_modules/@types/beta/package.json"] = "{\"typings\":null}",
                ["/project/node_modules/@types/beta/index.d.ts"] = "export {};",
                ["/project/node_modules/@types/gamma/package.json"] = "{",
                ["/project/node_modules/@types/gamma/index.d.ts"] = "export {};",
                ["/project/node_modules/@types/.hidden/index.d.ts"] = "export {};",
            });
        var options = new CompilerOptions
        {
            Types = ["first", "*", "alpha"],
        };
        string[] names = DefaultResolver.GetAutomaticTypeDirectiveNames(
            options,
            new RootedDirectoryPath("/project/src"),
            fs);
        Assert(
            names.SequenceEqual(["first", "alpha", "gamma"], StringComparer.Ordinal),
            "automatic type directives did not preserve wildcard position and deduplicate");

        var explicitOptions = new CompilerOptions { Types = ["only"] };
        string[] explicitNames = DefaultResolver.GetAutomaticTypeDirectiveNames(
            explicitOptions,
            new RootedDirectoryPath("/project/src"),
            fs);
        Assert(
            explicitNames.SequenceEqual(["only"], StringComparer.Ordinal),
            "explicit type directives changed");
        return 2;
    }

    private static int TestTypeReferenceDirective()
    {
        var fs = new MemoryFileSystem(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/input.ts"] = "export {};",
                ["/project/node_modules/@types/acme__widget/index.d.ts"] = "export {};",
            });
        var resolver = DefaultResolver.NewResolver(new ResolverOptions
        {
            Host = new MemoryResolutionHost(fs, new RootedDirectoryPath("/project/src")),
            CompilerOptions = new CompilerOptions
            {
                ModuleResolution = ModuleResolutionKind.Node16,
                TypeRoots =
                [
                    new RootedDirectoryPath("/project/node_modules/@types"),
                ],
            },
        });
        (ResolvedTypeReferenceDirective? directive, _) = resolver.ResolveTypeReferenceDirective(
            "@acme/widget",
            new RootedFilePath("/project/src/input.ts"),
            ModuleKind.CommonJS,
            redirectedReference: null);
        Assert(directive is not null && directive.IsResolved(), "type reference directive was not resolved");
        Assert(directive!.Primary, "type root directive should be primary");
        Assert(
            directive.ResolvedFileName.AsString() == "/project/node_modules/@types/acme__widget/index.d.ts",
            "scoped type reference directive path mismatch");
        Assert(directive.IsExternalLibraryImport, "type reference directive should be external");
        return 3;
    }

    private static int TestPackageDirectory()
    {
        ResolutionCase testCase = ResolutionCases.Create()[0];
        DefaultResolver resolver = CreateResolver(testCase, out _);
        ResolvedModule? result = resolver.ResolvePackageDirectory(
            "foo",
            new RootedFilePath("/project/input.ts"),
            ModuleKind.ESNext,
            redirectedReference: null);
        Assert(result is not null, "package directory lookup returned null");
        Assert(
            result!.ResolvedFileName.AsString() == "/project/node_modules/foo",
            "package directory path mismatch: " + result.ResolvedFileName);
        return 2;
    }

    private static int TestPackageScope()
    {
        ResolutionCase testCase = ResolutionCases.Create()[0];
        DefaultResolver resolver = CreateResolver(testCase, out _);
        TypeScriptCS.PackageJson.InfoCacheEntry? scope =
            resolver.GetPackageScopeForPath(new RootedDirectoryPath("/project/node_modules/foo/custom"));
        Assert(scope is not null && scope.Exists(), "package scope lookup failed");
        Assert(
            scope!.PackageDirectory.AsDirectoryPath().AsString() == "/project/node_modules/foo",
            "nearest package scope mismatch");
        return 2;
    }

    private static int TestSharedResolutionData()
    {
        var fs = new MemoryFileSystem(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/shared/index.d.ts"] = "export {};",
            });
        var host = new MemoryResolutionHost(fs, new RootedDirectoryPath("/project"));
        var data = new ResolutionData(new CompilerOptions
        {
            ModuleResolution = ModuleResolutionKind.Node16,
        });
        DefaultResolver first = data.NewResolver(host);
        DefaultResolver second = data.NewResolver(host);
        Assert(ReferenceEquals(first.GetResolutionData(), data), "first resolver did not retain resolution data");
        Assert(ReferenceEquals(second.GetResolutionData(), data), "second resolver did not share resolution data");
        (ResolvedModule? result, _, _) = first.ResolveModuleName(
            "shared",
            new RootedFilePath("/project/input.ts"),
            ModuleKind.CommonJS,
            redirectedReference: null);
        Assert(
            result is not null &&
            result.ResolvedFileName.AsString() == "/project/node_modules/shared/index.d.ts",
            "shared resolution data resolver failed to resolve package entry");
        return 3;
    }

    private static int TestResolutionDataCaches()
    {
        var oldFs = new MemoryFileSystem(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/src/node_modules/pkg/package.json"] =
                    "{\"name\":\"pkg\",\"types\":\"index.d.ts\"}",
                ["/src/node_modules/pkg/index.d.ts"] = "export const value: number;",
            });
        var newFs = new MemoryFileSystem(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/src/node_modules/pkg/package.json"] =
                    "{\"name\":\"pkg\",\"types\":\"index.d.ts\"}",
                ["/src/node_modules/pkg/index.d.ts"] = "export const value: number;",
                ["/new/package.json"] = "{\"name\":\"new\"}",
                ["/missing-first/package.json"] = "{\"name\":\"missing-first\"}",
            });
        var oldHost = new MemoryResolutionHost(oldFs, new RootedDirectoryPath("/"));
        var newHost = new MemoryResolutionHost(newFs, new RootedDirectoryPath("/"));
        DefaultResolver resolver = DefaultResolver.NewResolver(new ResolverOptions
        {
            Host = oldHost,
            CompilerOptions = new CompilerOptions
            {
                ModuleResolution = ModuleResolutionKind.NodeNext,
            },
        });

        (ResolvedModule? resolved, _, _) = resolver.ResolveModuleName(
            "pkg",
            new RootedFilePath("/src/index.ts"),
            ModuleKind.CommonJS,
            redirectedReference: null);
        Assert(resolved is not null && resolved.IsResolved(), "cache fixture package failed");
        (ResolvedModule? cached, _, _) = resolver.ResolveModuleName(
            "pkg",
            new RootedFilePath("/src/index.ts"),
            ModuleKind.CommonJS,
            redirectedReference: null);
        Assert(ReferenceEquals(cached, resolved), "module resolution cache did not retain result identity");

        (ResolvedTypeReferenceDirective? missingDirective, _) =
            resolver.ResolveTypeReferenceDirective(
                "missing",
                new RootedFilePath("/src/index.ts"),
                ModuleKind.CommonJS,
                redirectedReference: null);
        Assert(
            missingDirective is not null && !missingDirective.IsResolved(),
            "fresh missing directive unexpectedly resolved");

        var pathMappings = new OrderedMap<string, string[]?>();
        pathMappings.Set("alias/*", ["./*"]);
        var pathOptions = new CompilerOptions { Paths = pathMappings };
        ParsedPatterns parsedPatterns = resolver.GetParsedPatternsForPaths(pathOptions);
        Assert(
            ReferenceEquals(parsedPatterns, resolver.GetParsedPatternsForPaths(pathOptions)),
            "parsed patterns cache identity changed");

        ResolutionData data = resolver.GetResolutionData();
        DefaultResolver rebound = data.NewResolver(oldHost);
        DefaultResolver clone = data.Clone().NewResolver(newHost);
        Assert(
            !ReferenceEquals(parsedPatterns, clone.GetParsedPatternsForPaths(pathOptions)),
            "clone unexpectedly shared mutable pattern cache state");

        TypeScriptCS.PackageJson.InfoCacheEntry? originalScope =
            resolver.GetPackageScopeForPath(new RootedDirectoryPath("/src/node_modules/pkg"));
        TypeScriptCS.PackageJson.InfoCacheEntry? clonedScope =
            clone.GetPackageScopeForPath(new RootedDirectoryPath("/src/node_modules/pkg"));
        Assert(
            originalScope is not null &&
            clonedScope is not null &&
            originalScope.PackageDirectory == clonedScope.PackageDirectory &&
            originalScope.Exists() == clonedScope.Exists(),
            "cloned package cache lost existing scope");
        Assert(
            clone.GetPackageScopeForPath(new RootedDirectoryPath("/new"))?.Exists() == true,
            "clone did not see package added on its host");
        Assert(
            resolver.GetPackageScopeForPath(new RootedDirectoryPath("/new")) is null,
            "original resolver unexpectedly saw package from another host");
        Assert(
            resolver.GetPackageScopeForPath(new RootedDirectoryPath("/missing-first")) is null,
            "original resolver expected missing cache scope to be absent");
        Assert(
            clone.GetPackageScopeForPath(new RootedDirectoryPath("/missing-first"))?.Exists() == true,
            "clone cache was polluted by original resolver");

        oldFs.WriteFile(
            new RootedFilePath("/src/node_modules/@types/missing/index.d.ts"),
            "export {};");
        (ResolvedTypeReferenceDirective? stillCached, _) =
            resolver.ResolveTypeReferenceDirective(
                "missing",
                new RootedFilePath("/src/index.ts"),
                ModuleKind.CommonJS,
                redirectedReference: null);
        Assert(
            stillCached is not null && !stillCached.IsResolved(),
            "type reference cache did not retain negative result");
        (ResolvedTypeReferenceDirective? reboundDirective, _) =
            rebound.ResolveTypeReferenceDirective(
                "missing",
                new RootedFilePath("/src/index.ts"),
                ModuleKind.CommonJS,
                redirectedReference: null);
        Assert(
            reboundDirective is not null && reboundDirective.IsResolved(),
            "rebound resolver did not have an independent type reference cache");
        return 12;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: PackageResolutionVerifier [--upstream <tsc-root>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "packageresolution")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamRoot(string repositoryRoot, string? requested)
    {
        string? configured = requested;
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        }

        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc");
        }

        return Path.GetFullPath(configured);
    }
}

internal sealed class MemoryResolutionHost : ResolutionHost
{
    private readonly FS _fs;
    private readonly RootedDirectoryPath _currentDirectory;

    internal MemoryResolutionHost(FS fs, RootedDirectoryPath currentDirectory)
    {
        _fs = fs;
        _currentDirectory = currentDirectory;
    }

    public FS FS() => _fs;

    public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
}
