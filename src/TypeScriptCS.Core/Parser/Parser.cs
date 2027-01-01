// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using CoreLanguageVariant = TypeScriptCS.Core.LanguageVariant;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerStateAlias = TypeScriptCS.Scanner.ScannerState;

namespace TypeScriptCS.Parser;

/// <summary>
/// Implements parser state and token decisions that depend only on Kind and core enums and flags.
/// Scanner, node, diagnostic, and precedence-dependent parser operations are added by separate partial slices.
/// </summary>
internal partial class Parser
{
    internal ScannerClass Scanner = ScannerClass.NewScanner();
    internal NodeFactory Factory = new();
    internal string SourceText = string.Empty;
    internal CoreScriptKind ScriptKind;
    internal CoreLanguageVariant LanguageVariant;
    internal Kind Token;
    internal NodeFlags SourceFlags;
    internal NodeFlags ContextFlags;
    internal ParsingContexts ParsingContexts = TypeScriptCS.Parser.ParsingContexts.None;
    internal bool StatementHasAwaitIdentifier;
    internal bool HasDeprecatedTag;
    internal bool HasParseError;
    internal int IdentifierCount;
    internal Node? CurrentParent;
    internal Node? CommonJSModuleIndicator;
    internal bool JSDocHasCommonJSConstruct;

    /// <summary>
    /// Resets the scanner and initializes parser state for the supplied source text.
    /// Source-file parse options are added when the real SourceFile contract is integrated.
    /// </summary>
    internal void InitializeState(string sourceText, CoreScriptKind scriptKind)
    {
        if (scriptKind == CoreScriptKind.Unknown)
        {
            throw new InvalidOperationException("ScriptKind must be specified when parsing source text.");
        }

        Scanner.Reset();
        SourceText = sourceText;
        ScriptKind = scriptKind;
        LanguageVariant = ParserUtilities.GetLanguageVariant(ScriptKind);
        ContextFlags = ScriptKind switch
        {
            CoreScriptKind.JS or CoreScriptKind.JSX => NodeFlags.JavaScriptFile,
            CoreScriptKind.JSON => NodeFlags.JavaScriptFile | NodeFlags.JsonFile,
            _ => NodeFlags.None,
        };
        Scanner.SetText(SourceText);
        Scanner.SetOnError(ScanError);
        Scanner.SetLanguageVariant(LanguageVariant);
    }

    /// <summary>
    /// Reports a scanner diagnostic through the parser error path.
    /// </summary>
    internal void ScanError(Message message, int start, int length, params object?[]? args)
    {
        ParseErrorAtRange(new TypeScriptCS.Core.TextRange(start, start + length), message, args);
    }

    /// <summary>
    /// Reports a parser diagnostic at a UTF-8 byte range.
    /// </summary>
    internal void ParseErrorAt(int pos, int end, Message message, params object?[]? args)
    {
        ParseErrorAtRange(new TypeScriptCS.Core.TextRange(pos, end), message, args);
    }

    /// <summary>
    /// Reports a parser diagnostic at the current scanner token range.
    /// </summary>
    internal void ParseErrorAtCurrentToken(Message message, params object?[]? args)
    {
        ParseErrorAtRange(Scanner.TokenRange(), message, args);
    }

    /// <summary>
    /// Fails explicitly until AST diagnostic storage is integrated.
    /// Error-free parsing never enters this path.
    /// </summary>
    internal void ParseErrorAtRange(TypeScriptCS.Core.TextRange loc, Message message, params object?[]? args)
    {
        object?[] formatArgs = args ?? [];
        string text = formatArgs.Length == 0 ? message.Text : message.Format(formatArgs);
        throw new NotSupportedException(
            $"Parser diagnostics are not integrated yet (TS{message.Code} at UTF-8 bytes {loc.Pos}..{loc.End}): {text}");
    }

