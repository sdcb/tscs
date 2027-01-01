// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/ast.go, tsc/internal/ast/utilities.go, tsc/internal/binder/binder.go, and tsc/internal/scanner/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated declaration-name, binding-name, module-name, declaration-file, namespace, nullish-coalescing, and prologue helpers to C# for TypeScriptCS.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TypeScriptCS.Scanner;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

[assembly: InternalsVisibleTo("DeclUtilsVerifier")]

namespace TypeScriptCS.Ast;

/// <summary>Classifies JavaScript declaration assignments, matching Go JSDeclarationKind.</summary>
internal enum JSDeclarationKind
{
    None = 0,
    ModuleExports = 1,
    ExportsProperty = 2,
    ThisProperty = 3,
    Property = 4,
    ObjectDefinePropertyValue = 5,
    ObjectDefinePropertyExports = 6,
}

/// <summary>Describes whether a namespace or module declaration emits a value.</summary>
internal enum ModuleInstanceState
{
    Unknown = 0,
    NonInstantiated = 1,
    Instantiated = 2,
    ConstEnumOnly = 3,
}

internal static partial class Ast
{
    /// <summary>Determines whether a node is a property or element access expression.</summary>
    internal static bool IsAccessExpression(Node node)
    {
        return node.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression;
    }

    /// <summary>Determines whether a node is a question-question coalescing binary expression.</summary>
    internal static bool IsNullishCoalesce(Node node)
    {
        return node.Kind == Kind.BinaryExpression &&
            ((BinaryExpression)node).OperatorToken!.Kind == Kind.QuestionQuestionToken;
    }

    /// <summary>Determines whether a node is a method or accessor directly owned by an object literal or class expression.</summary>
    internal static bool IsObjectLiteralOrClassExpressionMethodOrAccessor(Node node)
    {
        return IsMethodOrAccessor(node) &&
            node.Parent!.Kind is Kind.ObjectLiteralExpression or Kind.ClassExpression;
    }

    /// <summary>Determines whether a node is an expression statement whose expression is a string literal.</summary>
    internal static bool IsPrologueDirective(Node node)
    {
        return node.Kind == Kind.ExpressionStatement &&
            ((ExpressionStatement)node).Expression!.Kind == Kind.StringLiteral;
    }

