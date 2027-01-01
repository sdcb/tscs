// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go (JSON-to-option conversion),
// internal/tsoptions/errors.go and internal/tsoptions/parsinghelpers.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;
using JsNumber = TypeScriptCS.JsNum.Number;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Receives one converted property while walking a config object literal.</summary>
internal delegate (object? Value, Diagnostic[] Errors) JsonPropertySetCallback(
    string keyText,
    object? value,
    ConfigJsonProperty propertyAssignment,
    CommandLineOption? parentOption,
    CommandLineOption? option);

/// <summary>Scene-to-raw-JSON conversion callback state mirroring upstream jsonConversionNotifier.</summary>
internal sealed class JsonConversionNotifier
{
    internal JsonConversionNotifier(CommandLineOption? rootOptions, JsonPropertySetCallback onPropertySet)
    {
        RootOptions = rootOptions;
        OnPropertySet = onPropertySet;
    }

    internal CommandLineOption? RootOptions { get; }

    internal JsonPropertySetCallback OnPropertySet { get; }
}

/// <summary>Ports upstream convertConfigFileToObject and convertToJson.</summary>
internal static partial class ConfigOptionConversion
{
    internal const string ConfigDirTemplate = "${configDir}";

    internal static object? ConvertConfigFileToObject(
        TsConfigSourceFile sourceFile,
        JsonConversionNotifier? jsonConversionNotifier)
    {
        return ConvertConfigFileToObject(sourceFile, jsonConversionNotifier, out _);
    }

    internal static object? ConvertConfigFileToObject(
        TsConfigSourceFile sourceFile,
        JsonConversionNotifier? jsonConversionNotifier,
        out Diagnostic[] errors)
    {
        SourceFile astSourceFile = sourceFile.SourceFile;
        ConfigJsonNode? rootExpression = sourceFile.RootExpression;
        if (rootExpression is not null && rootExpression.Kind != ConfigJsonNodeKind.Object)
        {
            string baseFileName = astSourceFile.FileName.BaseName() == "jsconfig.json"
                ? "jsconfig.json"
                : "tsconfig.json";
            Diagnostic rootError = CreateDiagnosticForNodeInSourceFile(
                astSourceFile,
                rootExpression,
                DiagnosticMessages.TheRootValueOfA0FileMustBeAnObject,
                baseFileName);
            if (rootExpression.Kind == ConfigJsonNodeKind.Array)
            {
                ConfigJsonNode? firstObject = rootExpression.Elements.FirstOrDefault(
                    static element => element.Kind == ConfigJsonNodeKind.Object);
                if (firstObject is not null)
                {
                    object? recovered = ConvertToJson(
                        astSourceFile,
                        firstObject,
                        returnValue: true,
                        jsonConversionNotifier,
                        out Diagnostic[] recoveryErrors);
                    // Upstream returns convertToJson's errors directly for this recovery path.
                    errors = recoveryErrors;
                    return recovered;
                }
            }

            errors = [rootError];
            return new OrderedMap<string, object?>();
        }

        return ConvertToJson(astSourceFile, rootExpression, true, jsonConversionNotifier, out errors);
    }

    internal static object? ConvertToJson(
        SourceFile sourceFile,
        ConfigJsonNode? rootExpression,
        bool returnValue,
        JsonConversionNotifier? jsonConversionNotifier,
        out Diagnostic[] errors)
    {
        if (rootExpression is null)
        {
            errors = [];
            return returnValue ? new object() : null;
        }

        CommandLineOption? rootOptions = jsonConversionNotifier?.RootOptions;
        return ConvertPropertyValueToJson(
            sourceFile,
            rootExpression,
            rootOptions,
            returnValue,
            jsonConversionNotifier,
            out errors);
    }

