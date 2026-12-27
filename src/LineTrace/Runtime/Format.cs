using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LineTrace;

// Turns a value into short text.
internal static class Format
{
    const int ValueLimit = 100;

    [ThreadStatic] static int nesting;
    static readonly ConcurrentDictionary<Type, bool> Lazy = new();
    static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Json(string text) => JsonSerializer.Serialize(text, Relaxed);

    internal static string Value<T>(T value)
    {
        // Formatting can run the student's own code (a ToString, say), which must not be traced.
        Trace.Formatting = true;
        nesting = 0;
        try
        {
            var text = value is null ? "Nothing" : Text(value);
            return text.Length > ValueLimit ? text[..ValueLimit] : text;
        }
        catch (Exception)
        {
            return "?";
        }
        finally
        {
            Trace.Formatting = false;
        }
    }

    static string Text(object value)
    {
        switch (value)
        {
            case string s: return Json(s);
            case char c: return $"{Json(c.ToString())}c";
            case bool b: return b ? "True" : "False";
            case Enum: return value.ToString()!;
            case double or float:
                var number = ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
                return number.All(c => char.IsDigit(c) || c == '-') ? number + ".0" : number;
            case IFormattable f when value.GetType().IsPrimitive || value is decimal: return f.ToString(null, CultureInfo.InvariantCulture);
            case Delegate: return "<lambda>";
            case Exception e: return $"{e.GetType().Name}: {e.Message}";
        }
        var type = value.GetType();
        // Listing a lazy sequence would run the student's code again, so only collections with a known size are listed.
        if (Lazy.GetOrAdd(type, IsLazy)) return "<sequence>";
        if (Fields(value, type) is { } fields) return fields;
        return value switch
        {
            IDictionary d => "{" + string.Join(", ", d.Keys.Cast<object>().Select(k => $"{{{Item(k)}, {Item(d[k])}}}")) + "}",
            IEnumerable e => "{" + string.Join(", ", e.Cast<object>().Select(Item)) + "}",
            ITuple t => "(" + string.Join(", ", Enumerable.Range(0, t.Length).Select(i => Item(t[i]))) + ")",
            _ => value.ToString() ?? "Nothing",
        };
    }

    static string Item(object? value) => value is null ? "Nothing" : Text(value);

    // An object of one of the student's own classes, with no ToString of its own, is shown
    // with its fields, in the way Visual Basic creates one: Robot With {.Position = 3}.
    // The field behind a property such as `Position` is called "_Position".
    static string? Fields(object value, Type type)
    {
        if (type.Assembly != Assembly.GetEntryAssembly() || type.Name.Contains('$')) return null;
        if (type.GetMethod("ToString", Type.EmptyTypes)!.DeclaringType is { } owner && owner != typeof(object) && owner != typeof(ValueType)) return null;
        if (++nesting > 2) return type.Name;
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(f => $".{Property(type, f.Name)} = {Item(f.GetValue(value))}");
        return $"{type.Name.Split('`')[0]} With {{{string.Join(", ", fields)}}}";
    }

    static string Property(Type type, string field) =>
        field.StartsWith('_') && type.GetProperty(field[1..], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is not null ? field[1..] : field;

    static bool IsLazy(Type type) =>
        typeof(IEnumerable).IsAssignableFrom(type) && !typeof(ICollection).IsAssignableFrom(type) &&
        !type.GetInterfaces().Any(i => i.IsGenericType &&
            (i.GetGenericTypeDefinition() == typeof(ICollection<>) || i.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)));
}
