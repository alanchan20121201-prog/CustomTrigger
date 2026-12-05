using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger;

public partial class HistoryWindow : Window
{
    private readonly AppController _controller;
    private IReadOnlyList<RunRecord> _records = [];

    public HistoryWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        FilterCombo.Items.Add(new ComboBoxItem { Content = "全部紀錄", Tag = "all" });
        FilterCombo.Items.Add(new ComboBoxItem { Content = "只看失敗／部分完成", Tag = "failed" });
        FilterCombo.Items.Add(new ComboBoxItem { Content = "只看錯過（missed）", Tag = "missed" });
        foreach (Rule rule in controller.Rules)
        {
            FilterCombo.Items.Add(new ComboBoxItem { Content = $"只看：{rule.Name}", Tag = $"rule:{rule.Id}" });
        }
        FilterCombo.SelectedIndex = 0;
        LoadRecords();
    }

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
        Render();
    }

    private void Render()
    {
        HistoryPanel.Children.Clear();
        string filter = (FilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        IEnumerable<RunRecord> filtered = _records;
        if (filter == "failed")
        {
            filtered = filtered.Where(record =>
                record.Result is RunResults.Failed or RunResults.Partial);
        }
        else if (filter == "missed")
        {
            filtered = filtered.Where(record => record.Result == RunResults.Missed);
        }
        else if (filter.StartsWith("rule:", StringComparison.Ordinal))
        {
            string id = filter[5..];
            filtered = filtered.Where(record => record.RuleId == id);
        }

        List<RunRecord> visible = filtered.ToList();
        foreach (RunRecord record in visible)
        {
            HistoryPanel.Children.Add(BuildRecord(record));
        }
        if (visible.Count == 0)
        {
            HistoryPanel.Children.Add(new TextBlock
            {
                Text = "目前沒有符合條件的紀錄。",
                Foreground = (Brush)FindResource("MutedBrush"),
                Margin = new Thickness(0, 24, 0, 0)
            });
        }
        SummaryText.Text = $"顯示 {visible.Count} 筆；顯示上限 {_controller.Settings.HistoryLimit} 筆。" +
                           (_controller.Settings.LogTimestamp == false
                               ? " 時間戳目前關閉，只能依同日誌順序辨識。"
                               : "");
    }

    private FrameworkElement BuildRecord(RunRecord record)
    {
        string resultText = record.Result switch
        {
            RunResults.Ok => "成功",
            RunResults.Partial => $"部分完成（已完成 {record.CompletedSteps}/{record.TotalSteps} 步）",
            RunResults.Failed => $"失敗（已完成 {record.CompletedSteps}/{record.TotalSteps} 步）",
            RunResults.Skipped => $"已略過（{ReasonText(record.SkippedReason)}）",
            RunResults.Missed => "錯過（未補跑）",
            _ => record.Result
        };
        System.Windows.Media.Color accent = record.Result switch
        {
            RunResults.Ok => System.Windows.Media.Color.FromRgb(30, 160, 90),
            RunResults.Partial => System.Windows.Media.Color.FromRgb(213, 126, 34),
            _ => System.Windows.Media.Color.FromRgb(205, 70, 70)
        };
        Expander expander = new()
        {
            IsExpanded = false,
            Margin = new Thickness(0, 0, 0, 8),
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1)
        };
        Grid header = new() { Margin = new Thickness(12, 10, 12, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        header.Children.Add(new TextBlock
        {
            Text = record.Ts?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "時間戳關閉",
            Foreground = (Brush)FindResource("MutedBrush")
        });
        TextBlock title = new()
        {
            Text = $"{record.RuleName}｜來源 {record.Source}",
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        TextBlock result = new()
        {
            Text = resultText,
            Foreground = new SolidColorBrush(accent),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(result, 2);
        header.Children.Add(result);
        expander.Header = header;

        StackPanel details = new() { Margin = new Thickness(12, 4, 12, 12) };
        details.Children.Add(new TextBlock
        {
            Text = $"Run ID：{record.RunId}　觸發器：{record.Trigger}" +
                   (record.Late ? "　（晚於預定時間，未補跑）" : ""),
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        foreach (StepRunRecord step in record.Steps)
        {
            Border row = new()
            {
                BorderBrush = (Brush)FindResource("LineBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 7, 0, 7)
            };
            DockPanel stepPanel = new();
            stepPanel.Children.Add(new TextBlock
            {
                Text = $"{step.Id}　{StepTypeName(step.Type)}　{ResultStep(step)}　{step.DurationMs} ms\n{step.Summary}" +
                       (string.IsNullOrWhiteSpace(step.Error) ? "" : $"\n{step.Error}"),
                TextWrapping = TextWrapping.Wrap
            });
            row.Child = stepPanel;
            details.Children.Add(row);
        }
        if (record.Steps.Count == 0)
        {
            details.Children.Add(new TextBlock { Text = "此次執行沒有啟動任何步驟。" });
        }
        expander.Content = details;
        return expander;
    }

    private void FilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryPanel is not null)
        {
            Render();
        }
    }

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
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

    private static string ResultStep(StepRunRecord step) => step.Result switch
    {
        StepResults.Ok => "成功",
        StepResults.Skipped => "略過",
        _ => $"失敗（{step.ErrorCode}）"
    };

    private static string ReasonText(string? reason) => reason switch
    {
        "busy" => "同一條捷徑正在執行",
        "mtp_not_supported" => "MTP／未掛載裝置不支援",
        "volume_unreadable" => "磁碟無法讀取",
        "confirm_timeout" => "確認逾時",
        _ => reason ?? "未提供原因"
    };

    private static string StepTypeName(string type) => type switch
    {
        RuleTypes.OpenFolder => "開資料夾",
        RuleTypes.RunProgram => "執行程式",
        RuleTypes.LockScreen => "鎖屏",
        RuleTypes.Mute => "靜音",
        RuleTypes.Notify => "通知",
        _ => type
    };
}
