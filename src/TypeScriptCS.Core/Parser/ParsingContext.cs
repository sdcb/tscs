// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

namespace TypeScriptCS.Parser;

/// <summary>
/// Identifies the syntactic list currently being parsed.
/// </summary>
internal enum ParsingContext : int
{
    /// <summary>Elements in the source file.</summary>
    SourceElements = 0,

    /// <summary>Statements in a block.</summary>
    BlockStatements,

    /// <summary>Clauses in a switch statement.</summary>
    SwitchClauses,

    /// <summary>Statements in a switch clause.</summary>
    SwitchClauseStatements,

    /// <summary>Members in an interface or type literal.</summary>
    TypeMembers,

    /// <summary>Members in a class declaration.</summary>
    ClassMembers,

    /// <summary>Members in an enum declaration.</summary>
    EnumMembers,

    /// <summary>Elements in a heritage clause.</summary>
    HeritageClauseElement,

    /// <summary>Variable declarations in a variable statement.</summary>
    VariableDeclarations,

    /// <summary>Binding elements in an object binding list.</summary>
    ObjectBindingElements,

    /// <summary>Binding elements in an array binding list.</summary>
    ArrayBindingElements,

    /// <summary>Expressions in an argument list.</summary>
    ArgumentExpressions,

    /// <summary>Members in an object literal.</summary>
    ObjectLiteralMembers,

    /// <summary>Attributes in a JSX element.</summary>
    JsxAttributes,

    /// <summary>Nodes between opening and closing JSX tags.</summary>
    JsxChildren,

    /// <summary>Members in an array literal.</summary>
    ArrayLiteralMembers,

    /// <summary>Parameters in a parameter list.</summary>
    Parameters,

    /// <summary>JSDoc parameters in a JSDoc function type parameter list.</summary>
    JSDocParameters,

    /// <summary>Property names in a rest type list.</summary>
    RestProperties,

    /// <summary>Type parameters in a type parameter list.</summary>
    TypeParameters,

    /// <summary>Type arguments in a type argument list.</summary>
    TypeArguments,

    /// <summary>Element types in a tuple element type list.</summary>
    TupleElementTypes,

    /// <summary>Heritage clauses for a class or interface declaration.</summary>
    HeritageClauses,

    /// <summary>Named import or export specifiers.</summary>
    ImportOrExportSpecifiers,

    /// <summary>Import attributes.</summary>
    ImportAttributes,

    /// <summary>Parsing via the JSDoc parser.</summary>
    JSDocComment,

    /// <summary>Number of parsing contexts.</summary>
    Count,
}

/// <summary>
/// Bit flags recording the active <see cref="ParsingContext"/> lists.
/// </summary>
[Flags]
internal enum ParsingContexts : int
{
    None = 0,
    SourceElements = 1 << (int)ParsingContext.SourceElements,
    BlockStatements = 1 << (int)ParsingContext.BlockStatements,
    SwitchClauses = 1 << (int)ParsingContext.SwitchClauses,
    SwitchClauseStatements = 1 << (int)ParsingContext.SwitchClauseStatements,
    TypeMembers = 1 << (int)ParsingContext.TypeMembers,
    ClassMembers = 1 << (int)ParsingContext.ClassMembers,
    EnumMembers = 1 << (int)ParsingContext.EnumMembers,
    HeritageClauseElement = 1 << (int)ParsingContext.HeritageClauseElement,
    VariableDeclarations = 1 << (int)ParsingContext.VariableDeclarations,
    ObjectBindingElements = 1 << (int)ParsingContext.ObjectBindingElements,
    ArrayBindingElements = 1 << (int)ParsingContext.ArrayBindingElements,
    ArgumentExpressions = 1 << (int)ParsingContext.ArgumentExpressions,
    ObjectLiteralMembers = 1 << (int)ParsingContext.ObjectLiteralMembers,
    JsxAttributes = 1 << (int)ParsingContext.JsxAttributes,
    JsxChildren = 1 << (int)ParsingContext.JsxChildren,
    ArrayLiteralMembers = 1 << (int)ParsingContext.ArrayLiteralMembers,
    Parameters = 1 << (int)ParsingContext.Parameters,
    JSDocParameters = 1 << (int)ParsingContext.JSDocParameters,
    RestProperties = 1 << (int)ParsingContext.RestProperties,
    TypeParameters = 1 << (int)ParsingContext.TypeParameters,
    TypeArguments = 1 << (int)ParsingContext.TypeArguments,
    TupleElementTypes = 1 << (int)ParsingContext.TupleElementTypes,
    HeritageClauses = 1 << (int)ParsingContext.HeritageClauses,
    ImportOrExportSpecifiers = 1 << (int)ParsingContext.ImportOrExportSpecifiers,
    ImportAttributes = 1 << (int)ParsingContext.ImportAttributes,
    JSDocComment = 1 << (int)ParsingContext.JSDocComment,
}
