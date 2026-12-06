using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CustomTrigger.Models;

namespace CustomTrigger.Data;

public sealed record DataBlockResult(CtValue Value, string Summary, bool ProducesOutput = true);

/// <summary>
/// M3 data blocks (DESIGN §21.4.4). Every parameter is resolved through
/// <see cref="ValueExpression"/>, so literals, variables and magic variables work
/// wherever a value is expected. Errors carry a stable code and a message that
/// names the block, the type and the fix.
/// </summary>
public static class DataBlockEvaluator
{
    public static bool Handles(string type) => type is
        RuleTypes.SetVar or RuleTypes.Text or RuleTypes.Number or RuleTypes.List or
        RuleTypes.Dictionary or RuleTypes.GetItem or RuleTypes.Count or RuleTypes.GetKey or
        RuleTypes.ParseJson or RuleTypes.RegexBlock or RuleTypes.StringOp;

    public static DataBlockResult Evaluate(StepDefinition block, ValueContext context,
        IEnvironmentConditions environment)
    {
        JsonObject parameters = block.Params;
        return block.Type switch
        {
            RuleTypes.SetVar => EvaluateSetVar(parameters, context),
            RuleTypes.Text => EvaluateText(parameters, context),
            RuleTypes.Number => EvaluateNumber(parameters, context),
            RuleTypes.List => EvaluateList(parameters, context),
            RuleTypes.Dictionary => EvaluateDictionary(parameters, context),
            RuleTypes.GetItem => EvaluateGetItem(parameters, context),
            RuleTypes.Count => EvaluateCount(parameters, context),
            RuleTypes.GetKey => EvaluateGetKey(parameters, context),
            RuleTypes.ParseJson => EvaluateParseJson(parameters, context),
            RuleTypes.RegexBlock => EvaluateRegex(parameters, context),
            RuleTypes.StringOp => EvaluateStringOp(parameters, context),
            _ => throw new CtValueException("unknown_block",
                $"不是資料積木：{block.Type}。")
        };
    }

    private static DataBlockResult EvaluateSetVar(JsonObject parameters, ValueContext context)
    {
        string name = ValueExpression.ResolveText(parameters["name"], context).Trim();
        CtValue value = ValueExpression.Resolve(parameters["value"], context);
        context.Variables.Set(name, value);
        return new DataBlockResult(value, $"設定變數「{name}」（{value.TypeName}）", false);
    }

    private static DataBlockResult EvaluateText(JsonObject parameters, ValueContext context)
    {
        if (parameters["parts"] is JsonArray parts)
        {
            string text = string.Concat(parts.Select(part =>
                ValueExpression.ResolveText(part, context)));
            return new DataBlockResult(CtValue.OfText(text),
                parts.Count == 1 ? "文字" : $"文字（{parts.Count} 段）");
        }
        string single = ValueExpression.ResolveText(parameters["text"], context);
        return new DataBlockResult(CtValue.OfText(single), "文字");
    }

    private static DataBlockResult EvaluateNumber(JsonObject parameters, ValueContext context)
    {
        CtValue raw = ValueExpression.Resolve(parameters["value"], context);
        double number = raw.ToNumber();
        return new DataBlockResult(CtValue.OfNumber(number), "數字");
    }

    private static DataBlockResult EvaluateList(JsonObject parameters, ValueContext context)
    {
        CtValue source = ValueExpression.Resolve(parameters["items"], context);
        CtValue list = source.Kind == CtValueKind.List ? source : ParseListText(source.ToText());
        return new DataBlockResult(list, $"清單（{list.AsList().Count} 項）");
    }

    private static DataBlockResult EvaluateDictionary(JsonObject parameters, ValueContext context)
    {
        CtValue source = ValueExpression.Resolve(parameters["json"], context);
        CtValue dictionary = source.Kind == CtValueKind.Dictionary
            ? source
            : ParseDictionaryText(source.ToText());
        return new DataBlockResult(dictionary, $"字典（{dictionary.AsDictionary().Count} 鍵）");
    }

    private static DataBlockResult EvaluateGetItem(JsonObject parameters, ValueContext context)
    {
        IReadOnlyList<CtValue> list = ValueExpression.Resolve(parameters["list"], context).AsList();
        double rawIndex = ValueExpression.Resolve(parameters["index"], context).ToNumber();
        int index = ToInteger(rawIndex, "清單索引");
        int normalized = index > 0 ? index - 1 : list.Count + index;
        if (index == 0 || normalized < 0 || normalized >= list.Count)
        {
            throw new CtValueException("index_out_of_range",
                $"索引 {index} 超出範圍；清單共 {list.Count} 項，索引從 1 起算，負數從尾端算。");
        }
        return new DataBlockResult(list[normalized],
            $"取得清單第 {index} 項（共 {list.Count} 項）");
    }

