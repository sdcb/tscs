// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition and String behavior from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies how JSX syntax is emitted.</summary>
public enum JsxEmit : int
{
    None = 0,
    Preserve = 1,
    React = 2,
    ReactNative = 3,
    ReactJSX = 4,
    ReactJSXDev = 5,
}

/// <summary>Implements the upstream JsxEmit.String behavior.</summary>
public static class JsxEmitStringer
{
    /// <summary>Returns the canonical JSX emit name or throws for unsupported values.</summary>
    public static string String(this JsxEmit value)
    {
        return value switch
        {
            0 => throw new InvalidOperationException("should not use zero value of JsxEmit"),
            JsxEmit.Preserve => "preserve",
            JsxEmit.React => "react",
            JsxEmit.ReactNative => "react-native",
            JsxEmit.ReactJSX => "react-jsx",
            JsxEmit.ReactJSXDev => "react-jsxdev",
            _ => throw new InvalidOperationException("unhandled case in JsxEmit.String"),
        };
    }
}
