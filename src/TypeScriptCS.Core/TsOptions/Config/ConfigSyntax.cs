// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/ast/utilities.go
// (IsComputedNonLiteralName and TryGetTextOfPropertyName).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>Provides the small AST property-name helpers consumed by tsconfig conversion.</summary>
internal static class ConfigSyntax
{
    internal static bool IsComputedNonLiteralName(Node name)
    {
        return name.Kind == Kind.ComputedPropertyName &&
            !IsStringOrNumericLiteralLike(NodeCasts.AsComputedPropertyName(name).Expression!);
    }

    internal static string GetTextOfPropertyName(Node name)
    {
        (string text, _) = TryGetTextOfPropertyName(name);
        return text;
    }

    internal static (string Text, bool Ok) TryGetTextOfPropertyName(Node name)
    {
        switch (name.Kind)
        {
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return (NodeAccessors.Text(name), true);
            case Kind.ComputedPropertyName:
            {
                Node? expression = NodeCasts.AsComputedPropertyName(name).Expression;
                if (expression is not null && IsStringOrNumericLiteralLike(expression))
                {
                    return (NodeAccessors.Text(expression), true);
                }

                break;
            }
            case Kind.JsxNamespacedName:
            {
                JsxNamespacedName jsxName = NodeCasts.AsJsxNamespacedName(name);
                return (NodeAccessors.Text(jsxName.Namespace!) + ":" + NodeAccessors.Text(jsxName.Name!), true);
            }
        }

        return (string.Empty, false);
    }

    private static bool IsStringOrNumericLiteralLike(Node node)
    {
        return node.Kind is
            Kind.StringLiteral or
            Kind.NoSubstitutionTemplateLiteral or
            Kind.NumericLiteral;
    }
}
