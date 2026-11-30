using System.Text.Json;
using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>The small JSON-schema subset checker. Returns the number of failures.</summary>
internal static class SchemaValidatorTests
{
    private static IReadOnlyList<string> V(string json, string schema)
    {
        using var v = JsonDocument.Parse(json);
        using var s = JsonDocument.Parse(schema);
        return SchemaValidator.Validate(v.RootElement.Clone(), s.RootElement.Clone());
    }

    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, bool ok, string why = "")
        {
            if (ok) Console.WriteLine($"PASS helpers: {name}");
            else { failed++; Console.WriteLine($"FAIL helpers: {name}: {why}"); }
        }
        const string person = """{"type":"object","required":["name"],"properties":{"name":{"type":"string","minLength":2,"maxLength":5},"age":{"type":"integer","minimum":1}}}""";

        T("a valid object has no errors", V("""{"name":"Ravi","age":30}""", person).Count == 0);
        var missing = V("{}", person);
        T("a missing required field is named", missing.Count == 1 && missing[0] == "$.name: is required", string.Join("|", missing));
        var wrong = V("""{"name":5}""", person);
        T("a wrong type says what was expected", wrong.Contains("$.name: expected string"), string.Join("|", wrong));
        T("an enum miss is reported", V("\"c\"", """{"enum":["a","b"]}""").Count == 1);
        T("a short string is reported", V("""{"name":"R"}""", person).Any(e => e.Contains("at least 2")));
        T("a long string is reported", V("""{"name":"Ravindra"}""", person).Any(e => e.Contains("at most 5")));
        T("a number below the minimum is reported", V("""{"name":"Ravi","age":0}""", person).Contains("$.age: must be >= 1"));
        T("1.5 is a number but not an integer", V("1.5", """{"type":"integer"}""").Count == 1 && V("1.5", """{"type":"number"}""").Count == 0);
        var arr = V("""[{"qty":1},{"qty":0}]""", """{"type":"array","items":{"type":"object","properties":{"qty":{"type":"integer","minimum":1}}}}""");
        T("array items carry their index in the path", arr.Contains("$[1].qty: must be >= 1"), string.Join("|", arr));
        T("a schema without a type accepts anything", V("""{"a":[1,"x",null]}""", "{}").Count == 0);

        var deep = string.Concat(Enumerable.Repeat("[", 30)) + string.Concat(Enumerable.Repeat("]", 30));
        var deepSchema = "{\"type\":\"array\",\"items\":" + string.Concat(Enumerable.Repeat("{\"type\":\"array\",\"items\":", 28)) + "{}" + string.Concat(Enumerable.Repeat("}", 28)) + "}";
        var tooDeep = V(deep, deepSchema);
        T("very deep nesting returns one error instead of recursing", tooDeep.Count == 1 && tooDeep[0] == "$: too deep", string.Join("|", tooDeep));
        T("a nonsense schema never throws", V("1", "\"just a string\"").Count == 0);
        return Task.FromResult(failed);
    }
}