    /// <summary>
    /// Captures a snapshot of the current parser and scanner state.
    /// </summary>
    internal ParserState Mark()
    {
        return new ParserState
        {
            ScannerState = Scanner.Mark(),
            ContextFlags = ContextFlags,
            StatementHasAwaitIdentifier = StatementHasAwaitIdentifier,
            HasParseError = HasParseError,
            CommonJSModuleIndicator = CommonJSModuleIndicator,
            JSDocHasCommonJSConstruct = JSDocHasCommonJSConstruct,
        };
    }

    /// <summary>
    /// Restores parser and scanner state saved by Mark.
    /// </summary>
    internal void Rewind(ParserState state)
    {
        Scanner.Rewind(state.ScannerState);
        Token = Scanner.Token();
        ContextFlags = state.ContextFlags;
        StatementHasAwaitIdentifier = state.StatementHasAwaitIdentifier;
        HasParseError = state.HasParseError;
        CommonJSModuleIndicator = state.CommonJSModuleIndicator;
        JSDocHasCommonJSConstruct = state.JSDocHasCommonJSConstruct;
    }

    /// <summary>
    /// Runs a speculative parser callback and restores the saved state afterward.
    /// </summary>
    internal bool LookAhead(Func<Parser, bool> callback)
    {
        ParserState state = Mark();
        bool result = callback(this);
        Rewind(state);
        return result;
    }