    internal static object? ConvertPropertyValueToJson(
        SourceFile sourceFile,
        ConfigJsonNode valueExpression,
        CommandLineOption? option,
        bool returnValue,
        JsonConversionNotifier? jsonConversionNotifier,
        out Diagnostic[] errors)
    {
        switch (valueExpression.Kind)
        {
            case ConfigJsonNodeKind.Boolean:
                errors = [];
                return valueExpression.Text == "true";
            case ConfigJsonNodeKind.Null:
                errors = [];
                return null;
            case ConfigJsonNodeKind.String:
                if (valueExpression.IsSingleQuoted)
                {
                    errors = [AstFactory.NewDiagnostic(
                        sourceFile,
                        valueExpression.Loc,
                        DiagnosticMessages.StringLiteralWithDoubleQuotesExpected)];
                }
                else
                {
                    errors = [];
                }

                return valueExpression.Text;
            case ConfigJsonNodeKind.Number:
                errors = [];
                return JsNumber.FromString(valueExpression.Text).Value;
            case ConfigJsonNodeKind.PrefixMinusNumber:
                errors = [];
                return -JsNumber.FromString(valueExpression.Operand!.Text).Value;
            case ConfigJsonNodeKind.Object:
                return ConvertObjectLiteralExpressionToJson(
                    sourceFile,
                    returnValue,
                    valueExpression,
                    option,
                    jsonConversionNotifier,
                    out errors);
            case ConfigJsonNodeKind.Array:
                return ConvertArrayLiteralExpressionToJson(
                    sourceFile,
                    valueExpression.Elements,
                    option,
                    returnValue,
                    out errors);
            default:
                errors = option is not null
                    ? [AstFactory.NewDiagnostic(
                        sourceFile,
                        valueExpression.Loc,
                        DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
                        option.Name,
                        CommandLineParser.GetCompilerOptionValueTypeString(option))]
                    : [AstFactory.NewDiagnostic(
                        sourceFile,
                        valueExpression.Loc,
                        DiagnosticMessages.PropertyValueCanOnlyBeStringLiteralNumericLiteralTrueFalseNullObjectLiteralOrArrayLiteral)];
                return null;
        }
    }

    internal static object? ConvertArrayLiteralExpressionToJson(
        SourceFile sourceFile,
        ConfigJsonNode[] elements,
        CommandLineOption? elementOption,
        bool returnValue,
        out Diagnostic[] errors)
    {
        if (!returnValue)
        {
            foreach (ConfigJsonNode element in elements)
            {
                _ = ConvertPropertyValueToJson(sourceFile, element, elementOption, returnValue, null, out _);
            }

            errors = [];
            return null;
        }

        if (elements.Length == 0)
        {
            errors = [];
            return Array.Empty<object?>();
        }

        var value = new List<object?>(elements.Length);
        var diagnostics = new List<Diagnostic>();
        foreach (ConfigJsonNode element in elements)
        {
            object? convertedValue = ConvertPropertyValueToJson(
                sourceFile,
                element,
                elementOption,
                returnValue,
                null,
                out Diagnostic[] elementErrors);
            diagnostics.AddRange(elementErrors);
            if (convertedValue is not null)
            {
                value.Add(convertedValue);
            }
        }

        errors = diagnostics.ToArray();
        return value.Count == 0 ? null : value.ToArray();
    }

