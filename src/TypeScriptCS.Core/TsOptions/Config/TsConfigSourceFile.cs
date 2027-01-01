// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/tsconfigparsing.go (TsConfigSourceFile subset).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>
/// Syntax shape needed by the tsconfig conversion functions. Positions are UTF-8
/// byte ranges; <see cref="Loc"/> starts at leading trivia, matching AST node
/// locations, while <see cref="TokenStart"/> is the first non-trivia byte.
/// </summary>
internal enum ConfigJsonNodeKind
{
    Object,
    Array,
    Identifier,
    String,
    Number,
    Boolean,
    Null,
    PrefixMinusNumber,
    Unsupported,
}

/// <summary>Stores one parsed property assignment or recovery element.</summary>
internal sealed class ConfigJsonProperty
{
    /// <summary>Gets or sets whether this element is a normal property assignment.</summary>
    internal bool IsPropertyAssignment { get; set; }

    /// <summary>Gets the complete element range, including leading trivia.</summary>
    internal TextRange Loc { get; set; }

    /// <summary>Gets or sets the property-name node, or null for a recovery element.</summary>
    internal ConfigJsonNode? Name { get; set; }

    /// <summary>Gets or sets the initializer node, or null for shorthand/recovery elements.</summary>
    internal ConfigJsonNode? Initializer { get; set; }

    /// <summary>Gets or sets the optional <c>?</c> token range.</summary>
    internal TextRange? QuestionTokenLoc { get; set; }
}

/// <summary>Represents the JSONC syntax subset consumed by tsconfig option conversion.</summary>
internal sealed class ConfigJsonNode
{
    /// <summary>Gets or sets the node category.</summary>
    internal ConfigJsonNodeKind Kind { get; set; }

    /// <summary>Gets or sets the node range beginning at leading trivia.</summary>
    internal TextRange Loc { get; set; }

    /// <summary>Gets or sets the first token's UTF-8 byte offset.</summary>
    internal int TokenStart { get; set; }

    /// <summary>Gets or sets the decoded string or scanner-normalized literal text.</summary>
    internal string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets whether a string literal used single quotes.</summary>
    internal bool IsSingleQuoted { get; set; }

    /// <summary>Gets or sets whether a property name was a computed name.</summary>
    internal bool IsComputedName { get; set; }

    /// <summary>Gets or sets object properties in source order.</summary>
    internal ConfigJsonProperty[] Properties { get; set; } = [];

    /// <summary>Gets or sets array elements in source order.</summary>
    internal ConfigJsonNode[] Elements { get; set; } = [];

    /// <summary>Gets or sets the operand of a negative numeric literal.</summary>
    internal ConfigJsonNode? Operand { get; set; }
}

/// <summary>
/// Holds one parsed tsconfig source. The synthetic empty statement list preserves
/// the upstream SourceFile identity used by diagnostics while the config syntax
/// tree remains owned by this parser slice.
/// </summary>
internal sealed class TsConfigSourceFile
{
    private RootedFilePath[]? _extendedSourceFiles;

    internal TsConfigSourceFile(
        RootedFilePath fileName,
        PathKey path,
        string sourceText,
        ConfigJsonNode? rootExpression,
        Diagnostic[] parseDiagnostics)
    {
        var factory = new NodeFactory();
        SourceFile sourceFile = factory.NewSourceFile(
                new SourceFileParseOptions { FileName = fileName, PathKey = path },
                sourceText,
                factory.NewNodeList([]),
                factory.NewToken(Kind.EndOfFile))
            .AsSourceFile();
        if (parseDiagnostics.Length != 0)
        {
            sourceFile.SetDiagnostics(parseDiagnostics);
        }

        SourceFile = sourceFile;
        RootExpression = rootExpression;
    }

    /// <summary>Gets the underlying source-file identity and text.</summary>
    internal SourceFile SourceFile { get; }

    /// <summary>Gets the first top-level expression, or null for an empty config.</summary>
    internal ConfigJsonNode? RootExpression { get; }

    /// <summary>Gets or sets config files inherited through <c>extends</c>.</summary>
    internal RootedFilePath[]? ExtendedSourceFiles
    {
        get => _extendedSourceFiles;
        set => _extendedSourceFiles = value;
    }
}
