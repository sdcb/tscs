// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/cache.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated version-path selection and tracing,
// canonical package-directory ancestry, and immutable-base overlay caching to C#.

using TypeScriptCS.Collections;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using SemverVersion = TypeScriptCS.Semver.Version;
using VersionRange = TypeScriptCS.Semver.VersionRange;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.PackageJson;

/// <summary>Receives diagnostics produced while selecting version-specific type paths.</summary>
internal delegate void PackageJsonTrace(Message message, params object?[] args);

/// <summary>Represents one parsed package.json in the module resolver's information cache.</summary>
internal sealed partial class PackageJson
{
    // Upstream core.Version is the compiler version, fixed at 7.1.2 for this v7.1.2 port.
    private const string TypeScriptVersionText = "7.1.2";
    private const string TypeScriptVersionMajorMinor = "7.1";
    private static readonly SemverVersion TypeScriptVersion = SemverVersion.MustParse(TypeScriptVersionText);

    private readonly object _onceLock = new();
    private bool _versionInitialized;
    private VersionPaths _versionPaths;
    private List<DiagnosticAndArgs> _versionTraces = [];

    /// <summary>Gets or sets the parsed package.json fields.</summary>
    internal Fields Fields { get; set; } = new();

    /// <summary>Gets or sets the header field group.</summary>
    internal HeaderFields HeaderFields { get => Fields.HeaderFields; set => Fields.HeaderFields = value; }

    /// <summary>Gets or sets the path and export field group.</summary>
    internal PathFields PathFields { get => Fields.PathFields; set => Fields.PathFields = value; }

    /// <summary>Gets or sets the dependency field group.</summary>
    internal DependencyFields DependencyFields { get => Fields.DependencyFields; set => Fields.DependencyFields = value; }

    /// <summary>Gets or sets whether the containing package.json was parseable.</summary>
    internal bool Parseable { get; set; }

    /// <summary>Parses UTF-8 JSON bytes, allowing duplicate object member names as upstream does.</summary>
    internal static Fields Parse(byte[] data) => PackageJsonReader.ParseFields(data);

    /// <summary>Gets or sets the expected string <c>name</c> field.</summary>
    internal Expected<string> Name { get => Fields.Name; set => Fields.Name = value; }

    /// <summary>Gets or sets the expected string <c>version</c> field.</summary>
    internal Expected<string> Version { get => Fields.Version; set => Fields.Version = value; }

    /// <summary>Gets or sets the expected string <c>type</c> field.</summary>
    internal Expected<string> Type { get => Fields.Type; set => Fields.Type = value; }

    /// <summary>Gets or sets the expected string <c>tsconfig</c> field.</summary>
    internal Expected<string> TSConfig { get => Fields.TSConfig; set => Fields.TSConfig = value; }

    /// <summary>Gets or sets the expected string <c>main</c> field.</summary>
    internal Expected<string> Main { get => Fields.Main; set => Fields.Main = value; }

    /// <summary>Gets or sets the expected string <c>types</c> field.</summary>
    internal Expected<string> Types { get => Fields.Types; set => Fields.Types = value; }

    /// <summary>Gets or sets the expected string <c>typings</c> field.</summary>
    internal Expected<string> Typings { get => Fields.Typings; set => Fields.Typings = value; }

    /// <summary>Gets or sets the raw <c>typesVersions</c> JSON value.</summary>
    internal JSONValue TypesVersions { get => Fields.TypesVersions; set => Fields.TypesVersions = value; }

    /// <summary>Gets or sets the parsed <c>imports</c> value.</summary>
    internal ExportsOrImports Imports { get => Fields.Imports; set => Fields.Imports = value; }

    /// <summary>Gets or sets the parsed <c>exports</c> value.</summary>
    internal ExportsOrImports Exports { get => Fields.Exports; set => Fields.Exports = value; }

    /// <summary>Gets or sets the expected string map <c>dependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> Dependencies
    {
        get => Fields.Dependencies;
        set => Fields.Dependencies = value;
    }

    /// <summary>Gets or sets the expected string map <c>devDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> DevDependencies
    {
        get => Fields.DevDependencies;
        set => Fields.DevDependencies = value;
    }

    /// <summary>Gets or sets the expected string map <c>peerDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> PeerDependencies
    {
        get => Fields.PeerDependencies;
        set => Fields.PeerDependencies = value;
    }

