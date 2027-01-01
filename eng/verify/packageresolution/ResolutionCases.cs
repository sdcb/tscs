// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications: shared C#/Go package-resolution corpus covering
// entry fields, scoped packages, conditions, patterns, and path fallbacks.

namespace TypeScriptCS.Verify.PackageResolution;

internal readonly record struct PathMapping(string Key, string[] Values);

internal sealed class ResolutionCase
{
    internal required string Name { get; init; }
    internal string Operation { get; init; } = "module";
    internal required string ModuleName { get; init; }
    internal required string ContainingFile { get; init; }
    internal required string ResolutionMode { get; init; }
    internal required string ModuleResolution { get; init; }
    internal Dictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);
    internal string[]? Directories { get; init; }
    internal string? ExpectedFile { get; init; }
    internal string? ExpectedPackageName { get; init; }
    internal string? ExpectedPackageVersion { get; init; }
    internal string? ExpectedPackageSubModule { get; init; }
    internal string? ExpectedPeerDependencies { get; init; }
    internal string[]? TypeRoots { get; init; }
    internal string[]? RootDirs { get; init; }
    internal PathMapping[]? Paths { get; init; }
    internal string? PathsBasePath { get; init; }
    internal string? ConfigFilePath { get; init; }
    internal string? TypingsLocation { get; init; }
    internal string? ProjectName { get; init; }
    internal string[]? Types { get; init; }
    internal string? BaseDirectory { get; init; }
    internal string? TargetDirectory { get; init; }
    internal string[]? ExpectedNames { get; init; }
    internal bool? ExpectedPrimary { get; init; }
    internal bool? ExpectedExternalLibraryImport { get; init; }
    internal string? ExpectedScopeDirectory { get; init; }
    internal bool? ExpectedScopeExists { get; init; }
    internal bool? ExpectedScopeDirectoryExists { get; init; }
    internal bool? ExpectedScopeParseable { get; init; }
    internal string? ExpectedScopeName { get; init; }
    internal string? ExpectedScopeTypes { get; init; }
    internal string? ExpectedScopeMain { get; init; }
    internal bool EnableDirectorySearch { get; init; }
    internal Dictionary<string, string>? RealPaths { get; init; }
    internal string[]? ExpectedEntrypointFiles { get; init; }
    internal string[]? ExpectedEntrypointSpecifiers { get; init; }
    internal int[]? ExpectedEntrypointEndings { get; init; }
    internal bool Trace { get; init; } = true;
}

