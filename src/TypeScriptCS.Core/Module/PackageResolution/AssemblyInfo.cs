// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/module.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes package-resolution internals only to the
// dedicated verification assembly.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("PackageResolutionVerifier")]
