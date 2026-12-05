using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CustomTrigger.Actions;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;
using MediaColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace CustomTrigger;

public sealed record BlockDragTrace(
    string Event,
    string? SourceId,
    BlockDropTarget? Target,
    string? Detail = null);

public partial class RuleEditorWindow : Window
{
    private const double DragThreshold = 4;
    private const double DragDeleteDistance = 80;

    private static readonly Dictionary<string, string> TriggerNames = new()
    {
        [RuleTypes.Usb] = "USB 可掛載磁碟插入",
        [RuleTypes.Wifi] = "連上 Wi-Fi",
        [RuleTypes.Time] = "指定時間",
        [RuleTypes.App] = "程式進入前景／出現視窗",
        [RuleTypes.Hotkey] = "全域快捷鍵"
    };

    private readonly AppController _controller;
    private readonly BlockEditorModel _model;
    private readonly List<MarkerInfo> _markers = [];
    private readonly Dictionary<string, Border> _blockCards = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressModelChanged;
    private bool _dragCommitted;
    private bool _dragCandidate;
    private bool _dragActive;
    private bool _endingDrag;
    private bool _recordingHotkey;
    private string? _dragBlockId;
    private Button? _dragHandle;
    private BlockDropTarget? _dragTarget;
    private BlockDropTarget? _lastTraceTarget;
    private string? _lastTraceDetail;
    private Point _dragStart;
    private ValidationResult? _lastValidation;

    public RuleEditorWindow(AppController controller, Rule rule)
    {
        _controller = controller;
        _model = new BlockEditorModel(rule.Clone());
        InitializeComponent();
        NameTextBox.Text = _model.Rule.Name;
        TriggerTypeCombo.Items.Add(new ComboBoxItem
        {
            Content = "先選擇觸發器",
            Tag = RuleTypes.None
        });
        foreach (string type in RuleTypes.TriggerTypes)
        {
            TriggerTypeCombo.Items.Add(new ComboBoxItem
            {
                Content = TriggerNames[type],
                Tag = type
            });
        }
        _suppressModelChanged = true;
        int triggerIndex = Array.IndexOf(RuleTypes.TriggerTypes, _model.Rule.Trigger.Type);
        TriggerTypeCombo.SelectedIndex = triggerIndex < 0 ? 0 : triggerIndex + 1;
        _suppressModelChanged = false;
        _model.Changed += Model_Changed;
        PreviewMouseMove += Window_PreviewMouseMove;
        PreviewMouseLeftButtonUp += Window_PreviewMouseLeftButtonUp;
        LostMouseCapture += Window_LostMouseCapture;
        BuildTriggerEditor();
        BuildPalette();
        RebuildCanvas();
    }

    public Rule DraftRule => _model.Rule.Clone();
    public bool HasSelectedTrigger => !string.IsNullOrWhiteSpace(_model.Rule.Trigger.Type);
    public bool IsBlankCanvas => !HasSelectedTrigger && _model.Rule.Blocks.Count == 0;
    public bool CanSaveOrRun => CanSaveOrRunRule(_model.Rule);
    public bool IsBlankCanvasHintVisible => BlankCanvasHintText.Visibility == Visibility.Visible;
    public bool IsBottomAddRowEnabled => AddBlockButton.IsEnabled;
    public bool IsSaveEnabled => SaveButton.IsEnabled;
    public bool IsTestEnabled => TestButton.IsEnabled;
    public event EventHandler<BlockDragTrace>? DragTrace;

    public static bool CanSaveOrRunRule(Rule rule) =>
        !string.IsNullOrWhiteSpace(rule.Trigger.Type);

    internal void SelectTriggerForSmoke(string type)
    {
        ComboBoxItem selected = TriggerTypeCombo.Items.OfType<ComboBoxItem>()
            .Single(item => item.Tag is string candidate &&
                            candidate.Equals(type, StringComparison.OrdinalIgnoreCase));
        TriggerTypeCombo.SelectedItem = selected;
    }

    public bool SmokeInsertAndMove()
    {
        if (_model.Rule.Blocks.Count == 0)
        {
            _model.InsertFromPalette(RuleTypes.Notify);
        }
        _model.Select(_model.Rule.Blocks[0].Id);
        return _model.DuplicateSelected() || _model.MoveSelection(1);
    }

    private void Model_Changed(object? sender, EventArgs e)
    {
        if (_suppressModelChanged)
        {
            return;
        }
        RebuildCanvas();
    }

