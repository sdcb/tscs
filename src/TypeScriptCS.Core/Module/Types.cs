// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/types.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# value and reference types preserving Go zero
// values, extension-bit order, diagnostic slice identity, and nil semantics.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Module;

/// <summary>Selects package.json and node-style features honored by resolution.</summary>
[Flags]
internal enum NodeResolutionFeatures : int
{
    None = 0,
    Imports = 1 << 0,
    SelfName = 1 << 1,
    Exports = 1 << 2,
    ExportsPatternTrailers = 1 << 3,
    ImportsPatternRoot = 1 << 4,
    All = Imports | SelfName | Exports | ExportsPatternTrailers | ImportsPatternRoot,
    Node16Default = Imports | SelfName | Exports | ExportsPatternTrailers,
    NodeNextDefault = All,
    BundlerDefault = Imports | SelfName | Exports | ExportsPatternTrailers | ImportsPatternRoot,
}

/// <summary>Identifies a resolved package and its optional peer-dependency suffix.</summary>
internal struct PackageId : IEquatable<PackageId>
{
    private string? _name;
    private string? _subModuleName;
    private string? _version;
    private string? _peerDependencies;

    internal string Name
    {
        get => _name ?? string.Empty;
        set => _name = value ?? string.Empty;
    }

    internal string SubModuleName
    {
        get => _subModuleName ?? string.Empty;
        set => _subModuleName = value ?? string.Empty;
    }

    internal string Version
    {
        get => _version ?? string.Empty;
        set => _version = value ?? string.Empty;
    }

    internal string PeerDependencies
    {
        get => _peerDependencies ?? string.Empty;
        set => _peerDependencies = value ?? string.Empty;
    }

    /// <summary>Returns <c>packageName@versionPeerDependencies</c>.</summary>
    public override string ToString() => PackageName() + "@" + Version + PeerDependencies;

    /// <summary>Returns the package name with a slash-separated submodule when present.</summary>
    internal string PackageName()
        => SubModuleName.Length != 0 ? Name + "/" + SubModuleName : Name;

    public bool Equals(PackageId other)
        => string.Equals(Name, other.Name, StringComparison.Ordinal) &&
            string.Equals(SubModuleName, other.SubModuleName, StringComparison.Ordinal) &&
            string.Equals(Version, other.Version, StringComparison.Ordinal) &&
            string.Equals(PeerDependencies, other.PeerDependencies, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PackageId other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            StringComparer.Ordinal.GetHashCode(Name),
            StringComparer.Ordinal.GetHashCode(SubModuleName),
            StringComparer.Ordinal.GetHashCode(Version),
            StringComparer.Ordinal.GetHashCode(PeerDependencies));

    public static bool operator ==(PackageId left, PackageId right) => left.Equals(right);

    public static bool operator !=(PackageId left, PackageId right) => !left.Equals(right);
}

/// <summary>Contains the result of resolving a module name.</summary>
internal sealed class ResolvedModule
{
    private string? _extension;

    internal Diagnostic[]? ResolutionDiagnostics { get; set; }
    internal RootedFilePath ResolvedFileName { get; set; }
    internal PathKey ResolvedPath { get; set; }
    internal RootedFilePath OriginalPath { get; set; }

    internal string Extension
    {
        get => _extension ?? string.Empty;
        set => _extension = value ?? string.Empty;
    }

    internal bool ResolvedUsingTsExtension { get; set; }
    internal bool ResolvedUsingExtraExtensions { get; set; }
    internal bool IsExternalLibraryImport { get; set; }
    internal bool IsCustomResolution { get; set; }
    internal PackageId PackageId { get; set; }
    internal RootedFilePath AlternateResult { get; set; }
    internal RootedFilePath UnclaimedContentMapperFile { get; set; }
}

/// <summary>Contains the result of resolving a type-reference directive.</summary>
internal sealed class ResolvedTypeReferenceDirective
{
    internal Diagnostic[]? ResolutionDiagnostics { get; set; }
    internal bool Primary { get; set; }
    internal RootedFilePath ResolvedFileName { get; set; }
    internal PathKey ResolvedPath { get; set; }
    internal RootedFilePath OriginalPath { get; set; }
    internal PackageId PackageId { get; set; }
    internal bool IsExternalLibraryImport { get; set; }
}

