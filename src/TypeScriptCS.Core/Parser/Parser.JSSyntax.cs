// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go and .reference/TypeScript/tsc/internal/ast/utilities.go.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: ported JavaScript-file syntax diagnostics and decorator placement checks
// to the shared parser diagnostics storage and upstream source-file attachment path.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

[assembly: InternalsVisibleTo("JSSyntaxVerifier")]

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Reports diagnostics for TypeScript-only syntax encountered in a JavaScript file.
    /// </summary>
    /// <param name="node">The finished node to inspect.</param>
    /// <returns>The same node instance supplied in <paramref name="node"/>.</returns>
    internal Node CheckJSSyntax(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        switch (node.Kind)
        {
            case Kind.Parameter:
            case Kind.PropertyDeclaration:
            case Kind.MethodDeclaration:
                Node? questionToken = NodeAccessors.QuestionToken(node);
                if (questionToken is not null
                    && (questionToken.Flags & NodeFlags.Reparsed) == 0
                    && questionToken.Kind == Kind.QuestionToken)
                {
                    JSErrorAtRange(
                        questionToken.Loc,
                        DiagnosticMessages.The0ModifierCanOnlyBeUsedInTypeScriptFiles,
                        "?");
                }

                goto case Kind.MethodSignature;
            case Kind.MethodSignature:
            case Kind.Constructor:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionExpression:
            case Kind.FunctionDeclaration:
            case Kind.ArrowFunction:
            case Kind.VariableDeclaration:
            case Kind.IndexSignature:
                if (AstHelpers.IsFunctionLikeKind(node.Kind) && NodeAccessors.Body(node) is null)
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.SignatureDeclarationsCanOnlyBeUsedInTypeScriptFiles);
                }
                else if (NodeAccessors.Type(node) is Node typeNode
                    && (typeNode.Flags & NodeFlags.Reparsed) == 0)
                {
                    JSErrorAtRange(
                        typeNode.Loc,
                        DiagnosticMessages.TypeAnnotationsCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.ImportDeclaration:
                if (NodeAccessors.ImportClause(node) is Node importClause
                    && NodeAccessors.IsTypeOnly(importClause))
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                        "import type");
                }

                break;
            case Kind.ExportDeclaration:
                if (NodeAccessors.IsTypeOnly(node))
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                        "export type");
                }

                break;
            case Kind.ImportSpecifier:
                if (NodeAccessors.IsTypeOnly(node))
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                        "import...type");
                }

                break;
            case Kind.ExportSpecifier:
                if (NodeAccessors.IsTypeOnly(node))
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                        "export...type");
                }

                break;
            case Kind.ImportEqualsDeclaration:
                JSErrorAtRange(node.Loc, DiagnosticMessages.XImportCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.ExportAssignment:
                if (NodeCasts.AsExportAssignment(node).IsExportEquals)
                {
                    JSErrorAtRange(node.Loc, DiagnosticMessages.XExportCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.HeritageClause:
                if (NodeCasts.AsHeritageClause(node).Token == Kind.ImplementsKeyword)
                {
                    JSErrorAtRange(
                        node.Loc,
                        DiagnosticMessages.XImplementsClausesCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.InterfaceDeclaration:
                JSErrorAtRange(
                    GetRequiredName(node).Loc,
                    DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                    "interface");
                break;
            case Kind.ModuleDeclaration:
                JSErrorAtRange(
                    GetRequiredName(node).Loc,
                    DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                    ScannerClass.TokenToString(NodeCasts.AsModuleDeclaration(node).Keyword));
                break;
            case Kind.TypeAliasDeclaration:
                JSErrorAtRange(
                    GetRequiredName(node).Loc,
                    DiagnosticMessages.TypeAliasesCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.EnumDeclaration:
                JSErrorAtRange(
                    GetRequiredName(node).Loc,
                    DiagnosticMessages.X0DeclarationsCanOnlyBeUsedInTypeScriptFiles,
                    "enum");
                break;
            case Kind.NonNullExpression:
                JSErrorAtRange(
                    node.Loc,
                    DiagnosticMessages.NonNullAssertionsCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.AsExpression:
                JSErrorAtRange(
                    GetRequiredType(node).Loc,
                    DiagnosticMessages.TypeAssertionExpressionsCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.SatisfiesExpression:
                JSErrorAtRange(
                    GetRequiredType(node).Loc,
                    DiagnosticMessages.TypeSatisfactionExpressionsCanOnlyBeUsedInTypeScriptFiles);
                break;
        }

        CheckJSDecoratorSyntax(node);

        switch (node.Kind)
        {
            case Kind.ClassDeclaration:
            case Kind.ClassExpression:
            case Kind.MethodDeclaration:
            case Kind.Constructor:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionExpression:
            case Kind.FunctionDeclaration:
            case Kind.ArrowFunction:
                NodeList? typeParameterList = NodeAccessors.TypeParameterList(node);
                if (ContainsNonReparsedNode(typeParameterList))
                {
                    JSErrorAtRange(
                        typeParameterList!.Loc,
                        DiagnosticMessages.TypeParameterDeclarationsCanOnlyBeUsedInTypeScriptFiles);
                }

                goto case Kind.VariableStatement;
            case Kind.VariableStatement:
            case Kind.PropertyDeclaration:
                Node[]? modifiers = NodeAccessors.ModifierNodes(node);
                if (modifiers is not null)
                {
                    foreach (Node modifier in modifiers)
                    {
                        if ((modifier.Flags & NodeFlags.Reparsed) == 0
                            && modifier.Kind != Kind.Decorator
                            && (AstHelpers.ModifierToFlag(modifier.Kind) & ModifierFlags.JavaScript) == 0)
                        {
                            JSErrorAtRange(
                                modifier.Loc,
                                DiagnosticMessages.The0ModifierCanOnlyBeUsedInTypeScriptFiles,
                                ScannerClass.TokenToString(modifier.Kind));
                        }
                    }
                }

                break;
            case Kind.Parameter:
                ModifierList? parameterModifiers = NodeAccessors.Modifiers(node);
                if (parameterModifiers?.Nodes is { } parameterModifierNodes
                    && ContainsModifier(parameterModifierNodes))
                {
                    JSErrorAtRange(
                        parameterModifiers.Loc,
                        DiagnosticMessages.ParameterModifiersCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.CallExpression:
            case Kind.NewExpression:
            case Kind.ExpressionWithTypeArguments:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxOpeningElement:
            case Kind.TaggedTemplateExpression:
                NodeList? typeArgumentList = NodeAccessors.TypeArgumentList(node);
                if (ContainsNonReparsedNode(typeArgumentList))
                {
                    JSErrorAtRange(
                        typeArgumentList!.Loc,
                        DiagnosticMessages.TypeArgumentsCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
        }

        return node;
    }

    private void JSErrorAtRange(TextRange loc, Message message, params object?[]? args)
    {
        _jsDiagnostics.Add(AstHelpers.NewDiagnostic(
            null,
            SkipJSRangeTrivia(loc),
            message,
            args ?? []));
    }

    private void CheckJSDecoratorSyntax(Node node)
    {
        Node[]? modifiers = NodeAccessors.ModifierNodes(node);
        if (modifiers is null || modifiers.Length == 0)
        {
            return;
        }

        if (CanHaveIllegalDecorators(node.Kind))
        {
            foreach (Node modifier in modifiers)
            {
                if (AstHelpers.IsDecorator(modifier))
                {
                    JSErrorAtRange(modifier.Loc, DiagnosticMessages.DecoratorsAreNotValidHere);
                    break;
                }
            }
        }
        else if (CanHaveDecorators(node.Kind))
        {
            int decoratorIndex = FindFirstDecorator(modifiers, startIndex: 0);
            if (decoratorIndex >= 0 && AstHelpers.IsClassDeclaration(node))
            {
                int exportIndex = FindFirstModifier(modifiers, Kind.ExportKeyword);
                if (exportIndex >= 0)
                {
                    int defaultIndex = FindFirstModifier(modifiers, Kind.DefaultKeyword);
                    if (decoratorIndex > exportIndex && defaultIndex >= 0 && decoratorIndex < defaultIndex)
                    {
                        // Decorator between `export` and `default`.
                        JSErrorAtRange(modifiers[decoratorIndex].Loc, DiagnosticMessages.DecoratorsAreNotValidHere);
                    }
                    else if (decoratorIndex < exportIndex)
                    {
                        // Find a trailing decorator after the export keyword.
                        int trailingDecoratorIndex = FindFirstDecorator(modifiers, exportIndex);
                        if (trailingDecoratorIndex >= 0)
                        {
                            Diagnostic diagnostic = AstHelpers.NewDiagnostic(
                                null,
                                SkipJSRangeTrivia(modifiers[trailingDecoratorIndex].Loc),
                                DiagnosticMessages.DecoratorsMayNotAppearAfterExportOrExportDefaultIfTheyAlsoAppearBeforeExport);
                            diagnostic.AddRelatedInfo(AstHelpers.NewDiagnostic(
                                null,
                                SkipJSRangeTrivia(modifiers[decoratorIndex].Loc),
                                DiagnosticMessages.DecoratorUsedBeforeExportHere));
                            _jsDiagnostics.Add(diagnostic);
                        }
                    }
                }
            }
        }
    }

    private TextRange SkipJSRangeTrivia(TextRange loc)
    {
        return new TextRange(ScannerClass.SkipTrivia(SourceText, loc.Pos), loc.End);
    }

    private static Node GetRequiredName(Node node)
    {
        return NodeAccessors.Name(node)
            ?? throw new InvalidOperationException($"Node {node.Kind} is missing its required name for JavaScript syntax checking.");
    }

    private static Node GetRequiredType(Node node)
    {
        return NodeAccessors.Type(node)
            ?? throw new InvalidOperationException($"Node {node.Kind} is missing its required type for JavaScript syntax checking.");
    }

    private static bool ContainsNonReparsedNode(NodeList? list)
    {
        if (list?.Nodes is not { } nodes)
        {
            return false;
        }

        foreach (Node node in nodes)
        {
            if ((node.Flags & NodeFlags.Reparsed) == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsModifier(Node[] modifiers)
    {
        foreach (Node modifier in modifiers)
        {
            if (AstHelpers.IsModifierKind(modifier.Kind))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CanHaveIllegalDecorators(Kind kind)
    {
        switch (kind)
        {
            case Kind.PropertyAssignment:
            case Kind.ShorthandPropertyAssignment:
            case Kind.FunctionDeclaration:
            case Kind.Constructor:
            case Kind.IndexSignature:
            case Kind.ClassStaticBlockDeclaration:
            case Kind.MissingDeclaration:
            case Kind.VariableStatement:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.EnumDeclaration:
            case Kind.ModuleDeclaration:
            case Kind.ImportEqualsDeclaration:
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.NamespaceExportDeclaration:
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
                return true;
        }

        return false;
    }

    private static bool CanHaveDecorators(Kind kind)
    {
        switch (kind)
        {
            case Kind.Parameter:
            case Kind.PropertyDeclaration:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.ClassExpression:
            case Kind.ClassDeclaration:
                return true;
        }

        return false;
    }

    private static int FindFirstDecorator(Node[] modifiers, int startIndex)
    {
        for (int index = startIndex; index < modifiers.Length; index++)
        {
            if (AstHelpers.IsDecorator(modifiers[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private static int FindFirstModifier(Node[] modifiers, Kind kind)
    {
        for (int index = 0; index < modifiers.Length; index++)
        {
            if (modifiers[index].Kind == kind)
            {
                return index;
            }
        }

        return -1;
    }
}
