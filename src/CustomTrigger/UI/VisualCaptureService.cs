using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;

namespace CustomTrigger.UI;

public static class CaptureFixture
{
    public const string Id = "rc5-v1";
    public static readonly DateTimeOffset ReferenceNow =
        new(2026, 12, 6, 12, 0, 0, TimeSpan.FromHours(8));

    public static IReadOnlyList<Rule> Rules()
    {
        Rule usb = Rule("r_rc3_usb", "插上 USB 就開工作資料夾",
            new TriggerDefinition
            {
                Type = RuleTypes.Usb,
                Params = new JsonObject { ["volumeLabel"] = "WORK", ["driveLetter"] = "" }
            },
            Step("b_rc3_usb_folder", RuleTypes.OpenFolder,
                new JsonObject { ["path"] = @"C:\Work" }),
            Step("b_rc3_usb_notify", RuleTypes.Notify,
                new JsonObject { ["title"] = "工作資料夾已開啟", ["body"] = "固定 fixture" }));
        Rule wifi = Rule("r_rc3_wifi", "連上公司 Wi-Fi 就靜音",
            new TriggerDefinition
            {
                Type = RuleTypes.Wifi,
                Params = new JsonObject { ["ssids"] = "Office-5G" }
            },
            Step("b_rc3_wifi_mute", RuleTypes.Mute,
                new JsonObject { ["mode"] = "muteFor", ["muteFor"] = 30 }));
        Rule time = Rule("r_rc3_time", "每天 09:00 備份提醒",
            new TriggerDefinition
            {
                Type = RuleTypes.Time,
                Params = new JsonObject
                {
                    ["time"] = "09:00",
                    ["weekdays"] = new JsonArray(1, 2, 3, 4, 5)
                }
            },
            Step("b_rc3_time_notify", RuleTypes.Notify,
                new JsonObject { ["title"] = "備份提醒", ["body"] = "開始今日備份" }));
        usb.LastRunAt = new DateTimeOffset(2026, 12, 6, 9, 41, 0,
            TimeSpan.FromHours(8));
        usb.LastResult = RunResults.Ok;
        wifi.LastRunAt = usb.LastRunAt;
        wifi.LastResult = RunResults.Skipped;
        time.LastRunAt = new DateTimeOffset(2026, 12, 5, 18, 0, 0,
            TimeSpan.FromHours(8));
        time.LastResult = RunResults.Failed;
        return [usb, wifi, time];
    }

    public static IReadOnlyList<RunRecord> History()
    {
        DateTimeOffset baseTime = new(2026, 12, 6, 9, 41, 0,
            TimeSpan.FromHours(8));
        return
        [
            Run("run_rc3_001", "r_rc3_usb", "插上 USB 就開工作資料夾",
                RunResults.Ok, baseTime, "manual", 1500, 480),
            Run("run_rc3_002", "r_rc3_time", "每天 09:00 備份提醒",
                RunResults.Failed, baseTime.AddHours(-1), "manual", 900),
            Run("run_rc3_003", "r_rc3_wifi", "連上公司 Wi-Fi 就靜音",
                RunResults.Ok, baseTime.AddDays(-1).AddHours(8), "manual", 260)
        ];
    }