/// <summary>Provides checks matching the upstream pointer methods.</summary>
internal static class ResolvedResultExtensions
{
    /// <summary>Returns true only for a non-null result with a non-empty resolved file name.</summary>
    internal static bool IsResolved(this ResolvedModule? resolvedModule)
        => resolvedModule is not null && resolvedModule.ResolvedFileName.Value.Length != 0;

    /// <summary>Returns whether a type-reference result has a non-empty file name; null faults as in Go.</summary>
    internal static bool IsResolved(this ResolvedTypeReferenceDirective resolvedDirective)
        => resolvedDirective.ResolvedFileName.Value.Length != 0;
}

/// <summary>Bit flags selecting implementation, declaration, and JSON file extensions.</summary>
[Flags]
internal enum Extensions : int
{
    None = 0,
    TypeScript = 1 << 0,
    JavaScript = 1 << 1,
    Declaration = 1 << 2,
    Json = 1 << 3,
    ImplementationFiles = TypeScript | JavaScript,
}

/// <summary>Implements the upstream Extensions.String and Extensions.Array methods.</summary>
internal static class ExtensionsFormatting
{
    /// <summary>Returns comma-separated category names in upstream bit order.</summary>
    internal static string String(this Extensions extensions)
    {
        var result = new List<string>(4);
        if ((extensions & Extensions.TypeScript) != 0)
        {
            result.Add("TypeScript");
        }
        if ((extensions & Extensions.JavaScript) != 0)
        {
            result.Add("JavaScript");
        }
        if ((extensions & Extensions.Declaration) != 0)
        {
            result.Add("Declaration");
        }
        if ((extensions & Extensions.Json) != 0)
        {
            result.Add("JSON");
        }
        return string.Join(", ", result);
    }

    /// <summary>Returns a new array of extensions in the upstream category order.</summary>
    internal static string[] Array(this Extensions extensions)
    {
        var result = new List<string>();
        if ((extensions & Extensions.TypeScript) != 0)
        {
            result.AddRange(TsPathApi.SupportedTSImplementationExtensions);
        }
        if ((extensions & Extensions.JavaScript) != 0)
        {
            result.AddRange(TsPathApi.SupportedJSExtensionsFlat);
        }
        if ((extensions & Extensions.Declaration) != 0)
        {
            result.AddRange(TsPathApi.SupportedDeclarationExtensions);
        }
        if ((extensions & Extensions.Json) != 0)
        {
            result.Add(TsPathApi.ExtensionJson);
        }
        return result.ToArray();
    }
}

/// <summary>Pairs a resolution trace message template with its unformatted arguments.</summary>
internal readonly struct DiagAndArgs
{
    internal DiagAndArgs(Message? message, object?[]? args)
    {
        Message = message;
        Args = args;
    }

    /// <summary>Gets the diagnostic message template.</summary>
    internal Message? Message { get; }

    /// <summary>Gets the argument slice; null and empty remain distinct.</summary>
    internal object?[]? Args { get; }
}

/// <summary>Collects resolution trace entries when trace resolution is enabled.</summary>
internal sealed class Tracer
{
    private List<DiagAndArgs>? _traces;

    /// <summary>Appends one trace entry with a Go-nil argument slice.</summary>
    internal void Write(Message diagnostic)
    {
        Append(diagnostic, null);
    }

    /// <summary>Appends one trace entry with the supplied argument slice.</summary>
    internal void Write(Message diagnostic, params object?[] args)
    {
        Append(diagnostic, args);
    }

    /// <summary>Returns collected traces, or null when no trace was written.</summary>
    internal DiagAndArgs[]? GetTraces() => _traces?.ToArray();

    private void Append(Message diagnostic, object?[]? args)
    {
        _traces ??= new List<DiagAndArgs>();
        _traces.Add(new DiagAndArgs(diagnostic, args));
    }
}
