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
            (ResolvedModule? result, DiagAndArgs[]? diagnostics, Exception? error) =
                resolver.ResolveModuleName(
                    testCase.ModuleName,
                    TsPathApi.RootedFilePathFromAbsolute(testCase.ContainingFile),
                    ParseResolutionMode(testCase.ResolutionMode),
                    redirectedReference: null);
            Assert(error is null, testCase.Name + ": resolution returned an error");
            assertions++;

            if (testCase.ExpectedFile is null)
            {
                Assert(
                    result is null || result.ResolvedFileName.Value.Length == 0,
                    testCase.Name + ": expected unresolved result, got " + result?.ResolvedFileName);
            }
            else
            {
                Assert(
                    result is not null && result.ResolvedFileName.Value.Length != 0,
                    testCase.Name + ": expected a resolved module");
                Assert(
                    string.Equals(
                        result!.ResolvedFileName.AsString(),
                        testCase.ExpectedFile,
                        StringComparison.Ordinal),
                    testCase.Name + ": expected " + testCase.ExpectedFile +
                    ", got " + result.ResolvedFileName);
            }

            assertions++;
            if (testCase.ExpectedPackageName is not null)
            {
                Assert(result is not null, testCase.Name + ": package id result missing");
                Assert(
                    string.Equals(result!.PackageId.Name, testCase.ExpectedPackageName, StringComparison.Ordinal),
                    testCase.Name + ": package name mismatch");
                Assert(
                    string.Equals(result.PackageId.Version, testCase.ExpectedPackageVersion, StringComparison.Ordinal),
                    testCase.Name + ": package version mismatch");
                Assert(
                    string.Equals(result.PackageId.SubModuleName, testCase.ExpectedPackageSubModule, StringComparison.Ordinal),
                    testCase.Name + ": package submodule mismatch");
                Assert(
                    string.Equals(result.PackageId.PeerDependencies, testCase.ExpectedPeerDependencies ?? string.Empty, StringComparison.Ordinal),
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
        return assertions;
    }

    internal static DefaultResolver CreateResolver(
        ResolutionCase testCase,
        out MemoryFileSystem fs)
    {
        fs = new MemoryFileSystem(testCase.Files, testCase.Directories);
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
