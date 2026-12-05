using System.Text.Json.Nodes;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public static class RuleValidator
{
    public static ValidationResult Validate(Rule rule, Func<string, bool>? hotkeyAvailability = null)
    {
        ValidationResult result = new();
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            result.AddError("請輸入捷徑名稱。");
        }
        if (!RuleTypes.TriggerTypes.Contains(rule.Trigger.Type))
        {
            result.AddError("請選擇有效的觸發器。");
        }
        if (rule.Steps.Count is < 1 or > 5)
        {
            result.AddError("每條捷徑必須有 1 至 5 個步驟。");
        }

        ValidateTrigger(rule.Trigger, result, hotkeyAvailability);
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (StepDefinition step in rule.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id))
            {
                step.Id = $"s_{Guid.NewGuid():N}"[..10];
            }
            if (!ids.Add(step.Id))
            {
                result.AddError("步驟識別碼重複，請重新儲存。");
            }
            if (!RuleTypes.StepTypes.Contains(step.Type))
            {
                result.AddError($"不支援的動作：{step.Type}");
                continue;
            }
            if (step.OnError is not (OnErrorPolicies.Stop or OnErrorPolicies.Continue))
            {
                result.AddError("步驟失敗策略只能是 stop 或 continue。");
            }
            ValidateStep(step, result);
        }

        if (rule.Trigger.Type == RuleTypes.Hotkey && rule.Steps.Count > 1)
        {
            result.AddWarning("快捷鍵捷徑可包含多步；請確認每一步都可安全且可預期地執行。");
        }
        return result;
    }

    public static bool MoveLockStepLast(Rule rule)
    {
        List<StepDefinition> lockSteps = rule.Steps
            .Where(step => step.Type == RuleTypes.LockScreen)
            .ToList();
        if (lockSteps.Count == 0)
        {
            return false;
        }

        int firstExpectedLockIndex = rule.Steps.Count - lockSteps.Count;
        bool alreadyLast = true;
        for (int index = firstExpectedLockIndex; index < rule.Steps.Count; index++)
        {
            if (rule.Steps[index].Type != RuleTypes.LockScreen)
            {
                alreadyLast = false;
                break;
            }
        }
        if (alreadyLast)
        {
            return false;
        }

        rule.Steps.RemoveAll(step => step.Type == RuleTypes.LockScreen);
        rule.Steps.AddRange(lockSteps);
        return true;
    }

    public static void Normalize(Rule rule)
    {
        foreach (StepDefinition step in rule.Steps)
        {
            step.OnError = step.OnError == OnErrorPolicies.Continue
                ? OnErrorPolicies.Continue
                : OnErrorPolicies.Stop;
        }
    }

    private static void ValidateTrigger(TriggerDefinition trigger, ValidationResult result,
        Func<string, bool>? hotkeyAvailability)
    {
        JsonObject parameters = trigger.Params;
        switch (trigger.Type)
        {
            case RuleTypes.Wifi:
            {
                string ssidText = GetString(parameters, "ssids");
                string[] ssids = ssidText.Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries |
                                                                     StringSplitOptions.TrimEntries);
                if (ssids.Length == 0)
                {
                    result.AddError("Wi-Fi 範本必須填入至少一個 SSID。");
                }
                break;
            }
            case RuleTypes.Time:
            {
                string time = GetString(parameters, "time");
                if (!TimeOnly.TryParseExact(time, "HH:mm", out _))
                {
                    result.AddError("時間必須使用 24 小時格式 HH:MM。");
                }
                if (parameters["weekdays"] is JsonArray weekdays && weekdays.Count == 0)
                {
                    result.AddError("指定時間至少要勾選一個星期。");
                }
                break;
            }
            case RuleTypes.App:
                if (string.IsNullOrWhiteSpace(GetString(parameters, "exeName")))
                {
                    result.AddError("請輸入要觀察的程式名稱，例如 notepad.exe。");
                }
                break;
            case RuleTypes.Hotkey:
            {
                string hotkey = GetString(parameters, "combination");
                if (!HotkeyGesture.TryParse(hotkey, out _, out string error))
                {
                    result.AddError(error);
                }
                else if (hotkeyAvailability is not null && !hotkeyAvailability(hotkey))
                {
                    result.AddError($"快捷鍵 {hotkey} 已被其他程式或 Windows 佔用，請換一組。");
                }
                break;
            }
        }
    }

    private static void ValidateStep(StepDefinition step, ValidationResult result)
    {
        JsonObject parameters = step.Params;
        switch (step.Type)
        {
            case RuleTypes.OpenFolder:
                if (string.IsNullOrWhiteSpace(GetString(parameters, "path")))
                {
                    result.AddError("打開資料夾步驟必須填入路徑。");
                }
                break;
            case RuleTypes.RunProgram:
            {
                string path = GetString(parameters, "path");
                string fileName = Path.GetFileName(path);
                if (string.IsNullOrWhiteSpace(path))
                {
                    result.AddError("執行程式步驟必須填入完整路徑。");
                }
                else if (!Path.IsPathFullyQualified(path))
                {
                    result.AddError("執行程式步驟必須使用完整程式路徑。");
                }
                else if (string.Equals(fileName, "cmd.exe", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(fileName, "powershell.exe", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(fileName, "pwsh.exe", StringComparison.OrdinalIgnoreCase))
                {
                    result.AddError("禁止透過 cmd 或 PowerShell 執行；請直接指定程式路徑。");
                }
                else if (new[] { ".bat", ".cmd", ".ps1" }.Contains(Path.GetExtension(path),
                             StringComparer.OrdinalIgnoreCase))
                {
                    result.AddError("v1 不支援 .bat、.cmd 或 .ps1；請直接指定可執行檔。");
                }
                break;
            }
            case RuleTypes.Mute:
            {
                string mode = GetString(parameters, "mode");
                if (mode is not ("muteFor" or "untilManual"))
                {
                    result.AddError("靜音模式必須是 muteFor 或 untilManual。");
                }
                else if (mode == "muteFor" &&
                         (!parameters.ContainsKey("muteFor") || GetInt(parameters, "muteFor", 0) <= 0))
                {
                    result.AddError("定時靜音的分鐘數必須大於 0。");
                }
                break;
            }
            case RuleTypes.Notify:
                if (string.IsNullOrWhiteSpace(GetString(parameters, "title")))
                {
                    result.AddError("通知必須填入標題。");
                }
                break;
        }
    }

    private static string GetString(JsonObject parameters, string key) => parameters[key]?.GetValue<string>() ?? "";

    private static int GetInt(JsonObject parameters, string key, int fallback)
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
}
