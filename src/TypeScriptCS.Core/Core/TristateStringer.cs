// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/tristate_stringer_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: manually translated generated Go stringer behavior to a C# extension method.

using System.Globalization;

namespace TypeScriptCS.Core;

/// <summary>Implements the upstream Tristate.String behavior.</summary>
public static class TristateStringer
{
    /// <summary>Returns the upstream string representation of a tristate value.</summary>
    public static string String(this Tristate i)
    {
        return i switch
        {
            Tristate.TSUnknown => "TSUnknown",
            Tristate.TSFalse => "TSFalse",
            Tristate.TSTrue => "TSTrue",
            _ => "Tristate(" + ((byte)i).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }
}
