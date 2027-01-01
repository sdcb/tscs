// Licensed under the Apache License, Version 2.0.
// Original migration tooling; this file does not port an upstream function.

namespace TypeScriptCS.Eng.Port;

internal sealed class InventoryStats
{
    public int Packages { get; set; }
    public int Files { get; set; }
    public int ProductionFiles { get; set; }
    public int ProductionCodeFiles { get; set; }
    public int TestFiles { get; set; }
    public int GeneratedFiles { get; set; }
    public int BuildIgnoredFiles { get; set; }
    public long Bytes { get; set; }
    public long Lines { get; set; }
    public long ProductionLines { get; set; }
    public int Functions { get; set; }
    public int FunctionDeclarations { get; set; }
    public int Methods { get; set; }
    public int ProductionFunctions { get; set; }
    public int ProductionFunctionDeclarations { get; set; }
    public int ProductionMethods { get; set; }
    public int ExportedFunctions { get; set; }
    public int ProductionExportedFunctions { get; set; }
    public int TestFileFunctions { get; set; }
    public int InternalDependencyEdges { get; set; }
}

internal sealed class PackageStats
{
    public int Files { get; set; }
    public int ProductionFiles { get; set; }
    public int ProductionCodeFiles { get; set; }
    public int TestFiles { get; set; }
    public int GeneratedFiles { get; set; }
    public int BuildIgnoredFiles { get; set; }
    public long Bytes { get; set; }
    public long Lines { get; set; }
    public long ProductionLines { get; set; }
    public int Functions { get; set; }
    public int FunctionDeclarations { get; set; }
    public int Methods { get; set; }
    public int ProductionFunctions { get; set; }
    public int ProductionFunctionDeclarations { get; set; }
    public int ProductionMethods { get; set; }
    public int ExportedFunctions { get; set; }
    public int ProductionExportedFunctions { get; set; }
    public int TestFileFunctions { get; set; }
}

internal sealed class PackageDependencies
{
    public List<string> Internal { get; set; } = [];
    public List<string> Module { get; set; } = [];
    public List<string> External { get; set; } = [];
    public List<string> StandardLibrary { get; set; } = [];
}

internal sealed class StatusCount
{
    public string Status { get; set; } = "unverified";
    public int Packages { get; set; }
}

internal sealed class LockCoverage
{
    public string DefaultStatus { get; set; } = "unverified";
    public List<StatusCount> Counts { get; set; } = [];
    public List<LockPackage> Packages { get; set; } = [];
}

internal sealed class LockPackage
{
    public string Id { get; set; } = "";
    public string SourceHash { get; set; } = "";
    public string Status { get; set; } = "unverified";
    public int Files { get; set; }
    public int Functions { get; set; }
    public int Methods { get; set; }
    public int InternalDependencyCount { get; set; }
    public int ProductionCodeFiles { get; set; }
    public long ProductionLines { get; set; }
    public int ProductionFunctions { get; set; }
    public int ProductionFunctionDeclarations { get; set; }
    public int ProductionMethods { get; set; }
}

internal sealed class LockUpstream
{
    public string Repository { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Commit { get; set; } = "";
    public string Module { get; set; } = "";
    public string GoVersion { get; set; } = "";
    public string SourceRoot { get; set; } = "tsc/internal";
    public string SourceHash { get; set; } = "";
    public InventoryStats Stats { get; set; } = new();
}

internal sealed class ArtifactSummary
{
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
}

internal sealed class LockDocument
{
    public int SchemaVersion { get; set; }
    public string Tool { get; set; } = "eng/port/UpstreamInventory.csproj";
    public LockUpstream Upstream { get; set; } = new();
    public LockCoverage Coverage { get; set; } = new();
    public ArtifactSummary Artifact { get; set; } = new();
}

internal sealed class ManifestCoverage
{
    public string DefaultStatus { get; set; } = "unverified";
    public List<StatusCount> Counts { get; set; } = [];
}

internal sealed class InventoryManifest
{
    public int SchemaVersion { get; set; }
    public string Tool { get; set; } = "eng/port/UpstreamInventory.csproj";
    public LockUpstream Upstream { get; set; } = new();
    public ManifestCoverage Coverage { get; set; } = new();
    public List<PackageInventory> Packages { get; set; } = [];
}

internal sealed class PackageInventory
{
    public string Id { get; set; } = "";
    public List<string> Names { get; set; } = [];
    public string SourceHash { get; set; } = "";
    public string Status { get; set; } = "unverified";
    public PackageStats Stats { get; set; } = new();
    public PackageDependencies Dependencies { get; set; } = new();
    public List<FileInventory> Files { get; set; } = [];
}

internal sealed class FileInventory
{
    public string Path { get; set; } = "";
    public string Package { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
    public long Lines { get; set; }
    public string Status { get; set; } = "unverified";
    public bool Test { get; set; }
    public bool Generated { get; set; }
    public bool BuildIgnored { get; set; }
    public string? BuildConstraint { get; set; }
    public List<string> Imports { get; set; } = [];
    public List<FunctionInventory> Functions { get; set; } = [];
}

internal sealed class FunctionInventory
{
    public string Name { get; set; } = "";
    public string? Receiver { get; set; }
    public string Kind { get; set; } = "function";
    public int Line { get; set; }
    public bool Exported { get; set; }
    public string Status { get; set; } = "unverified";
}
