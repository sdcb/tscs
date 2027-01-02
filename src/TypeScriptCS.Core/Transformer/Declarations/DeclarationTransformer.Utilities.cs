// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/declarations/{transform.go,util.go}.
// Apache-2.0 modifications: ports modifier flags, visibility helpers, parameter/type
// inference boundaries, and declaration-only utility functions to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using static TypeScriptCS.Ast.NodeCasts;

namespace TypeScriptCS.Transformer.Declarations;

internal sealed partial class DeclarationTransformer
{
    private const NodeBuilderFlags DeclarationEmitNodeBuilderFlags =
        NodeBuilderFlags.MultilineObjectLiterals |
        NodeBuilderFlags.WriteClassExpressionAsTypeLiteral |
        NodeBuilderFlags.UseTypeOfFunction |
        NodeBuilderFlags.UseStructuralFallback |
        NodeBuilderFlags.AllowEmptyTuple |
        NodeBuilderFlags.GenerateNamesForShadowedTypeParams |
        NodeBuilderFlags.NoTruncation;

    private bool ShouldStripInternal(Node? node)
    {
        if (!_state.StripInternal || node is null)
        {
            return false;
        }

        throw new NotSupportedException(
            "stripInternal comment filtering is outside the initial declaration-emit slice.");
    }

    private (bool CanProduceDiagnostic, SavedDiagnosticContext Saved) SetupDiagnosticContext(Node input)
    {
        bool canProduceDiagnostic = CanProduceDiagnostics(input);
        var saved = new SavedDiagnosticContext(_state.ErrorNameNode, _suppressNewDiagnosticContexts);
        bool shouldEnterSuppressNewDiagnosticContexts =
            (input.Kind == Kind.TypeLiteral || input.Kind == Kind.MappedType) &&
            input.Parent?.Kind is not (Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration);

        if (canProduceDiagnostic && !_suppressNewDiagnosticContexts)
        {
            _state.ErrorNameNode = null;
        }

        if (shouldEnterSuppressNewDiagnosticContexts)
        {
            _suppressNewDiagnosticContexts = true;
        }

        return (canProduceDiagnostic, saved);
    }

    private void RestoreDiagnosticContext(SavedDiagnosticContext saved)
    {
        _state.ErrorNameNode = saved.ErrorNameNode;
        _suppressNewDiagnosticContexts = saved.SuppressNewDiagnosticContexts;
    }

    private Node? EnsureType(Node node, bool ignorePrivate)
    {
        if (!ignorePrivate &&
            (_resolver.GetEffectiveDeclarationFlags(
                Context.ParseNode(node) ?? node,
                ModifierFlags.Private) & ModifierFlags.Private) != 0)
        {
            return null;
        }

        if (ShouldPrintWithInitializer(node))
        {
            return null;
        }

        Node? annotatedType = NodeAccessors.Type(node);
        if (!AstTools.IsExportAssignment(node) &&
            !AstTools.IsBindingElement(node) &&
            annotatedType is not null &&
            (!AstTools.IsParameterDeclaration(node) ||
             !_resolver.RequiresAddingImplicitUndefined(node, null, _enclosingDeclaration)))
        {
            if (_state.CurrentSourceFile?.IsJS() == true)
            {
                throw new NotSupportedException(
                    "JavaScript type-node remapping requires the checker node builder.");
            }

            return Vis.Visit!(annotatedType);
        }

        Node? oldErrorNameNode = _state.ErrorNameNode;
        _state.ErrorNameNode = NodeAccessors.Name(node);
        if (!_resolver.SupportsTypeInference)
        {
            _state.ErrorNameNode = oldErrorNameNode;
            throw InferenceUnavailable(node);
        }

        Node? typeNode;
        if (HasInferredType(node))
        {
            typeNode = _resolver.CreateTypeOfDeclaration(
                node,
                _enclosingDeclaration,
                DeclarationEmitNodeBuilderFlags);
        }
        else if (IsFunctionLike(node))
        {
            typeNode = _resolver.CreateReturnTypeOfSignatureDeclaration(
                node,
                _enclosingDeclaration,
                DeclarationEmitNodeBuilderFlags);
        }
        else
        {
            _state.ErrorNameNode = oldErrorNameNode;
            throw new InvalidOperationException(
                "Node cannot receive an inferred declaration type: " + node.KindString());
        }

        _state.ErrorNameNode = oldErrorNameNode;
        return typeNode ?? Nodes.NewKeywordTypeNode(Kind.AnyKeyword);
    }

