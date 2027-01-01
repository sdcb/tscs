// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go.

namespace TypeScriptCS.Diagnostics;

/// <summary>Identifies the severity and display treatment of a diagnostic message.</summary>
public enum Category : int
{
    /// <summary>A warning diagnostic.</summary>
    Warning = 0,

    /// <summary>An error diagnostic.</summary>
    Error = 1,

    /// <summary>A suggestion diagnostic.</summary>
    Suggestion = 2,

    /// <summary>An informational message diagnostic.</summary>
    Message = 3,
}

/// <summary>Provides the lowercase category name used by upstream diagnostics.</summary>
public static class CategoryExtensions
{
    /// <summary>Returns the lowercase name of <paramref name="category"/>.</summary>
    /// <exception cref="InvalidOperationException">The category value is not defined.</exception>
    public static string Name(this Category category)
    {
        return category switch
        {
            Category.Warning => "warning",
            Category.Error => "error",
            Category.Suggestion => "suggestion",
            Category.Message => "message",
            _ => throw new InvalidOperationException("Unhandled diagnostic category"),
        };
    }
}
