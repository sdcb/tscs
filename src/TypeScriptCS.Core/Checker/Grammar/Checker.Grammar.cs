// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates the independent grammar-checking slice to C#,
// preserving upstream control-flow order, UTF-8 ranges, node identity checks, diagnostic
// identities, modifier precedence, and short-circuit results. Type-dependent index-key
// validation uses the existing Checker/ObjectTypes implementation rather than duplicating it.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using PathText = TypeScriptCS.TsPath.PathText;
using ScannerApi = TypeScriptCS.Scanner.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Optional module-format provider mirroring Program.GetEmitModuleFormatOfFile.</summary>
    internal Func<SourceFile, ModuleKind>? EmitModuleFormatProvider;

    /// <summary>Optional metadata provider mirroring Program.GetSourceFileMetaData.</summary>
    internal Func<SourceFile, SourceFileMetaData>? SourceFileMetaDataProvider;

    private static SourceFile GetGrammarSourceFile(Node node) =>
        AstApi.GetSourceFileOfNode(node) ??
        throw new InvalidOperationException("Grammar node is not parented to a source file.");

    private ModuleKind GetEmitModuleFormatOfFile(SourceFile file)
    {
        if (EmitModuleFormatProvider is { } provider)
        {
            return provider(file);
        }

        CompilerOptions? options = CompilerOptions;
        return options is null
            ? ModuleKind
            : ProgramGraphModes.GetEmitModuleFormatOfFileWorker(
                file.FileName,
                options,
                GetSourceFileMetaData(file));
    }

    private SourceFileMetaData GetSourceFileMetaData(SourceFile file)
    {
        if (SourceFileMetaDataProvider is { } provider)
        {
            return provider(file);
        }

        return new SourceFileMetaData
        {
            ImpliedNodeFormat = ProgramGraphModes.GetImpliedNodeFormatForFile(
                file.FileName,
                string.Empty),
        };
    }

    /// <summary>Reports a grammar error on the first token of a node when its file has no parse errors.</summary>
    internal bool GrammarErrorOnFirstToken(Node node, Message message, params object?[]? args)
    {
        SourceFile sourceFile = GetGrammarSourceFile(node);
        if (!HasParseDiagnostics(sourceFile))
        {
            TextRange span = Binder.Binder.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
            _ = AddDiagnostic(AstApi.NewDiagnostic(sourceFile, span, message, args));
            return true;
        }

        return false;
    }

    /// <summary>Reports a grammar error at an explicit UTF-8 byte range when the source has no parse errors.</summary>
    internal bool GrammarErrorAtPos(
        Node nodeForSourceFile,
        int start,
        int length,
        Message message,
        params object?[]? args)
    {
        SourceFile sourceFile = GetGrammarSourceFile(nodeForSourceFile);
        if (!HasParseDiagnostics(sourceFile))
        {
            _ = AddDiagnostic(
                AstApi.NewDiagnostic(sourceFile, new TextRange(start, start + length), message, args));
            return true;
        }

        return false;
    }

    /// <summary>Reports a grammar error on a node when the source has no parse errors.</summary>
    internal bool GrammarErrorOnNode(Node node, Message message, params object?[]? args)
    {
        SourceFile sourceFile = GetGrammarSourceFile(node);
        if (!HasParseDiagnostics(sourceFile))
        {
            _ = Error(node, message, args ?? []);
            return true;
        }

        return false;
    }

    /// <summary>Reports a grammar diagnostic marked skipped on no-emit when the source has no parse errors.</summary>
    internal bool GrammarErrorOnNodeSkippedOnNoEmit(Node node, Message message, params object?[]? args)
    {
        SourceFile sourceFile = GetGrammarSourceFile(node);
        if (!HasParseDiagnostics(sourceFile))
        {
            Diagnostic diagnostic = NewDiagnosticForNode(node, message, args ?? []);
            diagnostic.SetSkippedOnNoEmit();
            _ = AddDiagnostic(diagnostic);
            return true;
        }

        return false;
    }

    /// <summary>Reports a trailing comma on a node list using the final comma's UTF-8 byte range.</summary>
    internal bool CheckGrammarForDisallowedTrailingComma(NodeList? list, Message diag)
    {
        if (list is not null && list.HasTrailingComma())
        {
            return GrammarErrorAtPos(list.Nodes![0], list.End() - 1, 1, diag);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarTypeParameterList</c>.</summary>
    internal bool CheckGrammarTypeParameterList(NodeList? typeParameters, SourceFile file)
    {
        if (typeParameters is not null && typeParameters.Nodes is null or { Length: 0 })
        {
            int start = typeParameters.Pos() - 1;
            int end = ScannerApi.SkipTrivia(file.Text, typeParameters.End()) + 1;
            return GrammarErrorAtPos(
                file,
                start,
                end - start,
                DiagnosticMessages.TypeParameterListCannotBeEmpty);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarParameterList</c>.</summary>
    internal bool CheckGrammarParameterList(NodeList parameters)
    {
        bool seenOptionalParameter = false;
        Node[] parameterNodes = parameters.Nodes ?? [];
        int parameterCount = parameterNodes.Length;
        for (int index = 0; index < parameterCount; index++)
        {
            ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(parameterNodes[index]);
            if (parameter.DotDotDotToken is not null)
            {
                if (index != parameterCount - 1)
                {
                    return GrammarErrorOnNode(
                        parameter.DotDotDotToken,
                        DiagnosticMessages.ARestParameterMustBeLastInAParameterList);
                }

                if ((parameter.Flags & NodeFlags.Ambient) == 0)
                {
                    _ = CheckGrammarForDisallowedTrailingComma(
                        parameters,
                        DiagnosticMessages.ARestParameterOrBindingPatternMayNotHaveATrailingComma);
                }

                if (parameter.QuestionToken is not null)
                {
                    return GrammarErrorOnNode(
                        parameter.QuestionToken,
                        DiagnosticMessages.ARestParameterCannotBeOptional);
                }

                if (parameter.Initializer is not null)
                {
                    return GrammarErrorOnNode(
                        parameter.Name!,
                        DiagnosticMessages.ARestParameterCannotHaveAnInitializer);
                }
            }
            else if (IsOptionalDeclaration(parameter))
            {
                seenOptionalParameter = true;
                if (parameter.QuestionToken is not null &&
                    (parameter.QuestionToken.Flags & NodeFlags.Reparsed) == 0 &&
                    parameter.Initializer is not null)
                {
                    return GrammarErrorOnNode(
                        parameter.Name!,
                        DiagnosticMessages.ParameterCannotHaveQuestionMarkAndInitializer);
                }
            }
            else if (seenOptionalParameter && parameter.Initializer is null)
            {
                return GrammarErrorOnNode(
                    parameter.Name!,
                    DiagnosticMessages.ARequiredParameterCannotFollowAnOptionalParameter);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarForUseStrictSimpleParameterList</c>.</summary>
    internal bool CheckGrammarForUseStrictSimpleParameterList(Node node)
    {
        if (LanguageVersion >= ScriptTarget.ES2016)
        {
            Node? body = NodeAccessors.Body(node);
            Node? useStrictDirective = null;
            if (body is not null && AstApi.IsBlock(body))
            {
                useStrictDirective = AstApi.FindUseStrictPrologue(
                    AstApi.GetSourceFileOfNode(node)!,
                    NodeAccessors.Statements(body));
            }

            if (useStrictDirective is not null)
            {
                var nonSimpleParameters = new List<Node>();
                foreach (Node parameterNode in NodeAccessors.Parameters(node) ?? [])
                {
                    ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(parameterNode);
                    if (parameter.Initializer is not null ||
                        AstApi.IsBindingPattern(parameter.Name!) ||
                        IsRestParameter(parameter))
                    {
                        nonSimpleParameters.Add(parameter);
                    }
                }

                if (nonSimpleParameters.Count != 0)
                {
                    foreach (Node parameter in nonSimpleParameters)
                    {
                        Diagnostic error = Error(
                            parameter,
                            DiagnosticMessages.ThisParameterIsNotAllowedWithUseStrictDirective);
                        error.AddRelatedInfo(NewDiagnosticForNode(
                            useStrictDirective,
                            DiagnosticMessages.XUseStrictDirectiveUsedHere));
                    }

                    Diagnostic directiveError = Error(
                        useStrictDirective,
                        DiagnosticMessages.XUseStrictDirectiveCannotBeUsedWithNonSimpleParameterList);
                    for (int index = 0; index < nonSimpleParameters.Count; index++)
                    {
                        Message relatedMessage = index == 0
                            ? DiagnosticMessages.NonSimpleParameterDeclaredHere
                            : DiagnosticMessages.XAndHere;
                        directiveError.AddRelatedInfo(
                            NewDiagnosticForNode(nonSimpleParameters[index], relatedMessage));
                    }

                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarArrowFunction</c>.</summary>
    internal bool CheckGrammarArrowFunction(Node node, SourceFile file)
    {
        if (!AstApi.IsArrowFunction(node))
        {
            return false;
        }

        ArrowFunction arrow = NodeCasts.AsArrowFunction(node);
        NodeList? typeParameters = arrow.TypeParameters;
        if (typeParameters is not null)
        {
            Node[] typeParameterNodes = typeParameters.Nodes ?? [];
            bool hasConstraint = typeParameterNodes.Length > 0 &&
                NodeCasts.AsTypeParameterDeclaration(typeParameterNodes[0]).Constraint is not null;
            if (!(typeParameterNodes.Length > 1 || typeParameters.HasTrailingComma() || hasConstraint))
            {
                if (file.FileName.ExtensionIsOneOf([TsPathApi.ExtensionMts, TsPathApi.ExtensionCts]))
                {
                    _ = GrammarErrorOnNode(
                        typeParameterNodes[0],
                        DiagnosticMessages.ThisSyntaxIsReservedInFilesWithTheMtsOrCtsExtensionAddATrailingCommaOrExplicitConstraint);
                }
            }
        }

        Node equalsGreaterThanToken = arrow.EqualsGreaterThanToken!;
        string arrowFullText = PathText.SliceUtf8(
            file.Text,
            equalsGreaterThanToken.Pos(),
            equalsGreaterThanToken.End());
        return StringUtilities.ContainsLineBreak(arrowFullText) &&
            GrammarErrorOnNode(
                equalsGreaterThanToken,
                DiagnosticMessages.LineTerminatorNotPermittedBeforeArrow);
    }

    /// <summary>Ports upstream <c>checkGrammarFunctionLikeDeclaration</c>.</summary>
    internal bool CheckGrammarFunctionLikeDeclaration(Node node)
    {
        SourceFile file = AstApi.GetSourceFileOfNode(node)!;
        IFunctionLikeBase funcData = NodeAccessors.FunctionLikeData(node)!;
        return CheckGrammarModifiers(node) ||
            CheckGrammarTypeParameterList(funcData.TypeParameters, file) ||
            CheckGrammarParameterList(funcData.Parameters!) ||
            CheckGrammarArrowFunction(node, file) ||
            (AstApi.IsFunctionLikeDeclarationKind(node.Kind) &&
             CheckGrammarForUseStrictSimpleParameterList(node));
    }

    /// <summary>Returns the value parameter of a set accessor, accounting for a leading this parameter.</summary>
    internal static Node? GetSetAccessorValueParameter(Node accessor)
    {
        Node[]? parameters = NodeAccessors.Parameters(accessor);
        if (parameters is not { Length: > 0 })
        {
            return null;
        }

        bool hasThis = parameters.Length == 2 && AstApi.IsThisParameter(parameters[0]);
        return parameters[hasThis ? 1 : 0];
    }

    /// <summary>Ports upstream <c>doesAccessorHaveCorrectParameterCount</c>.</summary>
    internal bool DoesAccessorHaveCorrectParameterCount(Node accessor)
    {
        int expected = AstApi.IsGetAccessorDeclaration(accessor) ? 0 : 1;
        return GetAccessorThisParameter(accessor) is not null ||
            (NodeAccessors.Parameters(accessor)?.Length ?? 0) == expected;
    }

    /// <summary>Ports upstream <c>checkGrammarAccessor</c>.</summary>
    internal bool CheckGrammarAccessor(Node accessor)
    {
        Node? body = NodeAccessors.Body(accessor);
        if ((accessor.Flags & NodeFlags.Ambient) == 0 &&
            accessor.Parent!.Kind is not (Kind.TypeLiteral or Kind.InterfaceDeclaration) &&
            body is null &&
            !AstApi.HasSyntacticModifier(accessor, ModifierFlags.Abstract))
        {
            return GrammarErrorAtPos(accessor, accessor.End() - 1, 1, DiagnosticMessages.X0Expected, "{");
        }

        if (body is not null)
        {
            if (AstApi.HasSyntacticModifier(accessor, ModifierFlags.Abstract))
            {
                return GrammarErrorOnNode(
                    accessor,
                    DiagnosticMessages.AnAbstractAccessorCannotHaveAnImplementation);
            }

            if (accessor.Parent!.Kind is Kind.TypeLiteral or Kind.InterfaceDeclaration)
            {
                return GrammarErrorOnNode(
                    body,
                    DiagnosticMessages.AnImplementationCannotBeDeclaredInAmbientContexts);
            }
        }

        IFunctionLikeBase funcData = NodeAccessors.FunctionLikeData(accessor)!;
        if (funcData.TypeParameters is not null)
        {
            return GrammarErrorOnNode(
                NodeAccessors.Name(accessor)!,
                DiagnosticMessages.AnAccessorCannotHaveTypeParameters);
        }

        if (!DoesAccessorHaveCorrectParameterCount(accessor))
        {
            return GrammarErrorOnNode(
                NodeAccessors.Name(accessor)!,
                accessor.Kind == Kind.GetAccessor
                    ? DiagnosticMessages.AGetAccessorCannotHaveParameters
                    : DiagnosticMessages.ASetAccessorMustHaveExactlyOneParameter);
        }

        if (accessor.Kind == Kind.SetAccessor)
        {
            if (funcData.Type is not null)
            {
                return GrammarErrorOnNode(
                    NodeAccessors.Name(accessor)!,
                    DiagnosticMessages.ASetAccessorCannotHaveAReturnTypeAnnotation);
            }

            Node parameterNode = GetSetAccessorValueParameter(accessor) ??
                throw new InvalidOperationException("Return value does not match parameter count assertion.");
            ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(parameterNode);
            if (parameter.DotDotDotToken is not null)
            {
                return GrammarErrorOnNode(
                    parameter.DotDotDotToken,
                    DiagnosticMessages.ASetAccessorCannotHaveRestParameter);
            }

            if (parameter.QuestionToken is not null)
            {
                return GrammarErrorOnNode(
                    parameter.QuestionToken,
                    DiagnosticMessages.ASetAccessorCannotHaveAnOptionalParameter);
            }

            if (parameter.Initializer is not null)
            {
                return GrammarErrorOnNode(
                    NodeAccessors.Name(accessor)!,
                    DiagnosticMessages.ASetAccessorParameterCannotHaveAnInitializer);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarBindingElement</c>.</summary>
    internal bool CheckGrammarBindingElement(BindingElement node)
    {
        if (node.DotDotDotToken is not null)
        {
            NodeList elements = NodeAccessors.ElementList(node.Parent!)!;
            Node[] elementNodes = elements.Nodes ?? [];
            if (!ReferenceEquals(node, elementNodes.Length > 0 ? elementNodes[^1] : null))
            {
                return GrammarErrorOnNode(
                    node,
                    DiagnosticMessages.ARestElementMustBeLastInADestructuringPattern);
            }

            _ = CheckGrammarForDisallowedTrailingComma(
                elements,
                DiagnosticMessages.ARestParameterOrBindingPatternMayNotHaveATrailingComma);

            if (node.PropertyName is not null)
            {
                return GrammarErrorOnNode(
                    node.Name!,
                    DiagnosticMessages.ARestElementCannotHaveAPropertyName);
            }
        }

        if (node.DotDotDotToken is not null && node.Initializer is not null)
        {
            return GrammarErrorAtPos(
                node,
                node.Initializer.Pos() - 1,
                1,
                DiagnosticMessages.ARestElementCannotHaveAnInitializer);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarForEsModuleMarkerInBindingName</c>.</summary>
    internal bool CheckGrammarForEsModuleMarkerInBindingName(Node name)
    {
        if (AstApi.IsIdentifier(name))
        {
            if (NodeAccessors.Text(name) == "__esModule")
            {
                return GrammarErrorOnNodeSkippedOnNoEmit(
                    name,
                    DiagnosticMessages.IdentifierExpectedEsModuleIsReservedAsAnExportedMarkerWhenTransformingECMAScriptModules);
            }
        }
        else
        {
            foreach (Node element in NodeAccessors.Elements(name) ?? [])
            {
                if (NodeAccessors.Name(element) is { } elementName)
                {
                    return CheckGrammarForEsModuleMarkerInBindingName(elementName);
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarNameInLetOrConstDeclarations</c>.</summary>
    internal bool CheckGrammarNameInLetOrConstDeclarations(Node name)
    {
        if (name.Kind == Kind.Identifier)
        {
            if (NodeAccessors.Text(name) == "let")
            {
                return GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.XLetIsNotAllowedToBeUsedAsANameInLetOrConstDeclarations);
            }
        }
        else
        {
            foreach (Node element in NodeAccessors.Elements(name) ?? [])
            {
                BindingElement bindingElement = NodeCasts.AsBindingElement(element);
                if (bindingElement.Name is { } bindingElementName)
                {
                    _ = CheckGrammarNameInLetOrConstDeclarations(bindingElementName);
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarConstructorTypeParameters</c>.</summary>
    internal bool CheckGrammarConstructorTypeParameters(ConstructorDeclaration node)
    {
        NodeList? typeParameters = node.TypeParameters;
        if (typeParameters is null)
        {
            return false;
        }

        int pos = typeParameters.Pos() == typeParameters.End()
            ? typeParameters.Pos()
            : ScannerApi.SkipTrivia(AstApi.GetSourceFileOfNode(node)!.Text, typeParameters.Pos());
        return GrammarErrorAtPos(
            node,
            pos,
            typeParameters.End() - pos,
            DiagnosticMessages.TypeParametersCannotAppearOnAConstructorDeclaration);
    }

    /// <summary>Ports upstream <c>checkGrammarConstructorTypeAnnotation</c>.</summary>
    internal bool CheckGrammarConstructorTypeAnnotation(ConstructorDeclaration node)
    {
        return node.Type is not null &&
            GrammarErrorOnNode(
                node.Type,
                DiagnosticMessages.TypeAnnotationCannotAppearOnAConstructorDeclaration);
    }

    /// <summary>Ports upstream <c>checkGrammarMetaProperty</c>.</summary>
    internal bool CheckGrammarMetaProperty(MetaProperty node)
    {
        Node nodeName = node.Name!;
        string nameText = NodeAccessors.Text(nodeName);
        switch (node.KeywordToken)
        {
            case Kind.NewKeyword:
                if (nameText != "target")
                {
                    return GrammarErrorOnNode(
                        nodeName,
                        DiagnosticMessages.X0IsNotAValidMetaPropertyForKeyword1DidYouMean2,
                        nameText,
                        ScannerApi.TokenToString(node.KeywordToken),
                        "target");
                }

                break;
            case Kind.ImportKeyword:
                if (nameText != "meta")
                {
                    bool isCallee = AstApi.IsCallExpression(node.Parent!) &&
                        ReferenceEquals(NodeAccessors.Expression(node.Parent!), node);
                    if (IsImportPhaseMetaProperty(node))
                    {
                        if (!isCallee)
                        {
                            return GrammarErrorAtPos(node, node.End(), 0, DiagnosticMessages.X0Expected, "(");
                        }
                    }
                    else if (isCallee)
                    {
                        return GrammarErrorOnNode(
                            nodeName,
                            DiagnosticMessages.X0IsNotAValidMetaPropertyForKeywordImportDidYouMeanMetaDeferOrSource,
                            nameText);
                    }
                    else
                    {
                        return GrammarErrorOnNode(
                            nodeName,
                            DiagnosticMessages.X0IsNotAValidMetaPropertyForKeyword1DidYouMean2,
                            nameText,
                            ScannerApi.TokenToString(node.KeywordToken),
                            "meta");
                    }
                }

                break;
        }

        return false;
    }

    private static bool IsImportPhaseMetaProperty(Node node) =>
        AstApi.IsMetaProperty(node) &&
        ((MetaProperty)node).KeywordToken == Kind.ImportKeyword &&
        NodeAccessors.Name(node) is { } name &&
        NodeAccessors.Text(name) is "defer" or "source";

    /// <summary>Ports upstream <c>checkGrammarExportDeclaration</c>.</summary>
    internal bool CheckGrammarExportDeclaration(ExportDeclaration node)
    {
        if (node.IsTypeOnly &&
            node.ExportClause is not null &&
            node.ExportClause.Kind == Kind.NamedExports)
        {
            return CheckGrammarTypeOnlyNamedImportsOrExports(node.ExportClause);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarTypeOnlyNamedImportsOrExports</c>.</summary>
    internal bool CheckGrammarTypeOnlyNamedImportsOrExports(Node namedBindings)
    {
        NodeList nodeList = NodeAccessors.ElementList(namedBindings)!;
        foreach (Node specifier in nodeList.Nodes ?? [])
        {
            bool specifierIsTypeOnly;
            Message message;
            if (specifier.Kind == Kind.ImportSpecifier)
            {
                specifierIsTypeOnly = NodeCasts.AsImportSpecifier(specifier).IsTypeOnly;
                message = DiagnosticMessages.TheTypeModifierCannotBeUsedOnANamedImportWhenImportTypeIsUsedOnItsImportStatement;
            }
            else
            {
                specifierIsTypeOnly = NodeCasts.AsExportSpecifier(specifier).IsTypeOnly;
                message = DiagnosticMessages.TheTypeModifierCannotBeUsedOnANamedExportWhenExportTypeIsUsedOnItsExportStatement;
            }

            if (specifierIsTypeOnly)
            {
                return GrammarErrorOnFirstToken(specifier, message);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarImportAttributeValues</c>.</summary>
    internal bool CheckGrammarImportAttributeValues(ImportAttributes node)
    {
        bool hasError = false;
        foreach (Node attributeNode in node.Attributes!.Nodes ?? [])
        {
            Node? value = NodeCasts.AsImportAttribute(attributeNode).Value;
            if (value is not null && AstApi.IsStringLiteral(value))
            {
                continue;
            }

            hasError = true;
            _ = Error(value!, DiagnosticMessages.ImportAttributeValuesMustBeStringLiteralExpressions);
        }

        return hasError;
    }

    /// <summary>Ports upstream <c>checkGrammarImportAttributesType</c>.</summary>
    internal bool CheckGrammarImportAttributesType(TypeLiteralNode attributes)
    {
        Node[]? members = attributes.Members?.Nodes;
        if (members is null)
        {
            return false;
        }

        foreach (Node member in members)
        {
            if (member.Kind != Kind.PropertySignature)
            {
                return GrammarErrorOnNode(
                    member,
                    DiagnosticMessages.AnImportAttributesTypeMayOnlyContainPropertySignatures);
            }

            PropertySignatureDeclaration propertySignature = NodeCasts.AsPropertySignatureDeclaration(member);
            foreach (Node modifier in propertySignature.Modifiers?.Nodes ?? [])
            {
                if (modifier.Kind == Kind.ReadonlyKeyword)
                {
                    return GrammarErrorOnNode(
                        modifier,
                        DiagnosticMessages.AnImportAttributesPropertyCannotHaveAReadonlyModifier);
                }
            }

            if (propertySignature.Type is null)
            {
                return GrammarErrorOnNode(
                    member,
                    DiagnosticMessages.AnImportAttributesPropertyMustHaveATypeAnnotation);
            }

            if (NodeAccessors.QuestionToken(propertySignature) is not null)
            {
                return GrammarErrorOnNode(
                    member,
                    DiagnosticMessages.AnImportAttributesPropertyCannotBeOptional);
            }

            Node name = propertySignature.Name!;
            if (!(AstApi.IsStringLiteralLike(name) || AstApi.IsIdentifier(name)))
            {
                return GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.AnImportAttributesPropertyMustHaveAStringLiteralOrIdentifierName);
            }

            if (NodeAccessors.Text(name) == "resolution-mode")
            {
                return GrammarErrorOnNode(
                    name,
                    DiagnosticMessages.X0IsNotAValidKeyForAnImportAttributesType,
                    NodeAccessors.Text(name));
            }

            Node typeNode = propertySignature.Type;
            if (!AstApi.IsLiteralTypeNode(typeNode) ||
                !AstApi.IsStringLiteral(NodeCasts.AsLiteralTypeNode(typeNode).Literal!))
            {
                return GrammarErrorOnNode(
                    typeNode,
                    DiagnosticMessages.AnImportAttributesPropertyMustHaveAStringLiteralTypeAnnotation);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>getLastIdentifierOfEntityName</c>.</summary>
    internal static Identifier GetLastIdentifierOfEntityName(Node name)
    {
        return AstApi.IsQualifiedName(name)
            ? NodeCasts.AsIdentifier(NodeCasts.AsQualifiedName(name).Right!)
            : NodeCasts.AsIdentifier(name);
    }

    /// <summary>Ports upstream <c>getIdentifierFromEntityNameExpression</c>.</summary>
    internal static Node? GetIdentifierFromEntityNameExpression(Node node)
    {
        return node.Kind switch
        {
            Kind.Identifier => node,
            Kind.PropertyAccessExpression => NodeAccessors.Name(node),
            _ => null,
        };
    }

    /// <summary>Ports upstream <c>checkGrammarForAtLeastOneTypeArgument</c>.</summary>
    internal bool CheckGrammarForAtLeastOneTypeArgument(Node node, NodeList? typeArguments)
    {
        if (typeArguments is not null && typeArguments.Nodes is null or { Length: 0 })
        {
            SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)!;
            int start = typeArguments.Pos() - 1;
            int end = ScannerApi.SkipTrivia(sourceFile.Text, typeArguments.End()) + 1;
            return GrammarErrorAtPos(
                sourceFile,
                start,
                end - start,
                DiagnosticMessages.TypeArgumentListCannotBeEmpty);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarTypeArguments</c>.</summary>
    internal bool CheckGrammarTypeArguments(Node node, NodeList? typeArguments)
    {
        return CheckGrammarForDisallowedTrailingComma(
                   typeArguments,
                   DiagnosticMessages.TrailingCommaNotAllowed) ||
            CheckGrammarForAtLeastOneTypeArgument(node, typeArguments);
    }

    /// <summary>Ports upstream <c>checkGrammarTaggedTemplateChain</c>.</summary>
    internal bool CheckGrammarTaggedTemplateChain(TaggedTemplateExpression node)
    {
        if (node.QuestionDotToken is not null || (node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return GrammarErrorOnNode(
                node.Template!,
                DiagnosticMessages.TaggedTemplateExpressionsAreNotPermittedInAnOptionalChain);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarIndexSignatureParameters</c>.</summary>
    internal bool CheckGrammarIndexSignatureParameters(IndexSignatureDeclaration node)
    {
        Node[] paramNodes = node.Parameters!.Nodes ?? [];
        if (paramNodes.Length == 0)
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.AnIndexSignatureMustHaveExactlyOneParameter);
        }

        ParameterDeclaration parameter = NodeCasts.AsParameterDeclaration(paramNodes[0]);
        if (paramNodes.Length != 1)
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureMustHaveExactlyOneParameter);
        }

        _ = CheckGrammarForDisallowedTrailingComma(
            node.Parameters,
            DiagnosticMessages.AnIndexSignatureCannotHaveATrailingComma);
        if (parameter.DotDotDotToken is not null)
        {
            return GrammarErrorOnNode(
                parameter.DotDotDotToken,
                DiagnosticMessages.AnIndexSignatureCannotHaveARestParameter);
        }

        if (parameter.Modifiers is not null)
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureParameterCannotHaveAnAccessibilityModifier);
        }

        if (parameter.QuestionToken is not null)
        {
            return GrammarErrorOnNode(
                parameter.QuestionToken,
                DiagnosticMessages.AnIndexSignatureParameterCannotHaveAQuestionMark);
        }

        if (parameter.Initializer is not null)
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureParameterCannotHaveAnInitializer);
        }

        Node? typeNode = parameter.Type;
        if (typeNode is null)
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureParameterMustHaveATypeAnnotation);
        }

        Type type = GetTypeFromTypeNode(typeNode);
        if (SomeType(type, static t => (t.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) != 0) ||
            IsGenericType(type))
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureParameterTypeCannotBeALiteralTypeOrGenericTypeConsiderUsingAMappedObjectTypeInstead);
        }

        if (!EveryType(type, IsValidIndexKeyType))
        {
            return GrammarErrorOnNode(
                parameter.Name!,
                DiagnosticMessages.AnIndexSignatureParameterTypeMustBeStringNumberSymbolOrATemplateLiteralType);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarIndexSignature</c>.</summary>
    internal bool CheckGrammarIndexSignature(IndexSignatureDeclaration node)
    {
        return CheckGrammarModifiers(node) || CheckGrammarIndexSignatureParameters(node);
    }

    /// <summary>Ports upstream <c>checkGrammarTypeOperatorNode</c>.</summary>
    internal bool CheckGrammarTypeOperatorNode(TypeOperatorNode node)
    {
        if (node.Operator == Kind.UniqueKeyword)
        {
            Node innerType = node.Type!;
            if (innerType.Kind != Kind.SymbolKeyword)
            {
                return GrammarErrorOnNode(
                    innerType,
                    DiagnosticMessages.X0Expected,
                    ScannerApi.TokenToString(Kind.SymbolKeyword));
            }

            Node parent = WalkUpParenthesizedTypes(node.Parent!);
            switch (parent.Kind)
            {
                case Kind.VariableDeclaration:
                {
                    VariableDeclaration declaration = NodeCasts.AsVariableDeclaration(parent);
                    if (declaration.Name!.Kind != Kind.Identifier)
                    {
                        return GrammarErrorOnNode(
                            node,
                            DiagnosticMessages.XUniqueSymbolTypesMayNotBeUsedOnAVariableDeclarationWithABindingName);
                    }

                    if (!IsVariableDeclarationInVariableStatement(declaration))
                    {
                        return GrammarErrorOnNode(
                            node,
                            DiagnosticMessages.XUniqueSymbolTypesAreOnlyAllowedOnVariablesInAVariableStatement);
                    }

                    if ((declaration.Parent!.Flags & NodeFlags.Const) == 0)
                    {
                        return GrammarErrorOnNode(
                            declaration.Name,
                            DiagnosticMessages.AVariableWhoseTypeIsAUniqueSymbolTypeMustBeConst);
                    }

                    break;
                }

                case Kind.PropertyDeclaration:
                {
                    PropertyDeclaration declaration = NodeCasts.AsPropertyDeclaration(parent);
                    if (!Binder.Binder.IsStatic(parent) ||
                        (AstApi.GetCombinedModifierFlags(parent) & ModifierFlags.Readonly) == 0)
                    {
                        return GrammarErrorOnNode(
                            declaration.Name!,
                            DiagnosticMessages.APropertyOfAClassWhoseTypeIsAUniqueSymbolTypeMustBeBothStaticAndReadonly);
                    }

                    break;
                }

                case Kind.PropertySignature:
                {
                    PropertySignatureDeclaration declaration = NodeCasts.AsPropertySignatureDeclaration(parent);
                    if (!AstApi.HasSyntacticModifier(parent, ModifierFlags.Readonly))
                    {
                        return GrammarErrorOnNode(
                            declaration.Name!,
                            DiagnosticMessages.APropertyOfAnInterfaceOrTypeLiteralWhoseTypeIsAUniqueSymbolTypeMustBeReadonly);
                    }

                    break;
                }

                default:
                    return GrammarErrorOnNode(
                        node,
                        DiagnosticMessages.XUniqueSymbolTypesAreNotAllowedHere);
            }
        }
        else if (node.Operator == Kind.ReadonlyKeyword)
        {
            Node innerType = node.Type!;
            if (innerType.Kind is not (Kind.ArrayType or Kind.TupleType))
            {
                return GrammarErrorOnFirstToken(
                    node,
                    DiagnosticMessages.XReadonlyTypeModifierIsOnlyPermittedOnArrayAndTupleLiteralTypes,
                    ScannerApi.TokenToString(Kind.SymbolKeyword));
            }
        }

        return false;
    }

    private static Node WalkUpParenthesizedTypes(Node node)
    {
        while (node.Kind == Kind.ParenthesizedType)
        {
            node = node.Parent!;
        }

        return node;
    }

    private static bool IsVariableDeclarationInVariableStatement(Node node) =>
        node.Parent!.Kind == Kind.VariableDeclarationList &&
        node.Parent.Parent!.Kind == Kind.VariableStatement;

    /// <summary>Ports upstream <c>checkGrammarProperty</c>.</summary>
    internal bool CheckGrammarProperty(Node node)
    {
        Node propertyName = NodeAccessors.Name(node)!;
        if (AstApi.IsComputedPropertyName(propertyName) &&
            AstApi.IsBinaryExpression(NodeAccessors.Expression(propertyName)!) &&
            NodeCasts.AsBinaryExpression(NodeAccessors.Expression(propertyName)!).OperatorToken!.Kind == Kind.InKeyword)
        {
            return GrammarErrorOnNode(
                NodeAccessors.Members(node.Parent!)![0],
                DiagnosticMessages.AMappedTypeMayNotDeclarePropertiesOrMethods);
        }

        if (AstApi.IsClassLike(node.Parent!))
        {
            if (AstApi.IsStringLiteral(propertyName) && NodeAccessors.Text(propertyName) == "constructor")
            {
                return GrammarErrorOnNode(
                    propertyName,
                    DiagnosticMessages.ClassesMayNotHaveAFieldNamedConstructor);
            }

            if (CheckGrammarForInvalidDynamicName(
                    propertyName,
                    DiagnosticMessages.AComputedPropertyNameInAClassPropertyDeclarationMustHaveASimpleLiteralTypeOrAUniqueSymbolType))
            {
                return true;
            }

            if (Binder.Binder.IsAutoAccessorPropertyDeclaration(node) &&
                CheckGrammarForInvalidQuestionMark(
                    NodeAccessors.PostfixToken(node),
                    DiagnosticMessages.AnAccessorPropertyCannotBeDeclaredOptional))
            {
                return true;
            }
        }
        else if (AstApi.IsInterfaceDeclaration(node.Parent!))
        {
            if (CheckGrammarForInvalidDynamicName(
                    propertyName,
                    DiagnosticMessages.AComputedPropertyNameInAnInterfaceMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType))
            {
                return true;
            }

            if (node.Kind != Kind.PropertySignature)
            {
                throw new InvalidOperationException($"Unexpected node kind {node.KindString()}.");
            }

            if (NodeAccessors.Initializer(node) is { } initializer)
            {
                return GrammarErrorOnNode(
                    initializer,
                    DiagnosticMessages.AnInterfacePropertyCannotHaveAnInitializer);
            }
        }
        else if (AstApi.IsTypeLiteralNode(node.Parent!))
        {
            if (CheckGrammarForInvalidDynamicName(
                    propertyName,
                    DiagnosticMessages.AComputedPropertyNameInATypeLiteralMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType))
            {
                return true;
            }

            if (node.Kind != Kind.PropertySignature)
            {
                throw new InvalidOperationException($"Unexpected node kind {node.KindString()}.");
            }

            if (NodeAccessors.Initializer(node) is { } initializer)
            {
                return GrammarErrorOnNode(
                    initializer,
                    DiagnosticMessages.ATypeLiteralPropertyCannotHaveAnInitializer);
            }
        }

        if ((node.Flags & NodeFlags.Ambient) != 0)
        {
            _ = CheckAmbientInitializer(node);
        }

        if (node.Kind == Kind.PropertyDeclaration)
        {
            PropertyDeclaration propDecl = NodeCasts.AsPropertyDeclaration(node);
            Node? postfixToken = propDecl.PostfixToken;
            if (postfixToken is not null && postfixToken.Kind == Kind.ExclamationToken)
            {
                if (propDecl.Initializer is not null)
                {
                    return GrammarErrorOnNode(
                        postfixToken,
                        DiagnosticMessages.DeclarationsWithInitializersCannotAlsoHaveDefiniteAssignmentAssertions);
                }

                if (propDecl.Type is null)
                {
                    return GrammarErrorOnNode(
                        postfixToken,
                        DiagnosticMessages.DeclarationsWithDefiniteAssignmentAssertionsMustAlsoHaveTypeAnnotations);
                }

                if (!AstApi.IsClassLike(node.Parent!) ||
                    (node.Flags & NodeFlags.Ambient) != 0 ||
                    Binder.Binder.IsStatic(node) ||
                    HasAbstractModifier(node))
                {
                    return GrammarErrorOnNode(
                        postfixToken,
                        DiagnosticMessages.ADefiniteAssignmentAssertionIsNotPermittedInThisContext);
                }
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkAmbientInitializer</c>.</summary>
    internal bool CheckAmbientInitializer(Node node)
    {
        Node? initializer;
        Node? typeNode;
        switch (node.Kind)
        {
            case Kind.VariableDeclaration:
                initializer = NodeCasts.AsVariableDeclaration(node).Initializer;
                typeNode = NodeCasts.AsVariableDeclaration(node).Type;
                break;
            case Kind.PropertyDeclaration:
                initializer = NodeCasts.AsPropertyDeclaration(node).Initializer;
                typeNode = NodeCasts.AsPropertyDeclaration(node).Type;
                break;
            case Kind.PropertySignature:
                initializer = NodeCasts.AsPropertySignatureDeclaration(node).Initializer;
                typeNode = NodeCasts.AsPropertySignatureDeclaration(node).Type;
                break;
            default:
                throw new InvalidOperationException($"Unexpected node kind {node.KindString()}.");
        }

        if (initializer is not null)
        {
            bool isInvalidInitializer = !(IsInitializerStringOrNumberLiteralExpression(initializer) ||
                IsInitializerSimpleLiteralEnumReference(initializer) ||
                initializer.Kind is Kind.TrueKeyword or Kind.FalseKeyword ||
                IsInitializerBigIntLiteralExpression(initializer));
            bool isConstOrReadonly = IsDeclarationReadonly(node) ||
                (node.Kind == Kind.VariableDeclaration && IsVarConstLike(node));
            if (isConstOrReadonly && typeNode is null)
            {
                if (isInvalidInitializer)
                {
                    return GrammarErrorOnNode(
                        initializer,
                        DiagnosticMessages.AConstInitializerInAnAmbientContextMustBeAStringOrNumericLiteralOrLiteralEnumReference);
                }
            }
            else
            {
                return GrammarErrorOnNode(
                    initializer,
                    DiagnosticMessages.InitializersAreNotAllowedInAmbientContexts);
            }
        }

        return false;
    }

    private static bool IsInitializerStringOrNumberLiteralExpression(Node expr)
    {
        return AstApi.IsStringOrNumericLiteralLike(expr) ||
            (expr.Kind == Kind.PrefixUnaryExpression &&
             ((PrefixUnaryExpression)expr).Operator == Kind.MinusToken &&
             ((PrefixUnaryExpression)expr).Operand!.Kind == Kind.NumericLiteral);
    }

    private static bool IsInitializerBigIntLiteralExpression(Node expr)
    {
        if (expr.Kind == Kind.BigIntLiteral)
        {
            return true;
        }

        return expr.Kind == Kind.PrefixUnaryExpression &&
            ((PrefixUnaryExpression)expr).Operator == Kind.MinusToken &&
            ((PrefixUnaryExpression)expr).Operand!.Kind == Kind.BigIntLiteral;
    }

    private bool IsInitializerSimpleLiteralEnumReference(Node expr)
    {
        if (AstApi.IsPropertyAccessExpression(expr))
        {
            return (CheckExpressionCached(expr).Flags() & TypeFlags.EnumLike) != 0;
        }

        if (AstApi.IsElementAccessExpression(expr))
        {
            ElementAccessExpression elementAccess = NodeCasts.AsElementAccessExpression(expr);
            return IsInitializerStringOrNumberLiteralExpression(elementAccess.ArgumentExpression!) &&
                AstApi.IsEntityNameExpression(elementAccess.Expression!) &&
                (CheckExpressionCached(expr).Flags() & TypeFlags.EnumLike) != 0;
        }

        return false;
    }

    private static bool IsDeclarationReadonly(Node declaration) =>
        (AstApi.GetCombinedModifierFlags(declaration) & ModifierFlags.Readonly) != 0 &&
        !Binder.Binder.IsParameterPropertyDeclaration(declaration, declaration.Parent!);

    /// <summary>Ports upstream <c>checkGrammarForInvalidQuestionMark</c>.</summary>
    internal bool CheckGrammarForInvalidQuestionMark(Node? postfixToken, Message message)
    {
        return postfixToken is not null &&
            postfixToken.Kind == Kind.QuestionToken &&
            GrammarErrorOnNode(postfixToken, message);
    }

    /// <summary>Ports upstream <c>checkGrammarForInvalidExclamationToken</c>.</summary>
    internal bool CheckGrammarForInvalidExclamationToken(Node? postfixToken, Message message)
    {
        return postfixToken is not null &&
            postfixToken.Kind == Kind.ExclamationToken &&
            GrammarErrorOnNode(postfixToken, message);
    }

    /// <summary>Ports upstream <c>checkGrammarForInvalidDynamicName</c>.</summary>
    internal bool CheckGrammarForInvalidDynamicName(Node node, Message message)
    {
        if (!IsNonBindableDynamicName(node))
        {
            return false;
        }

        Node expression;
        if (AstApi.IsElementAccessExpression(node))
        {
            expression = AstApi.SkipParentheses(NodeCasts.AsElementAccessExpression(node).ArgumentExpression!);
        }
        else
        {
            expression = NodeAccessors.Expression(node)!;
        }

        return !AstApi.IsEntityNameExpression(expression) &&
            GrammarErrorOnNode(node, message);
    }

    private bool IsNonBindableDynamicName(Node node) =>
        AstApi.IsDynamicName(node) && !IsLateBindableName(node);

    private bool IsLateBindableName(Node node)
    {
        if (!IsLateBindableAst(node))
        {
            return false;
        }

        if (AstApi.IsComputedPropertyName(node))
        {
            return IsTypeUsableAsPropertyName(CheckComputedPropertyName(node));
        }

        return IsTypeUsableAsPropertyName(
            CheckExpressionCached(NodeCasts.AsElementAccessExpression(node).ArgumentExpression!));
    }

    private static bool IsTypeUsableAsPropertyName(Type type) =>
        (type.Flags() & TypeFlags.StringOrNumberLiteralOrUnique) != 0;

    private Type CheckComputedPropertyName(Node node)
    {
        TypeNodeLinks links = TypeNodeLinks.Get(node);
        Type resolved = links.ResolvedType ??
            GetRegularTypeOfLiteralType(CheckExpressionCached(NodeAccessors.Expression(node)!)) ??
            throw new InvalidOperationException("Computed property name has no resolved type.");
        if (links.ResolvedType is null)
        {
            links.ResolvedType = resolved;
        }

        return resolved;
    }

    private static bool IsLateBindableAst(Node node)
    {
        Node? expression = node.Kind switch
        {
            Kind.ComputedPropertyName => NodeAccessors.Expression(node),
            Kind.ElementAccessExpression => NodeCasts.AsElementAccessExpression(node).ArgumentExpression,
            _ => null,
        };
        return expression is not null && AstApi.IsEntityNameExpression(expression);
    }

    /// <summary>Ports upstream <c>checkGrammarVariableDeclarationList</c>.</summary>
    internal bool CheckGrammarVariableDeclarationList(VariableDeclarationList declarationList)
    {
        NodeList declarations = declarationList.Declarations!;
        if (CheckGrammarForDisallowedTrailingComma(declarations, DiagnosticMessages.TrailingCommaNotAllowed))
        {
            return true;
        }

        if (declarations.Nodes is not { Length: > 0 })
        {
            return GrammarErrorAtPos(
                declarationList,
                declarations.Pos(),
                declarations.End() - declarations.Pos(),
                DiagnosticMessages.VariableDeclarationListCannotBeEmpty);
        }

        NodeFlags blockScopeFlags = declarationList.Flags & NodeFlags.BlockScoped;
        if (blockScopeFlags is NodeFlags.Using or NodeFlags.AwaitUsing)
        {
            if (AstApi.IsForInStatement(declarationList.Parent!))
            {
                return GrammarErrorOnNode(
                    declarationList,
                    blockScopeFlags == NodeFlags.Using
                        ? DiagnosticMessages.TheLeftHandSideOfAForInStatementCannotBeAUsingDeclaration
                        : DiagnosticMessages.TheLeftHandSideOfAForInStatementCannotBeAnAwaitUsingDeclaration);
            }

            if ((declarationList.Flags & NodeFlags.Ambient) != 0)
            {
                return GrammarErrorOnNode(
                    declarationList,
                    blockScopeFlags == NodeFlags.Using
                        ? DiagnosticMessages.XUsingDeclarationsAreNotAllowedInAmbientContexts
                        : DiagnosticMessages.XAwaitUsingDeclarationsAreNotAllowedInAmbientContexts);
            }

            if (AstApi.IsVariableStatement(declarationList.Parent!) &&
                (AstApi.IsCaseClause(declarationList.Parent!.Parent!) ||
                 AstApi.IsDefaultClause(declarationList.Parent!.Parent!)))
            {
                return GrammarErrorOnNode(
                    declarationList,
                    blockScopeFlags == NodeFlags.Using
                        ? DiagnosticMessages.XUsingDeclarationsAreNotAllowedInCaseOrDefaultClausesUnlessContainedWithinABlock
                        : DiagnosticMessages.XAwaitUsingDeclarationsAreNotAllowedInCaseOrDefaultClausesUnlessContainedWithinABlock);
            }
        }

        if (blockScopeFlags == NodeFlags.AwaitUsing)
        {
            return CheckGrammarAwaitOrAwaitUsing(declarationList);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarAwaitOrAwaitUsing</c>.</summary>
    internal bool CheckGrammarAwaitOrAwaitUsing(Node node)
    {
        bool hasError = false;
        Node? container = GetContainingFunctionOrClassStaticBlock(node);
        if (container is not null && AstApi.IsClassStaticBlockDeclaration(container))
        {
            Message message = AstApi.IsAwaitExpression(node)
                ? DiagnosticMessages.XAwaitExpressionCannotBeUsedInsideAClassStaticBlock
                : DiagnosticMessages.XAwaitUsingStatementsCannotBeUsedInsideAClassStaticBlock;
            _ = Error(node, message);
            hasError = true;
        }
        else if ((node.Flags & NodeFlags.AwaitContext) == 0)
        {
            if (Binder.Binder.IsInTopLevelContext(node))
            {
                SourceFile sourceFile = GetGrammarSourceFile(node);
                if (!HasParseDiagnostics(sourceFile))
                {
                    TextRange span = default;
                    bool spanCalculated = false;
                    if (!IsEffectiveExternalModule(sourceFile))
                    {
                        span = Binder.Binder.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
                        spanCalculated = true;
                        Message message = AstApi.IsAwaitExpression(node)
                            ? DiagnosticMessages.XAwaitExpressionsAreOnlyAllowedAtTheTopLevelOfAFileWhenThatFileIsAModuleButThisFileHasNoImportsOrExportsConsiderAddingAnEmptyExportToMakeThisFileAModule
                            : DiagnosticMessages.XAwaitUsingStatementsAreOnlyAllowedAtTheTopLevelOfAFileWhenThatFileIsAModuleButThisFileHasNoImportsOrExportsConsiderAddingAnEmptyExportToMakeThisFileAModule;
                        _ = AddDiagnostic(AstApi.NewDiagnostic(sourceFile, span, message));
                        hasError = true;
                    }

                    switch (ModuleKind)
                    {
                        case ModuleKind.Node16:
                        case ModuleKind.Node18:
                        case ModuleKind.Node20:
                        case ModuleKind.NodeNext:
                            SourceFileMetaData sourceFileMetaData = GetSourceFileMetaData(sourceFile);
                            if (sourceFileMetaData.ImpliedNodeFormat == ModuleKind.CommonJS)
                            {
                                if (!spanCalculated)
                                {
                                    span = Binder.Binder.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
                                }

                                _ = AddDiagnostic(AstApi.NewDiagnostic(
                                    sourceFile,
                                    span,
                                    DiagnosticMessages.TheCurrentFileIsACommonJSModuleAndCannotUseAwaitAtTheTopLevel));
                                hasError = true;
                                break;
                            }

                            goto case ModuleKind.ES2022;

                        case ModuleKind.ES2022:
                        case ModuleKind.ESNext:
                        case ModuleKind.Preserve:
                        case ModuleKind.System:
                            if (LanguageVersion >= ScriptTarget.ES2017)
                            {
                                break;
                            }

                            goto default;

                        default:
                            if (!spanCalculated)
                            {
                                span = Binder.Binder.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
                            }

                            Message message = AstApi.IsAwaitExpression(node)
                                ? DiagnosticMessages.TopLevelAwaitExpressionsAreOnlyAllowedWhenTheModuleOptionIsSetToEs2022EsnextSystemNode16Node18Node20NodenextOrPreserveAndTheTargetOptionIsSetToEs2017OrHigher
                                : DiagnosticMessages.TopLevelAwaitUsingStatementsAreOnlyAllowedWhenTheModuleOptionIsSetToEs2022EsnextSystemNode16Node18Node20NodenextOrPreserveAndTheTargetOptionIsSetToEs2017OrHigher;
                            _ = AddDiagnostic(AstApi.NewDiagnostic(sourceFile, span, message));
                            hasError = true;
                            break;
                    }
                }
            }
            else
            {
                SourceFile sourceFile = GetGrammarSourceFile(node);
                if (!HasParseDiagnostics(sourceFile))
                {
                    TextRange span = Binder.Binder.GetRangeOfTokenAtPosition(sourceFile, node.Pos());
                    Message message = AstApi.IsAwaitExpression(node)
                        ? DiagnosticMessages.XAwaitExpressionsAreOnlyAllowedWithinAsyncFunctionsAndAtTheTopLevelsOfModules
                        : DiagnosticMessages.XAwaitUsingStatementsAreOnlyAllowedWithinAsyncFunctionsAndAtTheTopLevelsOfModules;
                    Diagnostic diagnostic = AstApi.NewDiagnostic(sourceFile, span, message);
                    if (container is not null && container.Kind != Kind.Constructor &&
                        !AstApi.HasSyntacticModifier(container, ModifierFlags.Async))
                    {
                        diagnostic.AddRelatedInfo(NewDiagnosticForNode(
                            container,
                            DiagnosticMessages.DidYouMeanToMarkThisFunctionAsAsync));
                    }

                    _ = AddDiagnostic(diagnostic);
                    hasError = true;
                }
            }
        }

        if (AstApi.IsAwaitExpression(node) && IsInParameterInitializerBeforeContainingFunction(node))
        {
            _ = Error(node, DiagnosticMessages.XAwaitExpressionsCannotBeUsedInAParameterInitializer);
            hasError = true;
        }

        return hasError;
    }

    private bool IsEffectiveExternalModule(SourceFile sourceFile)
    {
        ModuleKind kind = ModuleKind;
        return AstApi.IsExternalModule(sourceFile) ||
            (kind is ModuleKind.CommonJS ||
             (kind >= ModuleKind.Node16 && kind <= ModuleKind.NodeNext)) &&
            sourceFile.CommonJSModuleIndicator is not null;
    }

    private static Node? GetContainingFunctionOrClassStaticBlock(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (AstApi.IsFunctionLikeKind(current.Kind) || AstApi.IsClassStaticBlockDeclaration(current))
            {
                return current;
            }
        }

        return null;
    }

    private static bool IsInParameterInitializerBeforeContainingFunction(Node node)
    {
        bool inBindingInitializer = false;
        Node? current = node;
        while (current.Parent is not null && !AstApi.IsFunctionLikeKind(current.Parent.Kind))
        {
            if (AstApi.IsParameterDeclaration(current.Parent))
            {
                if (inBindingInitializer || ReferenceEquals(NodeAccessors.Initializer(current.Parent), current))
                {
                    return true;
                }
            }

            if (AstApi.IsBindingElement(current.Parent) &&
                ReferenceEquals(NodeAccessors.Initializer(current.Parent), current))
            {
                inBindingInitializer = true;
            }

            current = current.Parent;
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarForDisallowedBlockScopedVariableStatement</c>.</summary>
    internal bool CheckGrammarForDisallowedBlockScopedVariableStatement(VariableStatement node)
    {
        if (!ContainerAllowsBlockScopedVariable(node.Parent!))
        {
            NodeFlags blockScopeKind = GetCombinedNodeFlagsCached(node.DeclarationList!) & NodeFlags.BlockScoped;
            if (blockScopeKind != 0)
            {
                string keyword = blockScopeKind switch
                {
                    NodeFlags.Let => "let",
                    NodeFlags.Const => "const",
                    NodeFlags.Using => "using",
                    NodeFlags.AwaitUsing => "await using",
                    _ => throw new InvalidOperationException("Unknown BlockScope flag"),
                };
                _ = Error(node, DiagnosticMessages.X0DeclarationsCanOnlyBeDeclaredInsideABlock, keyword);
            }
        }

        return false;
    }

    private static bool ContainerAllowsBlockScopedVariable(Node parent)
    {
        switch (parent.Kind)
        {
            case Kind.IfStatement:
            case Kind.DoStatement:
            case Kind.WhileStatement:
            case Kind.WithStatement:
            case Kind.ForStatement:
            case Kind.ForInStatement:
            case Kind.ForOfStatement:
                return false;
            case Kind.LabeledStatement:
                return ContainerAllowsBlockScopedVariable(parent.Parent!);
            default:
                return true;
        }
    }

    /// <summary>Ports upstream <c>checkGrammarNumericLiteral</c>.</summary>
    internal void CheckGrammarNumericLiteral(NumericLiteral node)
    {
        string nodeText = GetSourceTextOfNode(node);
        bool isFractional = nodeText.Contains('.', StringComparison.Ordinal);
        bool isScientific = (node.TokenFlags & TokenFlags.Scientific) != 0;
        if (isFractional || isScientific)
        {
            return;
        }

        Number value = Number.FromString(node.Text);
        if (value.Value <= Number.MaxSafeInteger.Value)
        {
            return;
        }

        AddErrorOrSuggestion(
            false,
            NewDiagnosticForNode(
                node,
                DiagnosticMessages.NumericLiteralsWithAbsoluteValuesEqualTo253OrGreaterAreTooLargeToBeRepresentedAccuratelyAsIntegers));
    }

    /// <summary>Ports upstream <c>checkGrammarBigIntLiteral</c>.</summary>
    internal bool CheckGrammarBigIntLiteral(BigIntLiteral node)
    {
        bool literalType = AstApi.IsLiteralTypeNode(node.Parent!) ||
            (AstApi.IsPrefixUnaryExpression(node.Parent!) &&
             AstApi.IsLiteralTypeNode(node.Parent!.Parent!));
        if (!literalType && (node.Flags & NodeFlags.Ambient) == 0 &&
            LanguageVersion < ScriptTarget.ES2020)
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.BigIntLiteralsAreNotAvailableWhenTargetingLowerThanES2020);
        }

        return false;
    }

    private static string GetSourceTextOfNode(Node node)
    {
        SourceFile sourceFile = AstApi.GetSourceFileOfNode(node)!;
        int pos = ScannerApi.SkipTrivia(sourceFile.Text, node.Pos());
        return PathText.SliceUtf8(sourceFile.Text, pos, node.End());
    }

    /// <summary>Ports upstream <c>checkGrammarComputedPropertyName</c>.</summary>
    internal bool CheckGrammarComputedPropertyName(Node node)
    {
        if (node.Kind != Kind.ComputedPropertyName)
        {
            return false;
        }

        Node expression = NodeCasts.AsComputedPropertyName(node).Expression!;
        if (expression.Kind == Kind.BinaryExpression &&
            NodeCasts.AsBinaryExpression(expression).OperatorToken!.Kind == Kind.CommaToken)
        {
            return GrammarErrorOnNode(
                expression,
                DiagnosticMessages.ACommaExpressionIsNotAllowedInAComputedPropertyName);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarForGenerator</c>.</summary>
    internal bool CheckGrammarForGenerator(Node node)
    {
        IBodyBase? bodyData = NodeAccessors.BodyData(node);
        if (bodyData?.AsteriskToken is not null)
        {
            if (node.Kind is not (Kind.FunctionDeclaration or Kind.FunctionExpression or Kind.MethodDeclaration))
            {
                throw new InvalidOperationException($"Unexpected node kind {node.KindString()}.");
            }

            if ((node.Flags & NodeFlags.Ambient) != 0)
            {
                return GrammarErrorOnNode(
                    bodyData.AsteriskToken,
                    DiagnosticMessages.GeneratorsAreNotAllowedInAnAmbientContext);
            }

            if (bodyData.Body is null)
            {
                return GrammarErrorOnNode(
                    bodyData.AsteriskToken,
                    DiagnosticMessages.AnOverloadSignatureCannotBeDeclaredAsAGenerator);
            }
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarMethod</c>.</summary>
    internal bool CheckGrammarMethod(Node node)
    {
        if (CheckGrammarFunctionLikeDeclaration(node))
        {
            return true;
        }

        if (node.Kind == Kind.MethodDeclaration)
        {
            if (node.Parent!.Kind == Kind.ObjectLiteralExpression)
            {
                Node[]? modifiers = NodeAccessors.ModifierNodes(node);
                if (modifiers is not null &&
                    !(modifiers.Length == 1 && modifiers[0].Kind == Kind.AsyncKeyword))
                {
                    return GrammarErrorOnFirstToken(node, DiagnosticMessages.ModifiersCannotAppearHere);
                }

                Node? postfixToken = NodeAccessors.PostfixToken(node);
                if (CheckGrammarForInvalidQuestionMark(
                        postfixToken,
                        DiagnosticMessages.AnObjectMemberCannotBeDeclaredOptional))
                {
                    return true;
                }

                if (CheckGrammarForInvalidExclamationToken(
                        postfixToken,
                        DiagnosticMessages.ADefiniteAssignmentAssertionIsNotPermittedInThisContext))
                {
                    return true;
                }

                if (NodeAccessors.Body(node) is null)
                {
                    return GrammarErrorAtPos(
                        node,
                        node.End() - 1,
                        1,
                        DiagnosticMessages.X0Expected,
                        "{");
                }
            }

            if (CheckGrammarForGenerator(node))
            {
                return true;
            }
        }

        if (AstApi.IsClassLike(node.Parent!))
        {
            if ((node.Flags & NodeFlags.Ambient) != 0)
            {
                return CheckGrammarForInvalidDynamicName(
                    NodeAccessors.Name(node)!,
                    DiagnosticMessages.AComputedPropertyNameInAnAmbientContextMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType);
            }

            if (node.Kind == Kind.MethodDeclaration && NodeAccessors.Body(node) is null)
            {
                return CheckGrammarForInvalidDynamicName(
                    NodeAccessors.Name(node)!,
                    DiagnosticMessages.AComputedPropertyNameInAMethodOverloadMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType);
            }
        }
        else if (node.Parent!.Kind == Kind.InterfaceDeclaration)
        {
            return CheckGrammarForInvalidDynamicName(
                NodeAccessors.Name(node)!,
                DiagnosticMessages.AComputedPropertyNameInAnInterfaceMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType);
        }
        else if (node.Parent.Kind == Kind.TypeLiteral)
        {
            return CheckGrammarForInvalidDynamicName(
                NodeAccessors.Name(node)!,
                DiagnosticMessages.AComputedPropertyNameInATypeLiteralMustReferToAnExpressionWhoseTypeIsALiteralTypeOrAUniqueSymbolType);
        }

        return false;
    }

    /// <summary>Ports upstream <c>checkGrammarYieldExpression</c>.</summary>
    internal bool CheckGrammarYieldExpression(Node node)
    {
        bool hasError = false;
        if ((node.Flags & NodeFlags.YieldContext) == 0)
        {
            _ = GrammarErrorOnFirstToken(
                node,
                DiagnosticMessages.AYieldExpressionIsOnlyAllowedInAGeneratorBody);
            hasError = true;
        }

        if (IsInParameterInitializerBeforeContainingFunction(node))
        {
            _ = Error(
                node,
                DiagnosticMessages.XYieldExpressionsCannotBeUsedInAParameterInitializer);
            hasError = true;
        }

        return hasError;
    }

    /// <summary>Ports upstream <c>checkGrammarModifiers</c>.</summary>
    internal bool CheckGrammarModifiers(Node node)
    {
        if (NodeAccessors.Modifiers(node) is null)
        {
            return false;
        }

        if (ReportObviousDecoratorErrors(node) || ReportObviousModifierErrors(node))
        {
            return true;
        }

        if (AstApi.IsThisParameter(node))
        {
            return GrammarErrorOnFirstToken(
                node,
                DiagnosticMessages.NeitherDecoratorsNorModifiersMayBeAppliedToThisParameters);
        }

        NodeFlags blockScopeKind = NodeFlags.None;
        if (AstApi.IsVariableStatement(node))
        {
            blockScopeKind = NodeCasts.AsVariableStatement(node).DeclarationList!.Flags &
                NodeFlags.BlockScoped;
        }

        Node? lastStatic = null;
        Node? lastDeclare = null;
        Node? lastAsync = null;
        Node? lastOverride = null;
        Node? firstDecorator = null;
        ModifierFlags flags = ModifierFlags.None;
        bool sawExportBeforeDecorators = false;
        // Decorators and modifiers arrive in four contiguous chunks: leading decorators,
        // leading modifiers, trailing decorators, and trailing modifiers.
        bool hasLeadingDecorators = false;
        foreach (Node modifier in NodeAccessors.ModifierNodes(node) ?? [])
        {
            if (AstApi.IsDecorator(modifier))
            {
                if (!NodeCanBeDecorated(LegacyDecorators, node, node.Parent, node.Parent?.Parent))
                {
                    if (node.Kind == Kind.MethodDeclaration && !Binder.Binder.NodeIsPresent(NodeAccessors.Body(node)))
                    {
                        return GrammarErrorOnFirstToken(
                            node,
                            DiagnosticMessages.ADecoratorCanOnlyDecorateAMethodImplementationNotAnOverload);
                    }

                    return GrammarErrorOnFirstToken(node, DiagnosticMessages.DecoratorsAreNotValidHere);
                }

                if (LegacyDecorators && node.Kind is Kind.GetAccessor or Kind.SetAccessor)
                {
                    Symbol? symbol = GetSymbolOfDeclaration(node);
                    AllAccessorDeclarations accessors = GetAllAccessorDeclarationsForDeclaration(
                        node,
                        symbol?.Declarations() ?? []);
                    if (HasDecorators(accessors.FirstAccessor) && ReferenceEquals(node, accessors.SecondAccessor))
                    {
                        return GrammarErrorOnFirstToken(
                            node,
                            DiagnosticMessages.DecoratorsCannotBeAppliedToMultipleGetSlashsetAccessorsOfTheSameName);
                    }
                }

                if ((flags & ~(ModifierFlags.ExportDefault | ModifierFlags.Decorator)) != 0)
                {
                    return GrammarErrorOnNode(modifier, DiagnosticMessages.DecoratorsAreNotValidHere);
                }

                if (hasLeadingDecorators && (flags & ModifierFlags.Modifier) != 0)
                {
                    if (firstDecorator is null)
                    {
                        throw new InvalidOperationException("Expected firstDecorator to be set");
                    }

                    SourceFile sourceFile = GetGrammarSourceFile(modifier);
                    if (!HasParseDiagnostics(sourceFile))
                    {
                        Diagnostic error = Error(
                            modifier,
                            DiagnosticMessages.DecoratorsMayNotAppearAfterExportOrExportDefaultIfTheyAlsoAppearBeforeExport);
                        error.AddRelatedInfo(NewDiagnosticForNode(
                            firstDecorator,
                            DiagnosticMessages.DecoratorUsedBeforeExportHere));
                        return true;
                    }

                    return false;
                }

                flags |= ModifierFlags.Decorator;
                if ((flags & ModifierFlags.Modifier) == 0)
                {
                    hasLeadingDecorators = true;
                }
                else if ((flags & ModifierFlags.Export) != 0)
                {
                    sawExportBeforeDecorators = true;
                }

                firstDecorator ??= modifier;
                continue;
            }

            if (modifier.Kind != Kind.ReadonlyKeyword)
            {
                if (node.Kind is Kind.PropertySignature or Kind.MethodSignature)
                {
                    return GrammarErrorOnNode(
                        modifier,
                        DiagnosticMessages.X0ModifierCannotAppearOnATypeMember,
                        ScannerApi.TokenToString(modifier.Kind));
                }

                if (node.Kind == Kind.IndexSignature &&
                    (modifier.Kind != Kind.StaticKeyword || !AstApi.IsClassLike(node.Parent!)))
                {
                    return GrammarErrorOnNode(
                        modifier,
                        DiagnosticMessages.X0ModifierCannotAppearOnAnIndexSignature,
                        ScannerApi.TokenToString(modifier.Kind));
                }
            }

            if (modifier.Kind is not (Kind.InKeyword or Kind.OutKeyword or Kind.ConstKeyword) &&
                node.Kind == Kind.TypeParameter)
            {
                return GrammarErrorOnNode(
                    modifier,
                    DiagnosticMessages.X0ModifierCannotAppearOnATypeParameter,
                    ScannerApi.TokenToString(modifier.Kind));
            }

            switch (modifier.Kind)
            {
                case Kind.ConstKeyword:
                    if (node.Kind is not (Kind.EnumDeclaration or Kind.TypeParameter))
                    {
                        return GrammarErrorOnNode(
                            node,
                            DiagnosticMessages.AClassMemberCannotHaveThe0Keyword,
                            ScannerApi.TokenToString(Kind.ConstKeyword));
                    }

                    if (node.Kind == Kind.TypeParameter)
                    {
                        Node parent = node.Parent!;
                        if (!(AstApi.IsFunctionLikeDeclarationKind(parent.Kind) ||
                              AstApi.IsClassLike(parent) ||
                              AstApi.IsFunctionTypeNode(parent) ||
                              AstApi.IsConstructorTypeNode(parent) ||
                              AstApi.IsCallSignatureDeclaration(parent) ||
                              AstApi.IsConstructSignatureDeclaration(parent) ||
                              AstApi.IsMethodSignatureDeclaration(parent)))
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierCanOnlyAppearOnATypeParameterOfAFunctionMethodOrClass,
                                ScannerApi.TokenToString(modifier.Kind));
                        }
                    }

                    break;

                case Kind.OverrideKeyword:
                    if ((flags & ModifierFlags.Override) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "override");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "override",
                            "declare");
                    }

                    if ((flags & ModifierFlags.Readonly) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "override",
                            "readonly");
                    }

                    if ((flags & ModifierFlags.Accessor) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "override",
                            "accessor");
                    }

                    if ((flags & ModifierFlags.Async) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "override",
                            "async");
                    }

                    flags |= ModifierFlags.Override;
                    lastOverride = modifier;
                    break;

                case Kind.PublicKeyword:
                case Kind.ProtectedKeyword:
                case Kind.PrivateKeyword:
                {
                    string text = VisibilityToString(AstApi.ModifierToFlag(modifier.Kind));
                    if ((flags & ModifierFlags.AccessibilityModifier) != 0)
                    {
                        return GrammarErrorOnNode(modifier, DiagnosticMessages.AccessibilityModifierAlreadySeen);
                    }

                    if ((flags & ModifierFlags.Override) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            text,
                            "override");
                    }

                    if ((flags & ModifierFlags.Static) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            text,
                            "static");
                    }

                    if ((flags & ModifierFlags.Accessor) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            text,
                            "accessor");
                    }

                    if ((flags & ModifierFlags.Readonly) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            text,
                            "readonly");
                    }

                    if ((flags & ModifierFlags.Async) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            text,
                            "async");
                    }

                    if (node.Parent!.Kind is Kind.ModuleBlock or Kind.SourceFile)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAModuleOrNamespaceElement,
                            text);
                    }

                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        if (modifier.Kind == Kind.PrivateKeyword)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                                text,
                                "abstract");
                        }

                        if ((modifier.Flags & NodeFlags.Reparsed) == 0)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                                text,
                                "abstract");
                        }
                    }
                    else if (AstApi.IsPrivateIdentifierClassElementDeclaration(node))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.AnAccessibilityModifierCannotBeUsedWithAPrivateIdentifier);
                    }

                    flags |= AstApi.ModifierToFlag(modifier.Kind);
                    break;
                }

                case Kind.StaticKeyword:
                    if ((flags & ModifierFlags.Static) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "static");
                    }

                    if ((flags & ModifierFlags.Readonly) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "static",
                            "readonly");
                    }

                    if ((flags & ModifierFlags.Async) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "static",
                            "async");
                    }

                    if ((flags & ModifierFlags.Accessor) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "static",
                            "accessor");
                    }

                    if (node.Parent!.Kind is Kind.ModuleBlock or Kind.SourceFile)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAModuleOrNamespaceElement,
                            "static");
                    }

                    if (node.Kind == Kind.Parameter)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAParameter,
                            "static");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "static",
                            "abstract");
                    }

                    if ((flags & ModifierFlags.Override) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "static",
                            "override");
                    }

                    flags |= ModifierFlags.Static;
                    lastStatic = modifier;
                    break;

                case Kind.AccessorKeyword:
                    if ((flags & ModifierFlags.Accessor) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "accessor");
                    }

                    if ((flags & ModifierFlags.Readonly) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "accessor",
                            "readonly");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "accessor",
                            "declare");
                    }

                    if (node.Kind != Kind.PropertyDeclaration)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.XAccessorModifierCanOnlyAppearOnAPropertyDeclaration);
                    }

                    flags |= ModifierFlags.Accessor;
                    break;

                case Kind.ReadonlyKeyword:
                    if ((flags & ModifierFlags.Readonly) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "readonly");
                    }

                    if (node.Kind is not (Kind.PropertyDeclaration or Kind.PropertySignature or
                        Kind.IndexSignature or Kind.Parameter))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.XReadonlyModifierCanOnlyAppearOnAPropertyDeclarationOrIndexSignature);
                    }

                    if ((flags & ModifierFlags.Accessor) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "readonly",
                            "accessor");
                    }

                    flags |= ModifierFlags.Readonly;
                    break;

                case Kind.ExportKeyword:
                    if (CompilerOptions?.VerbatimModuleSyntax == Tristate.TSTrue &&
                        (node.Flags & NodeFlags.Ambient) == 0 &&
                        node.Kind is not (Kind.TypeAliasDeclaration or Kind.InterfaceDeclaration or Kind.ModuleDeclaration) &&
                        node.Parent!.Kind == Kind.SourceFile &&
                        GetEmitModuleFormatOfFile(AstApi.GetSourceFileOfNode(node)!) == ModuleKind.CommonJS)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.ATopLevelExportModifierCannotBeUsedOnValueDeclarationsInACommonJSModuleWhenVerbatimModuleSyntaxIsEnabled);
                    }

                    if ((flags & ModifierFlags.Export) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "export");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "declare");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "abstract");
                    }

                    if ((flags & ModifierFlags.Async) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "async");
                    }

                    if (AstApi.IsClassLike(node.Parent!) && !AstApi.IsJSTypeAliasDeclaration(node))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnClassElementsOfThisKind,
                            "export");
                    }

                    if (node.Kind == Kind.Parameter)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAParameter,
                            "export");
                    }

                    if (blockScopeKind == NodeFlags.Using)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAUsingDeclaration,
                            "export");
                    }

                    if (blockScopeKind == NodeFlags.AwaitUsing)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAnAwaitUsingDeclaration,
                            "export");
                    }

                    flags |= ModifierFlags.Export;
                    break;

                case Kind.DefaultKeyword:
                {
                    Node container = node.Parent!.Kind == Kind.SourceFile
                        ? node.Parent
                        : node.Parent.Parent!;
                    if (container.Kind == Kind.ModuleDeclaration && !AstApi.IsAmbientModule(container))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.ADefaultExportCanOnlyBeUsedInAnECMAScriptStyleModule);
                    }

                    if (blockScopeKind == NodeFlags.Using)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAUsingDeclaration,
                            "default");
                    }

                    if (blockScopeKind == NodeFlags.AwaitUsing)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAnAwaitUsingDeclaration,
                            "default");
                    }

                    if ((flags & ModifierFlags.Export) == 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "export",
                            "default");
                    }

                    if (sawExportBeforeDecorators)
                    {
                        return GrammarErrorOnNode(firstDecorator!, DiagnosticMessages.DecoratorsAreNotValidHere);
                    }

                    flags |= ModifierFlags.Default;
                    break;
                }

                case Kind.DeclareKeyword:
                    if ((flags & ModifierFlags.Ambient) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "declare");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0 &&
                        (modifier.Flags & NodeFlags.Reparsed) == 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "declare",
                            "abstract");
                    }

                    if ((flags & ModifierFlags.Async) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "async");
                    }

                    if ((flags & ModifierFlags.Override) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "override");
                    }

                    if (AstApi.IsClassLike(node.Parent!) && !AstApi.IsPropertyDeclaration(node))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnClassElementsOfThisKind,
                            "declare");
                    }

                    if (node.Kind == Kind.Parameter)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAParameter,
                            "declare");
                    }

                    if (blockScopeKind == NodeFlags.Using)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAUsingDeclaration,
                            "declare");
                    }

                    if (blockScopeKind == NodeFlags.AwaitUsing)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAnAwaitUsingDeclaration,
                            "declare");
                    }

                    if ((node.Parent!.Flags & NodeFlags.Ambient) != 0 &&
                        node.Parent.Kind == Kind.ModuleBlock)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.ADeclareModifierCannotBeUsedInAnAlreadyAmbientContext);
                    }

                    if (AstApi.IsPrivateIdentifierClassElementDeclaration(node))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWithAPrivateIdentifier,
                            "declare");
                    }

                    if ((flags & ModifierFlags.Accessor) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "declare",
                            "accessor");
                    }

                    flags |= ModifierFlags.Ambient;
                    lastDeclare = modifier;
                    break;

                case Kind.AbstractKeyword:
                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "abstract");
                    }

                    if (node.Kind is not (Kind.ClassDeclaration or Kind.ConstructorType))
                    {
                        if (node.Kind is not (Kind.MethodDeclaration or Kind.PropertyDeclaration or
                            Kind.GetAccessor or Kind.SetAccessor))
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.XAbstractModifierCanOnlyAppearOnAClassMethodOrPropertyDeclaration);
                        }

                        if (!(node.Parent!.Kind == Kind.ClassDeclaration &&
                              AstApi.HasSyntacticModifier(node.Parent, ModifierFlags.Abstract)))
                        {
                            Message message = node.Kind == Kind.PropertyDeclaration
                                ? DiagnosticMessages.AbstractPropertiesCanOnlyAppearWithinAnAbstractClass
                                : DiagnosticMessages.AbstractMethodsCanOnlyAppearWithinAnAbstractClass;
                            return GrammarErrorOnNode(modifier, message);
                        }

                        if ((flags & ModifierFlags.Static) != 0)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                                "static",
                                "abstract");
                        }

                        if ((flags & ModifierFlags.Private) != 0)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                                "private",
                                "abstract");
                        }

                        if ((flags & ModifierFlags.Async) != 0 && lastAsync is not null)
                        {
                            return GrammarErrorOnNode(
                                lastAsync,
                                DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                                "async",
                                "abstract");
                        }

                        if ((flags & ModifierFlags.Override) != 0 &&
                            (modifier.Flags & NodeFlags.Reparsed) == 0)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                                "abstract",
                                "override");
                        }

                        if ((flags & ModifierFlags.Accessor) != 0 &&
                            (modifier.Flags & NodeFlags.Reparsed) == 0)
                        {
                            return GrammarErrorOnNode(
                                modifier,
                                DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                                "abstract",
                                "accessor");
                        }
                    }

                    if (NodeAccessors.Name(node) is { Kind: Kind.PrivateIdentifier })
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWithAPrivateIdentifier,
                            "abstract");
                    }

                    flags |= ModifierFlags.Abstract;
                    break;

                case Kind.AsyncKeyword:
                    if ((flags & ModifierFlags.Async) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            "async");
                    }

                    if ((flags & ModifierFlags.Ambient) != 0 ||
                        (node.Parent!.Flags & NodeFlags.Ambient) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedInAnAmbientContext,
                            "async");
                    }

                    if (node.Kind == Kind.Parameter)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotAppearOnAParameter,
                            "async");
                    }

                    if ((flags & ModifierFlags.Abstract) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCannotBeUsedWith1Modifier,
                            "async",
                            "abstract");
                    }

                    flags |= ModifierFlags.Async;
                    lastAsync = modifier;
                    break;

                case Kind.InKeyword:
                case Kind.OutKeyword:
                {
                    ModifierFlags inOutFlag = modifier.Kind == Kind.InKeyword
                        ? ModifierFlags.In
                        : ModifierFlags.Out;
                    string inOutText = modifier.Kind == Kind.InKeyword ? "in" : "out";
                    Node? parent = node.Parent;
                    if (node.Kind != Kind.TypeParameter ||
                        (parent is not null &&
                         !(AstApi.IsInterfaceDeclaration(parent) ||
                           AstApi.IsClassLike(parent) ||
                           AstApi.IsTypeOrJSTypeAliasDeclaration(parent))))
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierCanOnlyAppearOnATypeParameterOfAClassInterfaceOrTypeAlias,
                            inOutText);
                    }

                    if ((flags & inOutFlag) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierAlreadySeen,
                            inOutText);
                    }

                    if ((inOutFlag & ModifierFlags.In) != 0 &&
                        (flags & ModifierFlags.Out) != 0)
                    {
                        return GrammarErrorOnNode(
                            modifier,
                            DiagnosticMessages.X0ModifierMustPrecede1Modifier,
                            "in",
                            "out");
                    }

                    flags |= inOutFlag;
                    break;
                }
            }
        }

        if (node.Kind == Kind.Constructor)
        {
            if ((flags & ModifierFlags.Static) != 0)
            {
                return GrammarErrorOnNode(
                    lastStatic!,
                    DiagnosticMessages.X0ModifierCannotAppearOnAConstructorDeclaration,
                    "static");
            }

            if ((flags & ModifierFlags.Override) != 0)
            {
                return GrammarErrorOnNode(
                    lastOverride!,
                    DiagnosticMessages.X0ModifierCannotAppearOnAConstructorDeclaration,
                    "override");
            }

            if ((flags & ModifierFlags.Async) != 0)
            {
                return GrammarErrorOnNode(
                    lastAsync!,
                    DiagnosticMessages.X0ModifierCannotAppearOnAConstructorDeclaration,
                    "async");
            }

            return false;
        }

        if (node.Kind is Kind.ImportDeclaration or Kind.JSImportDeclaration or Kind.ImportEqualsDeclaration &&
            (flags & ModifierFlags.Ambient) != 0)
        {
            return GrammarErrorOnNode(
                lastDeclare!,
                DiagnosticMessages.A0ModifierCannotBeUsedWithAnImportDeclaration,
                "declare");
        }

        if (node.Kind == Kind.Parameter &&
            (flags & ModifierFlags.ParameterPropertyModifier) != 0 &&
            AstApi.IsBindingPattern(NodeAccessors.Name(node)!))
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.AParameterPropertyMayNotBeDeclaredUsingABindingPattern);
        }

        if (node.Kind == Kind.Parameter &&
            (flags & ModifierFlags.ParameterPropertyModifier) != 0 &&
            NodeCasts.AsParameterDeclaration(node).DotDotDotToken is not null)
        {
            return GrammarErrorOnNode(
                node,
                DiagnosticMessages.AParameterPropertyCannotBeDeclaredUsingARestParameter);
        }

        if ((flags & ModifierFlags.Async) != 0)
        {
            return CheckGrammarAsyncModifier(node, lastAsync!);
        }

        return false;
    }

    /// <summary>Ports upstream <c>reportObviousModifierErrors</c>.</summary>
    internal bool ReportObviousModifierErrors(Node node)
    {
        Node? modifier = FindFirstIllegalModifier(node);
        return modifier is not null &&
            GrammarErrorOnFirstToken(modifier, DiagnosticMessages.ModifiersCannotAppearHere);
    }

    /// <summary>Returns the first modifier when it differs from the one permitted modifier kind.</summary>
    internal Node? FindFirstModifierExcept(Node node, Kind allowedModifier)
    {
        Node? modifier = FirstModifier(node);
        return modifier is not null && modifier.Kind != allowedModifier ? modifier : null;
    }

    private static Node? FirstModifier(Node node)
    {
        foreach (Node candidate in NodeAccessors.ModifierNodes(node) ?? [])
        {
            if (AstApi.IsModifierKind(candidate.Kind))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Ports upstream <c>findFirstIllegalModifier</c>.</summary>
    internal Node? FindFirstIllegalModifier(Node node)
    {
        switch (node.Kind)
        {
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.Constructor:
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
            case Kind.IndexSignature:
            case Kind.ModuleDeclaration:
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.ImportEqualsDeclaration:
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.Parameter:
            case Kind.TypeParameter:
            case Kind.JSTypeAliasDeclaration:
                return null;
            case Kind.ClassStaticBlockDeclaration:
            case Kind.PropertyAssignment:
            case Kind.ShorthandPropertyAssignment:
            case Kind.NamespaceExportDeclaration:
            case Kind.MissingDeclaration:
                return FirstModifier(node);
            default:
                if (node.Parent!.Kind is Kind.ModuleBlock or Kind.SourceFile)
                {
                    return null;
                }

                return node.Kind switch
                {
                    Kind.FunctionDeclaration => FindFirstModifierExcept(node, Kind.AsyncKeyword),
                    Kind.ClassDeclaration or Kind.ConstructorType => FindFirstModifierExcept(node, Kind.AbstractKeyword),
                    Kind.ClassExpression or Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration => FirstModifier(node),
                    Kind.VariableStatement => (NodeCasts.AsVariableStatement(node).DeclarationList!.Flags &
                        NodeFlags.Using) != 0
                        ? FindFirstModifierExcept(node, Kind.AwaitKeyword)
                        : FirstModifier(node),
                    Kind.EnumDeclaration => FindFirstModifierExcept(node, Kind.ConstKeyword),
                    _ => throw new InvalidOperationException("Unhandled case in findFirstIllegalModifier."),
                };
        }
    }

    /// <summary>Ports upstream <c>reportObviousDecoratorErrors</c>.</summary>
    internal bool ReportObviousDecoratorErrors(Node node)
    {
        Node? decorator = FindFirstIllegalDecorator(node);
        return decorator is not null &&
            GrammarErrorOnFirstToken(decorator, DiagnosticMessages.DecoratorsAreNotValidHere);
    }

    /// <summary>Ports upstream <c>findFirstIllegalDecorator</c>.</summary>
    internal Node? FindFirstIllegalDecorator(Node node)
    {
        if (!CanHaveIllegalDecorators(node.Kind))
        {
            return null;
        }

        foreach (Node modifier in NodeAccessors.ModifierNodes(node) ?? [])
        {
            if (AstApi.IsDecorator(modifier))
            {
                return modifier;
            }
        }

        return null;
    }

    private static bool CanHaveIllegalDecorators(Kind kind) => kind is
        Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment or
        Kind.FunctionDeclaration or Kind.Constructor or
        Kind.IndexSignature or Kind.ClassStaticBlockDeclaration or
        Kind.MissingDeclaration or Kind.VariableStatement or
        Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration or
        Kind.EnumDeclaration or Kind.ModuleDeclaration or
        Kind.ImportEqualsDeclaration or Kind.ImportDeclaration or Kind.JSImportDeclaration or
        Kind.NamespaceExportDeclaration or Kind.ExportDeclaration or
        Kind.ExportAssignment;

    /// <summary>Ports upstream <c>checkGrammarAsyncModifier</c>.</summary>
    internal bool CheckGrammarAsyncModifier(Node node, Node asyncModifier)
    {
        if (node.Kind is Kind.MethodDeclaration or Kind.FunctionDeclaration or
            Kind.FunctionExpression or Kind.ArrowFunction)
        {
            return false;
        }

        return GrammarErrorOnNode(
            asyncModifier,
            DiagnosticMessages.X0ModifierCannotBeUsedHere,
            "async");
    }

    private static string VisibilityToString(ModifierFlags flags)
    {
        if (flags == ModifierFlags.Private)
        {
            return "private";
        }

        if (flags == ModifierFlags.Protected)
        {
            return "protected";
        }

        return "public";
    }

    private static bool HasAbstractModifier(Node node) =>
        AstApi.HasSyntacticModifier(node, ModifierFlags.Abstract);

    private static bool HasAmbientModifier(Node node) =>
        AstApi.HasSyntacticModifier(node, ModifierFlags.Ambient);

    private static bool HasDecorators(Node? node) =>
        node is not null &&
        NodeAccessors.ModifierNodes(node) is { } modifiers &&
        Array.Exists(modifiers, AstApi.IsDecorator);

    /// <summary>Ports upstream <c>NodeCanBeDecorated</c> for syntax-level modifier validation.</summary>
    private static bool NodeCanBeDecorated(
        bool useLegacyDecorators,
        Node node,
        Node? parent,
        Node? grandparent)
    {
        if (useLegacyDecorators && NodeAccessors.Name(node) is { Kind: Kind.PrivateIdentifier })
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.ClassDeclaration:
                return true;
            case Kind.ClassExpression:
                return !useLegacyDecorators;
            case Kind.PropertyDeclaration:
                return parent is not null &&
                    (useLegacyDecorators && parent.Kind == Kind.ClassDeclaration ||
                     !useLegacyDecorators && AstApi.IsClassLike(parent) &&
                     !HasAbstractModifier(node) && !HasAmbientModifier(node));
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.MethodDeclaration:
                return parent is not null && NodeAccessors.Body(node) is not null &&
                    (useLegacyDecorators && parent.Kind == Kind.ClassDeclaration ||
                     !useLegacyDecorators && AstApi.IsClassLike(parent));
            case Kind.Parameter:
                if (!useLegacyDecorators)
                {
                    return false;
                }

                return parent is not null &&
                    NodeAccessors.Body(parent) is not null &&
                    parent.Kind is Kind.Constructor or Kind.MethodDeclaration or Kind.SetAccessor &&
                    !ReferenceEquals(GetThisParameterNode(parent), node) &&
                    grandparent is not null && grandparent.Kind == Kind.ClassDeclaration;
            default:
                return false;
        }
    }

    private readonly struct AllAccessorDeclarations
    {
        internal AllAccessorDeclarations(Node? firstAccessor, Node? secondAccessor)
        {
            FirstAccessor = firstAccessor;
            SecondAccessor = secondAccessor;
        }

        internal Node? FirstAccessor { get; }

        internal Node? SecondAccessor { get; }
    }

    private static AllAccessorDeclarations GetAllAccessorDeclarationsForDeclaration(
        Node accessor,
        Node[] declarationsOfSymbol)
    {
        if (accessor.Kind is not (Kind.GetAccessor or Kind.SetAccessor))
        {
            throw new InvalidOperationException("Unexpected node kind in GetAllAccessorDeclarationsForDeclaration.");
        }

        Kind otherKind = accessor.Kind == Kind.SetAccessor ? Kind.GetAccessor : Kind.SetAccessor;
        Node? otherAccessor = null;
        foreach (Node declaration in declarationsOfSymbol)
        {
            if (declaration.Kind == otherKind)
            {
                otherAccessor = declaration;
                break;
            }
        }

        Node? firstAccessor;
        Node? secondAccessor;
        if (otherAccessor is not null && otherAccessor.Pos() < accessor.Pos())
        {
            firstAccessor = otherAccessor;
            secondAccessor = accessor;
        }
        else
        {
            firstAccessor = accessor;
            secondAccessor = otherAccessor;
        }

        return new AllAccessorDeclarations(firstAccessor, secondAccessor);
    }
}
