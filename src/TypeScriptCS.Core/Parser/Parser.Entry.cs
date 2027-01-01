// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated production statement dispatch, direct expression entry wiring,
// missing-semicolon diagnostics, and parser diagnostic recording to C# for TypeScriptCS.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerRegexp = TypeScriptCS.Scanner.Regexp;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private static readonly string[] ViableKeywordSuggestions = ScannerClass.GetViableKeywordSuggestions();
    private BinaryExpressionParseDependencies? _productionBinaryDependencies;
    private AssignmentExpressionParseDependencies? _productionExpressionDependencies;

    /// <summary>
    /// Wires the remaining missing-list hook and the shared property-name method into one
    /// production parser instance.
    /// </summary>
    private void InitializeEntryParserHooks()
    {
        CreateMissingListNodeListHook = CreateMissingList;
        ParsePropertyNameHook = ParsePropertyName;
        ParseTypeHook = ParseType;
        ParseAssignmentExpressionOrHigherHook = () =>
            ParseAssignmentExpressionOrHigher(GetProductionExpressionDependencies());
        ParseExpressionDelegate = static parser =>
            parser.ParseExpression(parser.GetProductionExpressionDependencies());
        WithJSDocDelegate = static (parser, node, info) =>
        {
            _ = parser.WithJSDoc(node, info);
        };
        LoopDependencies = new LoopStatementParseDependencies(
            static parser => parser.ParseStatement(),
            GetProductionExpressionDependencies());
    }

    private BinaryExpressionParseDependencies GetProductionBinaryDependencies()
    {
        return _productionBinaryDependencies ??= new BinaryExpressionParseDependencies(
            static parser => parser.ParseUnaryExpressionOrHigher(),
            static parser => parser.ParseType(),
            static (parser, node) => CheckProductionJSSyntax(parser, node),
            static (parser, node) => CheckProductionCommonJSModuleIndicator(parser, node));
    }

    private AssignmentExpressionParseDependencies GetProductionExpressionDependencies()
    {
        return _productionExpressionDependencies ??= new AssignmentExpressionParseDependencies(
            static (parser, precedence) => parser.ParseBinaryExpressionOrHigher(
                precedence,
                parser.GetProductionBinaryDependencies()),
            static (parser, left, operatorToken, right, pos) => parser.MakeBinaryExpression(
                left,
                operatorToken,
                right,
                pos,
                CheckProductionCommonJSModuleIndicator),
            static parser => parser.NextTokenIsIdentifierOrKeywordOnSameLine()
                || ((parser.Token == Kind.NumericLiteral
                        || parser.Token == Kind.BigIntLiteral
                        || parser.Token == Kind.StringLiteral)
                    && !parser.HasPrecedingLineBreak()),
            static parser => parser.NextTokenIsIdentifier(),
            static parser => parser.IsStartOfExpression(),
            static parser => parser.IsStartOfStatement(),
            static parser => parser.ParseTypeParameters(),
            static (parser, flags, allowAmbiguity) =>
                parser.ParseParametersWorker(flags, allowAmbiguity),
            static (parser, returnToken, isType) => parser.ParseReturnType(returnToken, isType),
            static (parser, flags, diagnosticMessage) =>
                throw new NotSupportedException(
                    "ParseFunctionBlock is not integrated in Parser.Entry for loop-contained arrow functions " +
                    $"at UTF-8 byte {parser.NodePos()}."),
            static parser => parser.ParseModifiersForArrowFunction(),
            static parser => parser.CreateMissingList(),
            static list => IsMissingNodeList(list),
            static (parser, node, info) =>
            {
                _ = parser.WithJSDoc(node, info);
            },
            static (parser, node) => CheckProductionJSSyntax(parser, node));
    }

    private static Node CheckProductionJSSyntax(Parser parser, Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        throw new NotSupportedException(
            $"CheckJSSyntax is not integrated in Parser.Entry for expressions at UTF-8 byte {parser.NodePos()}.");
    }

    private static Node CheckProductionCommonJSModuleIndicator(Parser parser, Node node)
    {
        if (parser.CommonJSModuleIndicator is not null
            || (node.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            return node;
        }

        throw new NotSupportedException(
            $"CheckCommonJSModuleIndicator is not integrated in Parser.Entry at UTF-8 byte {parser.NodePos()}.");
    }

    /// <summary>
    /// Parses one statement in upstream dispatch order, using the integrated production slices and
    /// failing explicitly for branches whose parser slice is not yet available.
    /// </summary>
    internal Node ParseStatement()
    {
        switch (Token)
        {
            case Kind.SemicolonToken:
                return ParseEmptyStatement();
            case Kind.OpenBraceToken:
                throw StatementBranchNotIntegrated(Token);
            case Kind.VarKeyword:
                return ParseVariableStatement(NodePos(), GetJSDocScannerInfo(), null /*modifiers*/);
            case Kind.LetKeyword:
                if (IsLetDeclaration())
                {
                    return ParseVariableStatement(NodePos(), GetJSDocScannerInfo(), null /*modifiers*/);
                }

                break;
            case Kind.AwaitKeyword:
                if (IsAwaitUsingDeclaration())
                {
                    return ParseVariableStatement(NodePos(), GetJSDocScannerInfo(), null /*modifiers*/);
                }

                break;
            case Kind.UsingKeyword:
                if (IsUsingDeclaration())
                {
                    return ParseVariableStatement(NodePos(), GetJSDocScannerInfo(), null /*modifiers*/);
                }

                break;
            case Kind.FunctionKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.ClassKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.IfKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.DoKeyword:
                return ParseDoStatement();
            case Kind.WhileKeyword:
                return ParseWhileStatement();
            case Kind.ForKeyword:
                return ParseForOrForInOrForOfStatement();
            case Kind.ContinueKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.BreakKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.ReturnKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.WithKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.SwitchKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.ThrowKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.TryKeyword:
            case Kind.CatchKeyword:
            case Kind.FinallyKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.DebuggerKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.AtToken:
                return ParseDeclaration();
            case Kind.AsyncKeyword:
            case Kind.InterfaceKeyword:
            case Kind.TypeKeyword:
            case Kind.ModuleKeyword:
            case Kind.NamespaceKeyword:
            case Kind.DeclareKeyword:
            case Kind.ConstKeyword:
            case Kind.EnumKeyword:
            case Kind.ExportKeyword:
            case Kind.ImportKeyword:
            case Kind.PrivateKeyword:
            case Kind.ProtectedKeyword:
            case Kind.PublicKeyword:
            case Kind.AbstractKeyword:
            case Kind.AccessorKeyword:
            case Kind.StaticKeyword:
            case Kind.ReadonlyKeyword:
            case Kind.GlobalKeyword:
                if (IsStartOfDeclaration())
                {
                    return ParseDeclaration();
                }

                break;
        }

        return ParseExpressionOrLabeledStatement();
    }

    /// <summary>
    /// Parses declaration modifiers and dispatches to the available declaration worker, preserving
    /// upstream ambient-context handling for <c>declare</c>.
    /// </summary>
    internal Node ParseDeclaration()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        bool isAmbient = false;
        if (modifiers?.Nodes is { } modifierNodes)
        {
            foreach (Node modifier in modifierNodes)
            {
                if (modifier.Kind == Kind.DeclareKeyword)
                {
                    isAmbient = true;
                    break;
                }
            }

            if (isAmbient)
            {
                foreach (Node modifier in modifierNodes)
                {
                    modifier.Flags |= NodeFlags.Ambient;
                }
            }
        }

        if (!isAmbient)
        {
            return ParseDeclarationWorker(pos, jsdoc, modifiers);
        }

        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.Ambient, true);
        Node result = ParseDeclarationWorker(pos, jsdoc, modifiers);
        ContextFlags = saveContextFlags;
        return result;
    }

    private Node ParseDeclarationWorker(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        switch (Token)
        {
            case Kind.VarKeyword:
            case Kind.LetKeyword:
            case Kind.ConstKeyword:
            case Kind.UsingKeyword:
                return ParseVariableStatement(pos, jsdoc, modifiers);
            case Kind.AwaitKeyword:
                if (IsAwaitUsingDeclaration())
                {
                    return ParseVariableStatement(pos, jsdoc, modifiers);
                }

                break;
            case Kind.FunctionKeyword:
            case Kind.ClassKeyword:
            case Kind.InterfaceKeyword:
            case Kind.TypeKeyword:
            case Kind.EnumKeyword:
            case Kind.GlobalKeyword:
            case Kind.ModuleKeyword:
            case Kind.NamespaceKeyword:
                throw StatementBranchNotIntegrated(Token);
            case Kind.ImportKeyword:
                return ParseImportDeclarationOrImportEqualsDeclaration(pos, jsdoc, modifiers);
            case Kind.ExportKeyword:
                NextToken();
                switch (Token)
                {
                    case Kind.DefaultKeyword:
                    case Kind.EqualsToken:
                        return ParseExportAssignment(pos, jsdoc, modifiers);
                    case Kind.AsKeyword:
                        return ParseNamespaceExportDeclaration(pos, jsdoc, modifiers);
                    default:
                        return ParseExportDeclaration(pos, jsdoc, modifiers);
                }
        }

        if (modifiers is not null)
        {
            int errorPos = NodePos();
            ReportParseErrorAtRange(
                new TextRange(errorPos, errorPos),
                DiagnosticMessages.DeclarationExpected);
            return FinishNode(Factory.NewMissingDeclaration(modifiers), pos);
        }

        throw new InvalidOperationException("Unhandled case in ParseDeclarationWorker");
    }

    private NotSupportedException StatementBranchNotIntegrated(Kind token)
    {
        return new NotSupportedException(
            $"ParseStatement branch for {token} is not integrated in Parser.Entry at UTF-8 byte {NodePos()}.");
    }

    private bool IsLetDeclaration()
    {
        // In ES6 'let' always starts a lexical declaration if followed by an identifier or { or [.
        return LookAhead(static parser => parser.NextTokenIsBindingIdentifierOrStartOfDestructuring());
    }

    private bool NextTokenIsBindingIdentifierOrStartOfDestructuring()
    {
        NextToken();
        return IsBindingIdentifier() || Token == Kind.OpenBraceToken || Token == Kind.OpenBracketToken;
    }

    internal Node ParseEmptyStatement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.SemicolonToken);
        Node result = FinishNode(Factory.NewEmptyStatement(), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    internal Node ParseExpressionOrLabeledStatement()
    {
        // Parse an expression first, then check whether an identifier is followed by a colon.
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        bool hasParen = Token == Kind.OpenParenToken;
        Node expression = ParseExpression(GetProductionExpressionDependencies());

        if (expression.Kind == Kind.Identifier && ParseOptional(Kind.ColonToken))
        {
            Node labeled = FinishNode(Factory.NewLabeledStatement(expression, ParseStatement()), pos);
            _ = WithJSDoc(labeled, jsdoc);
            return labeled;
        }

        if (!TryParseSemicolon())
        {
            ParseErrorForMissingSemicolonAfter(expression);
        }

        Node result = FinishNode(Factory.NewExpressionStatement(expression), pos);
        if (hasParen)
        {
            jsdoc &= ~JSDocScannerInfo.HasJSDoc;
        }

        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Reports the upstream missing-semicolon diagnostic for an expression statement.
    /// </summary>
    internal void ParseErrorForMissingSemicolonAfter(Node node)
    {
        if (node.Kind == Kind.TaggedTemplateExpression)
        {
            throw new NotSupportedException(
                "Tagged-template missing-semicolon diagnostics require SkipRangeTrivia and are not integrated in Parser.Entry.");
        }

        string expressionText = node is Identifier identifier ? identifier.Text : string.Empty;
        if (expressionText.Length == 0)
        {
            ReportParseErrorAtCurrentToken(
                DiagnosticMessages.X0Expected,
                ScannerClass.TokenToString(Kind.SemicolonToken));
            return;
        }

        int pos = ScannerClass.SkipTrivia(SourceText, node.Pos());
        switch (expressionText)
        {
            case "const":
            case "let":
            case "var":
                ReportParseErrorAtRange(
                    new TextRange(pos, node.End()),
                    DiagnosticMessages.VariableDeclarationNotAllowedAtThisLocation);
                return;
            case "declare":
                // If a declared node failed to parse, it would have emitted a diagnostic already.
                return;
            case "interface":
                ParseErrorForInvalidName(
                    DiagnosticMessages.InterfaceNameCannotBe0,
                    DiagnosticMessages.InterfaceMustBeGivenAName,
                    Kind.OpenBraceToken);
                return;
            case "is":
                ReportParseErrorAtRange(
                    new TextRange(pos, Scanner.TokenStart()),
                    DiagnosticMessages.ATypePredicateIsOnlyAllowedInReturnTypePositionForFunctionsAndMethods);
                return;
            case "module":
            case "namespace":
                ParseErrorForInvalidName(
                    DiagnosticMessages.NamespaceNameCannotBe0,
                    DiagnosticMessages.NamespaceMustBeGivenAName,
                    Kind.OpenBraceToken);
                return;
            case "type":
                ParseErrorForInvalidName(
                    DiagnosticMessages.TypeAliasNameCannotBe0,
                    DiagnosticMessages.TypeAliasMustBeGivenAName,
                    Kind.EqualsToken);
                return;
        }

        string suggestion = ScannerRegexp.GetSpellingSuggestionForStrings(
            expressionText,
            ViableKeywordSuggestions);
        if (suggestion.Length == 0)
        {
            suggestion = GetSpaceSuggestion(expressionText);
        }

        if (suggestion.Length != 0)
        {
            ReportParseErrorAtRange(
                new TextRange(pos, node.End()),
                DiagnosticMessages.UnknownKeywordOrIdentifierDidYouMean0,
                suggestion);
            return;
        }

        // Unknown tokens are handled with their own errors in the scanner.
        if (Token == Kind.Unknown)
        {
            return;
        }

        ReportParseErrorAtRange(
            new TextRange(pos, node.End()),
            DiagnosticMessages.UnexpectedKeywordOrIdentifier);
    }

    private void ParseErrorForInvalidName(
        Message nameDiagnostic,
        Message blankDiagnostic,
        Kind tokenIfBlankName)
    {
        if (Token == tokenIfBlankName)
        {
            ReportParseErrorAtCurrentToken(blankDiagnostic);
        }
        else
        {
            ReportParseErrorAtCurrentToken(nameDiagnostic, Scanner.TokenValue());
        }
    }

    private static string GetSpaceSuggestion(string expressionText)
    {
        byte[] expressionBytes = ScannerUTF8.Encode(expressionText);
        foreach (string keyword in ViableKeywordSuggestions)
        {
            byte[] keywordBytes = Encoding.UTF8.GetBytes(keyword);
            if (expressionBytes.Length > keywordBytes.Length + 2
                && expressionBytes.AsSpan().StartsWith(keywordBytes))
            {
                return keyword + " " + ScannerUTF8.Decode(expressionBytes.AsSpan(keywordBytes.Length));
            }
        }

        return string.Empty;
    }

    /// <summary>Records a scanner diagnostic through the upstream parser diagnostic path.</summary>
    private void RecordScanError(Message message, int start, int length, params object?[]? args)
    {
        ReportParseErrorAtRange(new TextRange(start, start + length), message, args);
    }

    /// <summary>Records a parser diagnostic at a UTF-8 byte range.</summary>
    internal Diagnostic? ReportParseErrorAtRange(TextRange loc, Message message, params object?[]? args)
    {
        Diagnostic? result = null;
        if (_parseDiagnostics.Count == 0 || _parseDiagnostics[^1].Pos() != loc.Pos)
        {
            result = AstHelpers.NewDiagnostic((SourceFile?)null, loc, message, args);
            _parseDiagnostics.Add(result);
        }

        HasParseError = true;
        return result;
    }

    /// <summary>Records a parser diagnostic at the current scanner token range.</summary>
    internal Diagnostic? ReportParseErrorAtCurrentToken(Message message, params object?[]? args)
    {
        return ReportParseErrorAtRange(Scanner.TokenRange(), message, args);
    }
}
