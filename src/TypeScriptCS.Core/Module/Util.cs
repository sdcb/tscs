// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/util.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# translations retaining UTF-8 byte ordering,
// extension casing, option fallback rules, and diagnostic identity.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Module;

/// <summary>Implements package-name, package-root, extension, and diagnostic utilities.</summary>
internal static class ModuleUtil
{
    /// <summary>Name of the synthetic file used when resolving inferred automatic type directives.</summary>
    internal const string InferredTypesContainingFile = "__inferred type names__.ts";

    /// <summary>Returns the package root containing a resolved file, or the zero directory path.</summary>
    internal static RootedDirectoryPath NodeModulePackageRootForFile(RootedFilePath resolved)
        => ParseNodeModulePackageRoot(resolved.AsString(), isDirectory: false);

    /// <summary>Returns the package root containing a resolved directory, or the zero directory path.</summary>
    internal static RootedDirectoryPath NodeModulePackageRootForDirectory(RootedDirectoryPath resolved)
        => ParseNodeModulePackageRoot(resolved.AsString(), isDirectory: true);

    /// <summary>Splits a module name into its package name and subpath.</summary>
    internal static (string PackageName, string Remainder) ParsePackageName(string moduleName)
    {
        var index = moduleName.IndexOf('/');
        if (moduleName.Length > 0 && moduleName[0] == '@')
        {
            var offset = index + 1;
            index = moduleName[offset..].IndexOf('/');
            if (index != -1)
            {
                index += offset;
            }
        }
        if (index == -1)
        {
            return (moduleName, string.Empty);
        }
        return (moduleName[..index], moduleName[(index + 1)..]);
    }

    /// <summary>Encodes a scoped package name into its @types directory form.</summary>
    internal static string MangleScopedPackageName(string packageName)
    {
        if (packageName.Length > 0 && packageName[0] == '@')
        {
            var index = packageName.IndexOf('/');
            if (index == -1)
            {
                return packageName;
            }
            return packageName[1..index] + "__" + packageName[(index + 1)..];
        }
        return packageName;
    }

    /// <summary>Decodes the first double-underscore separator into a scoped package name.</summary>
    internal static string UnmangleScopedPackageName(string packageName)
    {
        var separator = packageName.IndexOf("__", StringComparison.Ordinal);
        if (separator >= 0)
        {
            return "@" + packageName[..separator] + "/" + packageName[(separator + 2)..];
        }
        return packageName;
    }

    /// <summary>Returns the @types package name corresponding to a package name.</summary>
    internal static string GetTypesPackageName(string packageName)
        => "@types/" + MangleScopedPackageName(packageName);

    /// <summary>Returns the original package name from an @types package name, when applicable.</summary>
    internal static string GetPackageNameFromTypesPackageName(string mangledName)
    {
        const string prefix = "@types/";
        if (mangledName.StartsWith(prefix, StringComparison.Ordinal))
        {
            return UnmangleScopedPackageName(mangledName[prefix.Length..]);
        }
        return mangledName;
    }

    /// <summary>Orders path-pattern keys by longest prefix, specificity, then UTF-8 byte length.</summary>
    internal static int ComparePatternKeys(string a, string b)
    {
        var aBytes = Encoding.UTF8.GetBytes(a);
        var bBytes = Encoding.UTF8.GetBytes(b);
        var aPatternIndex = System.Array.IndexOf(aBytes, (byte)'*');
        var bPatternIndex = System.Array.IndexOf(bBytes, (byte)'*');
        var baseLenA = aBytes.Length;
        if (aPatternIndex != -1)
        {
            baseLenA = aPatternIndex + 1;
        }
        var baseLenB = bBytes.Length;
        if (bPatternIndex != -1)
        {
            baseLenB = bPatternIndex + 1;
        }

        if (baseLenA > baseLenB)
        {
            return -1;
        }
        if (baseLenB > baseLenA)
        {
            return 1;
        }
        if (aPatternIndex == -1)
        {
            return 1;
        }
        if (bPatternIndex == -1)
        {
            return -1;
        }
        if (aBytes.Length > bBytes.Length)
        {
            return -1;
        }
        if (bBytes.Length > aBytes.Length)
        {
            return 1;
        }
        return 0;
    }

