using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.UI;
using CustomTrigger.Editing;

namespace CustomTrigger;

public partial class MainWindow : Window
{
    private readonly AppController _controller;
    private bool _allowClose;

    public MainWindow(AppController controller)
    {
        _controller = controller;
        InitializeComponent();
        BuildTemplateCards();
        _controller.RulesChanged += Controller_RulesChanged;
        _controller.PauseChanged += Controller_PauseChanged;
        Closing += MainWindow_Closing;
        Refresh();
    }

    public void AllowClose() => _allowClose = true;

    public void Refresh()
    {
        BuildTemplateCards();
        RulesItems.Items.Clear();
        foreach (Rule rule in _controller.Rules)
        {
            RulesItems.Items.Add(CreateRuleCard(rule));
        }

        bool empty = _controller.Rules.Count == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RulesPanel.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        RuleCountText.Text = $"{_controller.Rules.Count} 條捷徑";
        PauseBanner.Visibility = _controller.IsPaused ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = _controller.StatusMessage;
    }

    private void Controller_RulesChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    private void Controller_PauseChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Refresh);

    private void BuildTemplateCards()
    {
        if (TemplatePanel.Children.Count > 0)
        {
            return;
        }

        foreach (BuiltInTemplate template in TemplateFactory.All)
        {
            Border card = new()
            {
                Width = 320,
                MinHeight = 210,
                Margin = new Thickness(0, 0, 16, 16),
                Padding = new Thickness(20),
                Background = Brushes.White,
                BorderBrush = (Brush)FindResource("LineBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14)
            };
            StackPanel panel = new();
            Border icon = new()
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(12),
                Background = (Brush)FindResource("AccentSoftBrush"),
                Child = new TextBlock
                {
                    Text = template.Icon,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("AccentBrush")
                }
            };
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock
            {
                Text = template.Title,
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 14, 0, 6),
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(new TextBlock
            {
                Text = template.Description,
                Foreground = (Brush)FindResource("MutedBrush"),
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 46
            });
            Button apply = new()
            {
                Content = "套用",
                Style = (Style)FindResource("PrimaryButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 14, 0, 0),
                Tag = template.Key
            };
            apply.Click += ApplyTemplate_Click;
            panel.Children.Add(apply);
            card.Child = panel;
            TemplatePanel.Children.Add(card);
        }

        Border blankCard = new()
        {
            Width = 220,
            MinHeight = 210,
            Margin = new Thickness(0, 0, 16, 16),
            Padding = new Thickness(20),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 250, 253)),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14)
        };
        StackPanel blankPanel = new();
        blankPanel.Children.Add(new TextBlock
        {
            Text = "＋",
            FontSize = 36,
            Foreground = (Brush)FindResource("AccentBrush")
        });
        blankPanel.Children.Add(new TextBlock
        {
            Text = "從空白開始",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6)
        });
        blankPanel.Children.Add(new TextBlock
        {
            Text = "自行選擇觸發器，再用最多 100 塊、5 層巢狀建立捷徑。",
            Foreground = (Brush)FindResource("MutedBrush"),
            TextWrapping = TextWrapping.Wrap
        });
        Button blankButton = new()
        {
            Content = "建立",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 18, 0, 0)
        };
        blankButton.Click += (_, _) => NewButton_Click(this, new RoutedEventArgs());
        blankPanel.Children.Add(blankButton);
        blankCard.Child = blankPanel;
        TemplatePanel.Children.Add(blankCard);
    }

    private Border CreateRuleCard(Rule rule)
    {
        Border card = new()
        {
            Width = 330,
            MinHeight = 220,
            Margin = new Thickness(0, 0, 16, 16),
            Padding = new Thickness(18),
            Background = Brushes.White,
            BorderBrush = rule.LastResult is RunResults.Failed or RunResults.Partial
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(230, 93, 93))
                : (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(rule.LastResult is RunResults.Failed or RunResults.Partial ? 2 : 1),
            CornerRadius = new CornerRadius(14),
            Tag = rule.Id
        };
        Grid grid = new();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        DockPanel header = new();
        TextBlock triggerIcon = new()
        {
            Text = TriggerIcon(rule.Trigger.Type),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("AccentBrush"),
            Padding = new Thickness(9, 7, 9, 7),
            Background = (Brush)FindResource("AccentSoftBrush")
        };
        header.Children.Add(triggerIcon);
        CheckBox toggle = new()
        {
            IsChecked = rule.Enabled,
            Content = rule.Enabled ? "已啟用" : "已停用",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = rule.Id
        };
        toggle.Checked += ToggleRule_Changed;
        toggle.Unchecked += ToggleRule_Changed;
        DockPanel.SetDock(toggle, Dock.Right);
        header.Children.Add(toggle);
        grid.Children.Add(header);

        StackPanel titleArea = new() { Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(titleArea, 1);
        titleArea.Children.Add(new TextBlock
        {
            Text = rule.Name,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        titleArea.Children.Add(new TextBlock
        {
            Text = TriggerSentence(rule),
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        titleArea.Children.Add(new TextBlock
        {
            Text = $"{BlockEditorModel.CountBlocks(rule.Blocks)} 塊：{string.Join(" → ", rule.Blocks.Select(StepName))}",
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        if (rule.LastResult is not null)
        {
            titleArea.Children.Add(new TextBlock
            {
                Text = $"上次結果：{ResultText(rule.LastResult)}",
                Foreground = rule.LastResult is RunResults.Ok
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 150, 85))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(205, 70, 70)),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }
        if (_controller.GetHotkeyConflict(rule.Id) is string conflict)
        {
            titleArea.Children.Add(new TextBlock
            {
                Text = $"快捷鍵 {conflict} 已被佔用",
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(205, 70, 70)),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 0)
            });
        }
        grid.Children.Add(titleArea);

        Grid actions = new() { Margin = new Thickness(0, 18, 0, 0) };
        Grid.SetRow(actions, 3);
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button runButton = new()
        {
            Content = "▶ 立即執行",
            Style = (Style)FindResource("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = rule.Id
        };
        runButton.Click += RunRule_Click;
        actions.Children.Add(runButton);
        Button moreButton = new() { Content = "⋯", Tag = rule.Id, Padding = new Thickness(12, 5, 12, 5) };
        Grid.SetColumn(moreButton, 1);
        ContextMenu menu = new();
        MenuItem edit = new() { Header = "編輯", Tag = rule.Id };
        edit.Click += EditRule_Click;
        MenuItem copy = new() { Header = "複製", Tag = rule.Id };
        copy.Click += CopyRule_Click;
        MenuItem delete = new() { Header = "刪除", Tag = rule.Id };
        delete.Click += DeleteRule_Click;
        menu.Items.Add(edit);
        menu.Items.Add(copy);
        menu.Items.Add(delete);
        moreButton.ContextMenu = menu;
        moreButton.Click += (_, _) =>
        {
            menu.PlacementTarget = moreButton;
            menu.IsOpen = true;
        };
        actions.Children.Add(moreButton);
        grid.Children.Add(actions);

        card.Child = grid;
        card.MouseLeftButtonUp += (_, args) =>
        {
            if (args.OriginalSource is TextBlock or Border)
            {
                OpenEditor(rule.Clone());
            }
        };
        return card;
    }

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        Rule blank = new()
        {
            Id = TemplateFactory.NewRuleId(),
            Name = "新捷徑",
            Icon = "bolt",
            Enabled = false,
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
                    Id = TemplateFactory.NewStepId(),
                    Type = RuleTypes.Notify,
                    OnError = OnErrorPolicies.Stop,
                    Params = new JsonObject { ["title"] = "CustomTrigger", ["body"] = "捷徑已執行" }
                }
            ]
        };
        OpenEditor(blank);
    }

    private void ApplyTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key)
        {
            return;
        }

        Rule rule = TemplateFactory.CloneTemplate(key);
        _controller.AddRule(rule);
        if (key == "usb")
        {
            _controller.SetRuleEnabled(rule.Id, true);
            _controller.SetStatus("範本已套用並啟用。插上任何可掛載 USB 磁碟即可測試。");
            return;
        }

        _controller.SetStatus(key switch
        {
            "wifi" => "範本已套用；請確認公司 Wi-Fi SSID 後儲存。",
            "hotkey" => "範本已套用；請確認快捷鍵沒有衝突後儲存。",
            _ => "範本已套用；請確認參數後儲存。"
        });
        OpenEditor(rule);
    }

    private void OpenEditor(Rule rule)
    {
        RuleEditorWindow editor = new(_controller, rule) { Owner = this };
        editor.ShowDialog();
    }

    private void EditRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && item.Tag is string id && _controller.FindRule(id) is Rule rule)
        {
            OpenEditor(rule.Clone());
        }
    }

    private void CopyRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && item.Tag is string id && _controller.FindRule(id) is Rule source)
        {
            Rule copy = source.Clone();
            copy.Id = TemplateFactory.NewRuleId();
            copy.Name = source.Name + "（複本）";
            copy.Enabled = false;
            copy.CreatedAt = DateTimeOffset.Now;
            copy.UpdatedAt = DateTimeOffset.Now;
            copy.LastRunAt = null;
            copy.LastResult = null;
            foreach (StepDefinition step in copy.Steps)
            {
                step.Id = TemplateFactory.NewStepId();
            }
            _controller.AddRule(copy);
            _controller.SetStatus("已建立停用的複本，請確認參數後再啟用。");
        }
    }

    private void DeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || item.Tag is not string id)
        {
            return;
        }
        MessageBoxResult answer = MessageBox.Show(this,
            "刪除後不會保留這條捷徑；既有執行歷史仍會保留。確定刪除？",
            "刪除捷徑", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            _controller.DeleteRule(id);
        }
    }

    private void ToggleRule_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox || checkBox.IsChecked is not bool enabled)
        {
            return;
        }
        string? id = checkBox.Tag as string;
        if (id is not null)
        {
            _controller.SetRuleEnabled(id, enabled);
        }
    }

    private async void RunRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string id ||
            _controller.FindRule(id) is not Rule rule)
        {
            return;
        }
        button.IsEnabled = false;
        try
        {
            await _controller.ExecuteManualAsync(rule);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void ResumeButton_Click(object sender, RoutedEventArgs e) => _controller.SetPaused(false);

    private void HistoryButton_Click(object sender, RoutedEventArgs e)
    {
        HistoryWindow window = new(_controller) { Owner = this };
        window.ShowDialog();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        SettingsWindow window = new(_controller) { Owner = this };
        window.ShowDialog();
    }

    private void AboutButton_Click(object sender, RoutedEventArgs e)
    {
        AboutWindow window = new() { Owner = this };
        window.ShowDialog();
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose || _controller.IsExiting)
        {
            return;
        }
        e.Cancel = true;
        Hide();
        _controller.Tray.ShowMinimizeHint();
    }

    private static string TriggerIcon(string type) => type switch
    {
        RuleTypes.Usb => "USB",
        RuleTypes.Wifi => "Wi-Fi",
        RuleTypes.Time => "TIME",
        RuleTypes.App => "APP",
        RuleTypes.Hotkey => "KEY",
        _ => "RULE"
    };

    private static string TriggerSentence(Rule rule)
    {
        JsonObject parameters = rule.Trigger.Params;
        return rule.Trigger.Type switch
        {
            RuleTypes.Usb =>
                $"當我插上 {DisplayOr(PrivacyMasker.GetString(parameters, "volumeLabel"),
                    PrivacyMasker.GetString(parameters, "driveLetter"), "任何 USB 磁碟")}",
            RuleTypes.Wifi => $"當我連上 {DisplayOr(PrivacyMasker.GetString(parameters, "ssids"), "指定 Wi-Fi")}",
            RuleTypes.Time => $"當時間到 {PrivacyMasker.GetString(parameters, "time")}",
            RuleTypes.App => $"當 {PrivacyMasker.GetString(parameters, "exeName")} 進入前景或出現視窗",
            RuleTypes.Hotkey => $"當我按 {PrivacyMasker.GetString(parameters, "combination")}",
            _ => "未知觸發器"
        };
    }

    private static string DisplayOr(params string[] values)
    {
        string found = values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
        return found.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "、", StringComparison.Ordinal);
    }

    private static string StepName(StepDefinition step) => step.Type switch
    {
        RuleTypes.OpenFolder => "開資料夾",
        RuleTypes.OpenFile => "開檔案",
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
        RuleTypes.If => "若",
        RuleTypes.Menu => "選單",
        RuleTypes.Stop => "停止",
        RuleTypes.Skip => "跳過本輪",
        _ => step.Type
    };

    private static string ResultText(string result) => result switch
    {
        RunResults.Ok => "成功",
        RunResults.Partial => "部分完成",
        RunResults.Failed => "失敗",
        RunResults.Skipped => "已略過",
        RunResults.Stopped => "已停止",
        RunResults.Cancelled => "已取消",
        RunResults.Missed => "錯過（未補跑）",
        _ => result
    };
}
