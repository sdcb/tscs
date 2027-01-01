// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/packagejson/validated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the package.json typed-field contract to C#.

namespace TypeScriptCS.PackageJson;

/// <summary>Exposes validation metadata for a typed package.json field.</summary>
internal interface TypeValidatedField
{
    /// <summary>Returns whether the field occurred in the JSON object.</summary>
    bool IsPresent();

    /// <summary>Returns whether the field's value matched its expected JSON type.</summary>
    bool IsValid();

    /// <summary>Returns the expected JSON type name.</summary>
    string ExpectedJSONType();

    /// <summary>Returns the actual JSON type name, or the empty string when absent.</summary>
    string ActualJSONType();
}