    private static DataBlockResult EvaluateCount(JsonObject parameters, ValueContext context)
    {
        IReadOnlyList<CtValue> list = ValueExpression.Resolve(parameters["list"], context).AsList();
        return new DataBlockResult(CtValue.OfNumber(list.Count), $"清單項目數：{list.Count}");
    }

    private static DataBlockResult EvaluateGetKey(JsonObject parameters, ValueContext context)
    {
        IReadOnlyDictionary<string, CtValue> dictionary =
            ValueExpression.Resolve(parameters["dictionary"], context).AsDictionary();
        string key = ValueExpression.ResolveText(parameters["key"], context);
        if (!dictionary.TryGetValue(key, out CtValue? value))
        {
            throw new CtValueException("key_not_found",
                $"字典沒有鍵「{key}」；共 {dictionary.Count} 個鍵。");
        }
        return new DataBlockResult(value, $"取得字典值「{key}」");
    }

    private static DataBlockResult EvaluateParseJson(JsonObject parameters, ValueContext context)
    {
        string text = ValueExpression.ResolveText(parameters["text"], context);
        CtValue value = ParseJsonText(text);
        return new DataBlockResult(value, $"JSON 解析（{value.TypeName}）");
    }

    private static DataBlockResult EvaluateRegex(JsonObject parameters, ValueContext context)
    {
        string text = ValueExpression.ResolveText(parameters["text"], context);
        string pattern = ValueExpression.ResolveText(parameters["pattern"], context);
        string mode = ValueExpression.ResolveText(parameters["mode"], context);
        if (string.IsNullOrEmpty(mode))
        {
            mode = "first";
        }
        Regex regex = CreateRegex(pattern);
        return mode switch
        {
            "first" => new DataBlockResult(CtValue.OfText(MatchText(regex, text)),
                "正規表達式：第一個符合"),
            "all" => new DataBlockResult(CtValue.OfList(AllMatches(regex, text)),
                "正規表達式：全部符合"),
            "replace" => new DataBlockResult(
                CtValue.OfText(regex.Replace(text,
                    ValueExpression.ResolveText(parameters["replacement"], context))),
                "正規表達式：取代"),
            _ => throw new CtValueException("regex_mode",
                $"正規表達式模式必須是 first、all 或 replace，目前是「{mode}」。")
        };
    }

    private static DataBlockResult EvaluateStringOp(JsonObject parameters, ValueContext context)
    {
        string mode = ValueExpression.ResolveText(parameters["mode"], context);
        return mode switch
        {
            "join" => Join(parameters, context),
            "split" => Split(parameters, context),
            "replace" => new DataBlockResult(CtValue.OfText(
                    ValueExpression.ResolveText(parameters["text"], context).Replace(
                        ValueExpression.ResolveText(parameters["find"], context),
                        ValueExpression.ResolveText(parameters["replacement"], context),
                        StringComparison.Ordinal)),
                "字串操作：取代"),
            "trim" => new DataBlockResult(CtValue.OfText(
                    ValueExpression.ResolveText(parameters["text"], context).Trim()),
                "字串操作：修剪"),
            "case" => Case(parameters, context),
            "length" => new DataBlockResult(CtValue.OfNumber(
                    ValueExpression.ResolveText(parameters["text"], context).Length),
                "字串操作：長度"),
            "substring" => Substring(parameters, context),
            _ => throw new CtValueException("string_op_mode",
                $"字串操作模式必須是 join、split、replace、trim、case、length 或 substring，目前是「{mode}」。")
        };
    }

    private static DataBlockResult Join(JsonObject parameters, ValueContext context)
    {
        IReadOnlyList<CtValue> items =
            ValueExpression.Resolve(parameters["list"], context).AsList();
        string separator = ValueExpression.ResolveText(parameters["separator"], context);
        return new DataBlockResult(
            CtValue.OfText(string.Join(separator, items.Select(item => item.ToText()))),
            "字串操作：合併");
    }

    private static DataBlockResult Split(JsonObject parameters, ValueContext context)
    {
        string text = ValueExpression.ResolveText(parameters["text"], context);
        string separator = ValueExpression.ResolveText(parameters["separator"], context);
        if (separator.Length == 0)
        {
            throw new CtValueException("split_separator",
                "「分割」的分隔字串不能是空的。");
        }
        string[] parts = text.Split(separator, StringSplitOptions.None);
        return new DataBlockResult(CtValue.OfList(parts.Select(CtValue.OfText).ToList()),
            $"字串操作：分割（{parts.Length} 段）");
    }

