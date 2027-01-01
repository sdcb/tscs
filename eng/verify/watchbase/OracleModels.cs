// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Shared differential input and output records for the Watchbase verifier.

namespace WatchbaseVerifier;

internal sealed class OracleInput
{
    public EventCase[] EventCases { get; set; } = [];
    public PathRuleCase[] PathRuleCases { get; set; } = [];
    public DirSetCase[] DirSetCases { get; set; } = [];
    public DesiredCase[] DesiredCases { get; set; } = [];
    public ReconcileCase[] ReconcileCases { get; set; } = [];
    public AccumulatorCase[] AccumulatorCases { get; set; } = [];
    public string[] IgnorePaths { get; set; } = [];
    public string[] CanWatchDirs { get; set; } = [];
    public string[][] RootComponents { get; set; } = [];
    public MapperCase[] MapperCases { get; set; } = [];
    public TypingsCase[] TypingsCases { get; set; } = [];
    public WatchedFilesCase[] WatchedFilesCases { get; set; } = [];
    public RecursiveWatcherCase[] RecursiveWatcherCases { get; set; } = [];
    public WatcherSpec[] RegistryWatchers { get; set; } = [];
    public RegistryOp[] RegistryOps { get; set; } = [];
    public string[] UriPaths { get; set; } = [];
}

internal sealed class OracleOutput
{
    public FswatchOutput Fswatch { get; set; } = new();
    public WatchManagerOutput WatchManager { get; set; } = new();
    public ProjectOutput Project { get; set; } = new();
}

internal sealed class EventOp
{
    public string Op { get; set; } = "";
    public string Path { get; set; } = "";
    public ulong Seq { get; set; }
    public string Message { get; set; } = "";
}

internal sealed class EventCase
{
    public string Name { get; set; } = "";
    public EventOp[] Ops { get; set; } = [];
    public ulong[] DrainFor { get; set; } = [];
}

internal sealed class EventSnapshot
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "";
    public bool IncludedWatchRoot { get; set; }
}

internal sealed class EventCaseResult
{
    public string Name { get; set; } = "";
    public int Size { get; set; }
    public ulong Sequence { get; set; }
    public bool HasError { get; set; }
    public string Error { get; set; } = "";
    public EventSnapshot[] Events { get; set; } = [];
    public EventSnapshot[] DrainedEvents { get; set; } = [];
    public string DrainedError { get; set; } = "";
    public EventSnapshot[][] Sequences { get; set; } = [];
    public int AfterSize { get; set; }
    public bool AfterHasError { get; set; }
    public string AfterError { get; set; } = "";
    public EventSnapshot[] AfterEvents { get; set; } = [];
}

internal sealed class PathRuleCase
{
    public string Name { get; set; } = "";
    public string Dir { get; set; } = "";
    public string Path { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Root { get; set; } = "";
    public string Suffix { get; set; } = "";
}

internal sealed class PathRuleResult
{
    public string Name { get; set; } = "";
    public bool InDirectoryOrSelf { get; set; }
    public bool DirectChild { get; set; }
    public string Rebased { get; set; } = "";
    public string Joined { get; set; } = "";
}

internal sealed class FswatchOutput
{
    public EventCaseResult[] EventCases { get; set; } = [];
    public PathRuleResult[] PathRuleResults { get; set; } = [];
}

internal sealed class BoolEntry
{
    public string Path { get; set; } = "";
    public bool Recursive { get; set; }
}

internal sealed class DirSetCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public BoolEntry[] Ops { get; set; } = [];
    public string[] Queries { get; set; } = [];
}

internal sealed class DirSetResult
{
    public string Name { get; set; } = "";
    public BoolEntry[] Dirs { get; set; } = [];
    public bool[] Covered { get; set; } = [];
}

internal sealed class DesiredCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public string[] Existing { get; set; } = [];
    public string[] FoldExisting { get; set; } = [];
    public BoolEntry[] Desired { get; set; } = [];
    public BoolEntry[][]? AllowedResolved { get; set; }
}

internal sealed class DesiredResult
{
    public string Name { get; set; } = "";
    public BoolEntry[] Resolved { get; set; } = [];
}

internal sealed class ReconcileStep
{
    public BoolEntry[] Desired { get; set; } = [];
}

internal sealed class ReconcileCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public ReconcileStep[] Steps { get; set; } = [];
    public string[] Queries { get; set; } = [];
}

