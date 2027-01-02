// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/declarations/transform.go
// (visitDeclarationSubtree and declaration/member/type transforms).
// Apache-2.0 modifications: ports the declaration subtree and member/type visitors
// to the shared C# AST and emit context.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using static TypeScriptCS.Ast.NodeCasts;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Transformer.Declarations;

internal sealed partial class DeclarationTransformer
{
    private Node? VisitDeclarationSubtree(Node input)
    {
        if (ShouldStripInternal(input))
        {
            return null;
        }

        if (AstTools.IsDeclaration(input))
        {
            if (IsDeclarationAndNotVisible(Context, _resolver, input))
            {
                return null;
            }

            if (AstTools.HasDynamicName(input))
            {
                Node? name = NodeAccessors.Name(input);
                Node? expression = name is null ? null : NodeAccessors.Expression(name);
                if (expression is null ||
                    !_resolver.IsLateBound(Context.ParseNode(input)!) ||
                    !AstTools.IsEntityNameExpression(expression))
                {
                    return null;
                }
            }
        }

        if (IsFunctionLike(input) && _resolver.IsImplementationOfOverload(input))
        {
            return null;
        }

        if (input.Kind == Kind.SemicolonClassElement)
        {
            return null;
        }

        if (input is HeritageClause heritageClause)
        {
            Node[] types = heritageClause.Types?.Nodes ?? [];
            if (types.Length == 0 || (types.Length == 1 && BinderApi.NodeIsMissing(types[0])))
            {
                return null;
            }
        }

        Node? previousEnclosingDeclaration = _enclosingDeclaration;
        if (IsEnclosingDeclaration(input))
        {
            _enclosingDeclaration = input;
        }

        (bool canProduceDiagnostic, SavedDiagnosticContext savedDiagnostic) = SetupDiagnosticContext(input);
        Node? result;
        switch (input.Kind)
        {
            case Kind.MappedType:
                result = TransformMappedTypeNode(AsMappedTypeNode(input));
                break;
            case Kind.HeritageClause:
                result = TransformHeritageClause(AsHeritageClause(input));
                break;
            case Kind.MethodSignature:
                result = TransformMethodSignatureDeclaration(AsMethodSignatureDeclaration(input));
                break;
            case Kind.MethodDeclaration:
                result = TransformMethodDeclaration(AsMethodDeclaration(input));
                break;
            case Kind.ConstructSignature:
                result = TransformConstructSignatureDeclaration(AsConstructSignatureDeclaration(input));
                break;
            case Kind.Constructor:
                result = TransformConstructorDeclaration(AsConstructorDeclaration(input));
                break;
            case Kind.GetAccessor:
                result = TransformGetAccessorDeclaration(AsGetAccessorDeclaration(input));
                break;
            case Kind.SetAccessor:
                result = TransformSetAccessorDeclaration(AsSetAccessorDeclaration(input));
                break;
            case Kind.PropertyDeclaration:
                result = TransformPropertyDeclaration(AsPropertyDeclaration(input));
                break;
            case Kind.PropertySignature:
                result = TransformPropertySignatureDeclaration(AsPropertySignatureDeclaration(input));
                break;
            case Kind.CallSignature:
                result = TransformCallSignatureDeclaration(AsCallSignatureDeclaration(input));
                break;
            case Kind.IndexSignature:
                result = TransformIndexSignatureDeclaration(AsIndexSignatureDeclaration(input));
                break;
            case Kind.VariableDeclaration:
                result = TransformVariableDeclaration(AsVariableDeclaration(input));
                break;
            case Kind.TypeParameter:
                result = TransformTypeParameterDeclaration(AsTypeParameterDeclaration(input));
                break;
            case Kind.ExpressionWithTypeArguments:
                result = TransformExpressionWithTypeArguments(AsExpressionWithTypeArguments(input));
                break;
            case Kind.TypeReference:
                result = TransformTypeReference(AsTypeReferenceNode(input));
                break;
            case Kind.ConditionalType:
                result = TransformConditionalTypeNode(AsConditionalTypeNode(input));
                break;
            case Kind.FunctionType:
                result = TransformFunctionTypeNode(AsFunctionTypeNode(input));
                break;
            case Kind.ConstructorType:
                result = TransformConstructorTypeNode(AsConstructorTypeNode(input));
                break;
            case Kind.ImportType:
                result = TransformImportTypeNode(AsImportTypeNode(input));
                break;
            case Kind.TypeQuery:
                if (AsTypeQueryNode(input).ExprName is { } exprName)
                {
                    CheckEntityNameVisibility(exprName, _enclosingDeclaration);
                }

                result = Vis.VisitEachChild(input);
                break;
            case Kind.QualifiedName:
                if (AsQualifiedName(input).Right is { Kind: Kind.PrivateIdentifier })
                {
                    throw new NotSupportedException(
                        "Private-member declaration diagnostics require the checker diagnostic slice.");
                }

                result = Vis.VisitEachChild(input);
                break;
            case Kind.TupleType:
                result = Vis.VisitEachChild(input);
                if (result is not null &&
                    TransformerUtilities.IsOriginalNodeSingleLine(Context, input))
                {
                    Context.AddEmitFlags(result, EmitFlags.SingleLine);
                }

                break;
            case Kind.JSDocTypeExpression:
            case Kind.JSDocTypeLiteral:
            case Kind.JSDocPropertyTag:
            case Kind.JSDocAllType:
            case Kind.JSDocNullableType:
            case Kind.JSDocNonNullableType:
            case Kind.JSDocOptionalType:
            case Kind.JSDocVariadicType:
                throw UnsupportedDeclaration(input);
            default:
                result = Vis.VisitEachChild(input);
                break;
        }

        if (result is not null && canProduceDiagnostic && AstTools.HasDynamicName(input))
        {
            CheckName(input);
        }

        RestoreDiagnosticContext(savedDiagnostic);
        _enclosingDeclaration = previousEnclosingDeclaration;
        return result;
    }

