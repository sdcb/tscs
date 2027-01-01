// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: tsc/internal/parser/parser.go and tsc/internal/parser/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: grants the dedicated parse-js corpus probe assembly
// access to internal parser contracts for reproducible JavaScript, JSX, and JSDoc
// sample differentials without widening the production API.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ParseJsCorpusProbe")]
