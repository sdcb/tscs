// Source: microsoft/TypeScript v7.1.2 commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: C# AST node, interface, factory, and guard emitter for TypeScriptCS.

using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.AstGenerator;

internal static class CSharpNodeEmitter
{
    public const string ParserCoreBatch = "parser-core";
    public const string InterfacesFileName = "AstNodeInterfaces.g.cs";
    public const string NodeTypesFileName = "CoreNodeTypes.g.cs";
    public const string FactoryFileName = "CoreNodeFactory.g.cs";
    public const string GuardsFileName = "CoreNodeGuards.g.cs";

    private static readonly string[] ParserCoreNodeNames =
    [
        "Token", "Identifier", "PrivateIdentifier", "QualifiedName", "ComputedPropertyName", "Decorator",
        "EmptyStatement", "IfStatement", "DoStatement", "WhileStatement", "ForStatement", "ForInOrOfStatement",
        "BreakStatement", "ContinueStatement", "ReturnStatement", "WithStatement", "SwitchStatement", "CaseBlock",
        "CaseClause", "DefaultClause", "ThrowStatement", "TryStatement", "CatchClause", "DebuggerStatement",
        "LabeledStatement", "ExpressionStatement", "Block", "VariableStatement", "VariableDeclaration", "VariableDeclarationList",
        "BindingPattern", "ParameterDeclaration", "BindingElement", "MissingDeclaration", "FunctionDeclaration", "ClassDeclaration",
        "ClassExpression", "HeritageClause", "InterfaceDeclaration", "TypeAliasDeclaration", "EnumMember", "EnumDeclaration",
        "ModuleBlock", "NotEmittedStatement", "NotEmittedTypeElement", "ImportDeclaration", "ExternalModuleReference", "NamespaceImport",
        "NamedImports", "ExportAssignment", "NamespaceExportDeclaration", "NamespaceExport", "NamedExports", "ExportSpecifier",
        "CallSignatureDeclaration", "ConstructSignatureDeclaration", "ConstructorDeclaration", "GetAccessorDeclaration", "SetAccessorDeclaration", "IndexSignatureDeclaration",
        "MethodSignatureDeclaration", "MethodDeclaration", "PropertySignatureDeclaration", "PropertyDeclaration", "SemicolonClassElement", "ClassStaticBlockDeclaration",
        "OmittedExpression", "KeywordExpression", "StringLiteral", "NumericLiteral", "BigIntLiteral", "RegularExpressionLiteral",
        "NoSubstitutionTemplateLiteral", "BinaryExpression", "PrefixUnaryExpression", "PostfixUnaryExpression", "YieldExpression", "ArrowFunction",
        "FunctionExpression", "AsExpression", "SatisfiesExpression", "ConditionalExpression", "PropertyAccessExpression", "ElementAccessExpression",
        "CallExpression", "NewExpression", "MetaProperty", "NonNullExpression", "SpreadElement", "TemplateExpression",
        "TemplateSpan", "TaggedTemplateExpression", "ParenthesizedExpression", "ArrayLiteralExpression", "ObjectLiteralExpression", "SpreadAssignment",
        "PropertyAssignment", "ShorthandPropertyAssignment", "DeleteExpression", "TypeOfExpression", "VoidExpression", "AwaitExpression",
        "TypeAssertion", "KeywordTypeNode", "UnionTypeNode", "IntersectionTypeNode", "ConditionalTypeNode", "TypeOperatorNode",
        "InferTypeNode", "ArrayTypeNode", "IndexedAccessTypeNode", "TypeReferenceNode", "ExpressionWithTypeArguments", "LiteralTypeNode",
        "ThisTypeNode", "TypePredicateNode", "ImportAttribute", "ImportAttributes", "TypeQueryNode", "MappedTypeNode",
        "TypeLiteralNode", "TupleTypeNode", "NamedTupleMember", "OptionalTypeNode", "RestTypeNode", "ParenthesizedTypeNode",
        "FunctionTypeNode", "ConstructorTypeNode", "TemplateHead", "TemplateMiddle", "TemplateTail", "TemplateLiteralTypeNode",
        "TemplateLiteralTypeSpan", "SyntheticExpression", "PartiallyEmittedExpression", "JsxElement", "JsxAttributes", "JsxNamespacedName",
        "JsxOpeningElement", "JsxSelfClosingElement", "JsxFragment", "JsxOpeningFragment", "JsxClosingFragment", "JsxAttribute",
        "JsxSpreadAttribute", "JsxClosingElement", "JsxExpression", "JsxText", "SyntaxList", "JSDoc",
        "JSDocTypeExpression", "JSDocNonNullableType", "JSDocNullableType", "JSDocAllType", "JSDocVariadicType", "JSDocOptionalType",
        "JSDocTypeTag", "JSDocUnknownTag", "JSDocTemplateTag", "JSDocReturnTag", "JSDocPublicTag", "JSDocPrivateTag",
        "JSDocProtectedTag", "JSDocReadonlyTag", "JSDocOverrideTag", "JSDocDeprecatedTag", "JSDocSeeTag", "JSDocImplementsTag",
        "JSDocAugmentsTag", "JSDocSatisfiesTag", "JSDocThrowsTag", "JSDocThisTag", "JSDocImportTag", "JSDocCallbackTag",
        "JSDocOverloadTag", "JSDocTypedefTag", "JSDocSignature", "JSDocNameReference", "ModuleDeclaration", "ImportEqualsDeclaration",
        "ExportDeclaration", "ImportTypeNode", "ImportClause", "ImportSpecifier", "JSDocText", "JSDocLink",
        "JSDocLinkPlain", "JSDocLinkCode", "TypeParameterDeclaration", "SyntheticReferenceExpression", "JSDocTypeLiteral", "JSDocParameterOrPropertyTag",
    ];

    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while",
    };

    public static void WriteFiles(AstSchema schema, string outputDirectory, string batch)
    {
        var files = RenderFiles(schema, batch);
        Directory.CreateDirectory(outputDirectory);
        foreach (var pair in files)
        {
            File.WriteAllText(
                Path.Combine(outputDirectory, pair.Key),
                pair.Value,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    public static IReadOnlyDictionary<string, string> RenderFiles(AstSchema schema, string batch)
    {
        if (batch != ParserCoreBatch)
        {
            throw new GeneratorException($"Unknown node batch '{batch}'. Expected '{ParserCoreBatch}'.");
        }

        var selectedNames = ParserCoreNodeNames.ToHashSet(StringComparer.Ordinal);
        var context = new EmitContext(schema, selectedNames);
        var nodes = schema.Nodes.Where(node => selectedNames.Contains(node.Name)).ToList();
        var foundNames = nodes.Select(node => node.Name).ToHashSet(StringComparer.Ordinal);
        var missing = ParserCoreNodeNames.Where(name => !foundNames.Contains(name)).ToList();
        if (missing.Count > 0)
        {
            throw new GeneratorException($"Nodes missing from schema: {string.Join(", ", missing)}.");
        }

        var rendered = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InterfacesFileName] = RenderInterfaces(context, nodes, batch),
            [NodeTypesFileName] = RenderNodeTypes(context, nodes, batch),
            [FactoryFileName] = RenderFactory(context, nodes, batch),
            [GuardsFileName] = RenderGuards(context, nodes, batch),
        };
        return rendered;
    }

    private static string RenderInterfaces(EmitContext context, List<NodeDefinition> nodes, string batch)
    {
        var requiredBases = CollectRequiredBases(context, nodes);
        var text = new StringBuilder();
        AppendHeader(text, "AST node base interfaces", batch);
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        var first = true;
        foreach (var baseStructure in context.Schema.BaseStructures)
        {
            if (!requiredBases.Contains(baseStructure.Name))
            {
                continue;
            }

            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            var parents = baseStructure.Embeds
                .Where(name => name != "NodeBase")
                .Select(InterfaceName)
                .ToList();
            text.Append($"internal interface {InterfaceName(baseStructure.Name)}");
            if (parents.Count > 0)
            {
                text.Append(" : ").Append(string.Join(", ", parents));
            }

            text.Append("\n{\n");
            var deferred = new List<string>();
            foreach (var field in baseStructure.Fields)
            {
                var mapped = context.MapType(field.GoType);
                if (mapped is null)
                {
                    deferred.Add($"{PascalMember(field.Name)} ({field.GoType})");
                    continue;
                }

                AppendInterfaceProperty(text, mapped, PascalMember(field.Name), mapped == "AtomicUInt32");
            }

            if (deferred.Count > 0)
            {
                if (baseStructure.Fields.Count != deferred.Count)
                {
                    text.Append('\n');
                }

                text.Append($"    // Deferred fields requiring unported Go types: {string.Join(", ", deferred)}.\n");
            }

            text.Append("}\n");
        }

        return text.ToString();
    }

    private static string RenderNodeTypes(EmitContext context, List<NodeDefinition> nodes, string batch)
    {
        var text = new StringBuilder();
        AppendHeader(text, "AST concrete node slice", batch);
        text.Append("namespace TypeScriptCS.Ast;\n");
        foreach (var node in nodes)
        {
            text.Append('\n');
            var implemented = node.Embeds
                .Where(name => name != "NodeBase")
                .Select(InterfaceName)
                .ToList();
            var bases = new List<string> { "Node" };
            bases.AddRange(implemented);
            text.Append($"internal partial class {node.Name} : {string.Join(", ", bases)}\n{{\n");

            var deferred = new List<string>();
            var emittedFields = new List<FieldDefinition>();
            foreach (var field in node.EffectiveFields)
            {
                var mapped = context.MapType(field.GoType);
                if (mapped is null)
                {
                    deferred.Add($"{PascalMember(field.Name)} ({field.GoType})");
                    continue;
                }

                emittedFields.Add(field);
                AppendConcreteProperty(text, mapped, PascalMember(field.Name), mapped == "AtomicUInt32");
            }

            if (deferred.Count > 0)
            {
                if (emittedFields.Count > 0)
                {
                    text.Append('\n');
                }

                text.Append($"    // Deferred fields requiring unported Go types: {string.Join(", ", deferred)}.\n");
            }

            if (node.DelegatedChildren is not null)
            {
                if (node.DelegatedChildren != "forEachChild_JSDocParameterOrPropertyTag")
                {
                    throw new GeneratorException(
                        $"Node '{node.Name}' uses unsupported hand-written child traversal '{node.DelegatedChildren}'.");
                }

                if (emittedFields.Count > 0 || deferred.Count > 0)
                {
                    text.Append('\n');
                }

                AppendJSDocParameterOrPropertyTagTraversal(text);
            }
            else if (node.Children.Count > 0)
            {
                if (emittedFields.Count > 0 || deferred.Count > 0)
                {
                    text.Append('\n');
                }

                AppendForEachChild(text, context, node);
            }

            if (node.VisitEachChild is not null)
            {
                if (emittedFields.Count > 0
                    || deferred.Count > 0
                    || node.Children.Count > 0
                    || node.DelegatedChildren is not null)
                {
                    text.Append('\n');
                }

                AppendVisitEachChild(text, node);
            }

            if (emittedFields.Count > 0
                || deferred.Count > 0
                || node.Children.Count > 0
                || node.DelegatedChildren is not null)
            {
                text.Append('\n');
            }

            AppendClone(text, context, node);

            text.Append("}\n");
        }

        return text.ToString();
    }

    private static string RenderFactory(EmitContext context, List<NodeDefinition> nodes, string batch)
    {
        var text = new StringBuilder();
        AppendHeader(text, "NodeFactory constructors and Token dispatch", batch);
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        text.Append("internal sealed partial class NodeFactory\n{\n");
        var emittedMethods = new HashSet<string>(StringComparer.Ordinal);
        var first = true;
        foreach (var node in nodes)
        {
            foreach (var constructor in node.Constructors)
            {
                if (!emittedMethods.Add(constructor.Name))
                {
                    throw new GeneratorException($"Duplicate generated factory method '{constructor.Name}'.");
                }

                if (!first)
                {
                    text.Append('\n');
                }

                first = false;
                if (constructor.Name == "NewToken")
                {
                    AppendNewToken(text, context, node, constructor);
                }
                else
                {
                    AppendConstructor(text, context, node, constructor);
                }
            }

            foreach (var updater in node.Updaters)
            {
                if (!first)
                {
                    text.Append('\n');
                }

                first = false;
                AppendUpdater(text, context, node, updater);
                if (!emittedMethods.Add(updater))
                {
                    throw new GeneratorException($"Duplicate generated factory method '{updater}'.");
                }
            }
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string RenderGuards(EmitContext context, List<NodeDefinition> nodes, string batch)
    {
        var text = new StringBuilder();
        AppendHeader(text, "AST node guards", batch);
        text.Append("namespace TypeScriptCS.Ast;\n\n");
        text.Append("internal static partial class Ast\n{\n");
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var first = true;
        foreach (var node in nodes)
        {
            foreach (var guard in node.Guards)
            {
                if (!emitted.Add(guard.Name))
                {
                    throw new GeneratorException($"Duplicate generated guard '{guard.Name}'.");
                }

                if (guard.Kinds.Count == 0)
                {
                    throw new GeneratorException($"Guard '{guard.Name}' has no kinds.");
                }

                if (!first)
                {
                    text.Append('\n');
                }

                first = false;
                text.Append($"    internal static bool {guard.Name}(Node node)\n    {{\n");
                if (guard.Kinds.Count == 1)
                {
                    text.Append($"        return node.Kind == {KindMember(guard.Kinds[0])};\n");
                }
                else
                {
                    text.Append("        switch (node.Kind)\n        {\n");
                    foreach (var kind in guard.Kinds)
                    {
                        text.Append($"            case {KindMember(kind)}:\n");
                    }

                    text.Append("                return true;\n            default:\n                return false;\n        }\n");
                }

                text.Append("    }\n");
            }
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static void AppendNewToken(
        StringBuilder text,
        EmitContext context,
        NodeDefinition node,
        ConstructorDefinition constructor)
    {
        if (constructor.Parameters.Count != 1
            || context.MapType(constructor.Parameters[0].GoType) != "Kind")
        {
            throw new GeneratorException("NewToken must accept exactly one Kind parameter.");
        }

        if (constructor.Dispatch.Count == 0 || constructor.DefaultNode is null)
        {
            throw new GeneratorException("NewToken dispatch metadata is incomplete.");
        }

        foreach (var target in constructor.Dispatch.Select(item => item.Node).Append(constructor.DefaultNode).Distinct())
        {
            if (!context.Schema.Nodes.Any(candidate => candidate.Name == target && context.IsEmittedBatchCandidate(target)))
            {
                throw new GeneratorException($"NewToken target '{target}' is outside the generated batch.");
            }
        }

        text.Append("    public Node NewToken(Kind kind)\n    {\n");
        text.Append("        if (!Ast.IsTokenKind(kind))\n        {\n");
        text.Append("            throw new ArgumentOutOfRangeException(nameof(kind), \"Invalid token kind\");\n");
        text.Append("        }\n\n        switch (kind)\n        {\n");
        foreach (var dispatch in constructor.Dispatch)
        {
            foreach (var kind in dispatch.Kinds)
            {
                text.Append($"            case {KindMember(kind)}:\n");
            }

            text.Append($"                return NewNode(kind, new {dispatch.Node}());\n");
        }

        text.Append($"            default:\n                return NewNode(kind, new {constructor.DefaultNode}());\n");
        text.Append("        }\n    }\n");
    }

    private static void AppendConstructor(
        StringBuilder text,
        EmitContext context,
        NodeDefinition node,
        ConstructorDefinition constructor)
    {
        var parameterMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var parameters = new List<string>();
        foreach (var parameter in constructor.Parameters)
        {
            var mappedType = context.MapType(parameter.GoType);
            if (mappedType is null)
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} uses unsupported parameter type '{parameter.GoType}'.");
            }

            var csharpName = EscapeIdentifier(parameter.Name);
            if (!parameterMap.TryAdd(parameter.Name, csharpName))
            {
                throw new GeneratorException($"Duplicate parameter '{parameter.Name}' in {constructor.Name}.");
            }

            parameters.Add($"{mappedType} {csharpName}");
        }

        text.Append($"    public Node {constructor.Name}({string.Join(", ", parameters)})\n    {{\n");
        string? runtimeKindName = null;
        if (constructor.Kinds.Count != 1)
        {
            var kindParameter = constructor.Parameters.FirstOrDefault(parameter =>
                parameter.GoType == "Kind" || parameter.GoType.EndsWith("SyntaxKind", StringComparison.Ordinal));
            if (kindParameter is null)
            {
                throw new GeneratorException($"Multi-kind constructor {constructor.Name} has no kind parameter.");
            }

            var kindName = parameterMap[kindParameter.Name];
            runtimeKindName = kindName;
            string predicate;
            if (node.Name == "KeywordExpression")
            {
                predicate = $"Ast.IsKeywordExpressionKind({kindName})";
            }
            else if (node.Name == "KeywordTypeNode")
            {
                predicate = $"Ast.IsKeywordTypeKind({kindName})";
            }
            else
            {
                predicate = $"({string.Join(" || ", constructor.Kinds.Select(kind => $"{kindName} == {KindMember(kind)}"))})";
            }

            text.Append($"        if (!{predicate})\n        {{\n");
            text.Append(
                $"            throw new ArgumentOutOfRangeException(nameof({kindName}), \"Invalid node kind for {node.Name}\");\n");
            text.Append("        }\n\n");
        }

        foreach (var defaultToken in constructor.DefaultTokens)
        {
            if (!parameterMap.TryGetValue(defaultToken.Parameter, out var parameter))
            {
                throw new GeneratorException(
                    $"Default token parameter '{defaultToken.Parameter}' was not found in {constructor.Name}.");
            }

            text.Append($"        if ({parameter} is null)\n        {{\n");
            text.Append($"            {parameter} = NewToken({KindMember(defaultToken.Kind)});\n");
            text.Append("        }\n\n");
        }

        text.Append($"        var data = new {node.Name}();\n");
        var effectiveFields = node.EffectiveFields.Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var assignment in constructor.Assignments)
        {
            if (assignment.Field != "Flags" && !effectiveFields.Contains(assignment.Field))
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} assigns unknown field '{assignment.Field}' on {node.Name}.");
            }

            var expression = MapAssignmentExpression(assignment.Expression, parameterMap);
            text.Append($"        data.{PascalMember(assignment.Field)} = {expression};\n");
        }

        if (constructor.IncrementsTextCount)
        {
            if (constructor.Assignments.Count > 0)
            {
                text.Append('\n');
            }

            text.Append("        IncrementTextCount();\n");
        }

        if (constructor.Assignments.Count > 0 || constructor.IncrementsTextCount)
        {
            text.Append('\n');
        }

        var allocatedKind = runtimeKindName ?? KindMember(constructor.Kinds[0]);
        if (constructor.PostNodeMutations.Count == 0)
        {
            text.Append($"        return NewNode({allocatedKind}, data);\n    }}\n");
            return;
        }

        text.Append($"        var node = NewNode({allocatedKind}, data);\n");
        foreach (var mutation in constructor.PostNodeMutations)
        {
            if (mutation.Field != "Flags")
            {
                throw new GeneratorException(
                    $"Unsupported post-construction field '{mutation.Field}' in {constructor.Name}.");
            }

            var expression = MapAssignmentExpression(mutation.Expression, parameterMap);
            text.Append($"        node.{PascalMember(mutation.Field)} {mutation.Operator} {expression};\n");
        }

        text.Append("        return node;\n    }\n");
    }

    private static string MapAssignmentExpression(
        string expression,
        Dictionary<string, string> parameterMap)
    {
        var value = expression.Trim();
        if (parameterMap.TryGetValue(value, out var direct))
        {
            return direct;
        }

        var masked = Regex.Match(
            value,
            @"^(\w+)\s*&\s*((?:TokenFlags|NodeFlags)[A-Za-z0-9_]+)$",
            RegexOptions.CultureInvariant);
        if (masked.Success && parameterMap.TryGetValue(masked.Groups[1].Value, out var parameter))
        {
            var flagMember = masked.Groups[2].Value;
            var prefix = flagMember.StartsWith("TokenFlags", StringComparison.Ordinal) ? "TokenFlags" : "NodeFlags";
            return $"{parameter} & {prefix}.{flagMember[prefix.Length..]}";
        }

        throw new GeneratorException($"Unsupported constructor assignment expression '{expression}'.");
    }

    private static void AppendUpdater(
        StringBuilder text,
        EmitContext context,
        NodeDefinition node,
        string updaterName)
    {
        var analyses = node.Constructors
            .Select(constructor => AnalyzeConstructor(context, node, constructor))
            .ToList();
        if (analyses.Count == 0)
        {
            throw new GeneratorException($"Updater {updaterName} has no constructor on {node.Name}.");
        }

        var primary = analyses[0];
        var updaterBindings = primary.Parameters.Where(binding => !binding.IsRuntimeKind).ToList();
        if (updaterBindings.Count == 0)
        {
            throw new GeneratorException($"Updater {updaterName} has no mutable constructor parameters.");
        }

        foreach (var analysis in analyses.Skip(1))
        {
            if (analysis.Constructor.Kinds.Count != 1 || primary.Constructor.Kinds.Count != 1)
            {
                throw new GeneratorException($"Variant updater {updaterName} must map each constructor to one Kind.");
            }

            var otherBindings = analysis.Parameters.Where(binding => !binding.IsRuntimeKind).ToList();
            if (!MatchesBindings(updaterBindings, otherBindings))
            {
                throw new GeneratorException($"Variant updater {updaterName} has mismatched constructor parameters.");
            }
        }

        string parameters = updaterBindings.Count == 0
            ? string.Empty
            : ", " + string.Join(
                ", ",
                updaterBindings.Select(binding => $"{binding.MappedType} {binding.CSharpName}"));
        text.Append($"    public Node {updaterName}({node.Name} node{parameters})\n    {{\n");
        string comparisons = string.Join(
            " || ",
            updaterBindings.Select(binding => BuildUpdateComparison(node, binding)));
        text.Append($"        if ({comparisons})\n        {{\n");
        if (analyses.Count == 1)
        {
            var arguments = BuildUpdateArguments(primary, updaterBindings);
            text.Append(
                $"            return UpdateNode({primary.Constructor.Name}({arguments}), node, Hooks);\n");
        }
        else
        {
            text.Append("            switch (node.Kind)\n            {\n");
            foreach (var analysis in analyses)
            {
                var arguments = BuildUpdateArguments(analysis, updaterBindings);
                text.Append($"                case {KindMember(analysis.Constructor.Kinds[0])}:\n");
                text.Append(
                    $"                    return UpdateNode({analysis.Constructor.Name}({arguments}), node, Hooks);\n");
            }

            text.Append("                default:\n");
            text.Append(
                $"                    throw new InvalidOperationException(\"unexpected kind in {updaterName}: \" + node.KindString());\n");
            text.Append("            }\n");
        }

        text.Append("        }\n\n        return node.AsNode();\n    }\n");
    }

    private static void AppendClone(StringBuilder text, EmitContext context, NodeDefinition node)
    {
        var analyses = node.Constructors
            .Select(constructor => AnalyzeConstructor(context, node, constructor))
            .ToList();
        if (analyses.Count == 0)
        {
            throw new GeneratorException($"Clone has no constructor on {node.Name}.");
        }

        text.Append("    public override Node? Clone(NodeFactoryCoercible f)\n    {\n");
        if (analyses.Count == 1)
        {
            var arguments = BuildCloneArguments(analyses[0]);
            text.Append(
                $"        return NodeFactory.CloneNode(f.AsNodeFactory().{analyses[0].Constructor.Name}({arguments}), this, f.AsNodeFactory().Hooks);\n");
        }
        else
        {
            foreach (var analysis in analyses)
            {
                if (analysis.Constructor.Kinds.Count != 1)
                {
                    throw new GeneratorException($"Variant clone on {node.Name} must map each constructor to one Kind.");
                }
            }

            text.Append("        switch (Kind)\n        {\n");
            foreach (var analysis in analyses)
            {
                var arguments = BuildCloneArguments(analysis);
                text.Append($"            case {KindMember(analysis.Constructor.Kinds[0])}:\n");
                text.Append(
                    $"                return NodeFactory.CloneNode(f.AsNodeFactory().{analysis.Constructor.Name}({arguments}), this, f.AsNodeFactory().Hooks);\n");
            }

            text.Append("            default:\n");
            text.Append(
                $"                throw new InvalidOperationException(\"unexpected kind in {node.Name}.Clone: \" + KindString());\n");
            text.Append("        }\n");
        }

        text.Append("    }\n");
    }

    private static ConstructorAnalysis AnalyzeConstructor(
        EmitContext context,
        NodeDefinition node,
        ConstructorDefinition constructor)
    {
        var parameterNames = constructor.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
        ParameterDefinition? runtimeKindParameter = null;
        if (constructor.Kinds.Count > 1)
        {
            runtimeKindParameter = constructor.Parameters.FirstOrDefault(parameter => parameter.Name == "kind");
            if (runtimeKindParameter is null)
            {
                throw new GeneratorException($"Multi-kind constructor {constructor.Name} on {node.Name} has no kind parameter.");
            }
        }

        var fieldsByParameter = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var assignment in constructor.Assignments)
        {
            var source = LeadingIdentifier(assignment.Expression);
            if (source is null || !parameterNames.Contains(source))
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} assignment '{assignment.Expression}' has no parameter source.");
            }

            if (!fieldsByParameter.TryAdd(source, assignment.Field)
                && fieldsByParameter[source] != assignment.Field)
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} maps parameter '{source}' to multiple fields.");
            }
        }

        foreach (var mutation in constructor.PostNodeMutations)
        {
            var source = LeadingIdentifier(mutation.Expression);
            if (source is null || !parameterNames.Contains(source))
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} mutation '{mutation.Expression}' has no parameter source.");
            }

            if (!fieldsByParameter.TryAdd(source, mutation.Field)
                && fieldsByParameter[source] != mutation.Field)
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} maps parameter '{source}' to multiple fields.");
            }
        }

        var bindings = new List<ParameterBinding>();
        foreach (var parameter in constructor.Parameters)
        {
            string mappedType = context.MapType(parameter.GoType)
                ?? throw new GeneratorException(
                    $"Constructor {constructor.Name} uses unsupported parameter type '{parameter.GoType}'.");
            bool isRuntimeKind = ReferenceEquals(parameter, runtimeKindParameter);
            string? fieldName = null;
            if (!isRuntimeKind && !fieldsByParameter.TryGetValue(parameter.Name, out fieldName))
            {
                throw new GeneratorException(
                    $"Constructor {constructor.Name} parameter '{parameter.Name}' is not mapped to a field.");
            }

            bindings.Add(new ParameterBinding(
                parameter,
                EscapeIdentifier(parameter.Name),
                mappedType,
                fieldName,
                isRuntimeKind));
        }

        return new ConstructorAnalysis(constructor, bindings);
    }

    private static bool MatchesBindings(List<ParameterBinding> left, List<ParameterBinding> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (left[index].Parameter.Name != right[index].Parameter.Name
                || left[index].Parameter.GoType != right[index].Parameter.GoType
                || left[index].FieldName != right[index].FieldName
                || left[index].IsRuntimeKind != right[index].IsRuntimeKind)
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildUpdateComparison(NodeDefinition node, ParameterBinding binding)
    {
        string field = $"node.{PascalMember(binding.FieldName!)}";
        string goType = binding.Parameter.GoType;
        if (goType == "any")
        {
            return $"!Equals({binding.CSharpName}, {field})";
        }

        if (goType.StartsWith("[]", StringComparison.Ordinal))
        {
            return $"!SameSlice({binding.CSharpName}, {field})";
        }

        if (binding.MappedType.EndsWith("?", StringComparison.Ordinal) && goType != "string")
        {
            return $"!ReferenceEquals({binding.CSharpName}, {field})";
        }

        return $"{binding.CSharpName} != {field}";
    }

    private static string BuildUpdateArguments(
        ConstructorAnalysis analysis,
        List<ParameterBinding> updaterBindings)
    {
        var byName = updaterBindings.ToDictionary(binding => binding.Parameter.Name, StringComparer.Ordinal);
        return string.Join(
            ", ",
            analysis.Parameters.Select(binding =>
            {
                if (binding.IsRuntimeKind)
                {
                    return "node.Kind";
                }

                if (!byName.TryGetValue(binding.Parameter.Name, out var updater))
                {
                    throw new GeneratorException(
                        $"Updater parameter '{binding.Parameter.Name}' is missing for {analysis.Constructor.Name}.");
                }

                return updater.CSharpName;
            }));
    }

    private static string BuildCloneArguments(ConstructorAnalysis analysis)
    {
        return string.Join(
            ", ",
            analysis.Parameters.Select(binding =>
                binding.IsRuntimeKind ? "Kind" : PascalMember(binding.FieldName!)));
    }

    private static string? LeadingIdentifier(string expression)
    {
        var match = Regex.Match(expression, @"^(\w+)", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static void AppendForEachChild(StringBuilder text, EmitContext context, NodeDefinition node)
    {
        text.Append("    public override bool ForEachChild(Visitor visitor)\n    {\n");
        foreach (var child in node.Children)
        {
            if (!child.Expression.StartsWith("node.", StringComparison.Ordinal))
            {
                throw new GeneratorException(
                    $"Unsupported child expression '{child.Expression}' on {node.Name}.");
            }

            var fieldName = child.Expression["node.".Length..];
            var field = node.EffectiveFields.FirstOrDefault(candidate => candidate.Name == fieldName);
            if (field is null)
            {
                throw new GeneratorException($"Child field '{fieldName}' was not found on {node.Name}.");
            }

            var mapped = context.MapType(field.GoType);
            if (mapped is null)
            {
                throw new GeneratorException(
                    $"Child field '{fieldName}' on {node.Name} has deferred type '{field.GoType}'.");
            }

            var property = PascalMember(fieldName);
            switch (child.Visitor)
            {
                case "visit":
                    text.Append($"        if ({property} is not null && visitor({property}))\n        {{\n");
                    text.Append("            return true;\n        }\n");
                    break;
                case "visitNodeList" or "visitModifiers":
                    text.Append($"        var {LowerFirst(property)}Nodes = {property}?.Nodes;\n");
                    text.Append($"        if ({LowerFirst(property)}Nodes is not null)\n        {{\n");
                    text.Append($"            foreach (var child in {LowerFirst(property)}Nodes)\n            {{\n");
                    text.Append("                if (child is not null && visitor(child))\n                {\n");
                    text.Append("                    return true;\n                }\n            }\n        }\n");
                    break;
                case "visitNodes":
                    text.Append($"        if ({property} is not null)\n        {{\n");
                    text.Append($"            foreach (var child in {property})\n            {{\n");
                    text.Append("                if (child is not null && visitor(child))\n                {\n");
                    text.Append("                    return true;\n                }\n            }\n        }\n");
                    break;
                default:
                    throw new GeneratorException(
                        $"Unsupported child visitor '{child.Visitor}' on {node.Name}.");
            }
        }

        text.Append("\n        return false;\n    }\n");
    }

    private static void AppendJSDocParameterOrPropertyTagTraversal(StringBuilder text)
    {
        text.Append("    public override bool ForEachChild(Visitor visitor)\n    {\n");
        text.Append("        if (TagName is not null && visitor(TagName))\n        {\n");
        text.Append("            return true;\n        }\n");
        text.Append("        if (IsNameFirst)\n        {\n");
        text.Append("            if (Name is not null && visitor(Name))\n            {\n");
        text.Append("                return true;\n            }\n");
        text.Append("            if (TypeExpression is not null && visitor(TypeExpression))\n            {\n");
        text.Append("                return true;\n            }\n        }\n");
        text.Append("        else\n        {\n");
        text.Append("            if (TypeExpression is not null && visitor(TypeExpression))\n            {\n");
        text.Append("                return true;\n            }\n");
        text.Append("            if (Name is not null && visitor(Name))\n            {\n");
        text.Append("                return true;\n            }\n        }\n");
        text.Append("        var commentNodes = Comment?.Nodes;\n");
        text.Append("        if (commentNodes is not null)\n        {\n");
        text.Append("            foreach (var child in commentNodes)\n            {\n");
        text.Append("                if (child is not null && visitor(child))\n                {\n");
        text.Append("                    return true;\n                }\n            }\n        }\n");
        text.Append("\n        return false;\n    }\n");
    }

    private static void AppendVisitEachChild(StringBuilder text, NodeDefinition node)
    {
        var visit = node.VisitEachChild
            ?? throw new GeneratorException($"Node {node.Name} has no VisitEachChild metadata.");
        text.Append("    public override Node? VisitEachChild(NodeVisitor v)\n    {\n");
        switch (visit.Kind)
        {
            case "updater":
            {
                var arguments = new List<string> { "this" };
                arguments.AddRange(visit.Arguments.Select(TranslateVisitArgument));
                text.Append(
                    $"        return v.Factory.{visit.Updater}({string.Join(", ", arguments)});\n");
                break;
            }
            case "array-map":
            {
                if (visit.Arguments.Count == 0 || visit.Arguments[0] != "$mapped")
                {
                    throw new GeneratorException($"Array VisitEachChild metadata on {node.Name} is invalid.");
                }

                var arguments = new List<string>
                {
                    "this",
                    $"NodeVisitor.VisitRequiredNodeArray({PascalMember(visit.ArrayField!)}, v)",
                };
                arguments.AddRange(visit.Arguments.Skip(1).Select(TranslateVisitArgument));
                text.Append(
                    $"        return v.Factory.{visit.Updater}({string.Join(", ", arguments)});\n");
                break;
            }
            case "delegate" when visit.Delegate == "visitEachChild_JSDocParameterOrPropertyTag":
                AppendJSDocParameterVisitEachChild(text);
                break;
            default:
                throw new GeneratorException(
                    $"Unsupported VisitEachChild metadata on {node.Name}: {visit.Kind}/{visit.Delegate}.");
        }

        text.Append("    }\n");
    }

    private static void AppendJSDocParameterVisitEachChild(StringBuilder text)
    {
        text.Append("        var tagName = v.VisitNodeWithHooks(TagName);\n");
        text.Append("        Node? name;\n");
        text.Append("        Node? typeExpression;\n");
        text.Append("        if (IsNameFirst)\n        {\n");
        text.Append("            name = v.VisitNodeWithHooks(Name);\n");
        text.Append("            typeExpression = v.VisitNodeWithHooks(TypeExpression);\n");
        text.Append("        }\n        else\n        {\n");
        text.Append("            typeExpression = v.VisitNodeWithHooks(TypeExpression);\n");
        text.Append("            name = v.VisitNodeWithHooks(Name);\n");
        text.Append("        }\n\n");
        text.Append("        return v.Factory.UpdateJSDocParameterOrPropertyTag(\n");
        text.Append("            this,\n");
        text.Append("            NodeVisitor.RequiredChild(TagName, tagName),\n");
        text.Append("            NodeVisitor.RequiredChild(Name, name),\n");
        text.Append("            IsBracketed,\n");
        text.Append("            typeExpression,\n");
        text.Append("            IsNameFirst,\n");
        text.Append("            v.VisitNodesWithHooks(Comment));\n");
    }

    private static string TranslateVisitArgument(string expression)
    {
        var required = Regex.Match(
            expression,
            @"^requiredChild\(node\.(\w+),\s*v\.(\w+)\(node\.(\w+)\)\)$",
            RegexOptions.CultureInvariant);
        if (required.Success)
        {
            if (required.Groups[1].Value != required.Groups[3].Value)
            {
                throw new GeneratorException($"Mismatched requiredChild fields in '{expression}'.");
            }

            string field = PascalMember(required.Groups[1].Value);
            return $"NodeVisitor.RequiredChild({field}, v.{VisitMethod(required.Groups[2].Value)}({field}))";
        }

        var visited = Regex.Match(
            expression,
            @"^v\.(\w+)\(node\.(\w+)\)$",
            RegexOptions.CultureInvariant);
        if (visited.Success)
        {
            return $"v.{VisitMethod(visited.Groups[1].Value)}({PascalMember(visited.Groups[2].Value)})";
        }

        var fieldOnly = Regex.Match(expression, @"^node\.(\w+)$", RegexOptions.CultureInvariant);
        if (fieldOnly.Success)
        {
            return PascalMember(fieldOnly.Groups[1].Value);
        }

        throw new GeneratorException($"Unsupported VisitEachChild argument '{expression}'.");
    }

    private static string VisitMethod(string goMethod) => goMethod switch
    {
        "visitNode" => "VisitNodeWithHooks",
        "visitEmbeddedStatement" => "VisitEmbeddedStatementWithHooks",
        "visitIterationBody" => "VisitIterationBodyWithHooks",
        "visitFunctionBody" => "VisitFunctionBodyWithHooks",
        "visitToken" => "VisitTokenWithHooks",
        "visitNodes" => "VisitNodesWithHooks",
        "visitModifiers" => "VisitModifiersWithHooks",
        "visitParameters" => "VisitParametersWithHooks",
        "visitTopLevelStatements" => "VisitTopLevelStatementsWithHooks",
        _ => throw new GeneratorException($"Unsupported VisitEachChild visitor method '{goMethod}'."),
    };

    private static HashSet<string> CollectRequiredBases(EmitContext context, List<NodeDefinition> nodes)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(nodes.SelectMany(node => node.Embeds));
        var baseMap = context.Schema.BaseStructures.ToDictionary(item => item.Name, StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (name == "NodeBase" || !result.Add(name))
            {
                continue;
            }

            if (!baseMap.TryGetValue(name, out var definition))
            {
                throw new GeneratorException($"Unknown base structure '{name}'.");
            }

            foreach (var embed in definition.Embeds)
            {
                queue.Enqueue(embed);
            }
        }

        return result;
    }

    private static void AppendInterfaceProperty(
        StringBuilder text,
        string type,
        string name,
        bool getOnly)
    {
        text.Append(getOnly
            ? $"    {type} {name} {{ get; }}\n"
            : $"    {type} {name} {{ get; set; }}\n");
    }

    private static void AppendConcreteProperty(
        StringBuilder text,
        string type,
        string name,
        bool atomic)
    {
        if (atomic)
        {
            text.Append($"    public {type} {name} {{ get; }} = new();\n");
        }
        else if (type == "string")
        {
            text.Append($"    public {type} {name} {{ get; set; }} = \"\";\n");
        }
        else
        {
            text.Append($"    public {type} {name} {{ get; set; }}\n");
        }
    }

    private static void AppendHeader(StringBuilder text, string description, string batch)
    {
        text.Append("// <auto-generated />\n");
        text.Append("// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.\n");
        text.Append("// Upstream files: internal/ast/ast.go and internal/ast/ast_generated.go.\n");
        text.Append($"// Apache-2.0 modifications: generated C# {description} for TypeScriptCS.\n");
        text.Append($"// Generated by generators/Ast (batch: {batch}). DO NOT EDIT.\n\n");
        text.Append("#nullable enable\n\n");
    }

    private static string InterfaceName(string baseName) => "I" + baseName;

    private static string PascalMember(string goName) =>
        goName.Length == 0 ? goName : char.ToUpperInvariant(goName[0]) + goName[1..];

    private static string LowerFirst(string value) =>
        value.Length == 0 ? value : char.ToLowerInvariant(value[0]) + value[1..];

    private static string EscapeIdentifier(string name) => CSharpKeywords.Contains(name) ? "@" + name : name;

    private static string KindMember(string goKind)
    {
        const string prefix = "Kind";
        if (!goKind.StartsWith(prefix, StringComparison.Ordinal) || goKind.Length == prefix.Length)
        {
            throw new GeneratorException($"Invalid Go Kind name '{goKind}'.");
        }

        return "Kind." + goKind[prefix.Length..];
    }

    private sealed record ParameterBinding(
        ParameterDefinition Parameter,
        string CSharpName,
        string MappedType,
        string? FieldName,
        bool IsRuntimeKind);

    private sealed record ConstructorAnalysis(
        ConstructorDefinition Constructor,
        List<ParameterBinding> Parameters);

    private sealed class EmitContext
    {
        private readonly HashSet<string> _listAliases;
        private readonly HashSet<string> _selectedNodeNames;

        public EmitContext(AstSchema schema, HashSet<string> selectedNodeNames)
        {
            Schema = schema;
            _listAliases = schema.ListAliases.Select(alias => alias.Name).ToHashSet(StringComparer.Ordinal);
            _listAliases.Add("NodeList");
            _selectedNodeNames = selectedNodeNames;
        }

        public AstSchema Schema { get; }

        public bool IsEmittedBatchCandidate(string nodeName) => _selectedNodeNames.Contains(nodeName);

        public string? MapType(string goType)
        {
            switch (goType)
            {
                case "string":
                    return "string";
                case "bool":
                    return "bool";
                case "int" or "int32":
                    return "int";
                case "Kind":
                case "NodeFlags":
                case "TokenFlags":
                case "ModifierFlags":
                    return goType;
                case "ImportPhaseModifierSyntaxKind":
                    return "Kind";
                case "any":
                    return "object?";
                case "atomic.Uint32":
                    return "AtomicUInt32";
                case "[]string":
                    return "string[]?";
                case "[]*Node":
                    return "Node[]?";
                case "*FlowNode" or "*Symbol" or "SymbolTable":
                    return null;
            }

            if (goType.EndsWith("SyntaxKind", StringComparison.Ordinal))
            {
                return "Kind";
            }

            if (goType.StartsWith("*", StringComparison.Ordinal))
            {
                var inner = goType[1..];
                if (inner == "ModifierList")
                {
                    return "ModifierList?";
                }

                if (_listAliases.Contains(inner))
                {
                    return "NodeList?";
                }

                return "Node?";
            }

            throw new GeneratorException($"No C# type mapping for Go type '{goType}'.");
        }
    }
}