    private bool ShouldPrintWithInitializer(Node node)
    {
        return CanHaveLiteralInitializer(_resolver, node) &&
            NodeAccessors.Initializer(node) is not null &&
            _resolver.IsLiteralConstDeclaration(Context.MostOriginal(node)!);
    }

    private Node? EnsureNoInitializer(Node node)
    {
        if (!ShouldPrintWithInitializer(node))
        {
            return null;
        }

        Node initializer = NodeAccessors.Initializer(node)!;
        Node unwrappedInitializer = UnwrapParenthesizedExpression(initializer);
        if (!IsPrimitiveLiteralValue(unwrappedInitializer, true))
        {
            _tracker.ReportInferenceFallback(node);
        }

        if (!_resolver.SupportsTypeInference)
        {
            throw InferenceUnavailable(node);
        }

        return _resolver.CreateLiteralConstValue(Context.ParseNode(node)!);
    }

    private NodeList? EnsureTypeParams(Node node, NodeList? parameters)
    {
        if ((_resolver.GetEffectiveDeclarationFlags(
                Context.ParseNode(node) ?? node,
                ModifierFlags.Private) & ModifierFlags.Private) != 0)
        {
            return null;
        }

        NodeList? typeParameters = Vis.VisitNodes(parameters);
        if (typeParameters is not null)
        {
            return typeParameters;
        }

        Node? oldErrorNameNode = _state.ErrorNameNode;
        _state.ErrorNameNode = NodeAccessors.Name(node);
        IFunctionLikeBase? data = NodeAccessors.FunctionLikeData(node);
        if (data?.FullSignature is not null)
        {
            if (!_resolver.SupportsTypeInference)
            {
                _state.ErrorNameNode = oldErrorNameNode;
                throw InferenceUnavailable(node);
            }

            Node[]? nodes = _resolver.CreateTypeParametersOfSignatureDeclaration(
                node,
                _enclosingDeclaration,
                DeclarationEmitNodeBuilderFlags);
            if (nodes is not null)
            {
                typeParameters = Nodes.NewNodeList(nodes);
                typeParameters.Loc = node.Loc;
            }
        }

        _state.ErrorNameNode = oldErrorNameNode;
        return typeParameters;
    }

    private NodeList UpdateParamList(Node node, NodeList parameters)
    {
        Node[] parameterNodes = parameters.Nodes ?? [];
        if ((_resolver.GetEffectiveDeclarationFlags(
                Context.ParseNode(node) ?? node,
                ModifierFlags.Private) & ModifierFlags.Private) != 0 ||
            parameterNodes.Length == 0)
        {
            return Nodes.NewNodeList([]);
        }

        var results = new Node[parameterNodes.Length];
        for (int index = 0; index < parameterNodes.Length; index++)
        {
            results[index] = EnsureParameter(AsParameterDeclaration(parameterNodes[index]));
        }

        return Nodes.NewNodeList(results);
    }

    private Node EnsureParameter(ParameterDeclaration parameter)
    {
        Node? questionToken = null;
        if (_resolver.IsOptionalParameter(parameter.AsNode()))
        {
            questionToken = parameter.QuestionToken ?? Nodes.NewToken(Kind.QuestionToken);
        }

        return Nodes.UpdateParameterDeclaration(
            parameter,
            null,
            parameter.DotDotDotToken,
            _bindingNameVisitor.VisitNode(parameter.Name),
            questionToken,
            EnsureType(parameter.AsNode(), true),
            EnsureNoInitializer(parameter.AsNode()));
    }

