// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Executes the production C# watch slice and direct semantic checks.

using System.Globalization;
using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using TypeScriptCS.Watch;
using FileSystemWatcher = TypeScriptCS.Watch.FileSystemWatcher;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace WatchbaseVerifier;

internal static class CSharpOracle
{
    internal static OracleOutput Run(OracleInput input)
    {
        return new OracleOutput
        {
            Fswatch = RunFswatch(input),
            WatchManager = RunWatchManager(input),
            Project = RunProject(input),
        };
    }

    private static FswatchOutput RunFswatch(OracleInput input)
    {
        var eventResults = new List<EventCaseResult>(input.EventCases.Length);
        foreach (EventCase testCase in input.EventCases)
        {
            var events = new EventList();
            foreach (EventOp op in testCase.Ops)
            {
                switch (op.Op)
                {
                    case "create":
                        events.Create(op.Path);
                        break;
                    case "createAt":
                        events.CreateAt(op.Path, op.Seq);
                        break;
                    case "update":
                        events.Update(op.Path);
                        break;
                    case "updateAt":
                        events.UpdateAt(op.Path, op.Seq);
                        break;
                    case "updateWatchRootAt":
                        events.UpdateWatchRootAt(op.Path, op.Seq);
                        break;
                    case "remove":
                        events.Remove(op.Path);
                        break;
                    case "removeAt":
                        events.RemoveAt(op.Path, op.Seq);
                        break;
                    case "removeWatchRootAt":
                        events.RemoveWatchRootAt(op.Path, op.Seq);
                        break;
                    case "setError":
                        events.SetError(new InvalidOperationException(op.Message));
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown event op '{op.Op}'.");
                }
            }

            var result = new EventCaseResult
            {
                Name = testCase.Name,
                Size = events.Size(),
                Sequence = events.Sequence(),
                HasError = events.HasError(),
                Error = events.GetError()?.Message ?? string.Empty,
                Events = Snapshot(events.GetEvents()),
                DrainedEvents = [],
                DrainedError = string.Empty,
                Sequences = [],
            };
            if (testCase.DrainFor.Length > 0)
            {
                var (drained, drainError) = events.DrainForSequences(testCase.DrainFor);
                result.DrainedError = drainError?.Message ?? string.Empty;
                result.Sequences = drained.Select(Snapshot).ToArray();
            }
            else
            {
                var (drained, drainError) = events.Drain();
                result.DrainedError = drainError?.Message ?? string.Empty;
                result.DrainedEvents = Snapshot(drained);
            }

            result.AfterSize = events.Size();
            result.AfterHasError = events.HasError();
            result.AfterError = events.GetError()?.Message ?? string.Empty;
            result.AfterEvents = Snapshot(events.GetEvents());
            eventResults.Add(result);
        }

        var pathRuleResults = input.PathRuleCases.Select(testCase => new PathRuleResult
        {
            Name = testCase.Name,
            InDirectoryOrSelf = WatchPath.IsInDirectoryOrSelf(testCase.Dir, testCase.Path),
            DirectChild = WatchPath.IsDirectChild(testCase.Dir, testCase.Path),
            Rebased = WatchPath.RebasePath(testCase.Path, testCase.From, testCase.To),
            Joined = WatchPath.JoinPathSuffix(testCase.Root, testCase.Suffix),
        }).ToArray();

        return new FswatchOutput
        {
            EventCases = [.. eventResults],
            PathRuleResults = pathRuleResults,
        };
    }

    private static EventSnapshot[] Snapshot(Event[] events)
    {
        var result = events.Select(static item => new EventSnapshot
        {
            Path = item.Path,
            Kind = item.Kind.String(),
            IncludedWatchRoot = item.IncludedWatchRoot,
        }).ToList();
        result.Sort(static (left, right) =>
        {
            int result = string.CompareOrdinal(left.Path, right.Path);
            if (result != 0)
            {
                return result;
            }

            result = string.CompareOrdinal(left.Kind, right.Kind);
            if (result != 0)
            {
                return result;
            }

            return left.IncludedWatchRoot == right.IncludedWatchRoot ? 0 : left.IncludedWatchRoot ? 1 : -1;
        });
        return [.. result];
    }