internal sealed class ReconcileStepResult
{
    public BoolEntry[] CreateRequests { get; set; } = [];
    public BoolEntry[] Watched { get; set; } = [];
    public bool[] UnderWatch { get; set; } = [];
}

internal sealed class ReconcileResult
{
    public string Name { get; set; } = "";
    public ReconcileStepResult[] Steps { get; set; } = [];
}

internal sealed class AccumulateEvent
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "";
}

internal sealed class AccumulateOp
{
    public string Op { get; set; } = "";
    public AccumulateEvent[] Events { get; set; } = [];
}

internal sealed class AccumulatorCase
{
    public string Name { get; set; } = "";
    public AccumulateOp[] Ops { get; set; } = [];
}

internal sealed class ChangedEvent
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "";
}

internal sealed class AccumulateOpResult
{
    public ChangedEvent[] Changed { get; set; } = [];
    public bool Overflow { get; set; }
}

internal sealed class AccumulateResult
{
    public string Name { get; set; } = "";
    public AccumulateOpResult[] Ops { get; set; } = [];
}

internal sealed class WatchManagerOutput
{
    public DirSetResult[] DirSetCases { get; set; } = [];
    public DesiredResult[] DesiredCases { get; set; } = [];
    public ReconcileResult[] ReconcileCases { get; set; } = [];
    public AccumulateResult[] AccumulatorCases { get; set; } = [];
    public bool[] IgnoreResults { get; set; } = [];
    public bool[] CanWatchResults { get; set; } = [];
    public int[] RootLengths { get; set; } = [];
}

internal sealed class MapperCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public string Workspace { get; set; } = "";
    public string Lib { get; set; } = "";
    public string Project { get; set; } = "";
    public string[] Files { get; set; } = [];
}

internal sealed class PatternsResult
{
    public string Name { get; set; } = "";
    public string[]? Patterns { get; set; }
    public string[] DirectoriesOutside { get; set; } = [];
    public string[] Ignored { get; set; } = [];
}

internal sealed class TypingsCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public string TypingsLocation { get; set; } = "";
    public string Workspace { get; set; } = "";
    public string[] Files { get; set; } = [];
}

internal sealed class WatchedFilesCase
{
    public string Name { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public bool RelativeCapability { get; set; }
    public uint Kind { get; set; }
    public string Workspace { get; set; } = "";
    public string[] Files { get; set; } = [];
}

internal sealed class WatchedFilesResult
{
    public string Name { get; set; } = "";
    public string[] WorkspaceWatchers { get; set; } = [];
    public string[] OutsideWatchers { get; set; } = [];
    public string[] Ignored { get; set; } = [];
}

internal sealed class RecursiveWatcherCase
{
    public string Name { get; set; } = "";
    public string Directory { get; set; } = "";
    public bool Relative { get; set; }
    public uint Kind { get; set; }
}

internal sealed class RecursiveWatcherResult
{
    public string Name { get; set; } = "";
    public string Pattern { get; set; } = "";
    public string BaseUri { get; set; } = "";
    public bool Relative { get; set; }
    public uint Kind { get; set; }
}

internal sealed class WatcherSpec
{
    public string Pattern { get; set; } = "";
    public bool Relative { get; set; }
    public string RelativeBase { get; set; } = "";
    public string RelativePattern { get; set; } = "";
    public uint Kind { get; set; }
    public bool KindSet { get; set; }
}

internal sealed class RegistryOp
{
    public string Op { get; set; } = "";
    public int Index { get; set; }
    public string WatcherId { get; set; } = "";
}

internal sealed class RegistryResult
{
    public string Op { get; set; } = "";
    public bool Bool { get; set; }
    public string Id { get; set; } = "";
    public bool Removed { get; set; }
}

internal sealed class UriResult
{
    public string Path { get; set; } = "";
    public string Uri { get; set; } = "";
}

internal sealed class ProjectOutput
{
    public PatternsResult[] MapperCases { get; set; } = [];
    public PatternsResult[] TypingsCases { get; set; } = [];
    public WatchedFilesResult[] WatchedFilesCases { get; set; } = [];
    public RecursiveWatcherResult[] RecursiveWatcherCases { get; set; } = [];
    public RegistryResult[] RegistryResults { get; set; } = [];
    public UriResult[] UriResults { get; set; } = [];
}
