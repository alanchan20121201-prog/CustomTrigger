using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CustomTrigger.Data;

public enum CtValueKind
{
    Null,
    Text,
    Number,
    Bool,
    List,
    Dictionary
}

/// <summary>
/// A data error raised while resolving a value expression or evaluating a data block.
/// Codes are stable identifiers used by the engine and the history view.
/// </summary>
public sealed class CtValueException : Exception
{
    public CtValueException(string code, string message) : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>
/// Typed runtime value for M3 data blocks. Immutable; conversions follow
/// DESIGN §21.4.1 and §21.4.4 (invariant '.' decimals, JSON for collections).
/// </summary>
public sealed class CtValue
{
    public const int MaximumTextBytes = 1024 * 1024;
    public const int MaximumListItems = 10_000;
    public const int MaximumDictionaryKeys = 1_000;

    private readonly object? _payload;

    private CtValue(CtValueKind kind, object? payload)
    {
        Kind = kind;
        _payload = payload;
    }

    public CtValueKind Kind { get; }

    public string TypeName => Kind switch
    {
        CtValueKind.Text => "文字",
        CtValueKind.Number => "數字",
        CtValueKind.Bool => "布林",
        CtValueKind.List => "清單",
        CtValueKind.Dictionary => "字典",
        _ => "空值"
    };

    public static CtValue Null { get; } = new(CtValueKind.Null, null);

    public static CtValue OfText(string? value)
    {
        string text = value ?? "";
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > MaximumTextBytes)
        {
            throw new CtValueException("text_limit",
                $"文字超過 1 MB 上限（目前 {bytes:N0} bytes）。");
        }
        return new CtValue(CtValueKind.Text, text);
    }

    public static CtValue OfNumber(double value) => new(CtValueKind.Number, value);

    public static CtValue OfBool(bool value) => new(CtValueKind.Bool, value);

    public static CtValue OfList(IReadOnlyList<CtValue> items)
    {
        if (items.Count > MaximumListItems)
        {
            throw new CtValueException("list_limit",
                $"清單超過 {MaximumListItems:N0} 項上限（目前 {items.Count:N0} 項）。");
        }
        return new CtValue(CtValueKind.List, items.ToArray());
    }

    public static CtValue OfDictionary(IReadOnlyDictionary<string, CtValue> values)
    {
        if (values.Count > MaximumDictionaryKeys)
        {
            throw new CtValueException("dictionary_limit",
                $"字典超過 {MaximumDictionaryKeys:N0} 鍵上限（目前 {values.Count:N0} 鍵）。");
        }
        return new CtValue(CtValueKind.Dictionary,
            new Dictionary<string, CtValue>(values, StringComparer.Ordinal));
    }

    public string ToText() => Kind switch
    {
        CtValueKind.Text => (string)_payload!,
        CtValueKind.Number => ((double)_payload!).ToString("R", CultureInfo.InvariantCulture),
        CtValueKind.Bool => (bool)_payload! ? "true" : "false",
        CtValueKind.List or CtValueKind.Dictionary => ToJsonNode()?.ToJsonString() ?? "",
        _ => ""
    };

    public double ToNumber() => Kind switch
    {
        CtValueKind.Number => (double)_payload!,
        CtValueKind.Text => ParseNumber((string)_payload!),
        CtValueKind.Null => throw new CtValueException("type_error", "空值不能當數字使用。"),
        _ => throw new CtValueException("type_error",
            $"需要數字，但這個值是{TypeName}。")
    };

    public bool ToBool() => Kind switch
    {
        CtValueKind.Bool => (bool)_payload!,
        CtValueKind.Text when bool.TryParse(((string)_payload!).Trim(), out bool parsed) => parsed,
        CtValueKind.Text => throw new CtValueException("type_error",
            $"需要布林（true／false），但文字是「{(string)_payload!}」。"),
        _ => throw new CtValueException("type_error", $"需要布林，但這個值是{TypeName}。")
    };

    public IReadOnlyList<CtValue> AsList() => Kind switch
    {
        CtValueKind.List => (IReadOnlyList<CtValue>)_payload!,
        _ => throw new CtValueException("type_error", $"需要清單，但這個值是{TypeName}。")
    };

    public IReadOnlyDictionary<string, CtValue> AsDictionary() => Kind switch
    {
        CtValueKind.Dictionary => (IReadOnlyDictionary<string, CtValue>)_payload!,
        _ => throw new CtValueException("type_error", $"需要字典，但這個值是{TypeName}。")
    };

