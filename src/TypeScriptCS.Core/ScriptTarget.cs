// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies the ECMAScript target version.</summary>
public enum ScriptTarget : int
{
    None = 0,
    /// <remarks>Deprecated: Do not use outside of options parsing and validation.</remarks>
    ES5 = 1,
    ES2015 = 2,
    ES2016 = 3,
    ES2017 = 4,
    ES2018 = 5,
    ES2019 = 6,
    ES2020 = 7,
    ES2021 = 8,
    ES2022 = 9,
    ES2023 = 10,
    ES2024 = 11,
    ES2025 = 12,
    ES2026 = 13,
    ESNext = 99,
    JSON = 100,
    Latest = ESNext,
    LatestStandard = ES2026,
}