    private void CheckName(Node node)
    {
        Node? oldErrorName = _state.ErrorNameNode;
        _state.ErrorNameNode = NodeAccessors.Name(node);
        Node? name = NodeAccessors.Name(node);
        Node? expression = name is null ? null : NodeAccessors.Expression(name);
        if (expression is not null)
        {
            CheckEntityNameVisibility(expression, _enclosingDeclaration);
        }

        _state.ErrorNameNode = oldErrorName;
    }

    private Node TransformMappedTypeNode(MappedTypeNode input)
    {
        Node typeNode = input.Type is null
            ? Nodes.NewKeywordTypeNode(Kind.AnyKeyword)
            : Vis.Visit!(input.Type) ?? Nodes.NewKeywordTypeNode(Kind.AnyKeyword);
        return Nodes.UpdateMappedTypeNode(
            input,
            input.ReadonlyToken,
            Vis.Visit!(input.TypeParameter),
            Vis.Visit!(input.NameType),
            input.QuestionToken,
            typeNode,
            null);
    }

    private Node? TransformHeritageClause(HeritageClause clause)
    {
        Node[] clauseTypes = clause.Types?.Nodes ?? [];
        var retained = new List<Node>(clauseTypes.Length);
        foreach (Node type in clauseTypes)
        {
            Node? name = GetHeritageClauseElementName(type);
            if ((name is not null && (AstTools.IsEntityName(name) || AstTools.IsEntityNameExpression(name))) ||
                (clause.Token == Kind.ExtendsKeyword &&
                 type is ExpressionWithTypeArguments &&
                 NodeAccessors.Expression(type)?.Kind == Kind.NullKeyword))
            {
                retained.Add(type);
            }
        }

        if (retained.Count == 0)
        {
            return null;
        }

        if (retained.Count == clauseTypes.Length)
        {
            return Vis.VisitEachChild(clause.AsNode());
        }

        return Nodes.UpdateHeritageClause(
            clause,
            clause.Token,
            Vis.VisitNodes(Nodes.NewNodeList(retained.ToArray())));
    }

    private Node TransformImportTypeNode(ImportTypeNode input)
    {
        if (!IsLiteralImportTypeNode(input.AsNode()))
        {
            return input.AsNode();
        }

        var argument = (LiteralTypeNode)input.Argument!;
        return Nodes.UpdateImportTypeNode(
            input,
            input.IsTypeOf,
            Nodes.UpdateLiteralTypeNode(
                argument,
                RewriteModuleSpecifier(input.AsNode(), argument.Literal!)),
            input.Attributes,
            input.Qualifier,
            Vis.VisitNodes(input.TypeArguments));
    }

