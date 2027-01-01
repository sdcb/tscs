// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: C# list parsing, context decisions, recovery paths, UTF-8 byte ranges, and pooled list scratch storage.

using System.Buffers;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private static readonly Node[] MissingListNodes = new Node[0];

    /// <summary>
    /// Builds an exact-length result array without exposing scratch storage shared through the array pool.
    /// </summary>
    private struct NodeListBuilder
    {
        private Node? _node0;
        private Node? _node1;
        private Node? _node2;
        private Node? _node3;
        private Node[]? _overflow;
        private int _count;

        public readonly int Count => _count;

        public void Add(Node node)
        {
            if (_overflow is not null)
            {
                if (_count == _overflow.Length)
                {
                    Grow();
                }

                _overflow[_count++] = node;
                return;
            }

            switch (_count)
            {
                case 0:
                    _node0 = node;
                    break;
                case 1:
                    _node1 = node;
                    break;
                case 2:
                    _node2 = node;
                    break;
                case 3:
                    _node3 = node;
                    break;
                default:
                    Node[] overflow = ArrayPool<Node>.Shared.Rent(16);
                    overflow[0] = _node0!;
                    overflow[1] = _node1!;
                    overflow[2] = _node2!;
                    overflow[3] = _node3!;
                    overflow[4] = node;
                    _node0 = null;
                    _node1 = null;
                    _node2 = null;
                    _node3 = null;
                    _overflow = overflow;
                    _count = 5;
                    return;
            }

            _count++;
        }

        public readonly Node[]? ToArray()
        {
            if (_count == 0)
            {
                return null;
            }

            var result = new Node[_count];
            if (_overflow is not null)
            {
                Array.Copy(_overflow, result, _count);
                return result;
            }

            result[0] = _node0!;
            if (_count > 1)
            {
                result[1] = _node1!;
            }

            if (_count > 2)
            {
                result[2] = _node2!;
            }

            if (_count > 3)
            {
                result[3] = _node3!;
            }

            return result;
        }

        public void ReturnBuffer()
        {
            Node[]? overflow = _overflow;
            if (overflow is null)
            {
                return;
            }

            _overflow = null;
            ArrayPool<Node>.Shared.Return(overflow, clearArray: true);
        }

        private void Grow()
        {
            Node[] current = _overflow!;
            Node[] grown = ArrayPool<Node>.Shared.Rent(current.Length * 2);
            Array.Copy(current, grown, _count);
            _overflow = grown;
            ArrayPool<Node>.Shared.Return(current, clearArray: true);
        }
    }

    private interface IParseListElement
    {
        Node Parse(Parser parser, int index);
    }

    private readonly struct IndexedParseListElement : IParseListElement
    {
        private readonly Func<Parser, int, Node> _parseElement;

        public IndexedParseListElement(Func<Parser, int, Node> parseElement)
        {
            _parseElement = parseElement;
        }

        public Node Parse(Parser parser, int index)
        {
            return _parseElement(parser, index);
        }
    }

    private readonly struct UnindexedParseListElement : IParseListElement
    {
        private readonly Func<Parser, Node> _parseElement;

        public UnindexedParseListElement(Func<Parser, Node> parseElement)
        {
            _parseElement = parseElement;
        }

        public Node Parse(Parser parser, int index)
        {
            return _parseElement(parser);
        }
    }

    /// <summary>
    /// Stores nodes discovered while reparsing an element that must be propagated to an outer list.
    /// </summary>
    internal List<Node>? ReparseList;

    /// <summary>
    /// Parses a list and passes each element its current zero-based list index.
    /// </summary>
    internal Node[]? ParseListIndex(ParsingContext kind, Func<Parser, int, Node> parseElement)
    {
        return ParseListIndexCore(kind, new IndexedParseListElement(parseElement));
    }

    private Node[]? ParseListIndexCore<TParseElement>(ParsingContext kind, TParseElement parseElement)
        where TParseElement : struct, IParseListElement
    {
        ParsingContexts saveParsingContexts = ParsingContexts;
        ParsingContexts |= (ParsingContexts)(1 << (int)kind);
        List<Node>? outerReparseList = ReparseList;
        ReparseList = null;
        var list = new NodeListBuilder();
        try
        {
            for (int i = 0; !IsListTerminator(kind); i++)
            {
                if (IsListElement(kind, false /*inErrorRecovery*/))
                {
                    Node elt = parseElement.Parse(this, list.Count);
                    if (ReparseList is { Count: > 0 })
                    {
                        foreach (Node e in ReparseList)
                        {
                            // Propagate @typedef type alias declarations outwards to a context that permits them.
                            if ((AstHelpers.IsJSTypeAliasDeclaration(e) || AstHelpers.IsJSImportDeclaration(e))
                                && kind != ParsingContext.SourceElements
                                && kind != ParsingContext.BlockStatements)
                            {
                                outerReparseList ??= [];
                                outerReparseList.Add(e);
                            }
                            else
                            {
                                list.Add(e);
                            }
                        }

                        ReparseList = null;
                    }

                    list.Add(elt);
                    continue;
                }

                if (AbortParsingListOrMoveToNextToken(kind))
                {
                    break;
                }
            }

            ReparseList = outerReparseList;
            ParsingContexts = saveParsingContexts;
            return list.ToArray();
        }
        finally
        {
            list.ReturnBuffer();
        }
    }

    /// <summary>
    /// Parses a non-delimited node list and captures its UTF-8 byte range.
    /// </summary>
    internal NodeList ParseList(ParsingContext kind, Func<Parser, Node> parseElement)
    {
        int pos = NodePos();
        Node[]? nodes = ParseListIndexCore(kind, new UnindexedParseListElement(parseElement));
        return NewNodeList(new TextRange(pos, NodePos()), nodes);
    }

    /// <summary>
    /// Implements comma-delimited node-list parsing behind the variable parser's delimited-list integration seam.
    /// </summary>
    /// <returns>A non-null list on success, or null when the element callback returns null.</returns>
    internal NodeList? ParseDelimitedListCore(ParsingContext kind, Func<Parser, Node?> parseElement)
    {
        int pos = NodePos();
        ParsingContexts saveParsingContexts = ParsingContexts;
        ParsingContexts |= (ParsingContexts)(1 << (int)kind);
        var list = new NodeListBuilder();
        try
        {
            while (true)
            {
                if (IsListElement(kind, false /*inErrorRecovery*/))
                {
                    int startPos = NodePos();
                    Node? element = parseElement(this);
                    if (element is null)
                    {
                        ParsingContexts = saveParsingContexts;
                        // Return null to indicate parseElement failed.
                        return null;
                    }

                    list.Add(element);
                    if (ParseOptional(Kind.CommaToken))
                    {
                        // No need to check for a zero-length node since a comma was parsed.
                        continue;
                    }

                    if (IsListTerminator(kind))
                    {
                        break;
                    }

                    // No comma was found and the list did not terminate; parse an expected comma for the diagnostic.
                    if (Token != Kind.CommaToken && kind == ParsingContext.EnumMembers)
                    {
                        ParseErrorAtCurrentToken(DiagnosticMessages.AnEnumMemberNameMustBeFollowedByAOr);
                    }
                    else
                    {
                        ParseExpected(Kind.CommaToken);
                    }

                    // A non-line-breaking semicolon is accepted as a recovery delimiter for these two contexts.
                    if ((kind == ParsingContext.ObjectLiteralMembers || kind == ParsingContext.ImportAttributes)
                        && Token == Kind.SemicolonToken
                        && !HasPrecedingLineBreak())
                    {
                        NextToken();
                    }

                    if (startPos == NodePos())
                    {
                        // The element consumed no tokens; consume one to prevent an infinite loop during recovery.
                        NextToken();
                    }

                    continue;
                }

                if (IsListTerminator(kind))
                {
                    break;
                }

                if (AbortParsingListOrMoveToNextToken(kind))
                {
                    break;
                }
            }

            ParsingContexts = saveParsingContexts;
            return NewNodeList(
                new TextRange(pos, NodePos()),
                list.ToArray());
        }
        finally
        {
            list.ReturnBuffer();
        }
    }

    /// <summary>
    /// Parses an opening token, a delimited list, and a closing token.
    /// </summary>
    /// <returns>The parsed list, a missing list when the opening token is absent, or null from the element callback.</returns>
    internal NodeList? ParseBracketedList(
        ParsingContext kind,
        Func<Parser, Node?> parseElement,
        Kind opening,
        Kind closing)
    {
        if (ParseExpected(opening))
        {
            NodeList? result = ParseDelimitedListCore(kind, parseElement);
            ParseExpected(closing);
            return result;
        }

        return CreateMissingList();
    }

    /// <summary>
    /// Creates an empty node list at the current scanner full-start position.
    /// </summary>
    internal NodeList ParseEmptyNodeList()
    {
        return NewNodeList(new TextRange(NodePos(), NodePos()), null);
    }

    /// <summary>
    /// Creates the sentinel list used when an expected opening token was not found.
    /// </summary>
    internal NodeList CreateMissingList()
    {
        NodeList result = ParseEmptyNodeList();
        result.Nodes = MissingListNodes;
        return result;
    }

    /// <summary>
    /// Determines whether a node list is the sentinel returned for a missing opening token.
    /// </summary>
    internal static bool IsMissingNodeList(NodeList? list)
    {
        return list is not null && ReferenceEquals(list.Nodes, MissingListNodes);
    }

    /// <summary>
    /// Reports a list-context error and returns true when an enclosing context can resume; otherwise advances one token.
    /// </summary>
    internal bool AbortParsingListOrMoveToNextToken(ParsingContext kind)
    {
        ParsingContextErrors(kind);
        if (IsInSomeParsingContext())
        {
            return true;
        }

        NextToken();
        return false;
    }

    /// <summary>
    /// Determines whether the current token is positioned at an element or terminator of any active list context.
    /// </summary>
    internal bool IsInSomeParsingContext()
    {
        if (ParsingContexts == ParsingContexts.None)
        {
            throw new InvalidOperationException("False expression: Missing parsing context.");
        }

        for (int kind = 0; kind < (int)ParsingContext.Count; kind++)
        {
            if ((ParsingContexts & (ParsingContexts)(1 << kind)) != 0)
            {
                var context = (ParsingContext)kind;
                if (IsListElement(context, true /*inErrorRecovery*/) || IsListTerminator(context))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Reports the diagnostic associated with the active list context.
    /// </summary>
    internal void ParsingContextErrors(ParsingContext context)
    {
        switch (context)
        {
            case ParsingContext.SourceElements:
                if (Token == Kind.DefaultKeyword)
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, "export");
                }
                else
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.DeclarationOrStatementExpected);
                }

                break;
            case ParsingContext.BlockStatements:
                ParseErrorAtCurrentToken(DiagnosticMessages.DeclarationOrStatementExpected);
                break;
            case ParsingContext.SwitchClauses:
                ParseErrorAtCurrentToken(DiagnosticMessages.XCaseOrDefaultExpected);
                break;
            case ParsingContext.SwitchClauseStatements:
                ParseErrorAtCurrentToken(DiagnosticMessages.StatementExpected);
                break;
            case ParsingContext.RestProperties:
            case ParsingContext.TypeMembers:
                ParseErrorAtCurrentToken(DiagnosticMessages.PropertyOrSignatureExpected);
                break;
            case ParsingContext.ClassMembers:
                ParseErrorAtCurrentToken(DiagnosticMessages.UnexpectedTokenAConstructorMethodAccessorOrPropertyWasExpected);
                break;
            case ParsingContext.EnumMembers:
                ParseErrorAtCurrentToken(DiagnosticMessages.EnumMemberExpected);
                break;
            case ParsingContext.HeritageClauseElement:
                ParseErrorAtCurrentToken(DiagnosticMessages.ExpressionExpected);
                break;
            case ParsingContext.VariableDeclarations:
                if (AstHelpers.IsKeyword(Token))
                {
                    ParseErrorAtCurrentToken(
                        DiagnosticMessages.X0IsNotAllowedAsAVariableDeclarationName,
                        ScannerClass.TokenToString(Token));
                }
                else
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.VariableDeclarationExpected);
                }

                break;
            case ParsingContext.ObjectBindingElements:
                ParseErrorAtCurrentToken(DiagnosticMessages.PropertyDestructuringPatternExpected);
                break;
            case ParsingContext.ArrayBindingElements:
                ParseErrorAtCurrentToken(DiagnosticMessages.ArrayElementDestructuringPatternExpected);
                break;
            case ParsingContext.ArgumentExpressions:
                ParseErrorAtCurrentToken(DiagnosticMessages.ArgumentExpressionExpected);
                break;
            case ParsingContext.ObjectLiteralMembers:
                ParseErrorAtCurrentToken(DiagnosticMessages.PropertyAssignmentExpected);
                break;
            case ParsingContext.ArrayLiteralMembers:
                ParseErrorAtCurrentToken(DiagnosticMessages.ExpressionOrCommaExpected);
                break;
            case ParsingContext.JSDocParameters:
                ParseErrorAtCurrentToken(DiagnosticMessages.ParameterDeclarationExpected);
                break;
            case ParsingContext.Parameters:
                if (AstHelpers.IsKeyword(Token))
                {
                    ParseErrorAtCurrentToken(
                        DiagnosticMessages.X0IsNotAllowedAsAParameterName,
                        ScannerClass.TokenToString(Token));
                }
                else
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.ParameterDeclarationExpected);
                }

                break;
            case ParsingContext.TypeParameters:
                ParseErrorAtCurrentToken(DiagnosticMessages.TypeParameterDeclarationExpected);
                break;
            case ParsingContext.TypeArguments:
                ParseErrorAtCurrentToken(DiagnosticMessages.TypeArgumentExpected);
                break;
            case ParsingContext.TupleElementTypes:
                ParseErrorAtCurrentToken(DiagnosticMessages.TypeExpected);
                break;
            case ParsingContext.HeritageClauses:
                ParseErrorAtCurrentToken(DiagnosticMessages.UnexpectedTokenExpected);
                break;
            case ParsingContext.ImportOrExportSpecifiers:
                if (Token == Kind.FromKeyword)
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, "}");
                }
                else
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
                }

                break;
            case ParsingContext.JsxAttributes:
            case ParsingContext.JsxChildren:
            case ParsingContext.JSDocComment:
                ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
                break;
            case ParsingContext.ImportAttributes:
                ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierOrStringLiteralExpected);
                break;
            default:
                throw new InvalidOperationException("Unhandled case in ParsingContextErrors");
        }
    }

    /// <summary>
    /// Determines whether the current token can start an element of the supplied parsing context.
    /// </summary>
    internal bool IsListElement(ParsingContext parsingContext, bool inErrorRecovery)
    {
        switch (parsingContext)
        {
            case ParsingContext.SourceElements:
            case ParsingContext.BlockStatements:
            case ParsingContext.SwitchClauseStatements:
                // During recovery, a semicolon should not make an outer statement context look like a valid element.
                return !(Token == Kind.SemicolonToken && inErrorRecovery) && IsStartOfStatement();
            case ParsingContext.SwitchClauses:
                return Token == Kind.CaseKeyword || Token == Kind.DefaultKeyword;
            case ParsingContext.TypeMembers:
                return LookAhead(p => p.ScanTypeMemberStart());
            case ParsingContext.ClassMembers:
                // Semicolons are class elements unless recovery is checking for an enclosing list boundary.
                return LookAhead(p => p.ScanClassMemberStart())
                    || Token == Kind.SemicolonToken && !inErrorRecovery;
            case ParsingContext.EnumMembers:
                return Token == Kind.OpenBracketToken || IsLiteralPropertyName();
            case ParsingContext.ObjectLiteralMembers:
                switch (Token)
                {
                    case Kind.OpenBracketToken:
                    case Kind.AsteriskToken:
                    case Kind.DotDotDotToken:
                    case Kind.DotToken:
                        return true;
                    default:
                        return IsLiteralPropertyName();
                }

            case ParsingContext.RestProperties:
                return IsLiteralPropertyName();
            case ParsingContext.ObjectBindingElements:
                return Token == Kind.OpenBracketToken
                    || Token == Kind.DotDotDotToken
                    || IsLiteralPropertyName();
            case ParsingContext.ImportAttributes:
                return IsImportAttributeName();
            case ParsingContext.HeritageClauseElement:
                // An object literal is a heritage expression only when followed by a token that cannot be the body brace.
                if (Token == Kind.OpenBraceToken)
                {
                    return IsValidHeritageClauseObjectLiteral();
                }

                if (!inErrorRecovery)
                {
                    return IsStartOfLeftHandSideExpression() && !IsHeritageClauseExtendsOrImplementsKeyword();
                }

                return IsIdentifier() && !IsHeritageClauseExtendsOrImplementsKeyword();
            case ParsingContext.VariableDeclarations:
                return IsBindingIdentifierOrPrivateIdentifierOrPattern();
            case ParsingContext.ArrayBindingElements:
                return Token == Kind.CommaToken
                    || Token == Kind.DotDotDotToken
                    || IsBindingIdentifierOrPrivateIdentifierOrPattern();
            case ParsingContext.TypeParameters:
                return Token == Kind.InKeyword || Token == Kind.ConstKeyword || IsIdentifier();
            case ParsingContext.ArrayLiteralMembers:
                // Comma and dot are tolerated at the boundary so completion does not close the array immediately.
                if (Token == Kind.CommaToken || Token == Kind.DotToken)
                {
                    return true;
                }

                goto case ParsingContext.ArgumentExpressions;
            case ParsingContext.ArgumentExpressions:
                return Token == Kind.DotDotDotToken || IsStartOfExpression();
            case ParsingContext.Parameters:
                return IsStartOfParameter(false /*isJSDocParameter*/);
            case ParsingContext.JSDocParameters:
                return IsStartOfParameter(true /*isJSDocParameter*/);
            case ParsingContext.TypeArguments:
            case ParsingContext.TupleElementTypes:
                return Token == Kind.CommaToken || IsStartOfType(false /*inStartOfParameter*/);
            case ParsingContext.HeritageClauses:
                return IsHeritageClause();
            case ParsingContext.ImportOrExportSpecifiers:
                if (Token == Kind.FromKeyword && LookAhead(p => p.NextTokenIsTokenStringLiteral()))
                {
                    return false;
                }

                if (Token == Kind.StringLiteral)
                {
                    return true;
                }

                return ParserUtilities.TokenIsIdentifierOrKeyword(Token);
            case ParsingContext.JsxAttributes:
                return ParserUtilities.TokenIsIdentifierOrKeyword(Token) || Token == Kind.OpenBraceToken;
            case ParsingContext.JsxChildren:
                return true;
            case ParsingContext.JSDocComment:
                return true;
            default:
                throw new InvalidOperationException("Unhandled case in IsListElement");
        }
    }

    /// <summary>
    /// Determines whether the current token terminates the supplied parsing context.
    /// </summary>
    internal bool IsListTerminator(ParsingContext kind)
    {
        if (Token == Kind.EndOfFile)
        {
            return true;
        }

        switch (kind)
        {
            case ParsingContext.BlockStatements:
            case ParsingContext.SwitchClauses:
            case ParsingContext.TypeMembers:
            case ParsingContext.ClassMembers:
            case ParsingContext.EnumMembers:
            case ParsingContext.ObjectLiteralMembers:
            case ParsingContext.ObjectBindingElements:
            case ParsingContext.ImportOrExportSpecifiers:
            case ParsingContext.ImportAttributes:
                return Token == Kind.CloseBraceToken;
            case ParsingContext.SwitchClauseStatements:
                return Token == Kind.CloseBraceToken || Token == Kind.CaseKeyword || Token == Kind.DefaultKeyword;
            case ParsingContext.HeritageClauseElement:
                return Token == Kind.OpenBraceToken || Token == Kind.ExtendsKeyword || Token == Kind.ImplementsKeyword;
            case ParsingContext.VariableDeclarations:
                return CanParseSemicolon()
                    || Token == Kind.InKeyword
                    || Token == Kind.OfKeyword
                    || Token == Kind.EqualsGreaterThanToken;
            case ParsingContext.TypeParameters:
                return Token == Kind.GreaterThanToken
                    || Token == Kind.OpenParenToken
                    || Token == Kind.OpenBraceToken
                    || Token == Kind.ExtendsKeyword
                    || Token == Kind.ImplementsKeyword;
            case ParsingContext.ArgumentExpressions:
                return Token == Kind.CloseParenToken || Token == Kind.SemicolonToken;
            case ParsingContext.ArrayLiteralMembers:
            case ParsingContext.TupleElementTypes:
            case ParsingContext.ArrayBindingElements:
                return Token == Kind.CloseBracketToken;
            case ParsingContext.JSDocParameters:
            case ParsingContext.Parameters:
            case ParsingContext.RestProperties:
                return Token == Kind.CloseParenToken || Token == Kind.CloseBracketToken;
            case ParsingContext.TypeArguments:
                return Token != Kind.CommaToken;
            case ParsingContext.HeritageClauses:
                return Token == Kind.OpenBraceToken || Token == Kind.CloseBraceToken;
            case ParsingContext.JsxAttributes:
                return Token == Kind.GreaterThanToken || Token == Kind.SlashToken;
            case ParsingContext.JsxChildren:
                return Token == Kind.LessThanToken && LookAhead(p => p.NextTokenIsSlash());
        }

        return false;
    }

    /// <summary>
    /// Advances one token and returns whether it is a slash token.
    /// </summary>
    internal bool NextTokenIsSlash()
    {
        return NextToken() == Kind.SlashToken;
    }

    /// <summary>
    /// Speculatively determines whether the current token starts a type member.
    /// </summary>
    internal bool ScanTypeMemberStart()
    {
        if (Token == Kind.OpenParenToken
            || Token == Kind.LessThanToken
            || Token == Kind.GetKeyword
            || Token == Kind.SetKeyword)
        {
            return true;
        }

        bool idToken = false;
        while (AstHelpers.IsModifierKind(Token))
        {
            idToken = true;
            NextToken();
        }

        if (Token == Kind.OpenBracketToken)
        {
            return true;
        }

        if (IsLiteralPropertyName())
        {
            idToken = true;
            NextToken();
        }

        if (idToken)
        {
            return Token == Kind.OpenParenToken
                || Token == Kind.LessThanToken
                || Token == Kind.QuestionToken
                || Token == Kind.ColonToken
                || Token == Kind.CommaToken
                || CanParseSemicolon();
        }

        return false;
    }

    /// <summary>
    /// Speculatively determines whether the current token starts a class member.
    /// </summary>
    internal bool ScanClassMemberStart()
    {
        Kind idToken = Kind.Unknown;
        if (Token == Kind.AtToken)
        {
            return true;
        }

        while (AstHelpers.IsModifierKind(Token))
        {
            idToken = Token;
            if (AstHelpers.IsClassMemberModifier(idToken))
            {
                return true;
            }

            NextToken();
        }

        if (Token == Kind.AsteriskToken)
        {
            return true;
        }

        if (IsLiteralPropertyName())
        {
            idToken = Token;
            NextToken();
        }

        if (Token == Kind.OpenBracketToken)
        {
            return true;
        }

        if (idToken != Kind.Unknown)
        {
            if (!AstHelpers.IsKeyword(idToken) || idToken == Kind.SetKeyword || idToken == Kind.GetKeyword)
            {
                return true;
            }

            switch (Token)
            {
                case Kind.OpenParenToken:
                case Kind.LessThanToken:
                case Kind.ExclamationToken:
                case Kind.ColonToken:
                case Kind.EqualsToken:
                case Kind.QuestionToken:
                    return true;
            }

            return CanParseSemicolon();
        }

        return false;
    }

    /// <summary>
    /// Determines whether the current token can start a statement.
    /// </summary>
    internal bool IsStartOfStatement()
    {
        switch (Token)
        {
            case Kind.AtToken:
            case Kind.SemicolonToken:
            case Kind.OpenBraceToken:
            case Kind.VarKeyword:
            case Kind.LetKeyword:
            case Kind.UsingKeyword:
            case Kind.FunctionKeyword:
            case Kind.ClassKeyword:
            case Kind.EnumKeyword:
            case Kind.IfKeyword:
            case Kind.DoKeyword:
            case Kind.WhileKeyword:
            case Kind.ForKeyword:
            case Kind.ContinueKeyword:
            case Kind.BreakKeyword:
            case Kind.ReturnKeyword:
            case Kind.WithKeyword:
            case Kind.SwitchKeyword:
            case Kind.ThrowKeyword:
            case Kind.TryKeyword:
            case Kind.DebuggerKeyword:
            case Kind.CatchKeyword:
            case Kind.FinallyKeyword:
                return true;
            case Kind.ImportKeyword:
                return IsStartOfDeclaration() || IsNextTokenOpenParenOrLessThanOrDot();
            case Kind.ConstKeyword:
            case Kind.ExportKeyword:
                return IsStartOfDeclaration();
            case Kind.AsyncKeyword:
            case Kind.DeclareKeyword:
            case Kind.InterfaceKeyword:
            case Kind.ModuleKeyword:
            case Kind.NamespaceKeyword:
            case Kind.TypeKeyword:
            case Kind.GlobalKeyword:
            case Kind.DeferKeyword:
            case Kind.SourceKeyword:
                return true;
            case Kind.AccessorKeyword:
            case Kind.PublicKeyword:
            case Kind.PrivateKeyword:
            case Kind.ProtectedKeyword:
            case Kind.StaticKeyword:
            case Kind.ReadonlyKeyword:
                return IsStartOfDeclaration() || !LookAhead(p => p.NextTokenIsIdentifierOrKeywordOnSameLine());
            default:
                return IsStartOfExpression();
        }
    }

    /// <summary>
    /// Speculatively determines whether the current token starts a declaration.
    /// </summary>
    internal bool IsStartOfDeclaration()
    {
        return LookAhead(p => p.ScanStartOfDeclaration());
    }

    /// <summary>
    /// Scans modifiers and leading tokens to determine whether the current token starts a declaration.
    /// </summary>
    internal bool ScanStartOfDeclaration()
    {
        while (true)
        {
            switch (Token)
            {
                case Kind.VarKeyword:
                case Kind.LetKeyword:
                case Kind.ConstKeyword:
                case Kind.FunctionKeyword:
                case Kind.ClassKeyword:
                case Kind.EnumKeyword:
                    return true;
                case Kind.UsingKeyword:
                    return IsUsingDeclaration();
                case Kind.AwaitKeyword:
                    return IsAwaitUsingDeclaration();
                case Kind.InterfaceKeyword:
                case Kind.TypeKeyword:
                case Kind.DeferKeyword:
                case Kind.SourceKeyword:
                    return NextTokenIsIdentifierOnSameLine();
                case Kind.ModuleKeyword:
                case Kind.NamespaceKeyword:
                    return NextTokenIsIdentifierOrStringLiteralOnSameLine();
                case Kind.AbstractKeyword:
                case Kind.AccessorKeyword:
                case Kind.AsyncKeyword:
                case Kind.DeclareKeyword:
                case Kind.PrivateKeyword:
                case Kind.ProtectedKeyword:
                case Kind.PublicKeyword:
                case Kind.ReadonlyKeyword:
                    Kind previousToken = Token;
                    NextToken();
                    if (HasPrecedingLineBreak())
                    {
                        return false;
                    }

                    if (previousToken == Kind.DeclareKeyword && Token == Kind.TypeKeyword)
                    {
                        return true;
                    }

                    continue;
                case Kind.GlobalKeyword:
                    NextToken();
                    return Token == Kind.OpenBraceToken
                        || Token == Kind.Identifier
                        || Token == Kind.ExportKeyword;
                case Kind.ImportKeyword:
                    NextToken();
                    return Token == Kind.DeferKeyword
                        || Token == Kind.SourceKeyword
                        || Token == Kind.StringLiteral
                        || Token == Kind.AsteriskToken
                        || Token == Kind.OpenBraceToken
                        || ParserUtilities.TokenIsIdentifierOrKeyword(Token);
                case Kind.ExportKeyword:
                    NextToken();
                    if (Token == Kind.EqualsToken
                        || Token == Kind.AsteriskToken
                        || Token == Kind.OpenBraceToken
                        || Token == Kind.DefaultKeyword
                        || Token == Kind.AsKeyword
                        || Token == Kind.AtToken)
                    {
                        return true;
                    }

                    if (Token == Kind.TypeKeyword)
                    {
                        NextToken();
                        return Token == Kind.AsteriskToken
                            || Token == Kind.OpenBraceToken
                            || IsIdentifier() && !HasPrecedingLineBreak();
                    }

                    continue;
                case Kind.StaticKeyword:
                    NextToken();
                    continue;
            }

            return false;
        }
    }

    /// <summary>
    /// Determines whether the current token can start an expression.
    /// </summary>
    internal bool IsStartOfExpression()
    {
        if (IsStartOfLeftHandSideExpression())
        {
            return true;
        }

        switch (Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
            case Kind.DeleteKeyword:
            case Kind.TypeOfKeyword:
            case Kind.VoidKeyword:
            case Kind.PlusPlusToken:
            case Kind.MinusMinusToken:
            case Kind.LessThanToken:
            case Kind.AwaitKeyword:
            case Kind.YieldKeyword:
            case Kind.PrivateIdentifier:
            case Kind.AtToken:
                return true;
        }

        if (IsBinaryOperator())
        {
            return true;
        }

        return IsIdentifier();
    }

    /// <summary>
    /// Determines whether the current token can start a left-hand-side expression.
    /// </summary>
    internal bool IsStartOfLeftHandSideExpression()
    {
        switch (Token)
        {
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
            case Kind.OpenParenToken:
            case Kind.OpenBracketToken:
            case Kind.OpenBraceToken:
            case Kind.FunctionKeyword:
            case Kind.ClassKeyword:
            case Kind.NewKeyword:
            case Kind.SlashToken:
            case Kind.SlashEqualsToken:
            case Kind.Identifier:
                return true;
            case Kind.ImportKeyword:
                return IsNextTokenOpenParenOrLessThanOrDot();
        }

        return IsIdentifier();
    }

    /// <summary>
    /// Determines whether the current token can start a type.
    /// </summary>
    internal bool IsStartOfType(bool inStartOfParameter)
    {
        switch (Token)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.BooleanKeyword:
            case Kind.ReadonlyKeyword:
            case Kind.SymbolKeyword:
            case Kind.UniqueKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NullKeyword:
            case Kind.ThisKeyword:
            case Kind.TypeOfKeyword:
            case Kind.NeverKeyword:
            case Kind.OpenBraceToken:
            case Kind.OpenBracketToken:
            case Kind.LessThanToken:
            case Kind.BarToken:
            case Kind.AmpersandToken:
            case Kind.NewKeyword:
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.ObjectKeyword:
            case Kind.AsteriskToken:
            case Kind.QuestionToken:
            case Kind.ExclamationToken:
            case Kind.DotDotDotToken:
            case Kind.InferKeyword:
            case Kind.ImportKeyword:
            case Kind.AssertsKeyword:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
                return true;
            case Kind.FunctionKeyword:
                return !inStartOfParameter;
            case Kind.MinusToken:
                return !inStartOfParameter && LookAhead(p => p.NextTokenIsNumericOrBigIntLiteral());
            case Kind.OpenParenToken:
                return !inStartOfParameter && LookAhead(p => p.NextIsParenthesizedOrFunctionType());
        }

        return IsIdentifier();
    }

    /// <summary>
    /// Advances one token and returns whether it is a numeric or bigint literal.
    /// </summary>
    internal bool NextTokenIsNumericOrBigIntLiteral()
    {
        NextToken();
        return Token == Kind.NumericLiteral || Token == Kind.BigIntLiteral;
    }

    /// <summary>
    /// Advances one token and returns whether it starts a parenthesized or function type.
    /// </summary>
    internal bool NextIsParenthesizedOrFunctionType()
    {
        NextToken();
        return Token == Kind.CloseParenToken
            || IsStartOfParameter(false /*isJSDocParameter*/)
            || IsStartOfType(false /*inStartOfParameter*/);
    }

    /// <summary>
    /// Determines whether the current token can start a parameter declaration.
    /// </summary>
    internal bool IsStartOfParameter(bool isJSDocParameter)
    {
        return Token == Kind.DotDotDotToken
            || IsBindingIdentifierOrPrivateIdentifierOrPattern()
            || AstHelpers.IsModifierKind(Token)
            || Token == Kind.AtToken
            || IsStartOfType(!isJSDocParameter /*inStartOfParameter*/);
    }

    /// <summary>
    /// Speculatively determines whether the token after the current one is an opening parenthesis, less-than, or dot.
    /// </summary>
    internal bool IsNextTokenOpenParenOrLessThanOrDot()
    {
        return LookAhead(p => p.NextTokenIsOpenParenOrLessThanOrDot());
    }

    /// <summary>
    /// Advances one token and returns whether it is an opening parenthesis, less-than, or dot.
    /// </summary>
    internal bool NextTokenIsOpenParenOrLessThanOrDot()
    {
        switch (NextToken())
        {
            case Kind.OpenParenToken:
            case Kind.LessThanToken:
            case Kind.DotToken:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Advances one token and returns whether it is an identifier on the same line.
    /// </summary>
    internal bool NextTokenIsIdentifierOnSameLine()
    {
        NextToken();
        return IsIdentifier() && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Advances one token and returns whether it is an identifier or string literal on the same line.
    /// </summary>
    internal bool NextTokenIsIdentifierOrStringLiteralOnSameLine()
    {
        NextToken();
        return (IsIdentifier() || Token == Kind.StringLiteral) && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Advances one token and returns whether it is an identifier or keyword.
    /// </summary>
    internal bool NextTokenIsIdentifierOrKeyword()
    {
        return ParserUtilities.TokenIsIdentifierOrKeyword(NextToken());
    }

    /// <summary>
    /// Advances one token and returns whether it is an identifier or keyword on the same line.
    /// </summary>
    internal bool NextTokenIsIdentifierOrKeywordOnSameLine()
    {
        return NextTokenIsIdentifierOrKeyword() && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Determines whether the current token is a binary operator allowed in the active context.
    /// </summary>
    internal bool IsBinaryOperator()
    {
        if (InDisallowInContext() && Token == Kind.InKeyword)
        {
            return false;
        }

        return AstHelpers.GetBinaryOperatorPrecedence(Token) != OperatorPrecedence.Invalid;
    }

    /// <summary>
    /// Speculatively determines whether an object literal starts a heritage clause expression.
    /// </summary>
    internal bool IsValidHeritageClauseObjectLiteral()
    {
        return LookAhead(p => p.NextIsValidHeritageClauseObjectLiteral());
    }

    /// <summary>
    /// Advances through an empty brace pair and returns whether the following token permits it as a heritage expression.
    /// </summary>
    internal bool NextIsValidHeritageClauseObjectLiteral()
    {
        if (NextToken() == Kind.CloseBraceToken)
        {
            Kind next = NextToken();
            return next == Kind.CommaToken
                || next == Kind.OpenBraceToken
                || next == Kind.ExtendsKeyword
                || next == Kind.ImplementsKeyword;
        }

        return true;
    }

    /// <summary>
    /// Determines whether the current extends or implements token begins an expression rather than a clause keyword.
    /// </summary>
    internal bool IsHeritageClauseExtendsOrImplementsKeyword()
    {
        return IsHeritageClause() && LookAhead(p => p.NextIsStartOfExpression());
    }

    /// <summary>
    /// Advances one token and returns whether it starts an expression.
    /// </summary>
    internal bool NextIsStartOfExpression()
    {
        NextToken();
        return IsStartOfExpression();
    }

    /// <summary>
    /// Speculatively determines whether using starts a lexical declaration.
    /// </summary>
    internal bool IsUsingDeclaration()
    {
        return LookAhead(p => p.NextTokenIsBindingIdentifierOrStartOfDestructuringOnSameLine(false /*disallowOf*/));
    }

    /// <summary>
    /// Advances one token and returns whether it is a string literal.
    /// </summary>
    internal bool NextTokenIsTokenStringLiteral()
    {
        return NextToken() == Kind.StringLiteral;
    }
}
