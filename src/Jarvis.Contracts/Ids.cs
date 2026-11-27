namespace Jarvis.Contracts;

/// <summary>Prefixed opaque ID helpers (run_, stp_, tc_, apr_ ...).</summary>
public static class Ids
{
    public static string New(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];
    public static string NewRun() => New("run");
}
