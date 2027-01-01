// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/diagnostics.go and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: grants the dedicated LSP syntax verification assembly
// access to internal syntax-service and diagnostic conversion types.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("LSPSyntaxVerifier")]
