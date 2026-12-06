using System.Globalization;
using System.Text.Json.Nodes;
using CustomTrigger.Models;

namespace CustomTrigger.Data;

/// <summary>
/// One run's named variables (DESIGN §21.4.1): letters/digits/underscore,
/// 1–50 characters, at most 32 distinct names. Values live for one run only.
/// </summary>
public sealed class VariableStore
{
    public const int MaximumVariables = 32;
    public const int MaximumNameLength = 50;

    private readonly Dictionary<string, CtValue> _values = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, CtValue> Values => _values;

    public int Count => _values.Count;

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) &&
        name.Length <= MaximumNameLength &&
        name.All(character => char.IsLetterOrDigit(character) || character == '_');

    public void Set(string name, CtValue value)
    {
        if (!IsValidName(name))
        {
            throw new CtValueException("variable_name",
                $"變數名稱必須是 1–{MaximumNameLength} 個中英數字或底線，目前是「{name}」。");
        }
        if (!_values.ContainsKey(name) && _values.Count >= MaximumVariables)
        {
            throw new CtValueException("variable_limit",
                $"一次執行最多 {MaximumVariables} 個變數；請重複使用既有名稱。");
        }
        _values[name] = value;
    }

    public CtValue Get(string name)
    {
        if (_values.TryGetValue(name, out CtValue? value))
        {
            return value;
        }
        throw new CtValueException("variable_not_found",
            $"找不到變數「{name}」；請先用「設定變數」建立它。");
    }

    public bool TryGet(string name, out CtValue value) => _values.TryGetValue(name, out value!);

    public void Clear() => _values.Clear();
}

/// <summary>
/// Everything a value expression can read at one point of a run: the shared
/// variable store plus the current magic-variable frame (loop item, index,
/// menu choice, previous output).
/// </summary>
public sealed class ValueContext
{
    public ValueContext(VariableStore variables)
    {
        Variables = variables;
    }

    public VariableStore Variables { get; }

    public CtValue? PreviousOutput { get; init; }

    public CtValue? CurrentItem { get; init; }

    public int? CurrentIndex { get; init; }

    public string? MenuChoice { get; init; }

    /// <summary>v1.3: the trigger-time output snapshot, if this run has one.</summary>
    public JsonObject? TriggerOutputs { get; init; }

    /// <summary>The prefix this rule's trigger outputs use (usb, wifi, …).</summary>
    public string? TriggerPrefix { get; init; }

    public DateTimeOffset Now { get; init; } = DateTimeOffset.Now;