    private static WatchManagerOutput RunWatchManager(OracleInput input)
    {
        var dirSetResults = new List<DirSetResult>();
        foreach (DirSetCase testCase in input.DirSetCases)
        {
            var set = new DirWatchSet(CaseSensitivityFor(testCase.CaseSensitive));
            foreach (BoolEntry op in testCase.Ops)
            {
                set.Set(TsPathUtil.RootedDirectoryPathFromNormalized(op.Path), op.Recursive);
            }

            var dirs = set.Dirs()
                .Select(static pair => new BoolEntry { Path = pair.Key.AsString(), Recursive = pair.Value })
                .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
                .ToArray();
            var covered = testCase.Queries
                .Select(query => set.Covered(TsPathUtil.RootedDirectoryPathFromNormalized(query)))
                .ToArray();
            dirSetResults.Add(new DirSetResult { Name = testCase.Name, Dirs = dirs, Covered = covered });
        }

        var desiredResults = new List<DesiredResult>();
        foreach (DesiredCase testCase in input.DesiredCases)
        {
            var exactExisting = new HashSet<string>(testCase.Existing, StringComparer.Ordinal);
            bool DirExists(RootedDirectoryPath dir)
            {
                if (exactExisting.Contains(dir.AsString()))
                {
                    return true;
                }

                foreach (string fold in testCase.FoldExisting)
                {
                    if (string.Equals(dir.AsString(), fold, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            var desired = new Dictionary<RootedDirectoryPath, bool>();
            foreach (BoolEntry entry in testCase.Desired)
            {
                desired[TsPathUtil.RootedDirectoryPathFromNormalized(entry.Path)] = entry.Recursive;
            }

            var resolved = WatchDesiredDirs.ResolveDesiredDirs(
                desired,
                DirExists,
                CaseSensitivityFor(testCase.CaseSensitive));
            var entries = resolved
                .Select(static pair => new BoolEntry { Path = pair.Key.AsString(), Recursive = pair.Value })
                .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
                .ToArray();
            desiredResults.Add(new DesiredResult { Name = testCase.Name, Resolved = entries });
        }

        var reconcileResults = new List<ReconcileResult>();
        foreach (ReconcileCase testCase in input.ReconcileCases)
        {
            var reconciler = new WatchReconciler(CaseSensitivityFor(testCase.CaseSensitive));
            var steps = new List<ReconcileStepResult>();
            foreach (ReconcileStep step in testCase.Steps)
            {
                var desired = new Dictionary<RootedDirectoryPath, bool>();
                foreach (BoolEntry entry in step.Desired)
                {
                    desired[TsPathUtil.RootedDirectoryPathFromNormalized(entry.Path)] = entry.Recursive;
                }

                WatchReconcilePlan plan = reconciler.PlanReconcileWatches(desired);
                var requests = plan.CreateRequests
                    .Select(static update => new BoolEntry { Path = update.Dir.AsString(), Recursive = update.Recursive })
                    .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
                    .ToArray();
                var watched = reconciler.WatchedDirs()
                    .Select(static pair => new BoolEntry { Path = pair.Key.AsString(), Recursive = pair.Value })
                    .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
                    .ToArray();
                var underWatch = testCase.Queries
                    .Select(query => reconciler.IsPathUnderWatch(TsPathUtil.RootedPathFromNormalized(query)))
                    .ToArray();
                steps.Add(new ReconcileStepResult
                {
                    CreateRequests = requests,
                    Watched = watched,
                    UnderWatch = underWatch,
                });
            }

            reconcileResults.Add(new ReconcileResult { Name = testCase.Name, Steps = [.. steps] });
        }

        var accumulatorResults = new List<AccumulateResult>();
        foreach (AccumulatorCase testCase in input.AccumulatorCases)
        {
            var accumulator = new WatchChangeAccumulator();
            var opResults = new List<AccumulateOpResult>();
            foreach (AccumulateOp op in testCase.Ops)
            {
                switch (op.Op)
                {
                    case "events":
                    {
                        var events = op.Events.Select(static item => new WatchEvent(
                            TsPathUtil.RootedPathFromNormalized(item.Path),
                            item.Kind == "delete" ? EventKind.Delete : EventKind.Update));
                        accumulator.Accumulate(events);
                        break;
                    }
                    case "overflow":
                    case "forceOverflow":
                        accumulator.ForceOverflow();
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown accumulator op '{op.Op}'.");
                }

                var (changed, overflow) = accumulator.Drain();
                var entries = changed is null
                    ? []
                    : changed
                        .Select(static pair => new ChangedEvent { Path = pair.Key.AsString(), Kind = pair.Value.String() })
                        .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
                        .ToArray();
                opResults.Add(new AccumulateOpResult { Changed = entries, Overflow = overflow });
            }

            accumulatorResults.Add(new AccumulateResult { Name = testCase.Name, Ops = [.. opResults] });
        }

        return new WatchManagerOutput
        {
            DirSetCases = [.. dirSetResults],
            DesiredCases = [.. desiredResults],
            ReconcileCases = [.. reconcileResults],
            AccumulatorCases = [.. accumulatorResults],
            IgnoreResults = input.IgnorePaths.Select(path => WatchPath.ShouldIgnoreWatchPath(TsPathUtil.RootedPathFromNormalized(path))).ToArray(),
            CanWatchResults = input.CanWatchDirs.Select(path => WatchPath.CanWatchDirectory(TsPathUtil.RootedDirectoryPathFromNormalized(path))).ToArray(),
            RootLengths = input.RootComponents.Select(WatchPath.PerceivedOsRootLengthForWatching).ToArray(),
        };
    }

    private static ProjectOutput RunProject(OracleInput input)
    {
        var mapperResults = new List<PatternsResult>();
        foreach (MapperCase testCase in input.MapperCases)
        {
            CaseSensitivity cs = CaseSensitivityFor(testCase.CaseSensitive);
            var files = new SyncMap<PathKey, RootedFilePath>();
            foreach (string file in testCase.Files)
            {
                RootedFilePath rooted = TsPathUtil.RootedFilePathFromNormalized(file);
                files.Store(cs.PathKey(new RootedPath(rooted.AsString())), rooted);
            }

            var mapper = WatchConfig.CreateResolutionLookupGlobMapper(
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Workspace),
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Lib),
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Project),
                cs);
            mapperResults.Add(ToPatternsResult(testCase.Name, mapper(files)));
        }

        var typingsResults = new List<PatternsResult>();
        foreach (TypingsCase testCase in input.TypingsCases)
        {
            RootedPath[] files = testCase.Files.Select(TsPathUtil.RootedPathFromNormalized).ToArray();
            PatternsAndIgnored result = WatchConfig.GetTypingsLocationsGlobs(
                files,
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.TypingsLocation),
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Workspace),
                CaseSensitivityFor(testCase.CaseSensitive));
            typingsResults.Add(ToPatternsResult(testCase.Name, result));
        }

