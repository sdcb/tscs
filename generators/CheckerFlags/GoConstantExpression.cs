// Apache-2.0 modifications for the TypeScriptCS port.
// Small, strict evaluator for the integer constant expressions used by checker enums.

using System.Numerics;
using System.Text;

namespace TypeScriptCS.Generators.CheckerFlags;

internal sealed record ConstantResult(string CSharpExpression, BigInteger Value);

internal static class GoConstantExpression
{
    private static readonly IReadOnlyDictionary<string, NumericType> NumericTypes =
        new Dictionary<string, NumericType>(StringComparer.Ordinal)
        {
            ["byte"] = new("byte", 8, false),
            ["uint8"] = new("byte", 8, false),
            ["int8"] = new("sbyte", 8, true),
            ["int16"] = new("short", 16, true),
            ["uint16"] = new("ushort", 16, false),
            ["int"] = new("int", 32, true),
            ["int32"] = new("int", 32, true),
            ["uint"] = new("uint", 32, false),
            ["uint32"] = new("uint", 32, false),
            ["int64"] = new("long", 64, true),
            ["uint64"] = new("ulong", 64, false),
            ["symbolTableID"] = new("ulong", 64, false),
        };

    internal static ConstantResult Evaluate(
        string expression,
        GoTypeDeclaration declaration,
        string cSharpUnderlying,
        int iota,
        IReadOnlyDictionary<string, BigInteger> simpleConstants,
        IReadOnlyDictionary<string, string> memberNames,
        Func<string, MemberBinding?> resolveMember)
    {
        if (!NumericTypes.TryGetValue(declaration.Underlying, out NumericType? targetType))
        {
            throw new InvalidDataException($"Unsupported Go numeric type '{declaration.Underlying}'.");
        }

        var context = new EvaluationContext(
            declaration,
            cSharpUnderlying,
            targetType,
            iota,
            simpleConstants,
            memberNames,
            resolveMember);
        var parser = new Parser(expression, context);
        ParsedExpression result = parser.Parse();
        return new ConstantResult(result.Code, result.Value);
    }

    private sealed record NumericType(string CSharpName, int Bits, bool IsSigned);

    private sealed record EvaluationContext(
        GoTypeDeclaration Declaration,
        string CSharpTarget,
        NumericType Target,
        int Iota,
        IReadOnlyDictionary<string, BigInteger> SimpleConstants,
        IReadOnlyDictionary<string, string> MemberNames,
        Func<string, MemberBinding?> ResolveMember);

    private sealed record ParsedExpression(string Code, BigInteger Value, int Precedence);

