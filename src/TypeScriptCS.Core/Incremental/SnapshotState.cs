// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/snapshot.go
// English documentation is part of the TypeScriptCS port.

using System.Threading;
using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Stores the cached identity and declaration signature of one source file.</summary>
internal sealed class FileInfo
{
    internal FileInfo(
        string version = "",
        string signature = "",
        bool affectsGlobalScope = false,
        ModuleKind impliedNodeFormat = ModuleKind.None)
    {
        Version = version;
        Signature = signature;
        AffectsGlobalScope = affectsGlobalScope;
        ImpliedNodeFormat = impliedNodeFormat;
    }

    internal string Version { get; }

    internal string Signature { get; private set; }

    internal bool AffectsGlobalScope { get; }

    internal ModuleKind ImpliedNodeFormat { get; }

    internal void SetSignature(string signature) => Signature = signature;
}

/// <summary>Identifies the output classes tracked by an incremental snapshot.</summary>
[Flags]
internal enum FileEmitKind : uint
{
    None = 0,
    Js = 1u << 0,
    JsMap = 1u << 1,
    JsInlineMap = 1u << 2,
    DtsErrors = 1u << 3,
    DtsEmit = 1u << 4,
    DtsMap = 1u << 5,
    Dts = DtsErrors | DtsEmit,
    AllJs = Js | JsMap | JsInlineMap,
    AllDtsEmit = DtsEmit | DtsMap,
    AllDts = Dts | DtsMap,
    All = AllJs | AllDts,
}

/// <summary>Holds declaration emit signatures with and without declaration maps.</summary>
internal sealed class EmitSignature
{
    internal EmitSignature(string signature = "", string[]? signatureWithDifferentOptions = null)
    {
        Signature = signature;
        SignatureWithDifferentOptions = signatureWithDifferentOptions;
    }

    internal string Signature { get; private set; }

    internal string[]? SignatureWithDifferentOptions { get; }

    internal EmitSignature GetNewEmitSignature(CompilerOptions oldOptions, CompilerOptions newOptions)
    {
        if (oldOptions.DeclarationMap.IsTrue() == newOptions.DeclarationMap.IsTrue())
        {
            return this;
        }

        if (SignatureWithDifferentOptions is null)
        {
            return new EmitSignature(signatureWithDifferentOptions: [Signature]);
        }

        return new EmitSignature(signature: SignatureWithDifferentOptions[0]);
    }
}

/// <summary>Stores resolved snapshot diagnostics with file paths instead of file IDs.</summary>
internal sealed class BuildInfoDiagnosticWithFileName
{
    internal PathKey File { get; set; }

    internal bool NoFile { get; set; }

    internal int Pos { get; set; }

    internal int End { get; set; }

    internal int Code { get; set; }

    internal Category Category { get; set; }

    internal string Source { get; set; } = string.Empty;

    internal string MessageText { get; set; } = string.Empty;

    internal Key MessageKey { get; set; }

    internal string[]? MessageArgs { get; set; }

    internal BuildInfoDiagnosticWithFileName[]? MessageChain { get; set; }

    internal BuildInfoDiagnosticWithFileName[]? RelatedInformation { get; set; }

    internal bool ReportsUnnecessary { get; set; }

    internal bool ReportsDeprecated { get; set; }

    internal bool SkippedOnNoEmit { get; set; }

    internal RepopulateDiagnosticInfo? RepopulateInfo { get; set; }
}

/// <summary>Stores either materialized AST diagnostics or serialized diagnostics awaiting conversion.</summary>
internal sealed class DiagnosticsOrBuildInfoDiagnosticsWithFileName
{
    internal Diagnostic[]? Diagnostics { get; set; }

    internal BuildInfoDiagnosticWithFileName[]? BuildInfoDiagnostics { get; set; }
}

/// <summary>Maintains forward references and lazily constructs the reverse reference graph.</summary>
internal sealed class ReferenceMap
{
    private readonly SyncMap<PathKey, Set<PathKey>> _references = new();
    private readonly Lazy<Dictionary<PathKey, Set<PathKey>>> _referencedBy;

