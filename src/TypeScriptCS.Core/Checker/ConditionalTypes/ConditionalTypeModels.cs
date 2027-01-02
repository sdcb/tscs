// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/types.go (ConditionalRoot.instantiations).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: completes the existing ConditionalRoot partial with the
// cache field owned by the conditional-type slice while retaining Go's nil-versus-empty
// map distinction and key-builder representation.

using System.Collections.Generic;

namespace TypeScriptCS.Checker;

internal partial class ConditionalRoot
{
    /// <summary>Cached conditional instantiations keyed by serialized outer type arguments and alias.</summary>
    internal Dictionary<CacheHashKey, Type>? Instantiations;
}
