// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/relater.go (getTypeNamesForErrorDisplay,
// getTypeNameForErrorDisplay, typeCouldHaveTopLevelSingletonTypes), internal/checker/checker.go
// (getSuggestedTypeForNonexistentStringLiteralType), internal/checker/printer.go
// and internal/checker/checker.go (getBaseTypeOfLiteralTypeUnion,
// getBaseTypeOfLiteralType).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: owns diagnostic type-name and suggestion selection only;
// actual serialization, truncation, flags, and printing are delegated to the shared
// Checker/TypeDisplay implementation. Empty anonymous objects receive the upstream
// `{}` diagnostic spelling without widening general TypeDisplay support.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerRegexp = TypeScriptCS.Scanner.Regexp;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns display names for an error pair, using fully qualified names on collisions.</summary>
    internal (string Left, string Right) GetTypeNamesForErrorDisplay(Type left, Type right)
    {
        string leftString = SymbolValueDeclarationIsContextSensitive(left.Symbol())
            ? throw UnsupportedDiagnosticNameAnalysis("context-sensitive symbol type display")
            : TypeToStringForErrorDisplay(left);
        string rightString = SymbolValueDeclarationIsContextSensitive(right.Symbol())
            ? throw UnsupportedDiagnosticNameAnalysis("context-sensitive symbol type display")
            : TypeToStringForErrorDisplay(right);
        if (string.Equals(leftString, rightString, StringComparison.Ordinal))
        {
            leftString = GetTypeNameForErrorDisplay(left);
            rightString = GetTypeNameForErrorDisplay(right);
        }

        return (leftString, rightString);
    }

    /// <summary>Returns the fully qualified error-display name for a supported type.</summary>
    internal string GetTypeNameForErrorDisplay(Type type) =>
        SerializationLevel < MaxSerializationLevel &&
        IsBasicEmptyAnonymousObjectForDiagnostic(type)
            ? "{}"
            : TypeToStringEx(type, null, TypeFormatFlags.UseFullyQualifiedType, null);

    /// <summary>
    /// Returns the upstream diagnostic spelling of a basic empty anonymous object.
    /// The primitive checker slice can allocate the object before members are resolved;
    /// both that representation and an explicitly resolved empty member table display as `{}`.
    /// </summary>
    internal static bool IsBasicEmptyAnonymousObjectForDiagnostic(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0 ||
            type.Kind() != TypeKind.Object ||
            (type.ObjectFlags() & ObjectFlags.Anonymous) == 0 ||
            (type.ObjectFlags() & (ObjectFlags.Instantiated |
                                   ObjectFlags.ObjectRestType |
                                   ObjectFlags.JsxAttributes |
                                   ObjectFlags.ObjectLiteralPatternWithComputedProperties |
                                   ObjectFlags.JSLiteral |
                                   ObjectFlags.ContainsSpread |
                                   ObjectFlags.SingleSignatureType)) != 0 ||
            type.Alias() is not null)
        {
            return false;
        }

        Symbol? symbol = type.SymbolValue;
        if (symbol is not null &&
            ((symbol.Flags() & (SymbolFlags.TypeLiteral | SymbolFlags.ObjectLiteral)) == 0 ||
             (symbol.Members()?.Len() ?? 0) != 0 ||
             (symbol.Exports()?.Len() ?? 0) != 0))
        {
            return false;
        }

        StructuredType data = type.AsStructuredType()
            ?? throw new InvalidOperationException("Anonymous object type is not structured.");
        return (data.Members?.Len() ?? 0) == 0 &&
               (data.PropertiesData?.Length ?? 0) == 0 &&
               (data.CallSignatures()?.Length ?? 0) == 0 &&
               (data.ConstructSignatures()?.Length ?? 0) == 0 &&
               (data.GetIndexInfos()?.Length ?? 0) == 0;
    }

    private string TypeToStringForErrorDisplay(Type type) =>
        SerializationLevel < MaxSerializationLevel &&
        IsBasicEmptyAnonymousObjectForDiagnostic(type)
            ? "{}"
            : TypeToString(type);

    /// <summary>Ports the upstream context-sensitive symbol value-declaration test.</summary>
    internal bool SymbolValueDeclarationIsContextSensitive(Symbol? symbol)
    {
        Node? valueDeclaration = symbol?.ValueDeclaration();
        if (valueDeclaration is null)
        {
            return false;
        }

        return AstTools.IsExpression(valueDeclaration)
            ? throw UnsupportedDiagnosticNameAnalysis("isContextSensitive expression analysis")
            : false;
    }

    /// <summary>Returns whether a supported target can display top-level singleton constituents.</summary>
    internal bool TypeCouldHaveTopLevelSingletonTypes(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Boolean) != 0)
        {
            return false;
        }

        if ((flags & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (TypeCouldHaveTopLevelSingletonTypes(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((flags & TypeFlags.Instantiable) != 0)
        {
            throw UnsupportedDiagnosticNameAnalysis("instantiable target singleton analysis");
        }

        return IsUnitType(type) ||
               (flags & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0;
    }

    /// <summary>Ports getBaseTypeOfLiteralTypeUnion using the existing primitive mapper.</summary>
    internal Type GetBaseTypeOfLiteralTypeForDiagnostic(Type type) =>
        GetBaseTypeOfLiteralTypeExpression(type);

    /// <summary>Selects the nearest string-literal union constituent using the shared spelling helper.</summary>
    internal Type? GetSuggestedTypeForNonexistentStringLiteralType(Type source, Type target)
    {
        string sourceValue = GetStringLiteralValue(source);
        var candidates = new List<string>();
        Type[] targetTypes = target.Types() ?? [];
        for (int index = 0; index < targetTypes.Length; index++)
        {
            Type candidate = targetTypes[index];
            if ((candidate.Flags() & TypeFlags.StringLiteral) != 0)
            {
                candidates.Add(GetStringLiteralValue(candidate));
            }
        }

        if (candidates.Count > 1000)
        {
            return null;
        }

        string suggestion = ScannerRegexp.GetSpellingSuggestionForStrings(sourceValue, candidates);
        return suggestion.Length == 0 ? null : GetStringLiteralType(suggestion);
    }

    private static NotSupportedException UnsupportedDiagnosticNameAnalysis(string branch) =>
        new($"Checker diagnostic type-name branch '{branch}' requires the full checker/symbol implementation.");
}