    /// <summary>Finds the first leading <c>"use strict"</c> or <c>'use strict'</c> prologue directive.</summary>
    internal static Node? FindUseStrictPrologue(SourceFile sourceFile, Node[]? statements)
    {
        if (statements is null)
        {
            return null;
        }

        foreach (var statement in statements)
        {
            if (IsPrologueDirective(statement))
            {
                if (IsUseStrictPrologueDirective(sourceFile, statement))
                {
                    return statement;
                }
            }
            else
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsUseStrictPrologueDirective(SourceFile sourceFile, Node node)
    {
        var nodeText = GetSourceTextOfNodeFromSourceFile(sourceFile, ((ExpressionStatement)node).Expression!, false);
        return nodeText is "\"use strict\"" or "'use strict'";
    }

    private static string GetSourceTextOfNodeFromSourceFile(SourceFile sourceFile, Node node, bool includeTrivia)
    {
        if (node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile)
        {
            return string.Empty;
        }

        var pos = node.Pos();
        if (!includeTrivia)
        {
            pos = ScannerClass.SkipTrivia(sourceFile.Text, pos);
        }

        var bytes = ScannerUTF8.Encode(sourceFile.Text);
        if (pos < 0 || node.End() < pos || node.End() > bytes.Length)
        {
            throw new InvalidOperationException("Source text range is outside the source file.");
        }

        var text = ScannerUTF8.Decode(bytes.AsSpan(pos, node.End() - pos));
        if (IsJSDocTypeExpressionOrChild(node))
        {
            text = ScannerClass.NormalizeJSDocTypeSourceText(text);
        }

        if ((node.Flags & NodeFlags.ReparserTransformedLiteral) != 0)
        {
            if (IsStringLiteral(node))
            {
                var quote = (((StringLiteral)node).TokenFlags & TokenFlags.SingleQuote) != 0 ? "'" : "\"";
                return quote + text + quote;
            }

            if (IsIdentifier(node))
            {
                return ((Identifier)node).Text;
            }

            throw new InvalidOperationException("Unexpected reparser-transformed node kind.");
        }

        return text;
    }

    private static bool IsJSDocTypeExpressionOrChild(Node node)
    {
        if (IsJSDocTypeExpression(node))
        {
            return true;
        }

        if ((node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) == 0)
        {
            return false;
        }

        for (var current = node; current is not null; current = current.Parent)
        {
            if (IsTypeNodeKind(current.Kind))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether a node is a literal that can directly name a property.</summary>
    internal static bool IsPropertyNameLiteral(Node node)
    {
        return node.Kind is Kind.Identifier
            or Kind.StringLiteral
            or Kind.NoSubstitutionTemplateLiteral
            or Kind.NumericLiteral;
    }

    /// <summary>Determines whether a node is an identifier or private identifier.</summary>
    internal static bool IsMemberName(Node node)
    {
        return node.Kind is Kind.Identifier or Kind.PrivateIdentifier;
    }

    /// <summary>Determines whether a node is an identifier or qualified name.</summary>
    internal static bool IsEntityName(Node node)
    {
        return node.Kind is Kind.Identifier or Kind.QualifiedName;
    }

    /// <summary>Determines whether a node can appear as a property name.</summary>
    internal static bool IsPropertyName(Node node)
    {
        return node.Kind is Kind.Identifier
            or Kind.PrivateIdentifier
            or Kind.StringLiteral
            or Kind.NumericLiteral
            or Kind.ComputedPropertyName;
    }

    /// <summary>Determines from its parent context whether an identifier is used as an IdentifierName.</summary>
    internal static bool IsIdentifierName(Node node)
    {
        var parent = node.Parent!;
        switch (parent.Kind)
        {
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.EnumMember:
            case Kind.PropertyAssignment:
            case Kind.PropertyAccessExpression:
                return ReferenceEquals(NodeAccessors.Name(parent), node);
            case Kind.QualifiedName:
                return ReferenceEquals(((QualifiedName)parent).Right, node);
            case Kind.BindingElement:
                return ReferenceEquals(((BindingElement)parent).PropertyName, node);
            case Kind.ImportSpecifier:
                return ReferenceEquals(((ImportSpecifier)parent).PropertyName, node);
            case Kind.ExportSpecifier:
            case Kind.JsxAttribute:
            case Kind.JsxSelfClosingElement:
            case Kind.JsxOpeningElement:
            case Kind.JsxClosingElement:
                return true;
        }

        return false;
    }

    /// <summary>Determines whether a node is a string literal or a no-substitution template literal.</summary>
    internal static bool IsStringLiteralLike(Node node)
    {
        return node.Kind is Kind.StringLiteral or Kind.NoSubstitutionTemplateLiteral;
    }

    /// <summary>Determines whether a node is a string-like or numeric literal.</summary>
    internal static bool IsStringOrNumericLiteralLike(Node node)
    {
        return IsStringLiteralLike(node) || IsNumericLiteral(node);
    }

    /// <summary>Determines whether a node is a plus- or minus-signed numeric literal.</summary>
    internal static bool IsSignedNumericLiteral(Node node)
    {
        if (node.Kind == Kind.PrefixUnaryExpression)
        {
            var prefix = (PrefixUnaryExpression)node;
            return prefix.Operator is Kind.PlusToken or Kind.MinusToken && IsNumericLiteral(prefix.Operand!);
        }

        return false;
    }

    /// <summary>Determines whether a node is the identifier <c>exports</c>.</summary>
    internal static bool IsExportsIdentifier(Node node)
    {
        return IsIdentifier(node) && NodeAccessors.Text(node) == "exports";
    }

    /// <summary>Determines whether a node is the identifier <c>module</c>.</summary>
    internal static bool IsModuleIdentifier(Node node)
    {
        return IsIdentifier(node) && NodeAccessors.Text(node) == "module";
    }

    /// <summary>Determines whether a node is the identifier <c>this</c>.</summary>
    internal static bool IsThisIdentifier(Node node)
    {
        return IsIdentifier(node) && NodeAccessors.Text(node) == "this";
    }

    /// <summary>Determines whether a parameter declaration is named <c>this</c>.</summary>
    internal static bool IsThisParameter(Node node)
    {
        return IsParameterDeclaration(node) &&
            NodeAccessors.Name(node) is { } name &&
            IsThisIdentifier(name);
    }

    /// <summary>Determines whether a node is an entity-name expression without JavaScript-only forms.</summary>
    internal static bool IsEntityNameExpression(Node node)
    {
        return IsEntityNameExpressionEx(node, false);
    }

    /// <summary>Determines whether a node is an entity-name expression, optionally allowing JavaScript forms.</summary>
    internal static bool IsEntityNameExpressionEx(Node node, bool allowJS)
    {
        return IsIdentifier(node) ||
            IsPropertyAccessEntityNameExpression(node, allowJS) ||
            allowJS && (node.Kind == Kind.ThisKeyword || IsElementAccessEntityNameExpression(node, allowJS));
    }

    /// <summary>Determines whether a property access is an entity-name expression.</summary>
    internal static bool IsPropertyAccessEntityNameExpression(Node node, bool allowJS)
    {
        return IsPropertyAccessExpression(node) &&
            IsIdentifier(NodeAccessors.Name(node)!) &&
            IsEntityNameExpressionEx(NodeAccessors.Expression(node)!, allowJS);
    }

    private static bool IsElementAccessEntityNameExpression(Node node, bool allowJS)
    {
        return IsElementAccessExpression(node) &&
            IsStringOrNumericLiteralLike(((ElementAccessExpression)node).ArgumentExpression!) &&
            IsEntityNameExpressionEx(((ElementAccessExpression)node).Expression!, allowJS);
    }

    /// <summary>Determines whether a node is a dotted name accepted by binding and name resolution.</summary>
    internal static bool IsDottedName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.MetaProperty:
                return true;
            case Kind.PropertyAccessExpression:
            case Kind.ParenthesizedExpression:
                return IsDottedName(NodeAccessors.Expression(node)!);
            default:
                return false;
        }
    }

    /// <summary>Determines whether an access expression can be statically bound to a property.</summary>
    internal static bool IsBindableStaticAccessExpression(Node node, bool excludeThisKeyword)
    {
        if (IsPropertyAccessExpression(node))
        {
            var access = (PropertyAccessExpression)node;
            if ((!excludeThisKeyword && access.Expression!.Kind == Kind.ThisKeyword) ||
                IsIdentifier(access.Name!) && IsBindableStaticNameExpression(access.Expression!, true))
            {
                return true;
            }
        }

        return IsBindableStaticElementAccessExpression(node, excludeThisKeyword);
    }

    /// <summary>Determines whether an element access with a literal key can be statically bound.</summary>
    internal static bool IsBindableStaticElementAccessExpression(Node node, bool excludeThisKeyword)
    {
        if (!IsLiteralLikeElementAccess(node))
        {
            return false;
        }

        var access = (ElementAccessExpression)node;
        return (!excludeThisKeyword && access.Expression!.Kind == Kind.ThisKeyword) ||
            IsEntityNameExpression(access.Expression!) ||
            IsBindableStaticAccessExpression(access.Expression!, true);
    }

    /// <summary>Determines whether an element access uses a string or numeric literal key.</summary>
    internal static bool IsLiteralLikeElementAccess(Node node)
    {
        return IsElementAccessExpression(node) &&
            IsStringOrNumericLiteralLike(((ElementAccessExpression)node).ArgumentExpression!);
    }

    /// <summary>Determines whether a node is an entity name or statically bindable access.</summary>
    internal static bool IsBindableStaticNameExpression(Node node, bool excludeThisKeyword)
    {
        return IsEntityNameExpression(node) || IsBindableStaticAccessExpression(node, excludeThisKeyword);
    }

    /// <summary>Gets the identifier or literal naming a bindable property access.</summary>
    internal static Node? GetElementOrPropertyAccessName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyAccessExpression:
                var name = ((PropertyAccessExpression)node).Name;
                return name is not null && IsIdentifier(name) ? name : null;
            case Kind.ElementAccessExpression:
                var argument = SkipParentheses(((ElementAccessExpression)node).ArgumentExpression!);
                return IsStringOrNumericLiteralLike(argument) ? argument : null;
            default:
                throw new InvalidOperationException("Unhandled case in GetElementOrPropertyAccessName");
        }
    }

    /// <summary>Determines whether a node is the <c>module.exports</c> access expression.</summary>
    internal static bool IsModuleExportsAccessExpression(Node node)
    {
        if (IsAccessExpression(node) && IsModuleIdentifier(NodeAccessors.Expression(node)!))
        {
            var name = GetElementOrPropertyAccessName(node);
            if (name is not null)
            {
                return NodeAccessors.Text(name) == "exports";
            }
        }

        return false;
    }

    /// <summary>Determines whether a node is the qualified name <c>module.exports</c>.</summary>
    internal static bool IsModuleExportsQualifiedName(Node node)
    {
        return IsQualifiedName(node) &&
            IsModuleIdentifier(((QualifiedName)node).Left!) &&
            NodeAccessors.Text(((QualifiedName)node).Right!) == "exports";
    }

    /// <summary>Determines whether a node is an object-literal element.</summary>
    internal static bool IsObjectLiteralElement(Node node)
    {
        return node.Kind is Kind.PropertyAssignment
            or Kind.ShorthandPropertyAssignment
            or Kind.SpreadAssignment
            or Kind.MethodDeclaration
            or Kind.GetAccessor
            or Kind.SetAccessor;
    }

    /// <summary>Determines whether a method declaration is an object-literal method.</summary>
    internal static bool IsObjectLiteralMethod(Node? node)
    {
        return node is not null && node.Kind == Kind.MethodDeclaration && node.Parent!.Kind == Kind.ObjectLiteralExpression;
    }

