// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/staticresolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translation preserving case-aware key
// canonicalization, precedence order, fallback behavior, and result identity.

using System.Text;
using System.Globalization;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Module;

/// <summary>Describes one statically provided module resolution.</summary>
internal sealed class StaticResolutionEntry
{
    /// <summary>Gets or sets the module name; an empty name is rejected.</summary>
    internal string ModuleName { get; init; } = string.Empty;

    /// <summary>Gets or sets the optional containing directory restriction.</summary>
    internal RootedDirectoryPath ContainingDirectory { get; init; }

    /// <summary>Gets or sets the optional resolution-mode restriction.</summary>
    internal ModuleKind? ResolutionMode { get; init; }

    /// <summary>Gets or sets the provided result; null represents an intentionally unresolved entry.</summary>
    internal ResolvedModule? Result { get; init; }
}

internal readonly struct StaticResolutionKey : IEquatable<StaticResolutionKey>
{
    internal StaticResolutionKey(
        string moduleName,
        PathKey directory,
        ModuleKind mode,
        bool hasDirectory,
        bool hasMode)
    {
        ModuleName = moduleName ?? string.Empty;
        Directory = directory;
        Mode = mode;
        HasDirectory = hasDirectory;
        HasMode = hasMode;
    }

    internal string ModuleName { get; }
    internal PathKey Directory { get; }
    internal ModuleKind Mode { get; }
    internal bool HasDirectory { get; }
    internal bool HasMode { get; }

    public bool Equals(StaticResolutionKey other)
        => HasDirectory == other.HasDirectory &&
            HasMode == other.HasMode &&
            Directory == other.Directory &&
            Mode == other.Mode &&
            string.Equals(ModuleName, other.ModuleName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is StaticResolutionKey other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(
            StringComparer.Ordinal.GetHashCode(ModuleName),
            Directory,
            Mode,
            HasDirectory,
            HasMode);
}

/// <summary>Stores validated static resolutions keyed by name, directory, and mode.</summary>
internal sealed class StaticResolutions
{
    private readonly Dictionary<StaticResolutionKey, ResolvedModule?> _entries;
    private readonly bool _fallbackToResolver;
    private readonly CaseSensitivity _caseSensitivity;

    internal StaticResolutions(
        IReadOnlyList<StaticResolutionEntry>? entries,
        bool fallbackToResolver,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        _fallbackToResolver = fallbackToResolver;
        CurrentDirectory = currentDirectory;
        _caseSensitivity = caseSensitivity;
        _entries = new Dictionary<StaticResolutionKey, ResolvedModule?>(entries?.Count ?? 0);

        if (entries is null)
        {
            return;
        }
        foreach (var entry in entries)
        {
            if (entry.ModuleName.Length == 0)
            {
                throw new ArgumentException("module name is empty");
            }

            var key = new StaticResolutionKey(
                entry.ModuleName,
                default,
                ModuleKind.None,
                hasDirectory: false,
                hasMode: false);
            if (entry.ContainingDirectory.Value.Length != 0)
            {
                key = new StaticResolutionKey(
                    entry.ModuleName,
                    caseSensitivity.PathKey(entry.ContainingDirectory.AsPath()),
                    ModuleKind.None,
                    hasDirectory: true,
                    hasMode: false);
            }
            if (entry.ResolutionMode.HasValue)
            {
                key = new StaticResolutionKey(
                    key.ModuleName,
                    key.Directory,
                    entry.ResolutionMode.Value,
                    key.HasDirectory,
                    hasMode: true);
            }
            if (_entries.ContainsKey(key))
            {
                throw new ArgumentException(
                    "duplicate static module resolution for " + QuoteGoString(entry.ModuleName));
            }
            _entries.Add(key, entry.Result);
        }
    }

    internal RootedDirectoryPath CurrentDirectory { get; }

    internal bool FallbackToResolver => _fallbackToResolver;

    internal CaseSensitivity CaseSensitivity => _caseSensitivity;

    internal (ResolvedModule? Result, bool Found) Lookup(
        string moduleName,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode)
    {
        var directory = _caseSensitivity.PathKey(containingDirectory.AsPath());
        var keys = new StaticResolutionKey[]
        {
            new(moduleName, directory, resolutionMode, hasDirectory: true, hasMode: true),
            new(moduleName, directory, ModuleKind.None, hasDirectory: true, hasMode: false),
            new(moduleName, default, resolutionMode, hasDirectory: false, hasMode: true),
            new(moduleName, default, ModuleKind.None, hasDirectory: false, hasMode: false),
        };
        foreach (var key in keys)
        {
            if (_entries.TryGetValue(key, out var result))
            {
                return (result, true);
            }
        }
        return (null, false);
    }

    private static string QuoteGoString(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (Rune rune in value.EnumerateRunes())
        {
            int scalar = rune.Value;
            switch (scalar)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\a':
                    builder.Append("\\a");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\v':
                    builder.Append("\\v");
                    break;
                default:
                    if (scalar < 0x20 || scalar == 0x7F)
                    {
                        builder.Append("\\x");
                        builder.Append(scalar.ToString("x2", CultureInfo.InvariantCulture));
                    }
                    else if (scalar < 0x80 || IsGoPrintable(rune))
                    {
                        builder.Append(rune.ToString());
                    }
                    else if (scalar < 0x10000)
                    {
                        builder.Append("\\u");
                        builder.Append(scalar.ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append("\\U");
                        builder.Append(scalar.ToString("x8", CultureInfo.InvariantCulture));
                    }
                    break;
            }
        }
        builder.Append('"');
        return builder.ToString();
    }

    private static bool IsGoPrintable(Rune rune)
    {
        if (rune.Value == ' ')
        {
            return true;
        }
        return Rune.GetUnicodeCategory(rune) is
            UnicodeCategory.UppercaseLetter or
            UnicodeCategory.LowercaseLetter or
            UnicodeCategory.TitlecaseLetter or
            UnicodeCategory.ModifierLetter or
            UnicodeCategory.OtherLetter or
            UnicodeCategory.NonSpacingMark or
            UnicodeCategory.SpacingCombiningMark or
            UnicodeCategory.EnclosingMark or
            UnicodeCategory.DecimalDigitNumber or
            UnicodeCategory.LetterNumber or
            UnicodeCategory.OtherNumber or
            UnicodeCategory.ConnectorPunctuation or
            UnicodeCategory.DashPunctuation or
            UnicodeCategory.OpenPunctuation or
            UnicodeCategory.ClosePunctuation or
            UnicodeCategory.InitialQuotePunctuation or
            UnicodeCategory.FinalQuotePunctuation or
            UnicodeCategory.OtherPunctuation or
            UnicodeCategory.MathSymbol or
            UnicodeCategory.CurrencySymbol or
            UnicodeCategory.ModifierSymbol or
            UnicodeCategory.OtherSymbol;
    }
}

/// <summary>Resolves modules from static entries before delegating to a fallback resolver.</summary>
internal sealed class StaticResolver : Resolver
{
    private readonly Resolver _fallback;
    private readonly StaticResolutions _resolutions;

    internal StaticResolver(Resolver fallback, StaticResolutions resolutions)
    {
        _fallback = fallback;
        _resolutions = resolutions;
    }

    public RootedDirectoryPath BaseDirectory() => _fallback.BaseDirectory();

    public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleName(
        string moduleName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
        => ResolveModuleNameCore(
            moduleName,
            containingFile,
            containingFile.Directory(),
            resolutionMode,
            redirectedReference);

    public (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleNameFromDirectory(
        string moduleName,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode)
    {
        var (result, found) = _resolutions.Lookup(moduleName, containingDirectory, resolutionMode);
        if (found)
        {
            return (result, null, null);
        }
        if (!_resolutions.FallbackToResolver)
        {
            return (null, null, null);
        }
        return _fallback.ResolveModuleNameFromDirectory(moduleName, containingDirectory, resolutionMode);
    }

    public (ResolvedTypeReferenceDirective? Result, DiagAndArgs[]? Diagnostics) ResolveTypeReferenceDirective(
        string typeReferenceDirectiveName,
        RootedFilePath containingFile,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
        => _fallback.ResolveTypeReferenceDirective(
            typeReferenceDirectiveName,
            containingFile,
            resolutionMode,
            redirectedReference);

    public ResolutionData? GetResolutionData() => _fallback.GetResolutionData();

    private (ResolvedModule? Result, DiagAndArgs[]? Diagnostics, Exception? Error) ResolveModuleNameCore(
        string moduleName,
        RootedFilePath containingFile,
        RootedDirectoryPath containingDirectory,
        ModuleKind resolutionMode,
        ResolvedProjectReference? redirectedReference)
    {
        var (result, found) = _resolutions.Lookup(moduleName, containingDirectory, resolutionMode);
        if (found)
        {
            return (result, null, null);
        }
        if (!_resolutions.FallbackToResolver)
        {
            return (null, null, null);
        }
        return _fallback.ResolveModuleName(moduleName, containingFile, resolutionMode, redirectedReference);
    }
}
