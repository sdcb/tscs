// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath and
// internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: invokes the real Core TsPath
// implementation for oracle records.

using System.Text;
using System.Text.Json;
using TypeScriptCS.TsPath;
using PathUtilities = global::TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.Paths;

internal static class PathOperations
{
    private static string S(JsonElement[] args, int index) => args[index].GetString()!;

    private static int I(JsonElement[] args, int index) => args[index].GetInt32();

    private static bool B(JsonElement[] args, int index) => args[index].GetBoolean();

    private static CaseSensitivity CS(JsonElement[] args, int index)
        => S(args, index) == "sensitive" ? CaseSensitivity.CaseSensitive : CaseSensitivity.CaseInsensitive;

    private static string[] SS(JsonElement[] args, int index)
        => args[index].EnumerateArray().Select(item => item.GetString()!).ToArray();

    private static string[] AllStrings(JsonElement[] args)
        => args.Select(item => item.GetString()!).ToArray();

    private static ExtensionRewrite[] RW(JsonElement[] args, int index)
        => args[index].EnumerateArray().Select(item => new ExtensionRewrite(
            item.GetProperty("source").GetString()!,
            item.GetProperty("target").GetString()!,
            item.GetProperty("runtime").GetBoolean())).ToArray();

    private static object[] Pair(string value, bool ok) => [value, ok];

