// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{printer.go,utilities.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated printer entry, text resolution, and node dispatch to C#.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Literals;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.Scanner;
using TypeScriptCS.SourceMap;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TypeScriptCS.Printer.Emit;

/// <summary>Pretty-prints a TypeScript or JavaScript syntax tree through an emit writer.</summary>
internal sealed partial class Printer
{
    private readonly EmitContext _emitContext;
    private readonly Dictionary<Node, Symbol?> _idToSymbol = new(ReferenceEqualityComparer.Instance);

    private SourceFile? _currentSourceFile;
    private Dictionary<string, Node>? _uniqueHelperNames;
    private int _nextListElementPos;
    private EmitTextWriter? _writer;
    private EmitTextWriter? _ownWriter;
    private WriteKind _writeKind;
    private bool _sourceMapsDisabled = true;
    private int _containerPos;
    private int _containerEnd;
    private int _declarationListContainerEnd;
    private bool _commentsDisabled;
    private bool _inExtends;

    /// <summary>Initializes a printer with the supplied options, callbacks, and emit context.</summary>
    internal Printer(PrinterOptions? options = null, PrintHandlers? handlers = null, EmitContext? emitContext = null)
    {
        Options = options ?? new PrinterOptions();
        Handlers = handlers ?? new PrintHandlers();
        _emitContext = emitContext ?? new EmitContext();
        _containerPos = -1;
        _containerEnd = -1;
        _declarationListContainerEnd = -1;
        _commentsDisabled = Options.RemoveComments;
    }

    /// <summary>Creates a printer with the supplied options, callbacks, and emit context.</summary>
    internal static Printer NewPrinter(
        PrinterOptions? options = null,
        PrintHandlers? handlers = null,
        EmitContext? emitContext = null)
    {
        return new Printer(options, handlers, emitContext);
    }

    internal PrinterOptions Options { get; }

    internal PrintHandlers Handlers { get; }

    internal Dictionary<Node, Symbol?> IdToSymbol => _idToSymbol;

    private EmitTextWriter Writer => _writer ?? throw new InvalidOperationException("Printer has no active writer.");

    private string? GetLiteralTextOfNode(Node node, SourceFile? sourceFile, GetLiteralTextFlags flags)
    {
        if (node.Kind == Kind.StringLiteral)
        {
            Node? textSourceNode = _emitContext.TextSource(node);
            if (textSourceNode is not null)
            {
                string text;
                switch (textSourceNode.Kind)
                {
                    default:
                        return GetLiteralTextOfNode(textSourceNode, AstTools.GetSourceFileOfNode(textSourceNode), flags);
                    case Kind.NumericLiteral:
                        text = NodeAccessors.Text(textSourceNode);
                        break;
                    case Kind.Identifier:
                    case Kind.PrivateIdentifier:
                    case Kind.JsxNamespacedName:
                        text = GetTextOfNode(textSourceNode, includeTrivia: false);
                        break;
                }

                if ((flags & GetLiteralTextFlags.JsxAttributeEscape) != 0)
                {
                    return "\"" + EscapeUtilities.EscapeJsxAttributeString(text, QuoteChar.DoubleQuote) + "\"";
                }

                if ((flags & GetLiteralTextFlags.NeverAsciiEscape) != 0 ||
                    (_emitContext.EmitFlags(node) & EmitFlags.NoAsciiEscaping) != 0)
                {
                    return "\"" + EscapeUtilities.EscapeString(text, QuoteChar.DoubleQuote) + "\"";
                }

                return "\"" + EscapeUtilities.EscapeNonAsciiString(text, QuoteChar.DoubleQuote) + "\"";
            }
        }

        if ((_emitContext.EmitFlags(node) & EmitFlags.NoAsciiEscaping) != 0)
        {
            flags |= GetLiteralTextFlags.NeverAsciiEscape;
        }

        if ((int)Options.Target >= (int)ScriptTarget.ES2021)
        {
            flags |= GetLiteralTextFlags.AllowNumericSeparator;
        }

        return LiteralText.GetLiteralText(
            node,
            sourceFile ?? _currentSourceFile,
            flags);
    }

