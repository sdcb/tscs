// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go
// (getExtendsConfigPathOrArray and getExtendsConfigPath).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Resolves the string or string-array forms of the tsconfig <c>extends</c> option.</summary>
internal static class ConfigExtends
{
    internal static RootedFilePath[]? ResolveExtendsConfigPathOrArray(
        object? value,
        FS fs,
        RootedDirectoryPath basePath,
        RootedFilePath configFileName,
        SourceFile? sourceFile,
        PropertyAssignment? propertyAssignment,
        Node? valueExpression,
        out Diagnostic[] errors)
    {
        RootedFilePath[]? extendedConfigPathArray = null;
        RootedDirectoryPath newBase = configFileName.Value.Length != 0 ? configFileName.Directory() : basePath;
        if (value is null)
        {
            _ = ConfigOptionConversion.ConvertJsonOption(
                OptionMetadata.ExtendsOptionDeclaration,
                value,
                basePath,
                sourceFile,
                propertyAssignment,
                valueExpression,
                out errors);
            return extendedConfigPathArray;
        }

        if (value is string singleText)
        {
            RootedFilePath path = GetExtendsConfigPath(
                singleText,
                fs,
                newBase,
                sourceFile,
                valueExpression,
                out errors);
            return path.Value.Length != 0 ? [path] : extendedConfigPathArray;
        }

        var diagnostics = new List<Diagnostic>();
        if (ConfigOptionConversion.IsListValue(value))
        {
            object?[] values = ConfigOptionConversion.AsObjectArray(value);
            Node[]? expressionElements = valueExpression?.Kind == Kind.ArrayLiteralExpression
                ? NodeAccessors.Elements(valueExpression)
                : null;
            for (int index = 0; index < values.Length; index++)
            {
                object? fileName = values[index];
                Node? expression = expressionElements is not null && index < expressionElements.Length
                    ? expressionElements[index]
                    : null;
                if (fileName is string fileNameText)
                {
                    RootedFilePath path = GetExtendsConfigPath(
                        fileNameText,
                        fs,
                        newBase,
                        sourceFile,
                        expression,
                        out Diagnostic[] elementErrors);
                    if (path.Value.Length != 0)
                    {
                        extendedConfigPathArray = extendedConfigPathArray is null
                            ? [path]
                            : [.. extendedConfigPathArray, path];
                    }

                    diagnostics.AddRange(elementErrors);
                }
                else
                {
                    _ = ConfigOptionConversion.ConvertJsonOption(
                        OptionMetadata.ExtendsOptionDeclaration.Elements()!,
                        fileName,
                        basePath,
                        sourceFile,
                        propertyAssignment,
                        expression,
                        out Diagnostic[] elementErrors);
                    diagnostics.AddRange(elementErrors);
                }
            }
        }
        else
        {
            _ = ConfigOptionConversion.ConvertJsonOption(
                OptionMetadata.ExtendsOptionDeclaration,
                value,
                basePath,
                sourceFile,
                propertyAssignment,
                valueExpression,
                out Diagnostic[] valueErrors);
            diagnostics.AddRange(valueErrors);
        }

        errors = diagnostics.ToArray();
        return extendedConfigPathArray;
    }

    internal static RootedFilePath GetExtendsConfigPath(
        string extendedConfig,
        FS fs,
        RootedDirectoryPath basePath,
        SourceFile? sourceFile,
        Node? valueExpression,
        out Diagnostic[] errors)
    {
        extendedConfig = TsPathUtil.NormalizeSlashes(extendedConfig);
        if (CommandLineParser.IsNetworkPathValue(extendedConfig, basePath))
        {
            errors = [ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                sourceFile,
                valueExpression,
                DiagnosticMessages.NetworkPath0IsNotSupported,
                extendedConfig)];
            return default;
        }

        if (TsPathUtil.IsRootedDiskPath(extendedConfig) ||
            extendedConfig.StartsWith("./", StringComparison.Ordinal) ||
            extendedConfig.StartsWith("../", StringComparison.Ordinal))
        {
            RootedFilePath extendedConfigPath = TsPathUtil.ToRootedFilePath(extendedConfig, basePath);
            if (!fs.FileExists(extendedConfigPath) && !extendedConfigPath.ExtensionIs(TsPathUtil.ExtensionJson))
            {
                extendedConfigPath = extendedConfigPath.AppendSuffix(TsPathUtil.ExtensionJson);
                if (!fs.FileExists(extendedConfigPath))
                {
                    errors = [ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                        sourceFile,
                        valueExpression,
                        DiagnosticMessages.File0NotFound,
                        extendedConfig)];
                    return default;
                }
            }

            errors = [];
            return extendedConfigPath;
        }

        ResolvedModule? resolved = DefaultResolver.ResolveConfig(
            extendedConfig,
            basePath.ResolveFile("tsconfig.json"),
            fs);
        if (resolved is not null && resolved.IsResolved())
        {
            errors = [];
            return resolved.ResolvedFileName;
        }

        errors = extendedConfig.Length == 0
            ? [ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                sourceFile,
                valueExpression,
                DiagnosticMessages.CompilerOption0CannotBeGivenAnEmptyString,
                "extends")]
            : [ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                sourceFile,
                valueExpression,
                DiagnosticMessages.File0NotFound,
                extendedConfig)];
        return default;
    }
}