    private enum TokenKind
    {
        End,
        Number,
        Identifier,
        LeftParen,
        RightParen,
        Plus,
        Minus,
        Star,
        Slash,
        Percent,
        Pipe,
        Amp,
        Caret,
        ShiftLeft,
        ShiftRight,
        AndNot,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    private sealed class Parser
    {
        private const int AtomPrecedence = 15;
        private const int UnaryPrecedence = 14;

        private readonly EvaluationContext _context;
        private readonly List<Token> _tokens;
        private int _index;

        internal Parser(string expression, EvaluationContext context)
        {
            _context = context;
            _tokens = Tokenize(expression);
        }

        internal ParsedExpression Parse()
        {
            ParsedExpression result = ParseBinary(1);
            if (Current.Kind != TokenKind.End)
            {
                throw Error($"Unexpected token '{Current.Text}'");
            }

            if (!FitsTarget(result.Value))
            {
                throw Error($"value {result.Value} does not fit {_context.Declaration.Underlying}");
            }

            return result;
        }

        private Token Current => _tokens[_index];

        private ParsedExpression ParseBinary(int minPrecedence)
        {
            ParsedExpression left = ParseUnary();
            while (TryGetBinary(Current.Kind, out int goPrecedence, out TokenKind operatorKind) &&
                   goPrecedence >= minPrecedence)
            {
                _index++;
                ParsedExpression right = ParseBinary(goPrecedence + 1);
                left = ApplyBinary(operatorKind, left, right);
            }

            return left;
        }

        private ParsedExpression ParseUnary()
        {
            if (Current.Kind is TokenKind.Plus or TokenKind.Minus or TokenKind.Caret)
            {
                TokenKind operatorKind = Current.Kind;
                _index++;
                ParsedExpression operand = ParseUnary();
                return ApplyUnary(operatorKind, operand);
            }

            return ParsePrimary();
        }

        private ParsedExpression ParsePrimary()
        {
            Token token = Current;
            switch (token.Kind)
            {
                case TokenKind.Number:
                    _index++;
                    BigInteger number = ParseInteger(token.Text);
                    return new ParsedExpression(FormatLiteral(number), number, AtomPrecedence);

                case TokenKind.Identifier:
                    _index++;
                    if (Current.Kind == TokenKind.LeftParen && IsConversionTarget(token.Text))
                    {
                        _index++;
                        ParsedExpression operand = ParseBinary(1);
                        Expect(TokenKind.RightParen);
                        NumericType conversion = ResolveConversionType(token.Text);
                        BigInteger value = Normalize(operand.Value, conversion.Bits, conversion.IsSigned);
                        string wrapped = WrapUnaryOperand(operand);
                        string code = operand.Precedence < UnaryPrecedence
                            ? $"({conversion.CSharpName})({operand.Code})"
                            : $"({conversion.CSharpName}){wrapped}";
                        return new ParsedExpression(code, value, UnaryPrecedence);
                    }

                    return ResolveIdentifier(token.Text);

                case TokenKind.LeftParen:
                    _index++;
                    ParsedExpression inner = ParseBinary(1);
                    Expect(TokenKind.RightParen);
                    return new ParsedExpression($"({inner.Code})", inner.Value, AtomPrecedence);

                default:
                    throw Error($"Unexpected token '{token.Text}'");
            }
        }

        private ParsedExpression ResolveIdentifier(string name)
        {
            if (name == "iota")
            {
                return new ParsedExpression(FormatLiteral(_context.Iota), _context.Iota, AtomPrecedence);
            }

            if (_context.SimpleConstants.TryGetValue(name, out BigInteger simpleValue))
            {
                return new ParsedExpression(FormatLiteral(simpleValue), simpleValue, AtomPrecedence);
            }

            if (_context.MemberNames.ContainsKey(name))
            {
                MemberBinding? member = _context.ResolveMember(name);
                if (member is not null)
                {
                    return new ParsedExpression(member.CSharpName, member.Value, AtomPrecedence);
                }
            }

            throw Error($"unknown identifier '{name}'");
        }

        private ParsedExpression ApplyUnary(TokenKind operatorKind, ParsedExpression operand)
        {
            string codeOperator = operatorKind switch
            {
                TokenKind.Plus => "+",
                TokenKind.Minus => "-",
                TokenKind.Caret => "~",
                _ => throw Error("unsupported unary operator"),
            };

            BigInteger raw = operatorKind switch
            {
                TokenKind.Plus => operand.Value,
                TokenKind.Minus => -operand.Value,
                TokenKind.Caret => ~operand.Value,
                _ => throw Error("unsupported unary operator"),
            };
            BigInteger value = Normalize(raw, _context.Target.Bits, _context.Target.IsSigned);
            string code = codeOperator + WrapUnaryOperand(operand);
            return new ParsedExpression(code, value, UnaryPrecedence);
        }

        private ParsedExpression ApplyBinary(
            TokenKind operatorKind,
            ParsedExpression left,
            ParsedExpression right)
        {
            string cSharpOperator = operatorKind switch
            {
                TokenKind.Plus => "+",
                TokenKind.Minus => "-",
                TokenKind.Star => "*",
                TokenKind.Slash => "/",
                TokenKind.Percent => "%",
                TokenKind.Pipe => "|",
                TokenKind.Amp => "&",
                TokenKind.Caret => "^",
                TokenKind.ShiftLeft => "<<",
                TokenKind.ShiftRight => ">>",
                TokenKind.AndNot => "&",
                _ => throw Error("unsupported binary operator"),
            };

            int cSharpPrecedence = operatorKind switch
            {
                TokenKind.Star or TokenKind.Slash or TokenKind.Percent => 13,
                TokenKind.Plus or TokenKind.Minus => 12,
                TokenKind.ShiftLeft or TokenKind.ShiftRight => 11,
                TokenKind.Amp or TokenKind.AndNot => 10,
                TokenKind.Caret => 9,
                TokenKind.Pipe => 8,
                _ => throw Error("unsupported binary operator"),
            };

            BigInteger raw;
            switch (operatorKind)
            {
                case TokenKind.Plus:
                    raw = left.Value + right.Value;
                    break;
                case TokenKind.Minus:
                    raw = left.Value - right.Value;
                    break;
                case TokenKind.Star:
                    raw = left.Value * right.Value;
                    break;
                case TokenKind.Slash:
                    if (right.Value.IsZero)
                    {
                        throw Error("division by zero");
                    }

                    raw = left.Value / right.Value;
                    break;
                case TokenKind.Percent:
                    if (right.Value.IsZero)
                    {
                        throw Error("division by zero");
                    }

                    raw = left.Value % right.Value;
                    break;
                case TokenKind.Pipe:
                    raw = left.Value | right.Value;
                    break;
                case TokenKind.Amp:
                    raw = left.Value & right.Value;
                    break;
                case TokenKind.Caret:
                    raw = left.Value ^ right.Value;
                    break;
                case TokenKind.AndNot:
                    raw = left.Value & ~right.Value;
                    break;
                case TokenKind.ShiftLeft:
                    raw = left.Value << ToShiftCount(right.Value);
                    break;
                case TokenKind.ShiftRight:
                    raw = left.Value >> ToShiftCount(right.Value);
                    break;
                default:
                    throw Error("unsupported binary operator");
            }

            BigInteger value = Normalize(raw, _context.Target.Bits, _context.Target.IsSigned);
            string leftCode = WrapBinaryOperand(left, cSharpPrecedence, isRight: false);
            string rightCode = operatorKind is TokenKind.ShiftLeft or TokenKind.ShiftRight
                ? ToShiftCount(right.Value).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : WrapBinaryOperand(right, cSharpPrecedence, isRight: true);
            string code = operatorKind == TokenKind.AndNot
                ? $"{leftCode} & ~{WrapUnaryOperand(right)}"
                : $"{leftCode} {cSharpOperator} {rightCode}";
            return new ParsedExpression(code, value, cSharpPrecedence);
        }

        private string WrapBinaryOperand(ParsedExpression operand, int parentPrecedence, bool isRight)
        {
            bool needsParentheses = isRight
                ? operand.Precedence <= parentPrecedence
                : operand.Precedence < parentPrecedence;
            return needsParentheses ? $"({operand.Code})" : operand.Code;
        }

        private static string WrapUnaryOperand(ParsedExpression operand) =>
            operand.Precedence < UnaryPrecedence ? $"({operand.Code})" : operand.Code;

        private string FormatLiteral(BigInteger value)
        {
            if (value.Sign < 0)
            {
                if (_context.Target.IsSigned)
                {
                    return $"({value.ToString(System.Globalization.CultureInfo.InvariantCulture)})";
                }

                throw Error($"negative literal {value} cannot be emitted for unsigned target");
            }

            string digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!_context.Target.IsSigned)
            {
                return _context.Target.Bits switch
                {
                    64 => digits + "UL",
                    32 => digits + "u",
                    _ => digits,
                };
            }

            return digits;
        }

