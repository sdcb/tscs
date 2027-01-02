// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/types.go and checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds mapped-type component resolution owned by
// the mapped-types checker slice; key-index cache keys live in IndexedAccess.

namespace TypeScriptCS.Checker;

internal partial class MappedType
{
    /// <summary>Eagerly resolves the iteration parameter, constraint, name, and template components.</summary>
    internal void ResolveComponents(Checker checker, Type type)
    {
        _ = checker.GetMappedTypeParameter(type);
        _ = checker.GetConstraintTypeFromMappedType(type);
        _ = checker.GetNameTypeFromMappedType(type);
        _ = checker.GetTemplateTypeFromMappedType(type);
    }
}
