// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes checker diagnostic internals to the dedicated
// Checker/Diagnostics differential verifier only.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CheckDiagVerifier")]