    /// <summary>Gets or sets the expected string map <c>optionalDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> OptionalDependencies
    {
        get => Fields.OptionalDependencies;
        set => Fields.OptionalDependencies = value;
    }

    /// <summary>Gets or sets content mapper metadata decoded from <c>typescript.contentMapper</c>.</summary>
    internal Expected<ContentMapperFields> ContentMapper
    {
        get => Fields.ContentMapper;
        set => Fields.ContentMapper = value;
    }

    /// <summary>Returns whether any dependency field contains the supplied package name.</summary>
    internal bool HasDependency(string name) => Fields.HasDependency(name);

    /// <summary>Visits dependency entries until the callback returns false.</summary>
    internal void RangeDependencies(Func<string, string, string, bool> f) => Fields.RangeDependencies(f);

    /// <summary>Returns the union of runtime dependency names excluding devDependencies.</summary>
    internal Set<string> GetRuntimeDependencyNames() => Fields.GetRuntimeDependencyNames();

    /// <summary>Selects and caches version-specific type path mappings, replaying any trace records.</summary>
    internal VersionPaths GetVersionPaths(PackageJsonTrace? trace = null)
    {
        List<DiagnosticAndArgs> traces;
        lock (_onceLock)
        {
            if (!_versionInitialized)
            {
                InitializeVersionPaths();
                _versionInitialized = true;
            }

            traces = _versionTraces;
        }

        if (trace is not null)
        {
            foreach (DiagnosticAndArgs item in traces)
            {
                trace(item.Message, item.Args);
            }
        }

        return _versionPaths;
    }

    private void InitializeVersionPaths()
    {
        if (Fields.TypesVersions.Type == JSONValueType.NotPresent)
        {
            AddVersionTrace(
                DiagnosticMessages.XPackageJsonDoesNotHaveA0Field,
                new object?[] { "typesVersions" });
            return;
        }

        if (Fields.TypesVersions.Type != JSONValueType.Object)
        {
            AddVersionTrace(
                DiagnosticMessages.ExpectedTypeOf0FieldInPackageJsonToBe1Got2,
                new object?[]
                {
                    "typesVersions",
                    "object",
                    Fields.TypesVersions.Type.String(),
                });
            return;
        }

        AddVersionTrace(
            DiagnosticMessages.XPackageJsonHasATypesVersionsFieldWithVersionSpecificPathMappings,
            new object?[] { "typesVersions" });

        foreach (MapEntry<string, JSONValue> entry in Fields.TypesVersions.AsObject().Entries())
        {
            string key = entry.Key;
            JSONValue value = entry.Value;
            (VersionRange keyRange, bool ok) = VersionRange.TryParseVersionRange(key);
            if (!ok)
            {
                AddVersionTrace(
                    DiagnosticMessages.XPackageJsonHasATypesVersionsEntry0ThatIsNotAValidSemverRange,
                    new object?[] { key });
                continue;
            }

            if (keyRange.Test(TypeScriptVersion))
            {
                if (value.Type != JSONValueType.Object)
                {
                    AddVersionTrace(
                        DiagnosticMessages.ExpectedTypeOf0FieldInPackageJsonToBe1Got2,
                        new object?[]
                        {
                            "typesVersions['" + key + "']",
                            "object",
                            value.Type.String(),
                        });
                    return;
                }

                _versionPaths = new VersionPaths(key, value.AsObject());
                return;
            }
        }

        AddVersionTrace(
            DiagnosticMessages.XPackageJsonDoesNotHaveATypesVersionsEntryThatMatchesVersion0,
            new object?[] { TypeScriptVersionMajorMinor });
    }

    private void AddVersionTrace(Message message, object?[] args)
    {
        _versionTraces.Add(new DiagnosticAndArgs(message, args));
    }

    /// <summary>
    /// Calls the callback for a directory and its ancestors while advancing presentation and
    /// canonical identity together, stopping after visiting the global cache directory.
    /// </summary>
    internal static T ForEachAncestorDirectoryStoppingAtGlobalCache<T>(
        RootedDirectoryPath globalCache,
        PackageDirectory directory,
        Func<PackageDirectory, (T Result, bool Stop)> callback)
    {
        while (true)
        {
            (T result, bool stop) = callback(directory);
            if (stop || directory.AsDirectoryPath() == globalCache)
            {
                return result;
            }

            PackageDirectory parent = directory.Parent();
            if (parent == directory)
            {
                return default!;
            }

            directory = parent;
        }
    }

