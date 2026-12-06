using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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

    public static string RedactOutputForLog(string blockType, string output)
    {
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(output)))
            .ToLowerInvariant()[..8];
        string type = string.IsNullOrWhiteSpace(blockType) ? "unknown" : blockType;
        return $"<redacted:{type};length={output.Length.ToString(CultureInfo.InvariantCulture)};" +
               $"sha256={fingerprint}>";
    }

    public static string BuildStepSummary(StepDefinition step)
    {
        return step.Type switch
        {
            RuleTypes.OpenFolder => $"資料夾：{MaskPath(GetString(step.Params, "path"))}",
            RuleTypes.OpenFile => $"檔案：{MaskPath(GetString(step.Params, "path"))}",
            RuleTypes.RunProgram =>
                $"程式：{MaskPath(GetString(step.Params, "path"))}；{MaskArguments(CountArguments(GetString(step.Params, "args")))}",
            RuleTypes.LockScreen => "鎖定目前工作階段",
            RuleTypes.Mute => GetString(step.Params, "mode") == "untilManual"
                ? "靜音直到手動取消"
                : GetString(step.Params, "mode") == "unmute"
                    ? "取消靜音"
                    : $"靜音 {GetInt(step.Params, "muteFor", 30)} 分鐘",
            RuleTypes.Notify => "系統匣通知（內容已遮罩）",
            RuleTypes.Power => "電源動作（需強制確認）",
            RuleTypes.FileOp => $"檔案操作：{MaskPath(GetString(step.Params, "destination"))}",
            RuleTypes.WriteFile => $"寫入文字檔：{MaskPath(GetString(step.Params, "path"))}",
            RuleTypes.Clipboard => "剪貼板（內容不進日誌）",
            RuleTypes.PlaySound => "播放音效",
            RuleTypes.Dialog => "顯示對話框（內容不進日誌）",
            RuleTypes.Wait => $"等待 {GetInt(step.Params, "seconds", 5)} 秒",
            RuleTypes.Repeat => $"重複 {GetInt(step.Params, "count", 3)} 次",
            RuleTypes.ForEach => "對每個項目",
            RuleTypes.If => "條件判斷",
            RuleTypes.Menu => "從選單選擇",
            RuleTypes.Stop => "停止捷徑 Shortcut",
            RuleTypes.Skip => "跳過本輪",
            RuleTypes.SetVar => $"設定變數「{GetString(step.Params, "name")}」",
            RuleTypes.Text => "文字",
            RuleTypes.Number => "數字",
            RuleTypes.List => "清單",
            RuleTypes.Dictionary => "字典",
            RuleTypes.GetItem => "取得清單項目",
            RuleTypes.Count => "清單項目數",
            RuleTypes.GetKey => "取得字典值",
            RuleTypes.ParseJson => "JSON 解析",
            RuleTypes.RegexBlock => "正規表達式",
            RuleTypes.StringOp => "字串操作",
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

    public static string GetString(System.Text.Json.Nodes.JsonObject parameters, string key)
    {
        System.Text.Json.Nodes.JsonNode? node = parameters[key];
        if (node is null)
        {
            return "";
        }
        if (node is System.Text.Json.Nodes.JsonValue value &&
            value.TryGetValue(out string? text))
        {
            return text ?? "";
        }
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            if (obj.ContainsKey("variable"))
            {
                return "⟨變數⟩";
            }
            if (obj.ContainsKey("magic"))
            {
                return "⟨上一步輸出⟩";
            }
            if (obj.ContainsKey("literal"))
            {
                return GetString(obj, "literal");
            }
        }
        return node.ToJsonString().Trim('"');
    }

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