    public static string Hash()
    {
        string json = JsonSerializer.Serialize(new
        {
            fixture = Id,
            rules = Rules(),
            history = History(),
            referenceNow = ReferenceNow
        }, JsonDefaults.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))
            .ToLowerInvariant();
    }

    private static Rule Rule(string id, string name, TriggerDefinition trigger,
        params StepDefinition[] steps) => new()
    {
        Id = id,
        Name = name,
        Enabled = true,
        Trigger = trigger,
        Blocks = steps.ToList(),
        CreatedAt = ReferenceNow.AddDays(-30),
        UpdatedAt = ReferenceNow
    };

    private static StepDefinition Step(string id, string type, JsonObject parameters) => new()
    {
        Id = id,
        Type = type,
        Params = parameters,
        OnError = OnErrorPolicies.Stop
    };

    private static RunRecord Run(string id, string ruleId, string ruleName,
        string result, DateTimeOffset timestamp, string source,
        params long[] durations) => new()
    {
        RunId = id,
        RuleId = ruleId,
        RuleName = ruleName,
        Trigger = ruleId.Contains("usb", StringComparison.Ordinal)
            ? RuleTypes.Usb
            : ruleId.Contains("wifi", StringComparison.Ordinal)
                ? RuleTypes.Wifi
                : RuleTypes.Time,
        Source = source,
        Result = result,
        Ts = timestamp,
        CompletedSteps = result == RunResults.Failed ? 0 : durations.Length,
        TotalSteps = durations.Length,
        Steps = durations.Select((duration, index) => new StepRunRecord
        {
            Id = $"{id}_step_{index + 1}",
            Type = RuleTypes.Notify,
            Result = result == RunResults.Failed
                ? StepResults.Failed
                : StepResults.Ok,
            DurationMs = duration,
            Summary = result == RunResults.Failed ? "固定 fixture 錯誤" : "完成"
        }).ToList()
    };
}

