// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.
// Apache-2.0 modifications: emits generated C# read-only AST accessors and casts.

using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.AstAccessors;

internal static class AccessorEmitter
{
    public const string ReadOnlyFileName = "Accessors.ReadOnly.g.cs";
    public const string CastsFileName = "Accessors.Casts.g.cs";
    public const string GuardsFileName = "Accessors.Guards.g.cs";

    private static readonly string[] AccessorOrder =
    [
        "ParameterList", "Parameters", "Decorators", "Body", "Text", "Expression", "RawText",
        "ArgumentList", "Arguments", "TypeArgumentList", "TypeArguments", "TypeParameterList",
        "TypeParameters", "MemberList", "Members", "StatementList", "Statements", "CanHaveStatements",
        "ModifierFlags", "ModifierNodes", "Type", "Initializer", "TagName", "PropertyName",
        "PropertyNameOrName", "IsTypeOnly", "CommentList", "Comments", "Label", "Attributes", "Children",
        "ModuleSpecifier", "ImportClause", "Statement", "PropertyList", "Properties", "ElementList",
        "Elements", "PostfixToken", "QuestionToken", "QuestionDotToken", "TypeExpression", "ClassName",
        "IterChildren", "CaseOrDefaultClauseData", "FlowNodeData", "DeclarationData", "ExportableData",
        "LocalsContainerData", "FunctionLikeData", "ClassLikeData", "BodyData", "LiteralLikeData",
        "TemplateLiteralLikeData", "Name", "Modifiers",
    ];

    private static readonly Dictionary<string, string> ReturnTypes = new(StringComparer.Ordinal)
    {
        ["ParameterList"] = "NodeList?",
        ["Parameters"] = "Node[]?",
        ["Decorators"] = "Node[]?",
        ["Body"] = "Node?",
        ["Text"] = "string",
        ["Expression"] = "Node?",
        ["RawText"] = "string",
        ["ArgumentList"] = "NodeList?",
        ["Arguments"] = "Node[]?",
        ["TypeArgumentList"] = "NodeList?",
        ["TypeArguments"] = "Node[]?",
        ["TypeParameterList"] = "NodeList?",
        ["TypeParameters"] = "Node[]?",
        ["MemberList"] = "NodeList?",
        ["Members"] = "Node[]?",
        ["StatementList"] = "NodeList?",
        ["Statements"] = "Node[]?",
        ["CanHaveStatements"] = "bool",
        ["ModifierFlags"] = "ModifierFlags",
        ["ModifierNodes"] = "Node[]?",
        ["Type"] = "Node?",
        ["Initializer"] = "Node?",
        ["TagName"] = "Node?",
        ["PropertyName"] = "Node?",
        ["PropertyNameOrName"] = "Node?",
        ["IsTypeOnly"] = "bool",
        ["CommentList"] = "NodeList?",
        ["Comments"] = "Node[]?",
        ["Label"] = "Node?",
        ["Attributes"] = "Node?",
        ["Children"] = "NodeList?",
        ["ModuleSpecifier"] = "Node?",
        ["ImportClause"] = "Node?",
        ["Statement"] = "Node?",
        ["PropertyList"] = "NodeList?",
        ["Properties"] = "Node[]?",
        ["ElementList"] = "NodeList?",
        ["Elements"] = "Node[]?",
        ["PostfixToken"] = "Node?",
        ["QuestionToken"] = "Node?",
        ["QuestionDotToken"] = "Node?",
        ["TypeExpression"] = "Node?",
        ["ClassName"] = "Node?",
        ["IterChildren"] = "IEnumerable<Node>",
        ["CaseOrDefaultClauseData"] = "ICaseOrDefaultClauseBase?",
        ["FlowNodeData"] = "IFlowNodeBase?",
        ["DeclarationData"] = "IDeclarationBase?",
        ["ExportableData"] = "IExportableBase?",
        ["LocalsContainerData"] = "ILocalsContainerBase?",
        ["FunctionLikeData"] = "IFunctionLikeBase?",
        ["ClassLikeData"] = "IClassLikeBase?",
        ["BodyData"] = "IBodyBase?",
        ["LiteralLikeData"] = "ILiteralLikeNodeBase?",
        ["TemplateLiteralLikeData"] = "ITemplateLiteralLikeNodeBase?",
        ["Name"] = "Node?",
        ["Modifiers"] = "ModifierList?",
    };

