using System.Text.Json.Nodes;
using CustomTrigger.Data;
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

        Rule usbReport = new()
        {
            Id = "template_usb_report",
            Name = "插入備份碟就複製報告",
            Icon = "usb",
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
                    Type = RuleTypes.Text,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["parts"] = new JsonArray
                        {
                            ValueExpression.TriggerLiteral("usb.driveLetter"),
                            new JsonObject { ["literal"] = "\\CustomTrigger-Backup" }
                        }
                    }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.FileOp,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["source"] = "D:\\Reports",
                        ["destination"] = new JsonObject { ["magic"] = "previousOutput" },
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
                        ["title"] = "報告已備份",
                        ["body"] = "已把 D:\\Reports 複製到這顆磁碟的 CustomTrigger-Backup。"
                    }
                }
            ]
        };
        Rule wifiReminder = new()
        {
            Id = "template_wifi_reminder",
            Name = "連上公司 Wi-Fi 就提醒",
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
                    Type = RuleTypes.Text,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["parts"] = new JsonArray
                        {
                            new JsonObject { ["literal"] = "已連上 " },
                            ValueExpression.TriggerLiteral("wifi.ssid"),
                            new JsonObject { ["literal"] = "，記得切換到公司網路磁碟。" }
                        }
                    }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["title"] = "公司 Wi-Fi 已連線",
                        ["body"] = new JsonObject { ["magic"] = "previousOutput" }
                    }
                }
            ]
        };
        Rule folderLog = new()
        {
            Id = "template_folder_log",
            Name = "資料夾有新檔就記錄檔名",
            Icon = "folder",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.FolderChange,
                CooldownSeconds = 5,
                Params = new JsonObject
                {
                    ["path"] = documents,
                    ["filter"] = "*.*",
                    ["includeSubdirectories"] = false,
                    ["events"] = new JsonArray("created")
                }
            },
            Steps =
            [
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.Text,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["parts"] = new JsonArray
                        {
                            new JsonObject { ["magic"] = "now" },
                            new JsonObject { ["literal"] = " " },
                            ValueExpression.TriggerLiteral("folder.path"),
                            new JsonObject { ["literal"] = "\r\n" }
                        }
                    }
                },
                new StepDefinition
                {
                    Id = NewStepId(),
                    Type = RuleTypes.WriteFile,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject
                    {
                        ["path"] = "D:\\Logs\\folder-changes.txt",
                        ["content"] = new JsonObject { ["magic"] = "previousOutput" },
                        ["mode"] = "append",
                        ["createDirectory"] = true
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
                "當我插上任何 USB 磁碟", "複製文件 → 顯示通知", usbBackup),
            new BuiltInTemplate("usb-report", "USB", "插入備份碟就複製報告",
                "把 D:\\Reports 複製到觸發的那顆磁碟；可改成指定磁碟標籤。",
                "當我插上任何 USB 磁碟", "組合磁碟路徑 → 複製 D:\\Reports → 顯示通知",
                usbReport),
            new BuiltInTemplate("wifi-reminder", "Wi-Fi", "連上公司 Wi-Fi 就提醒",
                "預設 CompanyWiFi；通知會顯示實際連上的 SSID。",
                "當我連上 CompanyWiFi", "組合 SSID 訊息 → 顯示通知", wifiReminder),
            new BuiltInTemplate("folder-log", "資料夾", "資料夾有新檔就記錄檔名",
                "監看「文件」資料夾；有新檔就把完整路徑與時間附加到 D:\\Logs。",
                "當「文件」資料夾有新檔案", "組合時間與路徑 → 附加寫入記錄檔", folderLog)
        ];
    }
}
