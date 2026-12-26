using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.App.Services.Mcp;

/// <summary>Something an AI assistant asked for that is not possible; the message goes back to it.</summary>
public sealed class McpException(string message) : Exception(message);

/// <summary>Values of drawing objects and operations as JSON, and back with checks.</summary>
public static class McpValues
{
    public static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        bool b => b,
        int i => i,
        double d => Number(d),
        string s => s,
        Enum e => e.ToString(),
        Point2 p => new JsonArray(Number(p.X), Number(p.Y)),
        Point3 p => Point(p),
        Vertex v => new JsonArray(Number(v.Point.X), Number(v.Point.Y), Number(v.Point.Z), Number(v.Bulge)),
        OptionalPoint o => o.Point is { } p ? Point(p) : null,
        RgbColor c => c.ToString(),
        Matrix4 m => m.IsIdentity ? null : m.ToString(),
        IEnumerable list => new JsonArray(list.Cast<object?>().Select(ToJson).ToArray()),
        _ when IsRecord(value.GetType()) => new JsonObject(Members(value.GetType()).Select(m => KeyValuePair.Create(m.Name, ToJson(m.GetValue(value))))),
        _ => value.ToString(),
    };

    public static JsonNode? Number(double d) => double.IsFinite(d) ? Math.Round(d, 6) + 0.0 : null;

    public static JsonArray Point(Point3 p) => new(Number(p.X), Number(p.Y), Number(p.Z));

    private static bool IsRecord(Type t) => t.IsClass && t.GetMethod("<Clone>$") != null;

    private static IEnumerable<PropertyInfo> Members(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.SetMethod != null && p.Name != "EqualityContract" && p.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false });

    /// <summary>The names of an enumeration, "true/false" and so on: what a value may be, for the assistant.</summary>
    public static JsonNode TypeOf(Type t)
    {
        if (t.IsEnum) return new JsonArray(Enum.GetNames(t).Select(n => (JsonNode)n).ToArray());
        if (IsRecord(t) && t != typeof(OptionalPoint)) return new JsonObject(Members(t).Select(m => KeyValuePair.Create<string, JsonNode?>(m.Name, TypeOf(m.PropertyType))));
        return t == typeof(double) ? "number" : t == typeof(int) ? "integer" : t == typeof(bool) ? "boolean" : t == typeof(string) ? "string"
            : t == typeof(Point2) ? "[x, y]" : t == typeof(Point3) ? "[x, y, z]" : t == typeof(OptionalPoint) ? "[x, y] or null" : t.Name;
    }

    public static bool CanConvert(Type t) =>
        t.IsEnum || t == typeof(double) || t == typeof(int) || t == typeof(bool) || t == typeof(string) || t == typeof(Point2) || t == typeof(Point3) ||
        t == typeof(OptionalPoint) || t == typeof(RgbColor) || IsRecord(t) && Members(t).All(m => CanConvert(m.PropertyType));

    /// <summary>The value for a property; of a composite one only the members given change.</summary>
    public static object? FromJson(string name, JsonNode? node, Type t, object? current)
    {
        McpException Wrong(string expected) => new($"{name}: {node?.ToJsonString(McpProtocol.Json) ?? "null"} is not possible, expected {expected}.");

        if (t == typeof(OptionalPoint) && node == null) return OptionalPoint.None;
        if (t == typeof(double)) return Double(node) ?? throw Wrong("a number");
        if (t == typeof(int)) return Double(node) is { } i && i == Math.Floor(i) && Math.Abs(i) < int.MaxValue ? (int)i : throw Wrong("a whole number");
        if (t == typeof(bool)) return node is JsonValue b && b.TryGetValue<bool>(out var flag) ? flag : throw Wrong("true or false");
        if (t == typeof(string)) return node is JsonValue s && s.TryGetValue<string>(out var text) ? text : throw Wrong("a text");
        if (t.IsEnum)
        {
            // Numbers would be taken by TryParse too, also those without a name.
            if (node is JsonValue e && e.TryGetValue<string>(out var member) && member.Length > 0 && !char.IsAsciiDigit(member[0]) && member[0] is not ('-' or '+')
                && Enum.TryParse(t, member, ignoreCase: true, out var parsed)) return parsed;
            throw Wrong("one of " + string.Join(", ", Enum.GetNames(t)));
        }
        if (t == typeof(Point2) && Coordinates(node, 2, 2) is { } xy) return new Point2(xy[0], xy[1]);
        if (t == typeof(Point3) && Coordinates(node, 2, 3) is { } xyz) return ToPoint(xyz);
        if (t == typeof(OptionalPoint) && Coordinates(node, 2, 3) is { } start) return new OptionalPoint(ToPoint(start));
        if (t == typeof(RgbColor) && Coordinates(node, 3, 3) is { } c && c.All(v => v is >= 0 and <= 255)) return new RgbColor((byte)c[0], (byte)c[1], (byte)c[2]);
        if (IsRecord(t) && node is JsonObject values && current != null)
        {
            // Records have init-only properties: a copy, then its members.
            var copy = t.GetMethod("<Clone>$")!.Invoke(current, null)!;
            foreach (var (key, value) in values)
            {
                var m = Members(t).FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? throw new McpException($"{name} has no {key}; it has {string.Join(", ", Members(t).Select(p => p.Name))}.");
                m.SetValue(copy, FromJson($"{name}.{m.Name}", value, m.PropertyType, m.GetValue(copy)));
            }
            return copy;
        }
        throw Wrong(TypeOf(t).ToJsonString(McpProtocol.Json));
    }

    public static Point3 ToPoint(double[] v) => new(v[0], v[1], v.Length > 2 ? v[2] : 0);

    /// <summary>Between <paramref name="min"/> and <paramref name="max"/> numbers in a list, else null.</summary>
    public static double[]? Coordinates(JsonNode? node, int min, int max)
    {
        if (node is not JsonArray list || list.Count < min || list.Count > max) return null;
        var values = list.Select(Double).ToList();
        return values.Any(v => v == null) ? null : values.Select(v => v!.Value).ToArray();
    }

    public static double? Double(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && Math.Abs(d) < 1e7 ? d : null;
}
