using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CustomTrigger.Data;

/// <summary>Environment checks that the engine cannot answer from the value context alone.</summary>
public interface IEnvironmentConditions
{
    bool FolderExists(string path);

    bool FileExists(string path);

    bool ProgramRunning(string name);

    bool WifiConnected();

    bool SsidConnected(string ssid);
}

public sealed class DefaultEnvironmentConditions : IEnvironmentConditions
{
    public bool FolderExists(string path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

    public bool FileExists(string path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    public bool ProgramRunning(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        System.Diagnostics.Process.GetProcessesByName(name).Length > 0;

    public bool WifiConnected() => false;

    public bool SsidConnected(string ssid) => false;
}

/// <summary>
/// Typed condition evaluation (DESIGN §21.4.3). Throws <see cref="CtValueException"/>
/// with a stable code when types do not match, so the engine can fail the block
/// instead of silently treating the condition as false.
/// </summary>
public static class ConditionEvaluator
{
    public static readonly string[] SupportedOperators =
    [
        "equals", "notEquals", "greaterThan", "lessThan", "greaterOrEqual", "lessOrEqual",
        "contains", "startsWith", "endsWith", "regex", "isEmpty"
    ];

    public static readonly string[] EnvironmentChecks =
    [
        "folderExists", "fileExists", "programRunning", "wifiConnected", "ssidConnected",
        "timeBetween"
    ];

    public static bool EvaluateGroup(JsonObject parameters, ValueContext context,
        IEnvironmentConditions environment)
    {
        if (parameters["conditions"] is not JsonArray conditions || conditions.Count == 0)
        {
            return false;
        }
        bool all = parameters["match"]?.ToString() != "any";
        List<bool> results = [];
        foreach (JsonObject condition in conditions.OfType<JsonObject>())
        {
            results.Add(Evaluate(condition, context, environment));
        }
        return all ? results.All(value => value) : results.Any(value => value);
    }

    public static bool Evaluate(JsonObject condition, ValueContext context,
        IEnvironmentConditions environment)
    {
        string kind = condition["kind"]?.ToString() ?? "value";
        if (kind == "env")
        {
            return EvaluateEnvironment(condition, context, environment);
        }

        CtValue left = ValueExpression.Resolve(condition["left"], context);
        string operation = condition["operator"]?.ToString() ?? "";
        if (operation == "isEmpty")
        {
            return left.IsEmptyValue();
        }

        CtValue right = ValueExpression.Resolve(condition["right"], context);
        return operation switch
        {
            "equals" => left.EqualsValue(right),
            "notEquals" => !left.EqualsValue(right),
            "greaterThan" => left.CompareTo(right) > 0,
            "lessThan" => left.CompareTo(right) < 0,
            "greaterOrEqual" => left.CompareTo(right) >= 0,
            "lessOrEqual" => left.CompareTo(right) <= 0,
            "contains" => left.ToText().Contains(right.ToText(), StringComparison.Ordinal),
            "startsWith" => left.ToText().StartsWith(right.ToText(), StringComparison.Ordinal),
            "endsWith" => left.ToText().EndsWith(right.ToText(), StringComparison.Ordinal),
            "regex" => RegexMatches(left.ToText(), right.ToText()),
            _ => throw new CtValueException("operator_unknown",
                $"不支援的條件運算子「{operation}」。")
        };
    }

    public static bool RegexMatches(string input, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            throw new CtValueException("regex_invalid", "正規表達式是空的。");
        }
        try
        {
            return Regex.IsMatch(input, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            throw new CtValueException("regex_invalid",
                $"正規表達式無效：「{pattern}」。");
        }
        catch (RegexMatchTimeoutException)
        {
            throw new CtValueException("regex_timeout",
                "正規表達式超過 1 秒，已中止；請簡化樣式。");
        }
    }

    private static bool EvaluateEnvironment(JsonObject condition, ValueContext context,
        IEnvironmentConditions environment)
    {
        string target = condition["path"] is { } pathNode
            ? ValueExpression.Resolve(pathNode, context).ToText()
            : "";
        string? check = condition["env"]?.ToString();
        if (check is null)
        {
            throw new CtValueException("env_unknown", "環境條件缺少類型。");
        }
        return check switch
        {
            "folderExists" => environment.FolderExists(target),
            "fileExists" => environment.FileExists(target),
            "programRunning" => environment.ProgramRunning(
                Path.GetFileNameWithoutExtension(target)),
            "wifiConnected" => environment.WifiConnected(),
            "ssidConnected" => environment.SsidConnected(
                ValueExpression.ResolveText(condition["ssid"], context)),
            "timeBetween" => TimeBetween(
                ValueExpression.ResolveText(condition["start"], context),
                ValueExpression.ResolveText(condition["end"], context),
                context.Now),
            string other => throw new CtValueException("env_unknown",
                $"不支援的環境條件「{other}」。")
        };
    }

    internal static bool TimeBetween(string start, string end, DateTimeOffset now)
    {
        if (!TryParseClock(start, out TimeSpan startTime) ||
            !TryParseClock(end, out TimeSpan endTime))
        {
            throw new CtValueException("time_invalid",
                $"時間區間必須是 HH:mm，目前是「{start}」–「{end}」。");
        }
        TimeSpan current = now.TimeOfDay;
        return startTime <= endTime
            ? current >= startTime && current <= endTime
            : current >= startTime || current <= endTime;
    }

    private static bool TryParseClock(string text, out TimeSpan value) =>
        TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out value);
}
