// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/utilities.go and tsc/internal/scanner/{utilities.go,scanner.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the declaration-name, modifier, and diagnostic-range
// helpers used by declareSymbol into C# for TypeScriptCS.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    internal static bool IsPropertyNameLiteral(Node node)
    {
        return node.Kind is Kind.Identifier or Kind.StringLiteral or Kind.NoSubstitutionTemplateLiteral or Kind.NumericLiteral;
    }

    internal static bool IsAccessExpression(Node node)
    {
        return node.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression;
    }

    internal static bool IsStringOrNumericLiteralLike(Node? node)
    {
        return IsStringLiteralLike(node) || (node is not null && AstTools.IsNumericLiteral(node));
    }

    internal static bool IsEntityNameExpression(Node? node)
    {
        return IsEntityNameExpressionEx(node, false);
    }

    internal static bool IsEntityNameExpressionEx(Node? node, bool allowJS)
    {
        if (node is null)
        {
            return false;
        }

        return AstTools.IsIdentifier(node) ||
            IsPropertyAccessEntityNameExpression(node, allowJS) ||
            (allowJS && (node.Kind == Kind.ThisKeyword || IsElementAccessEntityNameExpression(node, allowJS)));
    }

    private static bool IsPropertyAccessEntityNameExpression(Node node, bool allowJS)
    {
        return AstTools.IsPropertyAccessExpression(node) &&
            ((PropertyAccessExpression)node).Name is { } name &&
            AstTools.IsIdentifier(name) &&
            IsEntityNameExpressionEx(((PropertyAccessExpression)node).Expression, allowJS);
    }

    private static bool IsElementAccessEntityNameExpression(Node node, bool allowJS)
    {
        return AstTools.IsElementAccessExpression(node) &&
            IsStringOrNumericLiteralLike(((ElementAccessExpression)node).ArgumentExpression) &&
            IsEntityNameExpressionEx(((ElementAccessExpression)node).Expression, allowJS);
    }

    internal static bool HasSyntacticModifier(Node node, ModifierFlags flags)
    {
        return (NodeAccessors.ModifierFlags(node) & flags) != 0;
    }

    internal static Node GetRootDeclaration(Node node)
    {
        while (node.Kind == Kind.BindingElement)
        {
            node = node.Parent!.Parent!;
        }

        return node;
    }

    internal static ModifierFlags GetCombinedModifierFlags(Node node)
    {
        node = GetRootDeclaration(node);
        var flags = NodeAccessors.ModifierFlags(node);
        if (node.Kind == Kind.VariableDeclaration)
        {
            node = node.Parent!;
        }

        if (node is not null && node.Kind == Kind.VariableDeclarationList)
        {
            flags |= NodeAccessors.ModifierFlags(node);
            node = node.Parent!;
        }

        if (node is not null && node.Kind == Kind.VariableStatement)
        {
            flags |= NodeAccessors.ModifierFlags(node);
        }

        return flags;
    }

    internal static Node? GetContainingClass(Node node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current.Kind is Kind.ClassDeclaration or Kind.ClassExpression)
            {
                return current;
            }
        }

        return null;
    }

    internal static bool IsGlobalScopeAugmentation(Node node)
    {
        return AstTools.IsModuleDeclaration(node) && ((ModuleDeclaration)node).Keyword == Kind.GlobalKeyword;
    }

    internal static bool IsAmbientModule(Node node)
    {
        return AstTools.IsModuleDeclaration(node) &&
            (((ModuleDeclaration)node).Name?.Kind == Kind.StringLiteral || IsGlobalScopeAugmentation(node));
    }

    internal static bool IsExternalModule(SourceFile file)
    {
        return file.ExternalModuleIndicator is not null;
    }

    internal static bool ModuleExportNameIsDefault(Node node)
    {
        return NodeAccessors.Text(node) == AstTools.InternalSymbolNameDefault;
    }

    internal static bool NodeIsMissing(Node? node)
    {
        return node is null ||
            (node.Loc.Pos == node.Loc.End && node.Loc.Pos >= 0 && node.Kind != Kind.EndOfFile);
    }

    internal static bool NodeIsPresent(Node? node)
    {
        return !NodeIsMissing(node);
    }

    internal static bool HasDynamicName(Node declaration)
    {
        var name = GetNameOfDeclaration(declaration);
        return name is not null && IsDynamicName(name);
    }

    private static bool IsDynamicName(Node name)
    {
        Node? expression;
        switch (name.Kind)
        {
            case Kind.ComputedPropertyName:
                expression = ((ComputedPropertyName)name).Expression;
                break;

            case Kind.ElementAccessExpression:
                expression = AstTools.SkipParentheses(((ElementAccessExpression)name).ArgumentExpression!);
                break;

            default:
                return false;
        }

        return !IsStringOrNumericLiteralLike(expression) && !IsSignedNumericLiteral(expression!);
    }

    internal static Node? GetNameOfDeclaration(Node? declaration)
    {
        if (declaration is null)
        {
            return null;
        }

        var nonAssignedName = GetNonAssignedNameOfDeclaration(declaration);
        if (nonAssignedName is not null)
        {
            return nonAssignedName;
        }

        if (AstTools.IsFunctionExpression(declaration) ||
            declaration.Kind == Kind.ArrowFunction ||
            AstTools.IsClassExpression(declaration))
        {
            return GetAssignedName(declaration);
        }

        return null;
    }

    private static Node? GetNonAssignedNameOfDeclaration(Node declaration)
    {
        switch (declaration.Kind)
        {
            case Kind.BinaryExpression:
            case Kind.CallExpression:
                switch (GetAssignmentDeclarationKind(declaration))
                {
                    case JsDeclarationKind.Property:
                    case JsDeclarationKind.ThisProperty:
                    case JsDeclarationKind.ExportsProperty:
                        var left = ((BinaryExpression)declaration).Left!;
                        return GetElementOrPropertyAccessName(left) ?? left;

                    case JsDeclarationKind.ObjectDefinePropertyValue:
                    case JsDeclarationKind.ObjectDefinePropertyExports:
                        return NodeAccessors.Arguments(declaration)![1];

                    default:
                        return null;
                }

            case Kind.ExportAssignment:
                var expression = ((ExportAssignment)declaration).Expression;
                return expression is not null && AstTools.IsIdentifier(expression) ? expression : null;

            default:
                return NodeAccessors.Name(declaration);
        }
    }

    private static Node? GetAssignedName(Node node)
    {
        var parent = node.Parent;
        if (parent is not null)
        {
            switch (parent.Kind)
            {
                case Kind.PropertyAssignment:
                    return ((PropertyAssignment)parent).Name;

                case Kind.BindingElement:
                    return ((BindingElement)parent).Name;

                case Kind.BinaryExpression:
                    var binary = (BinaryExpression)parent;
                    if (ReferenceEquals(node, binary.Right) && binary.Left is not null)
                    {
                        var left = binary.Left;
                        switch (left.Kind)
                        {
                            case Kind.Identifier:
                                return left;

                            case Kind.PropertyAccessExpression:
                                return ((PropertyAccessExpression)left).Name;

                            case Kind.ElementAccessExpression:
                                var argument = AstTools.SkipParentheses(((ElementAccessExpression)left).ArgumentExpression!);
                                if (IsStringOrNumericLiteralLike(argument))
                                {
                                    return argument;
                                }

                                break;
                        }
                    }

                    break;

                case Kind.VariableDeclaration:
                    var name = ((VariableDeclaration)parent).Name;
                    if (name is not null && AstTools.IsIdentifier(name))
                    {
                        return name;
                    }

                    break;
            }
        }

        return null;
    }

    private enum JsDeclarationKind
    {
        None,
        ModuleExports,
        ExportsProperty,
        ThisProperty,
        Property,
        ObjectDefinePropertyValue,
        ObjectDefinePropertyExports,
    }

    private static JsDeclarationKind GetAssignmentDeclarationKind(Node node)
    {
        switch (node.Kind)
        {
            case Kind.BinaryExpression:
                var binary = (BinaryExpression)node;
                if (binary.OperatorToken!.Kind == Kind.EqualsToken && binary.Left is not null && IsAccessExpression(binary.Left))
                {
                    var left = binary.Left;
                    if (AstTools.IsInJSFile(left))
                    {
                        if (IsModuleExportsAccessExpression(left) && !IsExportsIdentifier(binary.Right))
                        {
                            return JsDeclarationKind.ModuleExports;
                        }

                        var receiver = AstTools.GetExpression(left)!;
                        if ((IsModuleExportsAccessExpression(receiver) || IsExportsIdentifier(receiver)) &&
                            GetElementOrPropertyAccessName(left) is not null)
                        {
                            return JsDeclarationKind.ExportsProperty;
                        }

                        if (receiver.Kind == Kind.ThisKeyword)
                        {
                            return JsDeclarationKind.ThisProperty;
                        }
                    }

                    var allowJs = AstTools.IsInJSFile(left);
                    if ((left.Kind == Kind.PropertyAccessExpression &&
                            AstTools.GetExpression(left) is { } propertyReceiver &&
                            IsEntityNameExpressionEx(propertyReceiver, allowJs) &&
                            ((PropertyAccessExpression)left).Name is { } propertyName &&
                            AstTools.IsIdentifier(propertyName)) ||
                        (left.Kind == Kind.ElementAccessExpression &&
                            AstTools.GetExpression(left) is { } elementReceiver &&
                            IsEntityNameExpressionEx(elementReceiver, allowJs)))
                    {
                        return JsDeclarationKind.Property;
                    }
                }

                break;

            case Kind.CallExpression:
                if (AstTools.IsInJSFile(node) && IsBindableObjectDefinePropertyCall(node))
                {
                    var entityName = NodeAccessors.Arguments(node)![0];
                    return IsExportsIdentifier(entityName) || IsModuleExportsAccessExpression(entityName)
                        ? JsDeclarationKind.ObjectDefinePropertyExports
                        : JsDeclarationKind.ObjectDefinePropertyValue;
                }

                break;
        }

        return JsDeclarationKind.None;
    }

    private static bool IsBindableObjectDefinePropertyCall(Node node)
    {
        var arguments = NodeAccessors.Arguments(node);
        if (arguments is { Length: 3 })
        {
            var expression = AstTools.GetExpression(node);
            if (expression is not null &&
                AstTools.IsPropertyAccessExpression(expression) &&
                AstTools.GetExpression(expression) is { } receiver &&
                AstTools.IsIdentifier(receiver) &&
                NodeAccessors.Text(receiver) == "Object" &&
                ((PropertyAccessExpression)expression).Name is { } name &&
                NodeAccessors.Text(name) == "defineProperty" &&
                IsStringOrNumericLiteralLike(arguments[1]) &&
                IsBindableStaticNameExpression(arguments[0], true))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBindableStaticAccessExpression(Node node, bool excludeThisKeyword)
    {
        if (AstTools.IsPropertyAccessExpression(node))
        {
            var property = (PropertyAccessExpression)node;
            if (((!excludeThisKeyword && property.Expression?.Kind == Kind.ThisKeyword) ||
                    (property.Name is { } name && AstTools.IsIdentifier(name) &&
                        IsBindableStaticNameExpression(property.Expression!, true))) ||
                IsBindableStaticElementAccessExpression(node, excludeThisKeyword))
            {
                return true;
            }
        }

        return IsBindableStaticElementAccessExpression(node, excludeThisKeyword);
    }

    private static bool IsBindableStaticElementAccessExpression(Node node, bool excludeThisKeyword)
    {
        if (!AstTools.IsElementAccessExpression(node))
        {
            return false;
        }

        var element = (ElementAccessExpression)node;
        return IsStringOrNumericLiteralLike(element.ArgumentExpression) &&
            ((!excludeThisKeyword && element.Expression?.Kind == Kind.ThisKeyword) ||
                IsEntityNameExpression(element.Expression) ||
                (element.Expression is not null && IsBindableStaticAccessExpression(element.Expression, true)));
    }

    private static bool IsBindableStaticNameExpression(Node node, bool excludeThisKeyword)
    {
        return IsEntityNameExpression(node) || IsBindableStaticAccessExpression(node, excludeThisKeyword);
    }

    private static Node? GetElementOrPropertyAccessName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyAccessExpression:
                var propertyName = ((PropertyAccessExpression)node).Name;
                return propertyName is not null && AstTools.IsIdentifier(propertyName) ? propertyName : null;

            case Kind.ElementAccessExpression:
                var argument = AstTools.SkipParentheses(((ElementAccessExpression)node).ArgumentExpression!);
                return IsStringOrNumericLiteralLike(argument) ? argument : null;

            default:
                throw new InvalidOperationException("Unhandled case in GetElementOrPropertyAccessName");
        }
    }

    private static bool IsExportsIdentifier(Node? node)
    {
        return node is not null && AstTools.IsIdentifier(node) && NodeAccessors.Text(node) == "exports";
    }

    private static bool IsModuleIdentifier(Node? node)
    {
        return node is not null && AstTools.IsIdentifier(node) && NodeAccessors.Text(node) == "module";
    }

    private static bool IsModuleExportsAccessExpression(Node? node)
    {
        if (node is not null && IsAccessExpression(node) && IsModuleIdentifier(AstTools.GetExpression(node)))
        {
            var name = GetElementOrPropertyAccessName(node);
            return name is not null && NodeAccessors.Text(name) == "exports";
        }

        return false;
    }

    internal static string DeclarationNameToString(Node? name)
    {
        if (name is null || name.Pos() == name.End())
        {
            return "(Missing)";
        }

        return GetSourceTextOfNodeFromSourceFile(AstTools.GetSourceFileOfNode(name)!, name, false);
    }

    internal static string GetSourceTextOfNodeFromSourceFile(SourceFile sourceFile, Node node, bool includeTrivia)
    {
        if (NodeIsMissing(node))
        {
            return string.Empty;
        }

        var pos = node.Pos();
        if (!includeTrivia)
        {
            pos = ScannerClass.SkipTrivia(sourceFile.Text, pos);
        }

        var bytes = Encoding.UTF8.GetBytes(sourceFile.Text);
        if (pos < 0 || node.End() < pos || node.End() > bytes.Length)
        {
            throw new InvalidOperationException("Source text range is outside the source file.");
        }

        var text = Encoding.UTF8.GetString(bytes, pos, node.End() - pos);
        if (IsJSDocTypeExpressionOrChild(node))
        {
            text = ScannerClass.NormalizeJSDocTypeSourceText(text);
        }

        if ((node.Flags & NodeFlags.ReparserTransformedLiteral) != 0)
        {
            if (AstTools.IsStringLiteral(node))
            {
                return (((StringLiteral)node).TokenFlags & TokenFlags.SingleQuote) != 0
                    ? "'" + text + "'"
                    : "\"" + text + "\"";
            }

            if (AstTools.IsIdentifier(node))
            {
                return ((Identifier)node).Text;
            }

            throw new InvalidOperationException("Unexpected reparser-transformed node kind");
        }

        return text;
    }

    private static bool IsJSDocTypeExpressionOrChild(Node node)
    {
        if (AstTools.IsJSDocTypeExpression(node))
        {
            return true;
        }

        if ((node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) == 0)
        {
            return false;
        }

        for (var current = node; current is not null; current = current.Parent)
        {
            if (AstTools.IsTypeNodeKind(current.Kind))
            {
                return true;
            }
        }

        return false;
    }

    internal static TextRange GetRangeOfTokenAtPosition(SourceFile sourceFile, int pos)
    {
        var scanner = new ScannerClass();
        scanner.SetText(sourceFile.Text);
        scanner.SetLanguageVariant(sourceFile.LanguageVariant);
        scanner.ResetTokenState(pos);
        scanner.Scan();
        return new TextRange(scanner.TokenStart(), scanner.TokenEnd());
    }

    private static Node? FindOriginatingJSDocSatisfiesTag(SourceFile sourceFile, Node node)
    {
        var targetType = NodeCasts.AsSatisfiesExpression(node).Type!;
        if ((targetType.Flags & NodeFlags.Reparsed) == 0)
        {
            return null;
        }

        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if ((current.Flags & NodeFlags.HasJSDoc) == 0)
            {
                continue;
            }

            Node? firstSatisfiesTag = null;
            var jsDocs = sourceFile.ResolveJSDoc(current);
            if (jsDocs is not null)
            {
                foreach (var jsDoc in jsDocs)
                {
                    if (jsDoc is not JSDoc annotation || annotation.Tags?.Nodes is not { } tags)
                    {
                        continue;
                    }

                    foreach (var tag in tags)
                    {
                        if (tag is null || !AstTools.IsJSDocSatisfiesTag(tag))
                        {
                            continue;
                        }

                        firstSatisfiesTag ??= tag;
                        if (((JSDocSatisfiesTag)tag).TypeExpression is { } typeExpr &&
                            NodeAccessors.Type(typeExpr) is { } type &&
                            type.Loc.Equals(targetType.Loc))
                        {
                            return tag;
                        }
                    }
                }
            }

            return firstSatisfiesTag;
        }

        return null;
    }

    internal static TextRange GetErrorRangeForNode(SourceFile sourceFile, Node node)
    {
        Node? errorNode = node;
        switch (node.Kind)
        {
            case Kind.SourceFile:
                var sourcePos = ScannerClass.SkipTrivia(sourceFile.Text, 0);
                if (sourcePos == Encoding.UTF8.GetByteCount(sourceFile.Text))
                {
                    return new TextRange(0, 0);
                }

                return GetRangeOfTokenAtPosition(sourceFile, sourcePos);

            case Kind.FunctionDeclaration:
            case Kind.MethodDeclaration:
                if ((node.Flags & NodeFlags.Reparsed) != 0)
                {
                    errorNode = node;
                    break;
                }

                goto case Kind.VariableDeclaration;

            case Kind.VariableDeclaration:
            case Kind.BindingElement:
            case Kind.ClassDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.ModuleDeclaration:
            case Kind.EnumDeclaration:
            case Kind.EnumMember:
            case Kind.FunctionExpression:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.NamespaceImport:
                errorNode = GetNameOfDeclaration(node);
                break;

            case Kind.ClassExpression:
                errorNode = NodeAccessors.Name(node);
                break;

            case Kind.ArrowFunction:
                return GetErrorRangeForArrowFunction(sourceFile, node);

            case Kind.CaseClause:
            case Kind.DefaultClause:
                var start = ScannerClass.SkipTrivia(sourceFile.Text, node.Pos());
                var end = node.End();
                var statements = NodeAccessors.Statements(node);
                if (statements is { Length: > 0 })
                {
                    end = statements[0].Pos();
                }

                return new TextRange(start, end);

            case Kind.ReturnStatement:
            case Kind.YieldExpression:
                return GetRangeOfTokenAtPosition(sourceFile, ScannerClass.SkipTrivia(sourceFile.Text, node.Pos()));

            case Kind.SatisfiesExpression:
                if (FindOriginatingJSDocSatisfiesTag(sourceFile, node) is { } jsDocSatisfiesTag)
                {
                    var tagPos = ScannerClass.SkipTrivia(
                        sourceFile.Text,
                        ((JSDocSatisfiesTag)jsDocSatisfiesTag).TagName!.Pos());
                    return GetRangeOfTokenAtPosition(sourceFile, tagPos);
                }

                var satisfies = NodeCasts.AsSatisfiesExpression(node);
                return GetRangeOfTokenAtPosition(
                    sourceFile,
                    ScannerClass.SkipTrivia(sourceFile.Text, satisfies.Expression!.End()));

            case Kind.Constructor:
                if ((node.Flags & NodeFlags.Reparsed) != 0)
                {
                    errorNode = node;
                    break;
                }

                var scanner = new ScannerClass();
                scanner.SetText(sourceFile.Text);
                scanner.SetLanguageVariant(sourceFile.LanguageVariant);
                scanner.ResetTokenState(node.Pos());
                scanner.Scan();
                var constructorStart = scanner.TokenStart();
                while (scanner.Token() != Kind.ConstructorKeyword &&
                    scanner.Token() != Kind.StringLiteral &&
                    scanner.Token() != Kind.EndOfFile)
                {
                    scanner.Scan();
                }

                return new TextRange(constructorStart, scanner.TokenEnd());
        }

        if (errorNode is null)
        {
            return GetRangeOfTokenAtPosition(sourceFile, node.Pos());
        }

        var pos = errorNode.Pos();
        if (!NodeIsMissing(errorNode) && !AstTools.IsJsxText(errorNode))
        {
            pos = ScannerClass.SkipTrivia(sourceFile.Text, pos);
        }

        return new TextRange(pos, errorNode.End());
    }

    private static TextRange GetErrorRangeForArrowFunction(SourceFile sourceFile, Node node)
    {
        var pos = ScannerClass.SkipTrivia(sourceFile.Text, node.Pos());
        var body = NodeAccessors.Body(node);
        if (body is not null && body.Kind == Kind.Block)
        {
            var startLine = GetECMALineOfPosition(sourceFile, body.Pos());
            var endLine = GetECMALineOfPosition(sourceFile, body.End());
            if (startLine < endLine)
            {
                return new TextRange(pos, GetECMAEndLinePosition(sourceFile, startLine) + 1);
            }
        }

        return new TextRange(pos, node.End());
    }

    private static int GetECMALineOfPosition(SourceFile sourceFile, int pos)
    {
        var lineStarts = sourceFile.ECMALineMap().AsSpan();
        var low = 0;
        var high = lineStarts.Length - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var value = lineStarts[middle].Value;
            if (value < pos)
            {
                low = middle + 1;
            }
            else if (value > pos)
            {
                high = middle - 1;
            }
            else
            {
                return middle;
            }
        }

        return low - 1;
    }

    private static int GetECMAEndLinePosition(SourceFile sourceFile, int line)
    {
        var bytes = Encoding.UTF8.GetBytes(sourceFile.Text);
        var pos = sourceFile.ECMALineMap()[line].Value;
        while (pos < bytes.Length)
        {
            var status = Rune.DecodeFromUtf8(bytes.AsSpan(pos), out var ch, out var size);
            if (status != OperationStatus.Done || size == 0 ||
                ch.Value is '\n' or '\r' or '\u2028' or '\u2029')
            {
                return pos - 1;
            }

            pos += size;
        }

        return pos - 1;
    }
}
