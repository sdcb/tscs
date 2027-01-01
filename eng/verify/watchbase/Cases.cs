// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Differential case inventory shared by the C# runner and Go overlay tests.

namespace WatchbaseVerifier;

internal static class Cases
{
    internal static OracleInput BuildInput()
    {
        return new OracleInput
        {
            EventCases =
            [
                Case("create-then-delete", Op("create", "a"), Op("remove", "a")),
                Case("delete-then-create", Op("remove", "a"), Op("create", "a")),
                Case("create-delete-create", Op("create", "a"), Op("remove", "a"), Op("create", "a")),
                Case(
                    "sequence-and-watch-root",
                    Op("create", "a"),
                    Op("updateAt", "a", seq: 4),
                    Op("updateWatchRootAt", "root", seq: 10),
                    Op("removeWatchRootAt", "gone", seq: 11),
                    Op("removeAt", "b", seq: 3),
                    Op("createAt", "c", seq: 2),
                    Op("updateWatchRootAt", "a", seq: 12)),
                Case(
                    "error-latch",
                    Op("create", "file"),
                    Op("setError", "", message: "first"),
                    Op("setError", "", message: "second"),
                    Op("update", "file")),
                Case(
                    "drain-for-sequences",
                    drainFor: [0, 1],
                    ops: [Op("create", "file.txt"), Op("remove", "file.txt")]),
                Case("create-update-delete-cancel", Op("create", "x"), Op("update", "x"), Op("remove", "x")),
                Case(
                    "strict-at-sequence",
                    Op("createAt", "a", seq: 5),
                    Op("updateAt", "a", seq: 5),
                    Op("removeAt", "a", seq: 5)),
                Case("drain-error", Op("create", "file"), Op("setError", "", message: "overflow")),
            ],
            PathRuleCases =
            [
                new PathRuleCase
                {
                    Name = "direct-child",
                    Dir = "/repo/src",
                    Path = "/repo/src/a.ts",
                    From = "/repo/src",
                    To = "/mapped",
                    Root = "/repo/",
                    Suffix = "a.ts",
                },
                new PathRuleCase
                {
                    Name = "sibling-prefix",
                    Dir = "/repo/foo",
                    Path = "/repo/foo2",
                    From = "/repo/foo",
                    To = "/mapped",
                    Root = "/repo",
                    Suffix = "/a.ts",
                },
                new PathRuleCase
                {
                    Name = "trailing-separator",
                    Dir = "/repo/src/",
                    Path = "/repo/src/a",
                    From = "/repo/src",
                    To = "/mapped",
                    Root = "",
                    Suffix = "a.ts",
                },
                new PathRuleCase
                {
                    Name = "nested-child",
                    Dir = "C:/Repo",
                    Path = "C:/Repo/Sub/File.ts",
                    From = "C:/Repo",
                    To = "D:/Other",
                    Root = "C:/Repo/",
                    Suffix = "Sub/File.ts",
                },
                new PathRuleCase
                {
                    Name = "backslash-boundaries",
                    Dir = "C:\\Repo",
                    Path = "C:\\Repo\\file.ts",
                    From = "C:\\Repo",
                    To = "D:\\Other",
                    Root = "C:\\Repo",
                    Suffix = "file.ts",
                },
                new PathRuleCase
                {
                    Name = "self",
                    Dir = "/repo",
                    Path = "/repo",
                    From = "/repo",
                    To = "/mapped",
                    Root = "/repo",
                    Suffix = "",
                },
            ],
            DirSetCases =
            [
                new DirSetCase
                {
                    Name = "coverage",
                    CaseSensitive = true,
                    Ops = [Entry("/repo/src", true), Entry("/repo/config"), Entry("/repo/node_modules/a")],
                    Queries =
                    [
                        "/repo/src",
                        "/repo/src/nested",
                        "/repo/src/nested/deep",
                        "/repo/config",
                        "/repo/config/nested",
                        "/repo/node_modules/a",
                        "/repo/node_modules/b",
                        "/repo",
                        "/other",
                    ],
                },
                new DirSetCase
                {
                    Name = "case-sensitive",
                    CaseSensitive = true,
                    Ops = [Entry("/repo/node_modules/a"), Entry("/repo/Src", true)],
                    Queries = ["/repo/node_modules/a", "/repo/node_modules/A", "/repo/Src/nested", "/repo/src/nested"],
                },
                new DirSetCase
                {
                    Name = "case-insensitive-dedup",
                    CaseSensitive = false,
                    Ops = [Entry("/repo/Node_Modules/PkgName"), Entry("/repo/node_modules/pkgname")],
                    Queries = ["/repo/node_modules/A", "/REPO/NODE_MODULES/pkgname"],
                },
                new DirSetCase
                {
                    Name = "recursive-never-downgrades",
                    CaseSensitive = true,
                    Ops = [Entry("/repo/src"), Entry("/repo/src", true), Entry("/repo/src")],
                    Queries = ["/repo/src", "/repo/src/nested"],
                },
            ],
            DesiredCases =
            [
                new DesiredCase
                {
                    Name = "shallow-project",
                    CaseSensitive = true,
                    Existing = ["/", "/app", "/app/src", "/srv", "/srv/app", "/home", "/home/user", "/home/user/project"],
                    Desired = [Entry("/app", true), Entry("/app/src"), Entry("/srv/app", true), Entry("/home/user/project", true)],
                },
                new DesiredCase
                {
                    Name = "ancestor-fallback",
                    CaseSensitive = true,
                    Existing = ["/", "/app", "/home", "/home/user", "/repo", "/repo/a", "/repo/a/b", "/repo/a/b/c"],
                    Desired =
                    [
                        Entry("/app/missing", true),
                        Entry("/home/user/missing", true),
                        Entry("/repo/a/b/c/missing/deep", true),
                        Entry("/nothing/exists/anywhere", true),
                    ],
                },
                new DesiredCase
                {
                    Name = "non-disk-skipped",
                    CaseSensitive = true,
                    Existing = ["/app"],
                    Desired = [Entry("bundled:///libs"), Entry("/app", true)],
                },
                new DesiredCase
                {
                    Name = "case-insensitive-ancestor-dedup",
                    CaseSensitive = false,
                    FoldExisting = ["/home/repo/project/src"],
                    Desired = [Entry("/home/Repo/Project/Src/missing/a"), Entry("/home/repo/project/src/missing/b", true)],
                    AllowedResolved =
                    [
                        [Entry("/home/Repo/Project/Src")],
                        [Entry("/home/repo/project/src")],
                    ],
                },
            ],
            ReconcileCases =
            [
                new ReconcileCase
                {
                    Name = "case-only-spelling",
                    CaseSensitive = false,
                    Steps =
                    [
                        new ReconcileStep { Desired = [Entry("/Repo")] },
                        new ReconcileStep { Desired = [Entry("/repo")] },
                    ],
                    Queries = ["/repo/x.ts", "/other/x.ts"],
                },
                new ReconcileCase
                {
                    Name = "add-upgrade-remove",
                    CaseSensitive = true,
                    Steps =
                    [
                        new ReconcileStep { Desired = [Entry("/repo/src"), Entry("/repo/config")] },
                        new ReconcileStep { Desired = [Entry("/repo/src", true), Entry("/repo/lib", true)] },
                        new ReconcileStep { Desired = [Entry("/repo/lib", true)] },
                    ],
                    Queries = ["/repo/src/x.ts", "/repo/config/x.ts", "/repo/lib/nested/x.ts"],
                },
            ],
            AccumulatorCases =
            [
                new AccumulatorCase
                {
                    Name = "last-event-wins-and-drain-clears",
                    Ops =
                    [
                        new AccumulateOp
                        {
                            Op = "events",
                            Events =
                            [
                                new AccumulateEvent { Path = "/repo/a.ts", Kind = "update" },
                                new AccumulateEvent { Path = "/repo/b.ts", Kind = "delete" },
                                new AccumulateEvent { Path = "/repo/a.ts", Kind = "delete" },
                            ],
                        },
                        new AccumulateOp
                        {
                            Op = "events",
                            Events = [new AccumulateEvent { Path = "/repo/c.ts", Kind = "update" }],
                        },
                        new AccumulateOp { Op = "overflow" },
                        new AccumulateOp { Op = "forceOverflow" },
                    ],
                },
            ],
            IgnorePaths =
            [
                "/repo/.git",
                "/repo/.git/config",
                "/repo/node_modules/.cache/x",
                "/repo/.#lock",
                "/repo/src/.gitignore",
                "/repo/node_modules/pkg/index.ts",
                "/repo/.github/a",
            ],
            CanWatchDirs =
            [
                "/",
                "/app",
                "/app/src",
                "/home",
                "/home/user",
                "/home/user/project",
                "/repo/a/b/c",
                "C:/Users",
                "C:/Users/name",
                "C:/Users/name/project",
                "/Users/name/project",
                "//server/share/project",
            ],
            RootComponents =
            [
                ["/"],
                ["/", "home"],
                ["/", "home", "user"],
                ["C:/", ],
                ["C:/", "Users"],
                ["C:/", "work"],
                ["//server/share", "project"],
                ["//server/share", "Users", "alice"],
                ["/", "workspaces", "repo"],
            ],
            MapperCases =
            [
                new MapperCase
                {
                    Name = "macos-home-ignored",
                    CaseSensitive = true,
                    Workspace = "/Users/andrew/project",
                    Lib = "/lib",
                    Project = "/dev/null",
                    Files =
                    [
                        "/Users/package.json",
                        "/Users/andrew/package.json",
                        "/Users/andrew/project/package.json",
                        "/Users/andrew/other/package.json",
                    ],
                },
                new MapperCase
                {
                    Name = "preserve-external-spelling",
                    CaseSensitive = false,
                    Workspace = "/workspace",
                    Lib = "/lib",
                    Project = "/current",
                    Files = ["/External/Dir/file.ts"],
                },
                new MapperCase
                {
                    Name = "preserve-node-modules-spelling",
                    CaseSensitive = false,
                    Workspace = "/workspace",
                    Lib = "/lib",
                    Project = "/current",
                    Files = ["/External/Node_Modules/pkg/index.d.ts"],
                },
                new MapperCase
                {
                    Name = "included-directory-spellings",
                    CaseSensitive = false,
                    Workspace = "/Workspace",
                    Lib = "/Lib",
                    Project = "/Project",
                    Files = ["/Workspace/src/index.ts", "/Project/src/index.ts", "/Lib/lib.d.ts"],
                },
                new MapperCase
                {
                    Name = "case-sensitive-external-aggregation",
                    CaseSensitive = true,
                    Workspace = "/Workspace",
                    Lib = "/Lib",
                    Project = "/Project",
                    Files = ["/External/Lib/src/a.ts", "/external/LIB/test/b.ts"],
                },
            ],
            TypingsCases =
            [
                new TypingsCase
                {
                    Name = "workspace-typings-and-external",
                    CaseSensitive = true,
                    TypingsLocation = "/typings",
                    Workspace = "/workspace",
                    Files =
                    [
                        "/workspace/src/a.ts",
                        "/typings/global.d.ts",
                        "/External/Lib/x.d.ts",
                        "/External/Lib/y.d.ts",
                    ],
                },
                new TypingsCase
                {
                    Name = "shallow-external-ignored",
                    CaseSensitive = true,
                    TypingsLocation = "/typings",
                    Workspace = "/workspace",
                    Files = ["/Users/package.json"],
                },
                new TypingsCase
                {
                    Name = "case-insensitive-dedup",
                    CaseSensitive = false,
                    TypingsLocation = "/Typings",
                    Workspace = "/Workspace",
                    Files = ["/workspace/a.ts", "/TYPINGS/b.d.ts", "/external/Lib/c.d.ts"],
                },
            ],
            WatchedFilesCases =
            [
                new WatchedFilesCase
                {
                    Name = "workspace-and-relative-external",
                    CaseSensitive = true,
                    RelativeCapability = true,
                    Kind = 1,
                    Workspace = "/workspace",
                    Files =
                    [
                        "/workspace/a.ts",
                        "/workspace/a.ts",
                        "/external/b.ts",
                        "/external/a.ts",
                        "//server/share/c.ts",
                        "/??/UNC/server/share/d.ts",
                    ],
                },
                new WatchedFilesCase
                {
                    Name = "network-workspace-and-plain-external",
                    CaseSensitive = false,
                    RelativeCapability = false,
                    Kind = 7,
                    Workspace = "//server/share",
                    Files = ["/workspace/a.ts", "/external/b.ts", "//server/share/c.ts"],
                },
            ],
            RecursiveWatcherCases =
            [
                new RecursiveWatcherCase { Name = "relative-unix", Directory = "/External/Dir", Relative = true, Kind = 7 },
                new RecursiveWatcherCase { Name = "plain-unix", Directory = "/External/Dir", Relative = false, Kind = 1 },
                new RecursiveWatcherCase { Name = "relative-drive", Directory = "d:/work/(test)", Relative = true, Kind = 7 },
                new RecursiveWatcherCase { Name = "relative-unc", Directory = "//server/share/c#", Relative = true, Kind = 4 },
            ],
            RegistryWatchers =
            [
                new WatcherSpec { Pattern = "/repo/**/*.ts" },
                new WatcherSpec { Pattern = "/repo/**/*.ts" },
                new WatcherSpec { Pattern = "/repo/**/*.ts", Kind = 1, KindSet = true },
                new WatcherSpec
                {
                    Relative = true,
                    RelativeBase = "file:///External",
                    RelativePattern = "**/*",
                    Kind = 4,
                    KindSet = true,
                },
            ],
            RegistryOps =
            [
                Registry("acquire", 0, "main"),
                Registry("acquire", 1, "other"),
                Registry("markPending", -1, "p1"),
                Registry("isPending", -1, "p1"),
                Registry("release", 0),
                Registry("clearPending", -1, "p1"),
                Registry("isPending", -1, "p1"),
                Registry("release", 1),
                Registry("release", 1),
                Registry("acquire", 2, "create"),
                Registry("acquire", 3, "delete"),
                Registry("markPending", -1, "p2"),
                Registry("markPending", -1, "p2"),
                Registry("isPending", -1, "p2"),
                Registry("release", 3),
            ],
            UriPaths =
            [
                "/path/to/file.ts",
                "//server/share/file.ts",
                "d:/work/ts932/lib/utils.ts",
                "D:/work/ts932/app/(test)/comp/comp-test.tsx",
                "c:/test/me",
                "//shares/files/c#/p.cs",
                "c:/Source/Zürich or Zurich (ˈzjʊərɪk,/Code/resources/app/plugins/c#/plugin.json",
                "c:/test %/path",
                "/",
                "/_:/path",
                "/users/me/c#-projects",
                "//localhost/c$/GitDevelopment/express",
                "c:/test with %25/c#code",
                "^/untitled/ts-nul-authority/Untitled-1",
                "bundled:///libs/lib.es5.d.ts",
            ],
        };
    }

    private static BoolEntry Entry(string path, bool recursive = false)
        => new() { Path = path, Recursive = recursive };

    private static EventOp Op(string op, string path, ulong seq = 0, string message = "")
        => new() { Op = op, Path = path, Seq = seq, Message = message };

    private static EventCase Case(string name, params EventOp[] ops)
        => new() { Name = name, Ops = ops };

    private static EventCase Case(string name, ulong[] drainFor, EventOp[] ops)
        => new() { Name = name, DrainFor = drainFor, Ops = ops };

    private static RegistryOp Registry(string op, int index, string watcherId = "")
        => new() { Op = op, Index = index, WatcherId = watcherId };
}
