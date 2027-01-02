// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/links.go (type alias instantiations).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: extends the shared TypeAliasLinks model with its
// instantiation cache without redefining the existing link contract.

using System.Collections.Generic;

namespace TypeScriptCS.Checker;

internal partial class TypeAliasLinks
{
    /// <summary>Maps serialized type-argument and alias identities to cached instantiations.</summary>
    internal Dictionary<CacheHashKey, Type>? Instantiations;
}