    private Node TransformConstructorTypeNode(ConstructorTypeNode input)
    {
        return Nodes.UpdateConstructorTypeNode(
            input,
            EnsureModifiers(input.AsNode()),
            Vis.VisitNodes(input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            Vis.Visit!(input.Type));
    }

    private Node TransformFunctionTypeNode(FunctionTypeNode input)
    {
        return Nodes.UpdateFunctionTypeNode(
            input,
            Vis.VisitNodes(input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            Vis.Visit!(input.Type));
    }

    private Node TransformConditionalTypeNode(ConditionalTypeNode input)
    {
        Node? checkType = Vis.Visit!(input.CheckType);
        Node? extendsType = Vis.Visit!(input.ExtendsType);
        Node? oldEnclosingDeclaration = _enclosingDeclaration;
        _enclosingDeclaration = input.TrueType;
        Node? trueType = Vis.Visit!(input.TrueType);
        _enclosingDeclaration = oldEnclosingDeclaration;
        Node? falseType = Vis.Visit!(input.FalseType);
        return Nodes.UpdateConditionalTypeNode(input, checkType, extendsType, trueType, falseType);
    }

    private Node? TransformTypeReference(TypeReferenceNode input)
    {
        if (input.TypeName is not null)
        {
            CheckEntityNameVisibility(input.TypeName, _enclosingDeclaration);
        }

        return Vis.VisitEachChild(input.AsNode());
    }

    private Node? TransformExpressionWithTypeArguments(ExpressionWithTypeArguments input)
    {
        if (input.Expression is not null &&
            (AstTools.IsEntityName(input.Expression) || AstTools.IsEntityNameExpression(input.Expression)))
        {
            CheckEntityNameVisibility(input.Expression, _enclosingDeclaration);
        }

        return Vis.VisitEachChild(input.AsNode());
    }

    private Node TransformTypeParameterDeclaration(TypeParameterDeclaration input)
    {
        if (IsPrivateMethodTypeParameter(_resolver, input) &&
            (input.DefaultType is not null || input.Constraint is not null))
        {
            return Nodes.UpdateTypeParameterDeclaration(
                input,
                input.Modifiers,
                input.Name,
                null,
                input.Expression,
                null);
        }

        return Vis.VisitEachChild(input.AsNode())!;
    }

    private Node TransformVariableDeclaration(VariableDeclaration input)
    {
        if (_state.CurrentSourceFile?.CommonJSModuleIndicator is not null &&
            AstTools.IsVariableDeclarationInitializedToRequire(input.AsNode()))
        {
            throw new NotSupportedException(
                "CommonJS require variable rewriting is outside the initial declaration-emit slice.");
        }

        if (input.Name is not null &&
            AstTools.IsBindingPattern(input.Name) &&
            HasAnyBindingInitializers((BindingPattern)input.Name))
        {
            throw new NotSupportedException(
                "Binding-pattern initializer declaration emit requires checker type inference.");
        }

        _suppressNewDiagnosticContexts = true;
        return Nodes.UpdateVariableDeclaration(
            input,
            _bindingNameVisitor.VisitNode(input.Name),
            null,
            EnsureType(input.AsNode(), false),
            EnsureNoInitializer(input.AsNode()));
    }

    private Node TransformIndexSignatureDeclaration(IndexSignatureDeclaration input)
    {
        Node typeNode = Vis.Visit!(input.Type) ?? Nodes.NewKeywordTypeNode(Kind.AnyKeyword);
        return Nodes.UpdateIndexSignatureDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            UpdateParamList(input.AsNode(), input.Parameters!),
            typeNode);
    }

    private Node TransformCallSignatureDeclaration(CallSignatureDeclaration input)
    {
        return Nodes.UpdateCallSignatureDeclaration(
            input,
            EnsureTypeParams(input.AsNode(), input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            EnsureType(input.AsNode(), false));
    }

    private Node? TransformPropertySignatureDeclaration(PropertySignatureDeclaration input)
    {
        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        Node result = Nodes.UpdatePropertySignatureDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            input.PostfixToken,
            EnsureType(input.AsNode(), false),
            EnsureNoInitializer(input.AsNode()));
        PreservePartialJsDoc(result, input.AsNode());
        return result;
    }

    private Node? TransformPropertyDeclaration(PropertyDeclaration input)
    {
        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        Node? postfixToken = input.PostfixToken;
        if (postfixToken is not null && postfixToken.Kind == Kind.ExclamationToken)
        {
            postfixToken = null;
        }

        return Nodes.UpdatePropertyDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            postfixToken,
            EnsureType(input.AsNode(), false),
            EnsureNoInitializer(input.AsNode()));
    }

