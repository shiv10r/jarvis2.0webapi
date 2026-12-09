using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Agent.Policy;

/// <summary>
/// Tiny JSON-schema subset for tool args. Shorthand per arg: string(1..512), int(1..9), number(0..0.5), bool,
/// enum(a|b), id(prj_), iso, email, array(1..20):string(1..9) or array(0..5):@type, @type (object),
/// suffix ? = optional, suffix ?null = optional and JSON null accepted. Objects never allow extra keys
/// and duplicate keys are rejected.
/// </summary>
public static class ArgSpec
{
    public enum Kind { String, Int, Number, Bool, Enum, Id, Iso, Email, Array, Object }

    public sealed class Spec
    {
        public Kind Kind;
        public bool Optional, Nullable;
        public double Min = double.NegativeInfinity, Max = double.PositiveInfinity;
        public HashSet<string>? Values;
        public string Prefix = "";
        public Spec? Item;
        public ObjectSpec? Obj;
    }

    public sealed class ObjectSpec { public Dictionary<string, Spec> Props = new(StringComparer.Ordinal); }

    static readonly Regex Range = new(@"^\((-?[0-9.]*)\.\.(-?[0-9.]*)\)$", RegexOptions.CultureInvariant);
    static readonly Regex EmailRe = new(@"^[A-Za-z0-9._%+\-]{1,64}@[A-Za-z0-9.\-]{1,200}\.[A-Za-z]{2,24}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static ObjectSpec ParseObject(Dictionary<string, string> args, Dictionary<string, Dictionary<string, string>> types, LimitsConfig lim)
    {
        var o = new ObjectSpec();
        foreach (var (k, v) in args) o.Props[k] = ParseSpec(v, types, lim, 0);
        return o;
    }

    static Spec ParseSpec(string s, Dictionary<string, Dictionary<string, string>> types, LimitsConfig lim, int depth)
    {
        if (depth > 4) throw new InvalidDataException("schema depth");
        var sp = new Spec();
        if (s.EndsWith("?null")) { sp.Optional = sp.Nullable = true; s = s[..^5]; }
        else if (s.EndsWith('?')) { sp.Optional = true; s = s[..^1]; }
        if (s.StartsWith('@'))
        {
            sp.Kind = Kind.Object;
            sp.Obj = ParseObject(types.TryGetValue(s[1..], out var t) ? t : throw new InvalidDataException("type " + s), types, lim);
            return sp;
        }
        if (s.StartsWith("array"))
        {
            var colon = s.IndexOf(':');
            if (colon < 0) throw new InvalidDataException("array spec " + s);
            sp.Kind = Kind.Array; ParseRange(s[5..colon], sp, 0, 500);
            sp.Item = ParseSpec(s[(colon + 1)..], types, lim, depth + 1);
            return sp;
        }
        if (s.StartsWith("enum(") && s.EndsWith(')')) { sp.Kind = Kind.Enum; sp.Values = new HashSet<string>(s[5..^1].Split('|'), StringComparer.Ordinal); return sp; }
        if (s.StartsWith("id(") && s.EndsWith(')')) { sp.Kind = Kind.Id; sp.Prefix = s[3..^1]; return sp; }
        var paren = s.IndexOf('(');
        var name = paren < 0 ? s : s[..paren];
        sp.Kind = name switch
        {
            "string" => Kind.String, "int" => Kind.Int, "number" => Kind.Number, "bool" => Kind.Bool,
            "iso" => Kind.Iso, "email" => Kind.Email, _ => throw new InvalidDataException("kind " + s),
        };
        if (paren >= 0) ParseRange(s[paren..], sp, double.NegativeInfinity, double.PositiveInfinity);
        if (sp.Kind == Kind.String && paren < 0) sp.Max = lim.MaxStringChars;
        return sp;
    }

    static void ParseRange(string r, Spec sp, double dmin, double dmax)
    {
        var m = Range.Match(r);
        if (!m.Success) throw new InvalidDataException("range " + r);
        sp.Min = m.Groups[1].Length == 0 ? dmin : double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        sp.Max = m.Groups[2].Length == 0 ? dmax : double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Returns null when valid, else a short reason (never echoes arg values).</summary>
    public static string? Validate(ObjectSpec spec, JsonElement args, int maxDepth = 6)
        => args.ValueKind != JsonValueKind.Object ? "args must be an object" : CheckObject(spec, args, maxDepth);

    static string? CheckObject(ObjectSpec spec, JsonElement el, int depth)
    {
        if (depth < 0) return "too deep";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in el.EnumerateObject())
        {
            if (!seen.Add(p.Name)) return "duplicate key " + Trunc(p.Name);
            if (!spec.Props.TryGetValue(p.Name, out var sp)) return "unknown arg " + Trunc(p.Name);
            var err = CheckValue(sp, p.Value, depth - 1);
            if (err != null) return p.Name + ": " + err;
        }
        foreach (var (k, sp) in spec.Props)
            if (!sp.Optional && !seen.Contains(k)) return "missing " + k;
        return null;
    }

    static string Trunc(string s) => s.Length > 30 ? s[..30] : s;

    static string? CheckValue(Spec sp, JsonElement v, int depth)
    {
        if (v.ValueKind == JsonValueKind.Null) return sp.Nullable ? null : "null not allowed";
        switch (sp.Kind)
        {
            case Kind.Bool: return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? null : "expected bool";
            case Kind.Int:
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var i)) return "expected int";
                return i < sp.Min || i > sp.Max ? "out of range" : null;
            case Kind.Number:
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d) || double.IsNaN(d) || double.IsInfinity(d)) return "expected number";
                return d < sp.Min || d > sp.Max ? "out of range" : null;
            case Kind.Array:
                if (v.ValueKind != JsonValueKind.Array) return "expected array";
                var n = v.GetArrayLength();
                if (n < sp.Min || n > sp.Max) return "array length";
                foreach (var e in v.EnumerateArray()) { var err = CheckValue(sp.Item!, e, depth - 1); if (err != null) return err; }
                return null;
            case Kind.Object:
                return v.ValueKind != JsonValueKind.Object ? "expected object" : CheckObject(sp.Obj!, v, depth - 1);
        }
        if (v.ValueKind != JsonValueKind.String) return "expected string";
        var s = v.GetString()!;
        if (s.Contains('\0')) return "NUL char";
        switch (sp.Kind)
        {
            case Kind.Enum: return sp.Values!.Contains(s) ? null : "not an allowed value";
            case Kind.Id:
                return s.StartsWith(sp.Prefix, StringComparison.Ordinal) && s.Length > sp.Prefix.Length && s.Length <= 64
                    && s.Skip(sp.Prefix.Length).All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-') ? null : "bad id";
            case Kind.Iso:
                return s.Length <= 40 && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "bad date";
            case Kind.Email:
                try { return EmailRe.IsMatch(s) ? null : "bad email"; } catch (RegexMatchTimeoutException) { return "bad email"; }
            default:
                return s.Length < sp.Min || s.Length > sp.Max ? "string length" : null;
        }
    }
}
