// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkRegularExpressionLiteral) and
// internal/checker/grammarchecks.go (checkGrammarRegularExpressionLiteral).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports regular-expression literal checking to C# over the
// shared NodeLinks cache, Globals-backed GlobalRegExpType, Checker diagnostics, and
// UTF-8 Scanner rescanning with the same error and related-information ordering as Go.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerApi = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private ScannerApi? _regExpScanner;

    /// <summary>Checks a regular-expression literal once and returns the global RegExp interface type.</summary>
    internal Type CheckRegularExpressionLiteral(Node node)
    {
        NodeLinks links = NodeLinks.Get(node);
        if ((links.Flags & NodeCheckFlags.TypeChecked) == 0)
        {
            links.Flags |= NodeCheckFlags.TypeChecked;
            _ = CheckGrammarRegularExpressionLiteral(NodeCasts.AsRegularExpressionLiteral(node));
        }

        return RequireInitializedType(GlobalRegExpType, nameof(GlobalRegExpType));
    }

    /// <summary>
    /// Rescans a regular-expression literal when its source file has no parse diagnostics,
    /// reporting the upstream scanner and pattern errors and attaching spelling suggestions.
    /// </summary>
    internal bool CheckGrammarRegularExpressionLiteral(RegularExpressionLiteral node)
    {
        SourceFile sourceFile = AstHelpers.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Regular expression literal is not parented to a source file.");
        if (!HasParseDiagnostics(sourceFile))
        {
            Diagnostic? lastError = null;
            _regExpScanner ??= new ScannerApi();
            _regExpScanner.SetScriptTarget(LanguageVersion);
            _regExpScanner.SetLanguageVariant(sourceFile.LanguageVariant);
            _regExpScanner.SetOnError((message, start, length, args) =>
            {
                if (message.Category == Category.Message &&
                    lastError is not null &&
                    start == lastError.Pos() &&
                    length == lastError.Len())
                {
                    // For providing spelling suggestions.
                    Diagnostic related = AstHelpers.NewDiagnostic(
                        null,
                        new TextRange(start, start + length),
                        message,
                        args);
                    lastError.AddRelatedInfo(related);
                }
                else if (lastError is null || start != lastError.Pos())
                {
                    lastError = AstHelpers.NewDiagnostic(
                        sourceFile,
                        new TextRange(start, start + length),
                        message,
                        args);
                    lastError = AddDiagnostic(lastError);
                }
            });
            _regExpScanner.SetText(sourceFile.Text);
            _regExpScanner.ResetTokenState(node.Pos());
            _ = _regExpScanner.Scan();
            bool tokenIsRegularExpressionLiteral =
                _regExpScanner.ReScanSlashToken(reportErrors: true) == Kind.RegularExpressionLiteral;
            _regExpScanner.SetText(string.Empty);
            _regExpScanner.SetOnError(null);
            if (!tokenIsRegularExpressionLiteral)
            {
                throw new InvalidOperationException("False expression.");
            }

            return lastError is not null;
        }

        return false;
    }
}
