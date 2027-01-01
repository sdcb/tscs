// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/parser/references.go
// and .reference/TypeScript/tsc/internal/ast/utilities.go.
// Rebuilds the source-file module-specifier list used by program loading,
// including ambient-module filtering and literal type-space imports.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>
/// Collects source-file imports in the exact order expected by the upstream
/// parser's collectExternalModuleReferences pass.
/// </summary>
internal static class ProgramGraphImports
{
    /// <summary>
    /// Rebuilds <see cref="SourceFile.Imports"/> after parsing without replacing
    /// the parsed tree or diagnostics.
    /// </summary>
    internal static void Rebuild(SourceFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var imports = new List<Node>();

        if (file.Statements?.Nodes is { } statements)
        {
            foreach (Node statement in statements)
            {
                CollectModuleReferences(file, statement, inAmbientModule: false, imports);
            }
        }

        if ((file.Flags & NodeFlags.PossiblyContainsDynamicImport) != 0 ||
            AstApi.IsSourceFileJS(file))
        {
            bool isJavaScriptFile = AstApi.IsSourceFileJS(file);
            VisitDynamicImportOrRequireCalls(file, isJavaScriptFile, imports);
        }

        file.Imports = imports.Count == 0 ? null : imports.ToArray();
    }

    private static void CollectModuleReferences(
        SourceFile file,
        Node node,
        bool inAmbientModule,
        List<Node> imports)
    {
        if (AstApi.IsAnyImportOrReExport(node))
        {
            Node? moduleNameExpression = AstApi.GetExternalModuleName(node);
            if (moduleNameExpression is StringLiteral stringLiteral)
            {
                string moduleName = stringLiteral.Text;
                if (moduleName.Length != 0 &&
                    (!inAmbientModule || !TsPathApi.IsExternalModuleNameRelative(moduleName)))
                {
                    imports.Add(stringLiteral);
                }
            }

            return;
        }

        if (node is not ModuleDeclaration moduleDeclaration ||
            !AstApi.IsAmbientModule(node) ||
            !(inAmbientModule ||
              AstApi.HasSyntacticModifier(node, ModifierFlags.Ambient) ||
              file.IsDeclarationFile))
        {
            return;
        }

        string nameText = moduleDeclaration.Name switch
        {
            Identifier identifier => identifier.Text,
            StringLiteral stringLiteral => stringLiteral.Text,
            _ => string.Empty,
        };
        if (AstApi.IsExternalModule(file) ||
            (inAmbientModule && !TsPathApi.IsExternalModuleNameRelative(nameText)))
        {
            return;
        }

        if (inAmbientModule || moduleDeclaration.Body is not ModuleBlock moduleBlock)
        {
            return;
        }

        if (moduleBlock.Statements?.Nodes is { } statements)
        {
            foreach (Node statement in statements)
            {
                CollectModuleReferences(file, statement, inAmbientModule: true, imports);
            }
        }
    }

    private static void VisitDynamicImportOrRequireCalls(
        Node node,
        bool isJavaScriptFile,
        List<Node> imports)
    {
        if (isJavaScriptFile && AstApi.IsRequireCall(node, true))
        {
            Node[]? arguments = ((CallExpression)node).Arguments?.Nodes;
            if (arguments is { Length: 1 } && IsStringLiteralLike(arguments[0]))
            {
                imports.Add(arguments[0]);
            }
        }
        else if (node is CallExpression call &&
                 call.Expression?.Kind == Kind.ImportKeyword &&
                 call.Arguments?.Nodes is { Length: > 0 } arguments &&
                 IsStringLiteralLike(arguments[0]))
        {
            imports.Add(arguments[0]);
        }
        else if (node is ImportTypeNode
                 {
                     Argument: LiteralTypeNode { Literal: StringLiteral stringLiteral },
                 })
        {
            imports.Add(stringLiteral);
        }

        node.ForEachChild(child =>
        {
            VisitDynamicImportOrRequireCalls(child, isJavaScriptFile, imports);
            return false;
        });
    }

    private static bool IsStringLiteralLike(Node node)
    {
        return node.Kind is Kind.StringLiteral or Kind.NoSubstitutionTemplateLiteral;
    }
}
