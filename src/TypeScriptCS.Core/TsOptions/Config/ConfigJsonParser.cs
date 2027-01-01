// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/parser/parser.go (parseJSONText and validation),
// internal/tsoptions/tsconfigparsing.go (ParseConfigFileTextToJson source parsing).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstFactory = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerStateAlias = TypeScriptCS.Scanner.ScannerState;

namespace TypeScriptCS.TsOptions.Config;

/// <summary>
/// Parses tsconfig JSONC with the shared TypeScript scanner. Comments, trailing
/// commas, single-quoted strings, unquoted keys, and JavaScript-style recovery
/// are handled before option conversion, so System.Text.Json is never used for
/// tsconfig syntax or diagnostics.
/// </summary>
internal sealed class ConfigJsonParser
{
    private readonly string _sourceText;
    private readonly ScannerClass _scanner = ScannerClass.NewScanner();
    private readonly List<Diagnostic> _diagnostics = [];
    private SourceFile? _diagnosticFile;
    private Kind _token;
    private int _lastConsumedEnd;

    private ConfigJsonParser(RootedFilePath fileName, PathKey path, string sourceText)
    {
        _sourceText = sourceText;
    }

    /// <summary>Parses and validates one tsconfig text into its synthetic source wrapper.</summary>
    internal static TsConfigSourceFile Parse(RootedFilePath fileName, PathKey path, string sourceText)
    {
        var parser = new ConfigJsonParser(fileName, path, sourceText);
        parser.Initialize();
        ConfigJsonNode? root = parser.ParseTopLevel();
        Diagnostic[] diagnostics = parser._diagnostics.ToArray();
        var result = new TsConfigSourceFile(fileName, path, sourceText, root, []);
        parser._diagnosticFile = result.SourceFile;
        if (diagnostics.Length != 0)
        {
            // Parser diagnostics were built before the wrapper existed; rebind their file identity.
            for (int index = 0; index < diagnostics.Length; index++)
            {
                diagnostics[index].SetFile(result.SourceFile);
            }

            result.SourceFile.SetDiagnostics(diagnostics);
        }

        return result;
    }

    private void Initialize()
    {
        _scanner.Reset();
        _scanner.SetText(_sourceText);
        _scanner.SetLanguageVariant(LanguageVariant.Standard);
        _scanner.SetOnError(ScanError);
        _token = _scanner.Scan();
    }

    private void ScanError(Message message, int start, int length, params object?[]? args)
    {
        AddDiagnostic(new TextRange(start, start + length), message, args ?? []);
    }

    private void AddDiagnostic(TextRange loc, Message message, params object?[] args)
    {
        _diagnostics.Add(AstFactory.NewDiagnostic(_diagnosticFile, loc, message, args));
    }

    private int NodePos() => _scanner.TokenFullStart();

    private void ParseErrorAtCurrentToken(Message message, params object?[] args)
    {
        AddDiagnostic(_scanner.TokenRange(), message, args);
    }

    private void ParseExpected(Kind kind)
    {
        if (_token == kind)
        {
            Consume();
            return;
        }

        ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
    }

    private void Consume()
    {
        _lastConsumedEnd = _scanner.TokenEnd();
        _token = _scanner.Scan();
    }

    private (Kind Token, ScannerStateAlias State, int LastConsumedEnd, int DiagnosticCount) Save()
        => (_token, _scanner.Mark(), _lastConsumedEnd, _diagnostics.Count);

    private void Restore((Kind Token, ScannerStateAlias State, int LastConsumedEnd, int DiagnosticCount) state)
    {
        _token = state.Token;
        _scanner.Rewind(state.State);
        _lastConsumedEnd = state.LastConsumedEnd;
        if (_diagnostics.Count > state.DiagnosticCount)
        {
            _diagnostics.RemoveRange(state.DiagnosticCount, _diagnostics.Count - state.DiagnosticCount);
        }
    }