    private readonly struct DiagnosticAndArgs
    {
        internal DiagnosticAndArgs(Message message, object?[] args)
        {
            Message = message;
            Args = args;
        }

        internal Message Message { get; }

        internal object?[] Args { get; }
    }
}

/// <summary>Stores one selected <c>typesVersions</c> range and lazily projects its path arrays.</summary>
internal struct VersionPaths
{
    private readonly OrderedMap<string, JSONValue>? _pathsJSON;
    private OrderedMap<string, string[]>? _paths;
    private string? _version;

    internal VersionPaths(string version, OrderedMap<string, JSONValue> pathsJSON)
    {
        _version = version;
        _pathsJSON = pathsJSON;
        _paths = null;
    }

    /// <summary>Gets or sets the selected semantic version range text.</summary>
    internal string Version
    {
        readonly get => _version ?? string.Empty;
        set => _version = value;
    }

    /// <summary>Returns whether a non-empty version range and path object were selected.</summary>
    internal readonly bool Exists() => Version.Length != 0 && _pathsJSON is not null;

    /// <summary>Returns the selected path mappings, skipping non-array entries and retaining empty strings.</summary>
    internal OrderedMap<string, string[]>? GetPaths()
    {
        if (!Exists())
        {
            return null;
        }

        if (_paths is not null)
        {
            return _paths;
        }

        OrderedMap<string, JSONValue> pathsJSON = _pathsJSON!;
        OrderedMap<string, string[]> paths = OrderedMap<string, string[]>.CreateWithSizeHint(pathsJSON.Size());
        foreach (MapEntry<string, JSONValue> entry in pathsJSON.Entries())
        {
            JSONValue value = entry.Value;
            if (value.Type != JSONValueType.Array)
            {
                continue;
            }

            JSONValue[] valueArray = value.AsArray();
            string[] slice = new string[valueArray.Length];
            Array.Fill(slice, string.Empty);
            for (int i = 0; i < valueArray.Length; i++)
            {
                JSONValue path = valueArray[i];
                if (path.Type != JSONValueType.String)
                {
                    continue;
                }

                slice[i] = path.AsString();
            }

            paths.Set(entry.Key, slice);
        }

        _paths = paths;
        return _paths;
    }
}

/// <summary>Pairs a rooted directory presentation with its canonical path key.</summary>
internal readonly struct PackageDirectory : IEquatable<PackageDirectory>
{
    private readonly RootedDirectoryPath _name;
    private readonly PathKey _key;

    private PackageDirectory(RootedDirectoryPath name, PathKey key)
    {
        _name = name;
        _key = key;
    }

    /// <summary>Creates a package directory under the supplied canonicalization policy.</summary>
    internal static PackageDirectory NewPackageDirectory(
        RootedDirectoryPath directory,
        CaseSensitivity caseSensitivity)
    {
        return new PackageDirectory(directory, caseSensitivity.PathKey(directory.AsPath()));
    }

    /// <summary>Returns the directory path preserving its original presentation.</summary>
    internal string String() => _name.AsString();

    /// <summary>Returns the directory path preserving its original presentation.</summary>
    public override string ToString() => String();

    /// <summary>Returns the rooted directory path preserving its original presentation.</summary>
    internal readonly RootedDirectoryPath AsDirectoryPath() => _name;

    /// <summary>Returns the canonical identity key.</summary>
    internal readonly PathKey PathKey() => _key;

    /// <summary>Returns the parent directory or this value at a filesystem root.</summary>
    internal readonly PackageDirectory Parent()
    {
        RootedDirectoryPath parentName = new(TsPathApi.GetDirectoryPathFromNormalized(_name.AsString()));
        if (parentName == _name)
        {
            return this;
        }

        return new PackageDirectory(parentName, _key.Parent());
    }

    /// <summary>Resolves a file beneath this package directory.</summary>
    internal readonly RootedFilePath ResolveFile(string path) => _name.ResolveFile(path);

    public bool Equals(PackageDirectory other) => _name == other._name && _key == other._key;

    public override bool Equals(object? obj) => obj is PackageDirectory other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_name, _key);

    public static bool operator ==(PackageDirectory left, PackageDirectory right) => left.Equals(right);

    public static bool operator !=(PackageDirectory left, PackageDirectory right) => !left.Equals(right);
}