    public bool IsNull => Kind == CtValueKind.Null;

    public bool IsEmptyValue() => Kind switch
    {
        CtValueKind.Text => ((string)_payload!).Length == 0,
        CtValueKind.List => ((IReadOnlyList<CtValue>)_payload!).Count == 0,
        CtValueKind.Dictionary => ((IReadOnlyDictionary<string, CtValue>)_payload!).Count == 0,
        CtValueKind.Null => true,
        _ => throw new CtValueException("type_error",
            $"「是空的」只適用文字、清單或字典，不適用{TypeName}。")
    };

    /// <summary>DESIGN §21.4.3: numbers compare numerically, booleans as booleans, everything else as text.</summary>
    public bool EqualsValue(CtValue other)
    {
        if (Kind == CtValueKind.Number && other.Kind == CtValueKind.Number)
        {
            return ((double)_payload!).Equals((double)other._payload!);
        }
        if (Kind == CtValueKind.Bool && other.Kind == CtValueKind.Bool)
        {
            return (bool)_payload! == (bool)other._payload!;
        }
        return string.Equals(ToText(), other.ToText(), StringComparison.Ordinal);
    }

    /// <summary>Ordering for &gt;, &lt;, &gt;=, &lt;=. Text uses ordinal comparison; mixed numeric text is tried first.</summary>
    public int CompareTo(CtValue other)
    {
        if (Kind == CtValueKind.Number || other.Kind == CtValueKind.Number)
        {
            double left = ToNumber();
            double right = other.ToNumber();
            return left.CompareTo(right);
        }
        if (Kind == CtValueKind.Text && other.Kind == CtValueKind.Text)
        {
            return string.CompareOrdinal(ToText(), other.ToText());
        }
        throw new CtValueException("type_error",
            $"不能比較{TypeName}與{other.TypeName}；請先轉成型別相同的值。");
    }

    public JsonNode? ToJsonNode() => Kind switch
    {
        CtValueKind.Text => JsonValue.Create((string)_payload!),
        CtValueKind.Number => JsonValue.Create((double)_payload!),
        CtValueKind.Bool => JsonValue.Create((bool)_payload!),
        CtValueKind.List => new JsonArray(((IReadOnlyList<CtValue>)_payload!)
            .Select(item => item.ToJsonNode()).ToArray()),
        CtValueKind.Dictionary => ToJsonObject((IReadOnlyDictionary<string, CtValue>)_payload!),
        _ => null
    };

    public static CtValue FromJsonNode(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return Null;
            case JsonArray array:
            {
                List<CtValue> items = array.Select(FromJsonNode).ToList();
                return OfList(items);
            }
            case JsonObject obj:
            {
                Dictionary<string, CtValue> map = new(StringComparer.Ordinal);
                foreach (KeyValuePair<string, JsonNode?> pair in obj)
                {
                    map[pair.Key] = FromJsonNode(pair.Value);
                }
                return OfDictionary(map);
            }
            case JsonValue value:
            {
                return value.GetValueKind() switch
                {
                    JsonValueKind.String => OfText(value.GetValue<string>()),
                    JsonValueKind.True => OfBool(true),
                    JsonValueKind.False => OfBool(false),
                    JsonValueKind.Number => OfNumber(ToDouble(value)),
                    JsonValueKind.Null => Null,
                    _ => OfText(value.ToJsonString())
                };
            }
            default:
                return OfText(node.ToJsonString());
        }
    }

    public override string ToString() => ToText();

    private static JsonObject ToJsonObject(IReadOnlyDictionary<string, CtValue> values)
    {
        JsonObject obj = new();
        foreach (KeyValuePair<string, CtValue> pair in values)
        {
            obj[pair.Key] = pair.Value.ToJsonNode();
        }
        return obj;
    }

    private static double ToDouble(JsonValue value)
    {
        if (value.TryGetValue(out double number))
        {
            return number;
        }
        if (value.TryGetValue(out long integer))
        {
            return integer;
        }
        if (value.TryGetValue(out decimal precise))
        {
            return (double)precise;
        }
        return double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static double ParseNumber(string text)
    {
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                out double value))
        {
            return value;
        }
        throw new CtValueException("type_error",
            $"需要數字，但文字是「{Truncate(text)}」；請改成數字或先轉型。");
    }

    private static string Truncate(string text) =>
        text.Length <= 40 ? text : text[..40] + "…";
}