    /// <summary>
    /// Resolves <c>{"trigger":"usb.driveLetter"}</c>. Unavailable values fail with
    /// an actionable message naming the output instead of silently returning "",
    /// so an action that needs a non-empty value never runs on a placeholder.
    /// </summary>
    public CtValue ResolveTrigger(string reference)
    {
        if (!TriggerOutputCatalog.TrySplit(reference, out string prefix, out string name))
        {
            throw new CtValueException("trigger_output_invalid",
                $"觸發器輸出「{reference}」格式錯誤；應是「觸發器.輸出名」，例如 usb.driveLetter。");
        }
        if (TriggerOutputs is null || TriggerOutputs.Count == 0 ||
            string.IsNullOrEmpty(TriggerPrefix))
        {
            throw new CtValueException("trigger_output_unavailable",
                $"這條捷徑沒有可用的觸發器輸出「{reference}」（舊 checkpoint 沒有快照）。");
        }
        if (!string.Equals(prefix, TriggerPrefix, StringComparison.Ordinal))
        {
            throw new CtValueException("trigger_prefix_mismatch",
                $"這條捷徑的觸發器是 {TriggerOutputCatalog.DisplayNameFor(TriggerPrefix)}，" +
                $"不能引用 {prefix} 的輸出。");
        }

        TriggerOutputDescriptor? descriptor = null;
        foreach (TriggerOutputDescriptor candidate in TriggerOutputCatalog.For(RuleTypeForPrefix()))
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                descriptor = candidate;
                break;
            }
        }
        if (descriptor is null)
        {
            throw new CtValueException("trigger_output_unknown",
                $"觸發器輸出「{reference}」不存在；可用的是：" +
                string.Join("、", TriggerOutputCatalog.For(RuleTypeForPrefix())
                    .Select(item => item.Name)) + "。");
        }

        if (descriptor.AvailabilityFlag is { } flag &&
            !ReadFlag(flag))
        {
            throw new CtValueException("trigger_output_unavailable",
                $"觸發器輸出「{descriptor.Label}」目前不可用" +
                (flag == "available" && TriggerPrefix == "wifi"
                    ? "（可能缺少位置權限，或系統不提供 Wi-Fi 名稱）"
                    : "（系統沒有提供這個值）") + "。");
        }

        JsonNode? node = TriggerOutputs[name];
        return node is null
            ? ByKind(descriptor.Kind)
            : CtValue.FromJsonNode(node);
    }

    private string RuleTypeForPrefix() => TriggerPrefix switch
    {
        "usb" => RuleTypes.Usb,
        "wifi" => RuleTypes.Wifi,
        "app" => RuleTypes.App,
        "process" => RuleTypes.ProcessStart,
        "folder" => RuleTypes.FolderChange,
        "power" => RuleTypes.PowerSource,
        "audio" => RuleTypes.AudioDevice,
        "session" => RuleTypes.SessionLock,
        "time" => RuleTypes.Time,
        "idle" => RuleTypes.Idle,
        "boot" => RuleTypes.Boot,
        _ => TriggerPrefix ?? ""
    };

    private bool ReadFlag(string name)
    {
        if (TriggerOutputs?[name] is not { } node)
        {
            return false;
        }
        try
        {
            return node.GetValue<bool>();
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return bool.TryParse(node.ToString(), out bool parsed) && parsed;
        }
    }

    private static CtValue ByKind(TriggerOutputKind kind) => kind switch
    {
        TriggerOutputKind.Number => CtValue.OfNumber(0),
        TriggerOutputKind.Bool => CtValue.OfBool(false),
        _ => CtValue.OfText("")
    };

    public CtValue ResolveMagic(string magic, string? format) => magic switch
    {
        "previousOutput" => PreviousOutput ??
            throw new CtValueException("variable_not_found",
                "目前沒有上一步輸出；請把這個值接在有輸出的積木後面。"),
        "item" => CurrentItem ??
            throw new CtValueException("variable_not_found",
                "「目前項目」只在「對每個」積木內可用。"),
        "index" => CurrentIndex is { } index
            ? CtValue.OfNumber(index)
            : throw new CtValueException("variable_not_found",
                "「目前索引」只在「對每個」積木內可用。"),
        "menuChoice" => string.IsNullOrEmpty(MenuChoice)
            ? throw new CtValueException("variable_not_found",
                "「選單選項」只在「從選單選擇」的分支內可用。")
            : CtValue.OfText(MenuChoice),
        "now" => CtValue.OfText(format == "time"
            ? Now.ToString("HH:mm", CultureInfo.InvariantCulture)
            : Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)),
        _ => throw new CtValueException("magic_unknown",
            $"不支援的魔法變數「{magic}」。")
    };

    public ValueContext WithLoop(string? item, int? index) => new(Variables)
    {
        PreviousOutput = PreviousOutput,
        CurrentItem = item is null ? null : CtValue.OfText(item),
        CurrentIndex = index,
        MenuChoice = MenuChoice,
        TriggerOutputs = TriggerOutputs,
        TriggerPrefix = TriggerPrefix,
        Now = Now
    };

    public ValueContext WithMenuChoice(string choice) => new(Variables)
    {
        PreviousOutput = PreviousOutput,
        CurrentItem = CurrentItem,
        CurrentIndex = CurrentIndex,
        MenuChoice = choice,
        TriggerOutputs = TriggerOutputs,
        TriggerPrefix = TriggerPrefix,
        Now = Now
    };
}

/// <summary>
/// DESIGN §21.8.1 value forms: <c>{"literal": …}</c>, <c>{"variable": "名稱"}</c>,
/// <c>{"magic": "previousOutput|item|index|menuChoice|now"}</c>, and (v1.3)
/// <c>{"trigger": "usb.driveLetter"}</c>.
/// Plain JSON scalars are treated as literals so v1.0/v1.1 rules keep working.
/// </summary>
public static class ValueExpression
{
    public static bool IsExpression(JsonNode? node) =>
        node is JsonObject obj &&
        (obj.ContainsKey("literal") || obj.ContainsKey("variable") ||
         obj.ContainsKey("magic") || obj.ContainsKey("trigger"));

    public static CtValue Resolve(JsonNode? node, ValueContext context)
    {
        if (node is null)
        {
            return CtValue.Null;
        }
        if (node is JsonObject obj && IsExpression(obj))
        {
            if (obj.ContainsKey("variable"))
            {
                return context.Variables.Get(obj["variable"]?.ToString() ?? "");
            }
            if (obj.ContainsKey("magic"))
            {
                return context.ResolveMagic(obj["magic"]?.ToString() ?? "",
                    obj["format"]?.ToString());
            }
            if (obj.ContainsKey("trigger"))
            {
                return context.ResolveTrigger(obj["trigger"]?.ToString() ?? "");
            }
            return CtValue.FromJsonNode(obj["literal"]);
        }
        return CtValue.FromJsonNode(node);
    }

    public static string ResolveText(JsonNode? node, ValueContext context) =>
        Resolve(node, context).ToText();

    /// <summary>Resolves an expression to a plain JSON literal; leaves non-expressions untouched.</summary>
    public static JsonNode? ResolveToJson(JsonNode? node, ValueContext context) =>
        IsExpression(node) ? Resolve(node, context).ToJsonNode() : node?.DeepClone();

    public static JsonNode TextLiteral(string text) =>
        new JsonObject { ["literal"] = text };

    public static JsonNode VariableLiteral(string name) =>
        new JsonObject { ["variable"] = name };

    public static JsonNode MagicLiteral(string magic, string? format = null)
    {
        JsonObject literal = new() { ["magic"] = magic };
        if (format is not null)
        {
            literal["format"] = format;
        }
        return literal;
    }

