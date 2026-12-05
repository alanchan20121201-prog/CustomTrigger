using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CustomTrigger.Editing;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using MediaColor = System.Windows.Media.Color;
using WpfPath = System.Windows.Shapes.Path;

namespace CustomTrigger;

public partial class HistoryWindow : Window
{
    private readonly AppController _controller;
    private readonly List<Button> _activeCancelButtons = [];
    private IReadOnlyList<RunRecord> _records = [];
    private DateTimeOffset _referenceNow = DateTimeOffset.Now;
    private bool _ready;

    public HistoryWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.RunsChanged += Controller_RunsChanged;
        Closed += HistoryWindow_Closed;
        RangeCombo.Items.Add(new ComboBoxItem { Content = "最近 7 天", Tag = 7 });
        RangeCombo.Items.Add(new ComboBoxItem { Content = "最近 30 天", Tag = 30 });
        RangeCombo.Items.Add(new ComboBoxItem { Content = "全部時間", Tag = null });
        RangeCombo.SelectedIndex = 0;
        RuleFilterCombo.Items.Add(new ComboBoxItem { Content = "全部捷徑", Tag = null });
        foreach (Rule rule in controller.Rules.OrderBy(rule => rule.Name))
        {
            RuleFilterCombo.Items.Add(new ComboBoxItem
            {
                Content = rule.Name,
                Tag = rule.Id
            });
        }
        RuleFilterCombo.SelectedIndex = 0;
        LoadRecords();
        _ready = true;
    }

    internal bool HasVisibleRecords => HistoryPanel.Children.OfType<Border>()
        .Any(border => border.Visibility == Visibility.Visible);
    internal int CancellableActiveRunCount => _activeCancelButtons.Count;
    internal IReadOnlyList<Button> ActiveCancelButtons => _activeCancelButtons;
    internal void RefreshForTests() => LoadRecords();

    private void LoadRecords()
    {
        try
        {
            _records = _controller.LogStore.ReadRecent(_controller.Settings.HistoryLimit);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "無法讀取日誌檔；請確認 data 資料夾可讀。", "執行歷史",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            _records = [];
        }
        LogPathText.Text = _controller.LogStore.CurrentLogLocation;
        Render();
    }

    private void Render()
    {
        HistoryPanel.Children.Clear();
        HistoryFilter filter = (AllFilter.IsChecked, SuccessFilter.IsChecked,
            FailureFilter.IsChecked, WaitingFilter.IsChecked) switch
        {
            (_, true, _, _) => HistoryFilter.Success,
            (_, _, true, _) => HistoryFilter.Failure,
            (_, _, _, true) => HistoryFilter.Waiting,
            _ => HistoryFilter.All
        };
        int? days = (RangeCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        string? ruleId = (RuleFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        List<RunRecord> visible = HistoryViewLogic.Filter(
            _records, filter, days, ruleId, _referenceNow).ToList();

        DateTime? lastDate = null;
        _activeCancelButtons.Clear();
        IReadOnlyList<ActiveRunInfo> active = _controller.ActiveRunsSnapshot()
            .Where(run => filter is HistoryFilter.All or HistoryFilter.Waiting)
            .Where(run => ruleId is null || run.RuleId == ruleId)
            .Where(run => days is null || run.StartedAt >= _referenceNow.AddDays(-days.Value))
            .OrderByDescending(run => run.StartedAt)
            .ToList();
        foreach (ActiveRunInfo run in active)
        {
            DateTime date = run.StartedAt.ToLocalTime().Date;
            if (date != lastDate)
            {
                HistoryPanel.Children.Add(DayLabel(date));
                lastDate = date;
            }
            HistoryPanel.Children.Add(BuildActiveRun(run));
        }
        foreach (RunRecord record in visible)
        {
            DateTime? date = record.Ts?.ToLocalTime().Date;
            if (date != lastDate)
            {
                HistoryPanel.Children.Add(DayLabel(date));
                lastDate = date;
            }
            HistoryPanel.Children.Add(BuildRecord(record));
        }
        if (visible.Count == 0)
        {
            HistoryPanel.Children.Add(new Border
            {
                Background = (Brush)FindResource("SurfaceBrush"),
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = (CornerRadius)FindResource("RadiusCard"),
                Padding = new Thickness(24),
                Margin = new Thickness(0, 4, 0, 0),
                Child = new TextBlock
                {
                    Text = "目前沒有符合條件的紀錄。",
                    Foreground = (Brush)FindResource("TextSecondaryBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            });
        }

        (int today, int success, int failure) =
            HistoryViewLogic.TodaySummary(_records, _referenceNow);
        HeaderSummaryText.Text = $"今天 {today} 次 · {success} 成功 · {failure} 失敗";
        SummaryText.Text = $"顯示 {visible.Count} 筆 · 保留 {_controller.Settings.LogRetentionDays} 天";
    }

    private FrameworkElement BuildActiveRun(ActiveRunInfo run)
    {
        Border card = new()
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusCard"),
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(16, 0, 16, 0)
        };
        Grid row = new() { Height = M15DesignSystem.HistoryRowHeight };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Border pill = new()
        {
            Style = (Style)FindResource("PillBorder"),
            Background = (Brush)FindResource("WarningTintBrush"),
            Child = new TextBlock
            {
                Text = "執行中",
                Foreground = (Brush)FindResource("WarningBrush"),
                FontSize = 12,
                FontWeight = FontWeights.Medium
            }
        };
        row.Children.Add(pill);

        StackPanel text = new()
        {
            Margin = new Thickness(12, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        text.Children.Add(new TextBlock
        {
            Text = run.RuleName,
            Style = (Style)FindResource("TextRuleStyle"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        text.Children.Add(new TextBlock
        {
            Text = $"{TriggerText(run.TriggerType)} · {SourceText(run.Source)} · " +
                   $"{run.StartedAt.ToLocalTime():HH:mm:ss} · {run.RunId}",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        Button cancel = new()
        {
            Content = "取消本輪",
            Tag = run.RunId,
            MinWidth = 88,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center
        };
        cancel.Click += CancelActiveRun_Click;
        AutomationProperties.SetName(cancel, $"取消本輪：{run.RuleName}");
        AutomationProperties.SetAutomationId(cancel, $"History.Cancel.{run.RunId}");
        Grid.SetColumn(cancel, 2);
        row.Children.Add(cancel);
        _activeCancelButtons.Add(cancel);
        card.Child = row;
        return card;
    }

    private void CancelActiveRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string runId })
        {
            _controller.SelectRun(runId);
            _controller.CancelRun(runId);
            _controller.SetStatus("已取消本輪");
        }
    }

    private void Controller_RunsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            LoadRecords();
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(LoadRecords));
        }
    }

    private void HistoryWindow_Closed(object? sender, EventArgs e)
    {
        _controller.RunsChanged -= Controller_RunsChanged;
        Closed -= HistoryWindow_Closed;
    }

    private FrameworkElement DayLabel(DateTime? date)
    {
        DateTime referenceToday = _referenceNow.LocalDateTime.Date;
        string text = date switch
        {
            null => "時間戳關閉",
            DateTime value when value.Date == referenceToday => "今天",
            DateTime value when value.Date == referenceToday.AddDays(-1) => "昨天",
            DateTime value => value.ToString("yyyy-MM-dd")
        };
        return new TextBlock
        {
            Text = text,
            Style = (Style)FindResource("TextLabelStyle"),
            Foreground = (Brush)FindResource("TextMutedBrush"),
            Margin = new Thickness(2, 12, 0, 8)
        };
    }

    private FrameworkElement BuildRecord(RunRecord record)
    {
        (string statusText, string brushKey, string tintKey) =
            HistoryViewLogic.Status(record);
        Brush statusBrush = (Brush)FindResource(brushKey);
        Brush statusTint = (Brush)FindResource(tintKey);
        Border card = new()
        {
            Background = (Brush)FindResource("SurfaceBrush"),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("RadiusCard"),
            Margin = new Thickness(0, 0, 0, 8),
            ClipToBounds = true
        };
        StackPanel stack = new();

        Button header = new()
        {
            Style = (Style)FindResource("ListRowButton"),
            Height = M15DesignSystem.HistoryRowHeight,
            MinWidth = 0,
            Padding = new Thickness(16, 0, 16, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.DurationColumnWidth)
        });
        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(M15DesignSystem.TimeColumnWidth)
        });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        string statusIcon = statusText == "成功" ? "check"
            : statusText == "失敗" ? "x" : "timer";
        Border tile = new()
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = statusTint,
            Child = LucideIcons.Create(statusIcon, 15, statusBrush)
        };
        row.Children.Add(tile);

        StackPanel main = new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 8, 0)
        };
        main.Children.Add(new TextBlock
        {
            Text = record.RuleName,
            Style = (Style)FindResource("TextRuleStyle"),
            TextWrapping = TextWrapping.NoWrap,
            ToolTip = record.RuleName,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        main.Children.Add(new TextBlock
        {
            Text = $"{TriggerText(record.Trigger)} · {SourceText(record.Source)} · {record.TotalSteps} 步",
            FontSize = 13,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(main, 1);
        row.Children.Add(main);

        TextBlock duration = new()
        {
            Text = DurationText(HistoryViewLogic.TotalDurationMs(record)),
            Style = (Style)FindResource("TextCaptionStyle"),
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(duration, 2);
        row.Children.Add(duration);
        TextBlock time = new()
        {
            Text = record.Ts?.ToLocalTime().ToString("HH:mm") ?? "—",
            Style = (Style)FindResource("TextCaptionStyle"),
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(time, 3);
        row.Children.Add(time);
        StackPanel statusContent = new()
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        WpfPath statusGlyph = LucideIcons.Create(statusIcon, 12, statusBrush);
        statusContent.Children.Add(statusGlyph);
        statusContent.Children.Add(new TextBlock
        {
            Text = statusText,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = statusBrush,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        Border pill = new()
        {
            Style = (Style)FindResource("PillBorder"),
            Background = statusTint,
            Child = statusContent
        };
        pill.Opacity = 1;
        pill.Loaded += (_, _) => MotionPreferences.AnimateOpacity(pill, pill.Opacity,
            1, MotionPreferences.Timings.StatusChange);
        Grid.SetColumn(pill, 4);
        row.Children.Add(pill);
        WpfPath chevron = LucideIcons.Create("chevron-right", 16,
            (Brush)FindResource("TextSecondaryBrush"));
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        chevron.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chevron, 5);
        row.Children.Add(chevron);
        header.Content = row;
        AutomationProperties.SetName(header,
            $"{record.RuleName}，{statusText}，{DurationText(HistoryViewLogic.TotalDurationMs(record))}");
        AutomationProperties.SetAutomationId(header, $"History.{record.RunId}");
        stack.Children.Add(header);

        Border details = new()
        {
            Background = (Brush)FindResource("SurfaceAltBrush"),
            Padding = new Thickness(63, 10, 16, 14),
            Visibility = Visibility.Collapsed
        };
        StackPanel detailStack = new();
        foreach (StepRunRecord step in record.Steps)
        {
            detailStack.Children.Add(BuildStep(step));
        }
        if (record.Steps.Count == 0)
        {
            detailStack.Children.Add(new Border
            {
                Height = M15DesignSystem.HistoryStepHeight,
                Child = new TextBlock
                {
                    Text = record.SkippedReason is null
                        ? "此次執行沒有啟動任何步驟。"
                        : $"未啟動：{ReasonText(record.SkippedReason)}",
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
        Border footer = new()
        {
            BorderBrush = (Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
            Margin = new Thickness(0, 6, 0, 0),
            Child = new TextBlock
            {
                Text = $"總耗時 {DurationText(HistoryViewLogic.TotalDurationMs(record))}" +
                       $"　{record.CompletedSteps}/{record.TotalSteps} 成功" +
                       $"　來源 {SourceText(record.Source)}",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextSecondaryBrush")
            }
        };
        detailStack.Children.Add(footer);
        details.Child = detailStack;
        header.Click += (_, _) =>
        {
            details.Visibility = details.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
            chevron.Data = LucideIcons.Geometry(details.Visibility == Visibility.Visible
                ? "chevron-down"
                : "chevron-right");
        };
        stack.Children.Add(details);
        card.Child = stack;
        return card;
    }

    private FrameworkElement BuildStep(StepRunRecord step)
    {
        bool failed = step.Result is StepResults.Failed or StepResults.Timeout;
        bool skipped = step.Result == StepResults.Skipped;
        Brush accent = failed
            ? (Brush)FindResource("DangerBrush")
            : skipped ? (Brush)FindResource("TextSecondaryBrush") : (Brush)FindResource("SuccessBrush");
        Brush tint = failed
            ? (Brush)FindResource("DangerTintBrush")
            : skipped ? (Brush)FindResource("SurfaceSunkenBrush") : (Brush)FindResource("SuccessTintBrush");
        Grid row = new() { Height = M15DesignSystem.HistoryStepHeight };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string stepIcon = failed ? "x" : skipped ? "skip-forward" : "check";
        Border dot = new()
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(999),
            Background = tint,
            VerticalAlignment = VerticalAlignment.Center,
            Child = LucideIcons.Create(stepIcon, 10, accent)
        };
        row.Children.Add(dot);
        StackPanel text = new()
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            ClipToBounds = true
        };
        text.Children.Add(new TextBlock
        {
            Text = StepTypeName(step.Type),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold
        });
        text.Children.Add(new TextBlock
        {
            Text = step.Error ?? step.Summary ?? "",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 420
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        TextBlock duration = new()
        {
            Text = DurationText(step.DurationMs),
            FontSize = 12,
            Foreground = (Brush)FindResource("TextSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(duration, 2);
        row.Children.Add(duration);
        return row;
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready)
        {
            Render();
        }
    }

    private void RangeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
        {
            Render();
        }
    }

    private void RuleFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
        {
            Render();
        }
    }

    internal void PrepareCaptureState(IReadOnlyList<RunRecord> records,
        DateTimeOffset referenceNow)
    {
        _records = records;
        _referenceNow = referenceNow;
        LogPathText.Text = "fixture://rc3/history.jsonl";
        _ready = true;
        Render();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string explorerPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            ProcessStartInfo startInfo = new()
            {
                FileName = explorerPath,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(_controller.Paths.LogsDirectory);
            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            MessageBox.Show(this, "無法開啟日誌資料夾。", "執行歷史",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string DurationText(long milliseconds) =>
        milliseconds >= 1000
            ? $"{milliseconds / 1000d:0.0} 秒"
            : $"{milliseconds} ms";

    internal static string SourceText(string source) => source switch
    {
        "manual" => "手動執行",
        "shutdown" => "程式關閉",
        RuleTypes.Usb or "USB" => "USB",
        RuleTypes.Wifi or "Wi-Fi" or "WIFI" => "Wi-Fi",
        RuleTypes.Time or "TIME" => "時間",
        RuleTypes.App or "APP" => "程式視窗",
        RuleTypes.Hotkey or "HOTKEY" => "快捷鍵",
        RuleTypes.ProcessStart or "PROCESSSTART" => "程式啟動",
        RuleTypes.ProcessStop or "PROCESSSTOP" => "程式結束",
        RuleTypes.Boot or "BOOT" => "開機",
        RuleTypes.Idle or "IDLE" => "閒置",
        RuleTypes.SessionLock or "SESSIONLOCK" => "鎖屏／解鎖",
        RuleTypes.AudioDevice or "AUDIODEVICE" => "音訊裝置",
        RuleTypes.PowerSource or "POWERSOURCE" => "電源",
        RuleTypes.FolderChange or "FOLDERCHANGE" => "資料夾變動",
        _ when source.StartsWith("usb", StringComparison.OrdinalIgnoreCase) => "USB",
        _ when source.StartsWith("wifi", StringComparison.OrdinalIgnoreCase) => "Wi-Fi",
        _ when source.StartsWith("app", StringComparison.OrdinalIgnoreCase) => "程式視窗",
        _ => "自動觸發"
    };

    internal static string TriggerText(string trigger) => trigger switch
    {
        RuleTypes.Usb or "USB" => "USB",
        RuleTypes.Wifi or "Wi-Fi" => "Wi-Fi",
        RuleTypes.Time or "TIME" => "時間",
        RuleTypes.App or "APP" => "程式",
        RuleTypes.Hotkey or "KEY" => "快捷鍵",
        RuleTypes.ProcessStart => "程式啟動",
        RuleTypes.ProcessStop => "程式結束",
        RuleTypes.Boot => "開機",
        RuleTypes.Idle => "閒置",
        RuleTypes.SessionLock => "鎖屏／解鎖",
        RuleTypes.AudioDevice => "音訊裝置",
        RuleTypes.PowerSource => "電源",
        RuleTypes.FolderChange => "資料夾變動",
        _ => "捷徑"
    };

    private static string ReasonText(string? reason) => reason switch
    {
        "busy" => "同一條捷徑正在執行",
        "mtp_not_supported" => "MTP／未掛載裝置不支援",
        "volume_unreadable" => "磁碟無法讀取",
        "confirm_timeout" => "確認逾時",
        "cooldown" => "冷卻中",
        "path_not_found" => "資料夾不存在",
        "device_unsupported" => "裝置未公告變更",
        "buffer_overflow" => "資料夾事件過多",
        "run_limit" => "超過單輪 24 小時",
        "block_limit" => "超過 5000 塊上限",
        "rule_changed" => "規則已修改或刪除",
        "resume_disabled" => "啟動續跑已停用",
        _ => reason ?? "未提供原因"
    };

    private static string StepTypeName(string type) => type switch
    {
        RuleTypes.OpenFolder => "打開資料夾",
        RuleTypes.OpenFile => "打開檔案",
        RuleTypes.RunProgram => "執行程式",
        RuleTypes.LockScreen => "鎖屏",
        RuleTypes.Mute => "靜音",
        RuleTypes.Notify => "通知",
        RuleTypes.Power => "電源",
        RuleTypes.FileOp => "檔案操作",
        RuleTypes.WriteFile => "寫入檔案",
        RuleTypes.Clipboard => "剪貼板",
        RuleTypes.PlaySound => "音效",
        RuleTypes.Dialog => "對話框",
        RuleTypes.Wait => "等待",
        RuleTypes.Repeat => "重複",
        RuleTypes.ForEach => "對每個",
        RuleTypes.If => "條件",
        RuleTypes.Menu => "選單",
        RuleTypes.Stop => "停止",
        RuleTypes.Skip => "略過本輪",
        _ => type
    };
}
