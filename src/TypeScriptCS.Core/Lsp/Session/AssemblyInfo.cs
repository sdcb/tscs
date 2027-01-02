// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go and tsc/internal/project/session.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: grants the dedicated LSP session verifier access
// to internal session dispatch services without widening the production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("LSPSessionVerifier")]