    private string GetTextOfNode(Node node, bool includeTrivia)
    {
        if (node.Kind == Kind.StringLiteral)
        {
            Node? textSourceNode = _emitContext.TextSource(node);
            if (textSourceNode is not null)
            {
                return GetTextOfNode(textSourceNode, includeTrivia);
            }
        }

        bool canUseSourceFile = _currentSourceFile is not null &&
                                node.Parent is not null &&
                                !EmitUtilities.NodeIsSynthesized(node);

        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.JsxNamespacedName:
                SourceFile? nodeFile = AstTools.GetSourceFileOfNode(node);
                SourceFile? originalCurrent = _currentSourceFile is null
                    ? null
                    : _emitContext.MostOriginal(_currentSourceFile)?.AsSourceFile();
                if (!canUseSourceFile || !ReferenceEquals(nodeFile, originalCurrent))
                {
                    return NodeAccessors.Text(node);
                }

                return LiteralSourceText.GetSourceTextOfNodeFromSourceFile(_currentSourceFile!, node, includeTrivia);
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
            case Kind.TemplateMiddle:
            case Kind.TemplateTail:
                return GetLiteralTextOfNode(node, sourceFile: null, GetLiteralTextFlags.None)!;
            default:
                throw new InvalidOperationException("Unexpected node: " + node.KindString());
        }
    }

    //
    // Low-level writing

    private void WriteAs(string text, WriteKind writeKind)
    {
        switch (writeKind)
        {
            case WriteKind.None:
                Writer.Write(text);
                break;
            case WriteKind.Parameter:
                WriteParameter(text);
                break;
            case WriteKind.Keyword:
                WriteKeyword(text);
                break;
            case WriteKind.Operator:
                WriteOperator(text);
                break;
            case WriteKind.Property:
                WriteProperty(text);
                break;
            case WriteKind.Punctuation:
                WritePunctuation(text);
                break;
            case WriteKind.StringLiteral:
                Writer.WriteStringLiteral(text);
                break;
            case WriteKind.Comment:
                WriteComment(text);
                break;
            case WriteKind.Literal:
                WriteLiteral(text);
                break;
            default:
                throw new InvalidOperationException("Unexpected printer WriteKind: " + writeKind);
        }
    }

    private void Write(string text)
    {
        WriteAs(text, _writeKind);
    }

    private WriteKind SetWriteKind(WriteKind kind)
    {
        WriteKind previous = _writeKind;
        _writeKind = kind;
        return previous;
    }

    private void WriteSymbol(string text, Symbol? symbol)
    {
        if (symbol is null)
        {
            Write(text);
        }
        else
        {
            Writer.WriteSymbol(text, symbol);
        }
    }

    private void WriteLiteral(string text) => Writer.WriteLiteral(text);

    private void WritePunctuation(string text) => Writer.WritePunctuation(text);

    private void WriteOperator(string text) => Writer.WriteOperator(text);

    private void WriteKeyword(string text) => Writer.WriteKeyword(text);

    private void WriteProperty(string text) => Writer.WriteProperty(text);

    private void WriteParameter(string text) => Writer.WriteParameter(text);

    private void WriteComment(string text) => Writer.WriteComment(text);

    private void WriteSpace() => Writer.WriteSpace(" ");

    private void WriteLine() => Writer.WriteLine();

    private void WriteLineRepeat(int count)
    {
        for (int index = 0; index < count; index++)
        {
            WriteLine();
        }
    }

    private void WriteLines(string text)
    {
        string[] lines = StringUtilities.SplitLines(text);
        int indentation = StringUtilities.GuessIndentation(lines);
        foreach (string originalLine in lines)
        {
            string line = originalLine;
            if (indentation > 0)
            {
                line = RemoveLeadingUTF8Bytes(line, indentation);
            }

            if (line.Length > 0)
            {
                WriteLine();
                Write(line);
            }
        }
    }

    private static string RemoveLeadingUTF8Bytes(string line, int byteCount)
    {
        int index = 0;
        int consumed = 0;
        while (index < line.Length && consumed < byteCount)
        {
            JsStringEncoding.DecodeRune(line, index, out int charCount, out int runeBytes);
            consumed += runeBytes;
            index += charCount;
        }

        return line[index..];
    }

    private void WriteTrailingSemicolon() => Writer.WriteTrailingSemicolon(";");

    private void IncreaseIndent() => Writer.IncreaseIndent();

    private void DecreaseIndent() => Writer.DecreaseIndent();

    private void IncreaseIndentIf(bool indentRequested)
    {
        if (indentRequested)
        {
            IncreaseIndent();
        }
    }

    private void DecreaseIndentIf(bool indentRequested)
    {
        if (indentRequested)
        {
            DecreaseIndent();
        }
    }

    //
    // General entry points

    /// <summary>Emits a node into the printer's reusable writer and returns the complete text.</summary>
    internal string Emit(Node node, SourceFile? sourceFile)
    {
        _ownWriter ??= WriterImpl.NewTextWriter(
            EmitUtilities.GetNewLineCharacter(Options.NewLine),
            indentSize: 0);

        Write(node, sourceFile, _ownWriter, sourceMapGenerator: null);
        string text = _ownWriter.ToString() ?? string.Empty;
        _ownWriter.Clear();
        return text;
    }

    /// <summary>Emits a source file into the printer's reusable writer and returns the complete text.</summary>
    internal string EmitSourceFile(SourceFile sourceFile)
    {
        return Emit(sourceFile, sourceFile);
    }

    private void SetSourceFile(SourceFile? sourceFile)
    {
        _currentSourceFile = sourceFile;
        _uniqueHelperNames = null;
        if (sourceFile is not null)
        {
            if ((_emitContext.EmitFlags(_emitContext.MostOriginal(sourceFile)!) & EmitFlags.ExternalHelpers) != 0)
            {
                _uniqueHelperNames = new Dictionary<string, Node>(StringComparer.Ordinal);
            }

            SetSourceMapSource(GetSourceMapSource(sourceFile));
        }
    }

    /// <summary>Writes a node using the supplied writer, preserving and restoring printer state.</summary>
    internal void Write(Node node, SourceFile? sourceFile, EmitTextWriter writer, Generator? sourceMapGenerator)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(writer);

        SourceFile? savedCurrentSourceFile = _currentSourceFile;
        EmitTextWriter? savedWriter = _writer;
        Dictionary<string, Node>? savedUniqueHelperNames = _uniqueHelperNames;
        bool savedSourceMapsDisabled = _sourceMapsDisabled;
        Generator? savedSourceMapGenerator = _sourceMapGenerator;
        ISourceMapSource? savedSourceMapSource = _sourceMapSource;
        SourceIndex savedSourceMapSourceIndex = _sourceMapSourceIndex;
        LineCharacterCache? savedSourceMapLineCharCache = _sourceMapLineCharCache;

        _sourceMapsDisabled = sourceMapGenerator is null;
        _sourceMapGenerator = sourceMapGenerator;
        _sourceMapSource = null;
        _sourceMapSourceIndex = new SourceIndex(-1);
        _sourceMapLineCharCache = null;
        SetSourceFile(sourceFile);
        if (Options.OmitTrailingSemicolon)
        {
            writer = TrailingSemicolonDeferringWriter.GetTrailingSemicolonDeferringWriter(writer);
        }

        _writer = writer;
        _writer.Clear();
        if (sourceFile is not null && ReferenceEquals(node, sourceFile) && _writer is WriterImpl growableWriter)
        {
            growableWriter.Grow(JsStringEncoding.GetByteLength(sourceFile.Text));
        }

        switch (node.Kind)
        {
            case Kind.TemplateHead:
                EmitTemplateHead((TemplateHead)node);
                break;
            case Kind.TemplateMiddle:
                EmitTemplateMiddle((TemplateMiddle)node);
                break;
            case Kind.TemplateTail:
                EmitTemplateTail((TemplateTail)node);
                break;
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.PrivateIdentifier:
                EmitPrivateIdentifier((PrivateIdentifier)node);
                break;
            case Kind.QualifiedName:
                EmitQualifiedName((QualifiedName)node);
                break;
            case Kind.ComputedPropertyName:
                EmitComputedPropertyName((ComputedPropertyName)node);
                break;
            case Kind.Parameter:
                EmitParameter((ParameterDeclaration)node);
                break;
            case Kind.TypeParameter:
                EmitTypeParameter((TypeParameterDeclaration)node);
                break;
            case Kind.Decorator:
                EmitDecorator((Decorator)node);
                break;
            case Kind.GetAccessor:
                EmitAccessorDeclaration(Kind.GetKeyword, node);
                break;
            case Kind.SetAccessor:
                EmitAccessorDeclaration(Kind.SetKeyword, node);
                break;
            case Kind.PropertySignature:
                EmitPropertySignature((PropertySignatureDeclaration)node);
                break;
            case Kind.MethodSignature:
                EmitMethodSignature((MethodSignatureDeclaration)node);
                break;
            case Kind.CallSignature:
                EmitCallSignature((CallSignatureDeclaration)node);
                break;
            case Kind.ConstructSignature:
                EmitConstructSignature((ConstructSignatureDeclaration)node);
                break;
            case Kind.IndexSignature:
                EmitIndexSignature((IndexSignatureDeclaration)node);
                break;
            case Kind.PropertyDeclaration:
                EmitPropertyDeclaration((PropertyDeclaration)node);
                break;
            case Kind.MethodDeclaration:
                EmitMethodDeclaration((MethodDeclaration)node);
                break;
            case Kind.ClassStaticBlockDeclaration:
                EmitClassStaticBlockDeclaration((ClassStaticBlockDeclaration)node);
                break;
            case Kind.Constructor:
                EmitConstructor((ConstructorDeclaration)node);
                break;
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
                EmitBindingPattern((BindingPattern)node);
                break;
            case Kind.BindingElement:
                EmitBindingElement((BindingElement)node);
                break;
            case Kind.TemplateSpan:
                EmitTemplateSpan((TemplateSpan)node);
                break;
            case Kind.SemicolonClassElement:
                EmitSemicolonClassElement((SemicolonClassElement)node);
                break;
            case Kind.VariableDeclaration:
                EmitVariableDeclaration((VariableDeclaration)node);
                break;
            case Kind.VariableDeclarationList:
                EmitVariableDeclarationList((VariableDeclarationList)node);
                break;
            case Kind.ModuleBlock:
                EmitModuleBlock((ModuleBlock)node);
                break;
            case Kind.CaseBlock:
                EmitCaseBlock((CaseBlock)node);
                break;
            case Kind.ImportClause:
                EmitImportClause((ImportClause)node);
                break;
            case Kind.NamespaceImport:
                EmitNamespaceImport((NamespaceImport)node);
                break;
            case Kind.NamedImports:
                EmitNamedImports((NamedImports)node);
                break;
            case Kind.ImportSpecifier:
                EmitImportSpecifier((ImportSpecifier)node);
                break;
            case Kind.NamespaceExport:
                EmitNamespaceExport((NamespaceExport)node);
                break;
            case Kind.NamedExports:
                EmitNamedExports((NamedExports)node);
                break;
            case Kind.ExportSpecifier:
                EmitExportSpecifier((ExportSpecifier)node);
                break;
            case Kind.ImportAttributes:
                EmitImportAttributes((ImportAttributes)node);
                break;
            case Kind.ImportAttribute:
                EmitImportAttribute((ImportAttribute)node);
                break;
            case Kind.ExternalModuleReference:
                EmitExternalModuleReference((ExternalModuleReference)node);
                break;
            case Kind.CaseClause:
                EmitCaseClause((CaseClause)node);
                break;
            case Kind.DefaultClause:
                EmitDefaultClause((DefaultClause)node);
                break;
            case Kind.HeritageClause:
                EmitHeritageClause((HeritageClause)node);
                break;
            case Kind.CatchClause:
                EmitCatchClause((CatchClause)node);
                break;
            case Kind.PropertyAssignment:
                EmitPropertyAssignment((PropertyAssignment)node);
                break;
            case Kind.ShorthandPropertyAssignment:
                EmitShorthandPropertyAssignment((ShorthandPropertyAssignment)node);
                break;
            case Kind.SpreadAssignment:
                EmitSpreadAssignment((SpreadAssignment)node);
                break;
            case Kind.EnumMember:
                EmitEnumMember((EnumMember)node);
                break;
            case Kind.NotEmittedTypeElement:
                EmitNotEmittedTypeElement((NotEmittedTypeElement)node);
                break;
            case Kind.JsxText:
                EmitJsxText((JsxText)node);
                break;
            case Kind.JsxOpeningElement:
                EmitJsxOpeningElement((JsxOpeningElement)node);
                break;
            case Kind.JsxOpeningFragment:
                EmitJsxOpeningFragment((JsxOpeningFragment)node);
                break;
            case Kind.JsxClosingElement:
                EmitJsxClosingElement((JsxClosingElement)node);
                break;
            case Kind.JsxClosingFragment:
                EmitJsxClosingFragment((JsxClosingFragment)node);
                break;
            case Kind.JsxAttribute:
                EmitJsxAttribute((JsxAttribute)node);
                break;
            case Kind.JsxAttributes:
                EmitJsxAttributes((JsxAttributes)node);
                break;
            case Kind.JsxSpreadAttribute:
                EmitJsxSpreadAttribute((JsxSpreadAttribute)node);
                break;
            case Kind.JsxExpression:
                EmitJsxExpression((JsxExpression)node);
                break;
            case Kind.JsxNamespacedName:
                EmitJsxNamespacedName((JsxNamespacedName)node);
                break;
            case Kind.SourceFile:
                EmitSourceFileNode((SourceFile)node);
                break;
            default:
                if (AstTools.IsTypeNodeKind(node.Kind))
                {
                    EmitTypeNodeOutsideExtends(node);
                }
                else if (IsStatement(node))
                {
                    EmitStatement(node);
                }
                else if (AstTools.IsExpression(node))
                {
                    EmitExpression(node, OperatorPrecedence.Lowest);
                }
                else if (AstTools.IsKeywordKind(node.Kind))
                {
                    EmitKeywordNode(node);
                }
                else if (AstTools.IsPunctuationKind(node.Kind))
                {
                    EmitPunctuationNode(node);
                }
                else if (AstTools.IsJSDocKind(node.Kind))
                {
                    throw UnsupportedNode("JSDoc", node);
                }
                else
                {
                    throw UnsupportedNode("node kind", node);
                }

                break;
        }

        _currentSourceFile = savedCurrentSourceFile;
        _writer = savedWriter;
        _uniqueHelperNames = savedUniqueHelperNames;
        _sourceMapsDisabled = savedSourceMapsDisabled;
        _sourceMapGenerator = savedSourceMapGenerator;
        _sourceMapSource = savedSourceMapSource;
        _sourceMapSourceIndex = savedSourceMapSourceIndex;
        _sourceMapLineCharCache = savedSourceMapLineCharCache;
    }

    private static bool IsStatement(Node node)
    {
        return AstTools.IsStatementKindButNotDeclarationKind(node.Kind) ||
               AstTools.IsDeclarationStatementKind(node.Kind) ||
               IsBlockStatement(node);
    }

    private static bool IsBlockStatement(Node node)
    {
        if (node.Kind != Kind.Block)
        {
            return false;
        }

        if (node.Parent is not null &&
            (node.Parent.Kind == Kind.TryStatement || node.Parent.Kind == Kind.CatchClause))
        {
            return false;
        }

        return node.Parent is null || !AstTools.IsFunctionLikeKind(node.Parent.Kind);
    }

    private static NotSupportedException UnsupportedNode(string category, Node node)
    {
        return new NotSupportedException($"Printer slice does not implement {category}: {node.KindString()}.");
    }
}
