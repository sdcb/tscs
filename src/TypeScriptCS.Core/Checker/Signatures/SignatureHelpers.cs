// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (signatureHasLiteralTypes,
// hasCorrectTypeArgumentArity, signatureHasRestParameter, getMinTypeArgumentCount,
// hasTypeParameterDefault, hasRestParameter, isRestParameter),
// internal/checker/utilities.go (isOptionalDeclaration, getNonRestParameterCount).
// Apache-2.0 modifications: ported independent signature flag, rest, optional,
// and type-argument arity helpers without introducing resolver dependencies.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns whether a signature is marked as containing literal parameter types.</summary>
    internal static bool SignatureHasLiteralTypes(Signature signature) =>
        (signature.FlagsValue & SignatureFlags.HasLiteralTypes) != 0;

    /// <summary>Returns whether a signature records a trailing rest parameter.</summary>
    internal static bool SignatureHasRestParameter(Signature signature) =>
        (signature.FlagsValue & SignatureFlags.HasRestParameter) != 0;

    /// <summary>Returns the parameter count excluding one trailing rest marker when flagged.</summary>
    internal static int GetNonRestParameterCount(Signature signature)
    {
        int length = signature.ParametersData?.Length ?? 0;
        return length - (SignatureHasRestParameter(signature) ? 1 : 0);
    }

    /// <summary>Returns whether the final declared parameter of a signature node is a rest parameter.</summary>
    internal static bool HasRestParameter(Node signature)
    {
        Node[]? parameters = NodeAccessors.Parameters(signature);
        return parameters is { Length: > 0 } && IsRestParameter(parameters[^1]);
    }

    /// <summary>Returns whether a parameter declaration carries a dot-dot-dot token.</summary>
    internal static bool IsRestParameter(Node param)
    {
        return NodeCasts.AsParameterDeclaration(param).DotDotDotToken is not null;
    }

    /// <summary>Returns whether a declaration carries a question token.</summary>
    internal static bool IsOptionalDeclaration(Node declaration)
    {
        return NodeAccessors.QuestionToken(declaration) is { Kind: Kind.QuestionToken };
    }

    /// <summary>Returns the minimum number of type arguments required by non-defaulted parameters.</summary>
    internal int GetMinTypeArgumentCount(Type[]? typeParameters)
    {
        int minTypeArgumentCount = 0;
        if (typeParameters is null)
        {
            return minTypeArgumentCount;
        }

        for (int index = 0; index < typeParameters.Length; index++)
        {
            if (!HasTypeParameterDefault(typeParameters[index]))
            {
                minTypeArgumentCount = index + 1;
            }
        }

        return minTypeArgumentCount;
    }

    /// <summary>Returns whether a type parameter has a declaration with a default type.</summary>
    internal bool HasTypeParameterDefault(Type type)
    {
        Symbol? symbol = type.SymbolValue;
        Node[]? declarations = symbol?.Declarations();
        if (declarations is null)
        {
            return false;
        }

        foreach (Node declaration in declarations)
        {
            if (AstTools.IsTypeParameterDeclaration(declaration) &&
                NodeCasts.AsTypeParameterDeclaration(declaration).DefaultType is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether explicit type arguments fit the signature's type-parameter bounds.</summary>
    internal bool HasCorrectTypeArgumentArity(Signature signature, Node[]? typeArguments)
    {
        Type[]? typeParameters = signature.TypeParameters();
        int numTypeParameters = typeParameters?.Length ?? 0;
        int minTypeArgumentCount = GetMinTypeArgumentCount(typeParameters);
        int numTypeArguments = typeArguments?.Length ?? 0;
        return numTypeArguments == 0 ||
            numTypeArguments >= minTypeArgumentCount && numTypeArguments <= numTypeParameters;
    }
}
