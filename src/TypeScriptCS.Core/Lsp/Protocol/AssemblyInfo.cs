// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto and tsc/internal/ls/lsconv.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: grants the dedicated LSP protocol verification assembly access
// to internal protocol types without widening the production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("LSPProtocolVerifier")]