    public static object? Invoke(string op, JsonElement[] args)
    {
        switch (op)
        {
            case "NormalizeSlashes": return PathUtilities.NormalizeSlashes(S(args, 0));
            case "GetEncodedRootLength": return PathUtilities.GetEncodedRootLength(S(args, 0));
            case "GetRootLength": return PathUtilities.GetRootLength(S(args, 0));
            case "PathIsAbsolute": return PathUtilities.PathIsAbsolute(S(args, 0));
            case "IsUrl": return PathUtilities.IsUrl(S(args, 0));
            case "IsRootedDiskPath": return PathUtilities.IsRootedDiskPath(S(args, 0));
            case "IsDynamicFileName": return PathUtilities.IsDynamicFileName(S(args, 0));
            case "GetDirectoryPath": return PathUtilities.GetDirectoryPath(S(args, 0));
            case "GetBaseFileName": return PathUtilities.GetBaseFileName(S(args, 0));
            case "GetPathComponents": return PathUtilities.GetPathComponents(S(args, 0));
            case "GetPathFromPathComponents": return PathUtilities.GetPathFromPathComponents(SS(args, 0));
            case "CombinePaths": { var all = AllStrings(args); return PathUtilities.CombinePaths(all[0], all[1..]); }
            case "ResolvePath": { var all = AllStrings(args); return PathUtilities.ResolvePath(all[0], all[1..]); }
            case "ResolvePathWithoutTrailingDirectorySeparator":
            {
                var all = AllStrings(args);
                return PathUtilities.ResolvePathWithoutTrailingDirectorySeparator(all[0], all[1..]);
            }
            case "NormalizePath": return PathUtilities.NormalizePath(S(args, 0));
            case "GetNormalizedAbsolutePath":
                return PathUtilities.GetNormalizedAbsolutePath(S(args, 0), new RootedDirectoryPath(S(args, 1)));
            case "GetNormalizedPathComponents": return PathUtilities.GetNormalizedPathComponents(S(args, 0), S(args, 1));
            case "GetPathComponentsRelativeTo":
                return PathUtilities.GetPathComponentsRelativeTo(S(args, 0), S(args, 1), CS(args, 2));
            case "GetRelativePathFromDirectory":
                return PathUtilities.GetRelativePathFromDirectory(S(args, 0), S(args, 1), CS(args, 2));
            case "ResolveRelativePathFromDirectory":
                return PathUtilities.ResolveRelativePathFromDirectory(
                    S(args, 0), S(args, 1), new RootedDirectoryPath(S(args, 2)), CS(args, 3));
            case "GetRelativePathFromFile": return PathUtilities.GetRelativePathFromFile(S(args, 0), S(args, 1), CS(args, 2));
            case "GetRelativePathToDirectoryOrUrl":
                return PathUtilities.GetRelativePathToDirectoryOrUrl(S(args, 0), S(args, 1), B(args, 2), CS(args, 3));
            case "ResolveRelativePathToDirectoryOrUrl":
                return PathUtilities.ResolveRelativePathToDirectoryOrUrl(
                    S(args, 0), S(args, 1), B(args, 2), new RootedDirectoryPath(S(args, 3)), CS(args, 4));
            case "ConvertToRelativePath":
                return PathUtilities.ConvertToRelativePath(S(args, 0), new RootedDirectoryPath(S(args, 1)), CS(args, 2));
            case "GetAnyExtensionFromPath": return PathUtilities.GetAnyExtensionFromPath(S(args, 0), SS(args, 1), CS(args, 2));
            case "GetLongestExtensionFromPath":
                return PathUtilities.GetLongestExtensionFromPath(S(args, 0), SS(args, 1), CS(args, 2));
            case "PathIsRelative": return PathUtilities.PathIsRelative(S(args, 0));
            case "EnsurePathIsNonModuleName": return PathUtilities.EnsurePathIsNonModuleName(S(args, 0));
            case "IsExternalModuleNameRelative": return PathUtilities.IsExternalModuleNameRelative(S(args, 0));
            case "ComparePaths": return PathUtilities.ComparePaths(S(args, 0), S(args, 1), CS(args, 2));
            case "ComparePathsRelativeTo":
                return PathUtilities.ComparePathsRelativeTo(S(args, 0), S(args, 1), new RootedDirectoryPath(S(args, 2)), CS(args, 3));
            case "ContainsPath": return PathUtilities.ContainsPath(S(args, 0), S(args, 1), CS(args, 2));
            case "StartsWithDirectory": return PathUtilities.StartsWithDirectory(S(args, 0), S(args, 1), CS(args, 2));
            case "CompareNumberOfDirectorySeparators":
                return PathUtilities.CompareNumberOfDirectorySeparators(S(args, 0), S(args, 1));
            case "HasExtension": return PathUtilities.HasExtension(S(args, 0));
            case "SplitVolumePath": { var (volume, remainder, ok) = PathUtilities.SplitVolumePath(S(args, 0)); return new object[] { volume, remainder, ok }; }
            case "ToFileNameLowerCase": return PathUtilities.ToFileNameLowerCase(S(args, 0));
            case "CaseText.Compare": return PathText.CompareCaseInsensitive(S(args, 0), S(args, 1));
            case "CaseText.Equals": return PathText.EqualsCaseInsensitive(S(args, 0), S(args, 1));
            case "CaseString": return CS(args, 0).ToString();
            case "ForEachAncestorDirectory":
            {
                var values = new List<string>();
                PathUtilities.ForEachAncestorDirectory<object>(S(args, 0), directory =>
                {
                    values.Add(directory);
                    return (new object(), false);
                });
                return values.ToArray();
            }
            case "GetCommonParentDirectories":
            {
                var directories = SS(args, 0).Select(path => new RootedDirectoryPath(path)).ToArray();
                var (parents, ignored) = PathUtilities.GetCommonParentDirectories(
                    directories,
                    I(args, 1),
                    directory => PathUtilities.GetPathComponents(directory.AsString()),
                    CS(args, 2));
                var parentStrings = parents?.Select(parent => parent.AsString()).ToArray() ?? [];
                var ignoredStrings = ignored?.Select(path => path.AsString()).ToList() ?? [];
                ignoredStrings.Sort(PathText.CompareOrdinal);
                return new object[] { parentStrings, ignoredStrings.ToArray() };
            }
            case "RemoveFileExtension": return PathUtilities.RemoveFileExtension(S(args, 0));
            case "RemoveAnyFileExtension": return PathUtilities.RemoveAnyFileExtension(S(args, 0));
            case "TryGetExtensionFromPath": return PathUtilities.TryGetExtensionFromPath(S(args, 0));
            case "RemoveExtension": return PathUtilities.RemoveExtension(S(args, 0), S(args, 1));
            case "ExtensionIsTs": return PathUtilities.ExtensionIsTs(S(args, 0));
            case "FileExtensionIs": return PathUtilities.FileExtensionIs(S(args, 0), S(args, 1));
            case "FileExtensionIsOneOf": return PathUtilities.FileExtensionIsOneOf(S(args, 0), SS(args, 1));
            case "TryExtractTSExtension": return PathUtilities.TryExtractTSExtension(S(args, 0));
            case "HasTSFileExtension": return PathUtilities.HasTSFileExtension(S(args, 0));
            case "HasImplementationTSFileExtension": return PathUtilities.HasImplementationTSFileExtension(S(args, 0));
            case "HasJSFileExtension": return PathUtilities.HasJSFileExtension(S(args, 0));
            case "HasJSONFileExtension": return PathUtilities.HasJSONFileExtension(S(args, 0));
            case "IsDeclarationFileName": return PathUtilities.IsDeclarationFileName(S(args, 0));
            case "ExtensionIsOneOf": return PathUtilities.ExtensionIsOneOf(S(args, 0), SS(args, 1));
            case "GetDeclarationFileExtension": return PathUtilities.GetDeclarationFileExtension(S(args, 0));
            case "GetDeclarationEmitExtensionForPath": return PathUtilities.GetDeclarationEmitExtensionForPath(S(args, 0));
            case "ChangeAnyExtension": return PathUtilities.ChangeAnyExtension(S(args, 0), S(args, 1), SS(args, 2), CS(args, 3));
            case "ChangeExtension": return PathUtilities.ChangeExtension(S(args, 0), S(args, 1));
            case "ChangeFullExtension": return PathUtilities.ChangeFullExtension(S(args, 0), S(args, 1));
            case "GetPossibleOriginalInputExtensionForExtension":
                return PathUtilities.GetPossibleOriginalInputExtensionForExtension(S(args, 0));
            case "ToRootedPath": return PathUtilities.ToRootedPath(S(args, 0), new RootedDirectoryPath(S(args, 1))).AsString();
            case "ToRootedFilePath": return PathUtilities.ToRootedFilePath(S(args, 0), new RootedDirectoryPath(S(args, 1))).AsString();
            case "ToRootedDirectoryPath":
                return PathUtilities.ToRootedDirectoryPath(S(args, 0), new RootedDirectoryPath(S(args, 1))).AsString();
            case "RootedPathFromAbsolute": return PathUtilities.RootedPathFromAbsolute(S(args, 0)).AsString();
            case "RootedFilePathFromAbsolute": return PathUtilities.RootedFilePathFromAbsolute(S(args, 0)).AsString();
            case "RootedDirectoryPathFromAbsolute": return PathUtilities.RootedDirectoryPathFromAbsolute(S(args, 0)).AsString();
            case "TryRootedPathFromAbsolute":
            {
                var (path, ok) = PathUtilities.TryRootedPathFromAbsolute(S(args, 0));
                return Pair(path.AsString(), ok);
            }
            case "TryRootedFilePathFromAbsolute":
            {
                var (path, ok) = PathUtilities.TryRootedFilePathFromAbsolute(S(args, 0));
                return Pair(path.AsString(), ok);
            }
            case "RootedPathFromNormalized": return PathUtilities.RootedPathFromNormalized(S(args, 0)).AsString();
            case "RootedFilePathFromNormalized": return PathUtilities.RootedFilePathFromNormalized(S(args, 0)).AsString();
            case "RootedDirectoryPathFromNormalized": return PathUtilities.RootedDirectoryPathFromNormalized(S(args, 0)).AsString();
            case "TryRootedPathFromNormalized":
            {
                var (path, ok) = PathUtilities.TryRootedPathFromNormalized(S(args, 0));
                return Pair(path.AsString(), ok);
            }
            case "TryRootedFilePathFromNormalized":
            {
                var (path, ok) = PathUtilities.TryRootedFilePathFromNormalized(S(args, 0));
                return Pair(path.AsString(), ok);
            }
            case "PathKeyFromCanonical": return PathUtilities.PathKeyFromCanonical(S(args, 0)).AsString();
            case "TryPathKeyFromCanonical":
            {
                var (pathKey, ok) = PathUtilities.TryPathKeyFromCanonical(S(args, 0));
                return Pair(pathKey.AsString(), ok);
            }
            case "RP.Directory": return new RootedPath(S(args, 0)).Directory().AsString();
            case "RP.BaseName": return new RootedPath(S(args, 0)).BaseName();
            case "RP.IsDynamic": return new RootedPath(S(args, 0)).IsDynamic();
            case "RP.RelativeTo":
            {
                var (relative, ok) = new RootedPath(S(args, 0)).RelativeTo(new RootedDirectoryPath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "RP.Compare": return new RootedPath(S(args, 0)).Compare(new RootedPath(S(args, 1)));
            case "RF.Directory": return new RootedFilePath(S(args, 0)).Directory().AsString();
            case "RF.WithoutRoot": return new RootedFilePath(S(args, 0)).WithoutRoot();
            case "RF.RootAndRelativePath":
            {
                var (root, relative) = new RootedFilePath(S(args, 0)).RootAndRelativePath();
                return new object[] { root.AsString(), relative };
            }
            case "RF.DirectoryBefore": return new RootedFilePath(S(args, 0)).DirectoryBefore(I(args, 1)).AsString();
            case "RF.SuffixAfterSeparator": return new RootedFilePath(S(args, 0)).SuffixAfterSeparator(I(args, 1));
            case "RF.AppendSuffix": return new RootedFilePath(S(args, 0)).AppendSuffix(S(args, 1)).AsString();
            case "RF.AsStem": return new RootedFilePath(S(args, 0)).AsStem().AsString();
            case "RF.RemoveFileExtension": return new RootedFilePath(S(args, 0)).RemoveFileExtension().AsString();
            case "RF.RemoveExtension": return new RootedFilePath(S(args, 0)).RemoveExtension(S(args, 1)).AsString();
            case "RF.ChangeExtension": return new RootedFilePath(S(args, 0)).ChangeExtension(S(args, 1)).AsString();
            case "RF.ChangeFullExtension": return new RootedFilePath(S(args, 0)).ChangeFullExtension(S(args, 1)).AsString();
            case "RF.ChangeAnyExtension":
                return new RootedFilePath(S(args, 0)).ChangeAnyExtension(S(args, 1), SS(args, 2), CS(args, 3)).AsString();
            case "RF.BaseName": return new RootedFilePath(S(args, 0)).BaseName();
            case "RF.ExtensionIs": return new RootedFilePath(S(args, 0)).ExtensionIs(S(args, 1));
            case "RF.ExtensionIsOneOf": return new RootedFilePath(S(args, 0)).ExtensionIsOneOf(SS(args, 1));
            case "RF.Extension": return new RootedFilePath(S(args, 0)).Extension();
            case "RF.AnyExtension": return new RootedFilePath(S(args, 0)).AnyExtension(SS(args, 1), CS(args, 2));
            case "RF.LongestExtension": return new RootedFilePath(S(args, 0)).LongestExtension(SS(args, 1), CS(args, 2));
            case "RF.HasExtension": return new RootedFilePath(S(args, 0)).HasExtension();
            case "RF.HasImplementationTSFileExtension":
                return new RootedFilePath(S(args, 0)).HasImplementationTSFileExtension();
            case "RF.HasTSFileExtension": return new RootedFilePath(S(args, 0)).HasTSFileExtension();
            case "RF.TryExtractTSExtension": return new RootedFilePath(S(args, 0)).TryExtractTSExtension();
            case "RF.HasJSONFileExtension": return new RootedFilePath(S(args, 0)).HasJSONFileExtension();
            case "RF.DeclarationFileExtension": return new RootedFilePath(S(args, 0)).DeclarationFileExtension();
            case "RF.DeclarationEmitExtension": return new RootedFilePath(S(args, 0)).DeclarationEmitExtension();
            case "RF.PossibleOriginalInputExtensions":
                return new RootedFilePath(S(args, 0)).PossibleOriginalInputExtensions();
            case "RF.HasJSFileExtension": return new RootedFilePath(S(args, 0)).HasJSFileExtension();
            case "RF.IsDynamic": return new RootedFilePath(S(args, 0)).IsDynamic();
            case "RF.IsDeclarationFile": return new RootedFilePath(S(args, 0)).IsDeclarationFile();
            case "RF.Components": return new RootedFilePath(S(args, 0)).Components();
            case "RF.RootLength": return new RootedFilePath(S(args, 0)).RootLength();
            case "RF.RelativeTo":
            {
                var (relative, ok) = new RootedFilePath(S(args, 0)).RelativeTo(new RootedDirectoryPath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "RF.SplitAtComponent":
            {
                var (before, through, ok) = new RootedFilePath(S(args, 0)).SplitAtComponent(S(args, 1));
                return new object[] { before.AsString(), through.AsString(), ok };
            }
            case "RF.ContainsLowercaseDirectorySequence":
                return new RootedFilePath(S(args, 0)).ContainsLowercaseDirectorySequence(S(args, 1));
            case "RF.SplitAtLastComponent":
            {
                var (before, through, ok) = new RootedFilePath(S(args, 0)).SplitAtLastComponent(S(args, 1));
                return new object[] { before.AsString(), through.AsString(), ok };
            }
            case "RF.DirectorySeparatorCount": return new RootedFilePath(S(args, 0)).DirectorySeparatorCount();
            case "RF.GetExtensionRewrite":
            {
                var (rewrite, ok) = new RootedFilePath(S(args, 0)).GetExtensionRewrite(RW(args, 1), CS(args, 2));
                return new object[] { rewrite.Source, rewrite.Target, rewrite.Runtime, ok };
            }
            case "RF.RewriteExtension":
            {
                var (path, ok) = new RootedFilePath(S(args, 0)).RewriteExtension(RW(args, 1), CS(args, 2));
                return Pair(path.AsString(), ok);
            }
            case "RF.AsModuleSpecifier": return new RootedFilePath(S(args, 0)).AsModuleSpecifier().AsString();
            case "Stem.AppendSuffix":
                return new RootedFilePath(S(args, 0)).RemoveFileExtension().AppendSuffix(S(args, 1)).AsString();
            case "RD.BaseName": return new RootedDirectoryPath(S(args, 0)).BaseName();
            case "RD.Components": return new RootedDirectoryPath(S(args, 0)).Components();
            case "RD.ContainsLowercaseDirectorySequence":
                return new RootedDirectoryPath(S(args, 0)).ContainsLowercaseDirectorySequence(S(args, 1));
            case "RD.ResolveFile": return new RootedDirectoryPath(S(args, 0)).ResolveFile(S(args, 1)).AsString();
            case "RD.ResolveRelativeFile":
                return new RootedDirectoryPath(S(args, 0)).ResolveRelativeFile(new RelativePath(S(args, 1))).AsString();
            case "RD.ResolveFileFromNormalizedRelative":
                return new RootedDirectoryPath(S(args, 0)).ResolveFileFromNormalizedRelative(S(args, 1)).AsString();
            case "RD.ResolveRelativeDirectory":
                return new RootedDirectoryPath(S(args, 0)).ResolveRelativeDirectory(new RelativePath(S(args, 1))).AsString();
            case "RD.ResolveDirectory": return new RootedDirectoryPath(S(args, 0)).ResolveDirectory(S(args, 1)).AsString();
            case "RD.TryResolveDirectory":
            {
                var (path, ok) = new RootedDirectoryPath(S(args, 0)).TryResolveDirectory(S(args, 1));
                return Pair(path.AsString(), ok);
            }
            case "RD.ForEachAncestorDirectory":
            {
                var values = new List<string>();
                new RootedDirectoryPath(S(args, 0)).ForEachAncestorDirectory<object>(directory =>
                {
                    values.Add(directory.AsString());
                    return (new object(), false);
                });
                return values.ToArray();
            }
            case "ToRelativePath": return PathUtilities.ToRelativePath(S(args, 0)).AsString();
            case "RelativePathFromNormalized": return PathUtilities.RelativePathFromNormalized(S(args, 0)).AsString();
            case "Rel.AsModuleSpecifier": return new RelativePath(S(args, 0)).AsModuleSpecifier().AsString();
            case "Rel.ChangeExtension": return new RelativePath(S(args, 0)).ChangeExtension(S(args, 1)).AsString();
            case "Rel.BaseName": return new RelativePath(S(args, 0)).BaseName();
            case "Rel.IsParentRelative": return new RelativePath(S(args, 0)).IsParentRelative();
            case "Rel.HasTrailingDirectorySeparator": return new RelativePath(S(args, 0)).HasTrailingDirectorySeparator();
            case "Rel.WithoutTrailingDirectorySeparator":
                return new RelativePath(S(args, 0)).WithoutTrailingDirectorySeparator().AsString();
            case "Rel.WithTrailingDirectorySeparator":
                return new RelativePath(S(args, 0)).WithTrailingDirectorySeparator().AsString();
            case "CS.CanonicalRelativePath":
                return CS(args, 1).CanonicalRelativePath(new RelativePath(S(args, 0))).AsString();
            case "CS.RelativePathFromDirectory":
            {
                var (relative, ok) = CS(args, 2).RelativePathFromDirectory(
                    new RootedDirectoryPath(S(args, 0)), new RootedFilePath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "CS.RelativePathFromFile":
            {
                var (relative, ok) = CS(args, 2).RelativePathFromFile(
                    new RootedFilePath(S(args, 0)), new RootedFilePath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "CS.RelativePathFromRelativeDirectory":
                return CS(args, 2).RelativePathFromRelativeDirectory(
                    new RelativePath(S(args, 0)), new RelativePath(S(args, 1))).AsString();
            case "CS.SplitFilePathAtComponent":
            {
                var (before, through, ok) = CS(args, 2).SplitFilePathAtComponent(
                    new RootedFilePath(S(args, 0)), S(args, 1));
                return new object[] { before.AsString(), through.AsString(), ok };
            }
            case "CS.CompareFilePaths":
                return CS(args, 2).CompareFilePaths(new RootedFilePath(S(args, 0)), new RootedFilePath(S(args, 1)));
            case "CS.ComparePathsRooted":
                return CS(args, 2).ComparePaths(new RootedPath(S(args, 0)), new RootedPath(S(args, 1)));
            case "CS.ContainsFilePath":
                return CS(args, 2).ContainsFilePath(new RootedDirectoryPath(S(args, 0)), new RootedFilePath(S(args, 1)));
            case "CS.ContainsPathRooted":
                return CS(args, 2).ContainsPath(new RootedDirectoryPath(S(args, 0)), new RootedPath(S(args, 1)));
            case "CS.StartsWithDirectoryRooted":
                return CS(args, 2).StartsWithDirectory(new RootedFilePath(S(args, 0)), new RootedDirectoryPath(S(args, 1)));
            case "CS.RelativeFilePathFromDirectory":
            {
                var (relative, ok) = CS(args, 2).RelativeFilePathFromDirectory(
                    new RootedDirectoryPath(S(args, 0)), new RootedFilePath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "CS.RelativePathWithinDirectory":
            {
                var (relative, ok) = CS(args, 2).RelativePathWithinDirectory(
                    new RootedDirectoryPath(S(args, 0)), new RootedPath(S(args, 1)));
                return Pair(relative.AsString(), ok);
            }
            case "CS.CommonDirectoryOfFiles":
                return CS(args, 1).CommonDirectoryOfFiles(SS(args, 0).Select(path => new RootedFilePath(path)).ToArray()).AsString();
            case "CS.PathKey": return CS(args, 1).PathKey(new RootedPath(S(args, 0))).AsString();
            case "CS.Canonicalize": return CS(args, 0).Canonicalize(S(args, 1));
            case "CS.TrimPrefix":
            {
                var (remainder, ok) = CS(args, 2).TrimPrefix(S(args, 0), S(args, 1));
                return Pair(remainder, ok);
            }
            case "PK.Parent": return new PathKey(S(args, 0)).Parent().AsString();
            case "PK.RemoveTrailingDirectorySeparator":
                return new PathKey(S(args, 0)).RemoveTrailingDirectorySeparator().AsString();
            case "PK.Extension": return new PathKey(S(args, 0)).Extension();
            case "PK.ExtensionIsOneOf": return new PathKey(S(args, 0)).ExtensionIsOneOf(SS(args, 1));
            case "PK.HasJSFileExtension": return new PathKey(S(args, 0)).HasJSFileExtension();
            case "PK.BaseName": return new PathKey(S(args, 0)).BaseName();
            case "PK.IsDynamic": return new PathKey(S(args, 0)).IsDynamic();
            case "PK.CaseInsensitiveKey": return new PathKey(S(args, 0)).CaseInsensitiveKey().AsString();
            case "PK.AppendCanonicalComponent":
                return new PathKey(S(args, 0)).AppendCanonicalComponent(S(args, 1)).AsString();
            case "PK.AppendCanonicalSuffix":
                return new PathKey(S(args, 0)).AppendCanonicalSuffix(S(args, 1)).AsString();
            case "PK.ReplaceCanonicalExtension":
                return new PathKey(S(args, 0)).ReplaceCanonicalExtension(S(args, 1), S(args, 2)).AsString();
            case "PK.SplitAtCanonicalComponent":
            {
                var (before, through, ok) = new PathKey(S(args, 0)).SplitAtCanonicalComponent(S(args, 1));
                return new object[] { before.AsString(), through.AsString(), ok };
            }
            case "PK.ContainsLowercaseDirectorySequence":
                return new PathKey(S(args, 0)).ContainsLowercaseDirectorySequence(S(args, 1));
            case "PK.ContainsPath": return new PathKey(S(args, 0)).ContainsPath(new PathKey(S(args, 1)));
            case "PK.ForEachAncestorDirectory":
            {
                var values = new List<string>();
                new PathKey(S(args, 0)).ForEachAncestorDirectory<object>(pathKey =>
                {
                    values.Add(pathKey.AsString());
                    return (new object(), false);
                });
                return values.ToArray();
            }
            case "MS.IsAbsolute": return PathUtilities.ToModuleSpecifier(S(args, 0)).IsAbsolute();
            case "MS.IsRelative": return PathUtilities.ToModuleSpecifier(S(args, 0)).IsRelative();
            case "MS.Contains": return PathUtilities.ToModuleSpecifier(S(args, 0)).Contains(S(args, 1));
            case "MS.Resolve":
            {
                var parts = args.Skip(1).Select(item => item.GetString()!).ToArray();
                return PathUtilities.ToModuleSpecifier(S(args, 0)).Resolve(parts).AsString();
            }
            case "MS.ResolveRelative":
                return PathUtilities.ToModuleSpecifier(S(args, 0)).ResolveRelative(new RelativePath(S(args, 1))).AsString();
            case "MS.CombineRelative":
                return PathUtilities.ToModuleSpecifier(S(args, 0)).CombineRelative(new RelativePath(S(args, 1))).AsString();
            case "MS.RemoveFileExtension":
                return PathUtilities.ToModuleSpecifier(S(args, 0)).RemoveFileExtension().AsString();
            case "MS.RewriteExtension":
            {
                var (path, ok) = PathUtilities.ToModuleSpecifier(S(args, 0)).RewriteExtension(RW(args, 1), CS(args, 2));
                return Pair(path.AsString(), ok);
            }
            case "MS.ShouldRewriteExtension":
                return PathUtilities.ToModuleSpecifier(S(args, 0)).ShouldRewriteExtension(RW(args, 1), CS(args, 2));
            case "HasRuntimeExtensionRewrites": return PathUtilities.HasRuntimeExtensionRewrites(RW(args, 0));
            case "RewriteInitializer":
            {
                var rewrite = new ExtensionRewrite { Source = S(args, 0), Target = S(args, 1), Runtime = B(args, 2) };
                return new object[] { rewrite.Source, rewrite.Target, rewrite.Runtime };
            }
            case "IsEncodedDynamicFileName": return PathUtilities.IsEncodedDynamicFileName(S(args, 0));
            case "EncodeDynamicURIPath": return PathUtilities.EncodeDynamicURIPath(S(args, 0));
            case "EncodeDynamicURIPathWithSuffix": return PathUtilities.EncodeDynamicURIPathWithSuffix(S(args, 0), S(args, 1));
            case "EncodeDynamicURIDirectoryPath": return PathUtilities.EncodeDynamicURIDirectoryPath(S(args, 0));
            case "EncodeDynamicRelativeURIPath": return PathUtilities.EncodeDynamicRelativeURIPath(S(args, 0));
            case "EncodeDynamicRelativeURIDirectoryPath":
                return PathUtilities.EncodeDynamicRelativeURIDirectoryPath(S(args, 0));
            case "ForceEncodeDynamicURIPathSegment":
                return PathUtilities.ForceEncodeDynamicURIPathSegment(S(args, 0), B(args, 1));
            case "EncodeDynamicModuleSpecifier": return PathUtilities.EncodeDynamicModuleSpecifier(S(args, 0));
            case "EncodeDynamicDirectorySpecifier": return PathUtilities.EncodeDynamicDirectorySpecifier(S(args, 0));
            case "DynamicURIPathToModuleSpecifier": return PathUtilities.DynamicURIPathToModuleSpecifier(S(args, 0));
            case "EncodeDynamicLogicalModuleSpecifier": return PathUtilities.EncodeDynamicLogicalModuleSpecifier(S(args, 0));
            case "EncodeDynamicURINoPath": return PathUtilities.EncodeDynamicURINoPath(S(args, 0));
            case "DecodeDynamicURINoPath":
            {
                var (value, ok) = PathUtilities.DecodeDynamicURINoPath(S(args, 0));
                return Pair(value, ok);
            }
            case "DecodeDynamicURIPath": return PathUtilities.DecodeDynamicURIPath(S(args, 0));
            case "TryDecodeDynamicURIPath":
            {
                var (value, ok) = PathUtilities.TryDecodeDynamicURIPath(S(args, 0));
                return Pair(value, ok);
            }
            case "DecodeDynamicURIPathForDisk":
            {
                var (value, ok) = PathUtilities.DecodeDynamicURIPathForDisk(S(args, 0));
                return Pair(value, ok);
            }
            case "DecodeDynamicURIPathSegment": return PathUtilities.DecodeDynamicURIPathSegment(S(args, 0));
            case "TryDecodeDynamicURIPathSegment":
            {
                var (value, ok) = PathUtilities.TryDecodeDynamicURIPathSegment(S(args, 0));
                return Pair(value, ok);
            }
            case "ContainsIgnoredPathRooted": return PathUtilities.ContainsIgnoredPath(new RootedPath(S(args, 0)));
            case "ContainsIgnoredDirectory": return PathUtilities.ContainsIgnoredDirectory(new RootedDirectoryPath(S(args, 0)));
            case "ContainsIgnoredPathKey": return PathUtilities.ContainsIgnoredPathKey(new PathKey(S(args, 0)));
            case "ToSourceMapLocation": return PathUtilities.ToSourceMapLocation(S(args, 0)).AsString();
            case "SourceMap.IsRelative": return PathUtilities.ToSourceMapLocation(S(args, 0)).IsRelative();
            case "SourceMap.ResolveDirectory":
                return PathUtilities.ToSourceMapLocation(S(args, 0)).ResolveDirectory(
                    new RootedDirectoryPath(S(args, 1)), new RootedDirectoryPath(S(args, 2))).AsString();
            case "SourceMap.MarshalText":
                return Encoding.UTF8.GetString(PathUtilities.ToSourceMapLocation(S(args, 0)).MarshalText());
            case "SourceMap.UnmarshalText":
            {
                var location = new SourceMapLocation();
                location.UnmarshalText(Encoding.UTF8.GetBytes(S(args, 0)));
                return location.AsString();
            }
            case "ToFileSpec": return PathUtilities.ToFileSpec(S(args, 0)).AsString();
            case "ToPathPattern": return PathUtilities.ToPathPattern(S(args, 0)).AsString();
            default:
                throw new InvalidDataException("Unhandled Go oracle operation: " + op);
        }
    }
}
