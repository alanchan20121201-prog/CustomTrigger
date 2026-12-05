using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger;

public partial class RuleEditorWindow : Window
{
    private static readonly Dictionary<string, string> TriggerNames = new()
    {
        [RuleTypes.Usb] = "USB 可掛載磁碟插入",
        [RuleTypes.Wifi] = "連上 Wi-Fi",
        [RuleTypes.Time] = "指定時間",
        [RuleTypes.App] = "程式進入前景／出現視窗",
        [RuleTypes.Hotkey] = "全域快捷鍵"
    };

    private static readonly Dictionary<string, string> StepNames = new()
    {
        [RuleTypes.OpenFolder] = "打開資料夾",
        [RuleTypes.RunProgram] = "安全執行程式",
        [RuleTypes.LockScreen] = "鎖屏",
        [RuleTypes.Mute] = "預設輸出靜音",
        [RuleTypes.Notify] = "系統匣通知"
    };

    private readonly AppController _controller;
    private readonly Rule _draft;
    private int? _dragIndex;
    private System.Windows.Point _dragStart;
    private bool _recordingHotkey;

    public RuleEditorWindow(AppController controller, Rule rule)
    {
        _controller = controller;
        _draft = rule.Clone();
        InitializeComponent();
        NameTextBox.Text = _draft.Name;
        foreach (string type in RuleTypes.TriggerTypes)
        {
            TriggerTypeCombo.Items.Add(new ComboBoxItem { Content = TriggerNames[type], Tag = type });
        }
        TriggerTypeCombo.SelectedIndex = Math.Max(0,
            Array.IndexOf(RuleTypes.TriggerTypes, _draft.Trigger.Type));
        PreviewKeyDown += RuleEditorWindow_PreviewKeyDown;
        RebuildTriggerEditor();
        RebuildStepCards();
    }

