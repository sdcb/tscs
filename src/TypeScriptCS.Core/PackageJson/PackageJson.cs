// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/packagejson.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the typed fields, dependency helpers,
// content mapper metadata, and duplicate-name-tolerant Parse entry point to C#.

using TypeScriptCS.Collections;

namespace TypeScriptCS.PackageJson;

/// <summary>Stores package header fields used for package identity and module type.</summary>
internal sealed class HeaderFields
{
    /// <summary>Gets or sets the expected string <c>name</c> field.</summary>
    internal Expected<string> Name { get; set; }

    /// <summary>Gets or sets the expected string <c>version</c> field.</summary>
    internal Expected<string> Version { get; set; }

    /// <summary>Gets or sets the expected string <c>type</c> field.</summary>
    internal Expected<string> Type { get; set; }
}

/// <summary>Stores package entry point, exports, and imports fields.</summary>
internal sealed class PathFields
{
    /// <summary>Gets or sets the expected string <c>tsconfig</c> field.</summary>
    internal Expected<string> TSConfig { get; set; }

    /// <summary>Gets or sets the expected string <c>main</c> field.</summary>
    internal Expected<string> Main { get; set; }

    /// <summary>Gets or sets the expected string <c>types</c> field.</summary>
    internal Expected<string> Types { get; set; }

    /// <summary>Gets or sets the expected string <c>typings</c> field.</summary>
    internal Expected<string> Typings { get; set; }

    /// <summary>Gets or sets the raw <c>typesVersions</c> JSON value.</summary>
    internal JSONValue TypesVersions { get; set; }

    /// <summary>Gets or sets the parsed <c>imports</c> map value.</summary>
    internal ExportsOrImports Imports { get; set; }

    /// <summary>Gets or sets the parsed <c>exports</c> map value.</summary>
    internal ExportsOrImports Exports { get; set; }
}

/// <summary>Stores typed dependency maps and helpers over their entries.</summary>
internal sealed class DependencyFields
{
    /// <summary>Gets or sets the expected string map <c>dependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> Dependencies { get; set; }

    /// <summary>Gets or sets the expected string map <c>devDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> DevDependencies { get; set; }

    /// <summary>Gets or sets the expected string map <c>peerDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> PeerDependencies { get; set; }

    /// <summary>Gets or sets the expected string map <c>optionalDependencies</c> field.</summary>
    internal Expected<Dictionary<string, string>> OptionalDependencies { get; set; }

    /// <summary>
    /// Returns true if the package.json has a dependency with the given name
    /// under any of the dependency fields (dependencies, devDependencies, peerDependencies,
    /// optionalDependencies).
    /// </summary>
    internal bool HasDependency(string name)
    {
        (Dictionary<string, string> deps, bool hasDeps) = Dependencies.GetValue();
        if (hasDeps && deps.ContainsKey(name))
        {
            return true;
        }

        (Dictionary<string, string> devDeps, bool hasDevDeps) = DevDependencies.GetValue();
        if (hasDevDeps && devDeps.ContainsKey(name))
        {
            return true;
        }

        (Dictionary<string, string> peerDeps, bool hasPeerDeps) = PeerDependencies.GetValue();
        if (hasPeerDeps && peerDeps.ContainsKey(name))
        {
            return true;
        }

        (Dictionary<string, string> optDeps, bool hasOptDeps) = OptionalDependencies.GetValue();
        return hasOptDeps && optDeps.ContainsKey(name);
    }

    /// <summary>Visits dependency entries until the callback returns false.</summary>
    internal void RangeDependencies(Func<string, string, string, bool> f)
    {
        (Dictionary<string, string> deps, bool hasDeps) = Dependencies.GetValue();
        if (hasDeps)
        {
            foreach ((string name, string version) in deps)
            {
                if (!f(name, version, "dependencies"))
                {
                    return;
                }
            }
        }

        (Dictionary<string, string> devDeps, bool hasDevDeps) = DevDependencies.GetValue();
        if (hasDevDeps)
        {
            foreach ((string name, string version) in devDeps)
            {
                if (!f(name, version, "devDependencies"))
                {
                    return;
                }
            }
        }

        (Dictionary<string, string> peerDeps, bool hasPeerDeps) = PeerDependencies.GetValue();
        if (hasPeerDeps)
        {
            foreach ((string name, string version) in peerDeps)
            {
                if (!f(name, version, "peerDependencies"))
                {
                    return;
                }
            }
        }

        (Dictionary<string, string> optDeps, bool hasOptDeps) = OptionalDependencies.GetValue();
        if (hasOptDeps)
        {
            foreach ((string name, string version) in optDeps)
            {
                if (!f(name, version, "optionalDependencies"))
                {
                    return;
                }
            }
        }
    }