        var watchedFilesResults = new List<WatchedFilesResult>();
        foreach (WatchedFilesCase testCase in input.WatchedFilesCases)
        {
            RootedFilePath[] files = testCase.Files.Select(TsPathUtil.RootedFilePathFromNormalized).ToArray();
            WatchedFiles<RootedFilePath[]> watched = WatchedFiles<RootedFilePath[]>.NewWatchedFilesForPaths(
                testCase.Name,
                (WatchKind)testCase.Kind,
                testCase.RelativeCapability,
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Workspace),
                CaseSensitivityFor(testCase.CaseSensitive)).Clone(files);
            Watchers watchers = watched.Watchers();
            string[] workspace = watchers.WorkspaceWatchers?.Select(WatchConfig.FileSystemWatcherGlobString).ToArray() ?? [];
            string[] outside = watchers.OutsideWorkspaceWatchers?.Select(WatchConfig.FileSystemWatcherGlobString).ToArray() ?? [];
            string[] ignored = watchers.IgnoredPaths?.Select(static path => path.AsString()).OrderBy(static path => path, StringComparer.Ordinal).ToArray() ?? [];
            watchedFilesResults.Add(new WatchedFilesResult
            {
                Name = testCase.Name,
                WorkspaceWatchers = workspace,
                OutsideWatchers = outside,
                Ignored = ignored,
            });
        }

        var recursiveResults = new List<RecursiveWatcherResult>();
        foreach (RecursiveWatcherCase testCase in input.RecursiveWatcherCases)
        {
            FileSystemWatcher watcher = WatchConfig.NewRecursiveDirectoryWatcher(
                TsPathUtil.RootedDirectoryPathFromNormalized(testCase.Directory),
                (WatchKind)testCase.Kind,
                testCase.Relative);
            recursiveResults.Add(new RecursiveWatcherResult
            {
                Name = testCase.Name,
                Pattern = WatchConfig.FileSystemWatcherGlobString(watcher),
                BaseUri = watcher.GlobPattern.RelativePattern?.BaseUri ?? string.Empty,
                Relative = testCase.Relative,
                Kind = testCase.Kind,
            });
        }

        FileSystemWatcher[] registryWatchers = input.RegistryWatchers.Select(static spec =>
        {
            PatternOrRelativePattern glob = spec.Relative
                ? new PatternOrRelativePattern(RelativePattern: new RelativePattern(spec.RelativeBase, spec.RelativePattern))
                : new PatternOrRelativePattern(Pattern: spec.Pattern);
            return new FileSystemWatcher(glob, spec.KindSet ? (WatchKind)spec.Kind : null);
        }).ToArray();
        var registry = new WatchRegistry();
        var registryResults = new List<RegistryResult>();
        foreach (RegistryOp op in input.RegistryOps)
        {
            var entry = new RegistryResult { Op = op.Op };
            switch (op.Op)
            {
                case "acquire":
                    entry.Bool = registry.Acquire(registryWatchers[op.Index], op.WatcherId);
                    break;
                case "release":
                    (entry.Id, entry.Removed) = registry.Release(registryWatchers[op.Index]);
                    break;
                case "markPending":
                    registry.MarkPending(op.WatcherId);
                    break;
                case "clearPending":
                    registry.ClearPending(op.WatcherId);
                    break;
                case "isPending":
                    entry.Bool = registry.IsPending(op.WatcherId);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown registry op '{op.Op}'.");
            }

            registryResults.Add(entry);
        }

        var uriResults = input.UriPaths.Select(path => new UriResult
        {
            Path = path,
            Uri = WatchUri.FileNameToDocumentURI(TsPathUtil.RootedFilePathFromNormalized(path)),
        }).ToArray();

        return new ProjectOutput
        {
            MapperCases = [.. mapperResults],
            TypingsCases = [.. typingsResults],
            WatchedFilesCases = [.. watchedFilesResults],
            RecursiveWatcherCases = [.. recursiveResults],
            RegistryResults = [.. registryResults],
            UriResults = uriResults,
        };
    }

    private static PatternsResult ToPatternsResult(string name, PatternsAndIgnored result)
    {
        string[]? patterns = result.PatternsInsideWorkspace?
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
        string[] outside = (result.DirectoriesOutsideWorkspace ?? [])
            .Select(static path => path.AsString())
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
        string[] ignored = result.Ignored?
            .Select(static path => path.AsString())
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray() ?? [];
        return new PatternsResult
        {
            Name = name,
            Patterns = patterns,
            DirectoriesOutside = outside,
            Ignored = ignored,
        };
    }

    private static CaseSensitivity CaseSensitivityFor(bool sensitive)
        => sensitive ? CaseSensitivity.CaseSensitive : CaseSensitivity.CaseInsensitive;

    internal static void RunDirectChecks()
    {
        Program.Require(((EventKind)0).String() == "unknown", "unknown EventKind string mismatch.");
        Program.Require(((EventKind)99).String() == "unknown", "out-of-range EventKind string mismatch.");

        var list = new EventList();
        Task[] tasks = Enumerable.Range(0, 64)
            .Select(index => Task.Run(() =>
            {
                string path = "/concurrent/" + index.ToString(CultureInfo.InvariantCulture);
                list.Create(path);
                list.Update(path);
            }))
            .ToArray();
        Task.WaitAll(tasks);
        Program.Require(list.Size() == 64, "concurrent event aggregation lost paths.");
        Event[] concurrentEvents = list.GetEvents();
        Program.Require(
            concurrentEvents.Length == 64 && concurrentEvents.All(static item => item.Kind == EventKind.Update),
            "concurrent event aggregation produced unexpected kinds.");

        int computeCalls = 0;
        WatchedFiles<int> watched = WatchedFiles<int>.NewWatchedFiles(
            "direct",
            WatchKind.Create,
            hasRelativePatternCapability: true,
            input =>
            {
                computeCalls++;
                return new PatternsAndIgnored
                {
                    PatternsInsideWorkspace = ["/project/" + input.ToString(CultureInfo.InvariantCulture) + "/**/*"],
                };
            }).Clone(1);
        string firstId = watched.ID();
        string secondId = watched.ID();
        Program.Require(firstId == secondId, "watcher identity changed without a configuration change.");
        Program.Require(computeCalls == 1, "watcher configuration was recomputed on an unchanged input.");
        Program.Require(watched.Name() == "direct" && watched.WatchKind() == WatchKind.Create, "watcher metadata mismatch.");
        WatchedFiles<int> clone = watched.Clone(1);
        Watchers clonedWatchers = clone.Watchers();
        Program.Require(computeCalls == 2, "clone did not run its own lazy computation.");
        Program.Require(
            clonedWatchers.WatcherID == "direct watcher 0",
            "same-configuration clone did not preserve upstream watcher ID semantics: " + clonedWatchers.WatcherID);

        string temporaryDirectory = Directory.CreateTempSubdirectory("tscs-watchbase-").FullName;
        try
        {
            string nativePath = System.IO.Path.GetFullPath(temporaryDirectory);
            (RootedPath rooted, bool ok) = TsPathUtil.TryRootedPathFromAbsolute(nativePath);
            Program.Require(ok, "temporary verifier directory did not root through TsPath.");
            RootedDirectoryPath existing = TsPathUtil.RootedDirectoryPathFromPath(rooted);
            RootedDirectoryPath missing = existing.ResolveDirectory("missing").ResolveDirectory("deep");

            Dictionary<RootedDirectoryPath, bool> fallback = WatchDesiredDirs.ResolveDesiredDirs(
                new Dictionary<RootedDirectoryPath, bool> { [missing] = true },
                OsVfs.FS());
            Program.Require(
                fallback.Count == 1 &&
                fallback.TryGetValue(existing, out bool fallbackRecursive) &&
                !fallbackRecursive,
                "real VFS overload did not resolve a missing directory to its non-recursive ancestor.");

            Dictionary<RootedDirectoryPath, bool> merged = WatchDesiredDirs.ResolveDesiredDirs(
                new Dictionary<RootedDirectoryPath, bool> { [existing] = true, [missing] = true },
                OsVfs.FS());
            Program.Require(
                merged.Count == 1 &&
                merged.TryGetValue(existing, out bool mergedRecursive) &&
                mergedRecursive,
                "real VFS overload did not retain recursive upgrade for a shared ancestor.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }

        string rebuilt = WatchPath.RebasePath("/root/a/file.ts", "/root/a", "/mounted");
        Program.Require(rebuilt == "/mounted/file.ts", "path rebase direct check failed.");
        Program.Require(!WatchPath.IsInDirectoryOrSelf("/root/a", "/root/ab/file.ts"), "directory boundary direct check failed.");
    }
}