    private Node? VisitBindingName(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.OmittedExpression:
                return node;
            case Kind.ArrayBindingPattern:
            case Kind.ObjectBindingPattern:
                return node.VisitEachChild(_bindingNameVisitor);
            case Kind.BindingElement:
                var bindingElement = (BindingElement)node;
                if (bindingElement.PropertyName is not null &&
                    bindingElement.PropertyName.Kind == Kind.ComputedPropertyName &&
                    NodeAccessors.Expression(bindingElement.PropertyName) is { } expression &&
                    AstTools.IsEntityNameExpression(expression))
                {
                    CheckEntityNameVisibility(expression, _enclosingDeclaration);
                }

                return Nodes.UpdateBindingElement(
                    bindingElement,
                    bindingElement.DotDotDotToken,
                    bindingElement.PropertyName,
                    _bindingNameVisitor.VisitNode(bindingElement.Name),
                    null);
            default:
                return node;
        }
    }

    private ModifierList? EnsureModifiers(Node node)
    {
        Node parseNode = Context.ParseNode(node) ?? node;
        ModifierFlags currentFlags = AstTools.GetCombinedModifierFlags(parseNode) & ModifierFlags.All;
        ModifierFlags newFlags = EnsureModifierFlags(node);
        if (currentFlags == newFlags)
        {
            ModifierList? modifiers = NodeAccessors.Modifiers(node);
            if (modifiers is null)
            {
                return null;
            }

            if (CanReuseModifierNodes(modifiers.Nodes))
            {
                if (modifiers.Nodes is null)
                {
                    return Nodes.NewModifierList(null);
                }

                var kept = new List<Node>(modifiers.Nodes.Length);
                foreach (Node modifier in modifiers.Nodes)
                {
                    if (AstTools.IsModifierKind(modifier.Kind))
                    {
                        kept.Add(modifier);
                    }
                }

                return Nodes.NewModifierList(kept.ToArray());
            }
        }

        Node[]? result = AstTools.CreateModifiersFromModifierFlags(newFlags, Nodes.NewToken);
        if (result is null || result.Length == 0)
        {
            return null;
        }

        return Nodes.NewModifierList(result);
    }

    private ModifierFlags EnsureModifierFlags(Node node)
    {
        ModifierFlags mask = ModifierFlags.All ^
            (ModifierFlags.Public | ModifierFlags.Async | ModifierFlags.Override);
        ModifierFlags additions = ModifierFlags.None;
        if (_needsDeclare && !IsAlwaysType(node))
        {
            additions = ModifierFlags.Ambient;
        }

        bool parentIsFile = node.Parent?.Kind == Kind.SourceFile;
        if (!parentIsFile)
        {
            mask ^= ModifierFlags.Ambient;
            additions = ModifierFlags.None;
        }

        if (IsImplicitlyExportedJSDocDeclaration(node))
        {
            additions |= ModifierFlags.Export;
        }

        return MaskModifierFlags(node, mask, additions);
    }

    private void CheckEntityNameVisibility(Node entityName, Node? enclosingDeclaration)
    {
        SymbolAccessibilityResult visibilityResult = _resolver.IsEntityNameVisible(entityName, enclosingDeclaration);
        _tracker.HandleSymbolAccessibilityError(visibilityResult);
    }

    private void PreserveJsDoc(Node updated, Node original)
    {
        Context.AssignCommentRange(updated, original);
    }

    private void PreservePartialJsDoc(Node updated, Node original)
    {
        if ((original.Flags & NodeFlags.Reparsed) == 0)
        {
            return;
        }

        throw new NotSupportedException(
            "Partial JSDoc serialization on reparsed nodes is outside the initial declaration-emit slice.");
    }

    private Node? RewriteModuleSpecifier(Node parent, Node? input)
    {
        if (input is null)
        {
            return null;
        }

        _resultHasExternalModuleIndicator =
            _resultHasExternalModuleIndicator ||
            (parent.Kind != Kind.ModuleDeclaration && parent.Kind != Kind.ImportType);
        return input;
    }

    private static bool NeedsScopeMarker(Node result)
    {
        return !AstTools.IsAnyImportOrReExport(result) &&
            !AstTools.IsExportAssignment(result) &&
            !AstTools.HasSyntacticModifier(result, ModifierFlags.Export) &&
            !AstTools.IsAmbientModule(result);
    }

    private static bool CanHaveLiteralInitializer(IDeclarationEmitResolver resolver, Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
                return (resolver.GetEffectiveDeclarationFlags(node, ModifierFlags.Private) &
                    ModifierFlags.Private) == 0;
            case Kind.Parameter:
            case Kind.VariableDeclaration:
                return true;
            default:
                return false;
        }
    }

    private static bool CanProduceDiagnostics(Node node)
    {
        return AstTools.IsVariableDeclaration(node) ||
            AstTools.IsPropertyDeclaration(node) ||
            AstTools.IsPropertySignatureDeclaration(node) ||
            AstTools.IsBindingElement(node) ||
            AstTools.IsSetAccessorDeclaration(node) ||
            AstTools.IsGetAccessorDeclaration(node) ||
            AstTools.IsConstructSignatureDeclaration(node) ||
            AstTools.IsCallSignatureDeclaration(node) ||
            AstTools.IsMethodDeclaration(node) ||
            AstTools.IsMethodSignatureDeclaration(node) ||
            AstTools.IsFunctionDeclaration(node) ||
            AstTools.IsParameterDeclaration(node) ||
            AstTools.IsTypeParameterDeclaration(node) ||
            AstTools.IsExpressionWithTypeArguments(node) ||
            (AstTools.IsTypeReferenceNode(node) &&
             node.Parent is not null &&
             AstTools.IsHeritageClause(node.Parent) &&
             node.Parent.Parent is not null &&
             !AstTools.IsClassExpression(node.Parent.Parent)) ||
            AstTools.IsImportEqualsDeclaration(node) ||
            AstTools.IsTypeAliasDeclaration(node) ||
            AstTools.IsJSTypeAliasDeclaration(node) ||
            AstTools.IsConstructorDeclaration(node) ||
            AstTools.IsIndexSignatureDeclaration(node) ||
            AstTools.IsPropertyAccessExpression(node) ||
            AstTools.IsElementAccessExpression(node) ||
            AstTools.IsBinaryExpression(node) ||
            AstTools.IsCallExpression(node);
    }

    private static bool CanReuseModifierNodes(Node[]? nodes)
    {
        if (nodes is null)
        {
            return true;
        }

        foreach (Node node in nodes)
        {
            if (AstTools.IsModifierKind(node.Kind) && (node.Flags & NodeFlags.Reparsed) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDeclarationAndNotVisible(
        EmitContext emitContext,
        IDeclarationEmitResolver resolver,
        Node input)
    {
        Node node = emitContext.ParseNode(input) ?? input;
        switch (node.Kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.ModuleDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.ClassDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.EnumDeclaration:
                return !resolver.IsDeclarationVisible(node);
            case Kind.VariableDeclaration:
                return !GetBindingNameVisible(resolver, node);
            case Kind.ImportEqualsDeclaration:
            case Kind.ImportDeclaration:
            case Kind.JSImportDeclaration:
            case Kind.ExportDeclaration:
            case Kind.ExportAssignment:
                return false;
            case Kind.ClassStaticBlockDeclaration:
                return true;
            default:
                return false;
        }
    }

    private static bool GetBindingNameVisible(IDeclarationEmitResolver resolver, Node element)
    {
        if (AstTools.IsOmittedExpression(element))
        {
            return false;
        }

        Node? name = NodeAccessors.Name(element);
        if (name is null)
        {
            return false;
        }

        if (AstTools.IsBindingPattern(name))
        {
            Node[] elements = ((BindingPattern)name).Elements?.Nodes ?? [];
            foreach (Node child in elements)
            {
                if (GetBindingNameVisible(resolver, child))
                {
                    return true;
                }
            }

            return false;
        }

        return resolver.IsDeclarationVisible(element);
    }

    private static bool IsEnclosingDeclaration(Node node)
    {
        return AstTools.IsSourceFile(node) ||
            AstTools.IsTypeAliasDeclaration(node) ||
            AstTools.IsJSTypeAliasDeclaration(node) ||
            AstTools.IsModuleDeclaration(node) ||
            AstTools.IsClassDeclaration(node) ||
            AstTools.IsInterfaceDeclaration(node) ||
            IsFunctionLike(node) ||
            AstTools.IsIndexSignatureDeclaration(node) ||
            AstTools.IsMappedTypeNode(node) ||
            AstTools.IsVariableDeclaration(node);
    }

    private static bool IsAlwaysType(Node node)
    {
        return node.Kind == Kind.InterfaceDeclaration;
    }

    private static ModifierFlags MaskModifierFlags(
        Node node,
        ModifierFlags modifierMask,
        ModifierFlags modifierAdditions)
    {
        ModifierFlags flags = (AstTools.GetCombinedModifierFlags(node) & modifierMask) | modifierAdditions;
        if ((flags & ModifierFlags.Default) != 0 && (flags & ModifierFlags.Export) == 0)
        {
            flags ^= ModifierFlags.Export;
        }

        if ((flags & ModifierFlags.Default) != 0 && (flags & ModifierFlags.Ambient) != 0)
        {
            flags ^= ModifierFlags.Ambient;
        }

        return flags;
    }

    private static bool IsImplicitlyExportedJSDocDeclaration(Node node)
    {
        if (node.Parent is null ||
            !AstTools.IsSourceFile(node.Parent) ||
            !AstTools.IsExternalOrCommonJSModule(node.Parent.AsSourceFile()))
        {
            return false;
        }

        if (AstTools.IsJSTypeAliasDeclaration(node))
        {
            return true;
        }

        return AstTools.IsModuleDeclaration(node) && (node.Flags & NodeFlags.Reparsed) != 0;
    }

    private static bool IsPrivateMethodTypeParameter(
        IDeclarationEmitResolver resolver,
        TypeParameterDeclaration node)
    {
        return node.Parent?.Kind == Kind.MethodDeclaration &&
            (resolver.GetEffectiveDeclarationFlags(node.Parent, ModifierFlags.Private) &
             ModifierFlags.Private) != 0;
    }

    private static bool IsLateVisibilityPaintedStatement(Node node)
    {
        return node.Kind is
            Kind.ImportDeclaration or
            Kind.JSImportDeclaration or
            Kind.ImportEqualsDeclaration or
            Kind.VariableStatement or
            Kind.ClassDeclaration or
            Kind.FunctionDeclaration or
            Kind.ModuleDeclaration or
            Kind.TypeAliasDeclaration or
            Kind.JSTypeAliasDeclaration or
            Kind.InterfaceDeclaration or
            Kind.EnumDeclaration;
    }

    private static bool IsFunctionLike(Node node) => AstTools.IsFunctionLikeKind(node.Kind);

    private static bool HasInferredType(Node node)
    {
        return node.Kind is
            Kind.Parameter or
            Kind.PropertySignature or
            Kind.PropertyDeclaration or
            Kind.BindingElement or
            Kind.PropertyAccessExpression or
            Kind.ElementAccessExpression or
            Kind.BinaryExpression or
            Kind.CallExpression or
            Kind.VariableDeclaration or
            Kind.ExportAssignment or
            Kind.PropertyAssignment or
            Kind.ShorthandPropertyAssignment or
            Kind.JSDocParameterTag or
            Kind.JSDocPropertyTag;
    }

    private static bool IsPrimitiveLiteralValue(Node node, bool includeBigInt)
    {
        switch (node.Kind)
        {
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NumericLiteral:
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return true;
            case Kind.BigIntLiteral:
                return includeBigInt;
            case Kind.PrefixUnaryExpression:
                var prefix = (PrefixUnaryExpression)node;
                if (prefix.Operator == Kind.MinusToken)
                {
                    return prefix.Operand?.Kind == Kind.NumericLiteral ||
                        (includeBigInt && prefix.Operand?.Kind == Kind.BigIntLiteral);
                }

                if (prefix.Operator == Kind.PlusToken)
                {
                    return prefix.Operand?.Kind == Kind.NumericLiteral;
                }

                return false;
            default:
                return false;
        }
    }

    private static Node UnwrapParenthesizedExpression(Node node)
    {
        while (node.Kind == Kind.ParenthesizedExpression)
        {
            node = NodeAccessors.Expression(node) ?? node;
        }

        return node;
    }

    private static bool HasAnyBindingInitializers(BindingPattern bindingPattern)
    {
        Node[] elements = bindingPattern.Elements?.Nodes ?? [];
        foreach (Node element in elements)
        {
            if (element is not BindingElement bindingElement)
            {
                continue;
            }

            if (bindingElement.Initializer is not null)
            {
                return true;
            }

            if (bindingElement.Name is not null &&
                AstTools.IsBindingPattern(bindingElement.Name) &&
                HasAnyBindingInitializers((BindingPattern)bindingElement.Name))
            {
                return true;
            }
        }

        return false;
    }

    private static Node? GetThisParameter(Node input)
    {
        Node[] parameters = NodeAccessors.FunctionLikeData(input)?.Parameters?.Nodes ?? [];
        foreach (Node parameter in parameters)
        {
            if (AstTools.IsThisParameter(parameter))
            {
                return parameter;
            }
        }

        return null;
    }

    private static Node? GetHeritageClauseElementName(Node node)
    {
        if (node is TypeReferenceNode typeReference)
        {
            return typeReference.TypeName;
        }

        return node is ExpressionWithTypeArguments expression ? expression.Expression : null;
    }

    private static bool IsLiteralImportTypeNode(Node node)
    {
        return node is ImportTypeNode
        {
            Argument: LiteralTypeNode { Literal.Kind: Kind.StringLiteral },
        };
    }

    private static NotSupportedException InferenceUnavailable(Node node)
    {
        return new NotSupportedException(
            "Declaration emit requires checker type inference for " + node.KindString() +
            "; add an explicit type annotation or enable a checker-backed resolver.");
    }

    private static NotSupportedException UnsupportedDeclaration(Node node)
    {
        return new NotSupportedException(
            "Declaration emit for " + node.KindString() +
            " is outside the initial explicit-annotation declaration-emit slice.");
    }
}