    internal ReferenceMap()
    {
        _referencedBy = new Lazy<Dictionary<PathKey, Set<PathKey>>>(
            BuildReferencedBy,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal void StoreReferences(PathKey path, Set<PathKey> references) =>
        _references.Store(path, references);

    internal (Set<PathKey>? References, bool Ok) GetReferences(PathKey path)
    {
        var (references, ok) = _references.Load(path);
        return (references, ok);
    }

    internal IEnumerable<PathKey> GetPathsWithReferences() => _references.Keys().ToArray();

    internal IEnumerable<PathKey> GetReferencedBy(PathKey path)
    {
        if (_referencedBy.Value.TryGetValue(path, out Set<PathKey>? references))
        {
            return references.Keys() ?? [];
        }

        return [];
    }

    private Dictionary<PathKey, Set<PathKey>> BuildReferencedBy()
    {
        var referencedBy = new Dictionary<PathKey, Set<PathKey>>();
        _references.Range((key, value) =>
        {
            foreach (PathKey reference in value.Keys() ?? [])
            {
                if (!referencedBy.TryGetValue(reference, out Set<PathKey>? set))
                {
                    set = new Set<PathKey>();
                    referencedBy[reference] = set;
                }

                set.Add(key);
            }

            return true;
        });
        return referencedBy;
    }
}

/// <summary>Stores the complete incremental compilation state reconstructed from build info.</summary>
internal sealed class Snapshot
{
    private int _buildInfoEmitPending;

    internal SyncMap<PathKey, FileInfo> FileInfos { get; } = new();

    internal CompilerOptions Options { get; set; } = new();

    internal ReferenceMap ReferencedMap { get; } = new();

    internal SyncMap<PathKey, DiagnosticsOrBuildInfoDiagnosticsWithFileName> SemanticDiagnosticsPerFile { get; } = new();

    internal SyncMap<PathKey, DiagnosticsOrBuildInfoDiagnosticsWithFileName> EmitDiagnosticsPerFile { get; } = new();

    internal SyncSet<PathKey> ChangedFilesSet { get; set; } = new();

    internal SyncMap<PathKey, FileEmitKind> AffectedFilesPendingEmit { get; } = new();

    internal RootedFilePath LatestChangedDtsFile { get; set; }

    internal SyncMap<PathKey, EmitSignature> EmitSignatures { get; } = new();

    internal Tristate HasErrors { get; set; } = Tristate.TSUnknown;

    internal bool HasSemanticErrors { get; set; }

    internal bool CheckPending { get; set; }

    internal RootedFilePath[]? PackageJsons { get; set; }

    internal RootedFilePath[]? MissingPackageJsons { get; set; }

    internal PathKey[] FileOrder { get; set; } = [];

    internal bool BuildInfoEmitPending => Volatile.Read(ref _buildInfoEmitPending) != 0;

    internal Tristate HasErrorsFromOldState { get; set; }

    internal bool HasSemanticErrorsFromOldState { get; set; }

    internal RootedFilePath[]? PackageJsonsFromOldState { get; set; }

    internal RootedFilePath[]? MissingPackageJsonsFromOldState { get; set; }

    internal bool HasChangedDtsFile { get; set; }

    internal bool HasEmitDiagnostics { get; set; }

    internal bool HashWithText { get; set; }

    internal void StoreBuildInfoEmitPending(bool value) =>
        Volatile.Write(ref _buildInfoEmitPending, value ? 1 : 0);

    internal void AddFileToChangeSet(PathKey filePath)
    {
        ChangedFilesSet.Add(filePath);
        StoreBuildInfoEmitPending(true);
    }

    internal void AddFileToAffectedFilesPendingEmit(PathKey filePath, FileEmitKind emitKind)
    {
        var (existingKind, _) = AffectedFilesPendingEmit.Load(filePath);
        AffectedFilesPendingEmit.Store(filePath, existingKind | emitKind);
        if ((emitKind & FileEmitKind.DtsErrors) != 0)
        {
            EmitDiagnosticsPerFile.Delete(filePath);
        }

        StoreBuildInfoEmitPending(true);
    }

    internal string ComputeHash(string text) => IncrementalHash.ComputeHash(text, HashWithText);

    internal bool CanUseIncrementalState()
    {
        if (!Options.IsIncremental() && Options.Build.IsTrue())
        {
            return false;
        }

        return true;
    }
}

/// <summary>Computes the output categories described by the supplied compiler options.</summary>
internal static class FileEmitKinds
{
    internal static FileEmitKind GetFileEmitKind(CompilerOptions options)
    {
        FileEmitKind result = FileEmitKind.Js;
        if (options.SourceMap.IsTrue())
        {
            result |= FileEmitKind.JsMap;
        }

        if (options.InlineSourceMap.IsTrue())
        {
            result |= FileEmitKind.JsInlineMap;
        }

        if (options.GetEmitDeclarations())
        {
            result |= FileEmitKind.Dts;
        }

        if (options.DeclarationMap.IsTrue())
        {
            result |= FileEmitKind.DtsMap;
        }

        if (options.EmitDeclarationOnly.IsTrue())
        {
            result &= FileEmitKind.AllDts;
        }

        return result;
    }

    internal static FileEmitKind GetPendingEmitKindWithOptions(CompilerOptions options, CompilerOptions oldOptions)
    {
        FileEmitKind oldEmitKind = GetFileEmitKind(oldOptions);
        FileEmitKind newEmitKind = GetFileEmitKind(options);
        return GetPendingEmitKind(newEmitKind, oldEmitKind);
    }

    internal static FileEmitKind GetPendingEmitKind(FileEmitKind emitKind, FileEmitKind oldEmitKind)
    {
        if (oldEmitKind == emitKind)
        {
            return FileEmitKind.None;
        }

        if (oldEmitKind == FileEmitKind.None || emitKind == FileEmitKind.None)
        {
            return emitKind;
        }

        FileEmitKind diff = oldEmitKind ^ emitKind;
        FileEmitKind result = FileEmitKind.None;
        if ((diff & FileEmitKind.AllJs) != 0)
        {
            result |= emitKind & FileEmitKind.AllJs;
        }

        if ((diff & FileEmitKind.DtsErrors) != 0)
        {
            result |= emitKind & FileEmitKind.AllDts;
        }

        if ((diff & FileEmitKind.AllDtsEmit) != 0)
        {
            result |= emitKind & FileEmitKind.AllDtsEmit;
        }

        return result;
    }
}
