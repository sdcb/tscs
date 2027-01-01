// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using ScannerStateAlias = TypeScriptCS.Scanner.ScannerState;

namespace TypeScriptCS.Parser;

/// <summary>
/// Captures parser state needed for speculative lookahead and scanner rewinding.
/// Diagnostic and JSDoc list lengths are added when their storage is integrated.
/// </summary>
internal struct ParserState
{
    internal ScannerStateAlias ScannerState;
    internal NodeFlags ContextFlags;
    internal bool StatementHasAwaitIdentifier;
    internal bool HasParseError;
    internal Node? CommonJSModuleIndicator;
    internal bool JSDocHasCommonJSConstruct;
}
