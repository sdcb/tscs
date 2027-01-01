// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/tsoptions/tsconfigparsing.go
// and .reference/TypeScript/tsc/internal/vfs/vfsmatch/vfsmatch.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.FileDiscovery;

/// <summary>Expands project <c>files</c>, <c>include</c>, and <c>exclude</c> specifications.</summary>
internal static class ProjectFileDiscovery
{
    /// <summary>
    /// Expands parsed project specifications against a file system, preserving
    /// literal inclusion, extension priority, separate JSON matching, ordering,
    /// and case-sensitive or case-insensitive path-key deduplication.
    /// </summary>
    internal static (RootedFilePath[] FileNames, int LiteralFileNamesLength) GetFileNamesFromConfigSpecs(
        ConfigFileSpecs configFileSpecs,
        RootedDirectoryPath basePath,
        CompilerOptions compilerOptions,
        FS host,
        IReadOnlyList<string>? extraExtensions = null,
        Func<RootedFilePath, bool>? isUnclaimed = null)
    {
        ArgumentNullException.ThrowIfNull(configFileSpecs);
        ArgumentNullException.ThrowIfNull(compilerOptions);
        ArgumentNullException.ThrowIfNull(host);

        CaseSensitivity caseSensitivity = host.CaseSensitivity();
        PathKey KeyMapper(RootedFilePath fileName) => caseSensitivity.PathKey(fileName.AsPath());

        var literalFileMap = new OrderedMap<PathKey, RootedFilePath>();
        var wildcardFileMap = new OrderedMap<PathKey, RootedFilePath>();
        var wildcardJsonFileMap = new OrderedMap<PathKey, RootedFilePath>();

        FileSpec[] validatedFilesSpec = configFileSpecs.ValidatedFilesSpec;
        RootedFilePath[] validatedFileNames = configFileSpecs.ValidatedFileNames;
        PathPattern[] validatedIncludeSpecs = configFileSpecs.ValidatedIncludeSpecs;
        PathPattern[] validatedExcludeSpecs = configFileSpecs.ValidatedExcludeSpecs;

        string[][] supportedExtensions = SupportedExtensions.GetSupportedExtensions(compilerOptions, extraExtensions);
        string[][] supportedExtensionsWithJson =
            SupportedExtensions.GetSupportedExtensionsWithJsonIfResolveJsonModule(compilerOptions, supportedExtensions);

        for (int index = 0; index < validatedFilesSpec.Length; index++)
        {
            RootedFilePath fileName = validatedFileNames[index];
            if (isUnclaimed is not null && isUnclaimed(fileName))
            {
                continue;
            }

            literalFileMap.Set(KeyMapper(fileName), fileName);
        }

        bool HasFile(PathKey key) => literalFileMap.Has(key) || wildcardFileMap.Has(key);

        GlobReader.SpecMatcher? jsonOnlyIncludeMatchers = null;
        if (validatedIncludeSpecs.Length > 0)
        {
            string[] flatExtensions = SupportedExtensions.Flatten(supportedExtensionsWithJson);
            RootedFilePath[] files = GlobReader.ReadDirectory(
                host,
                basePath,
                flatExtensions,
                validatedExcludeSpecs,
                validatedIncludeSpecs,
                GlobReader.UnlimitedDepth);

            foreach (RootedFilePath file in files)
            {
                if (isUnclaimed is not null && isUnclaimed(file))
                {
                    continue;
                }

                if (file.ExtensionIs(TsPathUtil.ExtensionJson))
                {
                    if (jsonOnlyIncludeMatchers is null)
                    {
                        PathPattern[] includes = validatedIncludeSpecs
                            .Where(static include => include.AsString().EndsWith(
                                TsPathUtil.ExtensionJson,
                                StringComparison.Ordinal))
                            .ToArray();
                        jsonOnlyIncludeMatchers = GlobReader.SpecMatcher.Create(
                            includes,
                            basePath,
                            PatternUsage.Files,
                            caseSensitivity);
                    }

                    int includeIndex = jsonOnlyIncludeMatchers?.MatchFileNameIndex(file) ?? -1;
                    if (includeIndex != -1)
                    {
                        PathKey key = KeyMapper(file);
                        if (!literalFileMap.Has(key) && !wildcardJsonFileMap.Has(key))
                        {
                            wildcardJsonFileMap.Set(key, file);
                        }
                    }

                    continue;
                }

                PathKey pathKey = KeyMapper(file);
                var siblings = new ExtensionSiblings(file, pathKey, KeyMapper);
                if (HasFileWithHigherPriorityExtension(siblings, supportedExtensions, HasFile))
                {
                    continue;
                }

                RemoveWildcardFilesWithLowerPriorityExtension(siblings, wildcardFileMap, supportedExtensions);
                if (!literalFileMap.Has(pathKey) && !wildcardFileMap.Has(pathKey))
                {
                    wildcardFileMap.Set(pathKey, file);
                }
            }
        }

        var result = new List<RootedFilePath>(
            literalFileMap.Size() + wildcardFileMap.Size() + wildcardJsonFileMap.Size());
        result.AddRange(literalFileMap.Values());
        result.AddRange(wildcardFileMap.Values());
        result.AddRange(wildcardJsonFileMap.Values());
        return ([.. result], literalFileMap.Size());
    }

