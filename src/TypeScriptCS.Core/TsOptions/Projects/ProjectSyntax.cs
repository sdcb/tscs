// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/tsconfigparsing.go
// (config property lookup and project-reference diagnostic locations).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.TsOptions.Projects;

/// <summary>Finds tsconfig syntax nodes used by project-level diagnostics.</summary>
internal static class ProjectSyntax
{
    /// <summary>Returns the first property assignment with the supplied literal property name.</summary>
    internal static PropertyAssignment? GetPropertyAssignment(
        ObjectLiteralExpression? objectLiteral,
        string key)
    {
        return ForEachPropertyAssignment<PropertyAssignment>(
            objectLiteral,
            key,
            static property => property);
    }

    /// <summary>
    /// Finds the first matching property assignment and returns its callback result,
    /// preserving upstream's first-property-only lookup semantics even when the result is null.
    /// </summary>
    internal static T? ForEachPropertyAssignment<T>(
        ObjectLiteralExpression? objectLiteral,
        string key,
        Func<PropertyAssignment, T?> callback)
        where T : class
    {
        if (objectLiteral is null)
        {
            return null;
        }

        Node[]? properties = objectLiteral.Properties?.Nodes;
        if (properties is null)
        {
            return null;
        }

        foreach (Node property in properties)
        {
            if (property is not PropertyAssignment assignment || assignment.Name is null)
            {
                continue;
            }

            (string propertyName, bool ok) = ConfigSyntax.TryGetTextOfPropertyName(assignment.Name);
            if (ok && string.Equals(propertyName, key, StringComparison.Ordinal))
            {
                return callback(assignment);
            }
        }

        return null;
    }

    /// <summary>Finds a property assignment in a parsed config source file.</summary>
    internal static PropertyAssignment? GetTsConfigProperty(
        TsConfigSourceFile? sourceFile,
        string propertyName)
    {
        return ForEachTsConfigPropArray<PropertyAssignment>(
            sourceFile,
            propertyName,
            static property => property);
    }

    /// <summary>Finds the first matching property in the root object of a config source file.</summary>
    internal static T? ForEachTsConfigPropArray<T>(
        TsConfigSourceFile? sourceFile,
        string propertyName,
        Func<PropertyAssignment, T?> callback)
        where T : class
    {
        return sourceFile is null
            ? null
            : ForEachPropertyAssignment(
                sourceFile.RootExpression as ObjectLiteralExpression,
                propertyName,
                callback);
    }

    /// <summary>Finds the first string literal with a given value in the named root property's array.</summary>
    internal static StringLiteral? GetTsConfigPropArrayElementValue(
        TsConfigSourceFile? sourceFile,
        string propertyName,
        string elementValue)
    {
        return ForEachTsConfigPropArray<StringLiteral>(
            sourceFile,
            propertyName,
            property => property.Initializer is ArrayLiteralExpression array
                ? array.Elements?.Nodes?.FirstOrDefault(element =>
                    element is StringLiteral literal &&
                    string.Equals(literal.Text, elementValue, StringComparison.Ordinal)) as StringLiteral
                : null);
    }

    /// <summary>Creates a diagnostic at the referenced array element when a config source exists.</summary>
    internal static Diagnostic? CreateDiagnosticAtReferenceSyntax(
        ParsedProjectCommandLine config,
        int index,
        Message message,
        params object?[] args)
    {
        if (config.ConfigFile is null)
        {
            return null;
        }

        return ForEachTsConfigPropArray<Diagnostic>(
            config.ConfigFile,
            "references",
            property =>
            {
                if (property.Initializer is ArrayLiteralExpression array)
                {
                    Node[]? elements = array.Elements?.Nodes;
                    if (elements is not null && index < elements.Length)
                    {
                        return ConfigOptionConversion.CreateDiagnosticForNodeInSourceFile(
                            config.ConfigFile.SourceFile,
                            elements[index],
                            message,
                            args);
                    }
                }

                return null;
            });
    }