internal static class ResolutionCases
{
    internal static List<ResolutionCase> Create()
    {
        var cases = new List<ResolutionCase>();

        cases.Add(new ResolutionCase
        {
            Name = "typings-priority-and-peer-package-id",
            ModuleName = "foo",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/foo/custom/foo.d.ts",
            ExpectedPackageName = "foo",
            ExpectedPackageVersion = "1.2.3",
            ExpectedPackageSubModule = "custom/foo.d.ts",
            ExpectedPeerDependencies = "+peer-a@1.0.0+peer-b@2.0.0",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/foo/package.json"] =
                    "{\"name\":\"foo\",\"version\":\"1.2.3\",\"main\":\"dist/index.js\"," +
                    "\"types\":\"types/index.d.ts\",\"typings\":\"custom/foo.d.ts\"," +
                    "\"peerDependencies\":{\"peer-b\":\"2.0.0\",\"peer-a\":\"1.0.0\"}}",
                ["/project/node_modules/foo/custom/foo.d.ts"] = "export {};",
                ["/project/node_modules/foo/types/index.d.ts"] = "export {};",
                ["/project/node_modules/foo/dist/index.js"] = "export {};",
                ["/project/node_modules/peer-a/package.json"] =
                    "{\"name\":\"peer-a\",\"version\":\"1.0.0\"}",
                ["/project/node_modules/peer-b/package.json"] =
                    "{\"name\":\"peer-b\",\"version\":\"2.0.0\"}",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "types-before-main",
            ModuleName = "foo-types",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/foo-types/types.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/foo-types/package.json"] =
                    "{\"main\":\"main.js\",\"types\":\"types.d.ts\"}",
                ["/project/node_modules/foo-types/main.ts"] = "export {};",
                ["/project/node_modules/foo-types/types.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "main-js-rewrites-to-ts",
            ModuleName = "main-rewrite",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/main-rewrite/main.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/main-rewrite/package.json"] =
                    "{\"main\":\"main.js\"}",
                ["/project/node_modules/main-rewrite/main.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "types-package-before-javascript-package",
            ModuleName = "bar",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "Node16",
            ExpectedFile = "/project/node_modules/@types/bar/index.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/bar/index.js"] = "export {};",
                ["/project/node_modules/@types/bar/index.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "implementation-typescript-before-types-package",
            ModuleName = "baz",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "Node16",
            ExpectedFile = "/project/node_modules/baz/index.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/baz/index.ts"] = "export {};",
                ["/project/node_modules/@types/baz/index.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "scoped-types-package-mangling",
            ModuleName = "@acme/widget",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "Node16",
            ExpectedFile = "/project/node_modules/@types/acme__widget/index.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/@types/acme__widget/index.d.ts"] = "export {};",
            },
        });

        cases.Add(ConditionalExportsCase("exports-import-types", "ESNext", "/project/node_modules/@acme/dual/esm.d.ts"));
        cases.Add(ConditionalExportsCase("exports-require-types", "CommonJS", "/project/node_modules/@acme/dual/cjs.d.ts"));

        cases.Add(new ResolutionCase
        {
            Name = "exports-pattern-specificity",
            ModuleName = "pat/foo/bar",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/pat/foo/bar.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/pat/package.json"] =
                    "{\"exports\":{\".\":\"./index.d.ts\",\"./*\":\"./src/*.js\",\"./foo/*\":\"./foo/*.js\"}}",
                ["/project/node_modules/pat/index.d.ts"] = "export {};",
                ["/project/node_modules/pat/src/foo/bar.ts"] = "export {};",
                ["/project/node_modules/pat/foo/bar.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "exports-pattern-trailer",
            ModuleName = "trail/feature.js",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/trail/dist/feature.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/trail/package.json"] =
                    "{\"exports\":{\".\":\"./index.d.ts\",\"./*.js\":\"./dist/*.js\"}}",
                ["/project/node_modules/trail/index.d.ts"] = "export {};",
                ["/project/node_modules/trail/dist/feature.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "exports-array-fallback",
            ModuleName = "fallback-export",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/fallback-export/real.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/fallback-export/package.json"] =
                    "{\"exports\":[\"./missing.js\",\"./real.ts\"]}",
                ["/project/node_modules/fallback-export/real.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "exports-null-does-not-block-main",
            ModuleName = "nulled",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/nulled/main.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/nulled/package.json"] =
                    "{\"exports\":null,\"main\":\"main.js\"}",
                ["/project/node_modules/nulled/main.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "types-versions-subpath-redirect",
            ModuleName = "tv/sub/foo",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/tv/types/foo.d.ts",
            ExpectedPackageName = "tv",
            ExpectedPackageVersion = "1.0.0",
            ExpectedPackageSubModule = "types/foo.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/tv/package.json"] =
                    "{\"name\":\"tv\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"," +
                    "\"typesVersions\":{\"*\":{\"sub/*\":[\"types/*\"]}}}",
                ["/project/node_modules/tv/index.d.ts"] = "export {};",
                ["/project/node_modules/tv/types/foo.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "type-roots-fallback",
            ModuleName = "custom",
            ContainingFile = "/project/src/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            TypeRoots = ["/project/typings"],
            ExpectedFile = "/project/typings/custom/index.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/input.ts"] = "export {};",
                ["/project/typings/custom/index.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "paths-mapping",
            ModuleName = "@lib/tool",
            ContainingFile = "/project/src/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            Paths = [new PathMapping("@lib/*", ["src/lib/*"])],
            PathsBasePath = "/project",
            ExpectedFile = "/project/src/lib/tool.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/input.ts"] = "export {};",
                ["/project/src/lib/tool.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "root-dirs-second-entry",
            ModuleName = "./peer",
            ContainingFile = "/project/src/sub/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            RootDirs = ["/project/src", "/project/generated"],
            ExpectedFile = "/project/generated/sub/peer.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/sub/input.ts"] = "export {};",
                ["/project/generated/sub/peer.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "imports-relative-pattern",
            ModuleName = "#internal/util",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/src/util.ts",
            Files = WithFiles(ImportsProjectFiles(),
                ("/project/src/util.ts", "export {};")),
        });

        cases.Add(new ResolutionCase
        {
            Name = "imports-external-package-target",
            ModuleName = "#dep",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/dep/index.d.ts",
            ExpectedPackageName = "dep",
            ExpectedPackageVersion = "3.0.0",
            ExpectedPackageSubModule = "index.d.ts",
            Files = WithFiles(ImportsProjectFiles(),
                ("/project/node_modules/dep/package.json",
                    "{\"name\":\"dep\",\"version\":\"3.0.0\",\"types\":\"index.d.ts\"}"),
                ("/project/node_modules/dep/index.d.ts", "export {};")),
        });

        cases.Add(ImportsConditionCase("imports-condition-import", "ESNext", "/project/src/esm.ts"));
        cases.Add(ImportsConditionCase("imports-condition-require", "CommonJS", "/project/src/cjs.ts"));

        cases.Add(new ResolutionCase
        {
            Name = "imports-null-blocks",
            ModuleName = "#blocked",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = null,
            Files = ImportsProjectFiles(),
        });

        cases.Add(SelfNameCase());

        cases.Add(new ResolutionCase
        {
            Name = "node16-imports-root-disabled",
            ModuleName = "#/root",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "Node16",
            ExpectedFile = null,
            Files = WithFiles(ImportsProjectFiles(), ("/project/src/root.ts", "export {};")),
        });

        cases.Add(new ResolutionCase
        {
            Name = "node-modules-ancestor-result",
            ModuleName = "higher",
            ContainingFile = "/project/src/deep/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "Node16",
            ExpectedFile = "/node_modules/higher/index.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/deep/input.ts"] = "export {};",
                ["/node_modules/higher/index.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "scoped-package-types-null-falls-back",
            ModuleName = "@acme/plain",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/@acme/plain/lib/index.d.ts",
            ExpectedPackageName = "@acme/plain",
            ExpectedPackageVersion = "2.1.0",
            ExpectedPackageSubModule = "lib/index.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/@acme/plain/package.json"] =
                    "{\"name\":\"@acme/plain\",\"version\":\"2.1.0\",\"typings\":null," +
                    "\"types\":\"lib/index.d.ts\"}",
                ["/project/node_modules/@acme/plain/lib/index.d.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "root-exports-beats-nested-package-json",
            ModuleName = "outer/sub",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/outer/dist/sub.ts",
            ExpectedPackageName = "outer",
            ExpectedPackageVersion = "1.0.0",
            ExpectedPackageSubModule = "dist/sub.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/outer/package.json"] =
                    "{\"name\":\"outer\",\"version\":\"1.0.0\",\"exports\":{\"./sub\":\"./dist/sub.ts\"}}",
                ["/project/node_modules/outer/dist/sub.ts"] = "export {};",
                ["/project/node_modules/outer/sub/package.json"] =
                    "{\"main\":\"local.ts\"}",
                ["/project/node_modules/outer/sub/local.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "versioned-types-condition",
            ModuleName = "vers",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/node_modules/vers/matched.d.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/vers/package.json"] =
                    "{\"exports\":{\".\":{\"types@>=7.0.0 <8\":\"./matched.d.ts\"," +
                    "\"types\":\"./ordinary.d.ts\",\"default\":\"./default.js\"}}}",
                ["/project/node_modules/vers/matched.d.ts"] = "export {};",
                ["/project/node_modules/vers/ordinary.d.ts"] = "export {};",
                ["/project/node_modules/vers/default.js"] = "export {};",
            },
        });

        cases.Add(BundlerConditionCase("bundler-skips-node-condition", "Bundler", "/project/node_modules/cond/browser.d.ts"));
        cases.Add(BundlerConditionCase("node-next-uses-node-condition", "NodeNext", "/project/node_modules/cond/node.d.ts"));

        cases.Add(new ResolutionCase
        {
            Name = "node-next-imports-pattern-root-enabled",
            ModuleName = "#/root",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/src/root.ts",
            Files = WithFiles(ImportsProjectFiles(), ("/project/src/root.ts", "export {};")),
        });

        cases.Add(new ResolutionCase
        {
            Name = "exports-null-target-blocks-main",
            ModuleName = "blocked-export",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = null,
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/blocked-export/package.json"] =
                    "{\"exports\":{\".\":null},\"main\":\"main.ts\"}",
                ["/project/node_modules/blocked-export/main.ts"] = "export {};",
            },
        });

        cases.Add(new ResolutionCase
        {
            Name = "exports-parent-traversal-rejected",
            ModuleName = "traversal",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "CommonJS",
            ModuleResolution = "NodeNext",
            ExpectedFile = null,
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/traversal/package.json"] =
                    "{\"exports\":{\".\":\"./../outside.ts\"}}",
                ["/project/node_modules/outside.ts"] = "export {};",
            },
        });

        cases.AddRange(CreateTypeReferenceCases());
        cases.AddRange(CreateAutomaticTypeDirectiveCases());
        cases.AddRange(CreatePackageDiscoveryCases());
        cases.AddRange(CreateEntrypointCases());

        return cases;
    }

    private static List<ResolutionCase> CreateTypeReferenceCases()
    {
        return
        [
            new ResolutionCase
            {
                Name = "typeref-custom-roots-first-wins",
                Operation = "typeReference",
                ModuleName = "pkg",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/types-a", "/project/types-b"],
                ExpectedFile = "/project/types-a/pkg/index.d.ts",
                ExpectedPrimary = true,
                ExpectedExternalLibraryImport = false,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/types-a/pkg/index.d.ts"] = "export {};",
                    ["/project/types-b/pkg/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-default-at-types-primary",
                Operation = "typeReference",
                ModuleName = "pkg",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                ExpectedFile = "/project/node_modules/@types/pkg/index.d.ts",
                ExpectedPrimary = true,
                ExpectedExternalLibraryImport = true,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/node_modules/@types/pkg/package.json"] =
                        "{\"name\":\"@types/pkg\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}",
                    ["/project/node_modules/@types/pkg/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-secondary-node-modules-empty-roots",
                Operation = "typeReference",
                ModuleName = "pkg",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = [],
                ExpectedFile = "/project/node_modules/@types/pkg/index.d.ts",
                ExpectedPrimary = false,
                ExpectedExternalLibraryImport = true,
                ExpectedPackageName = "@types/pkg",
                ExpectedPackageVersion = "2.0.0",
                ExpectedPackageSubModule = "index.d.ts",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/node_modules/@types/pkg/package.json"] =
                        "{\"name\":\"@types/pkg\",\"version\":\"2.0.0\",\"types\":\"index.d.ts\"}",
                    ["/project/node_modules/@types/pkg/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-scoped-mangled-at-types-root",
                Operation = "typeReference",
                ModuleName = "@acme/widget",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/node_modules/@types"],
                ExpectedFile = "/project/node_modules/@types/acme__widget/index.d.ts",
                ExpectedPrimary = true,
                ExpectedExternalLibraryImport = true,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/node_modules/@types/acme__widget/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-custom-scoped-root-unmangled",
                Operation = "typeReference",
                ModuleName = "@acme/widget",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/types"],
                ExpectedFile = "/project/types/@acme/widget/index.d.ts",
                ExpectedPrimary = true,
                ExpectedExternalLibraryImport = false,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/types/@acme/widget/package.json"] = "{\"types\":\"index.d.ts\"}",
                    ["/project/types/@acme/widget/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-file-directly-under-root",
                Operation = "typeReference",
                ModuleName = "single",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/types"],
                ExpectedFile = "/project/types/single.d.ts",
                ExpectedPrimary = true,
                ExpectedExternalLibraryImport = false,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/types/single.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-inferred-types-skips-secondary",
                Operation = "typeReference",
                ModuleName = "pkg",
                ContainingFile = "/project/__inferred type names__.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/types"],
                ExpectedFile = null,
                ExpectedPrimary = false,
                ExpectedExternalLibraryImport = false,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/__inferred type names__.ts"] = "",
                    ["/project/node_modules/@types/pkg/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "typeref-relative-name",
                Operation = "typeReference",
                ModuleName = "./types/local",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                ExpectedFile = "/project/src/types/local.d.ts",
                ExpectedPrimary = false,
                ExpectedExternalLibraryImport = false,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/src/types/local.d.ts"] = "export {};",
                },
            },
        ];
    }

    private static List<ResolutionCase> CreateAutomaticTypeDirectiveCases()
    {
        return
        [
            new ResolutionCase
            {
                Name = "auto-types-wildcard-ancestor-order",
                Operation = "automaticTypeDirectives",
                ModuleName = string.Empty,
                ContainingFile = "/project/src/input.ts",
                BaseDirectory = "/project/src",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                Types = ["*", "manual", "*"],
                Trace = false,
                ExpectedNames = ["alpha", "beta", "malformed", "zeta", "rootpkg", "manual"],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/node_modules/@types/alpha/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/beta/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/zeta/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/ignored/package.json"] = "{\"typings\":null}",
                    ["/project/node_modules/@types/ignored/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/.hidden/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/malformed/package.json"] = "{",
                    ["/project/node_modules/@types/malformed/index.d.ts"] = "export {};",
                    ["/node_modules/@types/rootpkg/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "auto-types-custom-roots-deduplicated",
                Operation = "automaticTypeDirectives",
                ModuleName = string.Empty,
                ContainingFile = "/project/src/input.ts",
                BaseDirectory = "/project/src",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                TypeRoots = ["/project/types1", "/project/types2"],
                Types = ["*"],
                Trace = false,
                ExpectedNames = ["a", "b", "c"],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/types1/a/index.d.ts"] = "export {};",
                    ["/project/types1/b/index.d.ts"] = "export {};",
                    ["/project/types2/b/index.d.ts"] = "export {};",
                    ["/project/types2/c/index.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "auto-types-explicit-preserves-order",
                Operation = "automaticTypeDirectives",
                ModuleName = string.Empty,
                ContainingFile = "/project/src/input.ts",
                BaseDirectory = "/project/src",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                Types = ["zeta", "alpha"],
                Trace = false,
                ExpectedNames = ["zeta", "alpha"],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/node_modules/@types/alpha/index.d.ts"] = "export {};",
                    ["/project/node_modules/@types/zeta/index.d.ts"] = "export {};",
                },
            },
        ];
    }

    private static List<ResolutionCase> CreatePackageDiscoveryCases()
    {
        return
        [
            new ResolutionCase
            {
                Name = "package-scope-nearest-ancestor",
                Operation = "packageScope",
                ModuleName = string.Empty,
                TargetDirectory = "/project/node_modules/pkg/src/deep",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedScopeDirectory = "/project/node_modules/pkg",
                ExpectedScopeExists = true,
                ExpectedScopeDirectoryExists = true,
                ExpectedScopeParseable = true,
                ExpectedScopeName = "pkg",
                ExpectedScopeTypes = "index.d.ts",
                ExpectedScopeMain = "dist/index.js",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/pkg/package.json"] =
                        "{\"name\":\"pkg\",\"types\":\"index.d.ts\",\"main\":\"dist/index.js\"}",
                    ["/project/package.json"] = "{\"name\":\"outer\"}",
                },
            },
            new ResolutionCase
            {
                Name = "package-scope-malformed-still-exists",
                Operation = "packageScope",
                ModuleName = string.Empty,
                TargetDirectory = "/project/bad/src",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedScopeDirectory = "/project/bad",
                ExpectedScopeExists = true,
                ExpectedScopeDirectoryExists = true,
                ExpectedScopeParseable = false,
                ExpectedScopeName = "",
                ExpectedScopeTypes = "",
                ExpectedScopeMain = "",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/bad/package.json"] = "{",
                },
                Directories = ["/project/bad/src"],
            },
            new ResolutionCase
            {
                Name = "package-scope-missing",
                Operation = "packageScope",
                ModuleName = string.Empty,
                TargetDirectory = "/project/no-package/src",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedScopeDirectory = null,
                ExpectedScopeExists = false,
                Directories = ["/project/no-package/src"],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "package-directory-scoped-nonrelative",
                Operation = "packageDirectory",
                ModuleName = "@acme/pkg/subpath",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedFile = "/project/node_modules/@acme/pkg",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                    ["/project/node_modules/@acme/pkg/package.json"] = "{\"name\":\"@acme/pkg\"}",
                    ["/project/node_modules/@acme/pkg/subpath/index.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "package-directory-relative",
                Operation = "packageDirectory",
                ModuleName = "../lib",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "CommonJS",
                ModuleResolution = "Node16",
                Trace = false,
                ExpectedFile = "/project/lib",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                },
                Directories = ["/project/lib"],
            },
            new ResolutionCase
            {
                Name = "package-directory-missing",
                Operation = "packageDirectory",
                ModuleName = "missing-package",
                ContainingFile = "/project/src/main.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedFile = null,
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/src/main.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "resolve-config-package-tsconfig-field",
                Operation = "resolveConfig",
                ModuleName = "pkg",
                ContainingFile = "/project/tsconfig.json",
                ResolutionMode = "CommonJS",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedFile = "/project/node_modules/pkg/configs/base.json",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/tsconfig.json"] = "{}",
                    ["/project/node_modules/pkg/package.json"] =
                        "{\"tsconfig\":\"configs/base.json\"}",
                    ["/project/node_modules/pkg/configs/base.json"] = "{}",
                },
            },
            new ResolutionCase
            {
                Name = "resolve-config-package-default-tsconfig",
                Operation = "resolveConfig",
                ModuleName = "pkg2",
                ContainingFile = "/project/tsconfig.json",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedFile = "/project/node_modules/pkg2/tsconfig.json",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/tsconfig.json"] = "{}",
                    ["/project/node_modules/pkg2/package.json"] = "{\"name\":\"pkg2\"}",
                    ["/project/node_modules/pkg2/tsconfig.json"] = "{}",
                },
            },
            new ResolutionCase
            {
                Name = "resolve-config-relative-json",
                Operation = "resolveConfig",
                ModuleName = "./configs/base.json",
                ContainingFile = "/project/tsconfig.json",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedFile = "/project/configs/base.json",
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/tsconfig.json"] = "{}",
                    ["/project/configs/base.json"] = "{}",
                },
            },
        ];
    }

    private static List<ResolutionCase> CreateEntrypointCases()
    {
        return
        [
            new ResolutionCase
            {
                Name = "entrypoints-types-main",
                Operation = "entrypoints",
                ModuleName = "entry-main",
                TargetDirectory = "/project/node_modules/entry-main",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles = ["/project/node_modules/entry-main/types/index.d.ts"],
                ExpectedEntrypointSpecifiers = ["entry-main"],
                ExpectedEntrypointEndings = [0],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/entry-main/package.json"] =
                        "{\"name\":\"entry-main\",\"version\":\"1.0.0\",\"types\":\"types/index.d.ts\"}",
                    ["/project/node_modules/entry-main/types/index.d.ts"] = "export {};",
                    ["/project/node_modules/entry-main/src/extra.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-directory-search",
                Operation = "entrypoints",
                ModuleName = "dir-pkg",
                TargetDirectory = "/project/node_modules/dir-pkg",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                EnableDirectorySearch = true,
                ExpectedEntrypointFiles =
                [
                    "/project/node_modules/dir-pkg/a.ts",
                    "/project/node_modules/dir-pkg/sub/b.d.ts",
                ],
                ExpectedEntrypointSpecifiers = ["dir-pkg/a.ts", "dir-pkg/sub/b.d.ts"],
                ExpectedEntrypointEndings = [2, 2],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/dir-pkg/package.json"] = "{\"name\":\"dir-pkg\"}",
                    ["/project/node_modules/dir-pkg/a.ts"] = "export {};",
                    ["/project/node_modules/dir-pkg/sub/b.d.ts"] = "export {};",
                    ["/project/node_modules/dir-pkg/node_modules/nested/c.ts"] = "export {};",
                    ["/project/node_modules/dir-pkg/z.js"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-main-and-directory-search",
                Operation = "entrypoints",
                ModuleName = "mixed",
                TargetDirectory = "/project/node_modules/mixed",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                EnableDirectorySearch = true,
                ExpectedEntrypointFiles =
                [
                    "/project/node_modules/mixed/index.d.ts",
                    "/project/node_modules/mixed/a.ts",
                ],
                ExpectedEntrypointSpecifiers = ["mixed", "mixed/a.ts"],
                ExpectedEntrypointEndings = [0, 2],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/mixed/package.json"] = "{\"types\":\"index.d.ts\"}",
                    ["/project/node_modules/mixed/index.d.ts"] = "export {};",
                    ["/project/node_modules/mixed/a.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-export-conditions-and-order",
                Operation = "entrypoints",
                ModuleName = "cond-entry",
                TargetDirectory = "/project/node_modules/cond-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles =
                [
                    "/project/node_modules/cond-entry/esm.d.ts",
                    "/project/node_modules/cond-entry/cjs.d.ts",
                    "/project/node_modules/cond-entry/all.d.ts",
                ],
                ExpectedEntrypointSpecifiers = ["cond-entry", "cond-entry", "cond-entry"],
                ExpectedEntrypointEndings = [0, 0, 0],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/cond-entry/package.json"] =
                        "{\"exports\":{\".\":{\"import\":\"./esm.d.ts\",\"require\":\"./cjs.d.ts\"," +
                        "\"types\":\"./all.d.ts\",\"default\":\"./all.d.ts\"}}}",
                    ["/project/node_modules/cond-entry/esm.d.ts"] = "export {};",
                    ["/project/node_modules/cond-entry/cjs.d.ts"] = "export {};",
                    ["/project/node_modules/cond-entry/all.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-versioned-types-condition",
                Operation = "entrypoints",
                ModuleName = "versioned-entry",
                TargetDirectory = "/project/node_modules/versioned-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles = ["/project/node_modules/versioned-entry/v7.d.ts"],
                ExpectedEntrypointSpecifiers = ["versioned-entry"],
                ExpectedEntrypointEndings = [0],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/versioned-entry/package.json"] =
                        "{\"exports\":{\".\":{\"types@>=7.0.0 <8\":\"./v7.d.ts\"," +
                        "\"types\":\"./types.d.ts\"}}}",
                    ["/project/node_modules/versioned-entry/v7.d.ts"] = "export {};",
                    ["/project/node_modules/versioned-entry/types.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-export-patterns",
                Operation = "entrypoints",
                ModuleName = "pattern-entry",
                TargetDirectory = "/project/node_modules/pattern-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles =
                [
                    "/project/node_modules/pattern-entry/index.d.ts",
                    "/project/node_modules/pattern-entry/src/foo.ts",
                    "/project/node_modules/pattern-entry/src/sub/bar.ts",
                    "/project/node_modules/pattern-entry/private/x.ts",
                ],
                ExpectedEntrypointSpecifiers =
                [
                    "pattern-entry",
                    "pattern-entry/foo",
                    "pattern-entry/sub/bar",
                    "pattern-entry/internal/x",
                ],
                ExpectedEntrypointEndings = [0, 0, 0, 0],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/pattern-entry/package.json"] =
                        "{\"exports\":{\".\":\"./index.d.ts\",\"./*\":\"./src/*.js\"," +
                        "\"./internal/*\":\"./private/*.ts\"}}",
                    ["/project/node_modules/pattern-entry/index.d.ts"] = "export {};",
                    ["/project/node_modules/pattern-entry/src/foo.ts"] = "export {};",
                    ["/project/node_modules/pattern-entry/src/sub/bar.ts"] = "export {};",
                    ["/project/node_modules/pattern-entry/private/x.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-export-pattern-changing-ending",
                Operation = "entrypoints",
                ModuleName = "ext-entry",
                TargetDirectory = "/project/node_modules/ext-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles = ["/project/node_modules/ext-entry/dist/foo.d.ts"],
                ExpectedEntrypointSpecifiers = ["ext-entry/ext/foo.d.ts"],
                ExpectedEntrypointEndings = [1],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/ext-entry/package.json"] =
                        "{\"exports\":{\"./ext/*\":\"./dist/*\"}}",
                    ["/project/node_modules/ext-entry/dist/foo.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-export-target-array",
                Operation = "entrypoints",
                ModuleName = "array-entry",
                TargetDirectory = "/project/node_modules/array-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles = ["/project/node_modules/array-entry/real.d.ts"],
                ExpectedEntrypointSpecifiers = ["array-entry"],
                ExpectedEntrypointEndings = [0],
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/array-entry/package.json"] =
                        "{\"exports\":{\".\":[\"./missing.d.ts\",\"./real.d.ts\"]}}",
                    ["/project/node_modules/array-entry/real.d.ts"] = "export {};",
                },
            },
            new ResolutionCase
            {
                Name = "entrypoints-symlink-identity",
                Operation = "entrypoints",
                ModuleName = "link-entry",
                TargetDirectory = "/project/node_modules/link-entry",
                ContainingFile = "/project/input.ts",
                ResolutionMode = "ESNext",
                ModuleResolution = "NodeNext",
                Trace = false,
                ExpectedEntrypointFiles = ["/project/store/real-entry/index.d.ts"],
                ExpectedEntrypointSpecifiers = ["link-entry"],
                ExpectedEntrypointEndings = [0],
                RealPaths = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/node_modules/link-entry/index.d.ts"] =
                        "/project/store/real-entry/index.d.ts",
                },
                Files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["/project/input.ts"] = "export {};",
                    ["/project/node_modules/link-entry/package.json"] =
                        "{\"types\":\"index.d.ts\"}",
                    ["/project/node_modules/link-entry/index.d.ts"] = "export {};",
                },
            },
        ];
    }

    private static ResolutionCase ConditionalExportsCase(
        string name,
        string resolutionMode,
        string expectedFile)
    {
        return new ResolutionCase
        {
            Name = name,
            ModuleName = "@acme/dual",
            ContainingFile = "/project/input.ts",
            ResolutionMode = resolutionMode,
            ModuleResolution = "NodeNext",
            ExpectedFile = expectedFile,
            ExpectedPackageName = "@acme/dual",
            ExpectedPackageVersion = "4.5.6",
            ExpectedPackageSubModule = expectedFile[(expectedFile.LastIndexOf('/') + 1)..],
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/@acme/dual/package.json"] =
                    "{\"name\":\"@acme/dual\",\"version\":\"4.5.6\",\"exports\":{\".\":{" +
                    "\"import\":{\"types\":\"./esm.d.ts\",\"default\":\"./esm.js\"}," +
                    "\"require\":{\"types\":\"./cjs.d.ts\",\"default\":\"./cjs.js\"}}}}",
                ["/project/node_modules/@acme/dual/esm.d.ts"] = "export {};",
                ["/project/node_modules/@acme/dual/esm.js"] = "export {};",
                ["/project/node_modules/@acme/dual/cjs.d.ts"] = "export {};",
                ["/project/node_modules/@acme/dual/cjs.js"] = "export {};",
            },
        };
    }

    private static Dictionary<string, string> ImportsProjectFiles()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/project/src/main.ts"] = "export {};",
            ["/project/package.json"] =
                "{\"name\":\"workspace-root\",\"imports\":{" +
                "\"#internal/*\":\"./src/*.ts\"," +
                "\"#dep\":\"dep\"," +
                "\"#cond\":{\"import\":\"./src/esm.ts\",\"require\":\"./src/cjs.ts\"}," +
                "\"#blocked\":null," +
                "\"#/root\":\"./src/root.ts\"}}",
            ["/project/src/esm.ts"] = "export {};",
            ["/project/src/cjs.ts"] = "export {};",
        };
    }

    private static Dictionary<string, string> WithFiles(
        Dictionary<string, string> baseFiles,
        params (string Path, string Contents)[] additional)
    {
        foreach ((string path, string contents) in additional)
        {
            baseFiles[path] = contents;
        }

        return baseFiles;
    }

    private static ResolutionCase ImportsConditionCase(
        string name,
        string resolutionMode,
        string expectedFile)
    {
        return new ResolutionCase
        {
            Name = name,
            ModuleName = "#cond",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = resolutionMode,
            ModuleResolution = "NodeNext",
            ExpectedFile = expectedFile,
            Files = ImportsProjectFiles(),
        };
    }

    private static ResolutionCase SelfNameCase()
    {
        return new ResolutionCase
        {
            Name = "self-name-subpath",
            ModuleName = "self-pkg/sub",
            ContainingFile = "/project/src/main.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = "NodeNext",
            ExpectedFile = "/project/src/sub.ts",
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/src/main.ts"] = "export {};",
                ["/project/src/sub.ts"] = "export {};",
                ["/project/package.json"] =
                    "{\"name\":\"self-pkg\",\"exports\":{\".\":\"./src/index.ts\",\"./sub\":\"./src/sub.ts\"}}",
            },
        };
    }

    private static ResolutionCase BundlerConditionCase(
        string name,
        string moduleResolution,
        string expectedFile)
    {
        return new ResolutionCase
        {
            Name = name,
            ModuleName = "cond",
            ContainingFile = "/project/input.ts",
            ResolutionMode = "ESNext",
            ModuleResolution = moduleResolution,
            ExpectedFile = expectedFile,
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/project/input.ts"] = "export {};",
                ["/project/node_modules/cond/package.json"] =
                    "{\"exports\":{\".\":{\"node\":\"./node.d.ts\",\"default\":\"./browser.d.ts\"}}}",
                ["/project/node_modules/cond/node.d.ts"] = "export {};",
                ["/project/node_modules/cond/browser.d.ts"] = "export {};",
            },
        };
    }
}
