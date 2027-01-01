// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/packagejson tests.
// Apache-2.0 modifications: assertion helpers for the standalone verifier.

namespace TypeScriptCS.Verify.PackageJson;

internal sealed class TestContext
{
    internal int Assertions { get; private set; }

    internal void Equal<T>(T expected, T actual, string name)
    {
        Assertions++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
        }
    }

    internal void True(bool condition, string name)
    {
        Assertions++;
        if (!condition)
        {
            throw new InvalidOperationException(name + ": condition was false");
        }
    }

    internal void False(bool condition, string name) => True(!condition, name);

    internal void Same(object? expected, object? actual, string name)
    {
        Assertions++;
        if (!ReferenceEquals(expected, actual))
        {
            throw new InvalidOperationException(name + ": references differ");
        }
    }

    internal void NotSame(object? left, object? right, string name)
    {
        Assertions++;
        if (ReferenceEquals(left, right))
        {
            throw new InvalidOperationException(name + ": references unexpectedly match");
        }
    }

    internal void SequenceEqual<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual, string name)
    {
        Equal(expected.Count, actual.Count, name + " count");
        for (int i = 0; i < expected.Count; i++)
        {
            Equal(expected[i], actual[i], name + "[" + i + "]");
        }
    }

    internal void Throws<TException>(Action action, string name)
        where TException : Exception
    {
        Assertions++;
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException(name + ": expected exception was not thrown");
    }
}