    private void TriggerTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_draft is null || TriggerTypeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string type)
        {
            return;
        }
        if (_draft.Trigger.Type == type && TriggerParamsPanel.Children.Count > 0)
        {
            return;
        }

        _draft.Trigger.Type = type;
        _draft.Trigger.Params = NewTriggerParams(type);
        _draft.Trigger.CooldownSeconds = type switch
        {
            RuleTypes.Usb => 30,
            RuleTypes.Wifi => 60,
            RuleTypes.App => 60,
            RuleTypes.Hotkey => 1,
            _ => 60
        };
        RebuildTriggerEditor();
    }

    private void RebuildTriggerEditor()
    {
        TriggerParamsPanel.Children.Clear();
        JsonObject parameters = _draft.Trigger.Params;
        string type = _draft.Trigger.Type;
        TriggerHelpText.Text = type switch
        {
            RuleTypes.Usb => "只接受有磁碟代號的可掛載磁碟。標籤與代號可只填一個；都留空代表任何 USB。",
            RuleTypes.Wifi => "每行一個 SSID，不分大小寫。若 Windows 不提供名稱，介面與日誌會明確顯示只偵測連線狀態。",
            RuleTypes.Time => "只在本機時間走到指定 HH:MM 時執行；睡眠或程式關閉期間錯過不補跑，只記 missed。",
            RuleTypes.App => "只比對執行檔名，且只在程式進入前景或出現視窗時觸發；純背景啟動不觸發。",
            RuleTypes.Hotkey => "至少兩個修飾鍵加一個主鍵。儲存前會實際測試是否已被 Windows 或其他程式佔用。",
            _ => ""
        };

        switch (type)
        {
            case RuleTypes.Usb:
                TriggerParamsPanel.Children.Add(Field("磁碟標籤（選填）", "KINGSTON",
                    PrivacyMasker.GetString(parameters, "volumeLabel"),
                    text => parameters["volumeLabel"] = text));
                TriggerParamsPanel.Children.Add(Field("磁碟代號（選填）", "D:", PrivacyMasker.GetString(parameters, "driveLetter"),
                    text => parameters["driveLetter"] = text));
                break;
            case RuleTypes.Wifi:
                TriggerParamsPanel.Children.Add(MultilineField("SSID 清單（每行一個）", "CompanyWiFi",
                    PrivacyMasker.GetString(parameters, "ssids"), text => parameters["ssids"] = text));
                break;
            case RuleTypes.Time:
                TriggerParamsPanel.Children.Add(Field("時間 HH:MM", "20:30",
                    PrivacyMasker.GetString(parameters, "time"), text => parameters["time"] = text));
                TriggerParamsPanel.Children.Add(WeekdayEditor(parameters));
                break;
            case RuleTypes.App:
                TriggerParamsPanel.Children.Add(Field("執行檔名", "notepad.exe",
                    PrivacyMasker.GetString(parameters, "exeName"), text => parameters["exeName"] = text));
                break;
            case RuleTypes.Hotkey:
                TriggerParamsPanel.Children.Add(HotkeyEditor(parameters));
                break;
        }

        TriggerParamsPanel.Children.Add(Field("冷卻秒數", "30",
            _draft.Trigger.CooldownSeconds.ToString(),
            text => _draft.Trigger.CooldownSeconds = int.TryParse(text, out int value) ? Math.Max(1, value) : 30));
        if (type == RuleTypes.Wifi)
        {
            TriggerParamsPanel.Children.Add(InfoText(
                "若 Windows 的「位置」權限不提供 SSID，這條規則會降級為在連線建立時觸發；畫面會明說限制。"));
        }
    }

    private void RebuildStepCards()
    {
        StepsPanel.Children.Clear();
        for (int index = 0; index < _draft.Steps.Count; index++)
        {
            StepsPanel.Children.Add(BuildStepCard(_draft.Steps[index], index));
        }
        AddStepButton.IsEnabled = _draft.Steps.Count < 5;
        StepLimitText.Text = _draft.Steps.Count >= 5
            ? "已達 5 步上限；不能新增第 6 步。"
            : $"{_draft.Steps.Count}/5 步。鎖屏會在儲存時移到最后。";
    }

    private Border BuildStepCard(StepDefinition step, int index)
    {
        Border card = new()
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 10),
            Focusable = true,
            Tag = index,
            AllowDrop = true
        };
        card.PreviewKeyDown += StepCard_PreviewKeyDown;
        card.Drop += StepCard_Drop;
        card.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (args.OriginalSource is not System.Windows.Controls.Control)
            {
                card.Focus();
            }
        };
        card.DragOver += (_, args) =>
        {
            args.Effects = args.Data.GetDataPresent(typeof(int)) ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        };

        Grid grid = new();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        DockPanel header = new();
        Button dragHandle = new()
        {
            Content = "≡",
            Padding = new Thickness(9, 2, 9, 2),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "拖曳調整順序"
        };
        dragHandle.PreviewMouseLeftButtonDown += (_, args) =>
        {
            _dragIndex = index;
            _dragStart = args.GetPosition(this);
        };
        dragHandle.PreviewMouseMove += (_, args) =>
        {
            if (_dragIndex.HasValue && args.LeftButton == MouseButtonState.Pressed)
            {
                Point current = args.GetPosition(this);
                if (Math.Abs(current.Y - _dragStart.Y) > 8)
                {
                    DragDrop.DoDragDrop(dragHandle, _dragIndex.Value, DragDropEffects.Move);
                }
            }
        };
        header.Children.Add(dragHandle);

        ComboBox stepType = new() { Width = 190, Margin = new Thickness(0, 0, 8, 0) };
        foreach (string type in RuleTypes.StepTypes)
        {
            stepType.Items.Add(new ComboBoxItem { Content = StepNames[type], Tag = type });
        }
        stepType.SelectedIndex = Math.Max(0, Array.IndexOf(RuleTypes.StepTypes, step.Type));
        stepType.SelectionChanged += (_, _) =>
        {
            if (stepType.SelectedItem is ComboBoxItem selected && selected.Tag is string type)
            {
                step.Type = type;
                step.Params = NewStepParams(type);
                RebuildStepCards();
            }
        };
        header.Children.Add(stepType);
        TextBlock title = new()
        {
            Text = $"步驟 {index + 1}",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(title);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button up = new() { Content = "↑", Padding = new Thickness(9, 4, 9, 4), IsEnabled = index > 0 };
        up.Click += (_, _) => MoveStep(index, index - 1);
        Button down = new()
        {
            Content = "↓",
            Padding = new Thickness(9, 4, 9, 4),
            IsEnabled = index < _draft.Steps.Count - 1
        };
        down.Click += (_, _) => MoveStep(index, index + 1);
        Button remove = new() { Content = "✕", Padding = new Thickness(9, 4, 9, 4), IsEnabled = _draft.Steps.Count > 1 };
        remove.Click += (_, _) =>
        {
            _draft.Steps.RemoveAt(index);
            RebuildStepCards();
        };
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        buttons.Children.Add(remove);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        grid.Children.Add(header);

        StackPanel parameters = new() { Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetRow(parameters, 1);
        BuildStepParameters(parameters, step);
        grid.Children.Add(parameters);

        Grid policyGrid = new() { Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetRow(policyGrid, 2);
        policyGrid.ColumnDefinitions.Add(new ColumnDefinition());
        policyGrid.ColumnDefinitions.Add(new ColumnDefinition());
        policyGrid.ColumnDefinitions.Add(new ColumnDefinition());
        ComboBox onError = new();
        onError.Items.Add(new ComboBoxItem { Content = "停止後續（預設）", Tag = OnErrorPolicies.Stop });
        onError.Items.Add(new ComboBoxItem { Content = "繼續後續（手動開啟）", Tag = OnErrorPolicies.Continue });
        onError.SelectedIndex = step.OnError == OnErrorPolicies.Continue ? 1 : 0;
        TextBlock warning = new()
        {
            Text = "注意：後面步驟仍會執行，即使這一步失敗。",
            Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(194, 94, 20)),
            TextWrapping = TextWrapping.Wrap,
            Visibility = step.OnError == OnErrorPolicies.Continue ? Visibility.Visible : Visibility.Collapsed,
            Margin = new Thickness(10, 4, 10, 0)
        };
        onError.SelectionChanged += (_, _) =>
        {
            step.OnError = onError.SelectedItem is ComboBoxItem selected &&
                           selected.Tag?.ToString() == OnErrorPolicies.Continue
                ? OnErrorPolicies.Continue
                : OnErrorPolicies.Stop;
            warning.Visibility = step.OnError == OnErrorPolicies.Continue
                ? Visibility.Visible
                : Visibility.Collapsed;
        };
        policyGrid.Children.Add(onError);
        Grid.SetColumn(warning, 1);
        policyGrid.Children.Add(warning);
        ComboBox confirm = new() { Margin = new Thickness(10, 0, 0, 0) };
        confirm.Items.Add(new ComboBoxItem { Content = "確認：依全域設定", Tag = "default" });
        confirm.Items.Add(new ComboBoxItem { Content = "確認：總是要", Tag = "true" });
        confirm.Items.Add(new ComboBoxItem { Content = "確認：不要", Tag = "false" });
        confirm.SelectedIndex = step.Confirm switch { true => 1, false => 2, null => 0 };
        confirm.SelectionChanged += (_, _) =>
        {
            step.Confirm = confirm.SelectedItem is ComboBoxItem selected
                ? selected.Tag?.ToString() switch
                {
                    "true" => true,
                    "false" => false,
                    _ => null
                }
                : null;
        };
        Grid.SetColumn(confirm, 2);
        policyGrid.Children.Add(confirm);
        grid.Children.Add(policyGrid);

        card.Child = grid;
        return card;
    }

    private void BuildStepParameters(StackPanel panel, StepDefinition step)
    {
        JsonObject parameters = step.Params;
        switch (step.Type)
        {
            case RuleTypes.OpenFolder:
                panel.Children.Add(Field("資料夾路徑", @"C:\Users\你的帳號\Documents",
                    PrivacyMasker.GetString(parameters, "path"), value => parameters["path"] = value));
                break;
            case RuleTypes.RunProgram:
                panel.Children.Add(Field("完整程式路徑", @"C:\Windows\notepad.exe",
                    PrivacyMasker.GetString(parameters, "path"), value => parameters["path"] = value));
                panel.Children.Add(MultilineField("參數（每行一個；或 JSON 字串陣列）", "[\"C:\\\\test file.txt\"]",
                    PrivacyMasker.GetString(parameters, "args"), value => parameters["args"] = value));
                panel.Children.Add(Field("工作目錄（選填）", @"C:\Users\你的帳號\Documents",
                    PrivacyMasker.GetString(parameters, "workingDir"), value => parameters["workingDir"] = value));
                panel.Children.Add(InfoText(
                    "安全規則：直接使用 ProcessStartInfo.ArgumentList，UseShellExecute=false；不經 cmd、PowerShell 或字串拼接。"));
                break;
            case RuleTypes.LockScreen:
                panel.Children.Add(InfoText("鎖屏無法撤銷。儲存時會自動移到最後；執行前依確認設定詢問。"));
                break;
            case RuleTypes.Mute:
                ComboBox mode = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
                mode.Items.Add(new ComboBoxItem { Content = "靜音指定分鐘後恢復", Tag = "muteFor" });
                mode.Items.Add(new ComboBoxItem { Content = "靜音直到手動取消", Tag = "untilManual" });
                mode.SelectedIndex = PrivacyMasker.GetString(parameters, "mode") == "untilManual" ? 1 : 0;
                panel.Children.Add(Labeled("模式", mode));
                FrameworkElement minutes = NumberField("分鐘數", PrivacyMasker.GetInt(parameters, "muteFor", 30).ToString(),
                    value => parameters["muteFor"] = int.TryParse(value, out int parsed) ? parsed : 30);
                minutes.IsEnabled = mode.SelectedIndex == 0;
                mode.SelectionChanged += (_, _) =>
                {
                    parameters["mode"] = mode.SelectedIndex == 1 ? "untilManual" : "muteFor";
                    parameters["muteFor"] = PrivacyMasker.GetInt(parameters, "muteFor", 30);
                    minutes.IsEnabled = mode.SelectedIndex == 0;
                };
                panel.Children.Add(minutes);
                break;
            case RuleTypes.Notify:
                panel.Children.Add(Field("通知標題", "CustomTrigger",
                    PrivacyMasker.GetString(parameters, "title"), value => parameters["title"] = value));
                panel.Children.Add(MultilineField("通知內容", "捷徑已執行",
                    PrivacyMasker.GetString(parameters, "body"), value => parameters["body"] = value));
                break;
        }
    }

    private void AddStepButton_Click(object sender, RoutedEventArgs e)
    {
        if (_draft.Steps.Count >= 5)
        {
            MessageBox.Show(this, "每條捷徑最多 5 步。請先移除既有步驟。", "已達上限",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _draft.Steps.Add(new StepDefinition
        {
            Id = TemplateFactory.NewStepId(),
            Type = RuleTypes.Notify,
            OnError = OnErrorPolicies.Stop,
            Params = NewStepParams(RuleTypes.Notify)
        });
        RebuildStepCards();
    }

    private void MoveStep(int from, int to)
    {
        if (to < 0 || to >= _draft.Steps.Count || from == to)
        {
            return;
        }
        StepDefinition moving = _draft.Steps[from];
        _draft.Steps.RemoveAt(from);
        _draft.Steps.Insert(to, moving);
        RebuildStepCards();
    }

    private void StepCard_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0 ||
            e.Key is not (Key.Up or Key.Down) ||
            sender is not Border card ||
            card.Tag is not int index)
        {
            return;
        }
        MoveStep(index, e.Key == Key.Up ? index - 1 : index + 1);
        e.Handled = true;
    }

    private void StepCard_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(int)) || sender is not Border target)
        {
            return;
        }
        int from = (int)e.Data.GetData(typeof(int));
        int to = target.Tag is int index ? index : from;
        MoveStep(from, to);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        if (PrepareForValidation())
        {
            string warnings = ValidationWarnings();
            MessageBox.Show(this,
                "無副作用檢查通過：規則結構、必要參數、快捷鍵格式與佔用狀態均有效。沒有執行動作。" +
                (warnings.Length > 0 ? Environment.NewLine + Environment.NewLine + warnings : ""),
                "檢查通過", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (!PrepareForValidation())
        {
            return;
        }
        MessageBoxResult answer = MessageBox.Show(this,
            "試跑會真的執行這些動作，且沒有自動回滾。鎖屏仍會先要求確認。要繼續嗎？",
            "先試跑一次", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        await _controller.ExecuteManualAsync(_draft.Clone());
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!PrepareForValidation())
        {
            return;
        }
        _controller.UpdateRule(_draft.Clone(), enable: true);
        Close();
    }

    private bool PrepareForValidation()
    {
        _draft.Name = NameTextBox.Text.Trim();
        RuleValidator.Normalize(_draft);
        if (RuleValidator.MoveLockStepLast(_draft))
        {
            MessageBox.Show(this,
                "鎖屏步驟已自動移到最後，避免鎖屏後還有看不到的後續動作。",
                "執行順序已調整", MessageBoxButton.OK, MessageBoxImage.Information);
            RebuildStepCards();
        }
        ValidationResult result = RuleValidator.Validate(_draft,
            combination => _controller.CanUseHotkey(combination, _draft.Id));
        if (result.IsValid)
        {
            return true;
        }
        MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors), "無法儲存",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private string ValidationWarnings()
    {
        ValidationResult result = RuleValidator.Validate(_draft);
        return string.Join(Environment.NewLine, result.Warnings);
    }

    private void RuleEditorWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recordingHotkey)
        {
            return;
        }
        e.Handled = true;
        List<string> parts = [];
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or
            Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }
        string keyText = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(),
            _ => key.ToString()
        };
        parts.Add(keyText);
        string combination = string.Join("+", parts);
        _draft.Trigger.Params["combination"] = combination;
        _recordingHotkey = false;
        RebuildTriggerEditor();
    }

    private FrameworkElement HotkeyEditor(JsonObject parameters)
    {
        DockPanel panel = new();
        TextBox textBox = new()
        {
            Width = 280,
            Text = PrivacyMasker.GetString(parameters, "combination")
        };
        textBox.TextChanged += (_, _) => parameters["combination"] = textBox.Text;
        Button record = new() { Content = "錄製按鍵", Margin = new Thickness(8, 0, 0, 0) };
        record.Click += (_, _) =>
        {
            _recordingHotkey = true;
            textBox.Text = "請按下至少兩個修飾鍵＋一個主鍵…";
            textBox.Focus();
        };
        panel.Children.Add(textBox);
        panel.Children.Add(record);
        return Labeled("快捷鍵", panel);
    }

    private FrameworkElement WeekdayEditor(JsonObject parameters)
    {
        string[] names = ["週日", "週一", "週二", "週三", "週四", "週五", "週六"];
        HashSet<int> selected = parameters["weekdays"] is JsonArray array
            ? array.Select(node => node?.GetValue<int>() ?? -1).ToHashSet()
            : [];
        StackPanel container = new() { Orientation = Orientation.Horizontal };
        for (int day = 0; day < names.Length; day++)
        {
            CheckBox box = new()
            {
                Content = names[day],
                IsChecked = selected.Count == 0 || selected.Contains(day),
                Margin = new Thickness(0, 0, 12, 0),
                Tag = day
            };
            box.Checked += Update;
            box.Unchecked += Update;
            container.Children.Add(box);
        }

        void Update(object? sender, RoutedEventArgs args)
        {
            int[] days = container.Children.OfType<CheckBox>()
                .Where(checkBox => checkBox.IsChecked == true)
                .Select(checkBox => (int)checkBox.Tag)
                .ToArray();
            parameters["weekdays"] = new JsonArray(days.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        }
        return Labeled("星期（至少勾一天；預設每天）", container);
    }

    private static FrameworkElement Field(string label, string placeholder, string value, Action<string> update)
    {
        TextBox textBox = new()
        {
            Text = value,
            Width = 470,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = placeholder
        };
        textBox.TextChanged += (_, _) => update(textBox.Text);
        return Wrap(label, textBox);
    }

    private static FrameworkElement MultilineField(string label, string placeholder, string value, Action<string> update)
    {
        TextBox textBox = new()
        {
            Text = value,
            Width = 560,
            MinHeight = 64,
            MaxHeight = 150,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = placeholder
        };
        textBox.TextChanged += (_, _) => update(textBox.Text);
        return Wrap(label, textBox);
    }

    private static FrameworkElement NumberField(string label, string value, Action<string> update)
    {
        TextBox box = new()
        {
            Text = value,
            Width = 130,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        box.TextChanged += (_, _) => update(box.Text);
        return Wrap(label, box);
    }

    private static FrameworkElement Labeled(string label, FrameworkElement content)
    {
        return Wrap(label, content);
    }

    private static FrameworkElement Wrap(string label, FrameworkElement content)
    {
        StackPanel panel = new() { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        panel.Children.Add(content);
        return panel;
    }

    private static TextBlock InfoText(string text) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(92, 102, 119)),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 8)
    };

    private static JsonObject NewTriggerParams(string type) => type switch
    {
        RuleTypes.Usb => new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" },
        RuleTypes.Wifi => new JsonObject { ["ssids"] = "" },
        RuleTypes.Time => new JsonObject
        {
            ["time"] = DateTime.Now.AddMinutes(2).ToString("HH:mm"),
            ["weekdays"] = new JsonArray(Enumerable.Range(0, 7)
                .Select(day => (JsonNode?)JsonValue.Create(day)).ToArray())
        },
        RuleTypes.App => new JsonObject { ["exeName"] = "notepad.exe" },
        RuleTypes.Hotkey => new JsonObject { ["combination"] = "Ctrl+Alt+T" },
        _ => new JsonObject()
    };

    private static JsonObject NewStepParams(string type) => type switch
    {
        RuleTypes.OpenFolder => new JsonObject { ["path"] = "" },
        RuleTypes.RunProgram => new JsonObject { ["path"] = "", ["args"] = "[]", ["workingDir"] = "" },
        RuleTypes.Mute => new JsonObject { ["mode"] = "muteFor", ["muteFor"] = 30 },
        RuleTypes.Notify => new JsonObject { ["title"] = "CustomTrigger", ["body"] = "捷徑已執行" },
        _ => new JsonObject()
    };
}