        private bool IsConversionTarget(string name) =>
            NumericTypes.ContainsKey(name) || name == _context.Declaration.Name;

        private NumericType ResolveConversionType(string name)
        {
            if (name == _context.Declaration.Name)
            {
                return _context.Target;
            }

            return NumericTypes[name];
        }

        private bool FitsTarget(BigInteger value)
        {
            if (_context.Target.IsSigned)
            {
                BigInteger limit = BigInteger.One << (_context.Target.Bits - 1);
                return value >= -limit && value < limit;
            }

            BigInteger upper = (BigInteger.One << _context.Target.Bits) - BigInteger.One;
            return value >= BigInteger.Zero && value <= upper;
        }

        private static BigInteger Normalize(BigInteger value, int bits, bool isSigned)
        {
            BigInteger modulus = BigInteger.One << bits;
            BigInteger normalized = ((value % modulus) + modulus) % modulus;
            if (!isSigned)
            {
                return normalized;
            }

            BigInteger signBit = BigInteger.One << (bits - 1);
            return normalized >= signBit ? normalized - modulus : normalized;
        }

        private static int ToShiftCount(BigInteger value)
        {
            if (value < 0 || value > 64)
            {
                throw new InvalidDataException($"Unsupported shift count {value}.");
            }

            return (int)value;
        }