    private void NameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_model is not null)
        {
            _model.Rule.Name = NameTextBox.Text;
        }
    }

    private void TriggerTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressModelChanged ||
            TriggerTypeCombo.SelectedItem is not ComboBoxItem selected ||
            selected.Tag is not string type)
        {
            return;
        }
        if (type == RuleTypes.None)
        {
            _model.Rule.Trigger.Type = RuleTypes.None;
            _model.Rule.Trigger.Params = new JsonObject();
            _model.Rule.Trigger.CooldownSeconds = 30;
            BuildTriggerEditor();
            BuildPalette();
            UpdateEditorState();
            return;
        }
        if (_model.Rule.Trigger.Type == type && TriggerParamsPanel.Children.Count > 0)
        {
            return;
        }
        _model.Rule.Trigger.Type = type;
        _model.Rule.Trigger.Params = NewTriggerParams(type);
        _model.Rule.Trigger.CooldownSeconds = type switch
        {
            RuleTypes.Usb => 30,
            RuleTypes.Wifi or RuleTypes.App or RuleTypes.Time => 60,
            RuleTypes.Hotkey => 1,
            _ => 60
        };
        BuildTriggerEditor();
        BuildPalette();
        UpdateEditorState();
    }

    private void BuildTriggerEditor()
    {
        TriggerParamsPanel.Children.Clear();
        if (!HasSelectedTrigger)
        {
            return;
        }
        JsonObject parameters = _model.Rule.Trigger.Params;
        switch (_model.Rule.Trigger.Type)
        {
            case RuleTypes.Usb:
                TriggerParamsPanel.Children.Add(TriggerField("磁碟標籤（選填）", "volumeLabel", parameters));
                TriggerParamsPanel.Children.Add(TriggerField("磁碟代號（選填）", "driveLetter", parameters));
                break;
            case RuleTypes.Wifi:
                TriggerParamsPanel.Children.Add(TriggerField("SSID 清單（逗號或換行）", "ssids",
                    parameters, multiline: true));
                break;
            case RuleTypes.Time:
                TriggerParamsPanel.Children.Add(TriggerField("時間 HH:MM", "time", parameters));
                TriggerParamsPanel.Children.Add(TriggerField("星期（逗號分隔，0=週日）", "weekdaysText",
                    parameters, getOverride: () => WeekdaysText(parameters),
                    setOverride: value => parameters["weekdays"] = ParseWeekdays(value)));
                break;
            case RuleTypes.App:
                TriggerParamsPanel.Children.Add(TriggerField("執行檔名", "exeName", parameters));
                break;
            case RuleTypes.Hotkey:
                TriggerParamsPanel.Children.Add(HotkeyEditor(parameters));
                break;
        }
        TriggerParamsPanel.Children.Add(TriggerField("冷卻秒數", "cooldown", parameters,
            getOverride: () => _model.Rule.Trigger.CooldownSeconds.ToString(),
            setOverride: value => _model.Rule.Trigger.CooldownSeconds =
                int.TryParse(value, out int parsed) ? Math.Max(1, parsed) : 1));
    }

    private FrameworkElement TriggerField(string label, string key, JsonObject parameters,
        bool multiline = false, Func<string>? getOverride = null, Action<string>? setOverride = null)
    {
        TextBox textBox = new()
        {
            Text = getOverride?.Invoke() ?? PrivacyMasker.GetString(parameters, key),
            Width = multiline ? 560 : 300,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multiline ? 54 : 0,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        textBox.TextChanged += (_, _) =>
        {
            if (setOverride is not null)
            {
                setOverride(textBox.Text);
            }
            else
            {
                parameters[key] = textBox.Text;
            }
        };
        StackPanel wrapper = new() { Margin = new Thickness(0, 0, 14, 8) };
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });
        wrapper.Children.Add(textBox);
        return wrapper;
    }

    private FrameworkElement HotkeyEditor(JsonObject parameters)
    {
        DockPanel panel = new();
        TextBox textBox = new()
        {
            Width = 260,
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
        StackPanel wrapper = new() { Margin = new Thickness(0, 0, 0, 8) };
        wrapper.Children.Add(new TextBlock
        {
            Text = "快捷鍵",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4)
        });
        wrapper.Children.Add(panel);
        return wrapper;
    }

    private void BuildPalette()
    {
        PalettePanel.Children.Clear();
        string query = PaletteSearchTextBox.Text;
        foreach (string category in BlockCatalog.Categories)
        {
            IReadOnlyList<BlockCatalogItem> items = BlockCatalog.Search(query, category);
            if (items.Count == 0)
            {
                continue;
            }
            Expander expander = new()
            {
                Header = category,
                IsExpanded = query.Length > 0 || category is BlockCatalog.ActionCategory or
                    BlockCatalog.ControlCategory,
                Margin = new Thickness(0, 0, 0, 5)
            };
            StackPanel list = new();
            foreach (BlockCatalogItem item in items)
            {
                Button button = new()
                {
                    Content = $"{item.Name}  ·  {item.EnglishName}",
                    ToolTip = !HasSelectedTrigger ? "先選擇觸發器" :
                        item.IsAvailable ? item.Description : item.DisabledReason,
                    Tag = item,
                    IsEnabled = HasSelectedTrigger && item.IsAvailable,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                AutomationProperties.SetName(button, !HasSelectedTrigger
                    ? $"{item.Name}（先選擇觸發器）"
                    : item.IsAvailable ? item.Name : $"{item.Name}（已停用：{item.DisabledReason}）");
                if (!item.IsAvailable)
                {
                    button.Foreground = Brushes.Gray;
                    button.BorderBrush = Brushes.LightGray;
                }
                button.Click += PaletteItem_Click;
                list.Children.Add(button);
            }
            expander.Content = list;
            PalettePanel.Children.Add(expander);
        }

        BlockCatalogItem? script = BlockCatalog.Find("script");
        PaletteSummaryText.Text = !HasSelectedTrigger
            ? "先選擇觸發器，再加入積木。"
            : script is { IsAvailable: false }
            ? $"{_model.BlockCount}/100 塊。腳本分類灰色停用：{script.DisabledReason}"
            : $"{_model.BlockCount}/100 塊。";
    }

    private void PaletteSearchTextBox_TextChanged(object sender, TextChangedEventArgs e) =>
        BuildPalette();

    private void PaletteItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BlockCatalogItem item })
        {
            if (!HasSelectedTrigger)
            {
                ShowValidationMessage("先選擇觸發器，再加入積木。", isError: true);
                return;
            }
            if (!item.IsAvailable)
            {
                ShowValidationMessage(item.DisabledReason ?? "此積木已停用。", isError: true);
                return;
            }
            BlockDropTarget target = _model.InsertionTarget ??
                                     BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
            if (_model.InsertFromPalette(item.Type, target))
            {
                _model.SetInsertionTarget(BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count));
                ShowValidationMessage($"已加入「{item.Name}」。", isError: false);
            }
            else
            {
                ShowValidationMessage(_model.LastError ?? "無法加入積木。", isError: true);
            }
        }
    }

    private void RebuildCanvas()
    {
        _markers.Clear();
        _blockCards.Clear();
        BlocksPanel.Children.Clear();
        BuildSequence(BlocksPanel, _model.Rule.Blocks,
            new BlockSequenceAddress(null, BlockSequenceKind.Root), 0);
        BlockCountText.Text = $"{_model.BlockCount}/{BlockEditorModel.MaximumBlocks} 塊；" +
                              $"最多 {BlockEditorModel.MaximumNestedDepth} 層巢狀";
        if (_model.InsertionTarget is null)
        {
            _suppressModelChanged = true;
            _model.SetInsertionTarget(BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count));
            _suppressModelChanged = false;
        }
        if (_lastValidation is not null)
        {
            ShowValidation(_lastValidation);
        }
        UpdateEditorState();
        BuildPalette();
    }

    private void UpdateEditorState()
    {
        bool hasTrigger = HasSelectedTrigger;
        BlankCanvasHintText.Visibility = hasTrigger ? Visibility.Collapsed : Visibility.Visible;
        ValidationSummaryPanel.Visibility = hasTrigger ? Visibility.Visible : Visibility.Collapsed;
        AddBlockButton.IsEnabled = hasTrigger;
        SaveButton.IsEnabled = CanSaveOrRun;
        TestButton.IsEnabled = CanSaveOrRun;
    }

    private void AddBlockButton_Click(object sender, RoutedEventArgs e)
    {
        if (!HasSelectedTrigger)
        {
            ShowValidationMessage("先選擇觸發器，再加入積木。", isError: true);
            return;
        }
        _model.SetInsertionTarget(BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count));
        PaletteSearchTextBox.Focus();
        PaletteSearchTextBox.SelectAll();
        ShowValidationMessage("已設定插入到最後；從積木庫按一下即可加入。", isError: false);
    }

    private void BuildSequence(StackPanel panel, IReadOnlyList<StepDefinition> blocks,
        BlockSequenceAddress address, int depth)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            panel.Children.Add(CreateMarker(new BlockDropTarget(address, index)));
            panel.Children.Add(BuildBlockCard(blocks[index], address, index, depth));
        }
        panel.Children.Add(CreateMarker(new BlockDropTarget(address, blocks.Count)));
    }

    private Border CreateMarker(BlockDropTarget target)
    {
        Border marker = new()
        {
            Height = 15,
            Background = Brushes.Transparent,
            Cursor = WpfCursors.Hand,
            ToolTip = "點一下設定插入位置；拖曳時顯示 3px 插入線",
            Tag = target,
            Margin = new Thickness(0, 1, 0, 1)
        };
        Grid content = new();
        content.Children.Add(new WpfRectangle
        {
            Height = 1,
            Fill = new SolidColorBrush(MediaColor.FromRgb(210, 218, 230)),
            VerticalAlignment = VerticalAlignment.Center
        });
        Border line = new()
        {
            Height = target.InsertionLineThickness,
            Background = (Brush)FindResource("AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = _model.InsertionTarget == target ? Visibility.Visible : Visibility.Collapsed
        };
        content.Children.Add(line);
        Button add = new()
        {
            Content = "＋",
            Padding = new Thickness(3, 0, 3, 0),
            Height = 14,
            MinWidth = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.White,
            BorderThickness = new Thickness(0),
            ToolTip = "在此插入"
        };
        add.Click += (_, _) =>
        {
            _model.SetInsertionTarget(target);
            ShowValidationMessage("已設定插入位置；從左側積木庫按一下即可插入。", isError: false);
        };
        content.Children.Add(add);
        marker.Child = content;
        marker.MouseLeftButtonUp += (_, args) =>
        {
            if (!args.Handled)
            {
                _model.SetInsertionTarget(target);
                args.Handled = true;
            }
        };
        _markers.Add(new MarkerInfo(target, line));
        return marker;
    }

    private Border BuildBlockCard(StepDefinition block, BlockSequenceAddress address, int index, int depth)
    {
        bool selected = block.Id == _model.SelectedBlockId;
        bool hasError = _lastValidation?.Issues.Any(issue => issue.BlockId == block.Id) == true;
        Border card = new()
        {
            Background = selected ? new SolidColorBrush(MediaColor.FromRgb(240, 246, 255)) : Brushes.White,
            BorderBrush = hasError
                ? Brushes.Red
                : selected ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(hasError || selected ? 2 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(0),
            Margin = new Thickness(depth * 16, 0, 0, 4),
            Focusable = true,
            Tag = new BlockVisualTag(block, address, index)
        };
        AutomationProperties.SetName(card, BuildAutomationName(block, index, depth));
        card.GotKeyboardFocus += (_, _) => _model.Select(block.Id);

        Grid outer = new();
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        outer.ColumnDefinitions.Add(new ColumnDefinition());
        outer.Children.Add(new Border
        {
            Background = CategoryBrush(block.Type),
            CornerRadius = new CornerRadius(10, 0, 0, 10)
        });
        Grid.SetColumn(outer.Children[0], 0);

        StackPanel body = new() { Margin = new Thickness(10, 8, 10, 8) };
        Grid.SetColumn(body, 1);
        DockPanel header = new();
        Button handle = new()
        {
            Content = "≡",
            Padding = new Thickness(8, 0, 8, 0),
            ToolTip = "拖曳（4px 門檻）；Esc 取消"
        };
        AutomationProperties.SetName(handle, $"拖曳 {BlockCatalog.Find(block.Type)?.Name}");
        handle.PreviewMouseLeftButtonDown += (_, args) => BeginDrag(handle, block.Id, args);
        header.Children.Add(handle);

        TextBlock typeName = new()
        {
            Text = BlockCatalog.Find(block.Type)?.Name ?? block.Type,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        header.Children.Add(typeName);

        StackPanel controls = new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (RuleTypes.ContainerTypes.Contains(block.Type))
        {
            Button collapse = new()
            {
                Content = _model.IsExpanded(block.Id) ? "▾" : "▸",
                Padding = new Thickness(7, 1, 7, 1),
                ToolTip = "Enter 展開／收合"
            };
            collapse.Click += (_, _) => _model.ToggleExpanded(block.Id);
            controls.Children.Add(collapse);
        }
        Button up = new()
        {
            Content = "↑",
            Padding = new Thickness(7, 1, 7, 1),
            IsEnabled = index > 0
        };
        up.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.MoveSelection(-1);
        };
        Button down = new()
        {
            Content = "↓",
            Padding = new Thickness(7, 1, 7, 1),
            IsEnabled = index < SequenceCount(address) - 1
        };
        down.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.MoveSelection(1);
        };
        Button delete = new()
        {
            Content = "✕",
            Padding = new Thickness(7, 1, 7, 1),
            ToolTip = "Delete"
        };
        delete.Click += (_, _) =>
        {
            _model.Select(block.Id);
            _model.DeleteSelected();
        };
        controls.Children.Add(up);
        controls.Children.Add(down);
        controls.Children.Add(delete);
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        body.Children.Add(header);

        Button summary = new()
        {
            Content = BuildSummary(block),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 7, 0, 0),
            Padding = new Thickness(8, 4, 8, 4),
            ToolTip = "在原位展開參數；不會另開視窗"
        };
        AutomationProperties.SetName(summary, $"參數摘要：{BuildSummary(block)}");
        summary.Click += (_, _) => _model.ToggleExpanded(block.Id);
        body.Children.Add(summary);

        if (_model.IsExpanded(block.Id))
        {
            StackPanel parameters = new() { Margin = new Thickness(0, 8, 0, 0) };
            BuildParameters(parameters, block, summary);
            body.Children.Add(parameters);
            BuildChildren(body, block, depth);
        }
        else if (RuleTypes.ContainerTypes.Contains(block.Type))
        {
            body.Children.Add(new TextBlock
            {
                Text = $"{BuildSummary(block)}・{ChildCount(block)} 個子積木",
                Foreground = (Brush)FindResource("MutedBrush"),
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        outer.Children.Add(body);
        card.Child = outer;
        _blockCards[block.Id] = card;
        return card;
    }

    private void BuildChildren(StackPanel body, StepDefinition block, int depth)
    {
        switch (block.Type)
        {
            case RuleTypes.Repeat:
            case RuleTypes.ForEach:
                body.Children.Add(BuildChildArea("子序列（拖入這裡）", block, BlockSequenceKind.Body,
                    -1, depth + 1));
                break;
            case RuleTypes.If:
                body.Children.Add(BuildChildArea("若：成立時", block, BlockSequenceKind.Then,
                    -1, depth + 1));
                for (int index = 0; index < block.ElseIf.Count; index++)
                {
                    body.Children.Add(BuildChildArea($"否則如果 {index + 1}", block,
                        BlockSequenceKind.ElseIfBody, index, depth + 1));
                }
                body.Children.Add(BuildChildArea("否則", block, BlockSequenceKind.Else,
                    -1, depth + 1));
                break;
            case RuleTypes.Menu:
                for (int index = 0; index < block.Branches.Count; index++)
                {
                    body.Children.Add(BuildChildArea($"選項：{block.Branches[index].Text}", block,
                        BlockSequenceKind.MenuBranch, index, depth + 1));
                }
                break;
        }
    }

    private Border BuildChildArea(string label, StepDefinition block, BlockSequenceKind kind,
        int branchIndex, int depth)
    {
        Border area = new()
        {
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(8, 6, 0, 4),
            Margin = new Thickness(8, 9, 0, 0),
            Background = Brushes.Transparent,
            MinHeight = 42,
            Tag = new BlockSequenceAddress(block.Id, kind, branchIndex)
        };
        StackPanel sequencePanel = new();
        sequencePanel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 3)
        });
        BlockSequenceAddress address = new(block.Id, kind, branchIndex);
        IReadOnlyList<StepDefinition>? sequence = SequenceFor(block, kind, branchIndex);
        if (sequence is not null)
        {
            BuildSequence(sequencePanel, sequence, address, depth);
        }
        area.Child = sequencePanel;
        area.MouseLeftButtonDown += (_, args) =>
        {
            if (args.OriginalSource is Border)
            {
                if (sequence is not null)
                {
                    _model.SetInsertionTarget(new BlockDropTarget(address, sequence.Count));
                }
                area.BorderBrush = (Brush)FindResource("AccentBrush");
            }
        };
        return area;
    }

    private void BuildParameters(StackPanel panel, StepDefinition block, Button summary)
    {
        void Changed()
        {
            summary.Content = BuildSummary(block);
            AutomationProperties.SetName(summary, $"參數摘要：{BuildSummary(block)}");
            _lastValidation = null;
            ClearValidationVisuals();
        }

        switch (block.Type)
        {
            case RuleTypes.OpenFolder:
            case RuleTypes.OpenFile:
                panel.Children.Add(BlockField(panel, block, "path", "路徑", Changed, 520));
                break;
            case RuleTypes.RunProgram:
                panel.Children.Add(BlockField(panel, block, "path", "完整程式路徑", Changed, 520));
                panel.Children.Add(BlockField(panel, block, "args", "參數（每行一個或 JSON 陣列）",
                    Changed, 520, multiline: true));
                panel.Children.Add(BlockField(panel, block, "workingDir", "工作目錄（選填）",
                    Changed, 520));
                break;
            case RuleTypes.Notify:
                panel.Children.Add(BlockField(panel, block, "title", "通知標題", Changed, 420));
                panel.Children.Add(BlockField(panel, block, "body", "通知內容", Changed, 520,
                    multiline: true));
                break;
            case RuleTypes.Mute:
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("muteFor", "定時靜音"), ("untilManual", "靜音直到手動取消"), ("unmute", "取消靜音")],
                    Changed));
                panel.Children.Add(BlockField(panel, block, "muteFor", "靜音分鐘數", Changed, 120));
                break;
            case RuleTypes.Power:
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("logoff", "登出"), ("restart", "重新啟動"), ("shutdown", "關機")], Changed));
                panel.Children.Add(BlockField(panel, block, "delaySeconds", "延遲秒數 0–300",
                    Changed, 130));
                panel.Children.Add(InlineNote("強制確認；10 秒未確認即取消。只能放在最外層最後。"));
                break;
            case RuleTypes.FileOp:
                panel.Children.Add(BlockField(panel, block, "source", "來源", Changed, 520));
                panel.Children.Add(BlockField(panel, block, "destination", "目的", Changed, 520));
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("copy", "複製"), ("move", "移動")], Changed));
                panel.Children.Add(BlockCombo(block, "conflict", "同名處理",
                    [("skip", "略過（預設）"), ("overwrite", "覆蓋（先確認）"), ("rename", "自動改名")],
                    Changed));
                break;
            case RuleTypes.WriteFile:
                panel.Children.Add(BlockField(panel, block, "path", "檔案路徑", Changed, 520));
                panel.Children.Add(BlockField(panel, block, "content", "內容（UTF-8 無 BOM）",
                    Changed, 520, multiline: true));
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("append", "附加"), ("overwrite", "覆寫（先確認）")], Changed));
                panel.Children.Add(BlockCheck(block, "createDirectory", "自動建立上層資料夾", Changed));
                break;
            case RuleTypes.Clipboard:
                panel.Children.Add(BlockCombo(block, "mode", "模式",
                    [("read", "讀取"), ("write", "寫入")], Changed));
                panel.Children.Add(BlockField(panel, block, "content", "寫入內容（不進日誌）",
                    Changed, 520, multiline: true));
                break;
            case RuleTypes.PlaySound:
                panel.Children.Add(BlockCombo(block, "sound", "音效",
                    [("default", "預設"), ("information", "提示"), ("warning", "警告"),
                        ("error", "錯誤"), ("file", ".wav 檔案")], Changed));
                panel.Children.Add(BlockField(panel, block, "path", "WAV 路徑", Changed, 520));
                break;
            case RuleTypes.Dialog:
                panel.Children.Add(BlockField(panel, block, "title", "標題", Changed, 420));
                panel.Children.Add(BlockField(panel, block, "body", "內容", Changed, 520,
                    multiline: true));
                panel.Children.Add(BlockCombo(block, "buttons", "按鈕",
                    [("ok", "確定"), ("okCancel", "確定＋取消")], Changed));
                panel.Children.Add(BlockField(panel, block, "timeoutMinutes", "逾時分鐘", Changed, 110));
                break;
            case RuleTypes.Wait:
                panel.Children.Add(BlockField(panel, block, "seconds", "等待秒數 1–43200",
                    Changed, 140));
                break;
            case RuleTypes.Repeat:
                panel.Children.Add(BlockField(panel, block, "count", "次數 1–100", Changed, 110));
                break;
            case RuleTypes.ForEach:
                panel.Children.Add(BlockField(panel, block, "items", "清單（JSON 陣列或每行一項）",
                    Changed, 520, multiline: true));
                break;
            case RuleTypes.If:
                BuildIfParameters(panel, block, Changed);
                break;
            case RuleTypes.Menu:
                BuildMenuParameters(panel, block, Changed);
                break;
            case RuleTypes.Stop:
                panel.Children.Add(InlineNote("立即終止這次整條捷徑執行；結果記為「已停止」，不是失敗。"));
                break;
            case RuleTypes.Skip:
                panel.Children.Add(InlineNote(
                    "只合法在重複或對每個內；每次都無條件略過本輪剩餘積木，下一輪照跑。條件式跳過屬 M3。"));
                break;
        }
        panel.Children.Add(BlockCombo(block, "onError", "失敗策略",
            [("stop", "停止後續"), ("continue", "繼續後續")], Changed));
    }

    private void BuildIfParameters(StackPanel panel, StepDefinition block, Action changed)
    {
        panel.Children.Add(BlockCombo(block, "match", "條件群組",
            [("all", "全部成立"), ("any", "任一成立")], changed, target: block.Params));
        BuildConditionEditor(panel, block, block.Params, changed);
        if (block.ElseIf.Count < 5)
        {
            Button add = new() { Content = "＋ 否則如果", HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += (_, _) =>
            {
                block.ElseIf.Add(new ElseIfBranch
                {
                    Params = NewConditionGroup()
                });
                _model.Select(block.Id);
                RebuildCanvas();
            };
            panel.Children.Add(add);
        }
        for (int index = 0; index < block.ElseIf.Count; index++)
        {
            TextBlock title = new()
            {
                Text = $"否則如果 {index + 1} 條件",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 3)
            };
            panel.Children.Add(title);
            BuildConditionEditor(panel, block, block.ElseIf[index].Params, changed);
        }
    }

    private void BuildConditionEditor(StackPanel panel, StepDefinition block, JsonObject group,
        Action changed)
    {
        JsonArray conditions = group["conditions"] as JsonArray ?? new JsonArray();
        group["conditions"] = conditions;
        while (conditions.Count < 1)
        {
            conditions.Add(new JsonObject
            {
                ["left"] = "",
                ["operator"] = "equals",
                ["right"] = ""
            });
        }
        for (int index = 0; index < conditions.Count; index++)
        {
            JsonObject condition = conditions[index] as JsonObject ?? new JsonObject();
            conditions[index] = condition;
            WrapPanel row = new() { Margin = new Thickness(0, 2, 0, 4) };
            TextBox left = SmallTextBox(condition["left"]?.ToString() ?? "");
            left.TextChanged += (_, _) =>
            {
                condition["left"] = left.Text;
                changed();
            };
            ComboBox operation = new() { Width = 130, Margin = new Thickness(5, 0, 5, 0) };
            foreach ((string value, string label) in new[]
                     {
                         ("equals", "等於"), ("notEquals", "不等於"), ("greaterThan", "大於"),
                         ("lessThan", "小於"), ("greaterOrEqual", "≥"), ("lessOrEqual", "≤"),
                         ("contains", "包含"), ("startsWith", "開頭是"), ("endsWith", "結尾是"),
                         ("isEmpty", "是空的")
                     })
            {
                operation.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            }
            string oldOperation = condition["operator"]?.ToString() ?? "equals";
            operation.SelectedIndex = Math.Max(0,
                operation.Items.OfType<ComboBoxItem>()
                    .Select((item, itemIndex) => item.Tag?.ToString() == oldOperation ? itemIndex : -1)
                    .FirstOrDefault(found => found >= 0));
            operation.SelectionChanged += (_, _) =>
            {
                condition["operator"] = (operation.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
                changed();
            };
            TextBox right = SmallTextBox(condition["right"]?.ToString() ?? "");
            right.TextChanged += (_, _) =>
            {
                condition["right"] = right.Text;
                changed();
            };
            row.Children.Add(left);
            row.Children.Add(operation);
            row.Children.Add(right);
            panel.Children.Add(row);
        }
        if (conditions.Count < 5)
        {
            Button addCondition = new()
            {
                Content = "＋ 條件",
                HorizontalAlignment = HorizontalAlignment.Left
            };
            addCondition.Click += (_, _) =>
            {
                conditions.Add(new JsonObject
                {
                    ["left"] = "",
                    ["operator"] = "equals",
                    ["right"] = ""
                });
                _model.Select(block.Id);
                RebuildCanvas();
            };
            panel.Children.Add(addCondition);
        }
    }

    private void BuildMenuParameters(StackPanel panel, StepDefinition block, Action changed)
    {
        JsonArray options = block.Params["options"] as JsonArray ??
                            new JsonArray("選項 1", "選項 2");
        block.Params["options"] = options;
        while (block.Branches.Count < options.Count)
        {
            block.Branches.Add(new MenuBranch { Text = options[block.Branches.Count]?.ToString() ?? "" });
        }
        while (block.Branches.Count > options.Count)
        {
            block.Branches.RemoveAt(block.Branches.Count - 1);
        }
        for (int index = 0; index < options.Count; index++)
        {
            int selectedIndex = index;
            TextBox option = SmallTextBox(options[index]?.ToString() ?? "", 320);
            option.TextChanged += (_, _) =>
            {
                options[selectedIndex] = option.Text;
                block.Branches[selectedIndex].Text = option.Text;
                changed();
            };
            panel.Children.Add(option);
        }
        WrapPanel buttons = new();
        Button add = new() { Content = "＋ 選項", IsEnabled = options.Count < 10 };
        add.Click += (_, _) =>
        {
            string text = $"選項 {options.Count + 1}";
            options.Add(text);
            block.Branches.Add(new MenuBranch { Text = text });
            _model.Select(block.Id);
            RebuildCanvas();
        };
        Button remove = new() { Content = "－ 選項", IsEnabled = options.Count > 2 };
        remove.Click += (_, _) =>
        {
            options.RemoveAt(options.Count - 1);
            block.Branches.RemoveAt(block.Branches.Count - 1);
            _model.Select(block.Id);
            RebuildCanvas();
        };
        buttons.Children.Add(add);
        buttons.Children.Add(remove);
        panel.Children.Add(buttons);
    }

    private FrameworkElement BlockField(StackPanel _, StepDefinition block, string key, string label,
        Action changed, double width, bool multiline = false)
    {
        StackPanel wrapper = new() { Margin = new Thickness(0, 0, 0, 6) };
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 2)
        });
        TextBox textBox = new()
        {
            Text = block.Params[key]?.ToString() ?? "",
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Left,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multiline ? 56 : 0
        };
        AutomationProperties.SetName(textBox, label);
        textBox.TextChanged += (_, _) =>
        {
            block.Params[key] = textBox.Text;
            changed();
        };
        wrapper.Children.Add(textBox);
        return wrapper;
    }

    private FrameworkElement BlockCombo(StepDefinition block, string key, string label,
        IReadOnlyList<(string Value, string Label)> options, Action changed,
        JsonObject? target = null)
    {
        target ??= block.Params;
        StackPanel wrapper = new() { Margin = new Thickness(0, 0, 0, 6) };
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 0, 0, 2)
        });
        ComboBox box = new() { Width = 250, HorizontalAlignment = HorizontalAlignment.Left };
        foreach ((string value, string optionLabel) in options)
        {
            box.Items.Add(new ComboBoxItem { Content = optionLabel, Tag = value });
        }
        string current = target[key]?.ToString() ?? options[0].Value;
        box.SelectedIndex = Math.Max(0, options.Select((item, index) => item.Value == current ? index : -1)
            .FirstOrDefault(index => index >= 0));
        box.SelectionChanged += (_, _) =>
        {
            target[key] = (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? options[0].Value;
            changed();
        };
        AutomationProperties.SetName(box, label);
        wrapper.Children.Add(box);
        return wrapper;
    }

    private FrameworkElement BlockCheck(StepDefinition block, string key, string label, Action changed)
    {
        CheckBox box = new()
        {
            Content = label,
            IsChecked = block.Params[key]?.GetValue<bool>() ?? true,
            Margin = new Thickness(0, 2, 0, 6)
        };
        box.Checked += (_, _) =>
        {
            block.Params[key] = true;
            changed();
        };
        box.Unchecked += (_, _) =>
        {
            block.Params[key] = false;
            changed();
        };
        return box;
    }

    private static TextBlock InlineNote(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = new SolidColorBrush(MediaColor.FromRgb(105, 115, 134)),
        Margin = new Thickness(0, 4, 0, 6)
    };

    private void BeginDrag(Button handle, string blockId, MouseButtonEventArgs args)
    {
        if (args.ChangedButton != MouseButton.Left ||
            args.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        _dragCandidate = true;
        _dragActive = false;
        _dragBlockId = blockId;
        _dragHandle = handle;
        _dragStart = args.GetPosition(this);
        _dragTarget = null;
        _dragCommitted = false;
        DragOverlay.Visibility = Visibility.Collapsed;
        if (!handle.CaptureMouse())
        {
            ResetDragState();
            return;
        }
        TraceDrag("pointer_down", blockId, null);
        args.Handled = true;
    }

    private void Window_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (!_dragCandidate || _dragBlockId is null)
        {
            return;
        }
        if (args.LeftButton != MouseButtonState.Pressed)
        {
            CancelPointerDrag();
            args.Handled = true;
            return;
        }

        Point current = args.GetPosition(this);
        if (!_dragActive)
        {
            if (Math.Abs(current.X - _dragStart.X) < DragThreshold &&
                Math.Abs(current.Y - _dragStart.Y) < DragThreshold)
            {
                return;
            }
            _dragActive = true;
            _suppressModelChanged = true;
            _model.BeginDrag(_dragBlockId, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            TraceDrag("drag_start", _dragBlockId, null,
                handleCaptured: _dragHandle?.IsMouseCaptured == true);
        }

        UpdateDragFeedback(current);
        args.Handled = true;
    }

    private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs args)
    {
        if (!_dragCandidate || args.ChangedButton != MouseButton.Left)
        {
            return;
        }
        args.Handled = true;
        if (_dragActive)
        {
            CommitPointerDrag(args.GetPosition(this));
        }
        else
        {
            CancelPointerDrag();
        }
    }

    private void Window_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (!_endingDrag && _dragHandle is { IsMouseCaptured: false })
        {
            CancelPointerDrag();
        }
    }

    private void UpdateDragFeedback(Point windowPoint)
    {
        double distance = DistanceOutsideCanvas(windowPoint);
        bool outsideWindow = windowPoint.X < 0 || windowPoint.Y < 0 ||
                             windowPoint.X > ActualWidth || windowPoint.Y > ActualHeight;
        bool delete = outsideWindow && distance >= DragDeleteDistance;
        _model.UpdateDragDistance(delete ? distance : 0);
        _dragTarget = null;

        if (delete)
        {
            UpdateDropFeedback(null, null);
            DragOverlayText.Text = "放開以刪除";
            DragOverlay.Visibility = Visibility.Visible;
            TraceFeedback(null, "delete");
            return;
        }

        BlockDropTarget? target = ResolveDropTarget(windowPoint);
        if (target is null || _dragBlockId is null)
        {
            UpdateDropFeedback(null, null);
            TraceFeedback(null, null);
            return;
        }

        BlockDropDecision decision = _model.EvaluateDrop(_dragBlockId, target,
            Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        if (!decision.IsAllowed)
        {
            UpdateDropFeedback(null, decision.Reason ?? "此位置不能放入積木。");
            TraceFeedback(null, decision.Reason);
            return;
        }

        _dragTarget = target;
        _model.SetInsertionTarget(target);
        UpdateDropFeedback(target, null);
        TraceFeedback(target, null);
    }

    private void CommitPointerDrag(Point windowPoint)
    {
        if (!_dragActive || _dragBlockId is null)
        {
            CancelPointerDrag();
            return;
        }

        UpdateDragFeedback(windowPoint);
        bool outsideWindow = windowPoint.X < 0 || windowPoint.Y < 0 ||
                             windowPoint.X > ActualWidth || windowPoint.Y > ActualHeight;
        bool delete = _model.DeleteOnDrop && outsideWindow;
        string sourceId = _dragBlockId;
        BlockDropTarget? target = _dragTarget;
        bool copy = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (delete)
        {
            _dragCommitted = _model.ApplyDragOutDelete(sourceId);
        }
        else if (target is not null)
        {
            _dragCommitted = copy
                ? _model.Drop(sourceId, target, copy: true)
                : _model.MoveBlock(sourceId, target);
        }

        if (!_dragCommitted)
        {
            _model.CancelDrag();
        }
        bool committed = _dragCommitted;
        TraceDrag(committed ? "drop_committed" : "drop_rejected", sourceId, target,
            delete ? "delete" : null);
        FinishPointerDrag();
        if (committed)
        {
            ShowValidationMessage(delete ? "已移除積木。" : "積木已移動。", isError: false);
        }
        else
        {
            ShowValidationMessage(_model.LastError ?? _model.DragMessage ??
                                  "拖曳未完成；積木已保留。", isError: true);
        }
    }

    private void CancelPointerDrag()
    {
        TraceDrag("drag_cancel", _dragBlockId, _dragTarget);
        if (_dragActive)
        {
            _model.CancelDrag();
        }
        FinishPointerDrag();
    }

    private void FinishPointerDrag()
    {
        if (!_dragCandidate && !_dragActive)
        {
            return;
        }
        Button? handle = _dragHandle;
        ResetDragState();
        _suppressModelChanged = false;
        _endingDrag = true;
        try
        {
            handle?.ReleaseMouseCapture();
        }
        finally
        {
            _endingDrag = false;
        }
        RebuildCanvas();
    }

    private void ResetDragState()
    {
        _dragCandidate = false;
        _dragActive = false;
        _dragBlockId = null;
        _dragHandle = null;
        _dragTarget = null;
        _lastTraceTarget = null;
        _lastTraceDetail = null;
        _dragCommitted = false;
        DragOverlay.Visibility = Visibility.Collapsed;
        SetInvalidDragCursor(false);
    }

    private void TraceFeedback(BlockDropTarget? target, string? detail)
    {
        if (target == _lastTraceTarget && detail == _lastTraceDetail)
        {
            return;
        }
        _lastTraceTarget = target;
        _lastTraceDetail = detail;
        TraceDrag(detail is null ? "drag_target" : "drag_invalid", _dragBlockId, target, detail);
    }

    private void TraceDrag(string eventName, string? sourceId, BlockDropTarget? target,
        string? detail = null, bool? handleCaptured = null)
    {
        DragTrace?.Invoke(this, new BlockDragTrace(eventName, sourceId, target,
            handleCaptured is null ? detail : $"{detail};captured={handleCaptured}"));
    }

    private BlockDropTarget? ResolveDropTarget(Point windowPoint)
    {
        Point scrollerPoint = CanvasScroller.PointFromScreen(PointToScreen(windowPoint));
        if (scrollerPoint.X < 0 || scrollerPoint.Y < 0 ||
            scrollerPoint.X > CanvasScroller.ActualWidth ||
            scrollerPoint.Y > CanvasScroller.ActualHeight)
        {
            return null;
        }

        Point canvasPoint = CanvasRoot.PointFromScreen(PointToScreen(windowPoint));
        var hit = VisualTreeHelper.HitTest(CanvasRoot, canvasPoint);
        for (DependencyObject? current = hit?.VisualHit;
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { Tag: BlockDropTarget marker })
            {
                return marker;
            }
            if (current is Border { Tag: BlockVisualTag tag } card)
            {
                Point cardPoint = card.PointFromScreen(PointToScreen(windowPoint));
                int index = cardPoint.Y < card.ActualHeight / 2 ? tag.Index : tag.Index + 1;
                return new BlockDropTarget(tag.Address, index);
            }
            if (current is FrameworkElement { Tag: BlockSequenceAddress address } area)
            {
                Point areaPoint = area.PointFromScreen(PointToScreen(windowPoint));
                if (areaPoint.X >= 0 && areaPoint.Y >= 0 &&
                    areaPoint.X <= area.ActualWidth && areaPoint.Y <= area.ActualHeight)
                {
                    return new BlockDropTarget(address, SequenceCount(address));
                }
            }
            if (ReferenceEquals(current, CanvasRoot))
            {
                break;
            }
        }
        return BlockDropTarget.EndOfRoot(_model.Rule.Blocks.Count);
    }

    private double DistanceOutsideCanvas(Point windowPoint)
    {
        Point point = CanvasScroller.PointFromScreen(PointToScreen(windowPoint));
        double dx = point.X < 0 ? -point.X :
            point.X > CanvasScroller.ActualWidth ? point.X - CanvasScroller.ActualWidth : 0;
        double dy = point.Y < 0 ? -point.Y :
            point.Y > CanvasScroller.ActualHeight ? point.Y - CanvasScroller.ActualHeight : 0;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private void UpdateDropFeedback(BlockDropTarget? target, string? invalidReason)
    {
        SetInvalidDragCursor(invalidReason is not null);
        foreach (MarkerInfo marker in _markers)
        {
            marker.Line.Visibility = target is not null &&
                                     marker.Target.Address == target.Address &&
                                     marker.Target.Index == target.Index
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        foreach ((string id, Border card) in _blockCards)
        {
            card.BorderBrush = target?.Address.ParentBlockId == id
                ? (Brush)FindResource("AccentBrush")
                : card.Tag is BlockVisualTag tag && tag.Block.Id == _model.SelectedBlockId
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("LineBrush");
        }
        DragOverlay.Visibility = invalidReason is null ? Visibility.Collapsed : Visibility.Visible;
        if (invalidReason is not null)
        {
            DragOverlayText.Text = invalidReason;
        }
    }

    private static void SetInvalidDragCursor(bool invalid)
    {
        if (invalid)
        {
            Mouse.OverrideCursor = WpfCursors.No;
        }
        else if (ReferenceEquals(Mouse.OverrideCursor, WpfCursors.No))
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (_recordingHotkey)
        {
            RecordHotkey(args);
            return;
        }
        if (args.Key == Key.F6)
        {
            ShiftFocus(args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift));
            args.Handled = true;
            return;
        }
        if (args.Key == Key.F && args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control))
        {
            PaletteSearchTextBox.Focus();
            PaletteSearchTextBox.SelectAll();
            args.Handled = true;
            return;
        }
        if (args.Key == Key.Escape)
        {
            if (_dragCandidate || _dragActive)
            {
                CancelPointerDrag();
                args.Handled = true;
                return;
            }
            if (_model.SelectedBlockId is string selectedId && _model.IsExpanded(selectedId))
            {
                _model.SetExpanded(selectedId, false);
            }
            _model.CancelDrag();
            DragOverlay.Visibility = Visibility.Collapsed;
            args.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBox or ComboBox)
        {
            return;
        }
        if (!_model.IsExpanded(_model.SelectedBlockId ?? "") &&
            args.Key == Key.Enter)
        {
            _model.ToggleExpanded(_model.SelectedBlockId ?? "");
            args.Handled = true;
            return;
        }
        bool control = args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control);
        bool alt = args.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Alt);
        bool handled = args.Key switch
        {
            Key.Up when control => _model.IndentSelection(),
            Key.Down when control => _model.OutdentSelection(),
            Key.Up when alt => _model.MoveSelection(-1),
            Key.Down when alt => _model.MoveSelection(1),
            Key.Up => _model.SelectSibling(-1),
            Key.Down => _model.SelectSibling(1),
            Key.Enter => ToggleSelectedBlock(),
            Key.D when control => _model.DuplicateSelected(),
            Key.C when control => _model.CopySelected(),
            Key.V when control => _model.Paste(),
            Key.X when control => _model.CutSelected(),
            Key.Delete => _model.DeleteSelected(),
            Key.Z when control => _model.Undo(),
            Key.Y when control => _model.Redo(),
            _ => false
        };
        if (handled)
        {
            args.Handled = true;
            FocusSelected();
        }
    }

    private bool ToggleSelectedBlock()
    {
        if (_model.SelectedBlockId is null)
        {
            return false;
        }
        _model.ToggleExpanded(_model.SelectedBlockId);
        return true;
    }

    private void ShiftFocus(bool backward)
    {
        List<IInputElement> zones = [PaletteSearchTextBox, CanvasScroller, SaveButton];
        int current = zones.FindIndex(zone => zone.IsKeyboardFocusWithin);
        int next = current < 0 ? 0 : (current + (backward ? -1 : 1) + zones.Count) % zones.Count;
        zones[next].Focus();
        if (zones[next] == CanvasScroller)
        {
            FocusSelected();
        }
    }

    private void FocusSelected()
    {
        if (_model.SelectedBlockId is not null &&
            _blockCards.TryGetValue(_model.SelectedBlockId, out Border? card))
        {
            card.Focus();
            card.BringIntoView();
        }
    }

    private void RecordHotkey(KeyEventArgs args)
    {
        args.Handled = true;
        List<string> parts = [];
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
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
        _model.Rule.Trigger.Params["combination"] = string.Join("+", parts);
        _recordingHotkey = false;
        BuildTriggerEditor();
    }

    private ValidationResult ValidateDraft(bool checkFileSystem)
    {
        _model.Rule.Name = NameTextBox.Text.Trim();
        RuleValidator.Normalize(_model.Rule);
        ValidationResult result = RuleValidator.Validate(_model.Rule,
            combination => _controller.CanUseHotkey(combination, _model.Rule.Id), checkFileSystem);
        _lastValidation = result;
        ShowValidation(result);
        return result;
    }

    private void ShowValidation(ValidationResult result)
    {
        ValidationSummaryPanel.Children.Clear();
        List<ValidationIssue> issues = result.Issues;
        if (issues.Count == 0)
        {
            ValidationSummaryText.Text = "檢查通過：結構、參數與位置均有效。";
            ValidationSummaryText.Foreground = new SolidColorBrush(MediaColor.FromRgb(28, 135, 76));
            ValidationSummaryPanel.Children.Add(ValidationSummaryText);
        }
        else
        {
            ValidationSummaryText.Text = $"發現 {issues.Count} 個錯誤；按下方錯誤可跳轉至積木。";
            ValidationSummaryText.Foreground = Brushes.DarkRed;
            ValidationSummaryPanel.Children.Add(ValidationSummaryText);
            foreach (ValidationIssue issue in issues.Take(6))
            {
                Button jump = new()
                {
                    Content = issue.Message,
                    Tag = issue.BlockId,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Foreground = Brushes.DarkRed,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0, 1, 0, 1),
                    Margin = new Thickness(0)
                };
                jump.Click += (_, _) =>
                {
                    if (issue.BlockId is not null)
                    {
                        _model.Select(issue.BlockId);
                        FocusSelected();
                    }
                };
                ValidationSummaryPanel.Children.Add(jump);
            }
        }
        MoveToLastButton.Visibility = result.Issues.Any(issue =>
            issue.Message.Contains("只能在外層最後", StringComparison.Ordinal))
            ? Visibility.Visible
            : Visibility.Collapsed;
        foreach ((string id, Border card) in _blockCards)
        {
            bool hasError = issues.Any(issue => issue.BlockId == id);
            card.BorderBrush = hasError ? Brushes.Red :
                id == _model.SelectedBlockId ? (Brush)FindResource("AccentBrush") :
                (Brush)FindResource("LineBrush");
            card.BorderThickness = new Thickness(hasError ? 2 : 1);
        }
    }

    private void ShowValidationMessage(string message, bool isError)
    {
        ValidationSummaryText.Text = message;
        ValidationSummaryText.Foreground = isError ? Brushes.DarkRed : (Brush)FindResource("MutedBrush");
        ValidationSummaryPanel.Children.Clear();
        ValidationSummaryPanel.Children.Add(ValidationSummaryText);
    }

    private void ClearValidationVisuals()
    {
        ValidationSummaryText.Text = "已修改；按「檢查」重新驗證。";
        ValidationSummaryText.Foreground = (Brush)FindResource("MutedBrush");
    }

    private void MoveToLastButton_Click(object sender, RoutedEventArgs e)
    {
        if (RuleValidator.MoveTerminalStepsLast(_model.Rule))
        {
            _lastValidation = null;
            RebuildCanvas();
            ShowValidationMessage("已把鎖屏／電源移到最外層最後；請重新檢查。", isError: false);
        }
    }

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        if (!HasSelectedTrigger)
        {
            ShowValidationMessage("先選擇觸發器，再檢查捷徑。", isError: true);
            return;
        }
        ValidationResult result = ValidateDraft(checkFileSystem: true);
        if (result.IsValid)
        {
            _model.Select(null);
            ClearValidationVisuals();
            ValidationSummaryText.Text = "檢查通過；沒有執行任何副作用。";
            ValidationSummaryText.Foreground = new SolidColorBrush(MediaColor.FromRgb(28, 135, 76));
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSaveOrRun)
        {
            ShowValidationMessage("先選擇觸發器，再試跑。", isError: true);
            return;
        }
        if (!ValidateDraft(checkFileSystem: true).IsValid)
        {
            return;
        }
        MessageBoxResult answer = MessageBox.Show(this,
            "試跑會真的執行這些動作，且沒有自動回滾。鎖屏與電源仍會先要求確認。要繼續嗎？",
            "試跑", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            await _controller.ExecuteManualAsync(_model.Rule.Clone());
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSaveOrRun)
        {
            ShowValidationMessage("先選擇觸發器，再儲存。", isError: true);
            return;
        }
        ValidationResult result = ValidateDraft(checkFileSystem: true);
        if (!result.IsValid)
        {
            return;
        }
        _controller.UpdateRule(_model.Rule.Clone(), enable: true);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private string BuildSummary(StepDefinition block)
    {
        JsonObject p = block.Params;
        return block.Type switch
        {
            RuleTypes.OpenFolder => $"資料夾：{ShortPath(Get(p, "path"))}",
            RuleTypes.OpenFile => $"檔案：{ShortPath(Get(p, "path"))}",
            RuleTypes.RunProgram => $"程式：{ShortPath(Get(p, "path"))}",
            RuleTypes.Notify => $"通知：{Truncate(Get(p, "title"), 25)}",
            RuleTypes.LockScreen => "鎖屏（需確認）",
            RuleTypes.Mute => Get(p, "mode") switch
            {
                "unmute" => "取消靜音",
                "untilManual" => "靜音直到手動取消",
                _ => $"靜音 {Get(p, "muteFor")} 分鐘"
            },
            RuleTypes.Power => $"電源：{Get(p, "mode")}，{Get(p, "delaySeconds")} 秒",
            RuleTypes.FileOp => $"{(Get(p, "mode") == "move" ? "移動" : "複製")}到：{ShortPath(Get(p, "destination"))}",
            RuleTypes.WriteFile => $"{(Get(p, "mode") == "append" ? "附加" : "覆寫")}：{ShortPath(Get(p, "path"))}",
            RuleTypes.Clipboard => Get(p, "mode") == "read" ? "讀取剪貼板" : "寫入剪貼板",
            RuleTypes.PlaySound => $"音效：{Get(p, "sound")}",
            RuleTypes.Dialog => $"對話框：{Truncate(Get(p, "title"), 25)}",
            RuleTypes.Wait => $"等待 {Get(p, "seconds")} 秒",
            RuleTypes.Repeat => $"重複 {Get(p, "count")} 次",
            RuleTypes.ForEach => "對每個項目",
            RuleTypes.If => "若／否則如果／否則",
            RuleTypes.Menu => $"選單：{GetStringArray(p["options"]).Length} 個選項",
            RuleTypes.Stop => "停止捷徑 Shortcut",
            RuleTypes.Skip => "跳過本輪 Skip Current Iteration",
            _ => block.Type
        };
    }

    private string BuildAutomationName(StepDefinition block, int index, int depth)
    {
        int children = ChildCount(block);
        string name = $"{BuildSummary(block)}，第 {index + 1} 塊";
        if (depth > 0)
        {
            name += $"，第 {depth} 層";
        }
        if (children > 0)
        {
            name += $"，內含 {children} 塊";
        }
        return name;
    }

    private static int ChildCount(StepDefinition block) =>
        BlockEditorModel.CountBlocks(block.Body) +
        BlockEditorModel.CountBlocks(block.Then) +
        block.ElseIf.Sum(branch => BlockEditorModel.CountBlocks(branch.Body)) +
        BlockEditorModel.CountBlocks(block.Else) +
        block.Branches.Sum(branch => BlockEditorModel.CountBlocks(branch.Body));

    private int SequenceCount(BlockSequenceAddress address)
    {
        if (address.ParentBlockId is null)
        {
            return _model.Rule.Blocks.Count;
        }
        StepDefinition? parent = BlockEditorModel.FindBlock(_model.Rule.Blocks, address.ParentBlockId);
        return SequenceFor(parent, address.Kind, address.BranchIndex)?.Count ?? 0;
    }

    private static IReadOnlyList<StepDefinition>? SequenceFor(StepDefinition? parent,
        BlockSequenceKind kind, int branchIndex) => parent is null
        ? null
        : kind switch
        {
            BlockSequenceKind.Body => parent.Body,
            BlockSequenceKind.Then => parent.Then,
            BlockSequenceKind.Else => parent.Else,
            BlockSequenceKind.ElseIfBody when branchIndex >= 0 &&
                                              branchIndex < parent.ElseIf.Count =>
                parent.ElseIf[branchIndex].Body,
            BlockSequenceKind.MenuBranch when branchIndex >= 0 &&
                                              branchIndex < parent.Branches.Count =>
                parent.Branches[branchIndex].Body,
            _ => null
        };

    private static Brush CategoryBrush(string type) => new SolidColorBrush(type switch
    {
        _ when RuleTypes.ControlFlowTypes.Contains(type) => MediaColor.FromRgb(121, 82, 190),
        _ => MediaColor.FromRgb(42, 145, 94)
    });

    private static TextBox SmallTextBox(string value, double width = 210) => new()
    {
        Text = value,
        Width = width,
        Margin = new Thickness(0, 0, 5, 0)
    };

    private static JsonObject NewConditionGroup() => new()
    {
        ["match"] = "all",
        ["conditions"] = new JsonArray
        {
            new JsonObject
            {
                ["left"] = "",
                ["operator"] = "equals",
                ["right"] = ""
            }
        }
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

    private static string WeekdaysText(JsonObject parameters)
    {
        if (parameters["weekdays"] is not JsonArray days)
        {
            return "0,1,2,3,4,5,6";
        }
        return string.Join(",", days.Select(day => day?.ToString() ?? ""));
    }

    private static JsonArray ParseWeekdays(string text) => new(
        text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out int day) ? Math.Clamp(day, 0, 6) : -1)
            .Where(day => day >= 0)
            .Distinct()
            .Select(day => (JsonNode?)JsonValue.Create(day))
            .ToArray());

    private static string[] GetStringArray(JsonNode? node) =>
        node is JsonArray array ? array.Select(value => value?.ToString() ?? "").ToArray() : [];

    private static string Get(JsonObject parameters, string key) =>
        parameters[key]?.ToString() ?? "";

    private static string ShortPath(string path) => PrivacyMasker.MaskPath(path);

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";

    private sealed record BlockVisualTag(StepDefinition Block, BlockSequenceAddress Address, int Index = 0);
    private sealed record MarkerInfo(BlockDropTarget Target, Border Line);
}