    private static readonly HashSet<string> FixedAccessors = new(StringComparer.Ordinal)
    {
        "ParameterList", "Parameters", "Decorators", "Body", "Arguments", "TypeArguments",
        "TypeParameters", "Members", "Statements", "ModifierFlags", "ModifierNodes",
        "PropertyNameOrName", "Comments", "Properties", "Elements",
    };

    private static readonly HashSet<string> DataAccessors = new(StringComparer.Ordinal)
    {
        "CaseOrDefaultClauseData", "FlowNodeData", "DeclarationData", "ExportableData",
        "LocalsContainerData", "FunctionLikeData", "ClassLikeData", "BodyData", "LiteralLikeData",
        "TemplateLiteralLikeData",
    };

    public static IReadOnlyDictionary<string, string> RenderFiles(AccessorDocument document)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ReadOnlyFileName] = RenderReadOnly(document),
            [CastsFileName] = RenderCasts(document),
            [GuardsFileName] = RenderGuards(document),
        };
    }

    private static string RenderReadOnly(AccessorDocument document)
    {
        var text = new StringBuilder();
        AppendHeader(text, "shared read-only AST node accessors");
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        text.Append("internal static class NodeAccessors\n{\n");
        var first = true;
        foreach (var name in AccessorOrder)
        {
            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            if (name == "IterChildren")
            {
                AppendIterChildren(text, document.Schema);
            }
            else if (FixedAccessors.Contains(name))
            {
                AppendFixedAccessor(text, name);
            }
            else
            {
                AppendSwitchAccessor(text, name, document);
            }
        }

        text.Append('\n');
        AppendDecoratorFilter(text);
        text.Append("}\n");
        return text.ToString();
    }

    private static void AppendDecoratorFilter(StringBuilder text)
    {
        text.Append("    private static Node[]? FilterDecorators(Node[]? nodes)\n");
        text.Append("    {\n");
        text.Append("        if (nodes is null)\n");
        text.Append("        {\n");
        text.Append("            return null;\n");
        text.Append("        }\n\n");
        text.Append("        var firstRemoved = -1;\n");
        text.Append("        for (var index = 0; index < nodes.Length; index++)\n");
        text.Append("        {\n");
        text.Append("            if (!Ast.IsDecorator(nodes[index]))\n");
        text.Append("            {\n");
        text.Append("                firstRemoved = index;\n");
        text.Append("                break;\n");
        text.Append("            }\n");
        text.Append("        }\n\n");
        text.Append("        if (firstRemoved < 0)\n");
        text.Append("        {\n");
        text.Append("            return nodes;\n");
        text.Append("        }\n\n");
        text.Append("        var kept = 0;\n");
        text.Append("        for (var index = 0; index < nodes.Length; index++)\n");
        text.Append("        {\n");
        text.Append("            if (Ast.IsDecorator(nodes[index]))\n");
        text.Append("            {\n");
        text.Append("                kept++;\n");
        text.Append("            }\n");
        text.Append("        }\n\n");
        text.Append("        var result = new Node[kept];\n");
        text.Append("        var target = 0;\n");
        text.Append("        for (var index = 0; index < nodes.Length; index++)\n");
        text.Append("        {\n");
        text.Append("            if (Ast.IsDecorator(nodes[index]))\n");
        text.Append("            {\n");
        text.Append("                result[target++] = nodes[index];\n");
        text.Append("            }\n");
        text.Append("        }\n\n");
        text.Append("        return result;\n");
        text.Append("    }\n");
    }

    private static void AppendFixedAccessor(StringBuilder text, string name)
    {
        AppendSignature(text, name);
        switch (name)
        {
            case "ParameterList":
                text.Append("        return FunctionLikeData(node)!.Parameters;\n");
                break;
            case "Parameters":
                text.Append("        return ParameterList(node)!.Nodes;\n");
                break;
            case "Decorators":
                text.Append("        var modifiers = Modifiers(node);\n");
                text.Append("        if (modifiers is null)\n");
                text.Append("        {\n");
                text.Append("            return null;\n");
                text.Append("        }\n\n");
                text.Append("        return FilterDecorators(modifiers.Nodes);\n");
                break;
            case "Body":
                text.Append("        return BodyData(node)?.Body;\n");
                break;
            case "Arguments":
                text.Append("        return ArgumentList(node)?.Nodes;\n");
                break;
            case "TypeArguments":
                text.Append("        return TypeArgumentList(node)?.Nodes;\n");
                break;
            case "TypeParameters":
                text.Append("        return TypeParameterList(node)?.Nodes;\n");
                break;
            case "Members":
                text.Append("        return MemberList(node)?.Nodes;\n");
                break;
            case "Statements":
                text.Append("        return StatementList(node)?.Nodes;\n");
                break;
            case "ModifierFlags":
                text.Append("        var modifiers = Modifiers(node);\n");
                text.Append(
                    "        return modifiers is not null ? modifiers.ModifierFlags : TypeScriptCS.Ast.ModifierFlags.None;\n");
                break;
            case "ModifierNodes":
                text.Append("        return Modifiers(node)?.Nodes;\n");
                break;
            case "PropertyNameOrName":
                text.Append("        return PropertyName(node) ?? Name(node);\n");
                break;
            case "Comments":
                text.Append("        return CommentList(node)?.Nodes;\n");
                break;
            case "Properties":
                text.Append("        return PropertyList(node)?.Nodes;\n");
                break;
            case "Elements":
                text.Append("        return ElementList(node)?.Nodes;\n");
                break;
            default:
                throw new GeneratorException($"Unhandled fixed accessor '{name}'.");
        }

        text.Append("    }\n");
    }

    private static void AppendSignature(StringBuilder text, string name)
    {
        if (!ReturnTypes.TryGetValue(name, out var returnType))
        {
            throw new GeneratorException($"No C# return type registered for accessor '{name}'.");
        }

        text.Append($"    public static {returnType} {name}(Node node)\n");
        text.Append("    {\n");
    }

    private static void AppendSwitchAccessor(StringBuilder text, string name, AccessorDocument document)
    {
        if (!document.Functions.TryGetValue(name, out var function)
            || !document.SwitchAccessors.TryGetValue(name, out var accessor))
        {
            throw new GeneratorException($"Missing parsed accessor '{name}'.");
        }

        AppendSignature(text, name);
        switch (name)
        {
            case "CanHaveStatements":
                AppendBooleanSwitch(text, accessor);
                break;
            case "Text":
                AppendTextSwitch(text, accessor, function);
                break;
            case "IsTypeOnly":
                AppendIsTypeOnlySwitch(text, accessor);
                break;
            case "QuestionToken":
                AppendQuestionTokenSwitch(text, accessor);
                break;
            case "Type":
                AppendTypeSwitch(text, accessor);
                break;
            case "TypeParameterList":
                AppendTypeParameterListSwitch(text, accessor, function);
                break;
            default:
                if (DataAccessors.Contains(name))
                {
                    AppendDataSwitch(text, accessor);
                }
                else if (name is "Name" or "Modifiers")
                {
                    AppendNameOrModifiersSwitch(text, accessor);
                }
                else if (accessor.DefaultReturn is null)
                {
                    AppendFieldSwitch(text, accessor, ThrowStatement(function));
                }
                else if (accessor.DefaultReturn == "nil")
                {
                    AppendFieldSwitch(text, accessor, "return null;");
                }
                else
                {
                    throw new GeneratorException(
                        $"Unsupported default return '{accessor.DefaultReturn}' in '{name}'.");
                }

                break;
        }

        text.Append("    }\n");
    }

    private static void AppendBooleanSwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            text.Append($"                return {branch.ReturnExpression.Trim()};\n");
        }

        text.Append("            default:\n");
        text.Append($"                return {accessor.DefaultReturn ?? "false"};\n");
        text.Append("        }\n");
    }

    private static void AppendTextSwitch(
        StringBuilder text,
        SwitchAccessorInfo accessor,
        GoFunctionInfo function)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var expression = branch.ReturnExpression.Trim();
            var concrete = ExtractAsConcrete(expression);
            if (concrete == "MetaProperty")
            {
                text.Append("                return Text(((MetaProperty)node).Name!);\n");
            }
            else if (concrete == "JsxNamespacedName")
            {
                text.Append(
                    "                return Text(((JsxNamespacedName)node).Namespace!) + \":\" "
                    + "+ Text(((JsxNamespacedName)node).Name!);\n");
            }
            else if (concrete is "JSDocText" or "JSDocLink" or "JSDocLinkCode" or "JSDocLinkPlain")
            {
                text.Append(
                    $"                return string.Join(string.Empty, (({concrete})node).Text ?? []);\n");
            }
            else
            {
                var parsed = ParseReturn(expression, "Text");
                if (parsed.Member != "Text" && parsed.Member != "text")
                {
                    throw new GeneratorException(
                        $"Unexpected Text return '{expression}' in Node.Text.");
                }

                text.Append($"                return (({parsed.ConcreteType})node).Text;\n");
            }
        }

        text.Append("            default:\n");
        text.Append($"                {ThrowStatement(function)}\n");
        text.Append("        }\n");
    }

    private static void AppendIsTypeOnlySwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var expression = branch.ReturnExpression.Trim();
            if (expression.Contains("PhaseModifier", StringComparison.Ordinal))
            {
                text.Append(
                    "                return ((ImportClause)node).PhaseModifier == Kind.TypeKeyword;\n");
            }
            else
            {
                var parsed = ParseReturn(expression, "IsTypeOnly");
                if (parsed.Member != "IsTypeOnly")
                {
                    throw new GeneratorException(
                        $"Unexpected IsTypeOnly return '{expression}'.");
                }

                text.Append($"                return (({parsed.ConcreteType})node).IsTypeOnly;\n");
            }
        }

        text.Append("            default:\n");
        text.Append($"                return {accessor.DefaultReturn ?? "false"};\n");
        text.Append("        }\n");
    }

    private static void AppendQuestionTokenSwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, "QuestionToken");
            if (parsed.Member != "QuestionToken")
            {
                throw new GeneratorException(
                    $"Unexpected QuestionToken return '{branch.ReturnExpression}'.");
            }

            text.Append($"                return (({parsed.ConcreteType})node).QuestionToken;\n");
        }

        text.Append("        }\n\n");
        text.Append("        var postfix = PostfixToken(node);\n");
        text.Append(
            "        return postfix is not null && postfix.Kind == Kind.QuestionToken ? postfix : null;\n");
    }

    private static void AppendTypeSwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, "Type");
            if (parsed.Member is not ("Type" or "TypeExpression"))
            {
                throw new GeneratorException(
                    $"Unexpected Type return '{branch.ReturnExpression}'.");
            }

            text.Append($"                return (({parsed.ConcreteType})node).{parsed.Member};\n");
        }

        text.Append("        }\n\n");
        text.Append("        var functionLike = FunctionLikeData(node);\n");
        text.Append("        return functionLike?.Type;\n");
    }

    private static void AppendDataSwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, accessor.Name);
            if (parsed.Member != accessor.Name)
            {
                throw new GeneratorException(
                    $"Unexpected data dispatch '{branch.ReturnExpression}' in '{accessor.Name}'.");
            }

            text.Append($"                return ({parsed.ConcreteType})node;\n");
        }

        text.Append("            default:\n");
        text.Append("                return null;\n");
        text.Append("        }\n");
    }

    private static void AppendNameOrModifiersSwitch(StringBuilder text, SwitchAccessorInfo accessor)
    {
        var property = accessor.Name == "Name" ? "Name" : "Modifiers";
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, accessor.Name);
            if (parsed.Member != property)
            {
                throw new GeneratorException(
                    $"Unexpected {accessor.Name} dispatch '{branch.ReturnExpression}'.");
            }

            text.Append($"                return (({parsed.ConcreteType})node).{property};\n");
        }

        text.Append("            default:\n");
        text.Append("                return null;\n");
        text.Append("        }\n");
    }

    private static void AppendFieldSwitch(
        StringBuilder text,
        SwitchAccessorInfo accessor,
        string defaultStatement)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, accessor.Name);
            if (parsed.DataAccessor is not null)
            {
                text.Append(
                    $"                return {parsed.DataAccessor}(node)!.{PascalMember(parsed.Member)};\n");
            }
            else
            {
                text.Append(
                    $"                return (({parsed.ConcreteType})node).{PascalMember(parsed.Member)};\n");
            }
        }

        text.Append("            default:\n");
        text.Append($"                {defaultStatement}\n");
        text.Append("        }\n");
    }

    private static void AppendIterChildren(StringBuilder text, AccessorSchema schema)
    {
        AppendSignature(text, "IterChildren");
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        var seenKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in schema.Nodes)
        {
            if (node.Children.Count == 0 && node.DelegatedChildren is null)
            {
                continue;
            }

            if (node.Kinds.Count == 0)
            {
                throw new GeneratorException($"Schema node '{node.Name}' has no kinds.");
            }

            foreach (var kind in node.Kinds)
            {
                if (!seenKinds.Add(kind))
                {
                    throw new GeneratorException($"Duplicate child traversal kind '{kind}'.");
                }

                text.Append($"            case {KindMember(kind)}:\n");
            }

            text.Append("            {\n");
            text.Append($"                var current = ({node.Name})node;\n");
            if (node.DelegatedChildren == "forEachChild_JSDocParameterOrPropertyTag")
            {
                AppendJSDocParameterChildren(text);
            }
            else
            {
                foreach (var child in node.Children)
                {
                    AppendChildYield(text, child);
                }
            }

            text.Append("                yield break;\n");
            text.Append("            }\n");
        }

        text.Append("        }\n");
        text.Append("    }\n");
    }

    private static void AppendTypeParameterListSwitch(
        StringBuilder text,
        SwitchAccessorInfo accessor,
        GoFunctionInfo function)
    {
        text.Append("        switch (node.Kind)\n");
        text.Append("        {\n");
        foreach (var branch in accessor.Branches)
        {
            AppendCaseLabels(text, branch.Kinds);
            var parsed = ParseReturn(branch.ReturnExpression, accessor.Name);
            text.Append(
                $"                return (({parsed.ConcreteType})node).{PascalMember(parsed.Member)};\n");
        }

        text.Append("            default:\n");
        text.Append("                break;\n");
        text.Append("        }\n\n");
        text.Append("        var functionLike = FunctionLikeData(node);\n");
        text.Append("        if (functionLike is not null)\n");
        text.Append("        {\n");
        text.Append("            return functionLike.TypeParameters;\n");
        text.Append("        }\n\n");
        text.Append($"        {ThrowStatement(function)}\n");
    }

    private static void AppendJSDocParameterChildren(StringBuilder text)
    {
        text.Append("                {\n");
        text.Append("                    var child = current.TagName;\n");
        text.Append("                    if (child is not null)\n");
        text.Append("                    {\n");
        text.Append("                        yield return child;\n");
        text.Append("                    }\n");
        text.Append("                }\n");
        text.Append("                if (current.IsNameFirst)\n");
        text.Append("                {\n");
        text.Append("                    if (current.Name is not null)\n");
        text.Append("                    {\n");
        text.Append("                        yield return current.Name;\n");
        text.Append("                    }\n");
        text.Append("                    if (current.TypeExpression is not null)\n");
        text.Append("                    {\n");
        text.Append("                        yield return current.TypeExpression;\n");
        text.Append("                    }\n");
        text.Append("                }\n");
        text.Append("                else\n");
        text.Append("                {\n");
        text.Append("                    if (current.TypeExpression is not null)\n");
        text.Append("                    {\n");
        text.Append("                        yield return current.TypeExpression;\n");
        text.Append("                    }\n");
        text.Append("                    if (current.Name is not null)\n");
        text.Append("                    {\n");
        text.Append("                        yield return current.Name;\n");
        text.Append("                    }\n");
        text.Append("                }\n");
        text.Append("                var commentNodes = current.Comment?.Nodes;\n");
        text.Append("                if (commentNodes is not null)\n");
        text.Append("                {\n");
        text.Append("                    foreach (var child in commentNodes)\n");
        text.Append("                    {\n");
        text.Append("                        if (child is not null)\n");
        text.Append("                        {\n");
        text.Append("                            yield return child;\n");
        text.Append("                        }\n");
        text.Append("                    }\n");
        text.Append("                }\n");
    }

    private static void AppendChildYield(StringBuilder text, SchemaChildInfo child)
    {
        if (!child.Expression.StartsWith("node.", StringComparison.Ordinal))
        {
            throw new GeneratorException($"Unsupported child expression '{child.Expression}'.");
        }

        var property = PascalMember(child.Expression[5..]);
        switch (child.Visitor)
        {
            case "visit":
                text.Append("                {\n");
                text.Append($"                    var child = current.{property};\n");
                text.Append("                    if (child is not null)\n");
                text.Append("                    {\n");
                text.Append("                        yield return child;\n");
                text.Append("                    }\n");
                text.Append("                }\n");
                break;
            case "visitModifiers" when property == "Modifiers":
            case "visitNodeList":
                text.Append($"                var {LowerFirst(property)}Nodes = current.{property}?.Nodes;\n");
                text.Append($"                if ({LowerFirst(property)}Nodes is not null)\n");
                text.Append("                {\n");
                text.Append($"                    foreach (var child in {LowerFirst(property)}Nodes)\n");
                text.Append("                    {\n");
                text.Append("                        if (child is not null)\n");
                text.Append("                        {\n");
                text.Append("                            yield return child;\n");
                text.Append("                        }\n");
                text.Append("                    }\n");
                text.Append("                }\n");
                break;
            case "visitNodes":
                text.Append($"                var {LowerFirst(property)}Nodes = current.{property};\n");
                text.Append($"                if ({LowerFirst(property)}Nodes is not null)\n");
                text.Append("                {\n");
                text.Append($"                    foreach (var child in {LowerFirst(property)}Nodes)\n");
                text.Append("                    {\n");
                text.Append("                        if (child is not null)\n");
                text.Append("                        {\n");
                text.Append("                            yield return child;\n");
                text.Append("                        }\n");
                text.Append("                    }\n");
                text.Append("                }\n");
                break;
            default:
                throw new GeneratorException(
                    $"Unsupported child visitor '{child.Visitor}' for '{child.Expression}'.");
        }
    }

    private static string RenderCasts(AccessorDocument document)
    {
        var text = new StringBuilder();
        AppendHeader(text, "AST node type-discrimination casts");
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        text.Append("internal static class NodeCasts\n{\n");
        foreach (var cast in document.Casts)
        {
            if (cast.IsIdentity)
            {
                text.Append($"    public static {cast.TargetType} {cast.Name}(Node node) => node;\n");
                continue;
            }

            if (!ReferenceEquals(cast, document.Casts[0]))
            {
                text.Append('\n');
            }

            text.Append($"    public static {cast.TargetType} {cast.Name}(Node node)\n");
            text.Append("    {\n");
            if (cast.Kinds.Count == 1)
            {
                text.Append($"        if (node.Kind != {KindMember(cast.Kinds[0])})\n");
                text.Append("        {\n");
                text.Append($"            throw new InvalidOperationException(\"{Escape(cast.PanicMessage!)}\");\n");
                text.Append("        }\n\n");
                text.Append($"        return ({cast.TargetType})node;\n");
            }
            else
            {
                text.Append("        switch (node.Kind)\n");
                text.Append("        {\n");
                AppendCaseLabels(text, cast.Kinds);
                text.Append($"                return ({cast.TargetType})node;\n");
                text.Append("            default:\n");
                text.Append($"                throw new InvalidOperationException(\"{Escape(cast.PanicMessage!)}\");\n");
                text.Append("        }\n");
            }

            text.Append("    }\n");
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string RenderGuards(AccessorDocument document)
    {
        if (!document.Functions.ContainsKey("Text")
            || !document.Functions.ContainsKey("PropertyName"))
        {
            throw new GeneratorException("Guard generation requires parsed Node accessors.");
        }

        var text = new StringBuilder();
        AppendHeader(text, "structural AST node predicates");
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        text.Append("internal static partial class Ast\n{\n");
        text.Append("    internal static bool IsDeclarationNode(Node node) => NodeAccessors.DeclarationData(node) is not null;\n\n");
        text.Append("    internal static bool IsLocalsContainer(Node node) => NodeAccessors.LocalsContainerData(node) is not null;\n\n");
        text.Append("    internal static bool IsTypeOrJSTypeAliasDeclaration(Node node)\n");
        text.Append("    {\n");
        text.Append("        return node.Kind is Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration;\n");
        text.Append("    }\n\n");
        text.Append("    internal static bool IsImportDeclarationOrJSImportDeclaration(Node node)\n");
        text.Append("    {\n");
        text.Append("        return node.Kind is Kind.ImportDeclaration or Kind.JSImportDeclaration;\n");
        text.Append("    }\n\n");
        text.Append("    internal static bool IsAnyExportAssignment(Node node) => node.Kind == Kind.ExportAssignment;\n\n");
        text.Append("    internal static bool IsArrayLiteralOrObjectLiteralDestructuringPattern(Node node)\n");
        text.Append("    {\n");
        text.Append("        if (!(IsArrayLiteralExpression(node) || IsObjectLiteralExpression(node)))\n");
        text.Append("        {\n");
        text.Append("            return false;\n");
        text.Append("        }\n\n");
        text.Append("        var parent = node.Parent;\n");
        text.Append("        if (IsBinaryExpression(parent!)\n");
        text.Append("            && ReferenceEquals(NodeCasts.AsBinaryExpression(parent!).Left, node)\n");
        text.Append("            && NodeCasts.AsBinaryExpression(parent!).OperatorToken!.Kind == Kind.EqualsToken)\n");
        text.Append("        {\n");
        text.Append("            return true;\n");
        text.Append("        }\n\n");
        text.Append("        if (IsForOfStatement(parent!) && ReferenceEquals(NodeAccessors.Initializer(parent!), node))\n");
        text.Append("        {\n");
        text.Append("            return true;\n");
        text.Append("        }\n\n");
        text.Append("        if (IsPropertyAssignment(parent!))\n");
        text.Append("        {\n");
        text.Append("            return IsArrayLiteralOrObjectLiteralDestructuringPattern(parent!);\n");
        text.Append("        }\n\n");
        text.Append("        return IsArrayLiteralOrObjectLiteralDestructuringPattern(parent!);\n");
        text.Append("    }\n");
        text.Append("}\n");
        return text.ToString();
    }

    private static void AppendCaseLabels(StringBuilder text, IReadOnlyList<string> kinds)
    {
        foreach (var kind in kinds)
        {
            text.Append($"            case {KindMember(kind)}:\n");
        }
    }

    private static void AppendHeader(StringBuilder text, string description)
    {
        text.Append("// <auto-generated />\n");
        text.Append("// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.\n");
        text.Append("// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.\n");
        text.Append($"// Apache-2.0 modifications: generated C# {description} for TypeScriptCS.\n");
        text.Append("// Generated by generators/AstAccessors. DO NOT EDIT.\n\n");
        text.Append("#nullable enable\n\n");
    }

    private static string ThrowStatement(GoFunctionInfo function)
    {
        var sprintf = Regex.Match(
            function.Body,
            @"panic\(fmt\.Sprintf\(""(?<message>[^""]*)""\s*,\s*n\.Kind\)\)",
            RegexOptions.CultureInvariant);
        if (sprintf.Success)
        {
            return EmitPanicMessage(sprintf.Groups["message"].Value, appendKind: true);
        }

        var concatenated = Regex.Match(
            function.Body,
            @"panic\(""(?<message>[^""]*)""\s*\+\s*n\.Kind\.String\(\)\)",
            RegexOptions.CultureInvariant);
        if (concatenated.Success)
        {
            return EmitPanicMessage(concatenated.Groups["message"].Value, appendKind: true);
        }

        var literal = Regex.Match(
            function.Body,
            @"panic\(""(?<message>[^""]+)""\)",
            RegexOptions.CultureInvariant);
        if (literal.Success)
        {
            var message = Escape(literal.Groups["message"].Value);
            return $"throw new InvalidOperationException(\"{message}\");";
        }

        throw new GeneratorException($"Cannot find panic expression in Go accessor '{function.Name}'.");
    }

    private static string EmitPanicMessage(string goMessage, bool appendKind)
    {
        var marker = goMessage.IndexOf("%s", StringComparison.Ordinal);
        if (!appendKind)
        {
            return $"throw new InvalidOperationException(\"{Escape(goMessage)}\");";
        }

        var prefix = marker < 0 ? goMessage : goMessage[..marker];
        var suffix = marker < 0 ? string.Empty : goMessage[(marker + 2)..];
        var expression = $"\"{Escape(prefix)}\" + node.KindString()";
        if (suffix.Length > 0)
        {
            expression += $" + \"{Escape(suffix)}\"";
        }

        return $"throw new InvalidOperationException({expression});";
    }

    private static string ExtractAsConcrete(string expression)
    {
        var match = Regex.Match(expression, @"n\.As(?<type>[A-Za-z0-9_]+)\(\)", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["type"].Value : string.Empty;
    }

    private static ParsedReturn ParseReturn(string expression, string accessorName)
    {
        var generated = Regex.Match(
            expression,
            @"^\(\*(?<type>[A-Za-z0-9_]+)\)\(unsafe\.Pointer\(n\)\)\.(?<member>[A-Za-z0-9_]+)\(\)$",
            RegexOptions.CultureInvariant);
        if (generated.Success)
        {
            return new ParsedReturn(generated.Groups["type"].Value, generated.Groups["member"].Value);
        }

        var cast = Regex.Match(
            expression,
            @"^n\.As(?<type>[A-Za-z0-9_]+)\(\)\.(?<member>[A-Za-z0-9_]+)(?<call>\(\))?$",
            RegexOptions.CultureInvariant);
        if (cast.Success)
        {
            return new ParsedReturn(cast.Groups["type"].Value, cast.Groups["member"].Value);
        }

        var data = Regex.Match(
            expression,
            @"^n\.(?<type>[A-Za-z0-9_]+Data)\(\)\.(?<member>[A-Za-z0-9_]+)$",
            RegexOptions.CultureInvariant);
        if (data.Success)
        {
            return new ParsedReturn(
                string.Empty,
                data.Groups["member"].Value,
                data.Groups["type"].Value);
        }

        throw new GeneratorException($"Unsupported return expression '{expression}' in '{accessorName}'.");
    }

    private static string KindMember(string goKind)
    {
        const string prefix = "Kind";
        if (!goKind.StartsWith(prefix, StringComparison.Ordinal) || goKind.Length == prefix.Length)
        {
            throw new GeneratorException($"Invalid Go Kind name '{goKind}'.");
        }

        return "Kind." + goKind[prefix.Length..];
    }

    private static string PascalMember(string name) =>
        name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    private static string LowerFirst(string value) =>
        value.Length == 0 ? value : char.ToLowerInvariant(value[0]) + value[1..];

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private sealed record ParsedReturn(string ConcreteType, string Member, string? DataAccessor = null);
}
