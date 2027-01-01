// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications: shared C#/Go package-resolution corpus covering
// entry fields, scoped packages, conditions, patterns, and path fallbacks.

namespace TypeScriptCS.Verify.PackageResolution;

internal readonly record struct PathMapping(string Key, string[] Values);

internal sealed class ResolutionCase
{
    internal required string Name { get; init; }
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

        return cases;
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
