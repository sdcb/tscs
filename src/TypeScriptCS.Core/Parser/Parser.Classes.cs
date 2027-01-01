// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated class declarations and class elements to C# for TypeScriptCS
// while reusing the mainline parser slices, including shared heritage-clause parsing.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses class declarations, class expressions, and class members.
/// </summary>
/// <remarks>
/// Type parameters, parameters, return types, function bodies, expressions, property names,
/// accessors, index signatures, methods, constructors, and shared diagnostics are supplied by
/// their production parser partials. This slice only supplies class-specific grammar and dispatch.
/// </remarks>
internal partial class Parser
{
    /// <summary>
    /// Parses a class declaration whose preceding modifiers have already been consumed.
    /// </summary>
    internal Node ParseClassDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        return ParseClassDeclarationOrExpression(pos, jsdoc, modifiers, Kind.ClassDeclaration);
    }

    /// <summary>
    /// Parses a class expression beginning at the current <c>class</c> token.
    /// </summary>
    internal Node ParseClassExpression()
    {
        return ParseClassDeclarationOrExpression(
            NodePos(),
            GetJSDocScannerInfo(),
            null /*modifiers*/,
            Kind.ClassExpression);
    }

    /// <summary>
    /// Parses the shared body of a class declaration or class expression in upstream source order.
    /// </summary>
    internal Node ParseClassDeclarationOrExpression(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Kind kind)
    {
        NodeFlags saveContextFlags = ContextFlags;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        ParseExpected(Kind.ClassKeyword);
        // We don't parse the name here in await context, instead we will report a grammar error in the checker.
        Node? name = ParseNameOfClassDeclarationOrExpression();
        NodeList? typeParameters = ParseTypeParameters();
        if (modifiers?.Nodes is not null
            && (ParsingContexts & ParsingContexts.SourceElements) != 0
            && (ParsingContexts & (ParsingContexts.BlockStatements | ParsingContexts.SwitchClauseStatements)) == 0
            && modifiers.Nodes.Any(IsExportModifier))
        {
            SetContextFlags(NodeFlags.AwaitContext, true /*value*/);
        }

        NodeList? heritageClauses = ParseHeritageClauses(false /*isInterface*/);
        NodeList members;
        if (ParseExpected(Kind.OpenBraceToken))
        {
            // ClassTail[Yield,Await] : (Modified) See 14.5
            //      ClassHeritage[?Yield,?Await]opt { ClassBody[?Yield,?Await]opt }
            members = ParseList(ParsingContext.ClassMembers, static parser => parser.ParseClassElement());
            ParseExpected(Kind.CloseBraceToken);
        }
        else
        {
            members = CreateMissingList();
        }

        ContextFlags = saveContextFlags;
        if (modifiers?.Nodes is not null
            && (AstHelpers.ModifiersToFlags(modifiers.Nodes) & ModifierFlags.Ambient) != 0)
        {
            StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        }

        Node result = kind == Kind.ClassDeclaration
            ? Factory.NewClassDeclaration(modifiers, name, typeParameters, heritageClauses, members)
            : Factory.NewClassExpression(modifiers, name, typeParameters, heritageClauses, members);
        FinishNode(result, pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckTypeJSSyntaxForTypes(result);
        if ((result.Flags & NodeFlags.JavaScriptFile) != 0 && heritageClauses?.Nodes is not null)
        {
            foreach (Node clauseNode in heritageClauses.Nodes)
            {
                var clause = (HeritageClause)clauseNode;
                if (clause.Token == Kind.ExtendsKeyword && clause.Types?.Nodes is not null)
                {
                    foreach (Node expr in clause.Types.Nodes)
                    {
                        _ = CheckTypeJSSyntaxForTypes(expr);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Parses the optional name of a class declaration or expression, preserving <c>implements</c>
    /// as a heritage keyword when followed by an identifier or keyword.
    /// </summary>
    internal Node? ParseNameOfClassDeclarationOrExpression()
    {
        // implements is a future reserved word so
        // 'class implements' might mean either
        // - class expression with omitted name, 'implements' starts heritage clause
        // - class with name 'implements'
        // 'isImplementsClause' helps to disambiguate between these two cases
        if (IsBindingIdentifier() && !IsImplementsClause())
        {
            bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
            Node id = CreateIdentifier(IsBindingIdentifier());
            StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
            return id;
        }

        return null;
    }

    /// <summary>
    /// Determines whether the current <c>implements</c> token begins a heritage clause.
    /// </summary>
    internal bool IsImplementsClause()
    {
        return Token == Kind.ImplementsKeyword && LookAhead(static parser => parser.NextTokenIsIdentifierOrKeyword());
    }

    /// <summary>
    /// Determines whether a modifier node is the export keyword.
    /// </summary>
    private static bool IsExportModifier(Node modifier)
    {
        return modifier.Kind == Kind.ExportKeyword;
    }

    /// <summary>
    /// Determines whether a modifier node is the declare keyword.
    /// </summary>
    private static bool IsDeclareModifier(Node modifier)
    {
        return modifier.Kind == Kind.DeclareKeyword;
    }

    /// <summary>
    /// Parses one class element, including semicolons, modifiers, static blocks, accessors,
    /// constructors, index signatures, properties, and methods.
    /// </summary>
    internal Node ParseClassElement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        if (Token == Kind.SemicolonToken)
        {
            NextToken();
            Node emptyElement = FinishNode(Factory.NewSemicolonClassElement(), pos);
            _ = WithJSDoc(emptyElement, jsdoc);
            return emptyElement;
        }

        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: true,
            stopOnStartOfClassStaticBlock: true);
        if (Token == Kind.StaticKeyword && LookAhead(static parser => parser.NextTokenIsOpenBrace()))
        {
            return ParseClassStaticBlockDeclaration(pos, jsdoc, modifiers);
        }

        if (ParseContextualModifier(Kind.GetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.GetAccessor, ParseFlags.None);
        }

        if (ParseContextualModifier(Kind.SetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.SetAccessor, ParseFlags.None);
        }

        if (Token == Kind.ConstructorKeyword || Token == Kind.StringLiteral)
        {
            Node? constructorDeclaration = TryParseConstructorDeclaration(pos, jsdoc, modifiers);
            if (constructorDeclaration is not null)
            {
                return constructorDeclaration;
            }
        }

        if (IsIndexSignature())
        {
            return CheckTypeJSSyntaxForTypes(ParseIndexSignatureDeclaration(pos, jsdoc, modifiers));
        }

        // It is very important that we check this *after* checking indexers because
        // the [ token can start an index signature or a computed property name
        if (ParserUtilities.TokenIsIdentifierOrKeyword(Token)
            || Token == Kind.StringLiteral
            || Token == Kind.NumericLiteral
            || Token == Kind.BigIntLiteral
            || Token == Kind.AsteriskToken
            || Token == Kind.OpenBracketToken)
        {
            bool isAmbient = modifiers?.Nodes is not null && modifiers.Nodes.Any(IsDeclareModifier);
            if (isAmbient)
            {
                foreach (Node modifier in modifiers!.Nodes!)
                {
                    modifier.Flags |= NodeFlags.Ambient;
                }

                NodeFlags saveContextFlags = ContextFlags;
                SetContextFlags(NodeFlags.Ambient, true);
                Node result = ParsePropertyOrMethodDeclaration(pos, jsdoc, modifiers);
                ContextFlags = saveContextFlags;
                return result;
            }

            return ParsePropertyOrMethodDeclaration(pos, jsdoc, modifiers);
        }

        if (modifiers is not null)
        {
            // treat this as a property declaration with a missing name.
            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.DeclarationExpected);
            Node name = CreateMissingIdentifier();
            return ParsePropertyDeclaration(pos, jsdoc, modifiers, name, null /*questionToken*/);
        }

        // 'isClassMemberStart' should have hinted not to attempt parsing.
        throw new InvalidOperationException("Should not have attempted to parse class member declaration.");
    }

    /// <summary>
    /// Parses a <c>static { ... }</c> class initialization block.
    /// </summary>
    internal Node ParseClassStaticBlockDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        ParseExpectedToken(Kind.StaticKeyword);
        Node body = ParseClassStaticBlockBody();
        Node result = FinishNode(Factory.NewClassStaticBlockDeclaration(modifiers, body), pos);
        _ = WithJSDoc(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a static-block body with await enabled and yield disabled.
    /// </summary>
    internal Node ParseClassStaticBlockBody()
    {
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.YieldContext, false);
        SetContextFlags(NodeFlags.AwaitContext, true);
        Node body = ParseBlock(false /*ignoreMissingOpenBrace*/, null /*diagnosticMessage*/);
        ContextFlags = saveContextFlags;
        return body;
    }

    /// <summary>
    /// Parses a property or method declaration after its leading modifiers have been consumed.
    /// </summary>
    internal Node ParsePropertyOrMethodDeclaration(int pos, JSDocScannerInfo jsdoc, ModifierList? modifiers)
    {
        Node? asteriskToken = ParseOptionalToken(Kind.AsteriskToken);
        Node name = ParsePropertyName();
        // Note: this is not legal as per the grammar.  But we allow it in the parser and
        // report an error in the grammar checker.
        Node? questionToken = ParseOptionalToken(Kind.QuestionToken);
        if (asteriskToken is not null || Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
        {
            return ParseMethodDeclaration(
                pos,
                jsdoc,
                modifiers,
                asteriskToken,
                name,
                questionToken,
                DiagnosticMessages.XOrExpected);
        }

        return ParsePropertyDeclaration(pos, jsdoc, modifiers, name, questionToken);
    }

    /// <summary>
    /// Parses a property declaration, including its postfix token, type annotation, initializer,
    /// semicolon/ASI handling, and post-finish checks.
    /// </summary>
    internal Node ParsePropertyDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Node name,
        Node? questionToken)
    {
        Node? postfixToken = questionToken;
        if (postfixToken is null && !HasPrecedingLineBreak())
        {
            postfixToken = ParseOptionalToken(Kind.ExclamationToken);
        }

        Node? typeNode = ParseTypeAnnotation();
        Node? initializer = DoInContext(
            NodeFlags.YieldContext | NodeFlags.AwaitContext | NodeFlags.DisallowInContext,
            false,
            static parser => parser.ParseInitializer());
        ParseSemicolonAfterPropertyName(name, typeNode, initializer);
        Node result = FinishNode(
            Factory.NewPropertyDeclaration(modifiers, name, postfixToken, typeNode, initializer),
            pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckTypeJSSyntaxForTypes(result);
        return result;
    }

    /// <summary>
    /// Reports or consumes the terminator following a property declaration in upstream order.
    /// </summary>
    internal void ParseSemicolonAfterPropertyName(Node name, Node? typeNode, Node? initializer)
    {
        if (Token == Kind.AtToken && !HasPrecedingLineBreak())
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.DecoratorsMustPrecedeTheNameAndAllKeywordsOfPropertyDeclarations);
            return;
        }

        if (Token == Kind.OpenParenToken)
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.CannotStartAFunctionCallInATypeAnnotation);
            NextToken();
            return;
        }

        if (typeNode is not null && !CanParseSemicolon())
        {
            if (initializer is not null)
            {
                ParseErrorAtCurrentToken(
                    DiagnosticMessages.X0Expected,
                    ScannerClass.TokenToString(Kind.SemicolonToken));
            }
            else
            {
                ParseErrorAtCurrentToken(DiagnosticMessages.ExpectedForPropertyInitializer);
            }

            return;
        }

        if (TryParseSemicolon())
        {
            return;
        }

        if (initializer is not null)
        {
            ParseErrorAtCurrentToken(
                DiagnosticMessages.X0Expected,
                ScannerClass.TokenToString(Kind.SemicolonToken));
            return;
        }

        ParseErrorForMissingSemicolonAfter(name);
    }

}
