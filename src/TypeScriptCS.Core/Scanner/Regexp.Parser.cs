// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/scanner/regexp.go.
// Apache-2.0 modifications: translated the regular-expression parser, validation, Unicode property expressions, Unicode Sets classes, and diagnostics to C#.

using System.Globalization;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using TokenFlagSet = TypeScriptCS.Ast.TokenFlags;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    private enum ClassSetExpressionType : int
    {
        Unknown = 0,
        ClassUnion = 1,
        ClassIntersection = 2,
        ClassSubtraction = 3,
    }

    private readonly record struct GroupNameReference(int Pos, int End, string Name);

    private readonly record struct DecimalEscapeValue(int Pos, int End, long Value);

    internal void CheckRegularExpressionFlagAvailability(RegularExpressionFlags flag, int pos, int size)
    {
        if (Regexp.RegExpFlagToFirstAvailableLanguageVersion.TryGetValue(flag, out ScriptTarget availableFrom) &&
            (int)LanguageVersion() < (int)availableFrom)
        {
            ErrorAt(
                DiagnosticMessages.ThisRegularExpressionFlagIsOnlyAvailableWhenTargeting0OrLater,
                pos,
                size,
                availableFrom.String().ToLowerInvariant());
        }
    }

    private sealed class RegExpParser
    {
        private readonly Scanner _scanner;
        private readonly int _end;
        private readonly bool _anyUnicodeMode;
        private readonly bool _unicodeSetsMode;
        private readonly bool _annexB;
        private readonly bool _namedCaptureGroups;

        private bool _anyUnicodeModeOrNonAnnexB;
        private bool _mayContainStrings;
        private int _numberOfCapturingGroups;
        private readonly Dictionary<string, bool> _groupSpecifiers = new(StringComparer.Ordinal);
        private readonly List<GroupNameReference> _groupNameReferences = [];
        private readonly List<DecimalEscapeValue> _decimalEscapes = [];
        private readonly List<Dictionary<string, bool>> _namedCapturingGroups = [];
        private int _pendingLowSurrogate;

        internal RegExpParser(
            Scanner scanner,
            int end,
            bool anyUnicodeMode,
            bool unicodeSetsMode,
            bool annexB,
            bool namedCaptureGroups)
        {
            _scanner = scanner;
            _end = end;
            _anyUnicodeMode = anyUnicodeMode;
            _unicodeSetsMode = unicodeSetsMode;
            _annexB = annexB;
            _namedCaptureGroups = namedCaptureGroups;
        }

        private int Pos() => _scanner._state.Pos;

        private void SetPos(int value) => _scanner._state.Pos = value;

        private void IncPos(int amount) => _scanner._state.Pos += amount;

        private int Char() => _scanner.Char();

        private int CharAt(int pos) => _scanner.CharAt(pos - Pos());

        private void Error(Message message, int pos, int length, params object?[]? args) =>
            _scanner.ErrorAt(message, pos, length, args ?? []);

        private string TextSlice(int start, int end) => _scanner.TextSlice(start, end);

        private bool HasTwoBytes(byte first, byte second) =>
            Pos() + 1 < _end && _scanner._utf8Text[Pos()] == first && _scanner._utf8Text[Pos() + 1] == second;

        private static string RuneString(int ch) => ScannerUTF8.DecodeCodePoint(ch);

        private static int JSStringUTF8ByteLength(string value)
        {
            int length = 0;
            int index = 0;
            while (index < value.Length)
            {
                char ch = value[index];
                if (char.IsHighSurrogate(ch) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                {
                    length += 4;
                    index += 2;
                }
                else if (char.IsSurrogate(ch))
                {
                    length += 3;
                    index++;
                }
                else
                {
                    length += ch <= 0x7F ? 1 : ch <= 0x7FF ? 2 : 3;
                    index++;
                }
            }

            return length;
        }

        // Disjunction ::= Alternative ('|' Alternative)*
        private void ScanDisjunction(bool isInGroup)
        {
            HashSet<string> disjunctionNames = new(StringComparer.Ordinal);
            while (true)
            {
                _namedCapturingGroups.Add(new Dictionary<string, bool>(StringComparer.Ordinal));
                ScanAlternative(isInGroup);
                Dictionary<string, bool> alternativeNames = _namedCapturingGroups[^1];
                _namedCapturingGroups.RemoveAt(_namedCapturingGroups.Count - 1);
                foreach (string name in alternativeNames.Keys)
                {
                    disjunctionNames.Add(name);
                }

                if (Char() != '|')
                {
                    break;
                }

                IncPos(1);
            }

            if (isInGroup && _namedCapturingGroups.Count > 0)
            {
                Dictionary<string, bool> parentScope = _namedCapturingGroups[^1];
                foreach (string name in disjunctionNames)
                {
                    parentScope[name] = true;
                }
            }
        }

        // Alternative ::= Term*
        private void ScanAlternative(bool isInGroup)
        {
            bool isPreviousTermQuantifiable = false;
            while (Pos() < _end)
            {
                int start = Pos();
                int ch = Char();
                switch (ch)
                {
                    case '^':
                    case '$':
                        IncPos(1);
                        isPreviousTermQuantifiable = false;
                        break;
                    case '\\':
                        IncPos(1);
                        switch (Char())
                        {
                            case 'b':
                            case 'B':
                                IncPos(1);
                                isPreviousTermQuantifiable = false;
                                break;
                            default:
                                ScanAtomEscape();
                                isPreviousTermQuantifiable = true;
                                break;
                        }

                        break;
                    case '(':
                        {
                            IncPos(1);
                            if (Char() == '?')
                            {
                                IncPos(1);
                                switch (Char())
                                {
                                    case '=':
                                    case '!':
                                        IncPos(1);
                                        isPreviousTermQuantifiable = !_anyUnicodeModeOrNonAnnexB;
                                        break;
                                    case '<':
                                        {
                                            int groupNameStart = Pos();
                                            IncPos(1);
                                            switch (Char())
                                            {
                                                case '=':
                                                case '!':
                                                    IncPos(1);
                                                    isPreviousTermQuantifiable = false;
                                                    break;
                                                default:
                                                    ScanGroupName(false);
                                                    ScanExpectedChar('>');
                                                    if ((int)_scanner.LanguageVersion() < (int)ScriptTarget.ES2018)
                                                    {
                                                        Error(
                                                            DiagnosticMessages.NamedCapturingGroupsAreOnlyAvailableWhenTargetingES2018OrLater,
                                                            groupNameStart,
                                                            Pos() - groupNameStart);
                                                    }

                                                    _numberOfCapturingGroups++;
                                                    isPreviousTermQuantifiable = true;
                                                    break;
                                            }

                                            break;
                                        }
                                    default:
                                        {
                                            int flagsStart = Pos();
                                            RegularExpressionFlags setFlags = ScanPatternModifiers(RegularExpressionFlags.None);
                                            if (Char() == '-')
                                            {
                                                IncPos(1);
                                                ScanPatternModifiers(setFlags);
                                                if (Pos() == flagsStart + 1)
                                                {
                                                    Error(
                                                        DiagnosticMessages.SubpatternFlagsMustBePresentWhenThereIsAMinusSign,
                                                        flagsStart,
                                                        Pos() - flagsStart);
                                                }
                                            }

                                            if (Pos() != flagsStart && (int)_scanner.LanguageVersion() < (int)ScriptTarget.ES2025)
                                            {
                                                Error(
                                                    DiagnosticMessages.RegularExpressionPatternModifiersAreOnlyAvailableWhenTargeting0OrLater,
                                                    flagsStart,
                                                    Pos() - flagsStart,
                                                    ScriptTarget.ES2025.String().ToLowerInvariant());
                                            }

                                            ScanExpectedChar(':');
                                            isPreviousTermQuantifiable = true;
                                            break;
                                        }
                                }
                            }
                            else
                            {
                                _numberOfCapturingGroups++;
                                isPreviousTermQuantifiable = true;
                            }

                            ScanDisjunction(true);
                            ScanExpectedChar(')');
                            break;
                        }
                    case '{':
                        {
                            IncPos(1);
                            int digitsStart = Pos();
                            ScanDigits();
                            string minStr = _scanner.TokenValue();
                            if (!_anyUnicodeModeOrNonAnnexB && minStr.Length == 0)
                            {
                                isPreviousTermQuantifiable = true;
                                continue;
                            }

                            if (Char() == ',')
                            {
                                IncPos(1);
                                ScanDigits();
                                string maxStr = _scanner.TokenValue();
                                if (minStr.Length == 0)
                                {
                                    if (maxStr.Length != 0 || Char() == '}')
                                    {
                                        Error(DiagnosticMessages.IncompleteQuantifierDigitExpected, digitsStart, 0);
                                    }
                                    else
                                    {
                                        Error(
                                            DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                            start,
                                            1,
                                            RuneString(ch));
                                        isPreviousTermQuantifiable = true;
                                        continue;
                                    }
                                }
                                else if (maxStr.Length != 0)
                                {
                                    if (Regexp.CompareDecimalStrings(minStr, maxStr) > 0 &&
                                        (_anyUnicodeModeOrNonAnnexB || Char() == '}'))
                                    {
                                        Error(
                                            DiagnosticMessages.NumbersOutOfOrderInQuantifier,
                                            digitsStart,
                                            Pos() - digitsStart);
                                    }
                                }
                            }
                            else if (minStr.Length == 0)
                            {
                                if (_anyUnicodeModeOrNonAnnexB)
                                {
                                    Error(
                                        DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                        start,
                                        1,
                                        RuneString(ch));
                                }

                                isPreviousTermQuantifiable = true;
                                continue;
                            }

                            if (Char() != '}')
                            {
                                if (_anyUnicodeModeOrNonAnnexB)
                                {
                                    Error(DiagnosticMessages.X0Expected, Pos(), 0, "}");
                                    IncPos(-1);
                                }
                                else
                                {
                                    isPreviousTermQuantifiable = true;
                                    continue;
                                }
                            }

                            goto case '*';
                        }
                    case '*':
                    case '+':
                    case '?':
                        IncPos(1);
                        if (Char() == '?')
                        {
                            IncPos(1);
                        }

                        if (!isPreviousTermQuantifiable)
                        {
                            Error(DiagnosticMessages.ThereIsNothingAvailableForRepetition, start, Pos() - start);
                        }

                        isPreviousTermQuantifiable = false;
                        break;
                    case '.':
                        IncPos(1);
                        isPreviousTermQuantifiable = true;
                        break;
                    case '[':
                        IncPos(1);
                        if (_unicodeSetsMode)
                        {
                            ScanClassSetExpression();
                        }
                        else
                        {
                            ScanClassRanges();
                            _pendingLowSurrogate = 0;
                        }

                        ScanExpectedChar(']');
                        isPreviousTermQuantifiable = true;
                        break;
                    case ')':
                        if (isInGroup)
                        {
                            return;
                        }

                        goto case ']';
                    case ']':
                    case '}':
                        if (_anyUnicodeModeOrNonAnnexB || ch == ')')
                        {
                            Error(
                                DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                Pos(),
                                1,
                                RuneString(ch));
                        }

                        IncPos(1);
                        isPreviousTermQuantifiable = true;
                        break;
                    case '/':
                    case '|':
                        return;
                    default:
                        ScanSourceCharacter();
                        isPreviousTermQuantifiable = true;
                        break;
                }
            }
        }

        private RegularExpressionFlags ScanPatternModifiers(RegularExpressionFlags currFlags)
        {
            while (Pos() < _end)
            {
                (int ch, int size) = ScannerUTF8.DecodeRune(_scanner._utf8Text.AsSpan(Pos()));
                if (ch == ScannerUTF8.RuneError || !IsIdentifierPart(ch))
                {
                    break;
                }

                if (!Regexp.TryGetRegularExpressionFlag(ch, out RegularExpressionFlags flag))
                {
                    Error(DiagnosticMessages.UnknownRegularExpressionFlag, Pos(), size);
                }
                else if ((currFlags & flag) != 0)
                {
                    Error(DiagnosticMessages.DuplicateRegularExpressionFlag, Pos(), size);
                }
                else if ((flag & RegularExpressionFlags.Modifiers) == 0)
                {
                    Error(DiagnosticMessages.ThisRegularExpressionFlagCannotBeToggledWithinASubpattern, Pos(), size);
                }
                else
                {
                    currFlags |= flag;
                }

                IncPos(size);
            }

            return currFlags;
        }

        private void ScanAtomEscape()
        {
            switch (Char())
            {
                case 'k':
                    IncPos(1);
                    if (Char() == '<')
                    {
                        IncPos(1);
                        ScanGroupName(true);
                        ScanExpectedChar('>');
                    }
                    else if (_anyUnicodeModeOrNonAnnexB || _namedCaptureGroups)
                    {
                        Error(
                            DiagnosticMessages.XKMustBeFollowedByACapturingGroupNameEnclosedInAngleBrackets,
                            Pos() - 2,
                            2);
                    }

                    break;
                case 'q':
                    if (_unicodeSetsMode)
                    {
                        IncPos(1);
                        Error(DiagnosticMessages.XQIsOnlyAvailableInsideCharacterClass, Pos() - 2, 2);
                        return;
                    }

                    goto default;
                default:
                    if (!ScanCharacterClassEscape() && !ScanDecimalEscape())
                    {
                        _ = ScanCharacterEscape(true);
                    }

                    break;
            }
        }

        private bool ScanDecimalEscape()
        {
            int ch = Char();
            if (ch >= '1' && ch <= '9')
            {
                int start = Pos();
                ScanDigits();
                if (!long.TryParse(
                        _scanner.TokenValue(),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out long value))
                {
                    value = long.MaxValue;
                }

                _decimalEscapes.Add(new DecimalEscapeValue(start, Pos(), value));
                return true;
            }

            return false;
        }

        private string ScanCharacterEscape(bool atomEscape)
        {
            int ch = Char();
            switch (ch)
            {
                case -1:
                    Error(DiagnosticMessages.UndeterminedCharacterEscape, Pos() - 1, 1);
                    return "\\";
                case 'c':
                    IncPos(1);
                    ch = Char();
                    if (StringUtilities.IsASCIILetter(ch))
                    {
                        IncPos(1);
                        return RuneString(ch & 0x1f);
                    }

                    if (_anyUnicodeModeOrNonAnnexB)
                    {
                        Error(DiagnosticMessages.XCMustBeFollowedByAnASCIILetter, Pos() - 2, 2);
                    }
                    else if (atomEscape)
                    {
                        IncPos(-1);
                        return "\\";
                    }

                    return RuneString(ch);
                case '^':
                case '$':
                case '/':
                case '\\':
                case '.':
                case '*':
                case '+':
                case '?':
                case '(':
                case ')':
                case '[':
                case ']':
                case '{':
                case '}':
                case '|':
                    IncPos(1);
                    return RuneString(ch);
                default:
                    IncPos(-1);
                    EscapeSequenceScanningFlags flags = EscapeSequenceScanningFlags.RegularExpression;
                    if (_annexB)
                    {
                        flags |= EscapeSequenceScanningFlags.AnnexB;
                    }

                    if (_anyUnicodeMode)
                    {
                        flags |= EscapeSequenceScanningFlags.AnyUnicodeMode;
                    }

                    if (atomEscape)
                    {
                        flags |= EscapeSequenceScanningFlags.AtomEscape;
                    }

                    return _scanner.ScanEscapeSequence(flags);
            }
        }

        private void ScanGroupName(bool isReference)
        {
            _scanner._state.TokenStart = Pos();
            if (!_scanner.ScanIdentifier(0, IdentifierVariant.RegExpGroupName))
            {
                Error(DiagnosticMessages.ExpectedACapturingGroupName, Pos(), 0);
            }
            else if (isReference)
            {
                _groupNameReferences.Add(new GroupNameReference(
                    _scanner._state.TokenStart,
                    Pos(),
                    _scanner.TokenValue()));
            }
            else
            {
                string name = _scanner.TokenValue();
                if (NamedCapturingGroupsContains(name))
                {
                    Error(
                        DiagnosticMessages.NamedCapturingGroupsWithTheSameNameMustBeMutuallyExclusiveToEachOther,
                        _scanner._state.TokenStart,
                        Pos() - _scanner._state.TokenStart);
                }
                else
                {
                    if (_groupSpecifiers.TryGetValue(name, out bool defined) && defined &&
                        (int)_scanner.LanguageVersion() >= (int)ScriptTarget.ES2018 &&
                        (int)_scanner.LanguageVersion() < (int)ScriptTarget.ES2025)
                    {
                        Error(
                            DiagnosticMessages.DuplicateNamedCapturingGroupsAreOnlyAvailableWhenTargeting0OrLater,
                            _scanner._state.TokenStart,
                            Pos() - _scanner._state.TokenStart,
                            ScriptTarget.ES2025.String().ToLowerInvariant());
                    }

                    if (_namedCapturingGroups.Count > 0)
                    {
                        _namedCapturingGroups[^1][name] = true;
                    }

                    _groupSpecifiers[name] = true;
                }
            }
        }

        private bool NamedCapturingGroupsContains(string name)
        {
            foreach (Dictionary<string, bool> group in _namedCapturingGroups)
            {
                if (group.TryGetValue(name, out bool present) && present)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsClassContentExit(int ch) => ch == ']' || Pos() >= _end;

        private void ScanClassRanges()
        {
            _pendingLowSurrogate = 0;
            if (Char() == '^')
            {
                IncPos(1);
            }

            while (Pos() < _end)
            {
                int ch = Char();
                if (IsClassContentExit(ch))
                {
                    return;
                }

                int minStart = Pos();
                string minCharacter = ScanClassAtom();
                if (Char() == '-')
                {
                    IncPos(1);
                    ch = Char();
                    if (IsClassContentExit(ch))
                    {
                        return;
                    }

                    if (minCharacter.Length == 0 && _anyUnicodeModeOrNonAnnexB)
                    {
                        Error(
                            DiagnosticMessages.ACharacterClassRangeMustNotBeBoundedByAnotherCharacterClass,
                            minStart,
                            Pos() - 1 - minStart);
                    }

                    int maxStart = Pos();
                    string maxCharacter = ScanClassAtom();
                    if (maxCharacter.Length == 0 && _anyUnicodeModeOrNonAnnexB)
                    {
                        Error(
                            DiagnosticMessages.ACharacterClassRangeMustNotBeBoundedByAnotherCharacterClass,
                            maxStart,
                            Pos() - maxStart);
                        continue;
                    }

                    if (minCharacter.Length == 0)
                    {
                        continue;
                    }

                    (int minCharacterValue, int minSize) = StringUtilities.DecodeJSStringRune(minCharacter);
                    (int maxCharacterValue, int maxSize) = StringUtilities.DecodeJSStringRune(maxCharacter);
                    if (JSStringUTF8ByteLength(minCharacter) == minSize &&
                        JSStringUTF8ByteLength(maxCharacter) == maxSize &&
                        minCharacterValue > maxCharacterValue)
                    {
                        Error(DiagnosticMessages.RangeOutOfOrderInCharacterClass, minStart, Pos() - minStart);
                    }
                }
            }
        }

        private void ScanClassSetExpression()
        {
            bool isCharacterComplement = false;
            if (Char() == '^')
            {
                IncPos(1);
                isCharacterComplement = true;
            }

            bool expressionMayContainStrings = false;
            int ch = Char();
            if (IsClassContentExit(ch))
            {
                return;
            }

            int start = Pos();
            string operand = string.Empty;
            if (HasTwoBytes((byte)'-', (byte)'-') || HasTwoBytes((byte)'&', (byte)'&'))
            {
                Error(DiagnosticMessages.ExpectedAClassSetOperand, Pos(), 0);
                _mayContainStrings = false;
            }
            else
            {
                operand = ScanClassSetOperand();
            }

            switch (Char())
            {
                case '-':
                    if (Pos() + 1 < _end && CharAt(Pos() + 1) == '-')
                    {
                        if (isCharacterComplement && _mayContainStrings)
                        {
                            Error(
                                DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                                start,
                                Pos() - start);
                        }

                        expressionMayContainStrings = _mayContainStrings;
                        ScanClassSetSubExpression(ClassSetExpressionType.ClassSubtraction);
                        _mayContainStrings = !isCharacterComplement && expressionMayContainStrings;
                        return;
                    }

                    break;
                case '&':
                    if (Pos() + 1 < _end && CharAt(Pos() + 1) == '&')
                    {
                        ScanClassSetSubExpression(ClassSetExpressionType.ClassIntersection);
                        if (isCharacterComplement && _mayContainStrings)
                        {
                            Error(
                                DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                                start,
                                Pos() - start);
                        }

                        expressionMayContainStrings = _mayContainStrings;
                        _mayContainStrings = !isCharacterComplement && expressionMayContainStrings;
                        return;
                    }

                    break;
                default:
                    if (isCharacterComplement && _mayContainStrings)
                    {
                        Error(
                            DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                            start,
                            Pos() - start);
                    }

                    expressionMayContainStrings = _mayContainStrings;
                    break;
            }

            while (Pos() < _end)
            {
                ch = Char();
                switch (ch)
                {
                    case '-':
                        IncPos(1);
                        ch = Char();
                        if (IsClassContentExit(ch))
                        {
                            _mayContainStrings = !isCharacterComplement && expressionMayContainStrings;
                            return;
                        }

                        if (ch == '-')
                        {
                            IncPos(1);
                            Error(
                                DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                                Pos() - 2,
                                2);
                            start = Pos() - 2;
                            operand = TextSlice(start, Pos());
                            continue;
                        }

                        if (operand.Length == 0)
                        {
                            Error(
                                DiagnosticMessages.ACharacterClassRangeMustNotBeBoundedByAnotherCharacterClass,
                                start,
                                Pos() - 1 - start);
                        }

                        int secondStart = Pos();
                        string secondOperand = ScanClassSetOperand();
                        if (isCharacterComplement && _mayContainStrings)
                        {
                            Error(
                                DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                                secondStart,
                                Pos() - secondStart);
                        }

                        expressionMayContainStrings = expressionMayContainStrings || _mayContainStrings;
                        if (secondOperand.Length == 0)
                        {
                            Error(
                                DiagnosticMessages.ACharacterClassRangeMustNotBeBoundedByAnotherCharacterClass,
                                secondStart,
                                Pos() - secondStart);
                        }
                        else if (operand.Length != 0)
                        {
                            (int minCharacterValue, int minSize) = StringUtilities.DecodeJSStringRune(operand);
                            (int maxCharacterValue, int maxSize) = StringUtilities.DecodeJSStringRune(secondOperand);
                            if (JSStringUTF8ByteLength(operand) == minSize &&
                                JSStringUTF8ByteLength(secondOperand) == maxSize &&
                                minCharacterValue > maxCharacterValue)
                            {
                                Error(DiagnosticMessages.RangeOutOfOrderInCharacterClass, start, Pos() - start);
                            }
                        }

                        break;
                    case '&':
                        if (Pos() + 1 < _end && CharAt(Pos() + 1) == '&')
                        {
                            start = Pos();
                            IncPos(2);
                            Error(
                                DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                                Pos() - 2,
                                2);
                            if (Char() == '&')
                            {
                                Error(
                                    DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                    Pos(),
                                    1,
                                    RuneString(ch));
                                IncPos(1);
                            }

                            operand = TextSlice(start, Pos());
                            continue;
                        }

                        break;
                }

                if (IsClassContentExit(Char()))
                {
                    break;
                }

                start = Pos();
                if (HasTwoBytes((byte)'-', (byte)'-') || HasTwoBytes((byte)'&', (byte)'&'))
                {
                    Error(
                        DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                        Pos(),
                        2);
                    IncPos(2);
                    operand = TextSlice(start, Pos());
                }
                else
                {
                    operand = ScanClassSetOperand();
                    if (isCharacterComplement && _mayContainStrings)
                    {
                        Error(
                            DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                            start,
                            Pos() - start);
                    }

                    expressionMayContainStrings = expressionMayContainStrings || _mayContainStrings;
                }
            }

            _mayContainStrings = !isCharacterComplement && expressionMayContainStrings;
        }

        private void ScanClassSetSubExpression(ClassSetExpressionType expressionType)
        {
            bool expressionMayContainStrings = _mayContainStrings;
            while (Pos() < _end)
            {
                int ch = Char();
                if (IsClassContentExit(ch))
                {
                    break;
                }

                switch (ch)
                {
                    case '-':
                        IncPos(1);
                        if (Char() == '-')
                        {
                            IncPos(1);
                            if (expressionType != ClassSetExpressionType.ClassSubtraction)
                            {
                                Error(
                                    DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                                    Pos() - 2,
                                    2);
                            }
                        }
                        else
                        {
                            Error(
                                DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                                Pos() - 1,
                                1);
                        }

                        break;
                    case '&':
                        IncPos(1);
                        if (Char() == '&')
                        {
                            IncPos(1);
                            if (expressionType != ClassSetExpressionType.ClassIntersection)
                            {
                                Error(
                                    DiagnosticMessages.OperatorsMustNotBeMixedWithinACharacterClassWrapItInANestedClassInstead,
                                    Pos() - 2,
                                    2);
                            }

                            if (Char() == '&')
                            {
                                Error(
                                    DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                    Pos(),
                                    1,
                                    RuneString(ch));
                                IncPos(1);
                            }
                        }
                        else
                        {
                            Error(
                                DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                                Pos() - 1,
                                1,
                                RuneString(ch));
                        }

                        break;
                    default:
                        if (expressionType == ClassSetExpressionType.ClassSubtraction)
                        {
                            Error(DiagnosticMessages.X0Expected, Pos(), 0, "--");
                        }
                        else if (expressionType == ClassSetExpressionType.ClassIntersection)
                        {
                            Error(DiagnosticMessages.X0Expected, Pos(), 0, "&&");
                        }

                        break;
                }

                ch = Char();
                if (IsClassContentExit(ch))
                {
                    Error(DiagnosticMessages.ExpectedAClassSetOperand, Pos(), 0);
                    break;
                }

                ScanClassSetOperand();
                if (expressionType == ClassSetExpressionType.ClassIntersection)
                {
                    expressionMayContainStrings = expressionMayContainStrings && _mayContainStrings;
                }
            }

            _mayContainStrings = expressionMayContainStrings;
        }

        private string ScanClassSetOperand()
        {
            _mayContainStrings = false;
            switch (Char())
            {
                case '[':
                    IncPos(1);
                    ScanClassSetExpression();
                    ScanExpectedChar(']');
                    return string.Empty;
                case '\\':
                    IncPos(1);
                    if (ScanCharacterClassEscape())
                    {
                        return string.Empty;
                    }

                    if (Char() == 'q')
                    {
                        IncPos(1);
                        if (Char() == '{')
                        {
                            IncPos(1);
                            ScanClassStringDisjunctionContents();
                            ScanExpectedChar('}');
                            return string.Empty;
                        }

                        Error(DiagnosticMessages.XQMustBeFollowedByStringAlternativesEnclosedInBraces, Pos() - 2, 2);
                        return "q";
                    }

                    IncPos(-1);
                    return ScanClassSetCharacter();
                default:
                    return ScanClassSetCharacter();
            }
        }

        private void ScanClassStringDisjunctionContents()
        {
            int characterCount = 0;
            while (Pos() < _end)
            {
                int ch = Char();
                switch (ch)
                {
                    case '}':
                        if (characterCount != 1)
                        {
                            _mayContainStrings = true;
                        }

                        return;
                    case '|':
                        if (characterCount != 1)
                        {
                            _mayContainStrings = true;
                        }

                        IncPos(1);
                        characterCount = 0;
                        break;
                    default:
                        _ = ScanClassSetCharacter();
                        characterCount++;
                        break;
                }
            }
        }

        private string ScanClassSetCharacter()
        {
            int ch = Char();
            if (ch == '\\')
            {
                IncPos(1);
                int innerCh = Char();
                switch (innerCh)
                {
                    case 'b':
                        IncPos(1);
                        return "\b";
                    case '&':
                    case '-':
                    case '!':
                    case '#':
                    case '%':
                    case ',':
                    case ':':
                    case ';':
                    case '<':
                    case '=':
                    case '>':
                    case '@':
                    case '`':
                    case '~':
                        IncPos(1);
                        return RuneString(innerCh);
                    default:
                        return ScanCharacterEscape(false);
                }
            }

            if (Pos() + 1 < _end && ch == CharAt(Pos() + 1))
            {
                switch (ch)
                {
                    case '&':
                    case '!':
                    case '#':
                    case '%':
                    case '*':
                    case '+':
                    case ',':
                    case '.':
                    case ':':
                    case ';':
                    case '<':
                    case '=':
                    case '>':
                    case '?':
                    case '@':
                    case '`':
                    case '~':
                        Error(
                            DiagnosticMessages.ACharacterClassMustNotContainAReservedDoublePunctuatorDidYouMeanToEscapeItWithBackslash,
                            Pos(),
                            2);
                        IncPos(2);
                        return TextSlice(Pos() - 2, Pos());
                }
            }

            switch (ch)
            {
                case '/':
                case '(':
                case ')':
                case '[':
                case ']':
                case '{':
                case '}':
                case '-':
                case '|':
                    Error(
                        DiagnosticMessages.Unexpected0DidYouMeanToEscapeItWithBackslash,
                        Pos(),
                        1,
                        RuneString(ch));
                    IncPos(1);
                    return RuneString(ch);
                default:
                    return ScanSourceCharacter();
            }
        }

        private string ScanClassAtom()
        {
            if (Char() == '\\')
            {
                IncPos(1);
                int ch = Char();
                switch (ch)
                {
                    case 'b':
                        IncPos(1);
                        return "\b";
                    case '-':
                        IncPos(1);
                        return RuneString(ch);
                    default:
                        if (ScanCharacterClassEscape())
                        {
                            return string.Empty;
                        }

                        return ScanCharacterEscape(false);
                }
            }

            return ScanSourceCharacter();
        }

        private bool ScanCharacterClassEscape()
        {
            bool isCharacterComplement = false;
            int start = Pos() - 1;
            int ch = Char();
            switch (ch)
            {
                case 'd':
                case 'D':
                case 's':
                case 'S':
                case 'w':
                case 'W':
                    IncPos(1);
                    return true;
                case 'P':
                    isCharacterComplement = true;
                    goto case 'p';
                case 'p':
                    IncPos(1);
                    if (Char() == '{')
                    {
                        IncPos(1);
                        int propertyNameOrValueStart = Pos();
                        string propertyNameOrValue = ScanWordCharacters();
                        if (Char() == '=')
                        {
                            string propertyName = UnicodeProperties.GetNonBinaryUnicodeProperty(propertyNameOrValue);
                            if (Pos() == propertyNameOrValueStart)
                            {
                                Error(DiagnosticMessages.ExpectedAUnicodePropertyName, Pos(), 0);
                            }
                            else if (propertyName.Length == 0)
                            {
                                Error(
                                    DiagnosticMessages.UnknownUnicodePropertyName,
                                    propertyNameOrValueStart,
                                    Pos() - propertyNameOrValueStart);
                                string suggestion = GetSpellingSuggestionForUnicodePropertyName(propertyNameOrValue);
                                if (suggestion.Length != 0)
                                {
                                    Error(
                                        DiagnosticMessages.DidYouMean0,
                                        propertyNameOrValueStart,
                                        Pos() - propertyNameOrValueStart,
                                        suggestion);
                                }
                            }

                            IncPos(1);
                            int propertyValueStart = Pos();
                            string propertyValue = ScanWordCharacters();
                            if (Pos() == propertyValueStart)
                            {
                                Error(DiagnosticMessages.ExpectedAUnicodePropertyValue, Pos(), 0);
                            }
                            else if (propertyName.Length != 0)
                            {
                                IReadOnlySet<string>? values = UnicodeProperties.GetNonBinaryUnicodePropertyValues(propertyName);
                                if (values is not null && !values.Contains(propertyValue))
                                {
                                    Error(
                                        DiagnosticMessages.UnknownUnicodePropertyValue,
                                        propertyValueStart,
                                        Pos() - propertyValueStart);
                                    string suggestion = GetSpellingSuggestionForUnicodePropertyValue(propertyName, propertyValue);
                                    if (suggestion.Length != 0)
                                    {
                                        Error(
                                            DiagnosticMessages.DidYouMean0,
                                            propertyValueStart,
                                            Pos() - propertyValueStart,
                                            suggestion);
                                    }
                                }
                            }
                        }
                        else
                        {
                            if (Pos() == propertyNameOrValueStart)
                            {
                                Error(DiagnosticMessages.ExpectedAUnicodePropertyNameOrValue, Pos(), 0);
                            }
                            else if (UnicodeProperties.IsBinaryUnicodePropertyOfStrings(propertyNameOrValue))
                            {
                                if (!_unicodeSetsMode)
                                {
                                    Error(
                                        DiagnosticMessages.AnyUnicodePropertyThatWouldPossiblyMatchMoreThanASingleCharacterIsOnlyAvailableWhenTheUnicodeSetsVFlagIsSet,
                                        propertyNameOrValueStart,
                                        Pos() - propertyNameOrValueStart);
                                }
                                else if (isCharacterComplement)
                                {
                                    Error(
                                        DiagnosticMessages.AnythingThatWouldPossiblyMatchMoreThanASingleCharacterIsInvalidInsideANegatedCharacterClass,
                                        propertyNameOrValueStart,
                                        Pos() - propertyNameOrValueStart);
                                }
                                else
                                {
                                    _mayContainStrings = true;
                                }
                            }
                            else if (!UnicodeProperties.GeneralCategoryValues.Contains(propertyNameOrValue) &&
                                     !UnicodeProperties.IsBinaryUnicodeProperty(propertyNameOrValue))
                            {
                                Error(
                                    DiagnosticMessages.UnknownUnicodePropertyNameOrValue,
                                    propertyNameOrValueStart,
                                    Pos() - propertyNameOrValueStart);
                                string suggestion = GetSpellingSuggestionForUnicodePropertyNameOrValue(propertyNameOrValue);
                                if (suggestion.Length != 0)
                                {
                                    Error(
                                        DiagnosticMessages.DidYouMean0,
                                        propertyNameOrValueStart,
                                        Pos() - propertyNameOrValueStart,
                                        suggestion);
                                }
                            }
                        }

                        ScanExpectedChar('}');
                        if (!_anyUnicodeMode)
                        {
                            Error(
                                DiagnosticMessages.UnicodePropertyValueExpressionsAreOnlyAvailableWhenTheUnicodeUFlagOrTheUnicodeSetsVFlagIsSet,
                                start,
                                Pos() - start);
                        }
                    }
                    else if (_anyUnicodeModeOrNonAnnexB)
                    {
                        Error(
                            DiagnosticMessages.X0MustBeFollowedByAUnicodePropertyValueExpressionEnclosedInBraces,
                            Pos() - 2,
                            2,
                            RuneString(ch));
                    }
                    else
                    {
                        IncPos(-1);
                        return false;
                    }

                    return true;
                default:
                    return false;
            }
        }

        private static string GetSpellingSuggestionForUnicodePropertyName(string name) =>
            Regexp.GetSpellingSuggestionForStrings(name, UnicodeProperties.NonBinaryUnicodeProperties.Keys);

        private static string GetSpellingSuggestionForUnicodePropertyValue(string propertyName, string value)
        {
            IReadOnlySet<string>? values = UnicodeProperties.GetNonBinaryUnicodePropertyValues(propertyName);
            return values is null ? string.Empty : Regexp.GetSpellingSuggestionForStrings(value, values);
        }

        private static string GetSpellingSuggestionForUnicodePropertyNameOrValue(string name) =>
            Regexp.GetSpellingSuggestionForStrings(
                name,
                UnicodeProperties.GeneralCategoryValues
                    .Concat(UnicodeProperties.BinaryUnicodeProperties)
                    .Concat(UnicodeProperties.BinaryUnicodePropertiesOfStrings));

        private string ScanWordCharacters()
        {
            int start = Pos();
            while (Pos() < _end)
            {
                int ch = Char();
                if (!IsWordCharacter(ch))
                {
                    break;
                }

                IncPos(1);
            }

            return TextSlice(start, Pos());
        }

        private string ScanSourceCharacter()
        {
            if (Pos() >= _end)
            {
                return string.Empty;
            }

            if (!_anyUnicodeMode)
            {
                if (_pendingLowSurrogate != 0)
                {
                    (_, int size) = ScannerUTF8.DecodeRune(_scanner._utf8Text.AsSpan(Pos()));
                    IncPos(size);
                    int low = _pendingLowSurrogate;
                    _pendingLowSurrogate = 0;
                    return StringUtilities.EncodeJSStringRune(low);
                }

                (int ch, int runeSize) = ScannerUTF8.DecodeRune(_scanner._utf8Text.AsSpan(Pos()));
                if (runeSize == 0)
                {
                    return string.Empty;
                }

                if (ch == ScannerUTF8.RuneError && runeSize == 1)
                {
                    IncPos(1);
                    return ScannerUTF8.DecodeCodePoint(_scanner._utf8Text[Pos() - 1]);
                }

                if (ch >= 0x10000)
                {
                    (int high, int lowSurrogate) = StringUtilities.CodePointToSurrogatePair(ch);
                    _pendingLowSurrogate = lowSurrogate;
                    return StringUtilities.EncodeJSStringRune(high);
                }

                IncPos(runeSize);
                return ScannerUTF8.DecodeCodePoint(ch);
            }

            (int unicodeCh, int unicodeSize) = ScannerUTF8.DecodeRune(_scanner._utf8Text.AsSpan(Pos()));
            if (unicodeSize == 0)
            {
                return string.Empty;
            }

            if (unicodeCh == ScannerUTF8.RuneError && unicodeSize == 1)
            {
                IncPos(1);
                return string.Empty;
            }

            IncPos(unicodeSize);
            return ScannerUTF8.DecodeCodePoint(unicodeCh);
        }

        private void ScanExpectedChar(int ch)
        {
            if (Char() == ch)
            {
                IncPos(1);
            }
            else
            {
                Error(DiagnosticMessages.X0Expected, Pos(), 0, RuneString(ch));
            }
        }

        private void ScanDigits()
        {
            int start = Pos();
            while (Pos() < _end && StringUtilities.IsDigit(Char()))
            {
                IncPos(1);
            }

            _scanner._state.TokenValue = TextSlice(start, Pos());
        }

        internal void Run()
        {
            _anyUnicodeModeOrNonAnnexB = _anyUnicodeMode || !_annexB;
            ScanDisjunction(false);

            foreach (GroupNameReference reference in _groupNameReferences)
            {
                if (!_groupSpecifiers.ContainsKey(reference.Name))
                {
                    Error(
                        DiagnosticMessages.ThereIsNoCapturingGroupNamed0InThisRegularExpression,
                        reference.Pos,
                        reference.End - reference.Pos,
                        reference.Name);
                    if (_groupSpecifiers.Count > 0)
                    {
                        string suggestion = Regexp.GetSpellingSuggestionForStrings(reference.Name, _groupSpecifiers.Keys);
                        if (suggestion.Length != 0)
                        {
                            Error(
                                DiagnosticMessages.DidYouMean0,
                                reference.Pos,
                                reference.End - reference.Pos,
                                suggestion);
                        }
                    }
                }
            }

            foreach (DecimalEscapeValue escape in _decimalEscapes)
            {
                if (escape.Value > _numberOfCapturingGroups)
                {
                    if (_numberOfCapturingGroups > 0)
                    {
                        Error(
                            DiagnosticMessages.ThisBackreferenceRefersToAGroupThatDoesNotExistThereAreOnly0CapturingGroupsInThisRegularExpression,
                            escape.Pos,
                            escape.End - escape.Pos,
                            _numberOfCapturingGroups);
                    }
                    else
                    {
                        Error(
                            DiagnosticMessages.ThisBackreferenceRefersToAGroupThatDoesNotExistThereAreNoCapturingGroupsInThisRegularExpression,
                            escape.Pos,
                            escape.End - escape.Pos);
                    }
                }
            }
        }
    }
}
