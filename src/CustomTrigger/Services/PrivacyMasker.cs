using System.Text.RegularExpressions;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public static partial class PrivacyMasker
{
    public static string MaskSsid(string? ssid)
    {
        if (string.IsNullOrWhiteSpace(ssid))
        {
            return "***";
        }

        string trimmed = ssid.Trim();
        return trimmed.Length <= 3 ? "***" : trimmed[..3] + "***";
    }

    public static string MaskPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        try
        {
            string normalized = path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string leaf = Path.GetFileName(normalized);
            if (!string.IsNullOrEmpty(leaf))
            {
                return leaf;
            }

            string? root = Path.GetPathRoot(normalized);
            return string.IsNullOrWhiteSpace(root) ? "<未知路徑>" : root.TrimEnd('\\', '/');
        }
        catch (ArgumentException)
        {
            return "<無法辨識路徑>";
        }
    }

    public static string MaskArguments(int count) =>
        count <= 0 ? "<無參數>" : $"<已遮罩；共 {count} 個參數>";

    public static string MaskSensitiveText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return SensitivePattern().Replace(value, "$1<已遮罩>");
    }

    public static string BuildStepSummary(StepDefinition step)
    {
        return step.Type switch
        {
            RuleTypes.OpenFolder => $"資料夾：{MaskPath(GetString(step.Params, "path"))}",
            RuleTypes.RunProgram =>
                $"程式：{MaskPath(GetString(step.Params, "path"))}；{MaskArguments(CountArguments(GetString(step.Params, "args")))}",
            RuleTypes.LockScreen => "鎖定目前工作階段",
            RuleTypes.Mute => GetString(step.Params, "mode") == "untilManual"
                ? "靜音直到手動取消"
                : $"靜音 {GetInt(step.Params, "muteFor", 30)} 分鐘",
            RuleTypes.Notify => "系統匣通知（內容已遮罩）",
            _ => step.Type
        };
    }

    public static int CountArguments(string? args)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return 0;
        }

        if (args.TrimStart().StartsWith('['))
        {
            try
            {
                string[]? values = System.Text.Json.JsonSerializer.Deserialize<string[]>(args);
                return values?.Length ?? 0;
            }
            catch (System.Text.Json.JsonException)
            {
                return 1;
            }
        }

        return args.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public static string GetString(System.Text.Json.Nodes.JsonObject parameters, string key) =>
        parameters[key]?.GetValue<string>() ?? "";

    public static int GetInt(System.Text.Json.Nodes.JsonObject parameters, string key, int fallback)
    {
        try
        {
            return parameters[key]?.GetValue<int>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return fallback;
        }
    }

    [GeneratedRegex(@"(?i)\b(password|passwd|token|secret)\s*[:=]\s*[^,\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex SensitivePattern();
}