public static class VisualCaptureService
{
    public static void Capture(string outputDirectory, string buildCommit)
    {
        outputDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outputDirectory);
        string fixtureHash = CaptureFixture.Hash();
        string tempRoot = Path.Combine(Path.GetTempPath(), "CustomTrigger-capture",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        string? previousReducedMotion =
            Environment.GetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION");
        Environment.SetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION", "1");
        try
        {
            using CaptureController populated =
                CaptureController.Create(tempRoot, CaptureFixture.Rules());
            using CaptureController empty =
                CaptureController.Create(Path.Combine(tempRoot, "empty"), []);

            MainWindow main = new(populated.Controller);
            Render(main, 1180, 760, outputDirectory, "01-main", buildCommit, fixtureHash);

            MainWindow emptyWindow = new(empty.Controller);
            Render(emptyWindow, 1180, 760, outputDirectory, "02-empty", buildCommit, fixtureHash);

            Rule collapsedRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow collapsed = new(populated.Controller, collapsedRule);
            collapsed.PrepareCaptureState(null, openTriggerParameters: false);
            Render(collapsed, 1180, 760, outputDirectory, "03-editor-collapsed",
                buildCommit, fixtureHash);

            Rule expandedRule = CaptureFixture.Rules()[1].Clone();
            RuleEditorWindow expanded = new(populated.Controller, expandedRule);
            expanded.PrepareCaptureState(expandedRule.Blocks[0].Id,
                openTriggerParameters: false);
            Render(expanded, 1180, 760, outputDirectory, "04-editor-expanded",
                buildCommit, fixtureHash);

            Rule panelRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow plusPanel = new(populated.Controller, panelRule);
            plusPanel.PrepareCaptureState(panelRule.Blocks[0].Id,
                openTriggerParameters: false);
            plusPanel.PrepareCapturePlusPanel("等待");
            Render(plusPanel, 1180, 760, outputDirectory, "05-plus-panel",
                buildCommit, fixtureHash);

            HistoryWindow history = new(populated.Controller);
            history.PrepareCaptureState(CaptureFixture.History(), CaptureFixture.ReferenceNow);
            Render(history, 1024, 720, outputDirectory, "06-history",
                buildCommit, fixtureHash);

            FrameworkElement dialog = DialogSurface();
            RenderElement(dialog, 640, 400, outputDirectory, "07-dialog",
                buildCommit, fixtureHash);

            Rule toastRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow toast = new(populated.Controller, toastRule);
            toast.PrepareCaptureState(toastRule.Blocks[0].Id, openTriggerParameters: false);
            toast.PrepareCaptureToast("已插入：等待");
            Render(toast, 1180, 760, outputDirectory, "08-toast",
                buildCommit, fixtureHash);

            Rule selectedRule = CaptureFixture.Rules()[0].Clone();
            RuleEditorWindow selected = new(populated.Controller, selectedRule);
            selected.PrepareCaptureState(selectedRule.Blocks[0].Id,
                openTriggerParameters: false);
            Render(selected, 1180, 760, outputDirectory, "09-selected-frame",
                buildCommit, fixtureHash);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CUSTOMTRIGGER_REDUCE_MOTION",
                previousReducedMotion);
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void Render(Window window, int width, int height, string outputDirectory,
        string name, string buildCommit, string fixtureHash)
    {
        if (window.Content is not FrameworkElement root)
        {
            throw new InvalidOperationException($"{window.GetType().Name} has no renderable content.");
        }
        RenderElement(root, width, height, outputDirectory, name, buildCommit, fixtureHash);
    }

    private static void RenderElement(FrameworkElement root, int width, int height,
        string outputDirectory, string name, string buildCommit, string fixtureHash)
    {
        root.Width = width;
        root.Height = height;
        root.Measure(new System.Windows.Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream stream = File.Create(Path.Combine(outputDirectory, name + ".png")))
        {
            encoder.Save(stream);
        }
        string metadata =
            $"renderSize={width}x{height}{Environment.NewLine}" +
            $"dpi=96{Environment.NewLine}" +
            $"buildCommit={buildCommit}{Environment.NewLine}" +
            $"fixtureId={CaptureFixture.Id}{Environment.NewLine}" +
            $"fixtureSha256={fixtureHash}{Environment.NewLine}" +
            "mode=offscreen-render-target-bitmap" + Environment.NewLine;
        File.WriteAllText(Path.Combine(outputDirectory, name + ".txt"), metadata,
            new UTF8Encoding(false));
    }

    private static FrameworkElement DialogSurface()
    {
        Grid canvas = new()
        {
            Background = (Brush)Application.Current.FindResource("BgBrush")
        };
        Border dialog = new()
        {
            Width = 520,
            Padding = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)Application.Current.FindResource("SurfaceBrush"),
            BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16)
        };
        StackPanel content = new();
        content.Children.Add(new TextBlock
        {
            Text = "刪除捷徑",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold
        });
        content.Children.Add(new TextBlock
        {
            Text = "刪除後不會保留這條捷徑；既有執行歷史仍會保留。確定刪除？",
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
            Margin = new Thickness(0, 12, 0, 20)
        });
        StackPanel buttons = new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(new Button { Content = "取消", MinWidth = 88 });
        Button delete = new()
        {
            Content = "刪除",
            MinWidth = 88,
            Margin = new Thickness(8, 0, 0, 0),
            Background = (Brush)Application.Current.FindResource("DangerBrush"),
            Foreground = Brushes.White,
            BorderBrush = (Brush)Application.Current.FindResource("DangerBrush")
        };
        buttons.Children.Add(delete);
        content.Children.Add(buttons);
        dialog.Child = content;
        canvas.Children.Add(dialog);
        return canvas;
    }

    private sealed class CaptureController : IDisposable
    {
        private readonly CoreAudioMuteController _mute;

        private CaptureController(AppController controller, CoreAudioMuteController mute)
        {
            Controller = controller;
            _mute = mute;
        }

        public AppController Controller { get; }

        public static CaptureController Create(string dataDirectory,
            IReadOnlyList<Rule> rules)
        {
            AppPaths paths = AppPaths.FromArgs(["--config", dataDirectory],
                AppContext.BaseDirectory);
            paths.EnsureDirectories();
            RulesDocument document = RuleRepository.CreateDefaultDocument();
            document.Rules.AddRange(rules.Select(rule => rule.Clone()));
            SettingsModel settings = new();
            RunLogStore logStore = new(paths, settings);
            TrayIconService tray = new();
            CoreAudioMuteController mute = new();
            DefaultStepActionRunner runner = new(tray, mute);
            RuleExecutionService execution = new(runner, new ConfirmationService(),
                logStore, settings, new UserPromptService());
            TriggerRouter router = new(() => document.Rules, execution);
            TriggerCoordinator triggers =
                new(() => document.Rules, router, execution, logStore);
            AppController controller = new(paths, document, settings,
                new RuleRepository(paths), new SettingsRepository(paths),
                execution, triggers, tray);
            controller.ReplaceLogStore(logStore);
            return new CaptureController(controller, mute);
        }

        public void Dispose()
        {
            Controller.Dispose();
            _mute.Dispose();
        }
    }
}