    private ConfigJsonNode? ParseTopLevel()
    {
        int pos = NodePos();
        if (_token == Kind.EndOfFile)
        {
            return null;
        }

        var expressions = new List<ConfigJsonNode>();
        while (_token != Kind.EndOfFile)
        {
            ConfigJsonNode expression = ParseTopLevelExpression();
            expressions.Add(expression);
            if (expressions.Count == 1 && _token != Kind.EndOfFile)
            {
                ParseErrorAtCurrentToken(DiagnosticMessages.UnexpectedToken);
            }
        }

        ConfigJsonNode root = expressions.Count == 1
            ? expressions[0]
            : new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.Array,
                Loc = new TextRange(pos, NodePos()),
                TokenStart = pos,
                Elements = expressions.ToArray(),
            };
        ValidateJsonValue(root);
        return root;
    }

    private ConfigJsonNode ParseTopLevelExpression()
    {
        switch (_token)
        {
            case Kind.OpenBracketToken:
                return ParseArrayLiteralExpression();
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
                return ParseKeywordLiteral();
            case Kind.MinusToken:
            {
                var state = Save();
                Consume();
                bool minusNumber = _token == Kind.NumericLiteral;
                if (minusNumber)
                {
                    Consume();
                    minusNumber = _token != Kind.ColonToken;
                }

                Restore(state);
                return minusNumber ? ParsePrefixMinusExpression() : ParseObjectLiteralExpression();
            }
            case Kind.NumericLiteral:
            case Kind.StringLiteral:
            {
                var state = Save();
                Consume();
                bool isLiteral = _token != Kind.ColonToken;
                Restore(state);
                return isLiteral ? ParseLiteralExpression() : ParseObjectLiteralExpression();
            }
            default:
                return ParseObjectLiteralExpression();
        }
    }

    private ConfigJsonNode ParseKeywordLiteral()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        ConfigJsonNodeKind kind = _token switch
        {
            Kind.TrueKeyword => ConfigJsonNodeKind.Boolean,
            Kind.FalseKeyword => ConfigJsonNodeKind.Boolean,
            _ => ConfigJsonNodeKind.Null,
        };
        string text = _token == Kind.TrueKeyword ? "true" : _token == Kind.FalseKeyword ? "false" : "null";
        Consume();
        return new ConfigJsonNode
        {
            Kind = kind,
            Loc = new TextRange(pos, _lastConsumedEnd),
            TokenStart = start,
            Text = text,
        };
    }

    private ConfigJsonNode ParseLiteralExpression()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        if (_token == Kind.StringLiteral)
        {
            string text = _scanner.TokenValue();
            bool singleQuoted = (_scanner.TokenFlags() & TokenFlags.SingleQuote) != 0;
            Consume();
            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.String,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = start,
                Text = text,
                IsSingleQuoted = singleQuoted,
            };
        }

        if (_token == Kind.NumericLiteral)
        {
            string text = _scanner.TokenValue();
            Consume();
            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.Number,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = start,
                Text = text,
            };
        }

        return ParseUnsupportedPrimary();
    }

    private ConfigJsonNode ParsePrefixMinusExpression()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        Consume();
        if (_token == Kind.NumericLiteral)
        {
            ConfigJsonNode operand = ParseLiteralExpression();
            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.PrefixMinusNumber,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = start,
                Operand = operand,
            };
        }

        ConfigJsonNode value = _token == Kind.EndOfFile ? MissingUnsupported() : ParseUnsupportedPrimary();
        return new ConfigJsonNode
        {
            Kind = ConfigJsonNodeKind.Unsupported,
            Loc = new TextRange(pos, Math.Max(_lastConsumedEnd, value.Loc.End)),
            TokenStart = start,
            Operand = value,
        };
    }

    private ConfigJsonNode ParseAssignmentExpression()
    {
        ConfigJsonNode value = _token switch
        {
            Kind.OpenBracketToken => ParseArrayLiteralExpression(),
            Kind.OpenBraceToken => ParseObjectLiteralExpression(),
            Kind.TrueKeyword or Kind.FalseKeyword or Kind.NullKeyword => ParseKeywordLiteral(),
            Kind.StringLiteral or Kind.NumericLiteral => ParseLiteralExpression(),
            Kind.MinusToken => ParsePrefixMinusExpression(),
            Kind.EndOfFile or Kind.CommaToken or Kind.CloseBraceToken or Kind.CloseBracketToken or Kind.CloseParenToken
                => MissingUnsupported(),
            _ => ParseUnsupportedPrimary(),
        };

        if (CanContinueExpressionTail(_token))
        {
            int pos = value.Loc.Pos;
            ConsumeExpressionTail();
            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.Unsupported,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = value.TokenStart,
                Operand = value,
            };
        }

        return value;
    }

    private ConfigJsonNode ParseUnsupportedPrimary()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        if (_token == Kind.EndOfFile)
        {
            return MissingUnsupported();
        }

        Consume();
        return new ConfigJsonNode
        {
            Kind = ConfigJsonNodeKind.Unsupported,
            Loc = new TextRange(pos, _lastConsumedEnd),
            TokenStart = start,
        };
    }

    private ConfigJsonNode MissingUnsupported()
    {
        int pos = _scanner.TokenStart();
        return new ConfigJsonNode
        {
            Kind = ConfigJsonNodeKind.Unsupported,
            Loc = new TextRange(pos, pos),
            TokenStart = pos,
        };
    }

    private static bool CanContinueExpressionTail(Kind token)
    {
        return token is
            Kind.DotToken or Kind.OpenParenToken or Kind.OpenBracketToken or
            Kind.QuestionToken or Kind.QuestionQuestionToken or Kind.QuestionDotToken or
            Kind.PlusToken or Kind.MinusToken or Kind.AsteriskToken or Kind.AsteriskAsteriskToken or
            Kind.SlashToken or Kind.PercentToken or Kind.AmpersandToken or Kind.BarToken or
            Kind.CaretToken or Kind.LessThanToken or Kind.LessThanEqualsToken or Kind.GreaterThanToken or
            Kind.GreaterThanEqualsToken or Kind.EqualsEqualsToken or Kind.ExclamationEqualsToken or
            Kind.EqualsEqualsEqualsToken or Kind.ExclamationEqualsEqualsToken or Kind.EqualsGreaterThanToken or
            Kind.AmpersandAmpersandToken or Kind.BarBarToken or Kind.EqualsToken or Kind.PlusEqualsToken or
            Kind.MinusEqualsToken or Kind.AsteriskEqualsToken or Kind.AsteriskAsteriskEqualsToken or
            Kind.SlashEqualsToken or Kind.PercentEqualsToken or Kind.AmpersandEqualsToken or Kind.BarEqualsToken or
            Kind.CaretEqualsToken or Kind.LessThanLessThanEqualsToken or Kind.GreaterThanGreaterThanEqualsToken or
            Kind.GreaterThanGreaterThanGreaterThanEqualsToken or Kind.PlusPlusToken or Kind.MinusMinusToken or
            Kind.InKeyword or Kind.InstanceOfKeyword or Kind.AsKeyword or Kind.SatisfiesKeyword;
    }

    private void ConsumeExpressionTail()
    {
        int paren = 0;
        int bracket = 0;
        int brace = 0;
        while (_token != Kind.EndOfFile)
        {
            if (paren == 0 && bracket == 0 && brace == 0 &&
                _token is Kind.CommaToken or Kind.CloseBraceToken or Kind.CloseBracketToken or Kind.CloseParenToken or Kind.SemicolonToken)
            {
                return;
            }

            if (_token == Kind.OpenParenToken) paren++;
            else if (_token == Kind.OpenBracketToken) bracket++;
            else if (_token == Kind.OpenBraceToken) brace++;
            else if (_token == Kind.CloseParenToken && paren > 0) paren--;
            else if (_token == Kind.CloseBracketToken && bracket > 0) bracket--;
            else if (_token == Kind.CloseBraceToken && brace > 0) brace--;
            Consume();
        }
    }

    private ConfigJsonNode ParseArrayLiteralExpression()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        bool openParsed = _token == Kind.OpenBracketToken;
        ParseExpected(Kind.OpenBracketToken);
        var elements = new List<ConfigJsonNode>();
        while (_token != Kind.CloseBracketToken && _token != Kind.EndOfFile)
        {
            int before = _scanner.TokenStart();
            Kind beforeToken = _token;
            if (_token == Kind.CommaToken)
            {
                Consume();
                continue;
            }

            ConfigJsonNode element = ParseAssignmentExpression();
            elements.Add(element);
            if (_token == Kind.CommaToken)
            {
                Consume();
                continue;
            }

            if (_token == Kind.CloseBracketToken || _token == Kind.EndOfFile)
            {
                break;
            }

            ParseExpected(Kind.CommaToken);
            if (before == _scanner.TokenStart() && beforeToken == _token && _token != Kind.EndOfFile)
            {
                Consume();
            }
        }

        ParseExpectedMatchingBracket(Kind.OpenBracketToken, Kind.CloseBracketToken, openParsed, start);
        return new ConfigJsonNode
        {
            Kind = ConfigJsonNodeKind.Array,
            Loc = new TextRange(pos, _lastConsumedEnd),
            TokenStart = start,
            Elements = elements.ToArray(),
        };
    }

    private ConfigJsonNode ParseObjectLiteralExpression()
    {
        int pos = NodePos();
        int start = _scanner.TokenStart();
        bool openParsed = _token == Kind.OpenBraceToken;
        ParseExpected(Kind.OpenBraceToken);
        var properties = new List<ConfigJsonProperty>();
        while (_token != Kind.CloseBraceToken && _token != Kind.EndOfFile)
        {
            int before = _scanner.TokenStart();
            Kind beforeToken = _token;
            if (_token == Kind.CommaToken)
            {
                Consume();
                continue;
            }

            ConfigJsonProperty property = ParseObjectLiteralElement();
            properties.Add(property);
            if (_token == Kind.CommaToken)
            {
                Consume();
                continue;
            }

            if (_token == Kind.CloseBraceToken || _token == Kind.EndOfFile)
            {
                break;
            }

            ParseExpected(Kind.CommaToken);
            if (before == _scanner.TokenStart() && beforeToken == _token && _token != Kind.EndOfFile)
            {
                Consume();
            }
        }

        ParseExpectedMatchingBracket(Kind.OpenBraceToken, Kind.CloseBraceToken, openParsed, start);
        return new ConfigJsonNode
        {
            Kind = ConfigJsonNodeKind.Object,
            Loc = new TextRange(pos, _lastConsumedEnd),
            TokenStart = start,
            Properties = properties.ToArray(),
        };
    }

    private ConfigJsonProperty ParseObjectLiteralElement()
    {
        int pos = NodePos();
        if (_token == Kind.DotDotDotToken)
        {
            Consume();
            _ = ParseAssignmentExpression();
            return new ConfigJsonProperty
            {
                IsPropertyAssignment = false,
                Loc = new TextRange(pos, _lastConsumedEnd),
            };
        }

        bool tokenIsIdentifier = TokenIsIdentifier(_token);
        ConfigJsonNode? name = ParsePropertyName();
        TextRange? questionTokenLoc = null;
        if (_token == Kind.QuestionToken)
        {
            questionTokenLoc = new TextRange(NodePos(), _scanner.TokenEnd());
            Consume();
        }

        if (_token == Kind.ColonToken)
        {
            Consume();
            ConfigJsonNode initializer = ParseAssignmentExpression();
            return new ConfigJsonProperty
            {
                IsPropertyAssignment = true,
                Loc = new TextRange(pos, _lastConsumedEnd),
                Name = name,
                Initializer = initializer,
                QuestionTokenLoc = questionTokenLoc,
            };
        }

        if (tokenIsIdentifier)
        {
            if (_token == Kind.EqualsToken)
            {
                Consume();
                _ = ParseAssignmentExpression();
            }

            return new ConfigJsonProperty
            {
                IsPropertyAssignment = false,
                Loc = new TextRange(pos, _lastConsumedEnd),
                Name = name,
                QuestionTokenLoc = questionTokenLoc,
            };
        }

        ParseExpected(Kind.ColonToken);
        ConfigJsonNode? value = null;
        if (_token is not (Kind.CommaToken or Kind.CloseBraceToken or Kind.EndOfFile))
        {
            value = ParseAssignmentExpression();
        }

        return new ConfigJsonProperty
        {
            IsPropertyAssignment = true,
            Loc = new TextRange(pos, _lastConsumedEnd),
            Name = name,
            Initializer = value,
            QuestionTokenLoc = questionTokenLoc,
        };
    }

    private ConfigJsonNode? ParsePropertyName()
    {
        if (_token == Kind.OpenBracketToken)
        {
            int pos = NodePos();
            int start = _scanner.TokenStart();
            int depth = 0;
            while (_token != Kind.EndOfFile)
            {
                if (_token == Kind.OpenBracketToken)
                {
                    depth++;
                }
                else if (_token == Kind.CloseBracketToken)
                {
                    depth--;
                    Consume();
                    if (depth == 0)
                    {
                        break;
                    }

                    continue;
                }

                Consume();
            }

            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.Unsupported,
                IsComputedName = true,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = start,
            };
        }

        if (_token is Kind.StringLiteral or Kind.NumericLiteral)
        {
            return ParseLiteralExpression();
        }

        if (TokenIsIdentifierOrKeyword(_token))
        {
            int pos = NodePos();
            int start = _scanner.TokenStart();
            string value = _scanner.TokenValue();
            if (value.Length == 0)
            {
                value = _scanner.TokenText();
            }

            Consume();
            return new ConfigJsonNode
            {
                Kind = ConfigJsonNodeKind.Identifier,
                Loc = new TextRange(pos, _lastConsumedEnd),
                TokenStart = start,
                Text = value,
            };
        }

        if (_token == Kind.EndOfFile)
        {
            return null;
        }

        return ParseUnsupportedPrimary();
    }

    private void ParseExpectedMatchingBracket(
        Kind openKind,
        Kind closeKind,
        bool openParsed,
        int openPosition)
    {
        if (_token == closeKind)
        {
            Consume();
            return;
        }

        Diagnostic error = AstFactory.NewDiagnostic(
            _diagnosticFile,
            _scanner.TokenRange(),
            DiagnosticMessages.X0Expected,
            ScannerClass.TokenToString(closeKind));
        if (openParsed)
        {
            error.AddRelatedInfo(AstFactory.NewDiagnostic(
                null,
                new TextRange(openPosition, openPosition),
                DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere,
                ScannerClass.TokenToString(openKind),
                ScannerClass.TokenToString(closeKind)));
        }

        _diagnostics.Add(error);
    }

    private void ValidateJsonValue(ConfigJsonNode? valueExpression)
    {
        if (valueExpression is null)
        {
            return;
        }

        switch (valueExpression.Kind)
        {
            case ConfigJsonNodeKind.Boolean:
            case ConfigJsonNodeKind.Null:
            case ConfigJsonNodeKind.Number:
                return;
            case ConfigJsonNodeKind.String:
                if (valueExpression.IsSingleQuoted)
                {
                    AddDiagnosticForNode(valueExpression, DiagnosticMessages.StringLiteralWithDoubleQuotesExpected);
                }

                return;
            case ConfigJsonNodeKind.PrefixMinusNumber:
                return;
            case ConfigJsonNodeKind.Object:
                ValidateJsonObjectLiteral(valueExpression);
                return;
            case ConfigJsonNodeKind.Array:
                foreach (ConfigJsonNode element in valueExpression.Elements)
                {
                    ValidateJsonValue(element);
                }

                return;
            default:
                AddDiagnosticForNode(
                    valueExpression,
                    DiagnosticMessages.PropertyValueCanOnlyBeStringLiteralNumericLiteralTrueFalseNullObjectLiteralOrArrayLiteral);
                return;
        }
    }

    private void ValidateJsonObjectLiteral(ConfigJsonNode node)
    {
        foreach (ConfigJsonProperty element in node.Properties)
        {
            if (!element.IsPropertyAssignment)
            {
                AddDiagnosticAtRange(SkipTrivia(element.Loc.Pos), element.Loc.End, DiagnosticMessages.PropertyAssignmentExpected);
                continue;
            }

            if (element.Name is not null &&
                !(element.Name.Kind == ConfigJsonNodeKind.String && !element.Name.IsSingleQuoted))
            {
                AddDiagnosticForNode(element.Name, DiagnosticMessages.StringLiteralWithDoubleQuotesExpected);
            }

            ValidateJsonValue(element.Initializer);
        }
    }

    private void AddDiagnosticForNode(ConfigJsonNode node, Message message, params object?[] args)
    {
        int pos = SkipTrivia(node.Loc.Pos);
        AddDiagnosticAtRange(pos, node.Loc.End, message, args);
    }

    private void AddDiagnosticAtRange(int pos, int end, Message message, params object?[] args)
    {
        _diagnostics.Add(AstFactory.NewDiagnostic(_diagnosticFile, new TextRange(pos, end), message, args));
    }

    private int SkipTrivia(int pos) => ScannerClass.SkipTrivia(_sourceText, pos);

    private static bool TokenIsIdentifier(Kind token)
    {
        return token == Kind.Identifier || (short)token > (short)Kind.LastReservedWord;
    }

    private static bool TokenIsIdentifierOrKeyword(Kind token)
    {
        return (short)token >= (short)Kind.Identifier;
    }
}