    private static DataBlockResult Case(JsonObject parameters, ValueContext context)
    {
        string text = ValueExpression.ResolveText(parameters["text"], context);
        string casing = ValueExpression.ResolveText(parameters["casing"], context);
        return casing switch
        {
            "upper" => new DataBlockResult(CtValue.OfText(text.ToUpperInvariant()),
                "字串操作：大寫"),
            "lower" => new DataBlockResult(CtValue.OfText(text.ToLowerInvariant()),
                "字串操作：小寫"),
            _ => throw new CtValueException("case_mode",
                "大小寫模式必須是 upper 或 lower。")
        };
    }

    private static DataBlockResult Substring(JsonObject parameters, ValueContext context)
    {
        string text = ValueExpression.ResolveText(parameters["text"], context);
        int start = ToInteger(ValueExpression.Resolve(parameters["start"], context).ToNumber(),
            "子字串起點");
        if (start < 1 || start > text.Length)
        {
            throw new CtValueException("substring_range",
                $"子字串起點 {start} 超出範圍；文字長度 {text.Length}，起點從 1 算。");
        }
        int available = text.Length - start + 1;
        int length = available;
        if (parameters["length"] is { } lengthNode)
        {
            length = ToInteger(ValueExpression.Resolve(lengthNode, context).ToNumber(),
                "子字串長度");
            if (length < 1 || length > available)
            {
                throw new CtValueException("substring_range",
                    $"子字串長度 {length} 超出範圍；從第 {start} 字起只剩 {available} 字。");
            }
        }
        return new DataBlockResult(CtValue.OfText(text.Substring(start - 1, length)),
            $"字串操作：子字串（第 {start} 字起 {length} 字）");
    }

    public static CtValue ParseList(string text) => ParseListText(text);

    private static CtValue ParseListText(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                JsonNode? node = JsonNode.Parse(trimmed);
                if (node is JsonArray array)
                {
                    return CtValue.FromJsonNode(array);
                }
            }
            catch (JsonException)
            {
                throw new CtValueException("json_invalid",
                    "清單的 JSON 陣列格式錯誤；請檢查逗號、引號與括號。");
            }
            throw new CtValueException("json_invalid",
                "清單內容必須是 JSON 陣列，例如 [\"a\", \"b\"]。");
        }
        List<CtValue> items = trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => CtValue.OfText(line.TrimEnd()))
            .ToList();
        return CtValue.OfList(items);
    }

    private static CtValue ParseDictionaryText(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                JsonNode? node = JsonNode.Parse(trimmed);
                if (node is JsonObject obj)
                {
                    return CtValue.FromJsonNode(obj);
                }
            }
            catch (JsonException)
            {
                throw new CtValueException("json_invalid",
                    "字典的 JSON 物件格式錯誤；請檢查逗號、引號與大括號。");
            }
        }
        throw new CtValueException("json_invalid",
            "字典內容必須是 JSON 物件，例如 {\"key\": \"value\"}。");
    }

    private static CtValue ParseJsonText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new CtValueException("json_invalid", "JSON 解析的文字是空的。");
        }
        try
        {
            return CtValue.FromJsonNode(JsonNode.Parse(text));
        }
        catch (JsonException)
        {
            throw new CtValueException("json_invalid",
                "JSON 格式錯誤；請檢查引號、逗號與括號。");
        }
    }

    private static Regex CreateRegex(string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            throw new CtValueException("regex_invalid", "正規表達式是空的。");
        }
        try
        {
            return new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            throw new CtValueException("regex_invalid", $"正規表達式無效：「{pattern}」。");
        }
    }

    private static string MatchText(Regex regex, string text)
    {
        try
        {
            Match match = regex.Match(text);
            return match.Success ? match.Value : "";
        }
        catch (RegexMatchTimeoutException)
        {
            throw new CtValueException("regex_timeout", "正規表達式超過 1 秒，已中止。");
        }
    }

    private static IReadOnlyList<CtValue> AllMatches(Regex regex, string text)
    {
        List<CtValue> matches = [];
        try
        {
            foreach (Match match in regex.Matches(text))
            {
                if (matches.Count >= CtValue.MaximumListItems)
                {
                    throw new CtValueException("list_limit",
                        $"符合項目超過 {CtValue.MaximumListItems:N0} 項上限。");
                }
                matches.Add(CtValue.OfText(match.Value));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            throw new CtValueException("regex_timeout", "正規表達式超過 1 秒，已中止。");
        }
        return matches;
    }

    private static int ToInteger(double value, string label)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) ||
            Math.Abs(value - Math.Round(value)) > double.Epsilon)
        {
            throw new CtValueException("type_error",
                $"{label}必須是整數，目前是 {value.ToString("R", CultureInfo.InvariantCulture)}。");
        }
        return checked((int)Math.Round(value));
    }
}