    internal static OrderedMap<string, object?>? ConvertObjectLiteralExpressionToJson(
        SourceFile sourceFile,
        bool returnValue,
        ConfigJsonNode node,
        CommandLineOption? objectOption,
        JsonConversionNotifier? jsonConversionNotifier,
        out Diagnostic[] errors)
    {
        OrderedMap<string, object?>? result = returnValue ? new OrderedMap<string, object?>() : null;
        var diagnostics = new List<Diagnostic>();
        foreach (ConfigJsonProperty element in node.Properties)
        {
            if (!element.IsPropertyAssignment)
            {
                diagnostics.Add(AstFactory.NewDiagnostic(
                    sourceFile,
                    element.Loc,
                    DiagnosticMessages.PropertyAssignmentExpected));
                continue;
            }

            if (element.QuestionTokenLoc is TextRange questionTokenLoc)
            {
                diagnostics.Add(AstFactory.NewDiagnostic(
                    sourceFile,
                    questionTokenLoc,
                    DiagnosticMessages.The0ModifierCanOnlyBeUsedInTypeScriptFiles,
                    "?"));
            }

            string textOfKey = element.Name is not null && !element.Name.IsComputedName
                ? element.Name.Text
                : string.Empty;
            string keyText = textOfKey;
            CommandLineOption? option = null;
            if (keyText.Length != 0 && objectOption?.ElementOptions is not null)
            {
                option = objectOption.ElementOptions.Get(keyText);
                if (option is not null && option.Name != keyText)
                {
                    option = null;
                }
            }

            Diagnostic[] valueErrors = [];
            object? value = null;
            if (element.Initializer is not null)
            {
                value = ConvertPropertyValueToJson(
                    sourceFile,
                    element.Initializer,
                    option,
                    returnValue,
                    jsonConversionNotifier,
                    out valueErrors);
                diagnostics.AddRange(valueErrors);
            }

            if (keyText.Length != 0)
            {
                result?.Set(keyText, value);
                if (jsonConversionNotifier is not null)
                {
                    (_, Diagnostic[] callbackErrors) = jsonConversionNotifier.OnPropertySet(
                        keyText,
                        value,
                        element,
                        objectOption,
                        option);
                    diagnostics.AddRange(callbackErrors);
                }
            }
        }

        errors = diagnostics.ToArray();
        return result;
    }

    /// <summary>Converts one JSON option value into its validated compiler-option representation.</summary>
    internal static object? ConvertJsonOption(
        CommandLineOption opt,
        object? value,
        RootedDirectoryPath basePath,
        SourceFile? sourceFile,
        ConfigJsonProperty? propertyAssignment,
        ConfigJsonNode? valueExpression,
        out Diagnostic[] errors)
    {
        if (opt.IsCommandLineOnly)
        {
            ConfigJsonNode? nodeValue = propertyAssignment?.Name;
            if (sourceFile is null && nodeValue is null)
            {
                errors = [AstFactory.NewCompilerDiagnostic(
                    DiagnosticMessages.Option0CanOnlyBeSpecifiedOnCommandLine,
                    opt.Name)];
            }
            else
            {
                errors = [CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                    sourceFile,
                    nodeValue,
                    DiagnosticMessages.Option0CanOnlyBeSpecifiedOnCommandLine,
                    opt.Name)];
            }

            return null;
        }

        if (IsCompilerOptionsValue(opt, value))
        {
            switch (opt.Kind)
            {
                case CommandLineOptionKind.List:
                    return ConvertJsonOptionOfListType(
                        opt,
                        value,
                        basePath,
                        sourceFile,
                        propertyAssignment,
                        valueExpression,
                        out errors);
                case CommandLineOptionKind.ListOrElement:
                    if (IsListValue(value))
                    {
                        return ConvertJsonOptionOfListType(
                            opt,
                            value,
                            basePath,
                            sourceFile,
                            propertyAssignment,
                            valueExpression,
                            out errors);
                    }

                    return ConvertJsonOption(
                        opt.Elements()!,
                        value,
                        basePath,
                        sourceFile,
                        propertyAssignment,
                        valueExpression,
                        out errors);
                case CommandLineOptionKind.Enum:
                    if (value is null)
                    {
                        errors = [];
                        return null;
                    }

                    (object? enumValue, Diagnostic[] enumErrors) =
                        CommandLineParser.ConvertJsonOptionOfEnumType(opt, (string)value);
                    errors = RelocateDiagnostics(enumErrors, sourceFile, valueExpression);
                    return enumValue;
            }

            object? validatedValue = ValidateJsonOptionValue(opt, value, sourceFile, valueExpression, out errors);
            if (errors.Length != 0 || validatedValue is null)
            {
                return validatedValue;
            }

            if (validatedValue is string path &&
                opt.PathKind.IsRooted() &&
                CommandLineParser.IsNetworkPathValue(path, basePath))
            {
                errors = [CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
                    sourceFile,
                    valueExpression,
                    DiagnosticMessages.NetworkPath0IsNotSupported,
                    path)];
                return null;
            }

