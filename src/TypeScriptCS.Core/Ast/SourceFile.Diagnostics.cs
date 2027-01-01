// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/ast.go and tsc/internal/ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated SourceFile diagnostic storage, binding setters, and file-bound diagnostic factories.

using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Ast;

internal sealed partial class Diagnostic
{
    internal SourceFile? _file;

    /// <summary>Gets the source file associated with this diagnostic, or null for a global diagnostic.</summary>
    public SourceFile? File() => _file;

    /// <summary>Associates this diagnostic with a source file.</summary>
    public void SetFile(SourceFile? file) => _file = file;
}

internal sealed partial class SourceFile
{
    private Diagnostic[]? _diagnostics;
    private Diagnostic[]? _jsDiagnostics;
    private Diagnostic[]? _jsdocDiagnostics;
    private Diagnostic[]? _bindDiagnostics;

    /// <summary>Gets the parse diagnostics for this file, preserving null versus an empty slice.</summary>
    public Diagnostic[]? Diagnostics() => _diagnostics;

    /// <summary>Replaces the parse diagnostics for this file.</summary>
    public void SetDiagnostics(Diagnostic[]? diags)
    {
        _diagnostics = diags;
    }

    /// <summary>Gets the JavaScript parse diagnostics for this file.</summary>
    public Diagnostic[]? JSDiagnostics() => _jsDiagnostics;

    /// <summary>Replaces the JavaScript parse diagnostics for this file.</summary>
    public void SetJSDiagnostics(Diagnostic[]? diags)
    {
        _jsDiagnostics = diags;
    }

    /// <summary>Gets the JSDoc diagnostics for this file.</summary>
    public Diagnostic[]? JSDocDiagnostics() => _jsdocDiagnostics;

    /// <summary>Replaces the JSDoc diagnostics for this file.</summary>
    public void SetJSDocDiagnostics(Diagnostic[]? diags)
    {
        _jsdocDiagnostics = diags;
    }

    /// <summary>Gets the diagnostics produced by binding this file.</summary>
    public Diagnostic[]? BindDiagnostics() => _bindDiagnostics;

    /// <summary>Replaces the diagnostics produced by binding this file.</summary>
    public void SetBindDiagnostics(Diagnostic[]? diags)
    {
        _bindDiagnostics = diags;
    }
}

internal static partial class Ast
{
    /// <summary>Creates a file-bound diagnostic from serialized fields.</summary>
    internal static Diagnostic NewDiagnosticFromSerialized(
        SourceFile? file,
        TextRange loc,
        int code,
        Category category,
        Key messageKey,
        string[]? messageArgs,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated,
        bool skippedOnNoEmit)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _messageKey = messageKey,
            _messageArgs = messageArgs,
            _messageChain = messageChain,
            _relatedInformation = relatedInformation,
            _reportsUnnecessary = reportsUnnecessary,
            _reportsDeprecated = reportsDeprecated,
            _skippedOnNoEmit = skippedOnNoEmit,
        };
    }

    /// <summary>Creates a file-bound diagnostic that uses an ad hoc message as its template.</summary>
    internal static Diagnostic NewDiagnosticFromText(
        SourceFile? file,
        TextRange loc,
        int code,
        Category category,
        string text,
        Diagnostic[]? messageChain,
        Diagnostic[]? relatedInformation,
        bool reportsUnnecessary,
        bool reportsDeprecated)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _message = DiagnosticMessages.NewAdHocMessage(text),
            _messageChain = messageChain,
            _relatedInformation = relatedInformation,
            _reportsUnnecessary = reportsUnnecessary,
            _reportsDeprecated = reportsDeprecated,
        };
    }

    /// <summary>Creates a file-bound diagnostic from a generated diagnostic message and arguments.</summary>
    internal static Diagnostic NewDiagnostic(
        SourceFile? file,
        TextRange loc,
        Message message,
        params object?[]? args)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = message.Code,
            _category = message.Category,
            _message = message,
            _messageKey = message.Key,
            _messageArgs = DiagnosticMessages.StringifyArgs(args),
            _reportsUnnecessary = message.ReportsUnnecessary,
            _reportsDeprecated = message.ReportsDeprecated,
        };
    }

    /// <summary>Creates a file-bound diagnostic from external pre-localized data.</summary>
    internal static Diagnostic NewExternalDiagnostic(
        SourceFile? file,
        TextRange loc,
        string source,
        Category category,
        int code,
        string messageText)
    {
        return new Diagnostic
        {
            _file = file,
            _loc = loc,
            _code = code,
            _category = category,
            _source = source,
            _messageText = messageText,
        };
    }
}
