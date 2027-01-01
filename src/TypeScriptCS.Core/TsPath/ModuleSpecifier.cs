// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/module_specifier.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value type preserving semantic tag identity.

namespace TypeScriptCS.TsPath;

/// <summary>
/// Source text that identifies a module. This is a semantic tag and not a
/// rooted path invariant.
/// </summary>
public readonly partial struct ModuleSpecifier : IEquatable<ModuleSpecifier>, IComparable<ModuleSpecifier>
{
    private readonly string? value;

    public ModuleSpecifier(string specifier)
    {
        value = specifier;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public bool IsAbsolute() => TsPath.PathIsAbsolute(Value);

    public bool IsRelative() => TsPath.PathIsRelative(Value);

    public bool Contains(string substring) => Value.Contains(substring, StringComparison.Ordinal);

    public ModuleSpecifier Resolve(params string[] parts)
        => new(TsPath.ResolvePathWithoutTrailingDirectorySeparator(Value, parts));

    public ModuleSpecifier ResolveRelative(RelativePath path) => Resolve(path.AsString());

    public ModuleSpecifier CombineRelative(RelativePath path) => new(TsPath.CombinePaths(Value, path.AsString()));

    public ModuleSpecifier RemoveFileExtension() => new(TsPath.RemoveFileExtension(Value));

    public int CompareTo(ModuleSpecifier other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        ModuleSpecifier other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a ModuleSpecifier.", nameof(obj)),
    };

    public bool Equals(ModuleSpecifier other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ModuleSpecifier other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(ModuleSpecifier left, ModuleSpecifier right) => left.Equals(right);

    public static bool operator !=(ModuleSpecifier left, ModuleSpecifier right) => !left.Equals(right);
}

public static partial class TsPath
{
    public static ModuleSpecifier ToModuleSpecifier(string specifier) => new(specifier);
}
