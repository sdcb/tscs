// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/sourcemap/generator.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

namespace TypeScriptCS.SourceMap;

/// <summary>Identifies an entry in a source map's <c>sources</c> array.</summary>
internal readonly record struct SourceIndex(int Value)
{
    public static explicit operator SourceIndex(int value) => new(value);

    public static explicit operator int(SourceIndex value) => value.Value;
}

/// <summary>Identifies an entry in a source map's <c>names</c> array.</summary>
internal readonly record struct NameIndex(int Value)
{
    public static explicit operator NameIndex(int value) => new(value);

    public static explicit operator int(NameIndex value) => value.Value;
}