    public static JsonNode TriggerLiteral(string reference) =>
        new JsonObject { ["trigger"] = reference };

    /// <summary>Validates expression shape without a runtime context (used by the rule validator).</summary>
    public static bool TryValidateShape(JsonNode? node, string? triggerType, out string? error)
    {
        error = null;
        if (node is not JsonObject obj || !IsExpression(obj))
        {
            return true;
        }
        int forms = (obj.ContainsKey("literal") ? 1 : 0) +
                    (obj.ContainsKey("variable") ? 1 : 0) +
                    (obj.ContainsKey("magic") ? 1 : 0) +
                    (obj.ContainsKey("trigger") ? 1 : 0);
        if (forms != 1)
        {
            error = "一個值只能有一種寫法：literal、variable、magic 或 trigger。";
            return false;
        }
        if (obj.ContainsKey("variable"))
        {
            string name = obj["variable"]?.ToString() ?? "";
            if (!VariableStore.IsValidName(name))
            {
                error = $"變數名稱無效：「{name}」；只能用中英數字與底線，1–{VariableStore.MaximumNameLength} 字元。";
                return false;
            }
        }
        if (obj.ContainsKey("magic"))
        {
            string magic = obj["magic"]?.ToString() ?? "";
            if (magic is not ("previousOutput" or "item" or "index" or "menuChoice" or "now"))
            {
                error = $"不支援的魔法變數：「{magic}」。";
                return false;
            }
            string? format = obj["format"]?.ToString();
            if (magic == "now" && format is not (null or "iso" or "time"))
            {
                error = "「目前時間」的格式只能是 iso 或 time。";
                return false;
            }
        }
        if (obj.ContainsKey("trigger"))
        {
            string reference = obj["trigger"]?.ToString() ?? "";
            if (!TriggerOutputCatalog.TrySplit(reference, out string prefix, out string name))
            {
                error = $"觸發器輸出「{reference}」格式錯誤；應是「觸發器.輸出名」，例如 usb.driveLetter。";
                return false;
            }
            if (triggerType is null)
            {
                error = $"這裡不能引用觸發器輸出「{reference}」；觸發器自己的參數不能使用自己的輸出。";
                return false;
            }
            string expectedPrefix = TriggerOutputCatalog.PrefixFor(triggerType);
            if (!string.Equals(prefix, expectedPrefix, StringComparison.Ordinal))
            {
                error = $"這條捷徑的觸發器是 {TriggerOutputCatalog.DisplayNameFor(triggerType)}，" +
                        $"不能引用「{prefix}」的輸出；可用前綴是 {expectedPrefix}。";
                return false;
            }
            if (TriggerOutputCatalog.Find(triggerType, name) is null)
            {
                string available = string.Join("、",
                    TriggerOutputCatalog.For(triggerType).Select(item => item.Name));
                error = $"觸發器輸出「{reference}」不存在；{TriggerOutputCatalog.DisplayNameFor(triggerType)}" +
                        $"可用的是：{available}。";
                return false;
            }
        }
        return true;
    }

    /// <summary>Walks every value inside a parameters object and validates expression shapes.</summary>
    public static IEnumerable<string> ValidateTree(JsonNode? node, string path,
        string? triggerType = null)
    {
        if (node is null)
        {
            yield break;
        }
        if (IsExpression(node))
        {
            if (!TryValidateShape(node, triggerType, out string? error) && error is not null)
            {
                yield return $"{path}：{error}";
            }
            yield break;
        }
        switch (node)
        {
            case JsonObject obj:
                foreach (KeyValuePair<string, JsonNode?> pair in obj)
                {
                    foreach (string error in ValidateTree(pair.Value, $"{path}.{pair.Key}", triggerType))
                    {
                        yield return error;
                    }
                }
                break;
            case JsonArray array:
                for (int index = 0; index < array.Count; index++)
                {
                    foreach (string error in ValidateTree(array[index], $"{path}[{index}]", triggerType))
                    {
                        yield return error;
                    }
                }
                break;
        }
    }

    /// <summary>Finds every trigger reference so trigger parameters can reject all of them.</summary>
    public static IEnumerable<string> FindTriggerReferences(JsonNode? node, string path)
    {
        if (node is null)
        {
            yield break;
        }
        if (node is JsonObject obj && obj.ContainsKey("trigger"))
        {
            yield return $"{path}：{obj["trigger"]?.ToString() ?? ""}";
            yield break;
        }
        switch (node)
        {
            case JsonObject map:
                foreach (KeyValuePair<string, JsonNode?> pair in map)
                {
                    foreach (string found in FindTriggerReferences(pair.Value,
                                 $"{path}.{pair.Key}"))
                    {
                        yield return found;
                    }
                }
                break;
            case JsonArray array:
                for (int index = 0; index < array.Count; index++)
                {
                    foreach (string found in FindTriggerReferences(array[index],
                                 $"{path}[{index}]"))
                    {
                        yield return found;
                    }
                }
                break;
        }
    }
}
