// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated SourceFile diagnostic storage and binding setters.

namespace TypeScriptCS.Ast;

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
