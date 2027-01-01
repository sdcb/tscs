// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (checkTemplateExpression,
// isTemplateLiteralContext, isTemplateLiteralContextualType, getTemplateLiteralType,
// getTemplateStringForType, isPatternLiteralPlaceholderType, isPatternLiteralType,
// checkCrossProductUnion, isConstContext, getContextualType,
// getContextualTypeForInitializerExpression, getContextualTypeForConditionalOperand,
// getContextualTypeForBinaryOperand, getContextualTypeForAssignmentExpression,
// isLiteralOfContextualType, checkExpressionWithContextualType, and literal widening),
// internal/evaluator/evaluator.go (constant expression and template evaluation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the template-expression, constant-evaluation,
// contextual-type stack, literal-freshness preservation, and template literal type slice
// for primitive expressions. Symbol/entity evaluation and structured contexts fail explicitly.

using System;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstHelpers = TypeScriptCS.Ast.Ast;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int MaxTemplateLiteralTypeLength = 50_000_000;
    private const int MaxTemplateLiteralTypeSpans = 100_000;
    private const string CrossProductTooComplexMessage =
        "Expression produces a union type that is too complex to represent.";

    /// <summary>Union of value kinds accepted by template-expression substitutions.</summary>
    internal Type? TemplateConstraintType;

    /// <summary>Interned template literal types keyed by placeholder type IDs and text segments.</summary>
    internal Dictionary<CacheHashKey, Type>? TemplateLiteralTypes;

    private readonly List<ContextualInfo> _contextualInfos = [];

    private readonly record struct ContextualInfo(Node Node, Type? Type, bool IsCache);

    /// <summary>Ports upstream <c>checkTemplateExpression</c> for supported primitive substitutions.</summary>
    internal Type CheckTemplateExpression(Node node)
    {
        TemplateExpression expression = NodeCasts.AsTemplateExpression(node);
        Node head = expression.Head
            ?? throw new InvalidOperationException("Template expression has no template head.");
        Node[] spans = expression.TemplateSpans?.Nodes
            ?? throw new InvalidOperationException("Template expression has no template spans.");
        string[] texts = new string[spans.Length + 1];
        Type[] types = new Type[spans.Length];
        texts[0] = GetTemplateLiteralText(head);

        for (int index = 0; index < spans.Length; index++)
        {
            TemplateSpan span = NodeCasts.AsTemplateSpan(spans[index]);
            Node spanExpression = span.Expression
                ?? throw new InvalidOperationException("Template span has no expression.");
            Node literal = span.Literal
                ?? throw new InvalidOperationException("Template span has no literal.");
            Type type = CheckExpression(spanExpression);
            if (MaybeTypeOfKindConsideringBaseConstraint(type, TypeFlags.ESSymbolLike))
            {
                _ = Error(
                    spanExpression,
                    DiagnosticMessages.ImplicitConversionOfASymbolToAStringWillFailAtRuntimeConsiderWrappingThisExpressionInString);
            }

            texts[index + 1] = GetTemplateLiteralText(literal);
            types[index] = IsTypeAssignableTo(type, TemplateConstraintType!) ? type : StringType!;
        }

        if (node.Parent?.Kind != Kind.TaggedTemplateExpression)
        {
            string? evaluated = EvaluateTemplateExpression(expression);
            if (evaluated is not null)
            {
                return GetFreshTypeOfLiteralType(GetStringLiteralType(evaluated));
            }
        }

        Type? contextualType = GetContextualType(node);
        if (IsConstContext(node) ||
            IsTemplateLiteralContext(node) ||
            (contextualType is not null && HasTemplateLiteralContextualType(contextualType)))
        {
            return GetTemplateLiteralType(texts, types);
        }

        return StringType!;
    }

    private static string GetTemplateLiteralText(Node node) => node switch
    {
        TemplateHead head => head.Text,
        TemplateMiddle middle => middle.Text,
        TemplateTail tail => tail.Text,
        _ => throw new InvalidOperationException($"Node kind '{node.Kind}' has no template literal text."),
    };

    /// <summary>Returns whether a template occurs in element-access or parenthesized template context.</summary>
    internal bool IsTemplateLiteralContext(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        if (parent.Kind == Kind.ParenthesizedExpression)
        {
            return IsTemplateLiteralContext(parent);
        }

        return parent.Kind == Kind.ElementAccessExpression &&
               ReferenceEquals(NodeCasts.AsElementAccessExpression(parent).ArgumentExpression, node);
    }

    private bool HasTemplateLiteralContextualType(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (HasTemplateLiteralContextualType(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return IsTemplateLiteralContextualType(type);
    }

    private bool IsTemplateLiteralContextualType(Type type)
    {
        if ((type.Flags() & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral)) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.InstantiableNonPrimitive) != 0)
        {
            throw new NotSupportedException(
                "Template contextual types with instantiable constraints require the constraint slice.");
        }

        return false;
    }

    /// <summary>Ports upstream <c>getTemplateLiteralType</c> for primitive placeholder types.</summary>
    internal Type GetTemplateLiteralType(string[] texts, Type[] types)
    {
        int unionIndex = -1;
        for (int index = 0; index < types.Length; index++)
        {
            if ((types[index].Flags() & (TypeFlags.Never | TypeFlags.Union)) != 0)
            {
                unionIndex = index;
                break;
            }
        }

        if (unionIndex >= 0)
        {
            if (!CheckTemplateLiteralCrossProductUnion(types))
            {
                return ErrorType!;
            }

            Type unionType = types[unionIndex];
            var replaced = (Type[])types.Clone();
            if ((unionType.Flags() & TypeFlags.Never) != 0)
            {
                return NeverType!;
            }

            Type[] constituents = unionType.Types() ?? [];
            var mapped = new Type[constituents.Length];
            for (int index = 0; index < constituents.Length; index++)
            {
                replaced[unionIndex] = constituents[index];
                mapped[index] = GetTemplateLiteralType(texts, (Type[])replaced.Clone());
            }

            return GetTemplateMappedUnion(mapped);
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (ReferenceEquals(types[index], WildcardType))
            {
                return WildcardType!;
            }
        }

        var newTypes = new List<Type>();
        var newTexts = new List<string>();
        var builder = new StringBuilder(texts[0]);
        int textLength = 0;
        bool tooLarge = false;

        bool AddSpans(string[] spanTexts, Type[] spanTypes)
        {
            for (int index = 0; index < spanTypes.Length; index++)
            {
                Type type = spanTypes[index];
                TypeFlags flags = type.Flags();
                if ((flags & (TypeFlags.Literal | TypeFlags.Null | TypeFlags.Undefined)) != 0)
                {
                    builder.Append(GetTemplateStringForType(type));
                    builder.Append(spanTexts[index + 1]);
                }
                else if ((flags & TypeFlags.TemplateLiteral) != 0)
                {
                    TemplateLiteralType template = type.AsTemplateLiteralType();
                    string[] nestedTexts = template.TextsData
                        ?? throw new InvalidOperationException("Template literal type has no texts.");
                    Type[] nestedTypes = template.TypesData
                        ?? throw new InvalidOperationException("Template literal type has no types.");
                    builder.Append(nestedTexts[0]);
                    if (!AddSpans(nestedTexts, nestedTypes))
                    {
                        return false;
                    }

                    builder.Append(spanTexts[index + 1]);
                }
                else if (IsGenericIndexType(type) || IsPatternLiteralPlaceholderType(type))
                {
                    newTypes.Add(type);
                    newTexts.Add(StringUtilities.CombineSurrogatePairs(builder.ToString()));
                    textLength += Encoding.UTF8.GetByteCount(builder.ToString());
                    builder.Clear();
                    builder.Append(spanTexts[index + 1]);
                }
                else
                {
                    return false;
                }

                if (textLength + Encoding.UTF8.GetByteCount(builder.ToString()) > MaxTemplateLiteralTypeLength ||
                    newTypes.Count > MaxTemplateLiteralTypeSpans)
                {
                    tooLarge = true;
                    return false;
                }
            }

            return true;
        }

        if (!AddSpans(texts, types))
        {
            if (tooLarge)
            {
                if (CurrentNode is not null)
                {
                    _ = Error(
                        CurrentNode,
                        DiagnosticMessages.TypeInstantiationIsExcessivelyDeepAndPossiblyInfinite);
                }

                return ErrorType!;
            }

            return StringType!;
        }

        if (newTypes.Count == 0)
        {
            return GetStringLiteralType(StringUtilities.CombineSurrogatePairs(builder.ToString()));
        }

        newTexts.Add(StringUtilities.CombineSurrogatePairs(builder.ToString()));
        bool allTextsEmpty = true;
        for (int index = 0; index < newTexts.Count; index++)
        {
            if (newTexts[index].Length != 0)
            {
                allTextsEmpty = false;
                break;
            }
        }

        if (allTextsEmpty)
        {
            bool allString = true;
            for (int index = 0; index < newTypes.Count; index++)
            {
                if ((newTypes[index].Flags() & TypeFlags.String) == 0)
                {
                    allString = false;
                    break;
                }
            }

            if (allString)
            {
                return StringType!;
            }

            if (newTypes.Count == 1 && IsPatternLiteralType(newTypes[0]))
            {
                return newTypes[0];
            }
        }

        CacheHashKey key = GetTemplateTypeKey(newTexts.ToArray(), newTypes.ToArray());
        TemplateLiteralTypes ??= new Dictionary<CacheHashKey, Type>();
        if (!TemplateLiteralTypes.TryGetValue(key, out Type? result))
        {
            result = NewTemplateLiteralType(newTexts.ToArray(), newTypes.ToArray());
            TemplateLiteralTypes[key] = result;
        }

        return result;
    }

    private Type GetTemplateMappedUnion(Type[] mappedTypes)
    {
        var flattened = new List<Type>();
        FlattenTemplateUnion(mappedTypes, flattened);
        if (flattened.Count == 0)
        {
            return NeverType!;
        }

        TypeFlags includes = TypeFlags.None;
        for (int index = 0; index < flattened.Count; index++)
        {
            Type type = flattened[index];
            if ((type.Flags() & TypeFlags.Never) != 0)
            {
                continue;
            }

            includes |= type.Flags() & TypeFlags.IncludesMask;
            if ((type.Flags() & TypeFlags.Instantiable) != 0)
            {
                includes |= TypeFlags.IncludesInstantiable;
            }
        }

        flattened.RemoveAll(static type => (type.Flags() & TypeFlags.Never) != 0);
        if ((includes & TypeFlags.String) != 0)
        {
            flattened.RemoveAll(static type =>
                (type.Flags() & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0);
        }

        if ((includes & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
        {
            Type[] patterns = flattened.FindAll(IsPatternLiteralType).ToArray();
            if (patterns.Length != 0)
            {
                flattened.RemoveAll(type =>
                    (type.Flags() & TypeFlags.StringLiteral) != 0 &&
                    Array.Exists(patterns, template => IsStringLiteralMatchedByTemplate(
                        GetStringLiteralValue(type),
                        template)));
            }
        }

        for (int index = flattened.Count - 1; index >= 0; index--)
        {
            Type type = flattened[index];
            if (IsFreshLiteralType(type) &&
                type.AsLiteralType().RegularTypeData is Type regular &&
                flattened.Exists(candidate => ReferenceEquals(candidate, regular)))
            {
                flattened.RemoveAt(index);
            }
        }

        if (flattened.Count == 0)
        {
            return (includes & TypeFlags.Null) != 0
                ? NullType!
                : (includes & TypeFlags.Undefined) != 0 ? UndefinedType! : NeverType!;
        }

        flattened.Sort(CompareTypes);
        var unique = new List<Type>(flattened.Count);
        for (int index = 0; index < flattened.Count; index++)
        {
            if (unique.Count == 0 || CompareTypes(unique[^1], flattened[index]) != 0)
            {
                unique.Add(flattened[index]);
            }
        }

        if (unique.Count == 1)
        {
            return unique[0];
        }

        ObjectFlags objectFlags = (includes & TypeFlags.NotPrimitiveUnion) != 0
            ? ObjectFlags.None
            : ObjectFlags.PrimitiveUnion;
        return GetUnionTypeFromSortedList([.. unique], objectFlags, null, null);
    }

    private static void FlattenTemplateUnion(Type[] types, List<Type> result)
    {
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                FlattenTemplateUnion(type.Types() ?? [], result);
            }
            else
            {
                result.Add(type);
            }
        }
    }

    private bool IsStringLiteralMatchedByTemplate(string value, Type templateType)
    {
        if ((templateType.Flags() & TypeFlags.TemplateLiteral) == 0)
        {
            return (templateType.Flags() & TypeFlags.StringLiteral) != 0 &&
                   GetStringLiteralValue(templateType) == value;
        }

        TemplateLiteralType template = templateType.AsTemplateLiteralType();
        string[] texts = template.TextsData ?? [];
        Type[] types = template.TypesData ?? [];
        if (texts.Length != types.Length + 1)
        {
            return false;
        }

        string targetStart = texts[0];
        string targetEnd = texts[^1];
        if (value.Length < targetStart.Length + targetEnd.Length ||
            !value.StartsWith(targetStart, StringComparison.Ordinal) ||
            !value.EndsWith(targetEnd, StringComparison.Ordinal))
        {
            return false;
        }

        int remainingEnd = value.Length - targetEnd.Length;
        int position = targetStart.Length;
        var matches = new List<Type>(types.Length);

        void AddMatch(int end)
        {
            string segment = value[position..end];
            Type match = GetStringLiteralType(StringUtilities.CombineSurrogatePairs(segment));
            matches.Add(match);
            position = end;
        }

        for (int index = 1; index < texts.Length - 1; index++)
        {
            string delimiter = texts[index];
            if (delimiter.Length != 0)
            {
                int searchLength = remainingEnd - position;
                if (searchLength < 0)
                {
                    return false;
                }

                int found = value.IndexOf(delimiter, position, searchLength, StringComparison.Ordinal);
                if (found < 0)
                {
                    return false;
                }

                AddMatch(found);
                position += delimiter.Length;
            }
            else if (position < remainingEnd)
            {
                int size = char.IsHighSurrogate(value[position]) &&
                           position + 1 < remainingEnd &&
                           char.IsLowSurrogate(value[position + 1])
                    ? 2
                    : 1;
                AddMatch(position + size);
            }
            else
            {
                return false;
            }
        }

        if (position > remainingEnd)
        {
            return false;
        }

        AddMatch(remainingEnd);
        if (matches.Count != types.Length)
        {
            return false;
        }

        for (int index = 0; index < types.Length; index++)
        {
            if (!IsValidTypeForTemplateLiteralPlaceholder(matches[index], types[index]))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsValidTypeForTemplateLiteralPlaceholder(Type source, Type target)
    {
        TypeFlags targetFlags = target.Flags();
        if ((targetFlags & TypeFlags.Intersection) != 0)
        {
            throw new NotSupportedException(
                "Intersection placeholders require the empty type-literal/intersection slice.");
        }

        if ((targetFlags & TypeFlags.String) != 0)
        {
            return true;
        }

        if ((targetFlags & TypeFlags.TemplateLiteral) != 0)
        {
            if ((source.Flags() & TypeFlags.StringLiteral) != 0)
            {
                return IsStringLiteralMatchedByTemplate(GetStringLiteralValue(source), target);
            }

            throw new NotSupportedException(
                "Template-to-template inferred placeholder checks require the general template relater.");
        }

        if ((targetFlags & TypeFlags.StringMapping) != 0)
        {
            throw new NotSupportedException(
                "String-mapping template placeholder matching requires the intrinsic mapping slice.");
        }

        if (IsTypeAssignableTo(source, target))
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = GetStringLiteralValue(source);
            if ((targetFlags & TypeFlags.Number) != 0)
            {
                return IsValidNumberString(value);
            }

            if ((targetFlags & TypeFlags.BigInt) != 0)
            {
                return IsValidBigIntString(value);
            }

            if ((targetFlags & TypeFlags.Boolean) != 0)
            {
                return value is "true" or "false";
            }

            if ((targetFlags & TypeFlags.BooleanLiteral) != 0)
            {
                return value == (GetBooleanLiteralValue(target) ? "true" : "false");
            }

            if ((targetFlags & TypeFlags.Nullable) != 0)
            {
                return value == target.AsIntrinsicType().IntrinsicName();
            }
        }

        return false;
    }

    private static bool IsValidNumberString(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        Number number = Number.FromString(value);
        return !number.IsNaN() && !number.IsInf();
    }

    private static bool IsValidBigIntString(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        var scanner = new TypeScriptCS.Scanner.Scanner();
        scanner.SetSkipTrivia(false);
        bool success = true;
        scanner.SetOnError((_, _, _, _) => success = false);
        string text = value + "n";
        scanner.SetText(text);
        Kind result = scanner.Scan();
        bool negative = result == Kind.MinusToken;
        if (negative)
        {
            result = scanner.Scan();
        }

        TokenFlags flags = scanner.TokenFlags();
        return success &&
               result == Kind.BigIntLiteral &&
               scanner.TokenEnd() == Encoding.UTF8.GetByteCount(text) &&
               (flags & TokenFlags.ContainsSeparator) == 0;
    }

    private static CacheHashKey GetTemplateTypeKey(string[] texts, Type[] types)
    {
        var builder = new KeyBuilder();
        builder.WriteTypes(types);
        builder.WriteByte((byte)'|');
        for (int index = 0; index < texts.Length; index++)
        {
            builder.WriteInt(Encoding.UTF8.GetByteCount(texts[index]));
        }

        builder.WriteByte((byte)'|');
        for (int index = 0; index < texts.Length; index++)
        {
            builder.WriteString(texts[index]);
        }

        return builder.Hash();
    }

    /// <summary>
    /// Reuses the shared tuple/template cross-product limit and adapts its exception contract to
    /// the upstream boolean-plus-diagnostic contract of <c>checkCrossProductUnion</c>.
    /// </summary>
    private bool CheckTemplateLiteralCrossProductUnion(Type[] types)
    {
        try
        {
            bool valid = CheckCrossProductUnion(types);
            if (!valid)
            {
                ReportCrossProductTooComplex();
            }

            return valid;
        }
        catch (InvalidOperationException exception) when (exception.Message == CrossProductTooComplexMessage)
        {
            ReportCrossProductTooComplex();
            return false;
        }
    }

    private void ReportCrossProductTooComplex()
    {
        if (CurrentNode is not null)
        {
            _ = Error(CurrentNode, DiagnosticMessages.ExpressionProducesAUnionTypeThatIsTooComplexToRepresent);
        }
    }

    private string GetTemplateStringForType(Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.StringLiteral | TypeFlags.NumberLiteral |
                      TypeFlags.BooleanLiteral | TypeFlags.BigIntLiteral)) != 0)
        {
            return TemplateValueToString(type.AsLiteralType().ValueData);
        }

        if ((flags & TypeFlags.Nullable) != 0)
        {
            return type.AsIntrinsicType().IntrinsicName();
        }

        return string.Empty;
    }

    private static string TemplateValueToString(object? value) => value switch
    {
        string text => text,
        Number number => number.ToString(),
        bool boolean => boolean ? "true" : "false",
        PseudoBigInt bigInt => bigInt.ToString(),
        null => throw new InvalidOperationException("Unhandled template literal value."),
        _ => throw new InvalidOperationException("Unhandled template literal value type."),
    };

    private bool IsPatternLiteralPlaceholderType(Type type)
    {
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            throw new NotSupportedException(
                "Pattern literal placeholder intersections require the intersection-constraint slice.");
        }

        return (type.Flags() & (TypeFlags.Any | TypeFlags.String | TypeFlags.Number | TypeFlags.BigInt)) != 0 ||
               IsPatternLiteralType(type);
    }

    private bool IsPatternLiteralType(Type type)
    {
        if ((type.Flags() & TypeFlags.TemplateLiteral) != 0)
        {
            Type[] types = type.AsTemplateLiteralType().TypesData ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsPatternLiteralPlaceholderType(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if ((type.Flags() & TypeFlags.StringMapping) != 0)
        {
            throw new NotSupportedException("String-mapping pattern checks require the intrinsic mapping slice.");
        }

        return false;
    }

    private bool IsGenericIndexType(Type type)
    {
        if ((type.Flags() & TypeFlags.Instantiable) != 0)
        {
            throw new NotSupportedException(
                "Generic template placeholders require the constraint and mapper slices.");
        }

        return false;
    }

    private static string? EvaluateTemplateExpression(TemplateExpression expression)
    {
        Node head = expression.Head
            ?? throw new InvalidOperationException("Template expression has no head.");
        Node[] spans = expression.TemplateSpans?.Nodes ?? [];
        var builder = new StringBuilder(GetTemplateLiteralText(head));
        for (int index = 0; index < spans.Length; index++)
        {
            TemplateSpan span = NodeCasts.AsTemplateSpan(spans[index]);
            Node spanExpression = span.Expression
                ?? throw new InvalidOperationException("Template span has no expression.");
            Node literal = span.Literal
                ?? throw new InvalidOperationException("Template span has no literal.");
            object? value = EvaluateConstant(spanExpression);
            if (value is null)
            {
                return null;
            }

            builder.Append(TemplateValueToString(value));
            builder.Append(GetTemplateLiteralText(literal));
        }

        return builder.ToString();
    }

    private static object? EvaluateConstant(Node node)
    {
        node = AstHelpers.SkipOuterExpressions(
            node,
            OuterExpressionKinds.Parentheses);
        switch (node.Kind)
        {
            case Kind.PrefixUnaryExpression:
            {
                PrefixUnaryExpression prefix = NodeCasts.AsPrefixUnaryExpression(node);
                Node operand = prefix.Operand
                    ?? throw new InvalidOperationException("Prefix unary expression has no operand.");
                if (EvaluateConstant(operand) is Number number)
                {
                    return prefix.Operator switch
                    {
                        Kind.PlusToken => number,
                        Kind.MinusToken => new Number(-number.Value),
                        Kind.TildeToken => number.BitwiseNOT(),
                        _ => null,
                    };
                }

                return null;
            }
            case Kind.BinaryExpression:
            {
                BinaryExpression binary = NodeCasts.AsBinaryExpression(node);
                Node leftNode = binary.Left
                    ?? throw new InvalidOperationException("Binary expression has no left operand.");
                Node rightNode = binary.Right
                    ?? throw new InvalidOperationException("Binary expression has no right operand.");
                Node operatorToken = binary.OperatorToken
                    ?? throw new InvalidOperationException("Binary expression has no operator token.");
                object? leftValue = EvaluateConstant(leftNode);
                object? rightValue = EvaluateConstant(rightNode);
                Kind @operator = operatorToken.Kind;
                if (leftValue is Number leftNumber && rightValue is Number rightNumber)
                {
                    Number? numericResult = @operator switch
                    {
                        Kind.BarToken => leftNumber.BitwiseOR(rightNumber),
                        Kind.AmpersandToken => leftNumber.BitwiseAND(rightNumber),
                        Kind.GreaterThanGreaterThanToken => leftNumber.SignedRightShift(rightNumber),
                        Kind.GreaterThanGreaterThanGreaterThanToken => leftNumber.UnsignedRightShift(rightNumber),
                        Kind.LessThanLessThanToken => leftNumber.LeftShift(rightNumber),
                        Kind.CaretToken => leftNumber.BitwiseXOR(rightNumber),
                        Kind.AsteriskToken => new Number(leftNumber.Value * rightNumber.Value),
                        Kind.SlashToken => new Number(leftNumber.Value / rightNumber.Value),
                        Kind.PlusToken => new Number(leftNumber.Value + rightNumber.Value),
                        Kind.MinusToken => new Number(leftNumber.Value - rightNumber.Value),
                        Kind.PercentToken => leftNumber.Remainder(rightNumber),
                        Kind.AsteriskAsteriskToken => leftNumber.Exponentiate(rightNumber),
                        _ => null,
                    };
                    if (numericResult is not null)
                    {
                        return numericResult;
                    }
                }

                if ((leftValue is string || leftValue is Number) &&
                    (rightValue is string || rightValue is Number) &&
                    @operator == Kind.PlusToken)
                {
                    string leftText = leftValue is Number leftNumberValue
                        ? leftNumberValue.ToString()
                        : (string)leftValue;
                    string rightText = rightValue is Number rightNumberValue
                        ? rightNumberValue.ToString()
                        : (string)rightValue;
                    return leftText + rightText;
                }

                return null;
            }
            case Kind.StringLiteral:
            case Kind.NoSubstitutionTemplateLiteral:
                return GetLiteralText(node);
            case Kind.TemplateExpression:
                return EvaluateTemplateExpression(NodeCasts.AsTemplateExpression(node));
            case Kind.NumericLiteral:
                return Number.FromString(GetLiteralText(node));
            default:
                return null;
        }
    }

    /// <summary>Returns whether a node is in an upstream const-assertion context.</summary>
    internal bool IsConstContext(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        if (IsConstAssertion(parent))
        {
            return true;
        }

        if (parent.Kind is Kind.ParenthesizedExpression)
        {
            return IsConstContext(parent);
        }

        if (parent.Kind is Kind.PropertyAssignment or Kind.ShorthandPropertyAssignment or Kind.TemplateSpan)
        {
            Node? grandParent = parent.Parent;
            return grandParent is not null && IsConstContext(grandParent);
        }

        return false;
    }

    internal static bool IsConstAssertion(Node node)
    {
        if (node.Kind is not (Kind.AsExpression or Kind.TypeAssertionExpression))
        {
            return false;
        }

        Node? type = NodeAccessors.Type(node);
        if (type is not TypeReferenceNode typeReference ||
            typeReference.TypeName is not Identifier { Text: "const" })
        {
            return false;
        }

        return typeReference.TypeArguments?.Nodes is not { Length: > 0 };
    }

    /// <summary>Returns the contextual type for a supported expression node.</summary>
    internal Type? GetContextualType(Node node)
    {
        if ((node.Flags & NodeFlags.InWithStatement) != 0)
        {
            return null;
        }

        int index = FindContextualNode(node, includeCaches: true);
        if (index >= 0)
        {
            return _contextualInfos[index].Type;
        }

        Node? parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        switch (parent.Kind)
        {
            case Kind.VariableDeclaration:
            case Kind.Parameter:
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.BindingElement:
                return GetContextualTypeForInitializerExpression(node);
            case Kind.ConditionalExpression:
                return GetContextualTypeForConditionalOperand(node);
            case Kind.BinaryExpression:
                return GetContextualTypeForBinaryOperand(node);
            case Kind.TemplateSpan:
                return null;
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return GetContextualType(parent);
            case Kind.TypeAssertionExpression:
            case Kind.AsExpression:
                if (IsConstAssertion(parent))
                {
                    return GetContextualType(parent);
                }

                return NodeAccessors.Type(parent) is { } asType ? GetTypeFromTypeNode(asType) : null;
            case Kind.SatisfiesExpression:
                return NodeAccessors.Type(parent) is { } satisfiesType
                    ? GetTypeFromTypeNode(satisfiesType)
                    : null;
            case Kind.ElementAccessExpression:
                return null;
        }

        return null;
    }

    private Type? GetContextualTypeForInitializerExpression(Node node)
    {
        Node? declaration = node.Parent;
        if (declaration is null || !ReferenceEquals(NodeAccessors.Initializer(declaration), node))
        {
            return null;
        }

        Node? typeNode = NodeAccessors.Type(declaration);
        return typeNode is not null ? GetTypeFromTypeNode(typeNode) : null;
    }

    private Type? GetContextualTypeForConditionalOperand(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null || parent.Kind != Kind.ConditionalExpression)
        {
            return null;
        }

        ConditionalExpression conditional = NodeCasts.AsConditionalExpression(parent);
        if (ReferenceEquals(node, conditional.WhenTrue) || ReferenceEquals(node, conditional.WhenFalse))
        {
            return GetContextualType(parent);
        }

        return null;
    }

    private Type? GetContextualTypeForBinaryOperand(Node node)
    {
        Node? parent = node.Parent;
        if (parent is null || parent.Kind != Kind.BinaryExpression)
        {
            return null;
        }

        BinaryExpression binary = NodeCasts.AsBinaryExpression(parent);
        if (NodeAccessors.Type(binary) is { } binaryType)
        {
            return GetTypeFromTypeNode(binaryType);
        }

        Kind @operator = binary.OperatorToken?.Kind ?? Kind.Unknown;
        bool isRight = ReferenceEquals(node, binary.Right);
        switch (@operator)
        {
            case Kind.EqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                if (isRight)
                {
                    return GetContextualTypeForAssignmentExpression(binary);
                }

                return null;
            case Kind.BarBarToken:
            case Kind.QuestionQuestionToken:
            {
                Type? contextualType = GetContextualType(parent);
                if (isRight && contextualType is null && binary.Left is not null)
                {
                    return GetTypeOfExpression(binary.Left);
                }

                return contextualType;
            }
            case Kind.AmpersandAmpersandToken:
            case Kind.CommaToken:
                return isRight ? GetContextualType(parent) : null;
            default:
                return null;
        }
    }

    private Type GetContextualTypeForAssignmentExpression(BinaryExpression binary)
    {
        Node left = binary.Left
            ?? throw new InvalidOperationException("Assignment expression has no left operand.");
        if (left.Kind is Kind.PropertyAccessExpression or Kind.ElementAccessExpression)
        {
            throw new NotSupportedException(
                "Contextual typing for assignment access expressions requires resolved symbols.");
        }

        return GetTypeOfExpression(left);
    }

    /// <summary>Checks an expression with an explicitly pushed contextual type.</summary>
    internal Type CheckExpressionWithContextualType(
        Node node,
        Type? contextualType,
        CheckMode checkMode)
    {
        Node contextNode = node;
        PushContextualType(contextNode, contextualType, isCache: false);
        try
        {
            Type type = CheckExpressionEx(node, checkMode | CheckMode.Contextual);
            if (MayBeLiteralType(type) &&
                contextualType is not null &&
                IsLiteralOfContextualType(type, contextualType))
            {
                type = GetRegularTypeOfLiteralTypeForContext(type);
            }

            return type;
        }
        finally
        {
            PopContextualType();
        }
    }

    private void PushContextualType(Node node, Type? type, bool isCache)
    {
        _contextualInfos.Add(new ContextualInfo(node, type, isCache));
    }

    private void PopContextualType()
    {
        int lastIndex = _contextualInfos.Count - 1;
        if (lastIndex < 0)
        {
            throw new InvalidOperationException("No contextual type is active.");
        }

        _contextualInfos.RemoveAt(lastIndex);
    }

    private int FindContextualNode(Node node, bool includeCaches)
    {
        for (int index = 0; index < _contextualInfos.Count; index++)
        {
            ContextualInfo info = _contextualInfos[index];
            if (ReferenceEquals(node, info.Node) && (includeCaches || !info.IsCache))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool MayBeLiteralType(Type type) => (type.Flags() & TypeFlags.Literal) != 0 ||
                                                        (type.Flags() & TypeFlags.Union) != 0;

    /// <summary>Returns whether a literal candidate is accepted by a contextual type.</summary>
    internal bool IsLiteralOfContextualType(Type candidateType, Type? contextualType)
    {
        if (contextualType is null)
        {
            return false;
        }

        if ((contextualType.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = contextualType.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsLiteralOfContextualType(candidateType, types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((contextualType.Flags() & TypeFlags.InstantiableNonPrimitive) != 0)
        {
            throw new NotSupportedException(
                "Contextual literal checks for instantiable types require constraint resolution.");
        }

        TypeFlags contextualFlags = contextualType.Flags();
        return ((contextualFlags & (TypeFlags.StringLiteral | TypeFlags.Index |
                                    TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.StringLiteral)) ||
               ((contextualFlags & TypeFlags.NumberLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.NumberLiteral)) ||
               ((contextualFlags & TypeFlags.BigIntLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.BigIntLiteral)) ||
               ((contextualFlags & TypeFlags.BooleanLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.BooleanLiteral)) ||
               ((contextualFlags & TypeFlags.UniqueESSymbol) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.UniqueESSymbol));
    }

    /// <summary>Widens a fresh literal only when the contextual type does not preserve it.</summary>
    internal Type GetWidenedLiteralLikeTypeForContextualType(Type type, Type? contextualType)
    {
        if (!IsLiteralOfContextualType(type, contextualType))
        {
            type = GetWidenedUniqueESSymbolType(GetWidenedLiteralType(type));
        }

        return GetRegularTypeOfLiteralTypeForContext(type);
    }

    private Type GetRegularTypeOfLiteralTypeForContext(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return GetRegularTypeOfLiteralType(type)
                ?? throw new InvalidOperationException("Regular literal resolution returned null.");
        }

        UnionType union = type.AsUnionType();
        if (union.RegularType is not null)
        {
            return union.RegularType;
        }

        Type[] types = union.TypesData ?? [];
        var mapped = new Type[types.Length];
        bool changed = false;
        bool hasTemplateLiteral = false;
        for (int index = 0; index < types.Length; index++)
        {
            Type constituent = types[index];
            mapped[index] = GetRegularTypeOfLiteralTypeForContext(constituent);
            changed |= !ReferenceEquals(mapped[index], constituent);
            hasTemplateLiteral |= (mapped[index].Flags() & TypeFlags.TemplateLiteral) != 0;
        }

        Type result = !changed
            ? type
            : hasTemplateLiteral
                ? GetTemplateMappedUnion(mapped)
                : GetUnionType(mapped);
        union.RegularType = result;
        return result;
    }
}