    /// <summary>Returns the diagnostic explaining why a resolved module extension is excluded, if any.</summary>
    internal static Message? GetResolutionDiagnostic(
        CompilerOptions options,
        ResolvedModule resolvedModule,
        SourceFile file)
    {
        Message? NeedJsx()
        {
            if (options.Jsx != JsxEmit.None)
            {
                return null;
            }
            return DiagnosticMessages.Module0WasResolvedTo1ButJsxIsNotSet;
        }

        Message? NeedAllowJs()
        {
            if (options.GetAllowJS() || !options.NoImplicitAny.DefaultIfUnknown(options.Strict).IsTrue())
            {
                return null;
            }
            return DiagnosticMessages.CouldNotFindADeclarationFileForModule01ImplicitlyHasAnAnyType;
        }

        Message? NeedResolveJsonModule()
        {
            if (options.GetResolveJsonModule())
            {
                return null;
            }
            return DiagnosticMessages.Module0WasResolvedTo1ButResolveJsonModuleIsNotUsed;
        }

        Message? NeedAllowArbitraryExtensions()
        {
            if (file.IsDeclarationFile || options.AllowArbitraryExtensions.IsTrue())
            {
                return null;
            }
            return DiagnosticMessages.Module0WasResolvedTo1ButAllowArbitraryExtensionsIsNotSet;
        }

        if (resolvedModule.ResolvedUsingExtraExtensions)
        {
            return null;
        }

        switch (resolvedModule.Extension)
        {
            case TsPathApi.ExtensionTs:
            case TsPathApi.ExtensionDts:
            case TsPathApi.ExtensionMts:
            case TsPathApi.ExtensionDmts:
            case TsPathApi.ExtensionCts:
            case TsPathApi.ExtensionDcts:
                return null;
            case TsPathApi.ExtensionTsx:
                return NeedJsx();
            case TsPathApi.ExtensionJsx:
            {
                var message = NeedJsx();
                return message ?? NeedAllowJs();
            }
            case TsPathApi.ExtensionJs:
            case TsPathApi.ExtensionMjs:
            case TsPathApi.ExtensionCjs:
                return NeedAllowJs();
            case TsPathApi.ExtensionJson:
                return NeedResolveJsonModule();
            default:
                return NeedAllowArbitraryExtensions();
        }
    }

    /// <summary>Maps a source file name to its emitted JavaScript extension, or empty when unsupported.</summary>
    internal static string TryGetJSExtensionForFile(string fileName, CompilerOptions options)
    {
        var extension = TsPathApi.TryGetExtensionFromPath(fileName);
        switch (extension)
        {
            case TsPathApi.ExtensionTs:
            case TsPathApi.ExtensionDts:
                return TsPathApi.ExtensionJs;
            case TsPathApi.ExtensionTsx:
                return options.Jsx == JsxEmit.Preserve ? TsPathApi.ExtensionJsx : TsPathApi.ExtensionJs;
            case TsPathApi.ExtensionJs:
            case TsPathApi.ExtensionJsx:
            case TsPathApi.ExtensionJson:
                return extension;
            case TsPathApi.ExtensionDmts:
            case TsPathApi.ExtensionMts:
            case TsPathApi.ExtensionMjs:
                return TsPathApi.ExtensionMjs;
            case TsPathApi.ExtensionDcts:
            case TsPathApi.ExtensionCts:
            case TsPathApi.ExtensionCjs:
                return TsPathApi.ExtensionCjs;
            default:
                return string.Empty;
        }
    }

    /// <summary>Maps a rooted source file path to its emitted JavaScript extension.</summary>
    internal static string TryGetJSExtensionForFileName(RootedFilePath fileName, CompilerOptions options)
        => TryGetJSExtensionForFile(fileName.AsString(), options);

    private static RootedDirectoryPath ParseNodeModulePackageRoot(string path, bool isDirectory)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        var needle = "/node_modules/"u8;
        var index = PathText.LastIndexOfBytes(bytes, needle, bytes.Length);
        if (index == -1)
        {
            return default;
        }

        var indexAfterNodeModules = index + needle.Length;
        var indexAfterPackageName = ResolutionUtilities.MoveToNextDirectorySeparatorIfAvailable(
            path,
            indexAfterNodeModules,
            isDirectory);
        if (bytes[indexAfterNodeModules] == (byte)'@')
        {
            indexAfterPackageName = ResolutionUtilities.MoveToNextDirectorySeparatorIfAvailable(
                path,
                indexAfterPackageName,
                isDirectory);
        }
        return TsPathApi.RootedDirectoryPathFromAbsolute(
            PathText.FromUtf8(bytes.AsSpan(0, indexAfterPackageName)));
    }
}