    private Node? TransformSetAccessorDeclaration(SetAccessorDeclaration input)
    {
        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        bool isPrivate = (_resolver.GetEffectiveDeclarationFlags(
            Context.ParseNode(input.AsNode())!,
            ModifierFlags.Private) & ModifierFlags.Private) != 0;
        return Nodes.UpdateSetAccessorDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            null,
            UpdateAccessorParamList(input.AsNode(), isPrivate),
            null,
            null,
            null);
    }

    private Node? TransformGetAccessorDeclaration(GetAccessorDeclaration input)
    {
        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        bool isPrivate = (_resolver.GetEffectiveDeclarationFlags(
            Context.ParseNode(input.AsNode())!,
            ModifierFlags.Private) & ModifierFlags.Private) != 0;
        return Nodes.UpdateGetAccessorDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            null,
            UpdateAccessorParamList(input.AsNode(), isPrivate),
            EnsureType(input.AsNode(), false),
            null,
            null);
    }

    private NodeList UpdateAccessorParamList(Node input, bool isPrivate)
    {
        var newParams = new List<Node>();
        if (!isPrivate)
        {
            if (GetThisParameter(input) is { } thisParam)
            {
                newParams.Add(EnsureParameter(AsParameterDeclaration(thisParam)));
            }
        }

        if (input is SetAccessorDeclaration setAccessor)
        {
            Node? valueParam = null;
            Node[] parameters = setAccessor.Parameters?.Nodes ?? [];
            if (!isPrivate)
            {
                if (newParams.Count == 1 && parameters.Length >= 2)
                {
                    valueParam = EnsureParameter(AsParameterDeclaration(parameters[1]));
                }
                else if (newParams.Count == 0 && parameters.Length >= 1)
                {
                    valueParam = EnsureParameter(AsParameterDeclaration(parameters[0]));
                }
            }

            if (valueParam is null)
            {
                Node? typeNode = isPrivate ? null : Nodes.NewKeywordTypeNode(Kind.AnyKeyword);
                valueParam = Nodes.NewParameterDeclaration(
                    null,
                    null,
                    Nodes.NewIdentifier("value"),
                    null,
                    typeNode,
                    null);
            }

            newParams.Add(valueParam);
        }

        return Nodes.NewNodeList(newParams.ToArray());
    }

    private Node TransformConstructorDeclaration(ConstructorDeclaration input)
    {
        return Nodes.UpdateConstructorDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            null,
            UpdateParamList(input.AsNode(), input.Parameters!),
            null,
            null,
            null);
    }

    private Node TransformConstructSignatureDeclaration(ConstructSignatureDeclaration input)
    {
        return Nodes.UpdateConstructSignatureDeclaration(
            input,
            EnsureTypeParams(input.AsNode(), input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            EnsureType(input.AsNode(), false));
    }

    private Node? OmitPrivateMethodType(Node input)
    {
        Symbol? symbol = NodeAccessors.DeclarationData(input)?.Symbol;
        Node[]? declarations = symbol?.Declarations();
        if (declarations is { Length: > 0 } && !ReferenceEquals(declarations[0], input))
        {
            return null;
        }

        Node result;
        if (AstTools.IsMethodSignatureDeclaration(input))
        {
            result = Nodes.NewPropertySignatureDeclaration(
                EnsureModifiers(input),
                NodeAccessors.Name(input),
                null,
                null,
                null);
        }
        else
        {
            result = Nodes.NewPropertyDeclaration(
                EnsureModifiers(input),
                NodeAccessors.Name(input),
                null,
                null,
                null);
        }

        PreserveJsDoc(result, input);
        return result;
    }

    private Node? TransformMethodSignatureDeclaration(MethodSignatureDeclaration input)
    {
        if ((_resolver.GetEffectiveDeclarationFlags(
                Context.ParseNode(input.AsNode())!,
                ModifierFlags.Private) & ModifierFlags.Private) != 0)
        {
            return OmitPrivateMethodType(input.AsNode());
        }

        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        return Nodes.UpdateMethodSignatureDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            input.Name,
            input.PostfixToken,
            EnsureTypeParams(input.AsNode(), input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            EnsureType(input.AsNode(), false));
    }

    private Node? TransformMethodDeclaration(MethodDeclaration input)
    {
        if ((_resolver.GetEffectiveDeclarationFlags(
                Context.ParseNode(input.AsNode())!,
                ModifierFlags.Private) & ModifierFlags.Private) != 0)
        {
            return OmitPrivateMethodType(input.AsNode());
        }

        if (input.Name is not null && AstTools.IsPrivateIdentifier(input.Name))
        {
            return null;
        }

        return Nodes.UpdateMethodDeclaration(
            input,
            EnsureModifiers(input.AsNode()),
            null,
            input.Name,
            input.PostfixToken,
            EnsureTypeParams(input.AsNode(), input.TypeParameters),
            UpdateParamList(input.AsNode(), input.Parameters!),
            EnsureType(input.AsNode(), false),
            null,
            null);
    }
}
