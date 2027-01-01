// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/tsoptions/tsconfigparsing.go
// and .reference/TypeScript/tsc/internal/tspath/extension.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Core;

namespace TypeScriptCS.TsOptions.FileDiscovery;

/// <summary>Computes supported extension groups in upstream priority order.</summary>
internal static class SupportedExtensions
{
    /// <summary>
    /// Returns the built-in TypeScript or JavaScript extension groups and appends
    /// each extra extension not already present as its own lowest-priority group.
    /// </summary>
    internal static string[][] GetSupportedExtensions(
        CompilerOptions compilerOptions,
        IReadOnlyList<string>? extraExtensions = null)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        bool needJSExtensions = compilerOptions.GetAllowJS();
        string[][] builtins = needJSExtensions
            ? TypeScriptCS.TsPath.TsPath.AllSupportedExtensions
            : TypeScriptCS.TsPath.TsPath.SupportedTSExtensions;

        if (extraExtensions is null || extraExtensions.Count == 0)
        {
            return builtins;
        }

        var flatBuiltins = new List<string>();
        foreach (string[] group in builtins)
        {
            flatBuiltins.AddRange(group);
        }

        var result = new List<string[]>();
        foreach (string extension in extraExtensions)
        {
            if (!flatBuiltins.Contains(extension, StringComparer.Ordinal))
            {
                result.Add([extension]);
            }
        }

        if (result.Count == 0)
        {
            return builtins;
        }

        var combined = new string[builtins.Length + result.Count][];
        Array.Copy(builtins, combined, builtins.Length);
        for (int index = 0; index < result.Count; index++)
        {
            combined[builtins.Length + index] = result[index];
        }

        return combined;
    }

    /// <summary>
    /// Adds JSON as the lowest-priority group when effective options resolve JSON
    /// modules, preserving the upstream static group identity when possible.
    /// </summary>
    internal static string[][] GetSupportedExtensionsWithJsonIfResolveJsonModule(
        CompilerOptions? compilerOptions,
        string[][] supportedExtensions)
    {
        ArgumentNullException.ThrowIfNull(supportedExtensions);
        if (compilerOptions is null || !compilerOptions.GetResolveJsonModule())
        {
            return supportedExtensions;
        }

        if (ReferenceEquals(supportedExtensions, TypeScriptCS.TsPath.TsPath.AllSupportedExtensions))
        {
            return TypeScriptCS.TsPath.TsPath.AllSupportedExtensionsWithJson;
        }

        if (ReferenceEquals(supportedExtensions, TypeScriptCS.TsPath.TsPath.SupportedTSExtensions))
        {
            return TypeScriptCS.TsPath.TsPath.SupportedTSExtensionsWithJson;
        }

        var result = new string[supportedExtensions.Length + 1][];
        Array.Copy(supportedExtensions, result, supportedExtensions.Length);
        result[^1] = [TypeScriptCS.TsPath.TsPath.ExtensionJson];
        return result;
    }

    /// <summary>Flattens extension groups while preserving group and element order.</summary>
    internal static string[] Flatten(IReadOnlyList<string[]> groups)
    {
        var result = new List<string>();
        foreach (string[] group in groups)
        {
            result.AddRange(group);
        }

        return [.. result];
    }
}