        private static bool TryGetBinary(TokenKind kind, out int precedence, out TokenKind normalizedKind)
        {
            normalizedKind = kind;
            precedence = kind switch
            {
                TokenKind.Pipe => 1,
                TokenKind.Caret => 2,
                TokenKind.Plus or TokenKind.Minus => 3,
                TokenKind.Star or TokenKind.Slash or TokenKind.Percent or
                    TokenKind.ShiftLeft or TokenKind.ShiftRight or TokenKind.Amp or TokenKind.AndNot => 4,
                _ => 0,
            };
            return precedence != 0;
        }

        private void Expect(TokenKind kind)
        {
            if (Current.Kind != kind)
            {
                throw Error($"expected {kind}, found '{Current.Text}'");
            }

            _index++;
        }

        private InvalidDataException Error(string message) =>
            new($"{message} in '{string.Concat(_tokens.Select(static token => token.Text))}' for {_context.Declaration.Name}.");

        private static List<Token> Tokenize(string expression)
        {
            var tokens = new List<Token>();
            int index = 0;
            while (index < expression.Length)
            {
                char current = expression[index];
                if (char.IsWhiteSpace(current))
                {
                    index++;
                    continue;
                }

                if (char.IsDigit(current))
                {
                    int start = index++;
                    while (index < expression.Length &&
                           (char.IsLetterOrDigit(expression[index]) || expression[index] == '_'))
                    {
                        index++;
                    }

                    tokens.Add(new Token(TokenKind.Number, expression[start..index]));
                    continue;
                }

                if (char.IsLetter(current) || current == '_')
                {
                    int start = index++;
                    while (index < expression.Length &&
                           (char.IsLetterOrDigit(expression[index]) || expression[index] == '_'))
                    {
                        index++;
                    }

                    tokens.Add(new Token(TokenKind.Identifier, expression[start..index]));
                    continue;
                }

                if (index + 1 < expression.Length)
                {
                    string pair = expression.Substring(index, 2);
                    TokenKind? pairKind = pair switch
                    {
                        "<<" => TokenKind.ShiftLeft,
                        ">>" => TokenKind.ShiftRight,
                        "&^" => TokenKind.AndNot,
                        _ => null,
                    };
                    if (pairKind is not null)
                    {
                        tokens.Add(new Token(pairKind.Value, pair));
                        index += 2;
                        continue;
                    }
                }

                TokenKind? singleKind = current switch
                {
                    '(' => TokenKind.LeftParen,
                    ')' => TokenKind.RightParen,
                    '+' => TokenKind.Plus,
                    '-' => TokenKind.Minus,
                    '*' => TokenKind.Star,
                    '/' => TokenKind.Slash,
                    '%' => TokenKind.Percent,
                    '|' => TokenKind.Pipe,
                    '&' => TokenKind.Amp,
                    '^' => TokenKind.Caret,
                    _ => null,
                };
                if (singleKind is null)
                {
                    throw new InvalidDataException($"Unsupported character '{current}' in Go constant expression '{expression}'.");
                }

                tokens.Add(new Token(singleKind.Value, current.ToString()));
                index++;
            }

            tokens.Add(new Token(TokenKind.End, string.Empty));
            return tokens;
        }

        private static BigInteger ParseInteger(string text)
        {
            string value = text.Replace("_", string.Empty, StringComparison.Ordinal);
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return ParseBasedInteger(value[2..], 16);
            }

            if (value.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
            {
                return ParseBasedInteger(value[2..], 2);
            }

            if (value.StartsWith("0o", StringComparison.OrdinalIgnoreCase))
            {
                return ParseBasedInteger(value[2..], 8);
            }

            BigInteger result = BigInteger.Zero;
            foreach (char digit in value)
            {
                if (digit < '0' || digit > '9')
                {
                    throw new InvalidDataException($"Invalid integer literal '{text}'.");
                }

                result = result * 10 + (digit - '0');
            }

            return result;
        }

        private static BigInteger ParseBasedInteger(string digits, int radix)
        {
            BigInteger result = BigInteger.Zero;
            foreach (char digit in digits)
            {
                int numeric = digit switch
                {
                    >= '0' and <= '9' => digit - '0',
                    >= 'a' and <= 'f' => digit - 'a' + 10,
                    >= 'A' and <= 'F' => digit - 'A' + 10,
                    _ => -1,
                };
                if (numeric < 0 || numeric >= radix)
                {
                    throw new InvalidDataException($"Invalid base-{radix} integer literal '{digits}'.");
                }

                result = result * radix + numeric;
            }

            return result;
        }
    }
}