    /// <summary>Determines whether a node is a class declaration or class expression.</summary>
    internal static bool IsClassLike(Node node)
    {
        return node.Kind is Kind.ClassDeclaration or Kind.ClassExpression;
    }

    /// <summary>Determines whether a node is a declaration accepted by the binder.</summary>
    internal static bool IsDeclaration(Node node)
    {
        if (node.Kind == Kind.TypeParameter)
        {
            return node.Parent is not null;
        }

        return IsDeclarationNode(node);
    }

    /// <summary>Determines whether a node is the name of its declaration parent.</summary>
    internal static bool IsDeclarationName(Node name)
    {
        return !IsSourceFile(name) &&
            !IsBindingPattern(name) &&
            IsDeclaration(name.Parent!) &&
            ReferenceEquals(NodeAccessors.Name(name.Parent!), name);
    }

    /// <summary>Determines whether a node is a declaration name or an import/export property name.</summary>
    internal static bool IsDeclarationNameOrImportPropertyName(Node name)
    {
        switch (name.Parent!.Kind)
        {
            case Kind.ImportSpecifier:
            case Kind.ExportSpecifier:
                return IsIdentifier(name) || name.Kind == Kind.StringLiteral;
            default:
                return IsDeclarationName(name);
        }
    }

    /// <summary>Determines whether a node is a literal computed property declaration name.</summary>
    internal static bool IsLiteralComputedPropertyDeclarationName(Node node)
    {
        return IsStringOrNumericLiteralLike(node) &&
            node.Parent!.Kind == Kind.ComputedPropertyName &&
            IsDeclaration(node.Parent.Parent!);
    }

    /// <summary>Determines whether a node is a declaration binding element.</summary>
    internal static bool IsDeclarationBindingElement(Node bindingElement)
    {
        return bindingElement.Kind is Kind.VariableDeclaration or Kind.Parameter or Kind.BindingElement;
    }

    /// <summary>Determines whether a node is an object or array binding pattern.</summary>
    internal static bool IsBindingPattern(Node node)
    {
        return node.Kind is Kind.ObjectBindingPattern or Kind.ArrayBindingPattern;
    }

    /// <summary>Determines whether a node is an assignment expression.</summary>
    internal static bool IsAssignmentExpression(Node node, bool excludeCompoundAssignment)
    {
        if (node.Kind == Kind.BinaryExpression)
        {
            var expression = (BinaryExpression)node;
            return (expression.OperatorToken!.Kind == Kind.EqualsToken ||
                    !excludeCompoundAssignment && IsAssignmentOperator(expression.OperatorToken!.Kind)) &&
                IsLeftHandSideExpression(expression.Left!);
        }

        return false;
    }

    /// <summary>Determines whether a node is an object or array destructuring assignment.</summary>
    internal static bool IsDestructuringAssignment(Node node)
    {
        if (IsAssignmentExpression(node, true))
        {
            var leftKind = ((BinaryExpression)node).Left!.Kind;
            return leftKind is Kind.ObjectLiteralExpression or Kind.ArrayLiteralExpression;
        }

        return false;
    }

    /// <summary>Determines whether a node can be an object binding or assignment element.</summary>
    internal static bool IsObjectBindingOrAssignmentElement(Node node)
    {
        return node.Kind is Kind.BindingElement
            or Kind.PropertyAssignment
            or Kind.ShorthandPropertyAssignment
            or Kind.SpreadAssignment;
    }

    /// <summary>Determines whether a node can be an array binding or assignment element.</summary>
    internal static bool IsArrayBindingOrAssignmentElement(Node node)
    {
        if (node.Kind is Kind.BindingElement
            or Kind.OmittedExpression
            or Kind.SpreadElement
            or Kind.ArrayLiteralExpression
            or Kind.ObjectLiteralExpression
            or Kind.Identifier
            or Kind.PropertyAccessExpression
            or Kind.ElementAccessExpression)
        {
            return true;
        }

        return IsAssignmentExpression(node, true);
    }

    /// <summary>Determines whether a node is referenced as an assignment target.</summary>
    internal static bool IsAssignmentTarget(Node node)
    {
        return GetAssignmentTarget(node) is not null;
    }