    /// <summary>
    /// Advances to the next scanner token, rejecting escaped keyword tokens.
    /// </summary>
    internal Kind NextToken()
    {
        if (Ast.Ast.IsKeyword(Token) && (Scanner.HasUnicodeEscape() || Scanner.HasExtendedUnicodeEscape()))
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.KeywordsCannotContainEscapeCharacters);
        }

        Token = Scanner.Scan();
        return Token;
    }

    /// <summary>
    /// Advances to the next scanner token without validating escaped keywords.
    /// </summary>
    internal Kind NextTokenWithoutCheck()
    {
        Token = Scanner.Scan();
        return Token;
    }

    /// <summary>
    /// Advances using the JSDoc scanner token mode.
    /// </summary>
    internal Kind NextTokenJSDoc()
    {
        Token = Scanner.ScanJSDocToken();
        return Token;
    }

    /// <summary>
    /// Advances within a JSDoc comment using the comment-text token mode.
    /// </summary>
    internal Kind NextJSDocCommentTextToken(bool inBackticks)
    {
        Token = Scanner.ScanJSDocCommentTextToken(inBackticks);
        return Token;
    }

    /// <summary>
    /// Returns the UTF-8 byte position where the current token and leading trivia begin.
    /// </summary>
    internal int NodePos()
    {
        return Scanner.TokenFullStart();
    }

    /// <summary>
    /// Returns whether a line break precedes the current token.
    /// </summary>
    internal bool HasPrecedingLineBreak()
    {
        return Scanner.HasPrecedingLineBreak();
    }

    /// <summary>
    /// Returns JSDoc trivia information recorded by the scanner for the current token.
    /// </summary>
    internal JSDocScannerInfo GetJSDocScannerInfo()
    {
        if (!Scanner.HasPrecedingJSDocComment())
        {
            return JSDocScannerInfo.None;
        }

        JSDocScannerInfo info = JSDocScannerInfo.HasJSDoc;
        if (Scanner.HasPrecedingJSDocWithDeprecatedTag())
        {
            info |= JSDocScannerInfo.HasDeprecated;
        }

        if (Scanner.HasPrecedingJSDocWithSeeOrLink())
        {
            info |= JSDocScannerInfo.HasSeeOrLink;
        }

        return info;
    }

    /// <summary>
    /// Consumes the current token if it matches the requested kind.
    /// </summary>
    internal bool ParseOptional(Kind token)
    {
        if (Token == token)
        {
            NextToken();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Consumes an expected token and advances the scanner.
    /// </summary>
    internal bool ParseExpected(Kind kind)
    {
        return ParseExpectedWithDiagnostic(kind, null, shouldAdvance: true);
    }

    /// <summary>
    /// Checks for an expected token without advancing the scanner.
    /// </summary>
    internal bool ParseExpectedWithoutAdvancing(Kind kind)
    {
        return ParseExpectedWithDiagnostic(kind, null, shouldAdvance: false);
    }

    /// <summary>
    /// Checks for an expected token and optionally advances, reporting a specific or generic diagnostic on mismatch.
    /// </summary>
    internal bool ParseExpectedWithDiagnostic(Kind kind, Message? message, bool shouldAdvance)
    {
        if (Token == kind)
        {
            if (shouldAdvance)
            {
                NextToken();
            }

            return true;
        }

        if (message is not null)
        {
            ParseErrorAtCurrentToken(message);
        }
        else
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
        }

        return false;
    }

    /// <summary>
    /// Consumes the current token and returns its parsed token node.
    /// </summary>
    internal Node ParseTokenNode()
    {
        int pos = NodePos();
        Kind kind = Token;
        NextToken();
        return FinishNode(Factory.NewToken(kind), pos);
    }

    /// <summary>
    /// Parses an optional token node.
    /// </summary>
    internal Node? ParseOptionalToken(Kind kind)
    {
        if (Token == kind)
        {
            return ParseTokenNode();
        }

        return null;
    }

    /// <summary>
    /// Parses an expected token node and fails explicitly on a missing token.
    /// </summary>
    internal Node ParseExpectedToken(Kind kind)
    {
        Node? token = ParseOptionalToken(kind);
        if (token is null)
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
            token = FinishNode(Factory.NewToken(kind), NodePos());
        }

        return token;
    }

    /// <summary>
    /// Determines whether the parser is processing a JavaScript file.
    /// </summary>
    internal bool IsJavaScript()
    {
        return ScriptKind == CoreScriptKind.JS || ScriptKind == CoreScriptKind.JSX;
    }

    /// <summary>
    /// Determines whether a heritage clause uses type-only parsing.
    /// </summary>
    internal static bool IsTypeHeritageClause(bool isInterface, Kind token)
    {
        return isInterface && token == Kind.ExtendsKeyword
            || !isInterface && token == Kind.ImplementsKeyword;
    }

    /// <summary>
    /// Determines whether the token after import necessarily produces an import declaration.
    /// </summary>
    internal bool TokenAfterImportDefinitelyProducesImportDeclaration()
    {
        return Token == Kind.AsteriskToken || Token == Kind.OpenBraceToken;
    }

    /// <summary>
    /// Determines whether the token after an imported identifier permits an import-equals declaration.
    /// </summary>
    internal bool TokenAfterImportedIdentifierAllowsImportEqualsDeclaration()
    {
        switch (Token)
        {
            case Kind.CommaToken:
            case Kind.FromKeyword:
                return false;
            default:
                return true;
        }
    }

    /// <summary>
    /// Determines whether the current token can be parsed as a module export name.
    /// </summary>
    internal bool CanParseModuleExportName()
    {
        return (short)Token >= (short)Kind.Identifier || Token == Kind.StringLiteral;
    }

    /// <summary>
    /// Determines whether the token is a contextual type prefix keyword.
    /// </summary>
    internal static bool IsContextualTypePrefixKeyword(Kind token)
    {
        switch (token)
        {
            case Kind.KeyOfKeyword:
            case Kind.UniqueKeyword:
            case Kind.ReadonlyKeyword:
            case Kind.InferKeyword:
                return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether the current token can start a parameter name.
    /// </summary>
    /// <remarks>
    /// Be permissive about await and yield by calling IsBindingIdentifier instead of IsIdentifier;
    /// disallowing them during a speculative parse leads to many more follow-on errors than allowing
    /// the function to parse and later complaining about the keyword use.
    /// </remarks>
    internal bool IsParameterNameStart()
    {
        return IsBindingIdentifier() || Token == Kind.OpenBracketToken || Token == Kind.OpenBraceToken;
    }

    /// <summary>
    /// Determines whether the current token can follow an export modifier.
    /// </summary>
    internal bool CanFollowExportModifier()
    {
        return Token == Kind.AtToken
            || Token != Kind.AsteriskToken
                && Token != Kind.AsKeyword
                && Token != Kind.OpenBraceToken
                && CanFollowModifier();
    }

    /// <summary>
    /// Determines whether the current token can follow a modifier.
    /// </summary>
    internal bool CanFollowModifier()
    {
        return Token == Kind.OpenBracketToken
            || Token == Kind.OpenBraceToken
            || Token == Kind.AsteriskToken
            || Token == Kind.DotDotDotToken
            || IsLiteralPropertyName();
    }

    /// <summary>
    /// Determines whether the current token can follow a get or set keyword.
    /// </summary>
    internal bool CanFollowGetOrSetKeyword()
    {
        return Token == Kind.OpenBracketToken || IsLiteralPropertyName();
    }

    /// <summary>
    /// Determines whether the current token starts an update expression context.
    /// </summary>
    internal bool IsUpdateExpression()
    {
        switch (Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
            case Kind.DeleteKeyword:
            case Kind.TypeOfKeyword:
            case Kind.VoidKeyword:
            case Kind.AwaitKeyword:
                return false;
            case Kind.LessThanToken:
                return LanguageVariant == CoreLanguageVariant.JSX;
        }

        return true;
    }

    /// <summary>
    /// Determines whether the current token starts a tagged template.
    /// </summary>
    internal bool IsTemplateStartOfTaggedTemplate()
    {
        return Token == Kind.NoSubstitutionTemplateLiteral || Token == Kind.TemplateHead;
    }

    /// <summary>
    /// Determines whether the current token can be a literal property name.
    /// </summary>
    internal bool IsLiteralPropertyName()
    {
        return (short)Token >= (short)Kind.Identifier
            || Token == Kind.StringLiteral
            || Token == Kind.NumericLiteral
            || Token == Kind.BigIntLiteral;
    }

    /// <summary>
    /// Determines whether the current token can bind an identifier or start a binding pattern.
    /// </summary>
    internal bool IsBindingIdentifierOrPrivateIdentifierOrPattern()
    {
        return Token == Kind.OpenBraceToken
            || Token == Kind.OpenBracketToken
            || Token == Kind.PrivateIdentifier
            || IsBindingIdentifier();
    }

    /// <summary>
    /// Determines whether the current token can be used as an identifier in this parsing context.
    /// </summary>
    internal bool IsIdentifier()
    {
        // Ignore strict mode flag because we will report an error in the type checker instead.
        if (Token == Kind.Identifier)
        {
            return true;
        }

        // If we have a 'yield' keyword and are in a yield context, then 'yield' is not an identifier.
        // If we have an 'await' keyword and are in an await context, then 'await' is not an identifier.
        if (Token == Kind.YieldKeyword && InYieldContext() || Token == Kind.AwaitKeyword && InAwaitContext())
        {
            return false;
        }

        return (short)Token > (short)Kind.LastReservedWord;
    }

    /// <summary>
    /// Determines whether the current token can bind an identifier.
    /// </summary>
    internal bool IsBindingIdentifier()
    {
        // `let await` and `let yield` in [Yield] or [Await] are allowed here and disallowed in the binder.
        return Token == Kind.Identifier || (short)Token > (short)Kind.LastReservedWord;
    }

    /// <summary>
    /// Determines whether the current token can be an import attribute name.
    /// </summary>
    internal bool IsImportAttributeName()
    {
        return (short)Token >= (short)Kind.Identifier || Token == Kind.StringLiteral;
    }

    /// <summary>
    /// Determines whether the current token starts a heritage clause.
    /// </summary>
    internal bool IsHeritageClause()
    {
        return Token == Kind.ExtendsKeyword || Token == Kind.ImplementsKeyword;
    }

    /// <summary>
    /// Updates an individual parser context flag.
    /// </summary>
    internal void SetContextFlags(NodeFlags flags, bool value)
    {
        if (value)
        {
            ContextFlags |= flags;
        }
        else
        {
            ContextFlags &= ~flags;
        }
    }

    /// <summary>
    /// Executes a parser operation with a context flag temporarily set or cleared.
    /// </summary>
    internal T DoInContext<T>(NodeFlags flags, bool value, Func<Parser, T> callback)
    {
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(flags, value);
        T result = callback(this);
        ContextFlags = saveContextFlags;
        return result;
    }

    /// <summary>
    /// Determines whether the yield parsing context is active.
    /// </summary>
    internal bool InYieldContext()
    {
        return (ContextFlags & NodeFlags.YieldContext) != NodeFlags.None;
    }

    /// <summary>
    /// Determines whether the disallow-in parsing context is active.
    /// </summary>
    internal bool InDisallowInContext()
    {
        return (ContextFlags & NodeFlags.DisallowInContext) != NodeFlags.None;
    }

    /// <summary>
    /// Determines whether the disallow-conditional-types parsing context is active.
    /// </summary>
    internal bool InDisallowConditionalTypesContext()
    {
        return (ContextFlags & NodeFlags.DisallowConditionalTypesContext) != NodeFlags.None;
    }

    /// <summary>
    /// Determines whether the decorator parsing context is active.
    /// </summary>
    internal bool InDecoratorContext()
    {
        return (ContextFlags & NodeFlags.DecoratorContext) != NodeFlags.None;
    }

    /// <summary>
    /// Determines whether the await parsing context is active.
    /// </summary>
    internal bool InAwaitContext()
    {
        return (ContextFlags & NodeFlags.AwaitContext) != NodeFlags.None;
    }

    /// <summary>
    /// Determines whether a token is a reserved word.
    /// </summary>
    internal static bool IsReservedWord(Kind token)
    {
        return (short)Kind.FirstReservedWord <= (short)token
            && (short)token <= (short)Kind.LastReservedWord;
    }

    /// <summary>
    /// Creates a node list with the supplied UTF-8 byte range.
    /// </summary>
    internal NodeList NewNodeList(TypeScriptCS.Core.TextRange loc, Node[]? nodes)
    {
        NodeList list = Factory.NewNodeList(nodes);
        list.Loc = loc;
        return list;
    }

    /// <summary>
    /// Completes a node at the current scanner full-start position.
    /// </summary>
    internal Node FinishNode(Node node, int pos)
    {
        return FinishNodeWithEnd(node, pos, NodePos());
    }

    /// <summary>
    /// Completes a node with explicit UTF-8 start and end offsets and applies parser flags and child parents.
    /// </summary>
    internal Node FinishNodeWithEnd(Node node, int pos, int end)
    {
        node.Loc = new TypeScriptCS.Core.TextRange(pos, end);
        node.Flags |= ContextFlags;
        if (HasParseError)
        {
            node.Flags |= NodeFlags.ThisNodeHasError;
            HasParseError = false;
        }

        OverrideParentInImmediateChildren(node);
        return node;
    }

    /// <summary>
    /// Assigns the node as parent of each immediate child visited by its generated traversal.
    /// </summary>
    internal void OverrideParentInImmediateChildren(Node node)
    {
        CurrentParent = node;
        node.ForEachChild(SetParentFromContext);
        CurrentParent = null;
    }

    /// <summary>
    /// Visitor callback used while finishing a node to assign its identity as the current child parent.
    /// </summary>
    internal bool SetParentFromContext(Node node)
    {
        node.Parent = CurrentParent;
        return false;
    }
}
