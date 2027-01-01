// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated modifier parsing and modifier lookahead helpers to C# for TypeScriptCS.

using TypeScriptCS.Ast;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses declaration and member modifiers and decides whether modifier keywords may appear in context.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses modifier keywords without allowing decorators, const-as-modifier, or a class static-block boundary.
    /// </summary>
    internal ModifierList? ParseModifiers()
    {
        return ParseModifiersEx(
            allowDecorators: false,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
    }

    /// <summary>
    /// Parses a maximal contiguous sequence of modifiers within the supplied syntactic constraints.
    /// </summary>
    /// <remarks>
    /// Decorator parsing requires the expression parser, which is supplied by a separate parser slice.
    /// Calling this method with decorators enabled at an <c>@</c> token stops explicitly at that boundary.
    /// </remarks>
    internal ModifierList? ParseModifiersEx(
        bool allowDecorators,
        bool permitConstAsModifier,
        bool stopOnStartOfClassStaticBlock)
    {
        bool hasLeadingModifier = false;
        bool hasTrailingDecorator = false;
        bool hasTrailingModifier = false;
        bool hasStaticModifier = false;

        // Decorators should be contiguous in a list of modifiers but can potentially appear in two places
        // (i.e., [...leadingDecorators, ...leadingModifiers, ...trailingDecorators, ...trailingModifiers]).
        // The leading modifiers should only contain export and default when trailing decorators are present,
        // but any other leading modifiers are reported by the checker. Having both leading and trailing
        // decorators is illegal and is likewise reported as a grammar check in the checker.
        int pos = NodePos();
        var list = new List<Node>(16);
        while (true)
        {
            if (allowDecorators && Token == Kind.AtToken && !hasTrailingModifier)
            {
                if (hasLeadingModifier)
                {
                    hasTrailingDecorator = true;
                }

                throw new NotSupportedException(
                    "Decorator expressions require parser operations outside the modifiers slice.");
            }
            else
            {
                Node? modifier = TryParseModifier(
                    hasStaticModifier,
                    permitConstAsModifier,
                    stopOnStartOfClassStaticBlock);
                if (modifier is null)
                {
                    break;
                }

                if (modifier.Kind == Kind.StaticKeyword)
                {
                    hasStaticModifier = true;
                }

                list.Add(modifier);
                if (hasTrailingDecorator)
                {
                    hasTrailingModifier = true;
                }
                else
                {
                    hasLeadingModifier = true;
                }
            }
        }

        if (list.Count != 0)
        {
            return NewModifierList(
                new TypeScriptCS.Core.TextRange(pos, NodePos()),
                list.ToArray());
        }

        return null;
    }

    /// <summary>
    /// Attempts to consume one modifier, preserving all lookahead state when the token cannot be a modifier.
    /// </summary>
    internal Node? TryParseModifier(
        bool hasSeenStaticModifier,
        bool permitConstAsModifier,
        bool stopOnStartOfClassStaticBlock)
    {
        int pos = NodePos();
        Kind kind = Token;
        if (Token == Kind.ConstKeyword && permitConstAsModifier)
        {
            // Any subsequent modifiers must appear on the same line so that a standalone const
            // declaration does not produce an error.
            if (!LookAhead(current => current.NextTokenIsOnSameLineAndCanFollowModifier()))
            {
                return null;
            }

            NextToken();
        }
        else if (stopOnStartOfClassStaticBlock
            && Token == Kind.StaticKeyword
            && LookAhead(current => current.NextTokenIsOpenBrace()))
        {
            return null;
        }
        else if (hasSeenStaticModifier && Token == Kind.StaticKeyword)
        {
            return null;
        }
        else
        {
            if (!ParseAnyContextualModifier())
            {
                return null;
            }
        }

        // Upstream NodeFactory.NewModifier delegates directly to NewToken.
        return FinishNode(Factory.NewToken(kind), pos);
    }

    /// <summary>
    /// Consumes the requested contextual modifier only when the following token can follow a modifier.
    /// </summary>
    internal bool ParseContextualModifier(Kind kind)
    {
        ParserState state = Mark();
        if (Token == kind && NextTokenCanFollowModifier())
        {
            return true;
        }

        Rewind(state);
        return false;
    }

    /// <summary>
    /// Consumes a modifier keyword only when it is followed by a token that can follow a modifier.
    /// </summary>
    internal bool ParseAnyContextualModifier()
    {
        ParserState state = Mark();
        if (AstHelpers.IsModifierKind(Token) && NextTokenCanFollowModifier())
        {
            return true;
        }

        Rewind(state);
        return false;
    }

    /// <summary>
    /// Advances past the current token and reports whether that token and the new current token form a modifier.
    /// </summary>
    internal bool NextTokenCanFollowModifier()
    {
        switch (Token)
        {
            case Kind.ConstKeyword:
                // const is only a modifier if followed by enum.
                return NextToken() == Kind.EnumKeyword;
            case Kind.ExportKeyword:
                NextToken();
                if (Token == Kind.DefaultKeyword)
                {
                    return LookAhead(current => current.NextTokenCanFollowDefaultKeyword());
                }

                if (Token == Kind.TypeKeyword)
                {
                    return LookAhead(current => current.NextTokenCanFollowExportModifier());
                }

                return CanFollowExportModifier();
            case Kind.DefaultKeyword:
                return NextTokenCanFollowDefaultKeyword();
            case Kind.StaticKeyword:
                NextToken();
                return CanFollowModifier();
            case Kind.GetKeyword:
            case Kind.SetKeyword:
                NextToken();
                return CanFollowGetOrSetKeyword();
            default:
                return NextTokenIsOnSameLineAndCanFollowModifier();
        }
    }

    /// <summary>
    /// Advances past the current token and reports whether the default keyword can precede the new current token.
    /// </summary>
    internal bool NextTokenCanFollowDefaultKeyword()
    {
        switch (NextToken())
        {
            case Kind.ClassKeyword:
            case Kind.FunctionKeyword:
            case Kind.InterfaceKeyword:
            case Kind.AtToken:
                return true;
            case Kind.AbstractKeyword:
                return LookAhead(current => current.NextTokenIsClassKeywordOnSameLine());
            case Kind.AsyncKeyword:
                return LookAhead(current => current.NextTokenIsFunctionKeywordOnSameLine());
            default:
                return false;
        }
    }

    /// <summary>
    /// Advances one token and reports whether it is the class keyword without a preceding line break.
    /// </summary>
    internal bool NextTokenIsClassKeywordOnSameLine()
    {
        return NextToken() == Kind.ClassKeyword && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Advances one token and reports whether it is the function keyword without a preceding line break.
    /// </summary>
    internal bool NextTokenIsFunctionKeywordOnSameLine()
    {
        return NextToken() == Kind.FunctionKeyword && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Advances one token and reports whether an export modifier can precede the new current token.
    /// </summary>
    internal bool NextTokenCanFollowExportModifier()
    {
        NextToken();
        return CanFollowExportModifier();
    }

    /// <summary>
    /// Advances one token and reports whether it is on the same line and can follow a modifier.
    /// </summary>
    internal bool NextTokenIsOnSameLineAndCanFollowModifier()
    {
        NextToken();
        if (HasPrecedingLineBreak())
        {
            return false;
        }

        return CanFollowModifier();
    }

    /// <summary>
    /// Advances one token and reports whether it opens a brace-delimited block.
    /// </summary>
    internal bool NextTokenIsOpenBrace()
    {
        return NextToken() == Kind.OpenBraceToken;
    }

    /// <summary>
    /// Parses an abstract modifier for a constructor type.
    /// </summary>
    internal ModifierList? ParseModifiersForConstructorType()
    {
        if (Token == Kind.AbstractKeyword)
        {
            int pos = NodePos();
            Kind kind = Token;
            Node modifier = Factory.NewToken(kind);
            NextToken();
            FinishNode(modifier, pos);
            return NewModifierList(modifier.Loc, [modifier]);
        }

        return null;
    }

    /// <summary>
    /// Parses an async modifier for an arrow function.
    /// </summary>
    internal ModifierList? ParseModifiersForArrowFunction()
    {
        if (Token == Kind.AsyncKeyword)
        {
            int pos = NodePos();
            NextToken();
            Node modifier = FinishNode(Factory.NewToken(Kind.AsyncKeyword), pos);
            return NewModifierList(modifier.Loc, [modifier]);
        }

        return null;
    }

    /// <summary>
    /// Creates a modifier list and derives its modifier flags from the supplied nodes.
    /// </summary>
    internal ModifierList NewModifierList(TypeScriptCS.Core.TextRange loc, Node[] nodes)
    {
        return new ModifierList
        {
            Loc = loc,
            Nodes = nodes,
            ModifierFlags = AstHelpers.ModifiersToFlags(nodes),
        };
    }
}
