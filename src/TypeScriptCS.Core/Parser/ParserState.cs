// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: captured parser list lengths for faithful Mark/Rewind rollback.

using TypeScriptCS.Ast;
using ScannerStateAlias = TypeScriptCS.Scanner.ScannerState;

namespace TypeScriptCS.Parser;

/// <summary>
/// Captures parser state needed for speculative lookahead and scanner rewinding,
/// including diagnostic, JSDoc, and reparsed-clone list lengths.
/// </summary>
internal struct ParserState
{
    internal ScannerStateAlias ScannerState;
    internal NodeFlags ContextFlags;
    internal int ParseDiagnosticsLength;
    internal int JSDiagnosticsLength;
    internal int JSDocInfosLength;
    internal int ReparsedClonesLength;
    internal bool StatementHasAwaitIdentifier;
    internal bool HasParseError;
    internal Node? CommonJSModuleIndicator;
    internal bool JSDocHasCommonJSConstruct;
}
