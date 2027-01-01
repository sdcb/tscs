// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (GetGlobalDiagnostics,
// addDeferredDiagnostic, produceDeferredDiagnostics, addDiagnostic,
// addSuggestionDiagnostic, error, errorSkippedOnNoEmit, errorOrSuggestion,
// errorAndMaybeSuggestAwait, addErrorOrSuggestion, hasParseDiagnostics) and
// internal/checker/utilities.go (NewDiagnosticForNode,
// NewDiagnosticChainForNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: owns the single checker diagnostic state, deferred
// diagnostic production, location construction through the existing Binder
// error-range implementation, and suggestion/error routing to TypeScriptCS.
// SerializationLevel is shared with Checker/TypeDisplay; CompilerOptions is shared
// with Checker/Program. Full source-file checking remains an explicit boundary.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderHelpers = TypeScriptCS.Binder.Binder;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using DiagnosticsCollection = TypeScriptCS.Ast.DiagnosticsCollection;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int MaxSerializationLevel = 2;

    /// <summary>Stores checker error and warning diagnostics in upstream file/global order.</summary>
    internal DiagnosticsCollection Diagnostics = new();

    /// <summary>Stores suggestion diagnostics separately from errors.</summary>
    internal DiagnosticsCollection SuggestionDiagnostics = new();

    /// <summary>Stores callbacks run before global diagnostics are returned.</summary>
    internal List<Action>? DeferredDiagnosticCallbacks;

    /// <summary>Tracks recursive type-serialization depth used to suppress nested diagnostics.</summary>
    internal int SerializationLevel;

    /// <summary>Creates a diagnostic whose range is the upstream error range of its node.</summary>
    internal static Diagnostic NewDiagnosticForNode(Node? node, Message message, params object?[]? args)
    {
        SourceFile? file = null;
        TextRange loc = default;
        if (node is not null)
        {
            file = AstTools.GetSourceFileOfNode(node)
                ?? throw new InvalidOperationException("Diagnostic node is not parented to a source file.");
            loc = BinderHelpers.GetErrorRangeForNode(file, node);
        }

        return AstTools.NewDiagnostic(file, loc, message, args);
    }

    /// <summary>Prepends a message at a node unless an existing diagnostic chain already supplies the location.</summary>
    internal static Diagnostic NewDiagnosticChainForNode(
        Diagnostic? chain,
        Node? node,
        Message message,
        params object?[]? args)
    {
        if (chain is not null)
        {
            return AstTools.NewDiagnosticChain(chain, message, args);
        }

        return NewDiagnosticForNode(node, message, args);
    }

    /// <summary>Mirrors the checker-local alias for NewDiagnosticForNode.</summary>
    internal static Diagnostic CreateDiagnosticForNode(Node? node, Message message, params object?[]? args) =>
        NewDiagnosticForNode(node, message, args);

    /// <summary>Returns whether the source file has any parse diagnostics.</summary>
    internal static bool HasParseDiagnostics(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        return sourceFile.Diagnostics() is { Length: > 0 };
    }

    /// <summary>
    /// Runs deferred callbacks and returns sorted global diagnostics. Callbacks appended
    /// during production are cleared without being invoked, matching Go slice range length.
    /// </summary>
    internal Diagnostic[]? GetGlobalDiagnostics()
    {
        ProduceDeferredDiagnostics();
        return Diagnostics.GetGlobalDiagnostics();
    }

    /// <summary>
    /// Ports the checker entry boundary while full source checking is unavailable.
    /// The owning checker slice must supply CheckSourceFile before this entry can run.
    /// </summary>
    internal Diagnostic[]? GetDiagnostics(SourceFile sourceFile)
    {
        _ = sourceFile;
        throw new NotSupportedException(
            "Checker.GetDiagnostics requires checkSourceFile from the checker core slice.");
    }

    /// <summary>Ports the suggestion-diagnostic entry boundary with the same missing dependency.</summary>
    internal Diagnostic[]? GetSuggestionDiagnostics(SourceFile sourceFile)
    {
        _ = sourceFile;
        throw new NotSupportedException(
            "Checker.GetSuggestionDiagnostics requires checkSourceFile from the checker core slice.");
    }

    /// <summary>Queues a callback for execution when global diagnostics are requested.</summary>
    internal void AddDeferredDiagnostic(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        (DeferredDiagnosticCallbacks ??= new List<Action>()).Add(callback);
    }

    /// <summary>Executes queued callbacks in insertion order and clears the queue.</summary>
    internal void ProduceDeferredDiagnostics()
    {
        List<Action>? callbacks = DeferredDiagnosticCallbacks;
        if (callbacks is null)
        {
            return;
        }

        int count = callbacks.Count;
        for (int index = 0; index < count; index++)
        {
            callbacks[index]();
        }

        DeferredDiagnosticCallbacks = null;
    }

    /// <summary>Adds an error diagnostic unless recursive type serialization suppressed reporting.</summary>
    internal Diagnostic AddDiagnostic(Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (diagnostic.Category() == Category.Message)
        {
            throw new InvalidOperationException("Cannot report a Message-category diagnostic as an error.");
        }

        if (SerializationLevel < MaxSerializationLevel)
        {
            return Diagnostics.Add(diagnostic);
        }

        return diagnostic;
    }

    /// <summary>Adds a suggestion diagnostic unless recursive type serialization suppressed reporting.</summary>
    internal Diagnostic AddSuggestionDiagnostic(Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (SerializationLevel < MaxSerializationLevel)
        {
            return SuggestionDiagnostics.Add(diagnostic);
        }

        return diagnostic;
    }

    /// <summary>Creates and reports an error at the supplied node.</summary>
    internal Diagnostic Error(Node? location, Message message, params object?[]? args) =>
        AddDiagnostic(NewDiagnosticForNode(location, message, args));

    /// <summary>Creates and reports an error skipped during no-emit mode.</summary>
    internal Diagnostic ErrorSkippedOnNoEmit(Node? location, Message message, params object?[]? args)
    {
        Diagnostic diagnostic = Error(location, message, args);
        diagnostic.SetSkippedOnNoEmit();
        return diagnostic;
    }

    /// <summary>Reports a diagnostic as an error or a copied suggestion according to the flag.</summary>
    internal void ErrorOrSuggestion(bool isError, Node? location, Message message, params object?[]? args) =>
        AddErrorOrSuggestion(isError, NewDiagnosticForNode(location, message, args));

    /// <summary>Reports an error and optionally attaches the missing-await related diagnostic.</summary>
    internal Diagnostic ErrorAndMaybeSuggestAwait(
        Node? location,
        bool maybeMissingAwait,
        Message message,
        params object?[]? args)
    {
        Diagnostic diagnostic = Error(location, message, args);
        if (maybeMissingAwait)
        {
            diagnostic.AddRelatedInfo(CreateDiagnosticForNode(location, DiagnosticMessages.DidYouForgetToUseAwait));
        }

        return diagnostic;
    }

    /// <summary>Adds an existing diagnostic as an error or converts a shallow copy into a suggestion.</summary>
    internal void AddErrorOrSuggestion(bool isError, Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (isError)
        {
            AddDiagnostic(diagnostic);
            return;
        }

        Diagnostic suggestion = diagnostic.Clone();
        suggestion.SetCategory(Category.Suggestion);
        AddSuggestionDiagnostic(suggestion);
    }
}
