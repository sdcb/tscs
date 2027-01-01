// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/utilities.go and internal/ast/modifierflags.go.
// Apache-2.0 modifications: translated modifier token mappings and predicates from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Ast;

internal static partial class Ast
{
    /// <summary>Maps a modifier token kind to its corresponding <see cref="ModifierFlags"/> value.</summary>
    /// <returns>The mapped flag, or <see cref="ModifierFlags.None"/> when the token is not a mapped modifier.</returns>
    internal static ModifierFlags ModifierToFlag(Kind token)
    {
        switch (token)
        {
            case Kind.StaticKeyword:
                return ModifierFlags.Static;
            case Kind.PublicKeyword:
                return ModifierFlags.Public;
            case Kind.ProtectedKeyword:
                return ModifierFlags.Protected;
            case Kind.PrivateKeyword:
                return ModifierFlags.Private;
            case Kind.AbstractKeyword:
                return ModifierFlags.Abstract;
            case Kind.AccessorKeyword:
                return ModifierFlags.Accessor;
            case Kind.ExportKeyword:
                return ModifierFlags.Export;
            case Kind.DeclareKeyword:
                return ModifierFlags.Ambient;
            case Kind.ConstKeyword:
                return ModifierFlags.Const;
            case Kind.DefaultKeyword:
                return ModifierFlags.Default;
            case Kind.AsyncKeyword:
                return ModifierFlags.Async;
            case Kind.ReadonlyKeyword:
                return ModifierFlags.Readonly;
            case Kind.OverrideKeyword:
                return ModifierFlags.Override;
            case Kind.InKeyword:
                return ModifierFlags.In;
            case Kind.OutKeyword:
                return ModifierFlags.Out;
            case Kind.Decorator:
                return ModifierFlags.Decorator;
            default:
                return ModifierFlags.None;
        }
    }

    /// <summary>Combines the modifier flags represented by a sequence of modifier nodes.</summary>
    /// <param name="modifiers">The modifier nodes in source order, or <see langword="null"/> for a nil Go slice.</param>
    internal static ModifierFlags ModifiersToFlags(Node[]? modifiers)
    {
        ModifierFlags flags = ModifierFlags.None;
        if (modifiers is not null)
        {
            foreach (Node modifier in modifiers)
            {
                flags |= ModifierToFlag(modifier.Kind);
            }
        }

        return flags;
    }

    /// <summary>Creates modifier nodes for the supported bits in a modifier flags value.</summary>
    /// <param name="flags">The modifier flags to convert.</param>
    /// <param name="createModifier">The callback that creates one modifier node for a kind.</param>
    /// <returns>The created modifiers in Go emit order, or <see langword="null"/> when no modifier bit matches.</returns>
    internal static Node[]? CreateModifiersFromModifierFlags(ModifierFlags flags, Func<Kind, Node> createModifier)
    {
        var result = new List<Node>();
        if ((flags & ModifierFlags.Export) != 0)
        {
            result.Add(createModifier(Kind.ExportKeyword));
        }
        if ((flags & ModifierFlags.Ambient) != 0)
        {
            result.Add(createModifier(Kind.DeclareKeyword));
        }
        if ((flags & ModifierFlags.Default) != 0)
        {
            result.Add(createModifier(Kind.DefaultKeyword));
        }
        if ((flags & ModifierFlags.Const) != 0)
        {
            result.Add(createModifier(Kind.ConstKeyword));
        }
        if ((flags & ModifierFlags.Public) != 0)
        {
            result.Add(createModifier(Kind.PublicKeyword));
        }
        if ((flags & ModifierFlags.Private) != 0)
        {
            result.Add(createModifier(Kind.PrivateKeyword));
        }
        if ((flags & ModifierFlags.Protected) != 0)
        {
            result.Add(createModifier(Kind.ProtectedKeyword));
        }
        if ((flags & ModifierFlags.Abstract) != 0)
        {
            result.Add(createModifier(Kind.AbstractKeyword));
        }
        if ((flags & ModifierFlags.Static) != 0)
        {
            result.Add(createModifier(Kind.StaticKeyword));
        }
        if ((flags & ModifierFlags.Override) != 0)
        {
            result.Add(createModifier(Kind.OverrideKeyword));
        }
        if ((flags & ModifierFlags.Readonly) != 0)
        {
            result.Add(createModifier(Kind.ReadonlyKeyword));
        }
        if ((flags & ModifierFlags.Accessor) != 0)
        {
            result.Add(createModifier(Kind.AccessorKeyword));
        }
        if ((flags & ModifierFlags.Async) != 0)
        {
            result.Add(createModifier(Kind.AsyncKeyword));
        }
        if ((flags & ModifierFlags.In) != 0)
        {
            result.Add(createModifier(Kind.InKeyword));
        }
        if ((flags & ModifierFlags.Out) != 0)
        {
            result.Add(createModifier(Kind.OutKeyword));
        }

        return result.Count == 0 ? null : result.ToArray();
    }

    /// <summary>Determines whether a token kind is a modifier allowed on class members.</summary>
    internal static bool IsClassMemberModifier(Kind token)
    {
        return IsParameterPropertyModifier(token) || token == Kind.StaticKeyword ||
            token == Kind.OverrideKeyword || token == Kind.AccessorKeyword;
    }

    /// <summary>Determines whether a token kind can be a constructor parameter property modifier.</summary>
    internal static bool IsParameterPropertyModifier(Kind kind)
    {
        return (ModifierToFlag(kind) & ModifierFlags.ParameterPropertyModifier) != 0;
    }
}
