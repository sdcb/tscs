// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications for TypeScriptCS.

using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    internal const int MinKeywordLength = 2;
    internal const int MaxKeywordLength = 11;
    internal const uint KeywordHashMultiplier = 0x9E6867BF;

    private readonly struct KeywordEntry(string text, Kind kind)
    {
        internal string? Text { get; } = text;
        internal Kind Kind { get; } = kind;
    }

    internal static readonly Dictionary<string, Kind> TextToKeyword = new(StringComparer.Ordinal)
    {
        ["abstract"] = Kind.AbstractKeyword,
        ["accessor"] = Kind.AccessorKeyword,
        ["any"] = Kind.AnyKeyword,
        ["as"] = Kind.AsKeyword,
        ["asserts"] = Kind.AssertsKeyword,
        ["assert"] = Kind.AssertKeyword,
        ["bigint"] = Kind.BigIntKeyword,
        ["boolean"] = Kind.BooleanKeyword,
        ["break"] = Kind.BreakKeyword,
        ["case"] = Kind.CaseKeyword,
        ["catch"] = Kind.CatchKeyword,
        ["class"] = Kind.ClassKeyword,
        ["continue"] = Kind.ContinueKeyword,
        ["const"] = Kind.ConstKeyword,
        ["constructor"] = Kind.ConstructorKeyword,
        ["debugger"] = Kind.DebuggerKeyword,
        ["declare"] = Kind.DeclareKeyword,
        ["default"] = Kind.DefaultKeyword,
        ["defer"] = Kind.DeferKeyword,
        ["delete"] = Kind.DeleteKeyword,
        ["do"] = Kind.DoKeyword,
        ["else"] = Kind.ElseKeyword,
        ["enum"] = Kind.EnumKeyword,
        ["export"] = Kind.ExportKeyword,
        ["extends"] = Kind.ExtendsKeyword,
        ["false"] = Kind.FalseKeyword,
        ["finally"] = Kind.FinallyKeyword,
        ["for"] = Kind.ForKeyword,
        ["from"] = Kind.FromKeyword,
        ["function"] = Kind.FunctionKeyword,
        ["get"] = Kind.GetKeyword,
        ["if"] = Kind.IfKeyword,
        ["implements"] = Kind.ImplementsKeyword,
        ["import"] = Kind.ImportKeyword,
        ["in"] = Kind.InKeyword,
        ["infer"] = Kind.InferKeyword,
        ["instanceof"] = Kind.InstanceOfKeyword,
        ["interface"] = Kind.InterfaceKeyword,
        ["intrinsic"] = Kind.IntrinsicKeyword,
        ["is"] = Kind.IsKeyword,
        ["keyof"] = Kind.KeyOfKeyword,
        ["let"] = Kind.LetKeyword,
        ["module"] = Kind.ModuleKeyword,
        ["namespace"] = Kind.NamespaceKeyword,
        ["never"] = Kind.NeverKeyword,
        ["new"] = Kind.NewKeyword,
        ["null"] = Kind.NullKeyword,
        ["number"] = Kind.NumberKeyword,
        ["object"] = Kind.ObjectKeyword,
        ["package"] = Kind.PackageKeyword,
        ["private"] = Kind.PrivateKeyword,
        ["protected"] = Kind.ProtectedKeyword,
        ["public"] = Kind.PublicKeyword,
        ["override"] = Kind.OverrideKeyword,
        ["out"] = Kind.OutKeyword,
        ["readonly"] = Kind.ReadonlyKeyword,
        ["require"] = Kind.RequireKeyword,
        ["global"] = Kind.GlobalKeyword,
        ["return"] = Kind.ReturnKeyword,
        ["satisfies"] = Kind.SatisfiesKeyword,
        ["set"] = Kind.SetKeyword,
        ["source"] = Kind.SourceKeyword,
        ["static"] = Kind.StaticKeyword,
        ["string"] = Kind.StringKeyword,
        ["super"] = Kind.SuperKeyword,
        ["switch"] = Kind.SwitchKeyword,
        ["symbol"] = Kind.SymbolKeyword,
        ["this"] = Kind.ThisKeyword,
        ["throw"] = Kind.ThrowKeyword,
        ["true"] = Kind.TrueKeyword,
        ["try"] = Kind.TryKeyword,
        ["type"] = Kind.TypeKeyword,
        ["typeof"] = Kind.TypeOfKeyword,
        ["undefined"] = Kind.UndefinedKeyword,
        ["unique"] = Kind.UniqueKeyword,
        ["unknown"] = Kind.UnknownKeyword,
        ["using"] = Kind.UsingKeyword,
        ["var"] = Kind.VarKeyword,
        ["void"] = Kind.VoidKeyword,
        ["while"] = Kind.WhileKeyword,
        ["with"] = Kind.WithKeyword,
        ["yield"] = Kind.YieldKeyword,
        ["async"] = Kind.AsyncKeyword,
        ["await"] = Kind.AwaitKeyword,
        ["of"] = Kind.OfKeyword,
    };

    // keywordHashMultiplier gives keywordHash no collisions over TextToKeyword. If the keyword set changes,
    // search odd multipliers upwards from 0x9E3779B1 for a new one.
    private static readonly KeywordEntry[] KeywordTable = BuildKeywordTable();

    // KeywordTable is a perfect hash of TextToKeyword, indexed by KeywordHash, so a lookup is one hash plus one comparison.
    private static KeywordEntry[] BuildKeywordTable()
    {
        KeywordEntry[] table = new KeywordEntry[256];
        foreach (KeyValuePair<string, Kind> pair in TextToKeyword)
        {
            string text = pair.Key;
            if (text.Length < MinKeywordLength || text.Length > MaxKeywordLength ||
                text[0] < 'a' || text[0] > 'z' || !Ascii.IsValid(text.AsSpan()))
            {
                throw new InvalidOperationException("keyword " + text + " is outside the bounds checked by LookupKeyword");
            }
            int index = KeywordHash(text.AsSpan(), KeywordHashMultiplier);
            ref KeywordEntry entry = ref table[index];
            if (entry.Text is not null)
            {
                throw new InvalidOperationException("KeywordHashMultiplier collides on " + entry.Text + " and " + text);
            }
            table[index] = new KeywordEntry(text, pair.Value);
        }
        return table;
    }

    /// <summary>Hashes an ASCII keyword, requiring a UTF-8 byte length of at least two.</summary>
    internal static byte KeywordHash(ReadOnlySpan<byte> bytes, uint multiplier)
    {
        uint value = (uint)bytes.Length |
            (uint)bytes[0] << 8 |
            (uint)bytes[1] << 16 |
            (uint)bytes[bytes.Length - 1] << 24;
        return (byte)(unchecked(value * multiplier) >> 24);
    }

    /// <summary>Hashes an ASCII keyword span using the same formula as KeywordHash.</summary>
    private static byte KeywordHash(ReadOnlySpan<char> text, uint multiplier)
    {
        uint value = (uint)text.Length |
            (uint)text[0] << 8 |
            (uint)text[1] << 16 |
            (uint)text[text.Length - 1] << 24;
        return (byte)(unchecked(value * multiplier) >> 24);
    }

    /// <summary>Returns the keyword kind for the exact lowercase text, or Unknown.</summary>
    internal static Kind LookupKeyword(string str)
    {
        int length = str.Length;
        if (length < MinKeywordLength || length > MaxKeywordLength)
        {
            return Kind.Unknown;
        }

        char first = str[0];
        if (first < 'a' || first > 'z' || !Ascii.IsValid(str.AsSpan()))
        {
            return Kind.Unknown;
        }

        KeywordEntry entry = KeywordTable[KeywordHash(str.AsSpan(), KeywordHashMultiplier)];
        if (string.Equals(entry.Text, str, StringComparison.Ordinal))
        {
            return entry.Kind;
        }
        return Kind.Unknown;
    }

    internal static readonly Dictionary<string, Kind> TextToToken = BuildTextToToken();

    private static Dictionary<string, Kind> BuildTextToToken()
    {
        Dictionary<string, Kind> map = new(StringComparer.Ordinal)
        {
            ["{"] = Kind.OpenBraceToken,
            ["}"] = Kind.CloseBraceToken,
            ["("] = Kind.OpenParenToken,
            [")"] = Kind.CloseParenToken,
            ["["] = Kind.OpenBracketToken,
            ["]"] = Kind.CloseBracketToken,
            ["."] = Kind.DotToken,
            ["..."] = Kind.DotDotDotToken,
            [";"] = Kind.SemicolonToken,
            [","] = Kind.CommaToken,
            ["<"] = Kind.LessThanToken,
            [">"] = Kind.GreaterThanToken,
            ["<="] = Kind.LessThanEqualsToken,
            [">="] = Kind.GreaterThanEqualsToken,
            ["=="] = Kind.EqualsEqualsToken,
            ["!="] = Kind.ExclamationEqualsToken,
            ["==="] = Kind.EqualsEqualsEqualsToken,
            ["!=="] = Kind.ExclamationEqualsEqualsToken,
            ["=>"] = Kind.EqualsGreaterThanToken,
            ["+"] = Kind.PlusToken,
            ["-"] = Kind.MinusToken,
            ["**"] = Kind.AsteriskAsteriskToken,
            ["*"] = Kind.AsteriskToken,
            ["/"] = Kind.SlashToken,
            ["%"] = Kind.PercentToken,
            ["++"] = Kind.PlusPlusToken,
            ["--"] = Kind.MinusMinusToken,
            ["<<"] = Kind.LessThanLessThanToken,
            ["</"] = Kind.LessThanSlashToken,
            [">>"] = Kind.GreaterThanGreaterThanToken,
            [">>>"] = Kind.GreaterThanGreaterThanGreaterThanToken,
            ["&"] = Kind.AmpersandToken,
            ["|"] = Kind.BarToken,
            ["^"] = Kind.CaretToken,
            ["!"] = Kind.ExclamationToken,
            ["~"] = Kind.TildeToken,
            ["&&"] = Kind.AmpersandAmpersandToken,
            ["||"] = Kind.BarBarToken,
            ["?"] = Kind.QuestionToken,
            ["??"] = Kind.QuestionQuestionToken,
            ["?."] = Kind.QuestionDotToken,
            [":"] = Kind.ColonToken,
            ["="] = Kind.EqualsToken,
            ["+="] = Kind.PlusEqualsToken,
            ["-="] = Kind.MinusEqualsToken,
            ["*="] = Kind.AsteriskEqualsToken,
            ["**="] = Kind.AsteriskAsteriskEqualsToken,
            ["/="] = Kind.SlashEqualsToken,
            ["%="] = Kind.PercentEqualsToken,
            ["<<="] = Kind.LessThanLessThanEqualsToken,
            [">>="] = Kind.GreaterThanGreaterThanEqualsToken,
            [">>>="] = Kind.GreaterThanGreaterThanGreaterThanEqualsToken,
            ["&="] = Kind.AmpersandEqualsToken,
            ["|="] = Kind.BarEqualsToken,
            ["^="] = Kind.CaretEqualsToken,
            ["||="] = Kind.BarBarEqualsToken,
            ["&&="] = Kind.AmpersandAmpersandEqualsToken,
            ["??="] = Kind.QuestionQuestionEqualsToken,
            ["@"] = Kind.AtToken,
            ["#"] = Kind.HashToken,
            ["`"] = Kind.BacktickToken,
        };
        foreach (KeyValuePair<string, Kind> pair in TextToKeyword)
        {
            map.Add(pair.Key, pair.Value);
        }
        return map;
    }

    private static readonly string[] TokenToText = BuildTokenToText();

    private static string[] BuildTokenToText()
    {
        string[] result = new string[(int)Kind.Count];
        Array.Fill(result, string.Empty);
        foreach (KeyValuePair<string, Kind> pair in TextToToken)
        {
            result[(int)pair.Value] = pair.Key;
        }
        return result;
    }
}
