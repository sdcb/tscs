// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileInclude.go (referenceFileLocation subset).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated reference text extraction and diagnostic location creation
// with UTF-8 byte offsets for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>Identifies the source file and syntax node or directive that created a file reference.</summary>
internal sealed class ReferenceFileLocation
{
    /// <summary>Gets or sets the source file containing the reference.</summary>
    internal SourceFile? File { get; set; }

    /// <summary>Gets or sets the import specifier node, when the reference is an import.</summary>
    internal Node? Node { get; set; }

    /// <summary>Gets or sets the reference directive, when the reference is not an import.</summary>
    internal FileReference? Ref { get; set; }

    /// <summary>Gets or sets the resolved package identity, or the zero value when absent.</summary>
    internal PackageId PackageId { get; set; }

    /// <summary>Gets or sets whether the import was synthesized rather than parsed from source text.</summary>
    internal bool IsSynthetic { get; set; }

    /// <summary>Returns the reference spelling from source text or reconstructs text for a synthetic node.</summary>
    internal string Text()
    {
        if (Node is not null)
        {
            if (!IsNodeSynthesized(Node))
            {
                string text = File!.Text;
                int pos = ScannerClass.SkipTrivia(text, Node.Loc.Pos);
                return PathText.SliceUtf8(text, pos, Node.End());
            }

            return "\"" + NodeAccessors.Text(Node) + "\"";
        }

        return PathText.SliceUtf8(File!.Text, Ref!.Pos, Ref.End);
    }

    /// <summary>Creates a diagnostic at the reference node's trivia-skipped range or the directive's range.</summary>
    internal Diagnostic DiagnosticAt(Message message, params object?[] args)
    {
        if (Node is not null)
        {
            return ConfigOptionConversion.CreateDiagnosticForNodeInSourceFile(File!, Node, message, args);
        }

        return AstFactory.NewDiagnostic(File, Ref!.TextRange, message, args);
    }

    private static bool IsNodeSynthesized(Node node)
        => node.Loc.Pos < 0 || node.Loc.End < 0;
}
