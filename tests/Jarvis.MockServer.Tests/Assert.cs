namespace Jarvis.MockServer.Tests;

internal static class Check
{
    public static void True(bool cond, string message)
    {
        if (!cond) throw new InvalidOperationException(message);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected '{expected}', got '{actual}'");
    }
}