            return NormalizeNonListOptionValue(opt, basePath, validatedValue);
        }

        errors = [CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
            sourceFile,
            valueExpression,
            DiagnosticMessages.CompilerOption0RequiresAValueOfType1,
            opt.Name,
            CommandLineParser.GetCompilerOptionValueTypeString(opt))];
        return null;
    }

    internal static object? ConvertJsonOptionOfListType(
        CommandLineOption option,
        object? values,
        RootedDirectoryPath basePath,
        SourceFile? sourceFile,
        ConfigJsonProperty? propertyAssignment,
        ConfigJsonNode? valueExpression,
        out Diagnostic[] errors)
    {
        var diagnostics = new List<Diagnostic>();
        if (!IsListValue(values))
        {
            errors = [];
            return null;
        }

        object?[] array = AsObjectArray(values!);
        var mappedValues = new object?[array.Length];
        for (int index = 0; index < array.Length; index++)
        {
            ConfigJsonNode? expression = valueExpression?.Kind == ConfigJsonNodeKind.Array &&
                index < valueExpression.Elements.Length
                ? valueExpression.Elements[index]
                : null;
            mappedValues[index] = ConvertJsonOption(
                option.Elements()!,
                array[index],
                basePath,
                sourceFile,
                propertyAssignment,
                expression,
                out Diagnostic[] elementErrors);
            diagnostics.AddRange(elementErrors);
        }

        object?[] filteredValues = mappedValues;
        if (!option.ListPreserveFalsyValues)
        {
            filteredValues = mappedValues.Where(static value =>
                value is not null &&
                value is not false &&
                !(value is double number && number == 0d) &&
                value is not "").ToArray();
        }

        errors = diagnostics.ToArray();
        return filteredValues;
    }

    internal static bool IsCompilerOptionsValue(CommandLineOption? option, object? value)
    {
        if (option is null)
        {
            return false;
        }

        if (value is null)
        {
            return !option.DisallowNullOrUndefined();
        }

        return option.Kind switch
        {
            CommandLineOptionKind.List => IsListValue(value),
            CommandLineOptionKind.ListOrElement => IsListValue(value) || IsCompilerOptionsValue(option.Elements(), value),
            CommandLineOptionKind.String => value is string,
            CommandLineOptionKind.Boolean => value is bool,
            CommandLineOptionKind.Number => value is double,
            CommandLineOptionKind.Object => value is OrderedMap<string, object?>,
            CommandLineOptionKind.Enum => value is string,
            _ => false,
        };
    }

    internal static object? ValidateJsonOptionValue(
        CommandLineOption opt,
        object? value,
        SourceFile? sourceFile,
        ConfigJsonNode? valueExpression,
        out Diagnostic[] errors)
    {
        if (value is null)
        {
            errors = [];
            return null;
        }

        (object? validatedValue, Diagnostic[] validationErrors) =
            CommandLineParser.ValidateJsonOptionValue(opt, value);
        errors = RelocateDiagnostics(validationErrors, sourceFile, valueExpression);
        return errors.Length > 0 ? null : validatedValue;
    }

    internal static bool StartsWithConfigDirTemplate(string value)
    {
        return value.StartsWith(ConfigDirTemplate, StringComparison.OrdinalIgnoreCase);
    }

    internal static object? NormalizeNonListOptionValue(
        CommandLineOption option,
        RootedDirectoryPath basePath,
        object? value)
    {
        if (!option.PathKind.IsRooted())
        {
            return value;
        }

        string path = TsPathUtil.NormalizeSlashes((string)value!);
        if (!StartsWithConfigDirTemplate(path))
        {
            path = TsPathUtil.GetNormalizedAbsolutePath(path, basePath);
        }

        if (path.Length == 0)
        {
            path = ".";
        }

        return path;
    }

    internal static string GetSubstitutedPathWithConfigDirTemplate(
        string value,
        RootedDirectoryPath basePath)
    {
        string replaced = ReplaceFirst(value, ConfigDirTemplate, "./");
        return TsPathUtil.GetNormalizedAbsolutePath(replaced, basePath);
    }

    internal static string[]? GetSubstitutedStringArrayWithConfigDirTemplate(
        string[]? list,
        RootedDirectoryPath basePath)
    {
        string[]? result = null;
        if (list is null)
        {
            return null;
        }

        for (int index = 0; index < list.Length; index++)
        {
            if (!StartsWithConfigDirTemplate(list[index]))
            {
                continue;
            }

            result ??= (string[])list.Clone();
            result[index] = GetSubstitutedPathWithConfigDirTemplate(list[index], basePath);
        }

        return result;
    }

    internal static object?[]? GetSubstitutedStringArrayWithConfigDirTemplate(
        object?[]? list,
        RootedDirectoryPath basePath)
    {
        object?[]? result = null;
        if (list is null)
        {
            return null;
        }

        for (int index = 0; index < list.Length; index++)
        {
            if (list[index] is not string value || !StartsWithConfigDirTemplate(value))
            {
                continue;
            }

            result ??= (object?[])list.Clone();
            result[index] = GetSubstitutedPathWithConfigDirTemplate(value, basePath);
        }

        return result;
    }

    internal static Diagnostic CreateDiagnosticForNodeInSourceFile(
        SourceFile sourceFile,
        ConfigJsonNode node,
        Message message,
        params object?[] args)
    {
        int pos = ScannerClass.SkipTrivia(sourceFile.Text, node.Loc.Pos);
        return AstFactory.NewDiagnostic(sourceFile, new TextRange(pos, node.Loc.End), message, args);
    }

    internal static Diagnostic CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
        SourceFile? sourceFile,
        ConfigJsonNode? node,
        Message message,
        params object?[] args)
    {
        if (sourceFile is not null && node is not null)
        {
            return CreateDiagnosticForNodeInSourceFile(sourceFile, node, message, args);
        }

        return AstFactory.NewCompilerDiagnostic(message, args);
    }

    internal static Message? ExtraKeyDiagnostics(string name)
    {
        return name switch
        {
            "compilerOptions" => DiagnosticMessages.UnknownCompilerOption0,
            "typeAcquisition" => DiagnosticMessages.UnknownTypeAcquisitionOption0,
            "buildOptions" => DiagnosticMessages.UnknownBuildOption0,
            _ => null,
        };
    }

    internal static Message? ExtraKeyDidYouMeanDiagnostics(string name)
    {
        return name switch
        {
            "compilerOptions" => DiagnosticMessages.UnknownCompilerOption0DidYouMean1,
            "typeAcquisition" => DiagnosticMessages.UnknownTypeAcquisitionOption0DidYouMean1,
            "buildOptions" => DiagnosticMessages.UnknownBuildOption0DidYouMean1,
            _ => null,
        };
    }

    internal static bool IsStringValue(object? value) => value is string;

    internal static bool IsListValue(object? value) => value is object?[] or string[];

    internal static object?[] AsObjectArray(object value)
    {
        return value switch
        {
            object?[] items => items,
            _ => throw new InvalidOperationException("Expected an array value."),
        };
    }

    private static Diagnostic[] RelocateDiagnostics(
        Diagnostic[] diagnostics,
        SourceFile? sourceFile,
        ConfigJsonNode? node)
    {
        if (diagnostics.Length == 0 || sourceFile is null || node is null)
        {
            return diagnostics;
        }

        var range = new TextRange(
            ScannerClass.SkipTrivia(sourceFile.Text, node.Loc.Pos),
            node.Loc.End);
        var relocated = new Diagnostic[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            relocated[index] = diagnostics[index].Clone();
            relocated[index].SetFile(sourceFile);
            relocated[index].SetLocation(range);
        }

        return relocated;
    }

    private static string ReplaceFirst(string value, string oldValue, string newValue)
    {
        int index = value.IndexOf(oldValue, StringComparison.Ordinal);
        if (index < 0)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, index), newValue, value.AsSpan(index + oldValue.Length));
    }
}