    /// <summary>Returns the union of runtime dependency names excluding devDependencies.</summary>
    internal Set<string> GetRuntimeDependencyNames()
    {
        (Dictionary<string, string> deps, _) = Dependencies.GetValue();
        (Dictionary<string, string> peerDeps, _) = PeerDependencies.GetValue();
        (Dictionary<string, string> optDeps, _) = OptionalDependencies.GetValue();
        int count = (deps?.Count ?? 0) + (peerDeps?.Count ?? 0) + (optDeps?.Count ?? 0);
        Set<string> names = Set.NewSetWithSizeHint<string>(count);
        if (deps is not null)
        {
            foreach (string name in deps.Keys)
            {
                names.Add(name);
            }
        }

        if (peerDeps is not null)
        {
            foreach (string name in peerDeps.Keys)
            {
                names.Add(name);
            }
        }

        if (optDeps is not null)
        {
            foreach (string name in optDeps.Keys)
            {
                names.Add(name);
            }
        }

        return names;
    }
}

/// <summary>Stores TypeScript content mapper metadata declared in package.json.</summary>
internal struct ContentMapperFields
{
    /// <summary>Gets or sets the expected string array <c>extensions</c> field.</summary>
    internal Expected<string[]> Extensions { get; set; }

    /// <summary>Gets or sets the expected string array <c>exec</c> field.</summary>
    internal Expected<string[]> Exec { get; set; }

    /// <summary>Gets or sets the expected string array <c>compilerOptions</c> field.</summary>
    internal Expected<string[]> CompilerOptions { get; set; }

    /// <summary>Gets or sets the expected boolean <c>dynamicConfig</c> field.</summary>
    internal Expected<bool> DynamicConfig { get; set; }

    /// <summary>Gets or sets the expected string map <c>outputExtensions</c> field.</summary>
    internal Expected<Dictionary<string, string>> OutputExtensions { get; set; }
}

internal struct TypeScriptFields
{
    internal Expected<ContentMapperFields> ContentMapper { get; set; }
}

/// <summary>Combines every parsed package.json field group.</summary>
internal sealed class Fields
{
    /// <summary>Gets or sets header fields.</summary>
    internal HeaderFields HeaderFields { get; set; } = new();

    /// <summary>Gets or sets path and export fields.</summary>
    internal PathFields PathFields { get; set; } = new();

    /// <summary>Gets or sets dependency fields.</summary>
    internal DependencyFields DependencyFields { get; set; } = new();

    /// <summary>Gets or sets the content mapper decoded from <c>typescript.contentMapper</c>.</summary>
    internal Expected<ContentMapperFields> ContentMapper { get; set; }

    internal Expected<string> Name { get => HeaderFields.Name; set => HeaderFields.Name = value; }

    internal Expected<string> Version { get => HeaderFields.Version; set => HeaderFields.Version = value; }

    internal Expected<string> Type { get => HeaderFields.Type; set => HeaderFields.Type = value; }

    internal Expected<string> TSConfig { get => PathFields.TSConfig; set => PathFields.TSConfig = value; }

    internal Expected<string> Main { get => PathFields.Main; set => PathFields.Main = value; }

    internal Expected<string> Types { get => PathFields.Types; set => PathFields.Types = value; }

    internal Expected<string> Typings { get => PathFields.Typings; set => PathFields.Typings = value; }

    internal JSONValue TypesVersions { get => PathFields.TypesVersions; set => PathFields.TypesVersions = value; }

    internal ExportsOrImports Imports { get => PathFields.Imports; set => PathFields.Imports = value; }

    internal ExportsOrImports Exports { get => PathFields.Exports; set => PathFields.Exports = value; }

    internal Expected<Dictionary<string, string>> Dependencies
    {
        get => DependencyFields.Dependencies;
        set => DependencyFields.Dependencies = value;
    }

    internal Expected<Dictionary<string, string>> DevDependencies
    {
        get => DependencyFields.DevDependencies;
        set => DependencyFields.DevDependencies = value;
    }

    internal Expected<Dictionary<string, string>> PeerDependencies
    {
        get => DependencyFields.PeerDependencies;
        set => DependencyFields.PeerDependencies = value;
    }

    internal Expected<Dictionary<string, string>> OptionalDependencies
    {
        get => DependencyFields.OptionalDependencies;
        set => DependencyFields.OptionalDependencies = value;
    }

    internal bool HasDependency(string name) => DependencyFields.HasDependency(name);

    internal void RangeDependencies(Func<string, string, string, bool> f) => DependencyFields.RangeDependencies(f);

    internal Set<string> GetRuntimeDependencyNames() => DependencyFields.GetRuntimeDependencyNames();
}
