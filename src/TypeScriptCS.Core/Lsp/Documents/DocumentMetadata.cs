// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/lsconv/converters.go (LanguageKindToScriptKind) and
// tsc/internal/core/core.go (GetScriptKindFromFileName).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated language-kind and extension fallback mapping
// for document overlays into the documents namespace.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TsPathConstants = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Lsp.Documents;

/// <summary>Maps protocol language identifiers and file extensions to script kinds.</summary>
internal static class DocumentMetadata
{
    /// <summary>Maps an LSP language identifier to its TypeScript script kind.</summary>
    internal static ScriptKind LanguageKindToScriptKind(string languageId)
    {
        return languageId switch
        {
            "typescript" => ScriptKind.TS,
            "typescriptreact" => ScriptKind.TSX,
            "javascript" => ScriptKind.JS,
            "javascriptreact" => ScriptKind.JSX,
            "json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    /// <summary>Infers a script kind from the case-insensitive final extension of a normalized file name.</summary>
    internal static ScriptKind GetScriptKindFromFileName(RootedFilePath fileName)
    {
        string extension = fileName.AnyExtension(null, CaseSensitivity.CaseSensitive);
        if (extension.Length != 0)
        {
            switch (extension.ToLowerInvariant())
            {
                case TsPathConstants.ExtensionJs:
                case TsPathConstants.ExtensionCjs:
                case TsPathConstants.ExtensionMjs:
                    return ScriptKind.JS;
                case TsPathConstants.ExtensionJsx:
                    return ScriptKind.JSX;
                case TsPathConstants.ExtensionTs:
                case TsPathConstants.ExtensionCts:
                case TsPathConstants.ExtensionMts:
                    return ScriptKind.TS;
                case TsPathConstants.ExtensionTsx:
                    return ScriptKind.TSX;
                case TsPathConstants.ExtensionJson:
                    return ScriptKind.JSON;
            }
        }

        return ScriptKind.Unknown;
    }
}