    private readonly record struct ExtensionSiblings(
        RootedFilePath File,
        PathKey Key,
        string Extension,
        Func<RootedFilePath, PathKey>? KeyMapper)
    {
        internal ExtensionSiblings(
            RootedFilePath file,
            PathKey key,
            Func<RootedFilePath, PathKey> keyMapper)
            : this(file, key, file.Extension(), null)
        {
            if (Extension.Length == 0 ||
                TsPathUtil.IsEncodedDynamicFileName(file.AsString()) ||
                !key.AsString().EndsWith(Extension, StringComparison.Ordinal))
            {
                KeyMapper = keyMapper;
            }
        }

        internal PathKey SiblingKey(string extension)
        {
            if (KeyMapper is not null)
            {
                return KeyMapper(File.ChangeExtension(extension));
            }

            return Key.ReplaceCanonicalExtension(Extension, extension);
        }
    }

    private static bool HasFileWithHigherPriorityExtension(
        ExtensionSiblings siblings,
        IReadOnlyList<string[]> extensions,
        Func<PathKey, bool> hasFile)
    {
        RootedFilePath file = siblings.File;
        foreach (string[] group in extensions)
        {
            if (!file.ExtensionIsOneOf(group))
            {
                continue;
            }

            foreach (string extension in group)
            {
                // A .d.ts file also ends in .ts; it represents the declaration entry
                // at its own priority position rather than the .ts implementation entry.
                if (file.ExtensionIs(extension) &&
                    (extension != TsPathUtil.ExtensionTs || !file.ExtensionIs(TsPathUtil.ExtensionDts)))
                {
                    return false;
                }

                if (hasFile(siblings.SiblingKey(extension)))
                {
                    if (extension == TsPathUtil.ExtensionDts &&
                        (file.ExtensionIs(TsPathUtil.ExtensionJs) || file.ExtensionIs(TsPathUtil.ExtensionJsx)))
                    {
                        // Preserve the upstream legacy behavior that keeps a JS implementation
                        // alongside a same-stem declaration file.
                        continue;
                    }

                    return true;
                }
            }
        }

        return false;
    }

    private static void RemoveWildcardFilesWithLowerPriorityExtension(
        ExtensionSiblings siblings,
        OrderedMap<PathKey, RootedFilePath> wildcardFiles,
        IReadOnlyList<string[]> extensions)
    {
        RootedFilePath file = siblings.File;
        for (int groupIndex = extensions.Count - 1; groupIndex >= 0; groupIndex--)
        {
            string[] group = extensions[groupIndex];
            if (!file.ExtensionIsOneOf(group))
            {
                continue;
            }

            for (int extensionIndex = group.Length - 1; extensionIndex >= 0; extensionIndex--)
            {
                string extension = group[extensionIndex];
                if (file.ExtensionIs(extension))
                {
                    return;
                }

                wildcardFiles.Delete(siblings.SiblingKey(extension));
            }
        }
    }
}