/// <summary>Stores the cached directory existence and parsed package.json contents.</summary>
internal sealed class InfoCacheEntry
{
    /// <summary>Gets or sets the directory presentation associated with this entry.</summary>
    internal PackageDirectory PackageDirectory { get; set; }

    /// <summary>Gets or sets whether the package directory exists.</summary>
    internal bool DirectoryExists { get; set; }

    /// <summary>Gets or sets the parsed package.json, or null when unavailable.</summary>
    internal PackageJson? Contents { get; set; }

    /// <summary>Returns whether package.json contents exist in this entry, including negative entries.</summary>
    internal bool Exists() => Contents is not null;

    /// <summary>Returns the cached package.json contents, or null.</summary>
    internal PackageJson? GetContents() => Contents;

    /// <summary>
    /// Returns this entry when its package directory matches the caller's presentation;
    /// otherwise returns a shallow copy corrected to the caller's package directory.
    /// </summary>
    internal InfoCacheEntry WithPackageDirectory(PackageDirectory packageDirectory)
    {
        if (PackageDirectory == packageDirectory)
        {
            return this;
        }

        return new InfoCacheEntry
        {
            PackageDirectory = packageDirectory,
            DirectoryExists = DirectoryExists,
            Contents = Contents,
        };
    }
}

/// <summary>Reads and records package.json entries using an immutable base and concurrent overlay.</summary>
internal sealed class InfoCache
{
    private Dictionary<PathKey, InfoCacheEntry?>? _base;
    private readonly SyncMap<PathKey, InfoCacheEntry?> _added = new();
    private readonly CaseSensitivity _caseSensitivity;

    /// <summary>Creates an empty cache using the supplied path canonicalization policy.</summary>
    internal InfoCache(CaseSensitivity caseSensitivity)
    {
        _caseSensitivity = caseSensitivity;
    }

    /// <summary>Creates an empty cache using the supplied path canonicalization policy.</summary>
    internal static InfoCache NewInfoCache(CaseSensitivity caseSensitivity) => new(caseSensitivity);

    /// <summary>Flattens the base map and concurrent overlay into a new independent cache.</summary>
    internal InfoCache Clone()
    {
        Dictionary<PathKey, InfoCacheEntry?>? baseMap = _base is null
            ? null
            : new Dictionary<PathKey, InfoCacheEntry?>(_base);
        _added.Range((PathKey key, InfoCacheEntry? value) =>
        {
            baseMap ??= new Dictionary<PathKey, InfoCacheEntry?>();
            baseMap[key] = value;
            return true;
        });

        return new InfoCache(_caseSensitivity) { _base = baseMap };
    }

    /// <summary>Creates a package directory descriptor under this cache's case policy.</summary>
    internal PackageDirectory PackageDirectory(RootedDirectoryPath directory)
    {
        return TypeScriptCS.PackageJson.PackageDirectory.NewPackageDirectory(directory, _caseSensitivity);
    }

    /// <summary>Returns the path canonicalization policy used by this cache.</summary>
    internal CaseSensitivity CaseSensitivity() => _caseSensitivity;

    /// <summary>Gets an entry from the immutable base or concurrent overlay, or null when absent.</summary>
    internal InfoCacheEntry? Get(PackageDirectory directory)
    {
        PathKey key = directory.PathKey();
        if (_base is not null && _base.TryGetValue(key, out InfoCacheEntry? existing))
        {
            return existing;
        }

        (InfoCacheEntry? value, _) = _added.Load(key);
        return value;
    }

    /// <summary>Records an entry with first-writer-wins semantics and returns the winning entry.</summary>
    internal InfoCacheEntry? Set(PackageDirectory directory, InfoCacheEntry? info)
    {
        PathKey key = directory.PathKey();
        if (_base is not null && _base.TryGetValue(key, out InfoCacheEntry? existing))
        {
            return existing;
        }

        (InfoCacheEntry? actual, _) = _added.LoadOrStore(key, info);
        return actual;
    }

    /// <summary>Visits base entries and then overlay entries until the callback returns false.</summary>
    internal void Range(Func<PathKey, InfoCacheEntry?, bool> f)
    {
        if (_base is not null)
        {
            foreach (KeyValuePair<PathKey, InfoCacheEntry?> entry in _base)
            {
                if (!f(entry.Key, entry.Value))
                {
                    return;
                }
            }
        }

        _added.Range(f);
    }
}
