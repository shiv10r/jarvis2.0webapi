using System.Text.Json;
using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

internal static class SchemaValidatorTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS helpers: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL helpers: {name}: {e.Message}"); }
        }
        void True(bool v, string what) { if (!v) throw new Exception(what); }
        static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();
        void Errors(string value, string schema, params string[] want)
        {
            var got = SchemaValidator.Validate(J(value), J(schema));
            True(got.Count == want.Length && got.SequenceEqual(want), $"want [{string.Join(" | ", want)}], got [{string.Join(" | ", got)}]");
        }

        await T("valid object", () =>
        {
            Errors("""{"name":"Ada","age":36}""", """{"type":"object","required":["name","age"],"properties":{"name":{"type":"string","minLength":2},"age":{"type":"integer","minimum":18}}}""");
            return Task.CompletedTask;
        });

        await T("missing required", () =>
        {
            Errors("""{"name":"Ada"}""", """{"type":"object","required":["name","age"]}""", "$.age: required");
            return Task.CompletedTask;
        });

        await T("wrong type", () =>
        {
            Errors("""{"name":7}""", """{"type":"object","properties":{"name":{"type":"string"}}}""", "$.name: expected string");
            return Task.CompletedTask;
        });

        await T("enum miss", () =>
        {
            Errors("""{"mode":"slow"}""", """{"type":"object","properties":{"mode":{"enum":["fast","auto"]}}}""", "$.mode: not in enum");
            return Task.CompletedTask;
        });

        await T("string too short and too long", () =>
        {
            Errors("\"ab\"", """{"type":"string","minLength":3}""", "$: too short (min 3)");
            Errors("\"abcdef\"", """{"type":"string","maxLength":5}""", "$: too long (max 5)");
            return Task.CompletedTask;
        });

        await T("number below minimum and above maximum", () =>
        {
            Errors("0", """{"type":"number","minimum":1}""", "$: must be >= 1");
            Errors("11", """{"type":"number","maximum":10}""", "$: must be <= 10");
            return Task.CompletedTask;
        });

        await T("1.5 is a number but not an integer", () =>
        {
            Errors("1.5", """{"type":"integer"}""", "$: expected integer");
            Errors("2", """{"type":"integer"}""");
            return Task.CompletedTask;
        });

        await T("array items carry their index in the path", () =>
        {
            Errors("""["ok","fine",9]""", """{"type":"array","items":{"type":"string"}}""", "$.items[2]: expected string");
            return Task.CompletedTask;
        });

        await T("nested path", () =>
        {
            Errors("""{"a":{"b":true}}""", """{"type":"object","properties":{"a":{"type":"object","required":["b","c"]}}}""", "$.a.c: required");
            return Task.CompletedTask;
        });

        await T("very deep nesting returns one error instead of recursing", () =>
        {
            var value = "0";
            var schema = """{"type":"number"}""";
            for (var i = 0; i < 25; i++)
            {
                value = "[" + value + "]";
                schema = """{"type":"array","items":""" + schema + "}";
            }
            Errors(value, schema, "$: too deep");
            return Task.CompletedTask;
        });

        await T("a schema without a type accepts anything", () =>
        {
            Errors("42", """{"description":"anything"}""");
            Errors("\"text\"", """{"properties":{}}""");
            return Task.CompletedTask;
        });

        await T("a nonsense schema never throws", () =>
        {
            var got = SchemaValidator.Validate(J("""{"a":1}"""), J("""{"type":42,"required":"a","properties":[],"minLength":"x","items":7}"""));
            True(got.Count == 0, "nonsense schema produced errors: " + string.Join(" | ", got));
            return Task.CompletedTask;
        });

        return failed;
    }
}
