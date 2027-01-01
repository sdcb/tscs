// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go.

using System.Collections.Generic;
using System.Threading;

namespace TypeScriptCS.Diagnostics;

/// <summary>Provides the generated diagnostic table and key lookup.</summary>
public static partial class DiagnosticMessages
{
    private static readonly Lazy<Dictionary<Key, Message>> MessagesByKeyFactory = new(
        CreateMessagesByKey,
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Gets the diagnostic lookup built on first use, keyed by stable key.</summary>
    public static IReadOnlyDictionary<Key, Message> MessagesByKey => MessagesByKeyFactory.Value;

    internal static Message? KeyToMessage(Key key)
    {
        return MessagesByKey.TryGetValue(key, out var message) ? message : null;
    }

    /// <summary>Creates an ad hoc error message with code -1 and key "-1".</summary>
    public static Message NewAdHocMessage(string message)
    {
        return new Message(code: -1, category: Category.Error, key: "-1", text: message);
    }

    private static Dictionary<Key, Message> CreateMessagesByKey()
    {
        var messages = new Dictionary<Key, Message>(s_allMessages.Length);
        foreach (var message in s_allMessages)
        {
            messages.Add(message.Key, message);
        }

        return messages;
    }
}
