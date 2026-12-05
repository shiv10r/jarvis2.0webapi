using System.Text.Json;
using Jarvis.Agent.Policy;

namespace Jarvis.Agent.Tests;

/// <summary>Tiny console harness: "PASS name" or "FAIL name: reason".</summary>
static class Kit
{
    public static int Passed, Failed;

    public static void T(string name, Action body)
    {
        try { body(); Passed++; Console.WriteLine($"PASS {name}"); }
        catch (Exception e) { Failed++; Console.WriteLine($"FAIL {name}: {e.Message}"); }
    }

    public static void True(bool v, string what) { if (!v) throw new Exception(what); }
    public static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();

    public static string PolicyPath => Path.Combine(AppContext.BaseDirectory, "policy.json");
    public static readonly Lazy<PolicyConfig> Config = new(() => PolicyConfig.LoadFile(PolicyPath));
}