    /// <summary>
    /// Creates a diagnostics at a named property of one project reference, falling back to
    /// the reference object and then to a location-less compiler diagnostic.
    /// </summary>
    internal static Diagnostic CreateDiagnosticAtProjectReferenceProperty(
        TsConfigSourceFile? sourceFile,
        int index,
        string propertyName,
        Message message,
        params object?[] args)
    {
        Node? node = null;
        if (sourceFile is not null)
        {
            node = ForEachTsConfigPropArray<Node>(
                sourceFile,
                "references",
                referenceArrayProperty =>
                {
                    if (referenceArrayProperty.Initializer is not ArrayLiteralExpression array)
                    {
                        return null;
                    }

                    Node[]? elements = array.Elements?.Nodes;
                    if (elements is null || index >= elements.Length || elements[index] is not ObjectLiteralExpression referenceObject)
                    {
                        return null;
                    }

                    return ForEachPropertyAssignment<Node>(
                        referenceObject,
                        propertyName,
                        static property => property.Initializer)
                        ?? elements[index];
                });
        }

        return ConfigOptionConversion.CreateDiagnosticForNodeInSourceFileOrCompilerDiagnostic(
            sourceFile?.SourceFile,
            node,
            message,
            args);
    }

    /// <summary>
    /// Restores source-file locations for spec and empty-files diagnostics returned by
    /// <c>ConfigFileSpecs</c> while retaining their original code, arguments, and order.
    /// </summary>
    internal static Diagnostic[] RelocateDiscoveryDiagnostics(
        TsConfigSourceFile? sourceFile,
        Diagnostic[] diagnostics)
    {
        if (sourceFile is null || diagnostics.Length == 0)
        {
            return diagnostics;
        }

        SourceFile astSourceFile = sourceFile.SourceFile;
        var consumed = new HashSet<Node>();
        var relocated = new Diagnostic[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            Node? node = null;
            if (diagnostic.Code() == 18002)
            {
                node = ForEachTsConfigPropArray<Node>(
                    sourceFile,
                    "files",
                    static property => property.Initializer);
            }
            else if (diagnostic.Code() is 5010 or 5065 or 5116)
            {
                string? spec = diagnostic.MessageArgs() is { Length: > 0 } args ? args[0] : null;
                if (spec is not null)
                {
                    node = FindUnconsumedSpecNode(sourceFile, "include", spec, consumed)
                        ?? FindUnconsumedSpecNode(sourceFile, "exclude", spec, consumed)
                        ?? (diagnostic.Code() == 5116
                            ? FindUnconsumedSpecNode(sourceFile, "files", spec, consumed)
                            : null);
                }
            }

            if (node is not null)
            {
                int pos = Scanner.Scanner.SkipTrivia(astSourceFile.Text, node.Loc.Pos);
                diagnostic = diagnostic.Clone();
                diagnostic.SetFile(astSourceFile);
                diagnostic.SetLocation(new TextRange(pos, node.Loc.End));
            }

            relocated[index] = diagnostic;
        }

        return relocated;
    }

    private static Node? FindUnconsumedSpecNode(
        TsConfigSourceFile sourceFile,
        string propertyName,
        string spec,
        HashSet<Node> consumed)
    {
        return ForEachTsConfigPropArray<Node>(
            sourceFile,
            propertyName,
            property =>
            {
                if (property.Initializer is not ArrayLiteralExpression array)
                {
                    return null;
                }

                Node[]? elements = array.Elements?.Nodes;
                if (elements is null)
                {
                    return null;
                }

                foreach (Node element in elements)
                {
                    if (element is StringLiteral literal &&
                        string.Equals(literal.Text, spec, StringComparison.Ordinal) &&
                        consumed.Add(element))
                    {
                        return element;
                    }
                }

                return null;
            });
    }
}