    /// <summary>Gets the enclosing assignment, update expression, or for-in/of statement targeting a node.</summary>
    internal static Node? GetAssignmentTarget(Node node)
    {
        while (true)
        {
            var parent = node.Parent;
            switch (parent!.Kind)
            {
                case Kind.BinaryExpression:
                    var binary = (BinaryExpression)parent;
                    if (IsAssignmentOperator(binary.OperatorToken!.Kind) && ReferenceEquals(binary.Left, node))
                    {
                        return parent;
                    }

                    return null;
                case Kind.PrefixUnaryExpression:
                    var prefix = (PrefixUnaryExpression)parent;
                    if (prefix.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken)
                    {
                        return parent;
                    }

                    return null;
                case Kind.PostfixUnaryExpression:
                    var postfix = (PostfixUnaryExpression)parent;
                    if (postfix.Operator is Kind.PlusPlusToken or Kind.MinusMinusToken)
                    {
                        return parent;
                    }

                    return null;
                case Kind.ForInStatement:
                case Kind.ForOfStatement:
                    return ReferenceEquals(NodeAccessors.Initializer(parent), node) ? parent : null;
                case Kind.ParenthesizedExpression:
                case Kind.ArrayLiteralExpression:
                case Kind.SpreadElement:
                case Kind.NonNullExpression:
                    node = parent;
                    break;
                case Kind.SpreadAssignment:
                    node = parent.Parent!;
                    break;
                case Kind.ShorthandPropertyAssignment:
                    if (!ReferenceEquals(((ShorthandPropertyAssignment)parent).Name, node))
                    {
                        return null;
                    }

                    node = parent.Parent!;
                    break;
                case Kind.PropertyAssignment:
                    if (ReferenceEquals(((PropertyAssignment)parent).Name, node))
                    {
                        return null;
                    }

                    node = parent.Parent!;
                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>Walks through binding elements to the enclosing declaration.</summary>
    internal static Node GetRootDeclaration(Node node)
    {
        while (node.Kind == Kind.BindingElement)
        {
            node = node.Parent!.Parent!;
        }

        return node;
    }

    /// <summary>Skips enclosing binding elements and patterns from a binding node.</summary>
    internal static Node WalkUpBindingElementsAndPatterns(Node binding)
    {
        var node = binding.Parent!;
        while (IsBindingElement(node.Parent!))
        {
            node = node.Parent!.Parent!;
        }

        return node.Parent!;
    }

    /// <summary>Gets the elements of a binding pattern or assignment pattern.</summary>
    internal static Node[]? GetElementsOfBindingOrAssignmentPattern(Node name)
    {
        switch (name.Kind)
        {
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
            case Kind.ArrayLiteralExpression:
                return NodeAccessors.Elements(name);
            case Kind.ObjectLiteralExpression:
                return NodeAccessors.Properties(name);
            default:
                return null;
        }
    }

    /// <summary>Gets the target node assigned by a binding or assignment element.</summary>
    internal static Node? GetTargetOfBindingOrAssignmentElement(Node bindingElement)
    {
        if (IsDeclarationBindingElement(bindingElement))
        {
            return NodeAccessors.Name(bindingElement);
        }

        if (IsObjectLiteralElement(bindingElement))
        {
            switch (bindingElement.Kind)
            {
                case Kind.PropertyAssignment:
                    return GetTargetOfBindingOrAssignmentElement(NodeAccessors.Initializer(bindingElement)!);
                case Kind.ShorthandPropertyAssignment:
                    return NodeAccessors.Name(bindingElement);
                case Kind.SpreadAssignment:
                    return GetTargetOfBindingOrAssignmentElement(NodeAccessors.Expression(bindingElement)!);
            }

            return null;
        }

        if (IsAssignmentExpression(bindingElement, true))
        {
            return GetTargetOfBindingOrAssignmentElement(((BinaryExpression)bindingElement).Left!);
        }

        if (IsSpreadElement(bindingElement))
        {
            return GetTargetOfBindingOrAssignmentElement(((SpreadElement)bindingElement).Expression!);
        }

        return bindingElement;
    }

    /// <summary>Gets the property name of a binding or assignment element when present.</summary>
    internal static Node? TryGetPropertyNameOfBindingOrAssignmentElement(Node bindingElement)
    {
        switch (bindingElement.Kind)
        {
            case Kind.BindingElement:
                var bindingPropertyName = ((BindingElement)bindingElement).PropertyName;
                if (bindingPropertyName is not null)
                {
                    if (IsComputedPropertyName(bindingPropertyName) &&
                        IsStringOrNumericLiteralLike(((ComputedPropertyName)bindingPropertyName).Expression!))
                    {
                        return ((ComputedPropertyName)bindingPropertyName).Expression;
                    }

                    return bindingPropertyName;
                }

                break;
            case Kind.PropertyAssignment:
                var assignmentName = ((PropertyAssignment)bindingElement).Name;
                if (assignmentName is not null)
                {
                    if (IsComputedPropertyName(assignmentName) &&
                        IsStringOrNumericLiteralLike(((ComputedPropertyName)assignmentName).Expression!))
                    {
                        return ((ComputedPropertyName)assignmentName).Expression;
                    }

                    return assignmentName;
                }

                break;
            case Kind.SpreadAssignment:
                return null;
        }

        var target = GetTargetOfBindingOrAssignmentElement(bindingElement);
        if (target is not null && IsPropertyName(target))
        {
            return target;
        }

        return null;
    }

    /// <summary>Gets the rest token or spread node indicating a rest binding or assignment element.</summary>
    internal static Node? GetRestIndicatorOfBindingOrAssignmentElement(Node bindingElement)
    {
        return bindingElement.Kind switch
        {
            Kind.Parameter => ((ParameterDeclaration)bindingElement).DotDotDotToken,
            Kind.BindingElement => ((BindingElement)bindingElement).DotDotDotToken,
            Kind.SpreadElement or Kind.SpreadAssignment => bindingElement,
            _ => null,
        };
    }

    /// <summary>Gets the declared binding name used when creating a binder symbol.</summary>
    internal static string GetDeclarationName(Node declaration)
    {
        var name = GetNonAssignedNameOfDeclaration(declaration);
        if (name is not null)
        {
            if (IsComputedPropertyName(name))
            {
                var expression = ((ComputedPropertyName)name).Expression!;
                if (IsStringOrNumericLiteralLike(expression))
                {
                    return NodeAccessors.Text(expression);
                }

                if (IsPropertyAccessExpression(expression))
                {
                    return NodeAccessors.Text(((PropertyAccessExpression)expression).Name!);
                }
            }
            else if (IsPropertyName(name))
            {
                return NodeAccessors.Text(name);
            }
        }

        return string.Empty;
    }

    /// <summary>Gets the declaration associated with a declaration name, computed literal name, or JavaScript assignment name.</summary>
    internal static Node? GetDeclarationFromName(Node? name)
    {
        if (name is null || name.Parent is null)
        {
            return null;
        }

        var parent = name.Parent;
        switch (name.Kind)
        {
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.NumericLiteral:
                if (IsComputedPropertyName(parent))
                {
                    return parent.Parent;
                }

                goto case Kind.Identifier;
            case Kind.Identifier:
                if (IsDeclaration(parent))
                {
                    return ReferenceEquals(NodeAccessors.Name(parent), name) ? parent : null;
                }

                if (IsQualifiedName(parent))
                {
                    var tag = parent.Parent;
                    if (IsJSDocParameterTag(tag!) && ReferenceEquals(NodeAccessors.Name(tag!), parent))
                    {
                        return tag;
                    }

                    return null;
                }

                var binaryExpression = parent.Parent;
                if (binaryExpression is not null &&
                    IsBinaryExpression(binaryExpression) &&
                    GetAssignmentDeclarationKind(binaryExpression) != JSDeclarationKind.None)
                {
                    var left = ((BinaryExpression)binaryExpression).Left;
                    var leftHasSymbol = left is not null && NodeAccessors.DeclarationData(left)?.Symbol is not null;
                    if ((leftHasSymbol || NodeAccessors.DeclarationData(binaryExpression)?.Symbol is not null) &&
                        ReferenceEquals(GetNameOfDeclaration(binaryExpression), name))
                    {
                        return binaryExpression;
                    }
                }

                break;
            case Kind.PrivateIdentifier:
                if (IsDeclaration(parent) && ReferenceEquals(NodeAccessors.Name(parent), name))
                {
                    return parent;
                }

                break;
        }

        return null;
    }

    /// <summary>Gets the explicit or assigned name node of a declaration.</summary>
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

        if (IsFunctionExpression(declaration) || IsArrowFunction(declaration) || IsClassExpression(declaration))
        {
            return GetAssignedName(declaration);
        }

        return null;
    }

    /// <summary>Gets a declaration name that does not depend on an enclosing assignment.</summary>
    internal static Node? GetNonAssignedNameOfDeclaration(Node declaration)
    {
        switch (declaration.Kind)
        {
            case Kind.BinaryExpression:
            case Kind.CallExpression:
                switch (GetAssignmentDeclarationKind(declaration))
                {
                    case JSDeclarationKind.Property:
                    case JSDeclarationKind.ThisProperty:
                    case JSDeclarationKind.ExportsProperty:
                        var left = ((BinaryExpression)declaration).Left!;
                        return GetElementOrPropertyAccessName(left) ?? left;
                    case JSDeclarationKind.ObjectDefinePropertyValue:
                    case JSDeclarationKind.ObjectDefinePropertyExports:
                        return NodeAccessors.Arguments(declaration)![1];
                    default:
                        return null;
                }
            case Kind.ExportAssignment:
                var expression = ((ExportAssignment)declaration).Expression!;
                return IsIdentifier(expression) ? expression : null;
            default:
                return NodeAccessors.Name(declaration);
        }
    }

    /// <summary>Gets the name assigned to an anonymous expression by its parent context.</summary>
    internal static Node? GetAssignedName(Node node)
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
                    if (ReferenceEquals(node, binary.Right))
                    {
                        var left = binary.Left!;
                        switch (left.Kind)
                        {
                            case Kind.Identifier:
                                return left;
                            case Kind.PropertyAccessExpression:
                                return ((PropertyAccessExpression)left).Name;
                            case Kind.ElementAccessExpression:
                                var argument = SkipParentheses(((ElementAccessExpression)left).ArgumentExpression!);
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
                    if (name is not null && IsIdentifier(name))
                    {
                        return name;
                    }

                    break;
            }
        }

        return null;
    }

    /// <summary>Determines whether a declaration has a computed non-literal name.</summary>
    internal static bool HasDynamicName(Node declaration)
    {
        var name = GetNameOfDeclaration(declaration);
        return name is not null && IsDynamicName(name);
    }

    /// <summary>Determines whether a property name is computed and not a literal or signed numeric literal.</summary>
    internal static bool IsDynamicName(Node name)
    {
        Node? expression;
        switch (name.Kind)
        {
            case Kind.ComputedPropertyName:
                expression = NodeAccessors.Expression(name);
                break;
            case Kind.ElementAccessExpression:
                expression = SkipParentheses(((ElementAccessExpression)name).ArgumentExpression!);
                break;
            default:
                return false;
        }

        return !IsStringOrNumericLiteralLike(expression!) && !IsSignedNumericLiteral(expression!);
    }

    /// <summary>Classifies a binary or call expression used as a JavaScript declaration assignment.</summary>
    internal static JSDeclarationKind GetAssignmentDeclarationKind(Node node)
    {
        switch (node.Kind)
        {
            case Kind.BinaryExpression:
                var binary = (BinaryExpression)node;
                if (binary.OperatorToken!.Kind == Kind.EqualsToken && IsAccessExpression(binary.Left!))
                {
                    var left = binary.Left!;
                    if (IsInJSFile(left))
                    {
                        if (IsModuleExportsAccessExpression(left) && !IsExportsIdentifier(binary.Right!))
                        {
                            return JSDeclarationKind.ModuleExports;
                        }

                        if ((IsModuleExportsAccessExpression(NodeAccessors.Expression(left)!) ||
                             IsExportsIdentifier(NodeAccessors.Expression(left)!)) &&
                            GetElementOrPropertyAccessName(left) is not null)
                        {
                            return JSDeclarationKind.ExportsProperty;
                        }

                        if (NodeAccessors.Expression(left)!.Kind == Kind.ThisKeyword)
                        {
                            return JSDeclarationKind.ThisProperty;
                        }
                    }

                    if ((left.Kind == Kind.PropertyAccessExpression &&
                         IsEntityNameExpressionEx(NodeAccessors.Expression(left)!, IsInJSFile(left)) &&
                         IsIdentifier(NodeAccessors.Name(left)!)) ||
                        (left.Kind == Kind.ElementAccessExpression &&
                         IsEntityNameExpressionEx(NodeAccessors.Expression(left)!, IsInJSFile(left))))
                    {
                        return JSDeclarationKind.Property;
                    }
                }

                break;
            case Kind.CallExpression:
                if (IsInJSFile(node) && IsBindableObjectDefinePropertyCall(node))
                {
                    var entityName = NodeAccessors.Arguments(node)![0];
                    if (IsExportsIdentifier(entityName) || IsModuleExportsAccessExpression(entityName))
                    {
                        return JSDeclarationKind.ObjectDefinePropertyExports;
                    }

                    return JSDeclarationKind.ObjectDefinePropertyValue;
                }

                break;
        }

        return JSDeclarationKind.None;
    }

    /// <summary>Determines whether a call has the shape <c>Object.defineProperty(target, key, descriptor)</c>.</summary>
    internal static bool IsBindableObjectDefinePropertyCall(Node node)
    {
        var arguments = NodeAccessors.Arguments(node);
        if (arguments is { Length: 3 })
        {
            var expression = NodeAccessors.Expression(node);
            if (expression is not null &&
                IsPropertyAccessExpression(expression) &&
                IsIdentifier(NodeAccessors.Expression(expression)!) &&
                NodeAccessors.Text(NodeAccessors.Expression(expression)!) == "Object" &&
                NodeAccessors.Text(NodeAccessors.Name(expression)!) == "defineProperty" &&
                IsStringOrNumericLiteralLike(arguments[1]) &&
                IsBindableStaticNameExpression(arguments[0], true))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the property-name text for a property-name node, including signed numeric computed names.</summary>
    internal static string GetPropertyNameForPropertyNameNode(Node name)
    {
        switch (name.Kind)
        {
            case Kind.Identifier:
            case Kind.PrivateIdentifier:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.JsxNamespacedName:
                return NodeAccessors.Text(name);
            case Kind.ComputedPropertyName:
                var expression = ((ComputedPropertyName)name).Expression!;
                if (IsStringOrNumericLiteralLike(expression))
                {
                    return NodeAccessors.Text(expression);
                }

                if (IsSignedNumericLiteral(expression))
                {
                    var prefix = (PrefixUnaryExpression)expression;
                    var text = NodeAccessors.Text(prefix.Operand!);
                    return prefix.Operator == Kind.MinusToken ? "-" + text : text;
                }

                return InternalSymbolNameMissing;
            default:
                throw new InvalidOperationException("Unhandled case in GetPropertyNameForPropertyNameNode");
        }
    }

    /// <summary>Gets the text of a property name, or the empty string when it has no static text.</summary>
    internal static string GetTextOfPropertyName(Node name)
    {
        var (text, _) = TryGetTextOfPropertyName(name);
        return text;
    }

    /// <summary>Attempts to get the static text of a property name.</summary>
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
                var expression = ((ComputedPropertyName)name).Expression!;
                if (IsStringOrNumericLiteralLike(expression))
                {
                    return (NodeAccessors.Text(expression), true);
                }

                break;
            case Kind.JsxNamespacedName:
                var namespaced = (JsxNamespacedName)name;
                return (NodeAccessors.Text(namespaced.Namespace!) + ":" + NodeAccessors.Text(namespaced.Name!), true);
        }

        return (string.Empty, false);
    }

    /// <summary>Gets the parent declaration or statement container for a declaration.</summary>
    internal static Node? GetDeclarationContainer(Node node)
    {
        Node? current = GetRootDeclaration(node);
        while (current is not null)
        {
            switch (current.Kind)
            {
                case Kind.VariableDeclaration:
                case Kind.VariableDeclarationList:
                case Kind.ImportSpecifier:
                case Kind.NamedImports:
                case Kind.NamespaceImport:
                case Kind.ImportClause:
                    current = current.Parent;
                    break;
                default:
                    return current.Parent;
            }
        }

        return null;
    }

    /// <summary>Gets the nearest enclosing class declaration or class expression.</summary>
    internal static Node? GetContainingClass(Node node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (IsClassLike(current))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Gets the first declaration of the supplied kind attached to a symbol.</summary>
    internal static Node? GetDeclarationOfKind(Symbol symbol, Kind kind)
    {
        var declarations = symbol.Declarations();
        if (declarations is null)
        {
            return null;
        }

        foreach (var declaration in declarations)
        {
            if (declaration.Kind == kind)
            {
                return declaration;
            }
        }

        return null;
    }

    /// <summary>Combines syntactic modifiers from a root declaration through its variable statement.</summary>
    internal static ModifierFlags GetCombinedModifierFlags(Node node)
    {
        Node? current = GetRootDeclaration(node);
        var flags = current.ModifierFlags();
        if (current.Kind == Kind.VariableDeclaration)
        {
            current = current.Parent;
        }

        if (current is not null && current.Kind == Kind.VariableDeclarationList)
        {
            flags |= current.ModifierFlags();
            current = current.Parent;
        }

        if (current is not null && current.Kind == Kind.VariableStatement)
        {
            flags |= current.ModifierFlags();
        }

        return flags;
    }

    /// <summary>Combines node flags from a root declaration through its variable statement.</summary>
    internal static NodeFlags GetCombinedNodeFlags(Node node)
    {
        Node? current = GetRootDeclaration(node);
        var flags = current.Flags;
        if (current.Kind == Kind.VariableDeclaration)
        {
            current = current.Parent;
        }

        if (current is not null && current.Kind == Kind.VariableDeclarationList)
        {
            flags |= current.Flags;
            current = current.Parent;
        }

        if (current is not null && current.Kind == Kind.VariableStatement)
        {
            flags |= current.Flags;
        }

        return flags;
    }

    /// <summary>Determines whether an enum declaration has the combined const modifier.</summary>
    internal static bool IsEnumConst(Node node)
    {
        return (GetCombinedModifierFlags(node) & ModifierFlags.Const) != 0;
    }

    /// <summary>Determines whether a declaration is block scoped or a catch-clause variable declaration.</summary>
    internal static bool IsBlockOrCatchScoped(Node declaration)
    {
        return (GetCombinedNodeFlags(declaration) & NodeFlags.BlockScoped) != 0 ||
            IsCatchClauseVariableDeclarationOrBindingElement(declaration);
    }

    /// <summary>Determines whether a declaration is a variable declaration directly owned by a catch clause.</summary>
    internal static bool IsCatchClauseVariableDeclarationOrBindingElement(Node declaration)
    {
        var node = GetRootDeclaration(declaration);
        return node.Kind == Kind.VariableDeclaration && node.Parent!.Kind == Kind.CatchClause;
    }

    /// <summary>Gets the leftmost expression of chained property or element accesses.</summary>
    internal static Node GetLeftmostAccessExpression(Node expression)
    {
        while (IsAccessExpression(expression))
        {
            expression = NodeAccessors.Expression(expression)!;
        }

        return expression;
    }

    /// <summary>Determines whether a call is <c>require</c> with one argument of the requested shape.</summary>
    internal static bool IsRequireCall(Node node, bool requireStringLiteralLikeArgument)
    {
        if (!IsCallExpression(node))
        {
            return false;
        }

        var call = (CallExpression)node;
        if (!IsIdentifier(call.Expression!) || NodeAccessors.Text(call.Expression!) != "require")
        {
            return false;
        }

        var arguments = call.Arguments?.Nodes;
        if (arguments is not { Length: 1 })
        {
            return false;
        }

        return !requireStringLiteralLikeArgument || IsStringLiteralLike(arguments[0]);
    }

    /// <summary>Determines whether a declaration is initialized to a bare require call in a JavaScript file.</summary>
    internal static bool IsVariableDeclarationInitializedToRequire(Node node)
    {
        if (node.Kind == Kind.BindingElement)
        {
            node = node.Parent!.Parent!;
        }

        return IsVariableDeclarationInitializedWithRequireHelper(node, false);
    }

    /// <summary>Determines whether a declaration is initialized to a bare or accessed require call.</summary>
    internal static bool IsVariableDeclarationInitializedToBareOrAccessedRequire(Node node)
    {
        return IsVariableDeclarationInitializedWithRequireHelper(node, true);
    }

    private static bool IsVariableDeclarationInitializedWithRequireHelper(Node node, bool allowAccessedRequire)
    {
        if (!IsInJSFile(node) || node.Kind != Kind.VariableDeclaration)
        {
            return false;
        }

        var initializer = NodeAccessors.Initializer(node);
        if (initializer is null)
        {
            return false;
        }

        if (allowAccessedRequire)
        {
            initializer = GetLeftmostAccessExpression(initializer);
        }

        return (NodeAccessors.ModifierFlags(node.Parent!.Parent!) & ModifierFlags.Export) == 0 &&
            NodeAccessors.Type(node) is null &&
            IsRequireCall(initializer, true);
    }

    /// <summary>Determines whether an expression can introduce an alias symbol.</summary>
    internal static bool ExpressionIsAlias(Node node)
    {
        return IsEntityNameExpression(node) || IsClassExpression(node);
    }

    /// <summary>Determines whether a declaration creates an alias symbol.</summary>
    internal static bool IsAliasSymbolDeclaration(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ImportEqualsDeclaration:
            case Kind.NamespaceExportDeclaration:
            case Kind.NamespaceImport:
            case Kind.NamespaceExport:
            case Kind.ImportSpecifier:
            case Kind.ExportSpecifier:
                return true;
            case Kind.ImportClause:
                return ((ImportClause)node).Name is not null;
            case Kind.ExportAssignment:
                return ExpressionIsAlias(((ExportAssignment)node).Expression!);
            case Kind.VariableDeclaration:
            case Kind.BindingElement:
                return IsVariableDeclarationInitializedToRequire(node);
            case Kind.BinaryExpression:
                return GetAssignmentDeclarationKind(node) is JSDeclarationKind.ModuleExports or JSDeclarationKind.ExportsProperty &&
                    ExpressionIsAlias(((BinaryExpression)node).Right!);
            default:
                return false;
        }
    }

    /// <summary>Determines whether a symbol is a non-local alias with the supplied exclusions.</summary>
    internal static bool IsNonLocalAlias(Symbol? symbol, SymbolFlags excludes)
    {
        if (symbol is null)
        {
            return false;
        }

        var flags = symbol.Flags();
        return (flags & (SymbolFlags.Alias | excludes)) == SymbolFlags.Alias ||
            (flags & SymbolFlags.Alias) != 0 && (flags & SymbolFlags.Assignment) != 0;
    }

    /// <summary>Determines whether a module declaration is an ambient string-literal module or global augmentation.</summary>
    internal static bool IsAmbientModule(Node node)
    {
        return IsModuleDeclaration(node) &&
            (NodeAccessors.Name(node)!.Kind == Kind.StringLiteral || IsGlobalScopeAugmentation(node));
    }

    /// <summary>Determines whether a module declaration is a <c>global</c> scope augmentation.</summary>
    internal static bool IsGlobalScopeAugmentation(Node node)
    {
        return IsModuleDeclaration(node) && ((ModuleDeclaration)node).Keyword == Kind.GlobalKeyword;
    }

    /// <summary>Determines whether a module declaration augments an external module.</summary>
    internal static bool IsModuleAugmentationExternal(Node node)
    {
        switch (node.Parent!.Kind)
        {
            case Kind.SourceFile:
                return IsExternalModule((SourceFile)node.Parent);
            case Kind.ModuleBlock:
                var grandParent = node.Parent.Parent!;
                return IsAmbientModule(grandParent) &&
                    IsSourceFile(grandParent.Parent!) &&
                    !IsExternalModule((SourceFile)grandParent.Parent!);
            default:
                return false;
        }
    }

    /// <summary>Determines whether a module declaration has a string-literal name.</summary>
    internal static bool IsModuleWithStringLiteralName(Node node)
    {
        return IsModuleDeclaration(node) && NodeAccessors.Name(node)!.Kind == Kind.StringLiteral;
    }

    /// <summary>Determines whether a source file has an external-module indicator.</summary>
    internal static bool IsExternalModule(SourceFile file)
    {
        return file.ExternalModuleIndicator is not null;
    }

    /// <summary>Determines whether a source file is an external module or CommonJS module.</summary>
    internal static bool IsExternalOrCommonJSModule(SourceFile file)
    {
        return file.ExternalModuleIndicator is not null || file.CommonJSModuleIndicator is not null;
    }

    /// <summary>Determines whether a top-level statement marks its source file as an external module.</summary>
    internal static bool IsExternalModuleIndicator(Node node)
    {
        return IsAnyImportOrReExport(node) ||
            IsExportAssignment(node) ||
            HasSyntacticModifier(node, ModifierFlags.Export);
    }

    /// <summary>Determines whether a node is a source file in global script scope.</summary>
    internal static bool IsGlobalSourceFile(Node node)
    {
        return node.Kind == Kind.SourceFile && !IsExternalOrCommonJSModule((SourceFile)node);
    }

    /// <summary>Determines whether a source file has the JSON script kind.</summary>
    internal static bool IsJsonSourceFile(SourceFile file)
    {
        return file.ScriptKind == TypeScriptCS.Core.ScriptKind.JSON;
    }

    /// <summary>Determines whether a node is an import or export declaration.</summary>
    internal static bool IsAnyImportOrReExport(Node node)
    {
        return IsImportNode(node) || IsExportDeclaration(node);
    }

    /// <summary>Determines whether a node is an import declaration, import-equals, or reparsed JS import.</summary>
    internal static bool IsImportNode(Node node)
    {
        return IsAnyImportSyntax(node) || node.Kind == Kind.JSImportDeclaration;
    }

    /// <summary>Determines whether a node is a genuine import declaration or import-equals declaration.</summary>
    internal static bool IsAnyImportSyntax(Node node)
    {
        return node.Kind is Kind.ImportDeclaration or Kind.ImportEqualsDeclaration;
    }

    /// <summary>Determines whether an import-equals declaration references an external module.</summary>
    internal static bool IsExternalModuleImportEqualsDeclaration(Node node)
    {
        return node.Kind == Kind.ImportEqualsDeclaration &&
            ((ImportEqualsDeclaration)node).ModuleReference!.Kind == Kind.ExternalModuleReference;
    }

    /// <summary>Determines whether an import-equals declaration references an internal entity name.</summary>
    internal static bool IsInternalModuleImportEqualsDeclaration(Node node)
    {
        return IsImportEqualsDeclaration(node) &&
            ((ImportEqualsDeclaration)node).ModuleReference!.Kind != Kind.ExternalModuleReference;
    }

    /// <summary>Determines whether a node is a module or enum declaration.</summary>
    internal static bool IsModuleOrEnumDeclaration(Node node)
    {
        return node.Kind is Kind.ModuleDeclaration or Kind.EnumDeclaration;
    }

    /// <summary>Determines whether an import declaration contains a default binding.</summary>
    internal static bool IsDefaultImport(Node node)
    {
        if (node.Kind is Kind.ImportDeclaration or Kind.JSImportDeclaration)
        {
            var importClause = ((ImportDeclaration)node).ImportClause;
            return importClause is not null && ((ImportClause)importClause).Name is not null;
        }

        return false;
    }

    /// <summary>Determines whether a module export name is the internal default name.</summary>
    internal static bool ModuleExportNameIsDefault(Node node)
    {
        return NodeAccessors.Text(node) == InternalSymbolNameDefault;
    }

    /// <summary>Gets the module-name expression referenced by an import, export, call, or ambient module.</summary>
    internal static Node? GetExternalModuleName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                return ((ImportDeclaration)node).ModuleSpecifier;
            case Kind.ExportDeclaration:
                return ((ExportDeclaration)node).ModuleSpecifier;
            case Kind.ImportEqualsDeclaration:
                var reference = ((ImportEqualsDeclaration)node).ModuleReference!;
                return reference.Kind == Kind.ExternalModuleReference
                    ? ((ExternalModuleReference)reference).Expression
                    : null;
            case Kind.ImportType:
                return GetImportTypeNodeLiteral(node);
            case Kind.CallExpression:
                var arguments = NodeAccessors.Arguments(node);
                return arguments is { Length: > 0 } ? arguments[0] : null;
            case Kind.ModuleDeclaration:
                var name = ((ModuleDeclaration)node).Name;
                return name is not null && IsStringLiteral(name) ? name : null;
            default:
                throw new InvalidOperationException("Unhandled case in GetExternalModuleName");
        }
    }

    private static Node? GetImportTypeNodeLiteral(Node node)
    {
        if (IsImportTypeNode(node))
        {
            var argument = ((ImportTypeNode)node).Argument;
            if (argument is not null && IsLiteralTypeNode(argument))
            {
                var literal = ((LiteralTypeNode)argument).Literal;
                if (literal is not null && IsStringLiteral(literal))
                {
                    return literal;
                }
            }
        }

        return null;
    }

    /// <summary>Gets the namespace-binding declaration represented by an import or export declaration.</summary>
    internal static Node? GetNamespaceDeclarationNode(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
                var importClause = ((ImportDeclaration)node).ImportClause;
                if (importClause is not null)
                {
                    var namedBindings = ((ImportClause)importClause).NamedBindings;
                    if (namedBindings is not null && IsNamespaceImport(namedBindings))
                    {
                        return namedBindings;
                    }
                }

                break;
            case Kind.ImportEqualsDeclaration:
                return node;
            case Kind.ExportDeclaration:
                var exportClause = ((ExportDeclaration)node).ExportClause;
                if (exportClause is not null && IsNamespaceExport(exportClause))
                {
                    return exportClause;
                }

                break;
            default:
                throw new InvalidOperationException("Unhandled case in GetNamespaceDeclarationNode");
        }

        return null;
    }

    /// <summary>Computes whether a module or namespace declaration is instantiated.</summary>
    internal static ModuleInstanceState GetModuleInstanceState(Node node)
    {
        return GetModuleInstanceState(node, null, null);
    }

    private static ModuleInstanceState GetModuleInstanceState(
        Node node,
        Node[]? ancestors,
        Dictionary<NodeId, ModuleInstanceState>? visited)
    {
        var module = NodeCasts.AsModuleDeclaration(node);
        if (module.Body is not null)
        {
            return GetModuleInstanceStateCached(module.Body, PushAncestor(ancestors, node), visited);
        }

        return ModuleInstanceState.Instantiated;
    }

    private static ModuleInstanceState GetModuleInstanceStateCached(
        Node node,
        Node[]? ancestors,
        Dictionary<NodeId, ModuleInstanceState>? visited)
    {
        visited ??= new Dictionary<NodeId, ModuleInstanceState>();
        var nodeId = GetNodeId(node);
        if (visited.TryGetValue(nodeId, out var cached))
        {
            return cached != ModuleInstanceState.Unknown ? cached : ModuleInstanceState.NonInstantiated;
        }

        visited[nodeId] = ModuleInstanceState.Unknown;
        var result = GetModuleInstanceStateWorker(node, ancestors, visited);
        visited[nodeId] = result;
        return result;
    }

    private static ModuleInstanceState GetModuleInstanceStateWorker(
        Node node,
        Node[]? ancestors,
        Dictionary<NodeId, ModuleInstanceState> visited)
    {
        switch (node.Kind)
        {
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
                return ModuleInstanceState.NonInstantiated;
            case Kind.EnumDeclaration:
                if (IsEnumConst(node))
                {
                    return ModuleInstanceState.ConstEnumOnly;
                }

                break;
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.ImportEqualsDeclaration:
                if (!HasSyntacticModifier(node, ModifierFlags.Export))
                {
                    return ModuleInstanceState.NonInstantiated;
                }

                break;
            case Kind.ExportDeclaration:
                var declaration = (ExportDeclaration)node;
                if (declaration.ModuleSpecifier is null &&
                    declaration.ExportClause is not null &&
                    declaration.ExportClause.Kind == Kind.NamedExports)
                {
                    var state = ModuleInstanceState.NonInstantiated;
                    ancestors = PushAncestor(ancestors, node);
                    ancestors = PushAncestor(ancestors, declaration.ExportClause);
                    var elements = NodeAccessors.Elements(declaration.ExportClause);
                    if (elements is not null)
                    {
                        foreach (var specifier in elements)
                        {
                            var specifierState = GetModuleInstanceStateForAliasTarget(specifier, ancestors, visited);
                            if (specifierState > state)
                            {
                                state = specifierState;
                            }

                            if (state == ModuleInstanceState.Instantiated)
                            {
                                return state;
                            }
                        }
                    }

                    return state;
                }

                break;
            case Kind.ModuleBlock:
                var blockState = ModuleInstanceState.NonInstantiated;
                ancestors = PushAncestor(ancestors, node);
                node.ForEachChild(child =>
                {
                    var childState = GetModuleInstanceStateCached(child, ancestors, visited);
                    switch (childState)
                    {
                        case ModuleInstanceState.NonInstantiated:
                            return false;
                        case ModuleInstanceState.ConstEnumOnly:
                            blockState = ModuleInstanceState.ConstEnumOnly;
                            return false;
                        case ModuleInstanceState.Instantiated:
                            blockState = ModuleInstanceState.Instantiated;
                            return true;
                        default:
                            throw new InvalidOperationException("Unhandled case in GetModuleInstanceStateWorker");
                    }
                });
                return blockState;
            case Kind.ModuleDeclaration:
                return GetModuleInstanceState(node, ancestors, visited);
        }

        return ModuleInstanceState.Instantiated;
    }

    private static ModuleInstanceState GetModuleInstanceStateForAliasTarget(
        Node node,
        Node[]? ancestors,
        Dictionary<NodeId, ModuleInstanceState> visited)
    {
        var name = NodeAccessors.PropertyNameOrName(node)!;
        if (name.Kind != Kind.Identifier)
        {
            return ModuleInstanceState.Instantiated;
        }

        var (remaining, parent) = PopAncestor(ancestors, node);
        while (parent is not null)
        {
            if (IsBlock(parent) || IsModuleBlock(parent) || IsSourceFile(parent))
            {
                var found = ModuleInstanceState.Unknown;
                var statementAncestors = PushAncestor(remaining, parent);
                var statements = NodeAccessors.Statements(parent);
                if (statements is not null)
                {
                    foreach (var statement in statements)
                    {
                        if (NodeHasName(statement, name))
                        {
                            var state = GetModuleInstanceStateCached(statement, statementAncestors, visited);
                            if (found == ModuleInstanceState.Unknown || state > found)
                            {
                                found = state;
                            }

                            if (found == ModuleInstanceState.Instantiated)
                            {
                                return found;
                            }

                            if (statement.Kind == Kind.ImportEqualsDeclaration)
                            {
                                found = ModuleInstanceState.Instantiated;
                            }
                        }
                    }
                }

                if (found != ModuleInstanceState.Unknown)
                {
                    return found;
                }
            }

            (remaining, parent) = PopAncestor(remaining, parent);
        }

        return ModuleInstanceState.Instantiated;
    }

    private static Node[] PushAncestor(Node[]? ancestors, Node parent)
    {
        if (ancestors is null || ancestors.Length == 0)
        {
            return [parent];
        }

        var result = new Node[ancestors.Length + 1];
        Array.Copy(ancestors, result, ancestors.Length);
        result[^1] = parent;
        return result;
    }

    private static (Node[]? Ancestors, Node? Parent) PopAncestor(Node[]? ancestors, Node node)
    {
        if (ancestors is null || ancestors.Length == 0)
        {
            return (null, node.Parent);
        }

        var length = ancestors.Length - 1;
        if (length == 0)
        {
            return (null, ancestors[0]);
        }

        var remaining = new Node[length];
        Array.Copy(ancestors, remaining, length);
        return (remaining, ancestors[length]);
    }

    /// <summary>Determines whether a module emits a value, optionally preserving const-enum-only modules.</summary>
    internal static bool IsInstantiatedModule(Node node, bool preserveConstEnums)
    {
        var state = GetModuleInstanceState(node);
        return state == ModuleInstanceState.Instantiated ||
            (preserveConstEnums && state == ModuleInstanceState.ConstEnumOnly);
    }

    /// <summary>Determines whether a statement declares a variable or declaration with the supplied identifier name.</summary>
    internal static bool NodeHasName(Node statement, Node id)
    {
        var name = NodeAccessors.Name(statement);
        if (name is not null)
        {
            return IsIdentifier(name) && NodeAccessors.Text(name) == NodeAccessors.Text(id);
        }

        if (IsVariableStatement(statement))
        {
            var declarationList = (VariableDeclarationList)((VariableStatement)statement).DeclarationList!;
            var declarations = declarationList.Declarations?.Nodes;
            if (declarations is not null)
            {
                foreach (var declaration in declarations)
                {
                    if (NodeHasName(declaration, id))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
