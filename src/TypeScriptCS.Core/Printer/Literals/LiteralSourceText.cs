// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/utilities.go (GetSourceTextOfNodeFromSourceFile).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: slices source text by UTF-8/WTF-8 byte positions while preserving lone surrogates.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Printer.Literals;

/// <summary>Extracts original source text for literal nodes using UTF-8 byte ranges.</summary>
internal static class LiteralSourceText
{
    /// <summary>
    /// Returns the source slice for <paramref name="node"/>, optionally including leading trivia,
    /// and applies the upstream JSDoc and reparser-transformed literal adjustments.
    /// </summary>
    internal static string GetSourceTextOfNodeFromSourceFile(
        SourceFile sourceFile,
        Node node,
        bool includeTrivia)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(node);

        if (NodeIsMissing(node))
        {
            return string.Empty;
        }

        int pos = node.Pos();
        if (!includeTrivia)
        {
            pos = ScannerClass.SkipTrivia(sourceFile.Text, pos);
        }

        byte[] bytes = EncodeWTF8(sourceFile.Text);
        if (pos < 0 || node.End() < pos || node.End() > bytes.Length)
        {
            throw new InvalidOperationException("Source text range is outside the source file.");
        }

        string text = DecodeWTF8(bytes.AsSpan(pos, node.End() - pos));
        if (IsJSDocTypeExpressionOrChild(node))
        {
            text = ScannerClass.NormalizeJSDocTypeSourceText(text);
        }

        if ((node.Flags & NodeFlags.ReparserTransformedLiteral) != 0)
        {
            if (AstTools.IsStringLiteral(node))
            {
                string quote = (((StringLiteral)node).TokenFlags & TokenFlags.SingleQuote) != 0 ? "'" : "\"";
                return quote + text + quote;
            }

            if (AstTools.IsIdentifier(node))
            {
                return ((Identifier)node).Text;
            }

            throw new InvalidOperationException("Unexpected reparser-transformed node kind");
        }

        return text;
    }

    private static bool NodeIsMissing(Node node)
    {
        return node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile;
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

        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (AstTools.IsTypeNodeKind(current.Kind))
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] EncodeWTF8(string text)
    {
        byte[] bytes = new byte[Writer.JsStringEncoding.GetByteLength(text)];
        int position = 0;
        for (int index = 0; index < text.Length;)
        {
            int ch = Writer.JsStringEncoding.DecodeRune(text, index, out int charCount, out _);
            if (ch <= 0x7F)
            {
                bytes[position++] = (byte)ch;
            }
            else if (ch <= 0x7FF)
            {
                bytes[position++] = (byte)(0xC0 | (ch >> 6));
                bytes[position++] = (byte)(0x80 | (ch & 0x3F));
            }
            else if (ch <= 0xFFFF)
            {
                bytes[position++] = (byte)(0xE0 | (ch >> 12));
                bytes[position++] = (byte)(0x80 | ((ch >> 6) & 0x3F));
                bytes[position++] = (byte)(0x80 | (ch & 0x3F));
            }
            else
            {
                bytes[position++] = (byte)(0xF0 | (ch >> 18));
                bytes[position++] = (byte)(0x80 | ((ch >> 12) & 0x3F));
                bytes[position++] = (byte)(0x80 | ((ch >> 6) & 0x3F));
                bytes[position++] = (byte)(0x80 | (ch & 0x3F));
            }

            index += charCount;
        }

        return bytes;
    }

    private static string DecodeWTF8(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        StringBuilder result = new(bytes.Length);
        int position = 0;
        while (position < bytes.Length)
        {
            if (bytes[position] == 0xED &&
                position + 2 < bytes.Length &&
                bytes[position + 1] >= 0xA0 && bytes[position + 1] <= 0xBF &&
                bytes[position + 2] >= 0x80 && bytes[position + 2] <= 0xBF)
            {
                int surrogate = 0xD000 |
                                ((bytes[position + 1] & 0x3F) << 6) |
                                (bytes[position + 2] & 0x3F);
                result.Append((char)surrogate);
                position += 3;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(bytes[position..], out Rune rune, out int size);
            if (status == OperationStatus.Done)
            {
                result.Append(rune.ToString());
                position += size;
            }
            else
            {
                result.Append('\uFFFD');
                position++;
            }
        }

        return result.ToString();
    }
}
