using System.Text.Json.Nodes;
using CustomTrigger.Editing;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public sealed record BuiltInTemplate(
    string Key,
    string Icon,
    string Title,
    string Description,
    string TriggerText,
    string StepsText,
    Rule Rule);

public static class TemplateFactory
{
    public static IReadOnlyList<BuiltInTemplate> All { get; } = Build();

    public static Rule CloneTemplate(string key)
    {
        BuiltInTemplate template = All.Single(item => item.Key == key);
        Rule rule = template.Rule.Clone();
        rule.Id = NewRuleId();
        rule.Name = template.Title;
        rule.CreatedAt = DateTimeOffset.Now;
        rule.UpdatedAt = DateTimeOffset.Now;
        rule.Enabled = false;
        foreach (StepDefinition step in BlockEditorModel.Flatten(rule.Blocks))
        {
            step.Id = NewStepId();
        }
        return rule;
    }

    public static Rule NewBlankRule() => new()
    {
        Id = NewRuleId(),
        Name = "未命名捷徑",
        Icon = "bolt",
        Enabled = false,
        Trigger = new TriggerDefinition
        {
            Type = RuleTypes.None,
            CooldownSeconds = 30,
            Params = new JsonObject()
        },
        Steps = []
    };

    public static string NewRuleId() => $"r_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}"[..30];
    public static string NewStepId() => $"s_{Guid.NewGuid():N}"[..10];

    private static IReadOnlyList<BuiltInTemplate> Build()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        Rule usb = new()
        {
            Id = "template_usb",
            Name = "插上 USB 就開工作資料夾",
            Icon = "usb",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Usb,
                CooldownSeconds = 30,
                Params = new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.OpenFolder,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject { ["path"] = documents }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["title"] = "CustomTrigger",
                        ["body"] = "已打開工作資料夾"
                    }
                }
            ]
        };
        Rule wifi = new()
        {
            Id = "template_wifi",
            Name = "連上公司 Wi-Fi 就靜音",
            Icon = "wifi",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Wifi,
                CooldownSeconds = 60,
                Params = new JsonObject { ["ssids"] = "CompanyWiFi" }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Mute,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject { ["mode"] = "muteFor", ["muteFor"] = 30 }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["title"] = "CustomTrigger",
                        ["body"] = "已連上公司 Wi-Fi，系統輸出已靜音 30 分鐘"
                    }
                }
            ]
        };
        Rule hotkey = new()
        {
            Id = "template_hotkey",
            Name = "按下快捷鍵就鎖屏",
            Icon = "hotkey",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Hotkey,
                CooldownSeconds = 1,
                Params = new JsonObject { ["combination"] = "Ctrl+Alt+L" }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.LockScreen,
                    OnError = OnErrorPolicies.Stop,
                    Confirm = null,
                    Params = new JsonObject()
                }
            ]
        };
        Rule weekly = new()
        {
            Id = "template_weekly",
            Name = "每週五下班提醒",
            Icon = "time",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Time,
                CooldownSeconds = 60,
                Params = new JsonObject
                {
                    ["time"] = "18:00",
                    ["weekdays"] = new JsonArray(5)
                }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["title"] = "下班提醒",
                        ["body"] = "整理今天的工作，準備下班。"
                    }
                }
            ]
        };
        string backupDestination = Path.Combine(documents, "CustomTrigger Backups");
        Rule usbBackup = new()
        {
            Id = "template_usb_backup",
            Name = "插上 USB 自動備份文件",
            Icon = "USB",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Usb,
                CooldownSeconds = 60,
                Params = new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.FileOp,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["source"] = documents,
                        ["destination"] = backupDestination,
                        ["mode"] = "copy",
                        ["conflict"] = "rename"
                    }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["title"] = "文件備份完成",
                        ["body"] = "已將文件資料夾複製到本機備份位置。"
                    }
                }
            ]
        };

        return
        [
            new BuiltInTemplate("usb", "USB", "插上 USB 就開工作資料夾",
                "任何可掛載磁碟插入後，開啟「文件」並顯示通知。",
                "當我插上任何 USB 磁碟", "打開「文件」→ 顯示通知", usb),
            new BuiltInTemplate("wifi", "Wi-Fi", "連上公司 Wi-Fi 就靜音",
                "預設 CompanyWiFi；可直接改成公司 SSID。連上後靜音 30 分鐘並顯示通知。",
                "當我連上 CompanyWiFi", "靜音 30 分鐘 → 顯示通知", wifi),
            new BuiltInTemplate("hotkey", "快捷鍵", "按下快捷鍵就鎖屏",
                "在任何程式前景按 Ctrl+Alt+L，確認後鎖定工作階段。",
                "當我按 Ctrl+Alt+L", "確認後鎖屏", hotkey),
            new BuiltInTemplate("weekly", "TIME", "每週五下班提醒",
                "每週五 18:00 顯示一則本機通知。",
                "每週五 18:00", "顯示通知", weekly),
            new BuiltInTemplate("usb-backup", "USB", "插上 USB 自動備份文件",
                "插入任何可掛載 USB 時，將「文件」複製到本機備份資料夾並通知。",
                "當我插上任何 USB 磁碟", "複製文件 → 顯示通知", usbBackup)
        ];
    }
}
